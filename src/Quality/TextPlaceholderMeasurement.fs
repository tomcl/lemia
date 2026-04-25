module TextPlaceholderMeasurement

open System
open System.Globalization
open System.Windows
open System.Windows.Media
open System.Xml.Linq
open DefaultParameters
open MathMeasurements
open PptxHelpers

let private a14Ns = XNamespace.Get "http://schemas.microsoft.com/office/drawing/2010/main"

type private TextRunMeasurement =
    { Text: string
      FontPts: float
      TypefaceName: string
      Weight: FontWeight
      Style: FontStyle }

let private pointsPerInch = 72.0
let private dipPerInch = 96.0

let private ptToDip (pts: float) =
    pts * dipPerInch / pointsPerInch

let private dipToPt (dip: float) =
    dip * pointsPerInch / dipPerInch

let private emuToPt (emu: int64) =
    float emu * pointsPerInch / 914400.0

let private mathSizeAtPts (fontPts: float) (mathEl: XElement) =
    measureMath fontPts mathEl

let private debugMathMeasurement message =
    if textPlaceholderMathMeasurementDebug then
        printfn "%s" message

let private debugParagraphMeasurement message =
    if textPlaceholderParagraphMeasurementDebug then
        printfn "%s" message

let private tryGetAttrValue (name: string) (el: XElement) =
    let attr = el.Attribute(XName.Get name)
    if isNull attr then None else Some attr.Value

let private debugParagraphMeasurementFor (contextLabel: string option) (paragraph: XElement) message =
    if textPlaceholderParagraphMeasurementDebug then
        let hasMonospaceTypeface =
            seq {
                yield!
                    paragraph.Descendants(xname aNs "rPr")
                    |> Seq.choose (fun rPr ->
                        let latin = rPr.Element(xname aNs "latin")
                        if isNull latin then None else tryGetAttrValue "typeface" latin)

                match paragraph.Element(xname aNs "pPr") with
                | null -> ()
                | pPr ->
                    match pPr.Element(xname aNs "defRPr") with
                    | null -> ()
                    | defRPr ->
                        let latin = defRPr.Element(xname aNs "latin")
                        if not (isNull latin) then
                            match tryGetAttrValue "typeface" latin with
                            | Some face -> yield face
                            | None -> ()
            }
            |> Seq.exists (fun (face: string) ->
                face.Contains("Courier", StringComparison.OrdinalIgnoreCase)
                || face.Contains("Consolas", StringComparison.OrdinalIgnoreCase))

        if hasMonospaceTypeface then
            let prefix = contextLabel |> Option.defaultValue "slide-unknown"
            printfn "[%s] %s" prefix message

let private tryParseInt64 (value: string) =
    match Int64.TryParse value with
    | true, number -> Some number
    | _ -> None

let private paragraphMathContainers (paragraph: XElement) =
    seq {
        yield!
            paragraph.Elements()
            |> Seq.filter (fun el -> el.Name.LocalName = "m" || el.Name.LocalName = "oMath" || el.Name = xname a14Ns "m")

        yield!
            paragraph.Descendants(xname a14Ns "m")
            |> Seq.cast<XElement>
    }
    |> Seq.distinctBy (fun el -> el.ToString(SaveOptions.DisableFormatting))
    |> Seq.toList

let private mathContainerContents (mathContainer: XElement) =
    match mathContainer.Name with
    | name when name = xname a14Ns "m" ->
        mathContainer.Elements()
        |> Seq.filter (fun child -> child.Name.LocalName = "oMath" || child.Name.LocalName = "oMathPara")
        |> Seq.toList
    | _ ->
        [ mathContainer ]

let private isDisplayMathParagraph (paragraph: XElement) =
    let hasMath = paragraphMathContainers paragraph |> List.isEmpty |> not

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

let private tryGetEndParaFontPts (paragraph: XElement) =
    let endParaRPr = paragraph.Element(xname aNs "endParaRPr")

    if isNull endParaRPr then
        None
    else
        match tryGetAttrValue "sz" endParaRPr with
        | Some value ->
            match Int32.TryParse value with
            | true, size when size > 0 -> Some(float size / 100.0)
            | _ -> None
        | None -> None

