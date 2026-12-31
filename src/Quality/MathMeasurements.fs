module MathMeasurements

// Approximate rendered-size estimation for OMML math fragments. Returns width/height/depth
// in points based on hand-tuned em-fractions for glyphs, fractions, n-aries (`\sum`,
// `\int`), radicals, and matrices. Pure measurement — no XML mutation. Used by
// `TextPlaceholderMeasurement` to size paragraphs containing inline or display math when
// computing placeholder fit.

open System.Xml.Linq

/// Estimated rendered size of an OMML fragment, in points.
type MathSize = { Width: float; Height: float; Depth: float }
    with
    /// Total vertical extent (above + below baseline).
    member this.TotalHeight = this.Height + this.Depth

let private m = XNamespace.Get "http://schemas.openxmlformats.org/officeDocument/2006/math"

// Cambria Math at 1pt: rough proportions derived from the font's metrics.
// These are the only "magic numbers" — everything else composes from them.
let private emWidth   = 0.50   // average glyph advance, em units → pt at 1pt size
let private emAscent  = 0.75   // cap height + a little
let private emDescent = 0.25   // descender depth
let private digitWidth = 0.55  // digits and operators are slightly wider than letters

// Scale factors taken from OpenType MATH constants (Cambria Math),
// expressed as ratios so they apply at any point size.
let private scriptScale       = 0.71   // sub/superscript shrink
let private scriptScriptScale = 0.50   // script-of-script shrink
let private fractionGap       = 0.20   // extra height for the bar + gaps
let private naryLimitGap      = 0.35   // extra height per limit on \sum, \int with limits
let private radicalExtra      = 0.15   // extra height for the radical sign vault
let private matrixRowGap      = 0.15   // gap between matrix rows, as fraction of row height
let private matrixColGap      = 0.30   // gap between matrix columns, in em

