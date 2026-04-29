module PptxFonts

open System
open System.Globalization
open System.IO
open System.Xml.Linq
open BuildTypes
open DefaultParameters
open ErrorHandling
open PptxHelpers
open TextPlaceholderLayout
open TextPlaceholderMeasurement
open Utilities

let private a14Ns = XNamespace.Get "http://schemas.microsoft.com/office/drawing/2010/main"

type SlidePaths =
    { RootDir: string
      SlidePath: string }

type TextPlaceholderId =
    | MainContentId of uint32
    | TitleId of uint32
    | OtherTextId of uint32

type TextPlaceholderRef =
    { Id: TextPlaceholderId
      Name: string option
      Size: XYSize }

type FontSizeSet =
    { TextPts: float
      CodePts: float
      SubListPts: float
      TablePts: float }

type SlideFontSizing =
    { FontSizes: FontSizeSet
      LineHeightMultiple: float
      ParagraphSpacingLines: float
      ExplicitSlideTextFont: bool }

type SlideTextModel =
    { SlideDoc: XDocument
      InheritedTransformSources: XDocument list
      SlideSize: XYSize
      DebugLabel: string option }

type PlaceholderMeasurement =
    { Placeholder: TextPlaceholderRef
      AvailableHeight: float
      ContentHeight: float
      TotalLineCount: int }

type BinarySearchBounds =
    { Lower: float
      Upper: float }

type PlaceholderFontSearchResult =
    { Placeholder: TextPlaceholderRef
      OriginalMeasurement: PlaceholderMeasurement
      LargestFittingBounds: BinarySearchBounds
      LargestSameLineCountBounds: BinarySearchBounds option
      ChosenFontSize: FontSizeSet
      FinalMeasurement: PlaceholderMeasurement
      UsedExplicitUserFont: bool
      Corrected: bool }

type SlideAutosizeResult =
    { EligiblePlaceholders: TextPlaceholderRef list
      PlaceholderResults: PlaceholderFontSearchResult list
      ChosenUniformFontSize: FontSizeSet option
      Changed: bool }

let private textShapeNames =
    set [ "sp" ]

let private tableShapeNames =
    set [ "graphicFrame" ]

let private subListFontScale = 0.9
let private emuPerInch = 914400.0
let private pointsPerInch = 72.0
let private dipPerInch = 96.0


let private implicitSubListPts (textPts: float) =
    textPts * subListFontScale

let private emuToPt (emu: int64) =
    float emu * pointsPerInch / emuPerInch

let private ptToDip (pts: float) =
    pts * dipPerInch / pointsPerInch

let private dipToPt (dip: float) =
    dip * pointsPerInch / dipPerInch

let private tryGetAttrValue (name: string) (el: XElement) =
    let attr = el.Attribute(XName.Get name)
    if isNull attr then None else Some attr.Value

let readSlideTextModel (paths: SlidePaths) =
    let slideWidthEmu, slideHeightEmu = getSlideSizeEmu paths.RootDir

    { SlideDoc = XDocument.Load paths.SlidePath
      InheritedTransformSources = getPlaceholderTransformSources paths.SlidePath
      SlideSize = XYSize.toXYSize(emuToPt slideWidthEmu, emuToPt slideHeightEmu)
      DebugLabel = Some(Path.GetFileNameWithoutExtension paths.SlidePath) }

let saveSlideTextModel (paths: SlidePaths) (model: SlideTextModel) =
    model.SlideDoc.Save paths.SlidePath

let private cloneSlideTextModel (model: SlideTextModel) =
    { model with SlideDoc = XDocument.Parse(model.SlideDoc.ToString()) }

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

        if isNull nv then
            None
        else
            let cNvPr = nv.Element(xname pNs "cNvPr")

            if isNull cNvPr then None else tryGetAttrValue "name" cNvPr

let private tryGetShapeNumericId (shape: XElement) =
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

        if isNull nv then
            None
        else
            let cNvPr = nv.Element(xname pNs "cNvPr")

            if isNull cNvPr then
                None
            else
                match tryGetAttrValue "id" cNvPr with
                | Some value ->
                    match UInt32.TryParse value with
                    | true, shapeId -> Some shapeId
                    | _ -> None
                | None ->
                    None

