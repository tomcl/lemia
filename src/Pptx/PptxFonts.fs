module PptxFonts

open System
open System.Globalization
open System.IO
open System.Windows
open System.Windows.Media
open System.Xml.Linq
open BuildTypes
open DefaultParameters
open ErrorHandling
open PptxHelpers
open Utilities

type private SlidePaths =
    { RootDir: string
      SlidePath: string }

type private TextPlaceholderId =
    | MainContentId of uint32
    | TitleId of uint32
    | OtherTextId of uint32

type private TextPlaceholderRef =
    { Id: TextPlaceholderId
      Name: string option
      Size: XYSize }

type private FontSizeSet =
    { TextPts: float
      SubListPts: float
      TablePts: float }

type private SlideFontSizing =
    { FontSizes: FontSizeSet
      LineHeightMultiple: float
      ParagraphSpacingLines: float
      ExplicitSlideTextFont: bool }

type private SlideTextModel =
    { SlideDoc: XDocument
      InheritedTransformSources: XDocument list
      SlideSize: XYSize }

type private PlaceholderMeasurement =
    { Placeholder: TextPlaceholderRef
      AvailableHeight: float
      ContentHeight: float
      TotalLineCount: int }

type private BinarySearchBounds =
    { Lower: float
      Upper: float }

type private PlaceholderFontSearchResult =
    { Placeholder: TextPlaceholderRef
      OriginalMeasurement: PlaceholderMeasurement
      LargestFittingBounds: BinarySearchBounds
      LargestSameLineCountBounds: BinarySearchBounds option
      ChosenFontSize: FontSizeSet
      FinalMeasurement: PlaceholderMeasurement
      UsedExplicitUserFont: bool
      Corrected: bool }

type private SlideAutosizeResult =
    { EligiblePlaceholders: TextPlaceholderRef list
      PlaceholderResults: PlaceholderFontSearchResult list
      ChosenUniformFontSize: FontSizeSet option
      Changed: bool }

type private TextRunMeasurement =
    { Text: string
      FontPts: float
      TypefaceName: string
      Weight: FontWeight
      Style: FontStyle }

let private textShapeNames =
    set [ "sp" ]

let private tableShapeNames =
    set [ "graphicFrame" ]

let private subListFontScale = 0.9
let private emuPerInch = 914400.0
let private pointsPerInch = 72.0
let private dipPerInch = 96.0
let private autosizeTolerancePts = 0.05
let private wrapSafetyFraction = 0.02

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

let private readSlideTextModel (paths: SlidePaths) =
    let slideWidthEmu, slideHeightEmu = getSlideSizeEmu paths.RootDir

    { SlideDoc = XDocument.Load paths.SlidePath
      InheritedTransformSources = getPlaceholderTransformSources paths.SlidePath
      SlideSize = XYSize.toXYSize(emuToPt slideWidthEmu, emuToPt slideHeightEmu) }

let private saveSlideTextModel (paths: SlidePaths) (model: SlideTextModel) =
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

let private tryGetTextPlaceholderId (shape: XElement) =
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

let private tryGetUsableBounds (model: SlideTextModel) (shape: XElement) =
    ensurePlaceholderTransformFromInheritance model.InheritedTransformSources shape |> ignore

    match tryGetShapeBounds shape with
    | Some bounds when not (isProbablyBackgroundBounds model.SlideSize bounds) && not (isWhollyInBottomStripBounds model.SlideSize bounds) ->
        Some bounds
    | _ ->
        None

let private shapeSizePts (bounds: ShapeBounds) =
    XYSize.toXYSize(emuToPt bounds.Cx, emuToPt bounds.Cy)

let private isAutosizeEligibleTextPlaceholder (placeholder: TextPlaceholderRef) =
    match placeholder.Id with
    | MainContentId _
    | OtherTextId _ ->
        true
    | TitleId _ ->
        false

let private getTextPlaceholders (model: SlideTextModel) =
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

