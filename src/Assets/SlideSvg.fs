module SlideSvg

// SVG manipulation helpers used by the Mermaid pipeline: viewport extraction, aspect
// scaling, font-size metadata extraction, and PowerPoint-compatibility text rewriting
// (wrapped lines, edge-label colours via `mermaidSvgDefaults`). Pure XML; no I/O. Consumed
// by `SvgCache`, `AutosizeMermaid`, and the SVG → PowerPoint embedding step in
// `MarkdownCreation`.

open System
open System.Globalization
open System.Text.RegularExpressions
open System.Xml.Linq
open AppTypes
open DefaultParameters
open ErrorHandling

let private svgNs = XNamespace.Get "http://www.w3.org/2000/svg"

let private failSvg userMessage systemMessage =
    raiseStandardError SvgProcessingError (Some userMessage) systemMessage

let private tryParseFloatInvariant (text: string) =
    match Double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture) with
    | true, value -> Some value
    | _ -> None

let private tryParseSvgLength (text: string) =
    if String.IsNullOrWhiteSpace text then
        None
    else
        let trimmed = text.Trim()
        let numericText =
            trimmed
                .TrimEnd([| 'p'; 'x'; '%' |])
                .TrimEnd([| 'p'; 't' |])
                .TrimEnd([| 'c'; 'm' |])
                .TrimEnd([| 'm'; 'm' |])
                .TrimEnd([| 'i'; 'n' |])
                .TrimEnd([| 'p'; 'c' |])
                .TrimEnd([| 'e'; 'm' |])
                .TrimEnd([| 'e'; 'x' |])
        tryParseFloatInvariant numericText

let private getRoot (svgText: string) =
    let doc = XDocument.Parse svgText
    let root = doc.Root

    if isNull root || root.Name <> svgNs + "svg" then
        raiseStandardErrorSameMessage SvgProcessingError "Expected SVG root element."

    doc, root

let private tryGetViewBoxSize (root: XElement) =
    match root.Attribute(XName.Get "viewBox") with
    | null -> None
    | attr ->
        let parts =
            attr.Value.Split([| ' '; '\t'; '\r'; '\n'; ',' |], StringSplitOptions.RemoveEmptyEntries)
            |> Array.toList

        match parts with
        | [ _minX; _minY; widthText; heightText ] ->
            match tryParseFloatInvariant widthText, tryParseFloatInvariant heightText with
            | Some width, Some height when width > 0.0 && height > 0.0 -> Some(XYSize.toXYSize(width, height))
            | _ ->
                let message = $"Invalid SVG viewBox: {attr.Value}"
                failSvg message message
        | _ ->
            let message = $"Invalid SVG viewBox: {attr.Value}"
            failSvg message message

let private getWidthHeightSize (root: XElement) =
    let widthAttr = root.Attribute(XName.Get "width")
    let heightAttr = root.Attribute(XName.Get "height")

    match widthAttr, heightAttr with
    | null, _
    | _, null ->
        None
    | widthAttr, heightAttr ->
        match tryParseSvgLength widthAttr.Value, tryParseSvgLength heightAttr.Value with
        | Some width, Some height when width > 0.0 && height > 0.0 -> Some(XYSize.toXYSize(width, height))
        | _ ->
            let message = $"Invalid SVG width/height: width={widthAttr.Value} height={heightAttr.Value}"
            failSvg message message

let svgViewportSize (svgText: string) : XYSize =
    let _, root = getRoot svgText

    match tryGetViewBoxSize root with
    | Some size -> size
    | None ->
        match getWidthHeightSize root with
        | Some size -> size
        | None -> raiseStandardErrorSameMessage SvgProcessingError "SVG is missing both a usable viewBox and width/height."

let private formatFloat (value: float) =
    value.ToString("0.###", CultureInfo.InvariantCulture)

let private ensurePreserveAspectRatio (root: XElement) =
    if not (isNull root) then
        root.SetAttributeValue(XName.Get "preserveAspectRatio", "xMidYMid meet")

let private hasExplicitAbsoluteSvgLength (attr: XAttribute) =
    if isNull attr then
        false
    else
        let value = attr.Value.Trim()
        not (String.IsNullOrWhiteSpace value)
        && not (value.EndsWith("%", StringComparison.Ordinal))
        && tryParseSvgLength value |> Option.exists (fun length -> length > 0.0)