let tryGetTextPlaceholderId (shape: XElement) =
    match tryGetShapeNumericId shape, tryGetPlaceholderInfo shape with
    | Some shapeId, Some { Type = Some "title" }
    | Some shapeId, Some { Type = Some "ctrTitle" }
    | Some shapeId, Some { Type = Some "subTitle" } ->
        Some(TitleId shapeId)
    | Some _shapeId, Some { Type = Some "ftr" }
    | Some _shapeId, Some { Type = Some "sldNum" }
    | Some _shapeId, Some { Type = Some "dt" } ->
        None
    | Some shapeId, Some _ ->
        Some(MainContentId shapeId)
    | Some shapeId, None ->
        Some(OtherTextId shapeId)
    | _ ->
        None

let private textPlaceholderIdValue placeholderId =
    match placeholderId with
    | MainContentId value
    | TitleId value
    | OtherTextId value ->
        value

let private isProbablyBackgroundBounds (slideSize: XYSize) (bounds: ShapeBounds) =
    let x = emuToPt bounds.X
    let y = emuToPt bounds.Y
    let width = emuToPt bounds.Cx
    let height = emuToPt bounds.Cy

    x <= 0.0
    && y <= 0.0
    && width >= (slideSize.X * 0.9)
    && height >= (slideSize.Y * 0.9)

let private isWhollyInBottomStripBounds (slideSize: XYSize) (bounds: ShapeBounds) =
    let y = emuToPt bounds.Y
    let height = emuToPt bounds.Cy
    let stripTop = slideSize.Y * float (100L - bottomStripPct) / 100.0

    y >= stripTop && y + height <= slideSize.Y

let private hasVisibleText (shape: XElement) =
    shape.Descendants(xname aNs "t")
    |> Seq.exists (fun text -> not (String.IsNullOrWhiteSpace text.Value))
    || shape.Descendants() |> Seq.exists (fun el -> el.Name.LocalName = "oMath" || el.Name.LocalName = "m")

let private isVisibleParagraph (paragraph: XElement) =
    paragraph.Descendants(xname aNs "t")
    |> Seq.exists (fun text -> not (String.IsNullOrWhiteSpace text.Value))
    || paragraph.Descendants() |> Seq.exists (fun el -> el.Name.LocalName = "oMath" || el.Name.LocalName = "m")

let private tryGetUsableBounds (model: SlideTextModel) (shape: XElement) =
    ensurePlaceholderTransformFromInheritance model.InheritedTransformSources shape |> ignore

    match tryGetShapeBounds shape with
    | Some bounds when not (isProbablyBackgroundBounds model.SlideSize bounds) && not (isWhollyInBottomStripBounds model.SlideSize bounds) ->
        Some bounds
    | _ ->
        None

let private shapeSizePts (bounds: ShapeBounds) =
    XYSize.toXYSize(emuToPt bounds.Cx, emuToPt bounds.Cy)

let isAutosizeEligibleTextPlaceholder (placeholder: TextPlaceholderRef) =
    match placeholder.Id with
    | MainContentId _
    | OtherTextId _ ->
        true
    | TitleId _ ->
        false

let getTextPlaceholders (model: SlideTextModel) =
    slideShapeElements textShapeNames model.SlideDoc
    |> Seq.choose (fun shape ->
        match tryGetTextPlaceholderId shape, hasVisibleText shape, tryGetUsableBounds model shape with
        | Some placeholderId, true, Some bounds ->
            Some
                { Id = placeholderId
                  Name = tryGetShapeName shape |> Option.filter (String.IsNullOrWhiteSpace >> not)
                  Size = shapeSizePts bounds }
        | _ ->
            None)
    |> Seq.toList

let private isDisplayMathParagraph (paragraph: XElement) =
    let hasMath =
        paragraph.Elements()
        |> Seq.exists (fun el -> el.Name.LocalName = "m" || el.Name.LocalName = "oMath")

    let hasNonMathVisibleText =
        paragraph.Elements()
        |> Seq.exists (fun el ->
            match el.Name with
            | name when name = xname aNs "r" || name = xname aNs "fld" ->
                el.Descendants(xname aNs "t")
                |> Seq.exists (fun text -> not (String.IsNullOrWhiteSpace text.Value))
            | _ ->
                false)

    hasMath && not hasNonMathVisibleText