/// Walk an OMML element and estimate its size at the given point size. Math inside a line of text
/// (`isInline`) has smaller fractions, and limits beside its operators.
let rec private measure (isInline: bool) (ptSize: float) (el: XElement) : MathSize =
    let name = el.Name.LocalName

    // Combine two boxes side-by-side (concatenation along the baseline).
    let beside (a: MathSize) (b: MathSize) =
        { Width  = a.Width + b.Width
          Height = max a.Height b.Height
          Depth  = max a.Depth b.Depth }


    // Empty box.
    let zero = { Width = 0.0; Height = 0.0; Depth = 0.0 }

    let maxOrZero values =
        match values with
        | [] -> 0.0
        | xs -> List.max xs

    // Recursively measure all children and concatenate.
    let measureChildren () =
        let measured = el.Elements() |> Seq.map (measure isInline ptSize)
        (zero, measured)
        ||> Seq.fold beside

    // Get the first child with a given local name (any namespace).
    let child localName =
        el.Elements() |> Seq.tryFind (fun c -> c.Name.LocalName = localName)

    // Measure a named child or return zero.
    let measureChild localName =
        child localName |> Option.map (measure isInline ptSize) |> Option.defaultValue zero

    // Measure at a smaller point size (for scripts).
    let measureScaled localName scale =
        child localName
        |> Option.map (measure isInline (ptSize * scale))
        |> Option.defaultValue zero

    match name with

    // Pandoc writes a missing limit as a zero-width space
    | "t" when el.Value.Trim([| '\u200b'; ' ' |]) = "" && el.Value.Contains '\u200b' -> zero

    // ---- leaves: text runs ----
    | "t" ->
        // A run of literal text. Estimate width by character class.
        let text = el.Value
        let w =
            text
            |> Seq.sumBy (fun ch ->
                if System.Char.IsDigit ch then digitWidth
                elif ch = ' ' then 0.3
                else emWidth)
        { Width  = w * ptSize
          Height = emAscent * ptSize
          Depth  = emDescent * ptSize }

    | "r" ->
        // A run wrapper — measure its <m:t> children.
        measureChildren ()

    // ---- fractions ----
    | "f" ->
        let scale = if isInline then scriptScale else 1.0
        let num = measureScaled "num" scale
        let den = measureScaled "den" scale
        let gap = fractionGap * ptSize
        { Width  = max num.Width den.Width
          Height = num.Height + num.Depth + gap * 0.5
          Depth  = den.Height + den.Depth + gap * 0.5 }

    // ---- subscripts / superscripts / both ----
    | "sSub" ->
        let baseB = measureChild "e"
        let sub   = measureScaled "sub" scriptScale
        { Width  = baseB.Width + sub.Width
          Height = baseB.Height
          Depth  = max baseB.Depth (sub.Height + sub.Depth - baseB.Height * 0.5) }

    | "sSup" ->
        let baseB = measureChild "e"
        let sup   = measureScaled "sup" scriptScale
        { Width  = baseB.Width + sup.Width
          Height = max baseB.Height (sup.Height + sup.Depth + baseB.Height * 0.3)
          Depth  = baseB.Depth }

    | "sSubSup" ->
        let baseB = measureChild "e"
        let sub   = measureScaled "sub" scriptScale
        let sup   = measureScaled "sup" scriptScale
        { Width  = baseB.Width + max sub.Width sup.Width
          Height = max baseB.Height (sup.Height + sup.Depth + baseB.Height * 0.3)
          Depth  = max baseB.Depth (sub.Height + sub.Depth - baseB.Height * 0.5) }

    | "sPre" ->
        // Pre-script: scripts on the left of the base.
        let baseB = measureChild "e"
        let sub   = measureScaled "sub" scriptScale
        let sup   = measureScaled "sup" scriptScale
        { Width  = baseB.Width + max sub.Width sup.Width
          Height = max baseB.Height (sup.Height + sup.Depth + baseB.Height * 0.3)
          Depth  = max baseB.Depth (sub.Height + sub.Depth - baseB.Height * 0.5) }

    // ---- n-ary operators (sum, integral, product...) ----
    | "nary" ->
        // Check for limLoc property: "subSup" = scripts beside, "undOvr" = above/below.
        let limLoc =
            el.Element(m + "naryPr")
            |> Option.ofObj
            |> Option.bind (fun p -> p.Element(m + "limLoc") |> Option.ofObj)
            |> Option.map (fun e -> e.Attribute(m + "val").Value)
            |> Option.defaultValue "undOvr"

        let baseB = measureChild "e"
        let sub   = measureScaled "sub" scriptScale
        let sup   = measureScaled "sup" scriptScale
        // The operator glyph itself: ~1.5x normal in display style.
        let opH = 1.5 * ptSize
        let opW = 0.8 * ptSize

        if limLoc = "undOvr" && not isInline then
            // Limits stacked above and below.
            let stackedW = max opW (max sub.Width sup.Width)
            { Width  = stackedW + baseB.Width + 0.1 * ptSize
              Height = opH * 0.6 + sup.Height + sup.Depth + naryLimitGap * ptSize
              Depth  = opH * 0.4 + sub.Height + sub.Depth + naryLimitGap * ptSize }
        else
            // Limits as side scripts.
            { Width  = opW + max sub.Width sup.Width + baseB.Width
              Height = max (opH * 0.6) (sup.Height + sup.Depth + opH * 0.3)
              Depth  = max (opH * 0.4) (sub.Height + sub.Depth) }

    // ---- radicals ----
    | "rad" ->
        let radicand = measureChild "e"
        let degree   = measureScaled "deg" scriptScriptScale
        let extra    = radicalExtra * ptSize
        { Width  = degree.Width + 0.4 * ptSize + radicand.Width
          Height = radicand.Height + extra
          Depth  = radicand.Depth }

    // ---- delimiters: \left( ... \right) ----
    | "d" ->
        let inner = measureChildren ()  // approximates the <m:e> contents
        let delimW = 0.4 * ptSize       // each delimiter
        // Delimiters auto-grow with content; assume they match inner height.
        { Width  = inner.Width + 2.0 * delimW
          Height = inner.Height
          Depth  = inner.Depth }

    // ---- matrices ----
    | "m" ->
        let rows = el.Elements(m + "mr") |> Seq.toList
        if List.isEmpty rows then zero
        else
            // Measure every cell.
            let cellGrid =
                rows
                |> List.map (fun row ->
                    row.Elements(m + "e")
                    |> Seq.map (measure isInline ptSize)
                    |> Seq.toList)

            let nCols = cellGrid |> List.map List.length |> List.max
            let nRows = List.length cellGrid

            // Column widths: max width of each column.
            let colWidths =
                [ for c in 0 .. nCols - 1 ->
                    cellGrid
                    |> List.choose (fun row -> List.tryItem c row)
                    |> List.map (fun s -> s.Width)
                    |> maxOrZero ]

            // Row heights: max total-height of each row.
            let rowHeights =
                cellGrid
                |> List.map (fun row ->
                    row |> List.map (fun s -> s.TotalHeight)
                        |> maxOrZero)

            let totalW = List.sum colWidths + matrixColGap * ptSize * float (nCols - 1)
            let totalH = List.sum rowHeights * (1.0 + matrixRowGap * float (nRows - 1))

            { Width  = totalW
              Height = totalH * 0.5
              Depth  = totalH * 0.5 }

    // ---- accents, bars, groupings: pass through with small extra ----
    | "acc" | "bar" | "groupChr" ->
        let inner = measureChild "e"
        { inner with Height = inner.Height + 0.15 * ptSize }

    // ---- function-apply: \sin x etc. ----
    | "func" ->
        let fname = measureChild "fName"
        let arg   = measureChild "e"
        beside (beside fname { zero with Width = 0.2 * ptSize }) arg

    // ---- limit-low / limit-upp (e.g. \lim_{x \to 0}) ----
    | "limLow" ->
        let baseB = measureChild "e"
        let lim   = measureScaled "lim" scriptScale
        { Width  = max baseB.Width lim.Width
          Height = baseB.Height
          Depth  = baseB.Depth + lim.Height + lim.Depth + 0.1 * ptSize }

    | "limUpp" ->
        let baseB = measureChild "e"
        let lim   = measureScaled "lim" scriptScale
        { Width  = max baseB.Width lim.Width
          Height = baseB.Height + lim.Height + lim.Depth + 0.1 * ptSize
          Depth  = baseB.Depth }

    // ---- the math container itself, plus generic wrappers ----
    | "oMath" | "oMathPara" | "e" | "num" | "den" | "sub" | "sup"
    | "fName" | "lim" | "deg" | "mr" ->
        measureChildren ()

    // ---- anything we don't recognise: measure children ----
    | _ ->
        measureChildren ()

/// Measure an OMML fragment. Pass the <m:oMath> element and the surrounding
/// run's font size in points (the sz attribute on a:rPr is in half-points,
/// so divide by 2 first).
let measureMath (isInline: bool) (ptSize: float) (oMath: XElement) : MathSize =
    measure isInline ptSize oMath

/// Convenience: parse an OMML string and measure.
let measureMathXml (ptSize: float) (xml: string) : MathSize =
    let el = XElement.Parse xml
    measure false ptSize el