let private isSyntheticSpacerParagraph (paragraph: XElement) =
    let hasVisibleContent =
        paragraph.Descendants(xname aNs "t")
        |> Seq.exists (fun text -> not (String.IsNullOrWhiteSpace text.Value))
        || paragraph.Descendants() |> Seq.exists (fun el -> el.Name.LocalName = "oMath" || el.Name.LocalName = "m")

    let pPr = paragraph.Element(xname aNs "pPr")
    let hasBuNone = not (isNull pPr) && not (isNull (pPr.Element(xname aNs "buNone")))
    let hasOnlySpacerProps =
        if isNull pPr then
            false
        else
            pPr.Elements()
            |> Seq.map _.Name.LocalName
            |> Set.ofSeq
            |> fun names -> names.IsSubsetOf(set [ "buNone"; "spcAft" ])

    not hasVisibleContent && hasBuNone && hasOnlySpacerProps && (tryGetEndParaFontPts paragraph |> Option.isSome)

let private shouldMeasureParagraph (paragraph: XElement) =
    paragraph.Descendants(xname aNs "t")
    |> Seq.exists (fun text -> not (String.IsNullOrWhiteSpace text.Value))
    || paragraph.Descendants() |> Seq.exists (fun el -> el.Name.LocalName = "oMath" || el.Name.LocalName = "m")
    || isSyntheticSpacerParagraph paragraph

let private normalizeText (text: string) =
    if String.IsNullOrWhiteSpace text then
        ""
    else
        text.Split([| ' '; '\t'; '\r'; '\n' |], StringSplitOptions.RemoveEmptyEntries)
        |> String.concat " "

let private isMonospaceTypeface (typefaceName: string) =
    not (String.IsNullOrWhiteSpace typefaceName)
    && (typefaceName.Contains("Courier", StringComparison.OrdinalIgnoreCase)
        || typefaceName.Contains("Consolas", StringComparison.OrdinalIgnoreCase))

let private measuredRunText (typefaceName: string) (text: string) =
    if isMonospaceTypeface typefaceName then
        text.Replace("\r", "").Replace("\n", "").Replace("\t", "    ")
    else
        normalizeText text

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
        let typefaceName = runTypefaceName fallbackTypeface el
        let text =
            el.Descendants(xname aNs "t")
            |> Seq.map _.Value
            |> String.concat ""
            |> measuredRunText typefaceName

        if text = "" then
            None
        else
            Some
                { Text = text
                  FontPts = runFontPts fallbackPts el
                  TypefaceName = typefaceName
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
              FontPts = fallbackPts
              TypefaceName = fallbackTypeface
              Weight = FontWeights.Normal
              Style = FontStyles.Normal }
    | _ ->
        None

let private paragraphMathSizes (fallbackPts: float) (paragraph: XElement) =
    let mathSizes =
        paragraphMathContainers paragraph
        |> Seq.collect mathContainerContents
        |> Seq.map (fun mathEl ->
            let size = mathSizeAtPts fallbackPts mathEl
            let fallbackText = fallbackPts.ToString("0.0", CultureInfo.InvariantCulture)
            let totalHeightText = size.TotalHeight.ToString("0.0", CultureInfo.InvariantCulture)
            let heightText = size.Height.ToString("0.0", CultureInfo.InvariantCulture)
            let depthText = size.Depth.ToString("0.0", CultureInfo.InvariantCulture)
            debugMathMeasurement $"Math height estimate: font={fallbackText}pt element={mathEl.Name.LocalName} totalHeight={totalHeightText}pt height={heightText}pt depth={depthText}pt"
            size)
        |> Seq.toList

    mathSizes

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

let private paragraphLevelIndex (paragraph: XElement) =
    match paragraph.Element(xname aNs "pPr") with
    | null -> 0
    | pPr ->
        match tryGetAttrValue "lvl" pPr with
        | Some value ->
            match Int32.TryParse value with
            | true, level -> max 0 level
            | _ -> 0
        | None -> 0

let private paragraphLevelPropName (levelIndex: int) =
    $"lvl{levelIndex + 1}pPr"

let private paragraphTextPreview (paragraph: XElement) =
    paragraph.Descendants(xname aNs "t")
    |> Seq.map _.Value
    |> String.concat ""
    |> fun text -> text.Replace("\r", "\\r").Replace("\n", "\\n")