let private tryFindTextPlaceholder (placeholderId: TextPlaceholderId) (model: SlideTextModel) =
    getTextPlaceholders model
    |> List.tryFind (fun placeholder -> placeholder.Id = placeholderId)

let private tryFindTextPlaceholderShape (placeholderId: TextPlaceholderId) (model: SlideTextModel) =
    slideShapeElements textShapeNames model.SlideDoc
    |> Seq.tryFind (fun shape ->
        match tryGetTextPlaceholderId shape with
        | Some candidateId -> candidateId = placeholderId
        | None -> false)

let private tryFindTextPlaceholderShapeAndBounds (placeholderId: TextPlaceholderId) (model: SlideTextModel) =
    match tryFindTextPlaceholderShape placeholderId model with
    | Some shape ->
        tryGetUsableBounds model shape
        |> Option.map (fun bounds -> shape, bounds)
    | None ->
        None

let getOrderedAutosizeEligibleTextPlaceholders (model: SlideTextModel) =
    getTextPlaceholders model
    |> List.filter isAutosizeEligibleTextPlaceholder
    |> List.choose (fun placeholder ->
        tryFindTextPlaceholderShapeAndBounds placeholder.Id model
        |> Option.map (fun (_, bounds) -> placeholder, bounds.X))
    |> List.sortBy snd
    |> List.map fst

let private deckFontSizeOpt (points: int) =
    if points > 0 then Some(float points) else None

let private globalSubListPts (deckMeta: DeckMetaData) =
    match deckFontSizeOpt deckMeta.GlobalTextSubListFontSize, deckFontSizeOpt deckMeta.GlobalTextFontSize with
    | Some points, _ ->
        points
    | None, Some points ->
        implicitSubListPts points
    | None, None ->
        implicitSubListPts (float defaultFontSize)

let effectiveFontSizes (deckMeta: DeckMetaData) (slideDataOpt: ResolvedOutputSlideData option) =
    let slideMetaOpt = slideDataOpt |> Option.bind _.SlideMeta

    let textPts =
        (if allowExplicitFontSizes then slideMetaOpt else None)
        |> Option.bind (_.TextFontSize >> Option.map float)
        |> Option.orElseWith (fun () -> deckFontSizeOpt deckMeta.GlobalTextFontSize)
        |> Option.defaultValue (float defaultFontSize)

    let codePts =
        slideMetaOpt
        |> Option.bind (_.CodeFontSize >> Option.map float)
        |> Option.orElseWith (fun () -> deckFontSizeOpt deckMeta.GlobalCodeFontSize)
        |> Option.defaultValue (float defaultCodeFontSize)

    let subListPts =
        match slideMetaOpt |> Option.bind _.TextFontSize with
        | Some points -> implicitSubListPts (float points)
        | None -> globalSubListPts deckMeta

    let tablePts =
        slideMetaOpt
        |> Option.bind (_.TableFontSize >> Option.map float)
        |> Option.orElseWith (fun () -> deckFontSizeOpt deckMeta.GlobalTableFontSize)
        |> Option.defaultValue (float deckDefaults.GlobalTableFontSize)

    { FontSizes =
        { TextPts = textPts
          CodePts = codePts
          SubListPts = subListPts
          TablePts = tablePts }
      LineHeightMultiple = slideMetaOpt |> Option.bind _.LineHeight |> Option.defaultValue deckMeta.GlobalTextLineHeight
      ParagraphSpacingLines = slideMetaOpt |> Option.bind _.ParagraphSpace |> Option.defaultValue deckMeta.GlobalTextParagraphSpacing
      ExplicitSlideTextFont = slideMetaOpt |> Option.exists (fun meta -> meta.TextFontSize.IsSome) }

let private scaleFontSizeSet (scale: float) (fontSizes: FontSizeSet) =
    { TextPts = fontSizes.TextPts * scale
      CodePts = fontSizes.CodePts * scale
      SubListPts = fontSizes.SubListPts * scale
      TablePts = fontSizes.TablePts * scale }

let fontSizesAtTextPts (baseFontSizes: FontSizeSet) (textPts: float) =
    if baseFontSizes.TextPts <= 0.0 then
        { baseFontSizes with TextPts = textPts }
    else
        scaleFontSizeSet (textPts / baseFontSizes.TextPts) baseFontSizes
        |> fun scaled -> { scaled with TextPts = textPts }

