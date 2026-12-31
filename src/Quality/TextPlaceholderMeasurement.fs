module TextPlaceholderMeasurement

// Measures how much vertical space a text placeholder's content occupies given a
// `SlideFontSizing`. Delegates to `TextPlaceholderLayout` for paragraph extraction,
// `TextMeasurer` for per-line metrics, and `MathMeasurements` for OMML math. Output drives
// the autosize binary searches in `DeckQualityCorrect`. Also handles `@@`-marker spacer
// paragraph replacement (`replaceUserSpacingMarkersInSlide`).

open System
open System.Globalization
open System.Xml.Linq
open DefaultParameters
open MathMeasurements
open PptxHelpers
open TextMeasurer
open TextPlaceholderLayout
open XmlHelpers

let private a14Ns = XNamespace.Get "http://schemas.microsoft.com/office/drawing/2010/main"

let private pointsPerInch = 72.0

let private emuToPt (emu: int64) =
    float emu * pointsPerInch / 914400.0

let private mathSizeAtPts (isInline: bool) (fontPts: float) (mathEl: XElement) =
    measureMath isInline fontPts mathEl

let private debugMathMeasurement message =
    if debugDefaults.MathMeasurement then
        printfn "%s" message

let private debugParagraphMeasurement message =
    if debugDefaults.ParagraphMeasurement then
        printfn "%s" message

let private debugParagraphMeasurementFor (contextLabel: string option) (paragraph: XElement) message =
    if debugDefaults.ParagraphMeasurement then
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

let private mathContainerContents (mathContainer: XElement) =
    match mathContainer.Name with
    | name when name = xname a14Ns "m" ->
        mathContainer.Elements()
        |> Seq.filter (fun child -> child.Name.LocalName = "oMath" || child.Name.LocalName = "oMathPara")
        |> Seq.toList
    | _ ->
        [ mathContainer ]

let private measurementRunFromLayoutRun (run: LayoutRun) : MeasurementRun =
    { Text = run.Text
      FontPts = run.FontPts
      FontKind = run.FontKind
      Bold = run.Bold
      Italic = run.Italic }

let private paragraphMathSizes (paragraph: LayoutParagraph) =
    let fallbackPts = paragraph.EffectiveFontPts
    let isInline =
        paragraph.Source.Elements(xname aNs "r")
        |> Seq.exists (fun run -> run.Value.Trim() <> "")

    let mathSizes =
        mathElements paragraph
        |> Seq.collect mathContainerContents
        |> Seq.map (fun mathEl ->
            let size = mathSizeAtPts isInline fallbackPts mathEl
            let fallbackText = fallbackPts.ToString("0.0", CultureInfo.InvariantCulture)
            let totalHeightText = size.TotalHeight.ToString("0.0", CultureInfo.InvariantCulture)
            let heightText = size.Height.ToString("0.0", CultureInfo.InvariantCulture)
            let depthText = size.Depth.ToString("0.0", CultureInfo.InvariantCulture)
            debugMathMeasurement $"Math height estimate: font={fallbackText}pt element={mathEl.Name.LocalName} totalHeight={totalHeightText}pt height={heightText}pt depth={depthText}pt"
            size)
        |> Seq.toList

    mathSizes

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

let private paragraphFontDebugValue (paragraph: LayoutParagraph) =
    paragraph.EffectiveFontPts.ToString("0.0", CultureInfo.InvariantCulture)

let private paragraphTypefaceDebugValue (paragraph: LayoutParagraph) =
    TextMeasurer.typefaceNameForFontKind paragraph.EffectiveFontKind

