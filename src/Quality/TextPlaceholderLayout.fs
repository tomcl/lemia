module TextPlaceholderLayout

// Layout primitives for measuring text placeholders: paragraph kind classification
// (text/code/block-quote/synthetic-spacer), run extraction with bold/italic/font-kind
// resolution, indent and inset accounting, and inherited spacing properties from slide
// masters. Pure XML reading — no mutation. Consumed by `TextPlaceholderMeasurement` to
// build the per-paragraph layout shape that drives sizing.

open System
open System.Xml.Linq
open DefaultParameters
open PptxHelpers
open XmlHelpers

let private a14Ns = XNamespace.Get "http://schemas.microsoft.com/office/drawing/2010/main"

let private pointsPerInch = 72.0

let private emuToPt (emu: int64) =
    float emu * pointsPerInch / 914400.0

type LayoutFontKind =
    | Body
    | Monospace

type LayoutSpacing =
    | LineUnits of float
    | Points of float

type LayoutRun =
    { Text: string
      FontPts: float
      FontKind: LayoutFontKind
      Bold: bool
      Italic: bool
      MathXml: XElement option }

type LayoutLine =
    { Runs: LayoutRun list }

type LayoutParagraphKind =
    | Ordinary
    | Code
    | BlockQuote
    | DisplayMath
    | SyntheticSpacer

type LayoutParagraph =
    { Source: XElement
      Kind: LayoutParagraphKind
      IsBullet: bool
      LevelIndex: int
      LeftMarginPts: float
      EffectiveFontPts: float
      EffectiveFontKind: LayoutFontKind
      RawSpacingBefore: LayoutSpacing option
      RawSpacingAfter: LayoutSpacing option
      SpacingBefore: LayoutSpacing
      Lines: LayoutLine list
      SpacerHeight: LayoutSpacing option }

type TextBodyLayout =
    { Paragraphs: LayoutParagraph list
      UsableWidthPts: float
      ContextLabel: string option }

type ResolveParagraphFontPts = LayoutParagraphKind -> int -> float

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

let mathElements (paragraph: LayoutParagraph) =
    paragraph.Lines
    |> List.collect _.Runs
    |> List.choose _.MathXml
    |> List.distinctBy (fun el -> el.ToString(SaveOptions.DisableFormatting))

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

let private tryGetParagraphSpacingPtsValue (propName: string) (paragraph: XElement) =
    match paragraph.Element(xname aNs "pPr") with
    | null -> None
    | pPr ->
        match pPr.Element(xname aNs propName) with
        | null -> None
        | spacing ->
            match spacing.Element(xname aNs "spcPts") with
            | null -> None
            | pts ->
                tryGetAttrValue "val" pts
                |> Option.bind tryParseInt64
                |> Option.map (fun value -> float value / 100.0)

let isSyntheticSpacerParagraph (paragraph: XElement) =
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

let private hasVisibleParagraphContent (paragraph: XElement) =
    paragraph.Descendants(xname aNs "t")
    |> Seq.exists (fun text -> not (String.IsNullOrWhiteSpace text.Value))
    || paragraph.Descendants() |> Seq.exists (fun el -> el.Name.LocalName = "oMath" || el.Name.LocalName = "m")

let isBulletParagraph (paragraph: XElement) =
    let pPr = paragraph.Element(xname aNs "pPr")

    if isNull pPr then
        false
    else
        let hasBulletChild =
            pPr.Elements()
            |> Seq.exists (fun el ->
                match el.Name.LocalName with
                | "buChar"
                | "buAutoNum"
                | "buBlip" -> true
                | _ -> false)

        let hasLevel =
            let lvlAttr = pPr.Attribute(XName.Get "lvl")
            not (isNull lvlAttr)

        let hasNoBullet = not (isNull (pPr.Element(xname aNs "buNone")))
        (hasBulletChild || hasLevel) && not hasNoBullet