let fontSizingWithFontSizes (baseFontSizing: SlideFontSizing) (fontSizes: FontSizeSet) =
    let spacingScale =
        if baseFontSizing.FontSizes.TextPts <= 0.0 then
            1.0
        else
            fontSizes.TextPts / baseFontSizing.FontSizes.TextPts

    { baseFontSizing with
        FontSizes = fontSizes
        ParagraphSpacingLines = baseFontSizing.ParagraphSpacingLines * spacingScale }

let fontSizingAtTextPts (baseFontSizing: SlideFontSizing) (textPts: float) =
    fontSizesAtTextPts baseFontSizing.FontSizes textPts
    |> fontSizingWithFontSizes baseFontSizing

let private roundFontPtsForWriteback (points: float) =
    Math.Round(points, 1, MidpointRounding.AwayFromZero)

let private pptxFontSizeUnits (points: float) =
    int (Math.Round(roundFontPtsForWriteback points * 100.0, MidpointRounding.AwayFromZero))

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

let private spacingPctValue (lineFraction: float) =
    int (Math.Round(lineFraction * 100000.0, MidpointRounding.AwayFromZero))

let private spacingPtsValue (points: float) =
    int (Math.Round(max 0.0 points * 100.0, MidpointRounding.AwayFromZero))

let private getOrCreateParagraphProps (paragraph: XElement) =
    match paragraph.Element(xname aNs "pPr") with
    | null ->
        let pPr = XElement(xname aNs "pPr")
        paragraph.AddFirst pPr
        pPr
    | pPr ->
        pPr

let private getOrCreateDefaultRunProps (paragraph: XElement) =
    let pPr = getOrCreateParagraphProps paragraph

    match pPr.Element(xname aNs "defRPr") with
    | null ->
        let defRPr = XElement(xname aNs "defRPr")
        pPr.Add defRPr
        defRPr
    | defRPr ->
        defRPr

let private addParagraphPropInSchemaOrder (pPr: XElement) (child: XElement) =
    let laterChildNames =
        set [
            match child.Name.LocalName with
            | "lnSpc" ->
                "spcBef"
                "spcAft"
            | "spcBef" ->
                "spcAft"
            | _ -> ()
            "buClrTx"
            "buClr"
            "buSzTx"
            "buSzPct"
            "buSzPts"
            "buFontTx"
            "buFont"
            "buNone"
            "buAutoNum"
            "buChar"
            "buBlip"
            "tabLst"
            "defRPr"
            "extLst"
        ]

    match pPr.Elements() |> Seq.tryFind (fun el -> laterChildNames.Contains el.Name.LocalName) with
    | Some nextEl ->
        nextEl.AddBeforeSelf child
    | None ->
        pPr.Add child

let private setParagraphSpacingPct (propName: string) (lineFraction: float) (paragraph: XElement) =
    let pPr = getOrCreateParagraphProps paragraph
    let prop = pPr.Element(xname aNs propName)
    let pctValue = spacingPctValue lineFraction

    let setPct (container: XElement) =
        container.Elements() |> Seq.toList |> List.iter (fun el -> el.Remove())
        container.Add(XElement(xname aNs "spcPct", XAttribute(XName.Get "val", pctValue)))

    match prop with
    | null ->
        let container = XElement(xname aNs propName)
        setPct container
        addParagraphPropInSchemaOrder pPr container
        true
    | existing ->
        let before = existing.ToString(SaveOptions.DisableFormatting)
        setPct existing
        existing.ToString(SaveOptions.DisableFormatting) <> before

let private setParagraphSpacingPts (propName: string) (points: float) (paragraph: XElement) =
    let pPr = getOrCreateParagraphProps paragraph
    let prop = pPr.Element(xname aNs propName)
    let ptsValue = spacingPtsValue points

    let setPts (container: XElement) =
        container.Elements() |> Seq.toList |> List.iter (fun el -> el.Remove())
        container.Add(XElement(xname aNs "spcPts", XAttribute(XName.Get "val", ptsValue)))

    match prop with
    | null ->
        let container = XElement(xname aNs propName)
        setPts container
        addParagraphPropInSchemaOrder pPr container
        true
    | existing ->
        let before = existing.ToString(SaveOptions.DisableFormatting)
        setPts existing
        existing.ToString(SaveOptions.DisableFormatting) <> before