let private paragraphSpacingDebugValue (propName: string) (paragraph: XElement) =
    match paragraph.Element(xname aNs "pPr") with
    | null -> "none"
    | pPr ->
        match pPr.Element(xname aNs propName) with
        | null -> "none"
        | spacing ->
            match spacing.Element(xname aNs "spcPct"), spacing.Element(xname aNs "spcPts") with
            | pct, _ when not (isNull pct) -> tryGetAttrValue "val" pct |> Option.map (fun v -> $"pct:{v}") |> Option.defaultValue "pct:?"
            | _, pts when not (isNull pts) -> tryGetAttrValue "val" pts |> Option.map (fun v -> $"pts:{v}") |> Option.defaultValue "pts:?"
            | _ -> "present"

let private paragraphLineSpacingDebugValue (paragraph: XElement) =
    paragraphSpacingDebugValue "lnSpc" paragraph

let private paragraphFontDebugValue (paragraph: XElement) =
    paragraphFontPts paragraph |> fun pts -> pts.ToString("0.0", CultureInfo.InvariantCulture)

let private paragraphTypefaceDebugValue (paragraph: XElement) =
    paragraphTypeface paragraph

let private paragraphHasBuNone (paragraph: XElement) =
    match paragraph.Element(xname aNs "pPr") with
    | null -> false
    | pPr -> not (isNull (pPr.Element(xname aNs "buNone")))

let private logParagraphMeasurementStart (contextLabel: string option) (index: int) (paragraph: XElement) =
    let preview = paragraphTextPreview paragraph
    let spcBef = paragraphSpacingDebugValue "spcBef" paragraph
    let spcAft = paragraphSpacingDebugValue "spcAft" paragraph
    let lnSpc = paragraphLineSpacingDebugValue paragraph
    let fontPts = paragraphFontDebugValue paragraph
    let typeface = paragraphTypefaceDebugValue paragraph
    let blank = String.IsNullOrWhiteSpace preview
    let syntheticSpacer = isSyntheticSpacerParagraph paragraph
    let buNone = paragraphHasBuNone paragraph
    debugParagraphMeasurementFor contextLabel paragraph $"Paragraph[{index}] start text='{preview}' blank={blank} syntheticSpacer={syntheticSpacer} buNone={buNone} font={fontPts}pt typeface={typeface} lnSpc={lnSpc} spcBef={spcBef} spcAft={spcAft}"

let private logParagraphMeasurementResult (contextLabel: string option) (index: int) (heightPts: float) (lineCount: int) (paragraph: XElement) =
    let preview = paragraphTextPreview paragraph
    let heightText = heightPts.ToString("0.0", CultureInfo.InvariantCulture)
    debugParagraphMeasurementFor contextLabel paragraph $"Paragraph[{index}] result text='{preview}' measuredHeight={heightText}pt lineCount={lineCount}"

let private tryGetTxBodyListStyleLevelProps (txBody: XElement) (levelIndex: int) =
    let lstStyle = txBody.Element(xname aNs "lstStyle")

    if isNull lstStyle then
        None
    else
        match lstStyle.Element(xname aNs (paragraphLevelPropName levelIndex)) with
        | null -> None
        | levelProps -> Some levelProps

let private tryGetMasterBodyStyleLevelProps (inheritedSources: XDocument list) (levelIndex: int) =
    inheritedSources
    |> Seq.tryPick (fun doc ->
        doc.Descendants(xname pNs "txStyles")
        |> Seq.tryPick (fun txStyles ->
            let bodyStyle = txStyles.Element(xname pNs "bodyStyle")

            if isNull bodyStyle then
                None
            else
                match bodyStyle.Element(xname aNs (paragraphLevelPropName levelIndex)) with
                | null -> None
                | levelProps -> Some levelProps))

let private tryResolveParagraphAttrValue (attrName: string) (txBody: XElement) (inheritedSources: XDocument list) (paragraph: XElement) =
    let levelIndex = paragraphLevelIndex paragraph

    [ paragraph.Element(xname aNs "pPr") |> Option.ofObj
      tryGetTxBodyListStyleLevelProps txBody levelIndex
      tryGetMasterBodyStyleLevelProps inheritedSources levelIndex ]
    |> List.tryPick (Option.bind (tryGetAttrValue attrName))

let private paragraphLeftMarginPts (txBody: XElement) (inheritedSources: XDocument list) (paragraph: XElement) =
    tryResolveParagraphAttrValue "marL" txBody inheritedSources paragraph
    |> Option.bind tryParseInt64
    |> Option.defaultValue 0L
    |> emuToPt