let private effectiveFontSizes (deckMeta: DeckMetaData) (slideDataOpt: ResolvedOutputSlideData option) =
    let slideMetaOpt = slideDataOpt |> Option.bind _.SlideMeta

    let textPts =
        (if allowExplicitFontSizes then slideMetaOpt else None)
        |> Option.bind (_.TextFontSize >> Option.map float)
        |> Option.orElseWith (fun () -> deckFontSizeOpt deckMeta.GlobalTextFontSize)
        |> Option.defaultValue (float defaultFontSize)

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
          SubListPts = subListPts
          TablePts = tablePts }
      LineHeightMultiple = slideMetaOpt |> Option.bind _.LineHeight |> Option.defaultValue deckMeta.GlobalTextLineHeight
      ParagraphSpacingLines = slideMetaOpt |> Option.bind _.ParagraphSpace |> Option.defaultValue deckMeta.GlobalTextParagraphSpacing
      ExplicitSlideTextFont = slideMetaOpt |> Option.exists (fun meta -> meta.TextFontSize.IsSome) }

let private scaleFontSizeSet (scale: float) (fontSizes: FontSizeSet) =
    { TextPts = fontSizes.TextPts * scale
      SubListPts = fontSizes.SubListPts * scale
      TablePts = fontSizes.TablePts * scale }

let private fontSizesAtTextPts (baseFontSizes: FontSizeSet) (textPts: float) =
    if baseFontSizes.TextPts <= 0.0 then
        { baseFontSizes with TextPts = textPts }
    else
        scaleFontSizeSet (textPts / baseFontSizes.TextPts) baseFontSizes
        |> fun scaled -> { scaled with TextPts = textPts }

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

let private removeParagraphSpacingProp (propName: string) (paragraph: XElement) =
    match paragraph.Element(xname aNs "pPr") with
    | null ->
        false
    | pPr ->
        match pPr.Element(xname aNs propName) with
        | null -> false
        | prop -> prop.Remove(); true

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

let private applyFontSizesToPlaceholder (placeholderId: TextPlaceholderId) (fontSizing: SlideFontSizing) (model: SlideTextModel) =
    match tryFindTextPlaceholderShape placeholderId model with
    | Some shape ->
        match shape.Element(xname pNs "txBody") with
        | null ->
            false
        | txBody ->
            txBody.Elements(xname aNs "p")
            |> Seq.filter (fun paragraph ->
                paragraph.Descendants(xname aNs "t")
                |> Seq.exists (fun text -> not (String.IsNullOrWhiteSpace text.Value)))
            |> Seq.indexed
            |> Seq.fold (fun changed (index, paragraph) ->
                let sizePts =
                    if paragraphLevel paragraph >= 2 then fontSizing.FontSizes.SubListPts
                    else fontSizing.FontSizes.TextPts

                let fontChanged = setParagraphFontSize sizePts paragraph
                let lineSpacingChanged = setParagraphSpacingPct "lnSpc" fontSizing.LineHeightMultiple paragraph
                let beforeSpacingChanged =
                    if index = 0 then removeParagraphSpacingProp "spcBef" paragraph
                    else setParagraphSpacingPct "spcBef" fontSizing.ParagraphSpacingLines paragraph

                fontChanged || lineSpacingChanged || beforeSpacingChanged || changed) false
    | None ->
        false

let private withPlaceholderFontSize (placeholderId: TextPlaceholderId) (fontSizing: SlideFontSizing) (model: SlideTextModel) =
    applyFontSizesToPlaceholder placeholderId fontSizing model |> ignore
    model

let private withPlaceholdersFontSize (placeholderIds: TextPlaceholderId list) (fontSizing: SlideFontSizing) (model: SlideTextModel) =
    placeholderIds |> List.iter (fun placeholderId -> withPlaceholderFontSize placeholderId fontSizing model |> ignore)
    model

let private isEligibleTableShape (model: SlideTextModel) (shape: XElement) =
    let placeholderEligible =
        match tryGetPlaceholderInfo shape with
        | Some placeholderInfo -> isMainContentPlaceholder (Some placeholderInfo)
        | None -> true

    shape.Name.LocalName = "graphicFrame"
    && placeholderEligible
    && (shape.Descendants(xname aNs "tbl") |> Seq.isEmpty |> not)
    && (match tryGetUsableBounds model shape with | Some _ -> true | None -> false)