let private logParagraphMeasurementStart (contextLabel: string option) (index: int) (paragraph: LayoutParagraph) =
    let preview = paragraphTextPreview paragraph.Source
    let spcBef = paragraphSpacingDebugValue "spcBef" paragraph.Source
    let spcAft = paragraphSpacingDebugValue "spcAft" paragraph.Source
    let lnSpc = paragraphLineSpacingDebugValue paragraph.Source
    let fontPts = paragraphFontDebugValue paragraph
    let typeface = paragraphTypefaceDebugValue paragraph
    let blank = String.IsNullOrWhiteSpace preview
    let syntheticSpacer = paragraph.Kind = SyntheticSpacer
    let buNone = paragraphHasBuNone paragraph.Source
    debugParagraphMeasurementFor contextLabel paragraph.Source $"Paragraph[{index}] start text='{preview}' blank={blank} syntheticSpacer={syntheticSpacer} buNone={buNone} font={fontPts}pt typeface={typeface} lnSpc={lnSpc} spcBef={spcBef} spcAft={spcAft}"

let private logParagraphMeasurementResult (contextLabel: string option) (index: int) (heightPts: float) (lineCount: int) (paragraph: LayoutParagraph) =
    let preview = paragraphTextPreview paragraph.Source
    let heightText = heightPts.ToString("0.0", CultureInfo.InvariantCulture)
    debugParagraphMeasurementFor contextLabel paragraph.Source $"Paragraph[{index}] result text='{preview}' measuredHeight={heightText}pt lineCount={lineCount}"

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

    insetPts "tIns" textPlaceholderInsetsEmu.Top
    + insetPts "bIns" textPlaceholderInsetsEmu.Bottom

let private spacingToPts (lineHeightPts: float) = function
    | LineUnits units -> units * lineHeightPts
    | Points points -> points

let private measureParagraphHeightAndLineCountPts (lineHeightMultiple: float) (availableWidthPts: float) (paragraph: LayoutParagraph) =
    let maxOrZero values =
        match values with
        | [] -> 0.0
        | xs -> List.max xs

    let measureSyntheticSpacerParagraph () =
        // Synthetic spacers contribute their requested gap to height but do not count
        // as content lines — autosize's same-line-count cliff search must see them as
        // pure vertical padding, not real wrapped lines.
        let spacerHeightPts = paragraph.SpacerHeight |> Option.map (spacingToPts paragraph.EffectiveFontPts) |> Option.defaultValue 0.0
        spacerHeightPts, 0

    let measureBlankParagraph () =
        let metrics = measureFontMetrics paragraph.EffectiveFontKind paragraph.EffectiveFontPts
        let lineHeightPts = metrics.LineHeightPts * lineHeightMultiple
        let paragraphSpacingPts = spacingToPts lineHeightPts paragraph.SpacingBefore
        lineHeightPts + paragraphSpacingPts, 1

    let wrappedLineCountForLines lineStepPts (lines: MeasurementRun list list) =
        lines
        |> List.sumBy (fun lineRuns ->
            (measureWrappedBlock lineRuns paragraph.LeftMarginPts availableWidthPts lineStepPts).LineCount)

    let measureWrappedParagraph lineHeightPts lines =
        ((0.0, 0), lines)
        ||> List.fold (fun (heightAcc, lineAcc) lineRuns ->
            let block = measureWrappedBlock lineRuns paragraph.LeftMarginPts availableWidthPts lineHeightPts
            let lineText = lineRuns |> List.map _.Text |> String.concat ""
            let lineHeightText = lineHeightPts.ToString("0.0", CultureInfo.InvariantCulture)
            let paragraphHeightText = block.HeightPts.ToString("0.0", CultureInfo.InvariantCulture)
            let availableWidthText = availableWidthPts.ToString("0.0", CultureInfo.InvariantCulture)
            debugMathMeasurement $"Wrapped line: text='{lineText}' lineHeight={lineHeightText}pt wrappedLineCount={block.LineCount} paragraphHeight={paragraphHeightText}pt availableWidth={availableWidthText}pt"
            heightAcc + block.HeightPts, lineAcc + block.LineCount)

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

    if paragraph.Kind = SyntheticSpacer then
        measureSyntheticSpacerParagraph ()
    else
        let lines = paragraph.Lines |> List.map (fun line -> line.Runs |> List.map measurementRunFromLayoutRun)
        let runs = lines |> List.collect id
        let isDisplayMath = paragraph.Kind = DisplayMath

        if List.isEmpty runs then
            measureBlankParagraph ()
        else
            let singleLineMetrics = measureSingleLineMetrics runs
            let naturalLineHeightPts = max 0.1 singleLineMetrics.LineHeightPts
            let naturalAscentPts = singleLineMetrics.AscentPts
            let naturalDescentPts = singleLineMetrics.DescentPts
            let mathSizes = paragraphMathSizes paragraph
            let mathHeightPts = mathSizes |> List.map _.TotalHeight |> maxOrZero
            let maxMathHeightPts = mathSizes |> List.map _.Height |> maxOrZero
            let maxMathDepthPts = mathSizes |> List.map _.Depth |> maxOrZero
            let preliminaryWrappedLineCount = wrappedLineCountForLines naturalLineHeightPts lines
            let mathAwareLineHeightPts =
                computeMathAwareLineHeightPts isDisplayMath naturalLineHeightPts naturalAscentPts naturalDescentPts mathHeightPts maxMathHeightPts maxMathDepthPts preliminaryWrappedLineCount

            let displayMathFactor =
                if isDisplayMath && mathHeightPts <= 0.0 then textPlaceholderDisplayMathLineHeightFactor else 1.0

            let text = runs |> List.map _.Text |> String.concat ""
            let naturalLineHeightText = naturalLineHeightPts.ToString("0.0", CultureInfo.InvariantCulture)
            let naturalAscentText = naturalAscentPts.ToString("0.0", CultureInfo.InvariantCulture)
            let naturalDescentText = naturalDescentPts.ToString("0.0", CultureInfo.InvariantCulture)
            let mathHeightText = mathHeightPts.ToString("0.0", CultureInfo.InvariantCulture)
            let lineHeightMultipleText = lineHeightMultiple.ToString("0.00", CultureInfo.InvariantCulture)
            let displayMathFactorText = displayMathFactor.ToString("0.00", CultureInfo.InvariantCulture)
            debugMathMeasurement $"Paragraph measurement: text='{text}' naturalLineHeight={naturalLineHeightText}pt ascent={naturalAscentText}pt descent={naturalDescentText}pt mathHeight={mathHeightText}pt displayMath={isDisplayMath} wrappedLines={preliminaryWrappedLineCount} lineHeightMultiple={lineHeightMultipleText} displayMathFactor={displayMathFactorText}"

            let lineHeightPts = max 0.1 (mathAwareLineHeightPts * lineHeightMultiple * displayMathFactor)
            let wrappedHeightPts, lineCount = measureWrappedParagraph lineHeightPts lines
            let paragraphSpacingPts = spacingToPts lineHeightPts paragraph.SpacingBefore
            wrappedHeightPts + paragraphSpacingPts, lineCount

