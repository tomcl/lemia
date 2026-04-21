module TextPlaceholderMeasurement

open System
open System.Globalization
open System.Windows
open System.Windows.Media
open System.Xml.Linq
open DefaultParameters
open PptxHelpers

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

let private tryGetAttrValue (name: string) (el: XElement) =
    let attr = el.Attribute(XName.Get name)
    if isNull attr then None else Some attr.Value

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

        float (max 0L (marL + indent)) * pointsPerInch / 914400.0

let private paragraphSpacingBeforePts (paragraphSpacingLines: float) (lineHeightPts: float) (isFirstParagraph: bool) =
    if isFirstParagraph then 0.0 else paragraphSpacingLines * lineHeightPts

let private createFormattedTextForWidthPts (text: string) (runs: TextRunMeasurement list) (paragraph: XElement) (availableWidthPts: float) =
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
        let singleLine = createFormattedTextForWidthPts text runs paragraph 100000.0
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
                    let wrapped = createFormattedTextForWidthPts lineText lineRuns paragraph availableWidthPts
                    wrapped.LineHeight <- lineHeightDip
                    let lineHeight = dipToPt wrapped.Height
                    let wrappedLineCount = max 1 (int (Math.Round(wrapped.Height / lineHeightDip, MidpointRounding.AwayFromZero)))
                    heightAcc + lineHeight, lineAcc + wrappedLineCount) (0.0, 0)

        let paragraphSpacingPts = paragraphSpacingBeforePts paragraphSpacingLines lineHeightPts isFirstParagraph
        wrappedHeightPts + paragraphSpacingPts, lineCount

let measureTextBodyHeightAndLineCountPts (lineHeightMultiple: float) (paragraphSpacingLines: float) (availableWidthPts: float) (txBody: XElement) =
    txBody.Elements(xname aNs "p")
    |> Seq.filter isVisibleParagraph
    |> Seq.indexed
    |> Seq.map (fun (index, paragraph) -> measureParagraphHeightAndLineCountPts lineHeightMultiple paragraphSpacingLines availableWidthPts (index = 0) paragraph)
    |> Seq.fold (fun (heightAcc, lineAcc) (heightPts, lines) -> heightAcc + heightPts, lineAcc + lines) (0.0, 0)