let private ensureExplicitSvgSizeFromViewBox (root: XElement) =
    if not (isNull root) then
        match tryGetViewBoxSize root with
        | Some size ->
            let widthAttr = root.Attribute(XName.Get "width")
            let heightAttr = root.Attribute(XName.Get "height")

            if not (hasExplicitAbsoluteSvgLength widthAttr) then
                root.SetAttributeValue(XName.Get "width", formatFloat size.X)

            if not (hasExplicitAbsoluteSvgLength heightAttr) then
                root.SetAttributeValue(XName.Get "height", formatFloat size.Y)
        | None ->
            ()

let private hasClass (className: string) (el: XElement) =
    match el.Attribute(XName.Get "class") with
    | null -> false
    | attr ->
        attr.Value.Split([| ' '; '\t'; '\r'; '\n' |], StringSplitOptions.RemoveEmptyEntries)
        |> Array.exists ((=) className)

let private tryGetSvgFontSizePx (doc: XDocument) =
    doc.Descendants(svgNs + "style")
    |> Seq.tryPick (fun styleEl ->
        let m = Regex.Match(styleEl.Value, @"font-size\s*:\s*(?<size>[0-9.]+)px", RegexOptions.IgnoreCase)

        if m.Success then
            tryParseFloatInvariant m.Groups["size"].Value
        else
            None)

let private normalizeWhitespace (text: string) =
    Regex.Replace(text, "\s+", " ").Trim()

let private wrapText (maxChars: int) (text: string) =
    if maxChars <= 0 then
        [ text ]
    else
        let words = text.Split([| ' ' |], StringSplitOptions.RemoveEmptyEntries) |> Array.toList

        let rec loop (currentLine: string list) (currentLen: int) (remaining: string list) (acc: string list) =
            match remaining with
            | [] ->
                match currentLine with
                | [] -> List.rev acc
                | _ -> currentLine |> List.rev |> String.concat " " |> fun line -> List.rev (line :: acc)
            | word :: rest ->
                let nextLen = if currentLen = 0 then word.Length else currentLen + 1 + word.Length

                if currentLen > 0 && nextLen > maxChars then
                    let line = currentLine |> List.rev |> String.concat " "
                    loop [ word ] word.Length rest (line :: acc)
                else
                    loop (word :: currentLine) nextLen rest acc

        loop [] 0 words []

/// Walk an element's descendant nodes flattening text content, but treating `<br>`
/// elements as hard line breaks so that Mermaid `htmlLabels` markup like
/// `<p><b>State change</b><br/>R3 := R1 + 5</p>` becomes two lines instead of being
/// concatenated into "State changeR3 := R1 + 5" by XElement.Value.
/// Returns (lines, hadExplicitBreak). The flag tells callers whether the source
/// already had hard breaks: when true, Mermaid sized the foreignObject to fit each
/// line as-is, so further width-based wrapping would be spurious.
let private splitElementByBreaks (el: XElement) =
    let lines = ResizeArray<string>()
    let current = Text.StringBuilder()
    let mutable hadBreak = false
    let flush () =
        let text = current.ToString() |> normalizeWhitespace
        if not (String.IsNullOrWhiteSpace text) then lines.Add text
        current.Clear() |> ignore

    let rec walk (node: Xml.Linq.XNode) =
        match node with
        | :? XText as t -> current.Append t.Value |> ignore
        | :? XElement as e when e.Name.LocalName = "br" ->
            hadBreak <- true
            flush ()
        | :? XElement as e -> e.Nodes() |> Seq.iter walk
        | _ -> ()

    el.Nodes() |> Seq.iter walk
    flush ()
    List.ofSeq lines, hadBreak

let private foreignObjectTextLines (fontSizePx: float) (fo: XElement) =
    let paragraphs =
        fo.Descendants()
        |> Seq.filter (fun el -> el.Name.LocalName = "p")
        |> Seq.toList

    let textBlocks, hadExplicitBreak =
        match paragraphs with
        | [] ->
            let lines, hadBreak = splitElementByBreaks fo
            lines, hadBreak
        | ps ->
            let parts = ps |> List.map splitElementByBreaks
            let allLines = parts |> List.collect fst
            let anyBreak = parts |> List.exists snd || List.length ps > 1
            allLines, anyBreak

    if hadExplicitBreak then
        // Mermaid sized the foreignObject to the longest line's natural width
        // (white-space: nowrap), so the source-supplied breaks are the entire
        // line layout — re-wrapping by character count would split lines that
        // already fit.
        textBlocks
    else
        let width =
            match fo.Attribute(XName.Get "width") with
            | null -> 0.0
            | attr -> tryParseSvgLength attr.Value |> Option.defaultValue 0.0

        let maxChars =
            if width <= 0.0 then Int32.MaxValue
            else width / (fontSizePx * 0.6) |> Math.Floor |> int

        textBlocks
        |> List.collect (wrapText maxChars)

