module TextPlaceholderMeasurement

open System
open System.Globalization
open System.Windows
open System.Windows.Media
open System.Xml.Linq
open DefaultParameters
open MathMeasurements
open PptxHelpers
open TextPlaceholderLayout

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

let private mathContainerContents (mathContainer: XElement) =
    match mathContainer.Name with
    | name when name = xname a14Ns "m" ->
        mathContainer.Elements()
        |> Seq.filter (fun child -> child.Name.LocalName = "oMath" || child.Name.LocalName = "oMathPara")
        |> Seq.toList
    | _ ->
        [ mathContainer ]

let private typefaceNameForFontKind = function
    | Body -> "Calibri"
    | Monospace -> "Consolas"

let private textRunFromLayoutRun (run: LayoutRun) =
    { Text = run.Text
      FontPts = run.FontPts
      TypefaceName = typefaceNameForFontKind run.FontKind
      Weight = if run.Bold then FontWeights.Bold else FontWeights.Normal
      Style = if run.Italic then FontStyles.Italic else FontStyles.Normal }

let private paragraphMathSizes (paragraph: LayoutParagraph) =
    let fallbackPts = paragraph.EffectiveFontPts

    let mathSizes =
        mathElements paragraph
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
    typefaceNameForFontKind paragraph.EffectiveFontKind

let private paragraphHasBuNone (paragraph: XElement) =
    match paragraph.Element(xname aNs "pPr") with
    | null -> false
    | pPr -> not (isNull (pPr.Element(xname aNs "buNone")))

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

    insetPts "tIns" textPlaceholderDefaultTopInsetEmu
    + insetPts "bIns" textPlaceholderDefaultBottomInsetEmu

let private spacingToPts (lineHeightPts: float) = function
    | LineUnits units -> units * lineHeightPts
    | Points points -> points

let private createFormattedTextForWidthPts (text: string) (runs: TextRunMeasurement list) (leftMarginPts: float) (availableWidthPts: float) =
    let baseRun = runs |> List.head
    let typeface = Typeface(FontFamily(baseRun.TypefaceName), baseRun.Style, baseRun.Weight, FontStretches.Normal)
    let formattedText = FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, ptToDip baseRun.FontPts, Brushes.Black, 1.0)

    let mutable start = 0

    for run in runs do
        formattedText.SetFontFamily(FontFamily(run.TypefaceName), start, run.Text.Length)
        formattedText.SetFontSize(ptToDip run.FontPts, start, run.Text.Length)
        formattedText.SetFontWeight(run.Weight, start, run.Text.Length)
        formattedText.SetFontStyle(run.Style, start, run.Text.Length)
        start <- start + run.Text.Length

    let maxTextWidthPts = max 1.0 (availableWidthPts - leftMarginPts)
    formattedText.MaxTextWidth <- ptToDip maxTextWidthPts
    formattedText.MaxTextHeight <- Double.PositiveInfinity
    formattedText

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
        let typeface = Typeface(FontFamily(typefaceNameForFontKind paragraph.EffectiveFontKind), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal)
        let sample = FormattedText("Mg", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, ptToDip paragraph.EffectiveFontPts, Brushes.Black, 1.0)
        let naturalLineHeightPts = dipToPt sample.Height
        let lineHeightPts = naturalLineHeightPts * lineHeightMultiple
        let paragraphSpacingPts = spacingToPts lineHeightPts paragraph.SpacingBefore
        lineHeightPts + paragraphSpacingPts, 1

    let wrappedLineCountAtNaturalLineHeight naturalLineHeightDip lines =
        lines
        |> List.sumBy (fun lineRuns ->
            if List.isEmpty lineRuns then
                1
            else
                let lineText = lineRuns |> List.map _.Text |> String.concat ""
                let wrapped = createFormattedTextForWidthPts lineText lineRuns paragraph.LeftMarginPts availableWidthPts
                wrapped.LineHeight <- naturalLineHeightDip
                max 1 (int (Math.Round(wrapped.Height / naturalLineHeightDip, MidpointRounding.AwayFromZero))))

    let measureWrappedParagraph lineHeightDip lineHeightPts lines =
        lines
        |> List.fold (fun (heightAcc, lineAcc) lineRuns ->
            if List.isEmpty lineRuns then
                heightAcc + lineHeightPts, lineAcc + 1
            else
                let lineText = lineRuns |> List.map _.Text |> String.concat ""
                let wrapped = createFormattedTextForWidthPts lineText lineRuns paragraph.LeftMarginPts availableWidthPts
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

    if paragraph.Kind = SyntheticSpacer then
        measureSyntheticSpacerParagraph ()
    else
        let lines = paragraph.Lines |> List.map (fun line -> line.Runs |> List.map textRunFromLayoutRun)
        let runs = lines |> List.collect id
        let isDisplayMath = paragraph.Kind = DisplayMath

        if List.isEmpty runs then
            measureBlankParagraph ()
        else
            let text = runs |> List.map _.Text |> String.concat ""
            let singleLine = createFormattedTextForWidthPts text runs paragraph.LeftMarginPts 100000.0
            let naturalLineHeightDip = max 0.1 singleLine.Height
            let naturalAscentPts = dipToPt singleLine.Baseline
            let naturalDescentPts = max 0.0 (dipToPt singleLine.Height - naturalAscentPts)
            let mathSizes = paragraphMathSizes paragraph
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
            let paragraphSpacingPts = spacingToPts lineHeightPts paragraph.SpacingBefore
            wrappedHeightPts + paragraphSpacingPts, lineCount

let measureTextBodyHeightAndLineCountPts (resolveParagraphFontPts: ResolveParagraphFontPts) (lineHeightMultiple: float) (paragraphSpacingLines: float) (availableWidthPts: float) (inheritedSources: XDocument list) (txBody: XElement) =
    let layout = createTextBodyLayout resolveParagraphFontPts paragraphSpacingLines availableWidthPts inheritedSources txBody

    layout.Paragraphs
    |> List.indexed
    |> List.fold (fun (heightAcc, lineAcc) (index, paragraph) ->
        logParagraphMeasurementStart layout.ContextLabel index paragraph
        let heightPts, lines = measureParagraphHeightAndLineCountPts lineHeightMultiple layout.UsableWidthPts paragraph
        logParagraphMeasurementResult layout.ContextLabel index heightPts lines paragraph
        let newHeight = heightAcc + heightPts
        let newLines = lineAcc + lines
        let totalHeightText = newHeight.ToString("0.0", CultureInfo.InvariantCulture)
        let usableWidthText = layout.UsableWidthPts.ToString("0.0", CultureInfo.InvariantCulture)
        debugParagraphMeasurementFor layout.ContextLabel paragraph.Source $"Paragraph[{index}] accumulated totalHeight={totalHeightText}pt totalLines={newLines} usableWidth={usableWidthText}pt"
        newHeight, newLines) (0.0, 0)