let private applyTableFontSizes (model: SlideTextModel) (fontSizes: FontSizeSet) =
    slideShapeElements tableShapeNames model.SlideDoc
    |> Seq.filter (isEligibleTableShape model)
    |> Seq.collect (fun shape -> shape.Descendants(xname aNs "tbl"))
    |> Seq.collect (fun table -> table.Descendants(xname aNs "p"))
    |> Seq.fold (fun changed paragraph -> setParagraphFontSize fontSizes.TablePts paragraph || changed) false

let private isVisibleParagraph (paragraph: XElement) =
    paragraph.Descendants(xname aNs "t")
    |> Seq.exists (fun text -> not (String.IsNullOrWhiteSpace text.Value))
    || paragraph.Descendants() |> Seq.exists (fun el -> el.Name.LocalName = "oMath" || el.Name.LocalName = "m")

let private normalizeText (text: string) =
    if String.IsNullOrWhiteSpace text then
        ""
    else
        text.Split([| ' '; '\t'; '\r'; '\n' |], StringSplitOptions.RemoveEmptyEntries)
        |> String.concat " "

let private paragraphFontPts (paragraph: XElement) =
    let runSizes =
        paragraph.Descendants(xname aNs "rPr")
        |> Seq.choose (fun rPr ->
            match tryGetAttrValue "sz" rPr with
            | Some value ->
                match Int32.TryParse value with
                | true, size -> Some(float size / 100.0)
                | _ -> None
            | None ->
                None)
        |> Seq.toList

    let defaultRunSizeOpt =
        let pPr = paragraph.Element(xname aNs "pPr")

        if isNull pPr then
            None
        else
            let defRPr = pPr.Element(xname aNs "defRPr")

            if isNull defRPr then
                None
            else
                match tryGetAttrValue "sz" defRPr with
                | Some value ->
                    match Int32.TryParse value with
                    | true, size -> Some(float size / 100.0)
                    | _ -> None
                | None -> None

    match runSizes, defaultRunSizeOpt with
    | [], Some size -> size
    | [], None -> float defaultFontSize
    | xs, _ -> xs |> List.max

let private paragraphTypeface (paragraph: XElement) =
    let runTypefaceOpt =
        paragraph.Descendants(xname aNs "rPr")
        |> Seq.choose (fun rPr ->
            let latin = rPr.Element(xname aNs "latin")
            if isNull latin then None else tryGetAttrValue "typeface" latin)
        |> Seq.tryHead

    let defaultTypefaceOpt =
        let pPr = paragraph.Element(xname aNs "pPr")

        if isNull pPr then
            None
        else
            let defRPr = pPr.Element(xname aNs "defRPr")

            if isNull defRPr then
                None
            else
                let latin = defRPr.Element(xname aNs "latin")
                if isNull latin then None else tryGetAttrValue "typeface" latin

    runTypefaceOpt
    |> Option.orElse defaultTypefaceOpt
    |> Option.defaultValue "Calibri"

let private runTypefaceName (fallbackTypeface: string) (runLike: XElement) =
    let directRPr = runLike.Element(xname aNs "rPr")

    match directRPr with
    | null -> fallbackTypeface
    | rPr ->
        let latin = rPr.Element(xname aNs "latin")
        if isNull latin then fallbackTypeface
        else tryGetAttrValue "typeface" latin |> Option.defaultValue fallbackTypeface

let private runFontPts (fallbackPts: float) (runLike: XElement) =
    let directRPr = runLike.Element(xname aNs "rPr")

    match directRPr with
    | null -> fallbackPts
    | rPr ->
        match tryGetAttrValue "sz" rPr with
        | Some value ->
            match Int32.TryParse value with
            | true, size -> float size / 100.0
            | _ -> fallbackPts
        | None -> fallbackPts

let private runWeight (runLike: XElement) =
    let directRPr = runLike.Element(xname aNs "rPr")

    match directRPr with
    | null -> FontWeights.Normal
    | rPr when tryGetAttrValue "b" rPr = Some "1" -> FontWeights.Bold
    | _ -> FontWeights.Normal

let private runStyle (runLike: XElement) =
    let directRPr = runLike.Element(xname aNs "rPr")

    match directRPr with
    | null -> FontStyles.Normal
    | rPr when tryGetAttrValue "i" rPr = Some "1" -> FontStyles.Italic
    | _ -> FontStyles.Normal