let measureTextBodyHeightAndLineCountPts (resolveParagraphFontPts: ResolveParagraphFontPts) (lineHeightMultiple: float) (paragraphSpacingLines: float) (bulletSpacingFraction: float) (availableWidthPts: float) (inheritedSources: XDocument list) (txBody: XElement) =
    let layout = createTextBodyLayout resolveParagraphFontPts paragraphSpacingLines bulletSpacingFraction availableWidthPts inheritedSources txBody

    let indexedParagraphs = layout.Paragraphs |> List.indexed
    ((0.0, 0), indexedParagraphs)
    ||> List.fold (fun (heightAcc, lineAcc) (index, paragraph) ->
        logParagraphMeasurementStart layout.ContextLabel index paragraph
        let heightPts, lines = measureParagraphHeightAndLineCountPts lineHeightMultiple layout.UsableWidthPts paragraph
        logParagraphMeasurementResult layout.ContextLabel index heightPts lines paragraph
        let newHeight = heightAcc + heightPts
        let newLines = lineAcc + lines
        let totalHeightText = newHeight.ToString("0.0", CultureInfo.InvariantCulture)
        let usableWidthText = layout.UsableWidthPts.ToString("0.0", CultureInfo.InvariantCulture)
        debugParagraphMeasurementFor layout.ContextLabel paragraph.Source $"Paragraph[{index}] accumulated totalHeight={totalHeightText}pt totalLines={newLines} usableWidth={usableWidthText}pt"
        newHeight, newLines)