let private removeParagraphSpacingProp (propName: string) (paragraph: XElement) =
    match paragraph.Element(xname aNs "pPr") with
    | null ->
        false
    | pPr ->
        match pPr.Element(xname aNs propName) with
        | null -> false
        | prop -> prop.Remove(); true

let private setParagraphFontSize (sizePts: float) (paragraph: XElement) =
    let defaultRunChanged =
        paragraph
        |> getOrCreateDefaultRunProps
        |> setSizeAttr sizePts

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

    defaultRunChanged || runChanged || endParaChanged

let private makeDisplayMathSpacerParagraph (spacingPts: float) =
    let spacingValue = spacingPtsValue spacingPts
    let spacerSize = 100

    XElement(
        xname aNs "p",
        XElement(
            xname aNs "pPr",
            XElement(
                xname aNs "spcAft",
                XElement(
                    xname aNs "spcPts",
                    XAttribute(XName.Get "val", spacingValue)
                )
            ),
            XElement(xname aNs "buNone")
        ),
        XElement(
            xname aNs "endParaRPr",
            XAttribute(XName.Get "sz", spacerSize)
        )
    )

let private isDisplayMathOnlyParagraph (paragraph: XElement) =
    let hasMath = paragraph.Descendants(xname a14Ns "m") |> Seq.isEmpty |> not
                  || paragraph.Descendants() |> Seq.exists (fun el -> el.Name.LocalName = "oMath" || el.Name.LocalName = "m")

    let hasVisibleText =
        paragraph.Descendants(xname aNs "t")
        |> Seq.exists (fun text -> not (String.IsNullOrWhiteSpace text.Value))

    hasMath && not hasVisibleText

let private isDisplayMathSpacerParagraph (paragraph: XElement) =
    let hasVisibleText =
        paragraph.Descendants(xname aNs "t")
        |> Seq.exists (fun text -> not (String.IsNullOrWhiteSpace text.Value))

    not hasVisibleText
    && (paragraph.Descendants(xname a14Ns "m") |> Seq.isEmpty)

let private insertDisplayMathSpacerParagraphs (fontSizing: SlideFontSizing) (txBody: XElement) =
    let spacingPts = fontSizing.FontSizes.TextPts * fontSizing.ParagraphSpacingLines
    let paragraphs = txBody.Elements(xname aNs "p") |> Seq.toList

    let hasSyntheticSpacerBefore (paragraph: XElement) =
        match paragraph.ElementsBeforeSelf() |> Seq.tryLast with
        | Some previous -> isSyntheticSpacerParagraph previous
        | None -> false

    let hasSyntheticSpacerAfter (paragraph: XElement) =
        match paragraph.ElementsAfterSelf() |> Seq.tryHead with
        | Some next -> isSyntheticSpacerParagraph next
        | None -> false

    paragraphs
    |> List.fold (fun changed paragraph ->
        if isDisplayMathOnlyParagraph paragraph then
            let beforeChanged =
                if hasSyntheticSpacerBefore paragraph then
                    false
                else
                    paragraph.AddBeforeSelf(makeDisplayMathSpacerParagraph spacingPts)
                    true

            let afterChanged =
                if hasSyntheticSpacerAfter paragraph then
                    false
                else
                    paragraph.AddAfterSelf(makeDisplayMathSpacerParagraph spacingPts)
                    true

            beforeChanged || afterChanged || changed
        else
            changed) false

let private isEligibleTableShape (model: SlideTextModel) (shape: XElement) =
    let placeholderEligible =
        match tryGetPlaceholderInfo shape with
        | Some placeholderInfo -> isMainContentPlaceholder (Some placeholderInfo)
        | None -> true

    shape.Name.LocalName = "graphicFrame"
    && placeholderEligible
    && (shape.Descendants(xname aNs "tbl") |> Seq.isEmpty |> not)
    && (match tryGetUsableBounds model shape with | Some _ -> true | None -> false)

let applyTableFontSizes (model: SlideTextModel) (fontSizes: FontSizeSet) =
    slideShapeElements tableShapeNames model.SlideDoc
    |> Seq.filter (isEligibleTableShape model)
    |> Seq.collect (fun shape -> shape.Descendants(xname aNs "tbl"))
    |> Seq.collect (fun table -> table.Descendants(xname aNs "p"))
    |> Seq.fold (fun changed paragraph -> setParagraphFontSize fontSizes.TablePts paragraph || changed) false