let private tryResolveSpacingContainer (propName: string) (txBody: XElement) (inheritedSources: XDocument list) (paragraph: XElement) =
    let levelIndex = paragraphLevelIndex paragraph

    [ paragraph.Element(xname aNs "pPr") |> Option.ofObj
      tryGetTxBodyListStyleLevelProps txBody levelIndex
      tryGetMasterBodyStyleLevelProps inheritedSources levelIndex ]
    |> List.tryPick (fun props ->
        props
        |> Option.bind (fun el ->
            match el.Element(xname aNs propName) with
            | null -> None
            | spacing -> Some spacing))

let private trySpacingValuePts (lineHeightPts: float) (spacing: XElement) =
    let spcPct = spacing.Element(xname aNs "spcPct")
    let spcPts = spacing.Element(xname aNs "spcPts")

    if not (isNull spcPct) then
        tryGetAttrValue "val" spcPct
        |> Option.bind tryParseInt64
        |> Option.map (fun value -> lineHeightPts * float value / 100000.0)
    elif not (isNull spcPts) then
        tryGetAttrValue "val" spcPts
        |> Option.bind tryParseInt64
        |> Option.map (fun value -> float value / 100.0)
    else
        None

let private paragraphSpacingBeforePts (paragraphSpacingLines: float) (lineHeightPts: float) (isFirstParagraph: bool) (txBody: XElement) (inheritedSources: XDocument list) (paragraph: XElement) =
    if isFirstParagraph then
        0.0
    else
        tryResolveSpacingContainer "spcBef" txBody inheritedSources paragraph
        |> Option.bind (trySpacingValuePts lineHeightPts)
        |> Option.defaultValue (paragraphSpacingLines * lineHeightPts)

let private textBodyHorizontalInsetsPts (txBody: XElement) =
    let bodyPr = txBody.Element(xname aNs "bodyPr")

    let insetPts attrName defaultInsetEmu =
        if isNull bodyPr then
            emuToPt defaultInsetEmu
        else
            tryGetAttrValue attrName bodyPr
            |> Option.bind tryParseInt64
            |> Option.defaultValue defaultInsetEmu
            |> emuToPt

    insetPts "lIns" textPlaceholderDefaultLeftInsetEmu
    + insetPts "rIns" textPlaceholderDefaultRightInsetEmu

let textBodyVerticalInsetsPts (txBody: XElement) =
    let bodyPr = txBody.Element(xname aNs "bodyPr")

    let insetPts attrName defaultInsetEmu =
        if isNull bodyPr then
            emuToPt defaultInsetEmu
        else
            tryGetAttrValue attrName bodyPr
            |> Option.bind tryParseInt64
            |> Option.defaultValue defaultInsetEmu
            |> emuToPt

    insetPts "tIns" textPlaceholderDefaultTopInsetEmu
    + insetPts "bIns" textPlaceholderDefaultBottomInsetEmu

let private createFormattedTextForWidthPts (text: string) (runs: TextRunMeasurement list) (paragraph: XElement) (txBody: XElement) (inheritedSources: XDocument list) (availableWidthPts: float) =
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

    let maxTextWidthPts = max 1.0 (availableWidthPts - paragraphLeftMarginPts txBody inheritedSources paragraph)
    formattedText.MaxTextWidth <- ptToDip maxTextWidthPts
    formattedText.MaxTextHeight <- Double.PositiveInfinity
    formattedText