let private tryMeasureRun (fallbackTypeface: string) (fallbackPts: float) (el: XElement) =
    match el.Name with
    | name when name = xname aNs "r" || name = xname aNs "fld" ->
        let text =
            el.Descendants(xname aNs "t")
            |> Seq.map _.Value
            |> String.concat ""
            |> normalizeText

        if String.IsNullOrWhiteSpace text then
            None
        else
            Some
                { Text = text
                  FontPts = runFontPts fallbackPts el
                  TypefaceName = runTypefaceName fallbackTypeface el
                  Weight = runWeight el
                  Style = runStyle el }
    | _ when el.Name.LocalName = "m" || el.Name.LocalName = "oMath" ->
        let text =
            el.Descendants()
            |> Seq.filter (fun node -> node.Name.LocalName = "t")
            |> Seq.map _.Value
            |> String.concat ""
            |> normalizeText
            |> fun mathText -> if String.IsNullOrWhiteSpace mathText then "M" else mathText

        Some
            { Text = text
              FontPts = fallbackPts * textPlaceholderMathLineHeightFactor
              TypefaceName = fallbackTypeface
              Weight = FontWeights.Normal
              Style = FontStyles.Normal }
    | _ ->
        None

let private paragraphRuns (paragraph: XElement) =
    let fallbackTypeface = paragraphTypeface paragraph
    let fallbackPts = paragraphFontPts paragraph

    paragraph.Elements()
    |> Seq.choose (tryMeasureRun fallbackTypeface fallbackPts)
    |> Seq.toList

let private paragraphLineRuns (paragraph: XElement) =
    let fallbackTypeface = paragraphTypeface paragraph
    let fallbackPts = paragraphFontPts paragraph
    let currentLine = ResizeArray<TextRunMeasurement>()
    let lines = ResizeArray<TextRunMeasurement list>()

    let flushLine () =
        lines.Add(currentLine |> Seq.toList)
        currentLine.Clear()

    paragraph.Elements()
    |> Seq.iter (fun el ->
        if el.Name = xname aNs "br" then
            flushLine ()
        else
            match tryMeasureRun fallbackTypeface fallbackPts el with
            | Some run -> currentLine.Add run
            | None -> ())

    flushLine ()
    lines |> Seq.toList

let private paragraphWeight (paragraph: XElement) =
    let isBold =
        paragraph.Descendants(xname aNs "rPr")
        |> Seq.exists (fun rPr -> tryGetAttrValue "b" rPr = Some "1")

    if isBold then FontWeights.Bold else FontWeights.Normal

let private paragraphStyle (paragraph: XElement) =
    let isItalic =
        paragraph.Descendants(xname aNs "rPr")
        |> Seq.exists (fun rPr -> tryGetAttrValue "i" rPr = Some "1")

    if isItalic then FontStyles.Italic else FontStyles.Normal

let private paragraphIndentPts (paragraph: XElement) =
    let pPr = paragraph.Element(xname aNs "pPr")

    if isNull pPr then
        0.0
    else
        let marL =
            tryGetAttrValue "marL" pPr
            |> Option.bind (fun value ->
                match Int64.TryParse value with
                | true, number -> Some number
                | _ -> None)
            |> Option.defaultValue 0L

        let indent =
            tryGetAttrValue "indent" pPr
            |> Option.bind (fun value ->
                match Int64.TryParse value with
                | true, number -> Some number
                | _ -> None)
            |> Option.defaultValue 0L

        emuToPt (max 0L (marL + indent))

let private paragraphSpacingBeforePts (paragraphSpacingLines: float) (lineHeightPts: float) (isFirstParagraph: bool) =
    if isFirstParagraph then 0.0 else paragraphSpacingLines * lineHeightPts

let private createFormattedText (text: string) (runs: TextRunMeasurement list) (paragraph: XElement) (availableWidthPts: float) =
    let baseRun = runs |> List.head
    let typeface = Typeface(FontFamily(baseRun.TypefaceName), paragraphStyle paragraph, paragraphWeight paragraph, FontStretches.Normal)
    let formattedText = FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, ptToDip baseRun.FontPts, Brushes.Black, 1.0)

    let mutable start = 0

    for run in runs do
        formattedText.SetFontFamily(FontFamily(run.TypefaceName), start, run.Text.Length)
        formattedText.SetFontSize(ptToDip run.FontPts, start, run.Text.Length)
        formattedText.SetFontWeight(run.Weight, start, run.Text.Length)
        formattedText.SetFontStyle(run.Style, start, run.Text.Length)
        start <- start + run.Text.Length

    let maxTextWidthPts = max 1.0 (availableWidthPts - paragraphIndentPts paragraph)
    formattedText.MaxTextWidth <- ptToDip maxTextWidthPts
    formattedText.MaxTextHeight <- Double.PositiveInfinity
    formattedText

