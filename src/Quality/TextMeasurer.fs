module TextMeasurer

open SixLabors.Fonts
open TextPlaceholderLayout

/// Run of styled text whose size we want measured. Carries point-size and
/// boolean style flags so callers don't need any backend-specific types.
type MeasurementRun =
    { Text: string
      FontPts: float
      FontKind: LayoutFontKind
      Bold: bool
      Italic: bool }

/// Per-line vertical metrics in points.
/// LineHeightPts is the natural single-line stepping (ascent + descent + line gap).
type LineMetrics =
    { LineHeightPts: float
      AscentPts: float
      DescentPts: float }

/// Result of wrapping a sequence of runs at a given width.
type WrappedBlock =
    { HeightPts: float
      LineCount: int }

/// Mapping from logical font kind to a concrete typeface name. Centralised here
/// because measurement is the only place a name is materialised — every other
/// part of the pipeline carries `LayoutFontKind` instead of a string.
let typefaceNameForFontKind = function
    | Body -> "Calibri"
    | Monospace -> "Consolas"

let private tryGetSystemFont (name: string) =
    match SystemFonts.TryGet name with
    | true, family -> Some family
    | false, _ -> None

let private resolveFamily (preferred: string) (fallbacks: string list) =
    let candidates = preferred :: fallbacks

    candidates
    |> List.tryPick tryGetSystemFont
    |> Option.defaultWith (fun () ->
        let attempted = System.String.Concat(candidates |> List.map (fun s -> s + " ") :> seq<string>)
        failwithf "TextMeasurer: no usable system font found among [%s]" (attempted.TrimEnd ' '))

// Resolved once on first use. A later phase will replace the system-font lookups
// with bundled OFL fallbacks (Carlito for body, JetBrains Mono / Liberation Mono
// for monospace) so the build is fully deterministic on Linux/macOS.
let private bodyFamily =
    lazy (resolveFamily "Calibri" [ "Carlito"; "Arial"; "Liberation Sans"; "DejaVu Sans" ])

let private monoFamily =
    lazy (resolveFamily "Consolas" [ "Courier New"; "Liberation Mono"; "DejaVu Sans Mono" ])

let private familyFor = function
    | Body -> bodyFamily.Value
    | Monospace -> monoFamily.Value

let private fontStyleFor (bold: bool) (italic: bool) =
    match bold, italic with
    | true, true -> FontStyle.BoldItalic
    | true, false -> FontStyle.Bold
    | false, true -> FontStyle.Italic
    | false, false -> FontStyle.Regular

let private fontFor (run: MeasurementRun) =
    let family = familyFor run.FontKind
    family.CreateFont(float32 run.FontPts, fontStyleFor run.Bold run.Italic)

/// Convert font-units to points using `unitsPerEm` and the requested point size.
let private scaleUnits (unitsPerEm: float) (sizePts: float) (units: float) =
    units * sizePts / unitsPerEm

let private metricsForFont (font: Font) (sizePts: float) =
    let metrics = font.FontMetrics
    let unitsPerEm = float metrics.UnitsPerEm
    let horiz = metrics.HorizontalMetrics
    let ascentUnits = float horiz.Ascender
    let descentUnits = float horiz.Descender   // typically negative in OpenType
    let lineGapUnits = float horiz.LineGap

    let ascentPts = scaleUnits unitsPerEm sizePts ascentUnits
    let descentPts = scaleUnits unitsPerEm sizePts (-descentUnits) |> max 0.0
    let lineGapPts = scaleUnits unitsPerEm sizePts lineGapUnits |> max 0.0

    { LineHeightPts = ascentPts + descentPts + lineGapPts
      AscentPts = ascentPts
      DescentPts = descentPts }

/// Natural per-line metrics for a font kind + size, with no actual text content.
/// Used to size empty paragraphs and to seed line-spacing calculations.
let measureFontMetrics (kind: LayoutFontKind) (sizePts: float) : LineMetrics =
    let font = (familyFor kind).CreateFont(float32 sizePts, FontStyle.Regular)
    metricsForFont font sizePts

/// Natural per-line metrics for a multi-run line measured without wrapping.
/// Returns the per-run maxima — mirrors how PowerPoint aligns a line to the
/// largest natural ascent/descent across runs.
let measureSingleLineMetrics (runs: MeasurementRun list) : LineMetrics =
    match runs with
    | [] ->
        { LineHeightPts = 0.0; AscentPts = 0.0; DescentPts = 0.0 }
    | _ ->
        let perRun =
            runs
            |> List.map (fun run -> metricsForFont (fontFor run) run.FontPts)

        { LineHeightPts = perRun |> List.map _.LineHeightPts |> List.max
          AscentPts = perRun |> List.map _.AscentPts |> List.max
          DescentPts = perRun |> List.map _.DescentPts |> List.max }

let private buildTextOptions (runs: MeasurementRun list) (wrappingLengthPts: float option) =
    let baseFont = fontFor (List.head runs)
    let options = TextOptions baseFont
    options.Dpi <- 72f

    match wrappingLengthPts with
    | Some w -> options.WrappingLength <- float32 (max 1.0 w)
    | None -> options.WrappingLength <- -1f  // -1 disables wrapping

    let textRuns = ResizeArray<TextRun>()
    let mutable start = 0

    for run in runs do
        let length = run.Text.Length

        if length > 0 then
            let textRun = TextRun(Start = start, End = start + length, Font = fontFor run)
            textRuns.Add textRun

        start <- start + length

    options.TextRuns <- textRuns
    options

/// Wrap a run sequence at the given width using `lineStepPts` as the visual
/// line-stepping height, returning the wrapped line count and the total
/// block height (= lineCount × lineStepPts). Empty runs are treated as one
/// blank line of `lineStepPts` height.
let measureWrappedBlock
    (runs: MeasurementRun list)
    (leftMarginPts: float)
    (availableWidthPts: float)
    (lineStepPts: float)
    : WrappedBlock =

    match runs with
    | [] ->
        { HeightPts = lineStepPts; LineCount = 1 }
    | _ ->
        let widthPts = max 1.0 (availableWidthPts - leftMarginPts)
        let text = runs |> List.map _.Text |> String.concat ""
        let options = buildTextOptions runs (Some widthPts)
        let lineCount = max 1 (TextMeasurer.CountLines(text, options))

        { HeightPts = float lineCount * lineStepPts; LineCount = lineCount }