// Preserve at most a single leading and trailing space so adjacent runs in the same line
// keep a wrap point between them. Stripping the boundary whitespace would concatenate
// `"with "` and `" and "` into `"withand"` for the wrapping engine, forcing extra wraps that
// PowerPoint's render never makes (it renders the runs with their authored spaces intact).
let private normalizeText (text: string) =
    if text = "" then
        ""
    elif String.IsNullOrWhiteSpace text then
        " "
    else
        let leading = if Char.IsWhiteSpace text[0] then " " else ""
        let trailing = if Char.IsWhiteSpace text[text.Length - 1] then " " else ""
        let interior =
            text.Split([| ' '; '\t'; '\r'; '\n' |], StringSplitOptions.RemoveEmptyEntries)
            |> String.concat " "
        leading + interior + trailing

let private isMonospaceTypefaceName (typefaceName: string) =
    not (String.IsNullOrWhiteSpace typefaceName)
    && (typefaceName.Contains("Courier", StringComparison.OrdinalIgnoreCase)
        || typefaceName.Contains("Consolas", StringComparison.OrdinalIgnoreCase))

let private measuredRunText (fontKind: LayoutFontKind) (text: string) =
    match fontKind with
    | Monospace -> text.Replace("\r", "").Replace("\n", "").Replace("\t", "    ")
    | Body -> normalizeText text

let private allVisibleRunsMonospace (paragraph: XElement) =
    let runs =
        paragraph.Elements()
        |> Seq.filter (fun el -> el.Name = xname aNs "r" || el.Name = xname aNs "fld")
        |> Seq.toList

    if List.isEmpty runs then
        false
    else
        runs
        |> List.forall (fun run ->
            match run.Element(xname aNs "rPr") with
            | null -> false
            | rPr ->
                let latin = rPr.Element(xname aNs "latin")
                if isNull latin then
                    false
                else
                    tryGetAttrValue "typeface" latin
                    |> Option.exists isMonospaceTypefaceName)

// A paragraph is monospace either because we substituted it from a fenced block (defRPr
// carries the monospace typeface) or because Pandoc emitted it as an unhandled fenced block
// (every run typeset in monospace under a no-bullet pPr). Inline `code` runs in ordinary
// prose paragraphs share neither marker and stay Body.
let private paragraphFontKind (paragraph: XElement) =
    let defaultMonospace =
        paragraphDefaultTypeface paragraph
        |> Option.exists isMonospaceTypefaceName

    if defaultMonospace then
        Monospace
    elif paragraphHasBuNone paragraph && allVisibleRunsMonospace paragraph then
        Monospace
    else
        Body

let private isBlankCodeParagraph (paragraph: XElement) =
    let pPr = paragraph.Element(xname aNs "pPr")
    let hasNoBullet = not (isNull pPr) && not (isNull (pPr.Element(xname aNs "buNone")))

    not (hasVisibleParagraphContent paragraph)
    && hasNoBullet
    && not (isSyntheticSpacerParagraph paragraph)
    && paragraphFontKind paragraph = Monospace

let shouldMeasureParagraph (paragraph: XElement) =
    hasVisibleParagraphContent paragraph
    || isSyntheticSpacerParagraph paragraph
    || isBlankCodeParagraph paragraph

let private runFontKind (fallbackFontKind: LayoutFontKind) (runLike: XElement) =
    let directRPr = runLike.Element(xname aNs "rPr")

    match directRPr with
    | null -> fallbackFontKind
    | rPr ->
        let latin = rPr.Element(xname aNs "latin")

        if isNull latin then
            fallbackFontKind
        else
            tryGetAttrValue "typeface" latin
            |> Option.map (fun typeface -> if isMonospaceTypefaceName typeface then Monospace else Body)
            |> Option.defaultValue fallbackFontKind

let private runBold (runLike: XElement) =
    let directRPr = runLike.Element(xname aNs "rPr")

    match directRPr with
    | null -> false
    | rPr -> tryGetAttrValue "b" rPr = Some "1"

let private runItalic (runLike: XElement) =
    let directRPr = runLike.Element(xname aNs "rPr")

    match directRPr with
    | null -> false
    | rPr -> tryGetAttrValue "i" rPr = Some "1"

let private tryCreateLayoutRun (fallbackFontKind: LayoutFontKind) (fallbackPts: float) (el: XElement) =
    match el.Name with
    | name when name = xname aNs "r" || name = xname aNs "fld" ->
        let fontKind = runFontKind fallbackFontKind el
        let text =
            el.Descendants(xname aNs "t")
            |> Seq.map _.Value
            |> String.concat ""
            |> measuredRunText fontKind

        if text = "" then
            None
        else
            Some
                { Text = text
                  FontPts = fallbackPts
                  FontKind = fontKind
                  Bold = runBold el
                  Italic = runItalic el
                  MathXml = None }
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
              FontKind = fallbackFontKind
              Bold = false
              Italic = false
              MathXml = Some(XElement el) }
    | _ ->
        None