let private measureParagraphHeightAndLineCountPts (lineHeightMultiple: float) (paragraphSpacingLines: float) (availableWidthPts: float) (isFirstParagraph: bool) (paragraph: XElement) =
    let lines = paragraphLineRuns paragraph
    let runs = lines |> List.collect id

    if List.isEmpty runs then
        0.0, 0
    else
        let text = runs |> List.map _.Text |> String.concat ""
        let singleLine = createFormattedText text runs paragraph 100000.0
        let naturalLineHeightDip = max 0.1 singleLine.Height
        let displayMathFactor =
            if isDisplayMathParagraph paragraph then textPlaceholderDisplayMathLineHeightFactor else 1.0

        let lineHeightDip = max 0.1 (naturalLineHeightDip * lineHeightMultiple * displayMathFactor)
        singleLine.LineHeight <- lineHeightDip
        let lineHeightPts = dipToPt lineHeightDip
        let wrappedHeightPts, lineCount =
            lines
            |> List.fold (fun (heightAcc, lineAcc) lineRuns ->
                if List.isEmpty lineRuns then
                    heightAcc + lineHeightPts, lineAcc + 1
                else
                    let lineText = lineRuns |> List.map _.Text |> String.concat ""
                    let wrapped = createFormattedText lineText lineRuns paragraph availableWidthPts
                    wrapped.LineHeight <- lineHeightDip
                    let lineHeight = dipToPt wrapped.Height
                    let wrappedLineCount = max 1 (int (Math.Round(wrapped.Height / lineHeightDip, MidpointRounding.AwayFromZero)))
                    heightAcc + lineHeight, lineAcc + wrappedLineCount) (0.0, 0)

        let paragraphSpacingPts = paragraphSpacingBeforePts paragraphSpacingLines lineHeightPts isFirstParagraph
        wrappedHeightPts + paragraphSpacingPts, lineCount

let private measureTextPlaceholder (lineHeightMultiple: float) (paragraphSpacingLines: float) (placeholderId: TextPlaceholderId) (model: SlideTextModel) =
    match tryFindTextPlaceholder placeholderId model, tryFindTextPlaceholderShapeAndBounds placeholderId model with
    | Some placeholder, Some(shape, bounds) ->
        let availableHeight =
            max 1.0 (emuToPt bounds.Cy - emuToPt textPlaceholderDefaultTopInsetEmu - emuToPt textPlaceholderDefaultBottomInsetEmu)

        let contentHeight, lineCount =
            match shape.Element(xname pNs "txBody") with
            | null ->
                0.0, 0
            | txBody ->
                let availableWidthPts = emuToPt bounds.Cx

                txBody.Elements(xname aNs "p")
                |> Seq.filter isVisibleParagraph
                |> Seq.indexed
                |> Seq.map (fun (index, paragraph) -> measureParagraphHeightAndLineCountPts lineHeightMultiple paragraphSpacingLines availableWidthPts (index = 0) paragraph)
                |> Seq.fold (fun (heightAcc, lineAcc) (heightPts, lines) -> heightAcc + heightPts, lineAcc + lines) (0.0, 0)

        { Placeholder = placeholder
          AvailableHeight = availableHeight
          ContentHeight = contentHeight
          TotalLineCount = lineCount }
    | _ ->
        raisePresentationBuildError (UnknownError $"Expected text placeholder {textPlaceholderIdValue placeholderId} to exist in slide measurement.")

let private measureTextPlaceholderAtFontSize (fontSizing: SlideFontSizing) (placeholderId: TextPlaceholderId) (fontSizes: FontSizeSet) (model: SlideTextModel) =
    model
    |> cloneSlideTextModel
    |> withPlaceholderFontSize placeholderId { fontSizing with FontSizes = fontSizes }
    |> measureTextPlaceholder fontSizing.LineHeightMultiple fontSizing.ParagraphSpacingLines placeholderId