let private resolveParagraphFontPts (fontSizing: SlideFontSizing) (kind: LayoutParagraphKind) (levelIndex: int) =
    match kind with
    | Code
    | BlockQuote -> fontSizing.FontSizes.CodePts
    | _ when levelIndex >= 2 -> fontSizing.FontSizes.SubListPts
    | _ -> fontSizing.FontSizes.TextPts

/// Writes our computed `spcBef` value explicitly. We always emit an absolute value (spcPts
/// for Points, spcPct for LineUnits, including zero) instead of removing the element when
/// the value is zero — the slide master's bodyStyle carries an inherited `<a:spcBef
/// val="20000"/>` (20 % of line height) on every level, and a missing element on the
/// paragraph lets that inheritance through. Measurement assumes our value is authoritative,
/// so render must match by overriding inheritance even at zero.
let private applyNormalizedSpacingBefore (paragraph: XElement) (spacing: LayoutSpacing) =
    match spacing with
    | Points points -> setParagraphSpacingPts "spcBef" (max 0.0 points) paragraph
    | LineUnits units -> setParagraphSpacingPct "spcBef" (max 0.0 units) paragraph

let private applyNormalizedParagraphFormatting (fontSizing: SlideFontSizing) (txBody: XElement) =
    let layout = createTextBodyLayout (resolveParagraphFontPts fontSizing) fontSizing.ParagraphSpacingLines 100000.0 [] txBody

    layout.Paragraphs
    |> List.fold (fun changed paragraph ->
        match paragraph.Kind with
        | SyntheticSpacer ->
            changed
        | _ ->
            let fontChanged = setParagraphFontSize paragraph.EffectiveFontPts paragraph.Source
            let lineSpacingChanged = setParagraphSpacingPct "lnSpc" fontSizing.LineHeightMultiple paragraph.Source
            let beforeSpacingChanged = applyNormalizedSpacingBefore paragraph.Source paragraph.SpacingBefore
            let afterSpacingChanged = removeParagraphSpacingProp "spcAft" paragraph.Source
            fontChanged || lineSpacingChanged || beforeSpacingChanged || afterSpacingChanged || changed) false

/// Builds a synthetic spacer paragraph carrying the requested vertical gap.
/// The gap is always written as `spcAft` in absolute points so PowerPoint's render and our
/// measurement agree: `spcPct` would render against the spacer's own 1pt line height (~1.2pt
/// of gap) while measurement scales it against `TextPts`, producing a large discrepancy.
/// LineUnits are converted to points using the current text font size at substitution time.
let private makeUserSpacerParagraph (spacing: LayoutSpacing) (textPtsForLineUnits: float) =
    let spacerSize = 100
    let pPr = XElement(xname aNs "pPr")

    let spacingPts =
        match spacing with
        | Points points -> points
        | LineUnits units -> units * textPtsForLineUnits

    pPr.Add(
        XElement(
            xname aNs "spcAft",
            XElement(
                xname aNs "spcPts",
                XAttribute(XName.Get "val", spacingPtsValue spacingPts)
            )
        )
    )

    pPr.Add(XElement(xname aNs "buNone"))

    XElement(
        xname aNs "p",
        pPr,
        XElement(
            xname aNs "endParaRPr",
            XAttribute(XName.Get "sz", spacerSize)
        )
    )

type private ParagraphBlock =
    { Paragraphs: XElement list }

type private ParagraphBlockKind =
    | OrdinaryBlock
    | BulletBlock of key: string
    | SpecialBlock of key: string

let private tryGetAttrValueLocal (name: string) (el: XElement) =
    let attr = el.Attribute(XName.Get name)
    if isNull attr then None else Some attr.Value

let private paragraphPropKey (paragraph: XElement) =
    let pPr = paragraph.Element(xname aNs "pPr")

    if isNull pPr then
        ""
    else
        let attrs =
            pPr.Attributes()
            |> Seq.map (fun attr -> attr.Name.LocalName + "=" + attr.Value)
            |> Seq.sort

        let children =
            pPr.Elements()
            |> Seq.map (fun el ->
                let attrText =
                    el.Attributes()
                    |> Seq.map (fun attr -> attr.Name.LocalName + "=" + attr.Value)
                    |> Seq.sort
                    |> String.concat ";"

                if String.IsNullOrWhiteSpace attrText then el.Name.LocalName
                else el.Name.LocalName + "[" + attrText + "]")
            |> Seq.sort

        Seq.append attrs children |> String.concat "|"

