module PptxFonts

open System
open System.IO
open System.Xml.Linq
open BuildTypes
open DefaultParameters
open PptxHelpers
open TextPlaceholderMeasurement
open Utilities

type private FontSizes =
    { TextPts: float option
      SubListPts: float option
      TablePts: float option
      ExplicitSlideTextFont: bool }

type private TextPlaceholderStatus =
    { PlaceholderName: string
      OriginalExcessPct: float
      FinalExcessPct: float
      FinalTextPts: float
      UsedExplicitUserFont: bool
      Corrected: bool }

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

let private implicitSubListPts (textPts: float) =
    textPts * subListFontScale

let private pptxFontSizeUnits (points: float) =
    int (Math.Round(points * 100.0, MidpointRounding.AwayFromZero))

let private deckFontSizeOpt (points: int) =
    if points > 0 then Some(float points) else None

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
        |> Option.bind (_.TextFontSize >> Option.map float)
        |> Option.orElseWith (fun () -> deckFontSizeOpt deckMeta.GlobalTextFontSize)

    let subListPts =
        slideMetaOpt
        |> Option.bind (_.TextFontSize >> Option.map float)
        |> Option.map implicitSubListPts
        |> Option.orElseWith (fun () -> globalSubListPts deckMeta)

    let tablePts =
        slideMetaOpt
        |> Option.bind (_.TableFontSize >> Option.map float)
        |> Option.orElseWith (fun () -> deckFontSizeOpt deckMeta.GlobalTableFontSize)

    { TextPts = textPts
      SubListPts = subListPts
      TablePts = tablePts
      ExplicitSlideTextFont = slideMetaOpt |> Option.exists (fun meta -> meta.TextFontSize.IsSome) }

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

let private setSizeAttr (sizePts: float) (el: XElement) =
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

let private setParagraphFontSize (sizePts: float) (paragraph: XElement) =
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

let private tryGetShapeName (shape: XElement) =
    let nvName =
        match shape.Name.LocalName with
        | "sp" -> "nvSpPr"
        | "pic" -> "nvPicPr"
        | "graphicFrame" -> "nvGraphicFramePr"
        | _ -> ""

    if String.IsNullOrWhiteSpace nvName then
        None
    else
        let nv = shape.Element(xname pNs nvName)
        if isNull nv then None
        else
            let cNvPr = nv.Element(xname pNs "cNvPr")
            if isNull cNvPr then None else tryGetAttrValue "name" cNvPr

let private formatFontPts (fontPts: float) =
    fontPts.ToString("0.0", Globalization.CultureInfo.InvariantCulture)

let private formatSignedPct (value: float) =
    sprintf "%+.1f%%" value

let private excessPct (actualHeight: int64) (defaultHeight: int64) =
    ((float actualHeight / float defaultHeight) - 1.0) * 100.0