let private paragraphLines (effectiveFontPts: float) (paragraph: XElement) =
    let fallbackFontKind = paragraphFontKind paragraph
    let currentLine = ResizeArray<LayoutRun>()
    let lines = ResizeArray<LayoutLine>()

    let flushLine () =
        lines.Add({ Runs = currentLine |> Seq.toList })
        currentLine.Clear()

    paragraph.Elements()
    |> Seq.iter (fun el ->
        if el.Name = xname aNs "br" then
            flushLine ()
        else
            match tryCreateLayoutRun fallbackFontKind effectiveFontPts el with
            | Some run -> currentLine.Add run
            | None -> ())

    flushLine ()
    lines |> Seq.toList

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

let private paragraphHasNonCodeBlockQuoteIndentation (paragraph: XElement) =
    match paragraph.Element(xname aNs "pPr") with
    | null -> false
    | pPr ->
        let attrDiffersFromZero name =
            match tryGetAttrValue name pPr with
            | Some value when value <> "0" -> true
            | _ -> false

        // items of a numbered list are indented too
        let isNumbered = not (isNull (pPr.Element(xname aNs "buAutoNum")))

        (attrDiffersFromZero "marL" || attrDiffersFromZero "indent")
        && not isNumbered
        && paragraphFontKind paragraph <> Monospace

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

let private normalizeSpacing (spacing: XElement) =
    let spcPct = spacing.Element(xname aNs "spcPct")
    let spcPts = spacing.Element(xname aNs "spcPts")

    if not (isNull spcPct) then
        tryGetAttrValue "val" spcPct
        |> Option.bind tryParseInt64
        |> Option.map (fun value -> LineUnits(float value / 100000.0))
    elif not (isNull spcPts) then
        tryGetAttrValue "val" spcPts
        |> Option.bind tryParseInt64
        |> Option.map (fun value -> Points(float value / 100.0))
    else
        None

let private rawParagraphSpacing (propName: string) (txBody: XElement) (inheritedSources: XDocument list) (paragraph: XElement) =
    tryResolveSpacingContainer propName txBody inheritedSources paragraph
    |> Option.bind normalizeSpacing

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

    insetPts "lIns" textPlaceholderInsetsEmu.Left
    + insetPts "rIns" textPlaceholderInsetsEmu.Right

let private tryGetContextLabel (txBody: XElement) =
    txBody.Ancestors(xname pNs "sp")
    |> Seq.tryHead
    |> Option.bind (fun shape ->
        let nvSpPr = shape.Element(xname pNs "nvSpPr")
        if isNull nvSpPr then None
        else
            let cNvPr = nvSpPr.Element(xname pNs "cNvPr")
            if isNull cNvPr then None else cNvPr.Attribute(XName.Get "name") |> Option.ofObj |> Option.map _.Value)

let private paragraphKind (paragraph: XElement) =
    if isSyntheticSpacerParagraph paragraph then
        SyntheticSpacer
    elif isDisplayMathParagraph paragraph then
        DisplayMath
    elif paragraphFontKind paragraph = Monospace then
        Code
    elif paragraphHasNonCodeBlockQuoteIndentation paragraph then
        BlockQuote
    else
        Ordinary

let private syntheticSpacerHeightPts (paragraph: XElement) =
    match paragraph.Element(xname aNs "pPr") with
    | null ->
        tryGetEndParaFontPts paragraph |> Option.map Points
    | pPr ->
        match pPr.Element(xname aNs "spcAft") with
        | null -> tryGetEndParaFontPts paragraph |> Option.map Points
        | spacing ->
            normalizeSpacing spacing
            |> Option.orElseWith (fun () -> tryGetEndParaFontPts paragraph |> Option.map Points)