let private fitsHeight (measurement: PlaceholderMeasurement) =
    measurement.ContentHeight <= measurement.AvailableHeight

let private excessPct (measurement: PlaceholderMeasurement) =
    ((measurement.ContentHeight / measurement.AvailableHeight) - 1.0) * 100.0

let private binarySearchLastTrue tolerance lower upper predicate =
    let rec loop low high =
        if high - low <= tolerance then
            { Lower = low; Upper = high }
        else
            let mid = (low + high) / 2.0

            if predicate mid then
                loop mid high
            else
                loop low mid

    loop lower upper

let private binarySearchLastSameInt tolerance lower upper valueAt expected =
    let rec loop low high =
        if high - low <= tolerance then
            { Lower = low; Upper = high }
        else
            let mid = (low + high) / 2.0

            if valueAt mid = expected then
                loop mid high
            else
                loop low mid

    loop lower upper

let private findLargestFittingTextPts (minTextPts: float) (maxTextPts: float) (tolerancePts: float) (baseFontSizes: FontSizeSet) (placeholder: TextPlaceholderRef) (model: SlideTextModel) =
    let fitsAt textPts =
        let fontSizing =
            { FontSizes = baseFontSizes
              LineHeightMultiple = textPlaceholderDefaultLineSpacingMultiple
              ParagraphSpacingLines = textPlaceholderDefaultParagraphSpacingLines
              ExplicitSlideTextFont = false }

        measureTextPlaceholderAtFontSize fontSizing placeholder.Id (fontSizesAtTextPts baseFontSizes textPts) model
        |> fitsHeight

    if not (fitsAt minTextPts) then
        { Lower = minTextPts; Upper = minTextPts }
    elif fitsAt maxTextPts then
        { Lower = maxTextPts; Upper = maxTextPts }
    else
        binarySearchLastTrue tolerancePts minTextPts maxTextPts fitsAt

let private findLargestSameLineCountTextPts (fittingTextPts: float) (maxTextPts: float) (tolerancePts: float) (baseFontSizes: FontSizeSet) (placeholder: TextPlaceholderRef) (model: SlideTextModel) =
    let fontSizing =
        { FontSizes = baseFontSizes
          LineHeightMultiple = textPlaceholderDefaultLineSpacingMultiple
          ParagraphSpacingLines = textPlaceholderDefaultParagraphSpacingLines
          ExplicitSlideTextFont = false }

    let baselineLineCount =
        measureTextPlaceholderAtFontSize fontSizing placeholder.Id (fontSizesAtTextPts baseFontSizes fittingTextPts) model
        |> _.TotalLineCount

    let maxLineCount =
        measureTextPlaceholderAtFontSize fontSizing placeholder.Id (fontSizesAtTextPts baseFontSizes maxTextPts) model
        |> _.TotalLineCount

    if maxLineCount <= baselineLineCount || maxTextPts <= fittingTextPts then
        None
    else
        Some(binarySearchLastSameInt tolerancePts fittingTextPts maxTextPts (fun textPts ->
            measureTextPlaceholderAtFontSize fontSizing placeholder.Id (fontSizesAtTextPts baseFontSizes textPts) model
            |> _.TotalLineCount) baselineLineCount)

let private findWrapSafeTextPts (minTextPts: float) (tolerancePts: float) (baseFontSizes: FontSizeSet) (placeholder: TextPlaceholderRef) (model: SlideTextModel) (sameLineBoundsOpt: BinarySearchBounds option) =
    match sameLineBoundsOpt with
    | None ->
        None
    | Some sameLineBounds ->
        let wrapSafeTextPts = sameLineBounds.Upper * (1.0 - wrapSafetyFraction)
        Some(max minTextPts (min sameLineBounds.Lower wrapSafeTextPts))

let private chooseUniformAutosizeFontSize (results: PlaceholderFontSearchResult list) =
    results
    |> List.map _.ChosenFontSize
    |> function
        | [] -> None
        | fontSizes :: rest ->
            rest
            |> List.fold (fun chosen candidate -> if candidate.TextPts < chosen.TextPts then candidate else chosen) fontSizes
            |> Some