let private paragraphTypefaceKey (paragraph: XElement) =
    paragraph.Descendants(xname aNs "rPr")
    |> Seq.choose (fun rPr ->
        let latin = rPr.Element(xname aNs "latin")
        if isNull latin then None else tryGetAttrValueLocal "typeface" latin)
    |> Seq.distinct
    |> Seq.sort
    |> String.concat ","

let private isSpecialBlockParagraph (paragraph: XElement) =
    let pPr = paragraph.Element(xname aNs "pPr")

    let hasNonDefaultIndentation =
        if isNull pPr then
            false
        else
            let attrDiffersFromZero name =
                match tryGetAttrValueLocal name pPr with
                | Some value when value <> "0" -> true
                | _ -> false

            attrDiffersFromZero "marL"
            || attrDiffersFromZero "indent"
            || attrDiffersFromZero "lvl"

    let isMonospaceFace (face: string) =
        not (String.IsNullOrWhiteSpace face)
        && (face.Contains("Courier", StringComparison.OrdinalIgnoreCase)
            || face.Contains("Consolas", StringComparison.OrdinalIgnoreCase))

    let defaultTypefaceMonospace =
        if isNull pPr then
            false
        else
            match pPr.Element(xname aNs "defRPr") with
            | null -> false
            | defRPr ->
                let latin = defRPr.Element(xname aNs "latin")
                if isNull latin then
                    false
                else
                    tryGetAttrValueLocal "typeface" latin
                    |> Option.exists isMonospaceFace

    let allRunsMonospace =
        let runs =
            paragraph.Elements()
            |> Seq.filter (fun el -> el.Name = xname aNs "r" || el.Name = xname aNs "fld")
            |> Seq.toList

        not (List.isEmpty runs)
        && runs
           |> List.forall (fun run ->
               match run.Element(xname aNs "rPr") with
               | null -> false
               | rPr ->
                   let latin = rPr.Element(xname aNs "latin")
                   if isNull latin then
                       false
                   else
                       tryGetAttrValueLocal "typeface" latin
                       |> Option.exists isMonospaceFace)

    let hasNoBullet = not (isNull pPr) && not (isNull (pPr.Element(xname aNs "buNone")))

    // Match the discriminator in TextPlaceholderLayout.paragraphFontKind: a paragraph counts
    // as a monospace block only when defRPr carries the typeface (our substituted handled-
    // language code) or when Pandoc emitted it as a no-bullet fenced block whose every run
    // is monospace. Inline `code` runs in mixed prose paragraphs do not qualify.
    let hasMonospaceTypeface = defaultTypefaceMonospace || (hasNoBullet && allRunsMonospace)

    hasNonDefaultIndentation || hasMonospaceTypeface

let private paragraphBlockKind (paragraph: XElement) =
    if isBulletParagraph paragraph then
        BulletBlock(paragraphPropKey paragraph)
    elif isSpecialBlockParagraph paragraph then
        SpecialBlock(paragraphPropKey paragraph + "|font=" + paragraphTypefaceKey paragraph)
    else
        OrdinaryBlock

let private paragraphBlocksFromTxBody (txBody: XElement) =
    let paragraphs =
        txBody.Elements(xname aNs "p")
        |> Seq.filter (fun paragraph -> shouldMeasureParagraph paragraph && not (isSyntheticSpacerParagraph paragraph))
        |> Seq.toList

    let rec loop currentKind currentParagraphs acc remainingParagraphs =
        match remainingParagraphs with
        | [] ->
            match currentParagraphs with
            | [] -> List.rev acc
            | _ -> List.rev ({ Paragraphs = List.rev currentParagraphs } :: acc)
        | paragraph :: restParagraphs ->
            let nextKind = paragraphBlockKind paragraph

            match currentParagraphs with
            | [] ->
                loop nextKind [ paragraph ] acc restParagraphs
            | _ when currentKind = nextKind && nextKind <> OrdinaryBlock ->
                loop nextKind (paragraph :: currentParagraphs) acc restParagraphs
            | _ ->
                let nextAcc = { Paragraphs = List.rev currentParagraphs } :: acc
                loop nextKind [ paragraph ] nextAcc restParagraphs

    loop OrdinaryBlock [] [] paragraphs