let private centeredTextBlock (className: string) (fontSizePx: float) (width: float) (height: float) (lines: string list) =
    if List.isEmpty lines then
        None
    else
        let lineHeight = fontSizePx * mermaidSvgDefaults.WrappedLineHeight
        let textHeight =
            if lines.Length <= 1 then fontSizePx
            else fontSizePx + (float (lines.Length - 1) * lineHeight)
        let startY = ((height - textHeight) / 2.0) + (fontSizePx * mermaidSvgDefaults.WrappedBaselineOffset)
        let centerX = width / 2.0
        let textEl = XElement(svgNs + "text")

        textEl.SetAttributeValue(XName.Get "class", className)
        textEl.SetAttributeValue(XName.Get "x", formatFloat centerX)
        textEl.SetAttributeValue(XName.Get "y", formatFloat startY)
        textEl.SetAttributeValue(XName.Get "text-anchor", "middle")
        textEl.SetAttributeValue(XName.Get "dominant-baseline", "alphabetic")

        lines
        |> List.iteri (fun i line ->
            let tspan = XElement(svgNs + "tspan")
            tspan.SetAttributeValue(XName.Get "x", formatFloat centerX)

            if i > 0 then
                tspan.SetAttributeValue(XName.Get "dy", formatFloat lineHeight)

            tspan.Value <- line
            textEl.Add tspan)

        Some textEl

let private textBlockHeight (fontSizePx: float) (lines: string list) =
    let lineHeight = fontSizePx * mermaidSvgDefaults.WrappedLineHeight

    if lines.Length <= 1 then
        fontSizePx
    else
        fontSizePx + (float (lines.Length - 1) * lineHeight)

let private nodeLabelTextElement (fontSizePx: float) (fo: XElement) =
    let width =
        match fo.Attribute(XName.Get "width") with
        | null -> 0.0
        | attr -> tryParseSvgLength attr.Value |> Option.defaultValue 0.0

    let height =
        match fo.Attribute(XName.Get "height") with
        | null -> 0.0
        | attr -> tryParseSvgLength attr.Value |> Option.defaultValue fontSizePx

    let lines = foreignObjectTextLines fontSizePx fo

    centeredTextBlock "nodeLabel" fontSizePx width height lines

let private isNodeLabelForeignObject (fo: XElement) =
    fo.Name = svgNs + "foreignObject"
    && (fo.Ancestors(svgNs + "g") |> Seq.exists (hasClass "node"))

let private isEdgeLabelForeignObject (fo: XElement) =
    fo.Name = svgNs + "foreignObject"
    && (fo.Ancestors(svgNs + "g") |> Seq.exists (hasClass "edgeLabel"))

let private edgeLabelElement (fontSizePx: float) (fo: XElement) =
    let width =
        match fo.Attribute(XName.Get "width") with
        | null -> 0.0
        | attr -> tryParseSvgLength attr.Value |> Option.defaultValue 0.0

    let height =
        match fo.Attribute(XName.Get "height") with
        | null -> 0.0
        | attr -> tryParseSvgLength attr.Value |> Option.defaultValue fontSizePx

    let lines = foreignObjectTextLines fontSizePx fo

    if width <= 0.0 || height <= 0.0 || List.isEmpty lines then
        None
    else
        let requiredHeight = max height (textBlockHeight fontSizePx lines)
        let g = XElement(svgNs + "g")
        let rect = XElement(svgNs + "rect")
        rect.SetAttributeValue(XName.Get "class", "background")
        rect.SetAttributeValue(XName.Get "x", "0")
        rect.SetAttributeValue(XName.Get "y", "0")
        rect.SetAttributeValue(XName.Get "width", formatFloat width)
        rect.SetAttributeValue(XName.Get "height", formatFloat requiredHeight)
        rect.SetAttributeValue(XName.Get "fill", mermaidSvgDefaults.EdgeLabelBackgroundFill)
        rect.SetAttributeValue(XName.Get "opacity", "1")
        rect.SetAttributeValue(XName.Get "stroke", "none")
        rect.SetAttributeValue(XName.Get "style", $"fill:{mermaidSvgDefaults.EdgeLabelBackgroundFill};opacity:1;stroke:none")
        g.Add rect

        match centeredTextBlock "edgeLabelText" fontSizePx width requiredHeight lines with
        | Some textEl ->
            textEl.SetAttributeValue(XName.Get "fill", mermaidSvgDefaults.EdgeLabelTextFill)
            textEl.SetAttributeValue(XName.Get "opacity", "1")
            textEl.SetAttributeValue(XName.Get "style", $"fill:{mermaidSvgDefaults.EdgeLabelTextFill};opacity:1")
            g.Add textEl
            Some g
        | None ->
            None