let private autosizeSinglePlaceholder (fontSizing: SlideFontSizing) (placeholder: TextPlaceholderRef) (model: SlideTextModel) =
    let originalMeasurement = measureTextPlaceholder fontSizing.LineHeightMultiple fontSizing.ParagraphSpacingLines placeholder.Id model
    let maxTextPts = fontSizing.FontSizes.TextPts
    let minTextPts = min textPlaceholderAutosizeMinFontPts maxTextPts

    if (fontSizing.ExplicitSlideTextFont && allowExplicitFontSizes) || fitsHeight originalMeasurement then
        { Placeholder = placeholder
          OriginalMeasurement = originalMeasurement
          LargestFittingBounds = { Lower = maxTextPts; Upper = maxTextPts }
          LargestSameLineCountBounds = None
          ChosenFontSize = fontSizing.FontSizes
          FinalMeasurement = originalMeasurement
          UsedExplicitUserFont = fontSizing.ExplicitSlideTextFont
          Corrected = false }
    else
        let fittingBounds =
            let fitsAt textPts =
                measureTextPlaceholderAtFontSize fontSizing placeholder.Id (fontSizesAtTextPts fontSizing.FontSizes textPts) model
                |> fitsHeight

            if not (fitsAt minTextPts) then
                { Lower = minTextPts; Upper = minTextPts }
            elif fitsAt maxTextPts then
                { Lower = maxTextPts; Upper = maxTextPts }
            else
                binarySearchLastTrue autosizeTolerancePts minTextPts maxTextPts fitsAt

        let fittingTextPts = fittingBounds.Lower
        let sameLineBounds =
            let baselineLineCount =
                measureTextPlaceholderAtFontSize fontSizing placeholder.Id (fontSizesAtTextPts fontSizing.FontSizes fittingTextPts) model
                |> _.TotalLineCount

            let maxLineCount =
                measureTextPlaceholderAtFontSize fontSizing placeholder.Id (fontSizesAtTextPts fontSizing.FontSizes maxTextPts) model
                |> _.TotalLineCount

            if maxLineCount <= baselineLineCount || maxTextPts <= fittingTextPts then
                None
            else
                Some(binarySearchLastSameInt autosizeTolerancePts fittingTextPts maxTextPts (fun textPts ->
                    measureTextPlaceholderAtFontSize fontSizing placeholder.Id (fontSizesAtTextPts fontSizing.FontSizes textPts) model
                    |> _.TotalLineCount) baselineLineCount)

        let wrapSafeTextPtsOpt = findWrapSafeTextPts minTextPts autosizeTolerancePts fontSizing.FontSizes placeholder model sameLineBounds
        let chosenTextPts = wrapSafeTextPtsOpt |> Option.map (min fittingTextPts) |> Option.defaultValue fittingTextPts
        let chosenFontSize = fontSizesAtTextPts fontSizing.FontSizes chosenTextPts
        let finalMeasurement = measureTextPlaceholderAtFontSize fontSizing placeholder.Id chosenFontSize model

        { Placeholder = placeholder
          OriginalMeasurement = originalMeasurement
          LargestFittingBounds = fittingBounds
          LargestSameLineCountBounds = sameLineBounds
          ChosenFontSize = chosenFontSize
          FinalMeasurement = finalMeasurement
          UsedExplicitUserFont = false
          Corrected = fitsHeight finalMeasurement }

let private autosizeSlideTextPlaceholders (fontSizing: SlideFontSizing) (model: SlideTextModel) =
    let eligiblePlaceholders =
        getTextPlaceholders model
        |> List.filter isAutosizeEligibleTextPlaceholder

    let placeholderResults =
        eligiblePlaceholders
        |> List.map (fun placeholder -> autosizeSinglePlaceholder fontSizing placeholder model)

    let chosenUniformFontSize = chooseUniformAutosizeFontSize placeholderResults

    let finalResults, changed =
        match chosenUniformFontSize with
        | Some uniformFontSize when not fontSizing.ExplicitSlideTextFont && uniformFontSize.TextPts < fontSizing.FontSizes.TextPts - autosizeTolerancePts ->
            let changedText =
                let placeholderIds = eligiblePlaceholders |> List.map _.Id
                withPlaceholdersFontSize placeholderIds { fontSizing with FontSizes = uniformFontSize } model |> ignore
                true

            let results =
                placeholderResults
                |> List.map (fun result ->
                    let finalMeasurement = measureTextPlaceholderAtFontSize fontSizing result.Placeholder.Id uniformFontSize model

                    { result with
                        ChosenFontSize = uniformFontSize
                        FinalMeasurement = finalMeasurement
                        Corrected = fitsHeight finalMeasurement })

            results, changedText
        | Some uniformFontSize ->
            let results =
                placeholderResults
                |> List.map (fun result ->
                    let finalMeasurement = measureTextPlaceholderAtFontSize fontSizing result.Placeholder.Id uniformFontSize model

                    { result with
                        ChosenFontSize = uniformFontSize
                        FinalMeasurement = finalMeasurement
                        Corrected = fitsHeight finalMeasurement })

            results, false
        | None ->
            [], false

    { EligiblePlaceholders = eligiblePlaceholders
      PlaceholderResults = finalResults
      ChosenUniformFontSize = chosenUniformFontSize
      Changed = changed }