/// Walks every text body in the slide, replacing any paragraph whose only text equals one of the
/// given marker GUIDs with a synthetic spacer paragraph carrying the requested LineUnits gap.
/// `textPts` is the slide's effective body font size used to convert LineUnits to absolute
/// points for the spacer's `spcAft`. Returns true when at least one marker was replaced.
let replaceUserSpacingMarkersInSlide (markers: (string * decimal) list) (textPts: float) (model: SlideTextModel) =
    if List.isEmpty markers then
        false
    else
        let markerMap = markers |> Map.ofList
        let mutable changed = false

        let allParagraphs =
            model.SlideDoc.Descendants(xname pNs "txBody")
            |> Seq.collect (fun txBody -> txBody.Elements(xname aNs "p"))
            |> Seq.toList

        for paragraph in allParagraphs do
            let texts =
                paragraph.Descendants(xname aNs "t")
                |> Seq.map _.Value
                |> Seq.toList

            match texts with
            | [ singleText ] ->
                match Map.tryFind singleText markerMap with
                | Some lineUnits ->
                    let spacer = makeUserSpacerParagraph (LineUnits(float lineUnits)) textPts
                    paragraph.ReplaceWith spacer
                    changed <- true
                | None -> ()
            | _ -> ()

        changed

let applyFontSizesToPlaceholder (placeholderId: TextPlaceholderId) (fontSizing: SlideFontSizing) (model: SlideTextModel) =
    match tryFindTextPlaceholderShape placeholderId model with
    | Some shape ->
        match shape.Element(xname pNs "txBody") with
        | null ->
            false
        | txBody ->
            let displayMathSpacerChanged = insertDisplayMathSpacerParagraphs fontSizing txBody
            let normalizedFormattingChanged = applyNormalizedParagraphFormatting fontSizing txBody
            displayMathSpacerChanged || normalizedFormattingChanged
    | None ->
        false

let withPlaceholderFontSize (placeholderId: TextPlaceholderId) (fontSizing: SlideFontSizing) (model: SlideTextModel) =
    applyFontSizesToPlaceholder placeholderId fontSizing model |> ignore
    model

let withPlaceholdersFontSize (placeholderIds: TextPlaceholderId list) (fontSizing: SlideFontSizing) (model: SlideTextModel) =
    placeholderIds |> List.iter (fun placeholderId -> withPlaceholderFontSize placeholderId fontSizing model |> ignore)
    model

let measureTextPlaceholder (fontSizing: SlideFontSizing) (placeholderId: TextPlaceholderId) (model: SlideTextModel) =
    match tryFindTextPlaceholder placeholderId model, tryFindTextPlaceholderShapeAndBounds placeholderId model with
    | Some placeholder, Some(shape, bounds) ->
        let contentHeight, lineCount, verticalInsetsPts =
            match shape.Element(xname pNs "txBody") with
            | null ->
                0.0, 0, emuToPt textPlaceholderDefaultTopInsetEmu + emuToPt textPlaceholderDefaultBottomInsetEmu
            | txBody ->
                let contentHeight, lineCount = measureTextBodyHeightAndLineCountPts (resolveParagraphFontPts fontSizing) fontSizing.LineHeightMultiple fontSizing.ParagraphSpacingLines (emuToPt bounds.Cx) model.InheritedTransformSources txBody
                contentHeight, lineCount, textBodyVerticalInsetsPts txBody

        let availableHeight =
            max 1.0 (emuToPt bounds.Cy - verticalInsetsPts)

        { Placeholder = placeholder
          AvailableHeight = availableHeight
          ContentHeight = contentHeight
          TotalLineCount = lineCount }
    | _ ->
        raisePresentationBuildError (UnknownError $"Expected text placeholder {textPlaceholderIdValue placeholderId} to exist in slide measurement.")

let measureTextPlaceholderAtFontSize (fontSizing: SlideFontSizing) (placeholderId: TextPlaceholderId) (fontSizes: FontSizeSet) (model: SlideTextModel) =
    measureTextPlaceholder (fontSizingWithFontSizes fontSizing fontSizes) placeholderId model