let private measureParagraphHeightAndLineCountPts (lineHeightMultiple: float) (paragraphSpacingLines: float) (availableWidthPts: float) (isFirstParagraph: bool) (txBody: XElement) (inheritedSources: XDocument list) (paragraph: XElement) =
    let maxOrZero values =
        match values with
        | [] -> 0.0
        | xs -> List.max xs

    let measureSyntheticSpacerParagraph () =
        let spacerHeightPts = tryGetEndParaFontPts paragraph |> Option.defaultValue 0.0
        spacerHeightPts, 1

    let measureBlankParagraph () =
        let fallbackPts = paragraphFontPts paragraph
        let fallbackTypeface = paragraphTypeface paragraph
        let typeface = Typeface(FontFamily(fallbackTypeface), paragraphStyle paragraph, paragraphWeight paragraph, FontStretches.Normal)
        let sample = FormattedText("Mg", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, ptToDip fallbackPts, Brushes.Black, 1.0)
        let naturalLineHeightPts = dipToPt sample.Height
        let lineHeightPts = naturalLineHeightPts * lineHeightMultiple
        let paragraphSpacingPts = paragraphSpacingBeforePts paragraphSpacingLines lineHeightPts isFirstParagraph txBody inheritedSources paragraph
        lineHeightPts + paragraphSpacingPts, 1

    let wrappedLineCountAtNaturalLineHeight naturalLineHeightDip lines =
        lines
        |> List.sumBy (fun lineRuns ->
            if List.isEmpty lineRuns then
                1
            else
                let lineText = lineRuns |> List.map _.Text |> String.concat ""
                let wrapped = createFormattedTextForWidthPts lineText lineRuns paragraph txBody inheritedSources availableWidthPts
                wrapped.LineHeight <- naturalLineHeightDip
                max 1 (int (Math.Round(wrapped.Height / naturalLineHeightDip, MidpointRounding.AwayFromZero))))

    let measureWrappedParagraph lineHeightDip lineHeightPts lines =
        lines
        |> List.fold (fun (heightAcc, lineAcc) lineRuns ->
            if List.isEmpty lineRuns then
                heightAcc + lineHeightPts, lineAcc + 1
            else
                let lineText = lineRuns |> List.map _.Text |> String.concat ""
                let wrapped = createFormattedTextForWidthPts lineText lineRuns paragraph txBody inheritedSources availableWidthPts
                wrapped.LineHeight <- lineHeightDip
                let wrappedLineCount = max 1 (int (Math.Round(wrapped.Height / lineHeightDip, MidpointRounding.AwayFromZero)))
                let paragraphHeightPts = float wrappedLineCount * lineHeightPts
                let lineHeightText = lineHeightPts.ToString("0.0", CultureInfo.InvariantCulture)
                let paragraphHeightText = paragraphHeightPts.ToString("0.0", CultureInfo.InvariantCulture)
                let availableWidthText = availableWidthPts.ToString("0.0", CultureInfo.InvariantCulture)
                debugMathMeasurement $"Wrapped line: text='{lineText}' lineHeight={lineHeightText}pt wrappedLineCount={wrappedLineCount} paragraphHeight={paragraphHeightText}pt availableWidth={availableWidthText}pt"
                heightAcc + paragraphHeightPts, lineAcc + wrappedLineCount) (0.0, 0)

    let computeMathAwareLineHeightPts isDisplayMath naturalLineHeightPts naturalAscentPts naturalDescentPts mathHeightPts maxMathHeightPts maxMathDepthPts preliminaryWrappedLineCount =
        if mathHeightPts <= 0.0 then
            naturalLineHeightPts
        elif isDisplayMath then
            max naturalLineHeightPts mathHeightPts
        elif preliminaryWrappedLineCount <= 1 then
            max naturalLineHeightPts (max naturalAscentPts maxMathHeightPts + max naturalDescentPts maxMathDepthPts)
        else
            let currentInlineLineHeightPts = max naturalLineHeightPts (max naturalAscentPts maxMathHeightPts + max naturalDescentPts maxMathDepthPts)
            let currentInlineParagraphHeightPts = currentInlineLineHeightPts * float preliminaryWrappedLineCount
            let allLinesMathParagraphHeightPts = mathHeightPts * float preliminaryWrappedLineCount
            let chosenParagraphHeightPts = min currentInlineParagraphHeightPts allLinesMathParagraphHeightPts
            max naturalLineHeightPts (chosenParagraphHeightPts / float preliminaryWrappedLineCount)

    if isSyntheticSpacerParagraph paragraph then
        measureSyntheticSpacerParagraph ()
    else
        let lines = paragraphLineRuns paragraph
        let runs = lines |> List.collect id
        let fallbackPts = paragraphFontPts paragraph
        let isDisplayMath = isDisplayMathParagraph paragraph

        if List.isEmpty runs then
            measureBlankParagraph ()
        else
            let text = runs |> List.map _.Text |> String.concat ""
            let singleLine = createFormattedTextForWidthPts text runs paragraph txBody inheritedSources 100000.0
            let naturalLineHeightDip = max 0.1 singleLine.Height
            let naturalAscentPts = dipToPt singleLine.Baseline
            let naturalDescentPts = max 0.0 (dipToPt singleLine.Height - naturalAscentPts)
            let mathSizes = paragraphMathSizes fallbackPts paragraph
            let mathHeightPts = mathSizes |> List.map _.TotalHeight |> maxOrZero
            let maxMathHeightPts = mathSizes |> List.map _.Height |> maxOrZero
            let maxMathDepthPts = mathSizes |> List.map _.Depth |> maxOrZero
            let naturalLineHeightPts = dipToPt naturalLineHeightDip
            let preliminaryWrappedLineCount = wrappedLineCountAtNaturalLineHeight naturalLineHeightDip lines
            let mathAwareLineHeightPts =
                computeMathAwareLineHeightPts isDisplayMath naturalLineHeightPts naturalAscentPts naturalDescentPts mathHeightPts maxMathHeightPts maxMathDepthPts preliminaryWrappedLineCount

            let displayMathFactor =
                if isDisplayMath && mathHeightPts <= 0.0 then textPlaceholderDisplayMathLineHeightFactor else 1.0

            let naturalLineHeightText = naturalLineHeightPts.ToString("0.0", CultureInfo.InvariantCulture)
            let naturalAscentText = naturalAscentPts.ToString("0.0", CultureInfo.InvariantCulture)
            let naturalDescentText = naturalDescentPts.ToString("0.0", CultureInfo.InvariantCulture)
            let mathHeightText = mathHeightPts.ToString("0.0", CultureInfo.InvariantCulture)
            let lineHeightMultipleText = lineHeightMultiple.ToString("0.00", CultureInfo.InvariantCulture)
            let displayMathFactorText = displayMathFactor.ToString("0.00", CultureInfo.InvariantCulture)
            debugMathMeasurement $"Paragraph measurement: text='{text}' naturalLineHeight={naturalLineHeightText}pt ascent={naturalAscentText}pt descent={naturalDescentText}pt mathHeight={mathHeightText}pt displayMath={isDisplayMath} wrappedLines={preliminaryWrappedLineCount} lineHeightMultiple={lineHeightMultipleText} displayMathFactor={displayMathFactorText}"

            let lineHeightDip = max 0.1 (ptToDip mathAwareLineHeightPts * lineHeightMultiple * displayMathFactor)
            singleLine.LineHeight <- lineHeightDip
            let lineHeightPts = dipToPt lineHeightDip
            let wrappedHeightPts, lineCount = measureWrappedParagraph lineHeightDip lineHeightPts lines
            let paragraphSpacingPts = paragraphSpacingBeforePts paragraphSpacingLines lineHeightPts isFirstParagraph txBody inheritedSources paragraph
            wrappedHeightPts + paragraphSpacingPts, lineCount