let private formatFontPts (fontPts: float) =
    fontPts.ToString("0.0", CultureInfo.InvariantCulture)

let private formatSignedPct (value: float) =
    sprintf "%+.1f%%" value

let private formatBoundsPts (bounds: BinarySearchBounds) =
    $"[{formatFontPts bounds.Lower}, {formatFontPts bounds.Upper}]pt"

let private formatBoundsPtsOpt (boundsOpt: BinarySearchBounds option) =
    match boundsOpt with
    | Some bounds -> formatBoundsPts bounds
    | None -> "n/a"

let private applyFontSizingInSlide (deckMeta: DeckMetaData) (slideMdMap: Map<int, ResolvedOutputSlideData>) (slideNumber: int) (paths: SlidePaths) =
    let fontSizing =
        slideMdMap
        |> Map.tryFind slideNumber
        |> effectiveFontSizes deckMeta

    let model = readSlideTextModel paths

    let baseTextChanged =
        getTextPlaceholders model
        |> List.filter isAutosizeEligibleTextPlaceholder
        |> List.map _.Id
        |> fun placeholderIds ->
            placeholderIds
            |> List.fold (fun changed placeholderId -> applyFontSizesToPlaceholder placeholderId fontSizing model || changed) false

    let baseTableChanged = applyTableFontSizes model fontSizing.FontSizes
    let autosizeResult = autosizeSlideTextPlaceholders fontSizing model
    let changed = baseTextChanged || baseTableChanged || autosizeResult.Changed

    if changed then
        saveSlideTextModel paths model

    autosizeResult, changed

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
                        | true, number -> Some(number, path)
                        | _ -> None
                    else
                        None)
                |> Array.sortBy fst

            for slideNumber, slidePath in slideFiles do
                let slidePaths =
                    { RootDir = state.UnzipDir
                      SlidePath = slidePath }

                let autosizeResult, changed = applyFontSizingInSlide deckMeta slideMdMap slideNumber slidePaths

                autosizeResult.PlaceholderResults
                |> List.filter (fun result -> not (fitsHeight result.OriginalMeasurement))
                |> List.iter (fun result ->
                    let placeholderName = result.Placeholder.Name |> Option.defaultValue "content placeholder"
                    let originalText = formatSignedPct (excessPct result.OriginalMeasurement)
                    let finalText = formatSignedPct (excessPct result.FinalMeasurement)
                    let finalSummary =
                        if result.UsedExplicitUserFont then
                            $"user fixed font={formatFontPts result.ChosenFontSize.TextPts}pt"
                        else
                            $"final={finalText} font={formatFontPts result.ChosenFontSize.TextPts}pt"

                    log true $"Text overflow slide {slideNumber} {placeholderName}: original={originalText} {finalSummary}"

                    if textPlaceholderAutosizeDebug then
                        log true $"Text overflow diagnostic slide {slideNumber} {placeholderName}: fit={formatBoundsPts result.LargestFittingBounds} cliff={formatBoundsPtsOpt result.LargestSameLineCountBounds} originalLines={result.OriginalMeasurement.TotalLineCount} finalLines={result.FinalMeasurement.TotalLineCount} chosen={formatFontPts result.ChosenFontSize.TextPts}pt")

                if changed then
                    log state.Log $"Applied font sizing on slide {slideNumber}"

        state