let private normalizedSpacingBefore (defaultParagraphSpacingLines: float) (bulletSpacingFraction: float) (previousParagraphOpt: LayoutParagraph option) (currentParagraph: LayoutParagraph) =
    let bulletSpacing = LineUnits (defaultParagraphSpacingLines * bulletSpacingFraction)

    match previousParagraphOpt, currentParagraph.Kind with
    | None, _ ->
        Points 0.0
    | Some previousParagraph, _ when previousParagraph.Kind = SyntheticSpacer ->
        Points 0.0
    | _, SyntheticSpacer ->
        Points 0.0
    | Some previousParagraph, _ when previousParagraph.Kind = DisplayMath ->
        Points 0.0
    | _, DisplayMath ->
        Points 0.0
    | Some previousParagraph, Code when previousParagraph.Kind = Code ->
        Points 0.0
    | Some previousParagraph, Code ->
        currentParagraph.RawSpacingBefore
        |> Option.orElse previousParagraph.RawSpacingAfter
        |> Option.defaultValue (LineUnits defaultParagraphSpacingLines)
    | Some previousParagraph, _ when currentParagraph.IsBullet ->
        // text→bullet or bullet→bullet: tighter (fraction of the global paragraph spacing)
        currentParagraph.RawSpacingBefore
        |> Option.orElse previousParagraph.RawSpacingAfter
        |> Option.defaultValue bulletSpacing
    | Some previousParagraph, _ ->
        // bullet→text or text→text: full paragraph spacing
        currentParagraph.RawSpacingBefore
        |> Option.orElse previousParagraph.RawSpacingAfter
        |> Option.defaultValue (LineUnits defaultParagraphSpacingLines)

let private withNormalizedSpacing (defaultParagraphSpacingLines: float) (bulletSpacingFraction: float) (paragraphs: LayoutParagraph list) =
    let rec loop previousParagraphOpt acc remainingParagraphs =
        match remainingParagraphs with
        | [] -> List.rev acc
        | currentParagraph :: restParagraphs ->
            let normalizedParagraph =
                { currentParagraph with
                    SpacingBefore = normalizedSpacingBefore defaultParagraphSpacingLines bulletSpacingFraction previousParagraphOpt currentParagraph }

            loop (Some normalizedParagraph) (normalizedParagraph :: acc) restParagraphs

    loop None [] paragraphs

let private createParagraphLayout (resolveParagraphFontPts: ResolveParagraphFontPts) (paragraphSpacingLines: float) (txBody: XElement) (inheritedSources: XDocument list) (isFirstParagraph: bool) (paragraph: XElement) =
    let kind = paragraphKind paragraph
    let levelIndex = paragraphLevelIndex paragraph
    let effectiveFontPts = resolveParagraphFontPts kind levelIndex

    { Source = paragraph
      Kind = kind
      IsBullet = isBulletParagraph paragraph
      LevelIndex = levelIndex
      LeftMarginPts = paragraphLeftMarginPts txBody inheritedSources paragraph
      EffectiveFontPts = effectiveFontPts
      EffectiveFontKind = if kind = Code then Monospace else Body
      RawSpacingBefore = if isFirstParagraph then None else rawParagraphSpacing "spcBef" txBody inheritedSources paragraph
      RawSpacingAfter = rawParagraphSpacing "spcAft" txBody inheritedSources paragraph
      SpacingBefore = Points 0.0
      Lines = paragraphLines effectiveFontPts paragraph
      SpacerHeight = if isSyntheticSpacerParagraph paragraph then syntheticSpacerHeightPts paragraph else None }

let createTextBodyLayout (resolveParagraphFontPts: ResolveParagraphFontPts) (paragraphSpacingLines: float) (bulletSpacingFraction: float) (availableWidthPts: float) (inheritedSources: XDocument list) (txBody: XElement) =
    let usableWidthPts = max 1.0 (availableWidthPts - textBodyHorizontalInsetsPts txBody)
    let paragraphs =
        txBody.Elements(xname aNs "p")
        |> Seq.filter shouldMeasureParagraph
        |> Seq.toList
        |> List.mapi (fun index paragraph -> createParagraphLayout resolveParagraphFontPts paragraphSpacingLines txBody inheritedSources (index = 0) paragraph)
        |> withNormalizedSpacing paragraphSpacingLines bulletSpacingFraction

    { Paragraphs = paragraphs
      UsableWidthPts = usableWidthPts
      ContextLabel = tryGetContextLabel txBody }