let private normalizeEdgeLabels (doc: XDocument) =
    doc.Descendants(svgNs + "g")
    |> Seq.filter (hasClass "edgeLabel")
    |> Seq.iter (fun edgeLabel ->
        edgeLabel.Descendants(svgNs + "rect")
        |> Seq.iter (fun rect ->
            rect.SetAttributeValue(XName.Get "fill", mermaidSvgDefaults.EdgeLabelBackgroundFill)
            rect.SetAttributeValue(XName.Get "opacity", "1")
            rect.SetAttributeValue(XName.Get "stroke", "none")
            rect.SetAttributeValue(XName.Get "style", $"fill:{mermaidSvgDefaults.EdgeLabelBackgroundFill};opacity:1;stroke:none"))

        edgeLabel.Descendants(svgNs + "text")
        |> Seq.iter (fun text ->
            text.SetAttributeValue(XName.Get "fill", mermaidSvgDefaults.EdgeLabelTextFill)
            text.SetAttributeValue(XName.Get "opacity", "1")
            text.SetAttributeValue(XName.Get "style", $"fill:{mermaidSvgDefaults.EdgeLabelTextFill};opacity:1")))

    let root = doc.Root

    if not (isNull root) then
        root.Elements(svgNs + "g")
        |> Seq.filter (hasClass "edgeLabels")
        |> Seq.toList
        |> List.iter (fun edgeLabels ->
            edgeLabels.Remove()
            root.Add edgeLabels)

let svgPowerPointText (svgText: string) : string =
    let doc, _ = getRoot svgText
    let fontSizePx = tryGetSvgFontSizePx doc |> Option.defaultValue mermaidDefaults.FontSizePx

    doc.Descendants(svgNs + "foreignObject")
    |> Seq.filter isNodeLabelForeignObject
    |> Seq.toList
    |> List.iter (fun fo ->
        match nodeLabelTextElement fontSizePx fo with
        | Some textEl -> fo.ReplaceWith textEl
        | None -> ())

    doc.Descendants(svgNs + "foreignObject")
    |> Seq.filter isEdgeLabelForeignObject
    |> Seq.toList
    |> List.iter (fun fo ->
        match edgeLabelElement fontSizePx fo with
        | Some g -> fo.ReplaceWith g
        | None -> ())

    normalizeEdgeLabels doc

    ensureExplicitSvgSizeFromViewBox doc.Root
    ensurePreserveAspectRatio doc.Root

    doc.ToString(SaveOptions.DisableFormatting)

let svgScaleXY (svgText: string) (xScale: float) (yScale: float) : string =
    if xScale < 1.0 || yScale < 1.0 then
        failSvg (sprintf "SVG scales must be >= 1.0, got %.2fx%.2f" xScale yScale) "SVG scales must be >= 1.0, got %.2fx%.2f" xScale yScale

    if xScale = 1.0 && yScale = 1.0 then
        svgText
    else
        let doc, root = getRoot svgText
        let viewport: XYSize = svgViewportSize svgText
        let scaledWidth = viewport.X * xScale
        let scaledHeight = viewport.Y * yScale
        let offsetX = (scaledWidth - viewport.X) / 2.0
        let offsetY = (scaledHeight - viewport.Y) / 2.0
        let viewBoxText =
            String.concat " "
                [ formatFloat -offsetX
                  formatFloat -offsetY
                  formatFloat scaledWidth
                  formatFloat scaledHeight ]

        root.SetAttributeValue(XName.Get "viewBox", viewBoxText)
        root.SetAttributeValue(XName.Get "width", formatFloat scaledWidth)
        root.SetAttributeValue(XName.Get "height", formatFloat scaledHeight)
        ensurePreserveAspectRatio root

        doc.ToString(SaveOptions.DisableFormatting)

let svgScale (svgText: string) (scale: float) : string =
    svgScaleXY svgText scale scale
