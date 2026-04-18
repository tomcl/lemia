module PptxFonts

open System
open System.IO
open System.Xml.Linq
open BuildTypes
open PptxHelpers
open Utilities

type private FontSizes =
    { TextPts: int option
      SubListPts: int option
      TablePts: int option }

let private textShapeNames =
    set [ "sp" ]

let private tableShapeNames =
    set [ "graphicFrame" ]

let private tryGetAttrValue (name: string) (el: XElement) =
    let attr = el.Attribute(XName.Get name)
    if isNull attr then None else Some attr.Value

let private hasVisibleText (shape: XElement) =
    shape.Descendants(xname aNs "t")
    |> Seq.exists (fun text -> not (String.IsNullOrWhiteSpace text.Value))

let private isEligiblePlaceholder shape =
    match tryGetPlaceholderInfo shape with
    | Some _ -> isMainContentPlaceholder (tryGetPlaceholderInfo shape)
    | None -> true

let private hasUsableBounds (slideWidthEmu: int64) (slideHeightEmu: int64) (shape: XElement) =
    match tryGetShapeBounds shape with
    | Some bounds ->
        not (isProbablyBackgroundPicture slideWidthEmu slideHeightEmu bounds)
        && not (isWhollyInBottomStrip slideHeightEmu bounds)
    | None ->
        true

let private isEligibleTextShape (slideWidthEmu: int64) (slideHeightEmu: int64) (shape: XElement) =
    shape.Name.LocalName = "sp"
    && isEligiblePlaceholder shape
    && hasVisibleText shape
    && hasUsableBounds slideWidthEmu slideHeightEmu shape

let private isEligibleTableShape (slideWidthEmu: int64) (slideHeightEmu: int64) (shape: XElement) =
    shape.Name.LocalName = "graphicFrame"
    && isEligiblePlaceholder shape
    && hasUsableBounds slideWidthEmu slideHeightEmu shape
    && (shape.Descendants(xname aNs "tbl") |> Seq.isEmpty |> not)

let private subListFontScale = 0.9

let private implicitSubListPts (textPts: int) =
    Math.Round(float textPts * subListFontScale, MidpointRounding.AwayFromZero)
    |> int

let private pptxFontSizeUnits (points: int) =
    points * 100

let private deckFontSizeOpt (points: int) =
    if points > 0 then Some points else None

let private globalSubListPts (deckMeta: DeckMetaData) =
    match deckFontSizeOpt deckMeta.GlobalTextSubListFontSize, deckFontSizeOpt deckMeta.GlobalTextFontSize with
    | Some pts, _ ->
        Some pts
    | None, Some pts ->
        Some(implicitSubListPts pts)
    | None, None ->
        None

let private effectiveFontSizes (deckMeta: DeckMetaData) (slideDataOpt: ResolvedOutputSlideData option) =
    let slideMetaOpt = slideDataOpt |> Option.bind _.SlideMeta

    let textPts =
        slideMetaOpt
        |> Option.bind _.TextFontSize
        |> Option.orElseWith (fun () -> deckFontSizeOpt deckMeta.GlobalTextFontSize)

    let subListPts =
        slideMetaOpt
        |> Option.bind _.TextFontSize
        |> Option.map implicitSubListPts
        |> Option.orElseWith (fun () -> globalSubListPts deckMeta)

    let tablePts =
        slideMetaOpt
        |> Option.bind _.TableFontSize
        |> Option.orElseWith (fun () -> deckFontSizeOpt deckMeta.GlobalTableFontSize)

    { TextPts = textPts
      SubListPts = subListPts
      TablePts = tablePts }

let private getOrCreateRunProps (runLike: XElement) =
    match runLike.Element(xname aNs "rPr") with
    | null ->
        let rPr = XElement(xname aNs "rPr")

        match runLike.Elements() |> Seq.tryHead with
        | Some firstChild ->
            firstChild.AddBeforeSelf rPr
        | None ->
            runLike.Add rPr

        rPr
    | rPr ->
        rPr

let private getOrCreateEndParaRunProps (paragraph: XElement) =
    match paragraph.Element(xname aNs "endParaRPr") with
    | null ->
        let endParaRPr = XElement(xname aNs "endParaRPr")
        paragraph.Add endParaRPr
        endParaRPr
    | endParaRPr ->
        endParaRPr

let private setSizeAttr (sizePts: int) (el: XElement) =
    let newValue = pptxFontSizeUnits sizePts
    let attrName = XName.Get "sz"

    match el.Attribute attrName with
    | null ->
        el.SetAttributeValue(attrName, newValue)
        true
    | attr when attr.Value = string newValue ->
        false
    | _ ->
        el.SetAttributeValue(attrName, newValue)
        true

let private paragraphLevel (paragraph: XElement) =
    match paragraph.Element(xname aNs "pPr") with
    | null ->
        1
    | pPr ->
        match tryGetAttrValue "lvl" pPr with
        | Some value ->
            match Int32.TryParse value with
            | true, level -> max 1 (level + 1)
            | _ -> 1
        | None ->
            1