let private autosizeTextPlaceholderInSlide
    (lecturePath: string option)
    (deckMeta: DeckMetaData)
    (slideNumber: int)
    (slidePath: string)
    (rootDir: string)
    (sizes: FontSizes) =

    let slideDoc = XDocument.Load slidePath
    let inheritedTransformSources = getPlaceholderTransformSources slidePath
    let slideWidthEmu, slideHeightEmu = getSlideSizeEmu rootDir

    let defaultTextPts = sizes.TextPts |> Option.defaultValue (float deckMeta.GlobalTextFontSize)
    let candidates = measureTextPlaceholders slideDoc slideWidthEmu slideHeightEmu inheritedTransformSources defaultTextPts

    let originalOverflows =
        candidates
        |> List.filter (fun candidate -> candidate.ContentHeightEmu > candidate.AvailableHeightEmu)

    let maxOriginalExcessPct =
        originalOverflows
        |> List.map (fun candidate -> excessPct candidate.ContentHeightEmu candidate.AvailableHeightEmu)
        |> function
            | [] -> None
            | xs -> Some(List.max xs)

    let adjustedDoc, finalSizes, finalMaxExcessPctOpt, corrected =
        if sizes.ExplicitSlideTextFont || List.isEmpty originalOverflows then
            slideDoc, sizes, maxOriginalExcessPct, false
        else
            let rec loop currentDoc currentTextPts currentSubListPts =
                let currentSizes =
                    { sizes with
                        TextPts = currentTextPts
                        SubListPts = currentSubListPts }
                let currentDefaultTextPts = currentTextPts |> Option.defaultValue defaultTextPts

                let changedText = applyTextFontSizesInSlide rootDir slidePath currentDoc currentSizes
                let currentCandidates =
                    measureTextPlaceholders currentDoc slideWidthEmu slideHeightEmu inheritedTransformSources currentDefaultTextPts

                let currentMaxExcessPctOpt =
                    currentCandidates
                    |> List.map (fun candidate -> excessPct candidate.ContentHeightEmu candidate.AvailableHeightEmu)
                    |> List.filter (fun pct -> pct > 0.0)
                    |> function
                        | [] -> None
                        | xs -> Some(List.max xs)

                match currentMaxExcessPctOpt, currentTextPts with
                | None, _ -> currentDoc, currentSizes, Some 0.0, changedText
                | Some _, None -> currentDoc, currentSizes, currentMaxExcessPctOpt, changedText
                | Some pct, Some textPts when textPts <= textPlaceholderAutosizeMinFontPts ->
                    currentDoc, currentSizes, Some pct, changedText
                | Some _, Some textPts ->
                    let nextTextPts = max textPlaceholderAutosizeMinFontPts (textPts * textPlaceholderAutosizeDecrementFactor)
                    let nextSubListPts = currentSubListPts |> Option.map (fun _ -> implicitSubListPts nextTextPts)
                    let nextDoc = XDocument.Parse(currentDoc.ToString())
                    loop nextDoc (Some nextTextPts) nextSubListPts

            loop slideDoc sizes.TextPts sizes.SubListPts

    let changedTables = applyTableFontSizesInSlide rootDir slidePath adjustedDoc finalSizes
    let changed = corrected || changedTables

    if changed then
        adjustedDoc.Save slidePath

    let statuses =
        candidates
        |> List.filter (fun candidate -> candidate.ContentHeightEmu > candidate.AvailableHeightEmu)
        |> List.map (fun candidate ->
            { PlaceholderName = candidate.PlaceholderName
              OriginalExcessPct = excessPct candidate.ContentHeightEmu candidate.AvailableHeightEmu
              FinalExcessPct = finalMaxExcessPctOpt |> Option.defaultValue 0.0
              FinalTextPts = finalSizes.TextPts |> Option.defaultValue 0.0
              UsedExplicitUserFont = sizes.ExplicitSlideTextFont
              Corrected = corrected })

    changed, statuses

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
                let baseChanged = applyFontSizesInSlide deckMeta slideMdMap slideNum slidePath state.UnzipDir
                let sizes = slideMdMap |> Map.tryFind slideNum |> effectiveFontSizes deckMeta
                let overflowChanged, statuses = autosizeTextPlaceholderInSlide state.SourceData.Deck.DeckMeta.SourceMdPath deckMeta slideNum slidePath state.UnzipDir sizes

                statuses
                |> List.iter (fun status ->
                    let originalText = formatSignedPct status.OriginalExcessPct
                    let finalText = formatSignedPct status.FinalExcessPct
                    let finalSummary =
                        if status.UsedExplicitUserFont then
                            $"user fixed font={formatFontPts status.FinalTextPts}pt"
                        else
                            $"final={finalText} font={formatFontPts status.FinalTextPts}pt"
                    log true $"Text overflow slide {slideNum} {status.PlaceholderName}: original={originalText} {finalSummary}")

                if baseChanged || overflowChanged then
                    log state.Log $"Applied font sizing on slide {slideNum}"

        state