let measureTextBodyHeightAndLineCountPts (lineHeightMultiple: float) (paragraphSpacingLines: float) (availableWidthPts: float) (inheritedSources: XDocument list) (txBody: XElement) =
    let usableWidthPts = max 1.0 (availableWidthPts - textBodyHorizontalInsetsPts txBody)
    let paragraphs =
        txBody.Elements(xname aNs "p")
        |> Seq.filter shouldMeasureParagraph
        |> Seq.toList

    let contextLabel =
        txBody.Ancestors(xname pNs "sp")
        |> Seq.tryHead
        |> Option.bind (fun shape ->
            let nvSpPr = shape.Element(xname pNs "nvSpPr")
            if isNull nvSpPr then None
            else
                let cNvPr = nvSpPr.Element(xname pNs "cNvPr")
                if isNull cNvPr then None else cNvPr.Attribute(XName.Get "name") |> Option.ofObj |> Option.map _.Value)

    paragraphs
    |> List.indexed
    |> List.fold (fun (heightAcc, lineAcc) (index, paragraph) ->
        logParagraphMeasurementStart contextLabel index paragraph
        let heightPts, lines = measureParagraphHeightAndLineCountPts lineHeightMultiple paragraphSpacingLines usableWidthPts (index = 0) txBody inheritedSources paragraph
        logParagraphMeasurementResult contextLabel index heightPts lines paragraph
        let newHeight = heightAcc + heightPts
        let newLines = lineAcc + lines
        let totalHeightText = newHeight.ToString("0.0", CultureInfo.InvariantCulture)
        let usableWidthText = usableWidthPts.ToString("0.0", CultureInfo.InvariantCulture)
        debugParagraphMeasurementFor contextLabel paragraph $"Paragraph[{index}] accumulated totalHeight={totalHeightText}pt totalLines={newLines} usableWidth={usableWidthText}pt"
        newHeight, newLines) (0.0, 0)