let private setParagraphFontSize (sizePts: int) (paragraph: XElement) =
    let runChanged =
        paragraph.Elements()
        |> Seq.filter (fun el -> el.Name = xname aNs "r" || el.Name = xname aNs "fld")
        |> Seq.fold (fun changed runLike ->
            let rPr = getOrCreateRunProps runLike
            setSizeAttr sizePts rPr || changed) false

    let endParaChanged =
        paragraph
        |> getOrCreateEndParaRunProps
        |> setSizeAttr sizePts

    runChanged || endParaChanged

let private applyTextFontSizesInSlide (rootDir: string) (slidePath: string) (slideDoc: XDocument) (sizes: FontSizes) =
    match sizes.TextPts, sizes.SubListPts with
    | None, None ->
        false
    | _ ->
        let slideWidthEmu, slideHeightEmu = getSlideSizeEmu rootDir
        let inheritedTransformSources = getPlaceholderTransformSources slidePath

        let paragraphs =
            slideShapeElements textShapeNames slideDoc
            |> Seq.map (fun shape ->
                ensurePlaceholderTransformFromInheritance inheritedTransformSources shape |> ignore
                shape)
            |> Seq.filter (isEligibleTextShape slideWidthEmu slideHeightEmu)
            |> Seq.collect (fun shape ->
                match shape.Element(xname pNs "txBody") with
                | null -> Seq.empty
                | txBody ->
                    txBody.Elements(xname aNs "p")
                    |> Seq.filter (fun paragraph ->
                        paragraph.Descendants(xname aNs "t")
                        |> Seq.exists (fun text -> not (String.IsNullOrWhiteSpace text.Value))))

        paragraphs
        |> Seq.fold (fun changed paragraph ->
            let sizeOpt =
                if paragraphLevel paragraph >= 2 then sizes.SubListPts
                else sizes.TextPts

            match sizeOpt with
            | Some sizePts -> setParagraphFontSize sizePts paragraph || changed
            | None -> changed) false

let private applyTableFontSizesInSlide (rootDir: string) (slidePath: string) (slideDoc: XDocument) (sizes: FontSizes) =
    match sizes.TablePts with
    | None ->
        false
    | Some sizePts ->
        let slideWidthEmu, slideHeightEmu = getSlideSizeEmu rootDir
        let inheritedTransformSources = getPlaceholderTransformSources slidePath

        slideShapeElements tableShapeNames slideDoc
        |> Seq.map (fun shape ->
            ensurePlaceholderTransformFromInheritance inheritedTransformSources shape |> ignore
            shape)
        |> Seq.filter (isEligibleTableShape slideWidthEmu slideHeightEmu)
        |> Seq.collect (fun shape -> shape.Descendants(xname aNs "tbl"))
        |> Seq.collect (fun table -> table.Descendants(xname aNs "p"))
        |> Seq.fold (fun changed paragraph -> setParagraphFontSize sizePts paragraph || changed) false

let private applyFontSizesInSlide (deckMeta: DeckMetaData) (slideMdMap: Map<int, ResolvedOutputSlideData>) (slideNumber: int) (slidePath: string) (rootDir: string) =
    let sizes =
        slideMdMap
        |> Map.tryFind slideNumber
        |> effectiveFontSizes deckMeta

    if sizes.TextPts.IsNone && sizes.SubListPts.IsNone && sizes.TablePts.IsNone then
        false
    else
        let slideDoc = XDocument.Load slidePath
        let changedText = applyTextFontSizesInSlide rootDir slidePath slideDoc sizes
        let changedTables = applyTableFontSizesInSlide rootDir slidePath slideDoc sizes
        let changed = changedText || changedTables

        if changed then
            slideDoc.Save slidePath

        changed

/// Applies deck-level and per-slide font-size overrides to PPTX slide content.
/// This pass works on resolved output-slide compatibility metadata because it edits
/// the generated PPTX slides after logical-to-output slide mapping.
let applyFontSizesInAllSlides (state: PresentationPostProcessState) =
    let deckMeta = state.SourceData.Deck.DeckMeta

    let slideMdMap =
        state.SourceData.ResolvedSlideData
        |> Map.ofList

    let hasAnyFontSizing =
        deckMeta.GlobalTextFontSize > 0
        || deckMeta.GlobalTextSubListFontSize > 0
        || deckMeta.GlobalTableFontSize > 0
        || (slideMdMap
            |> Map.exists (fun _ slideData ->
                slideData.SlideMeta
                |> Option.exists (fun md -> md.TextFontSize.IsSome || md.TableFontSize.IsSome)))

    if not hasAnyFontSizing then
        state
    else
        let slidesDir = Path.Combine(state.UnzipDir, "ppt", "slides")

        if Directory.Exists slidesDir then
            let slideFiles =
                Directory.GetFiles(slidesDir, "slide*.xml", SearchOption.TopDirectoryOnly)
                |> Array.choose (fun path ->
                    let name = Path.GetFileNameWithoutExtension path

                    if startsWithIgnoreCase "slide" name then
                        match Int32.TryParse(name.Substring("slide".Length)) with
                        | true, n -> Some(n, path)
                        | _ -> None
                    else
                        None)
                |> Array.sortBy fst

            for slideNum, slidePath in slideFiles do
                if applyFontSizesInSlide deckMeta slideMdMap slideNum slidePath state.UnzipDir then
                    log state.Log $"Applied font sizing on slide {slideNum}"

        state
