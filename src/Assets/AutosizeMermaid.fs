module AutosizeMermaid

// Computes Mermaid SVG render scale factors so the rendered glyph size hits a target font
// size on the slide. Inputs: slide layout (one/two-column), tree-panel width, deck/slide
// metadata. Output: a `MermaidRenderResult` carrying the cached SVG path, the chosen
// font/scale, and any size error vs target. Drives `SvgCache.addSvgVariantToCache` to
// produce variants. Used by `MarkdownCreation` during preprocessing.

open System
open System.Globalization
open System.IO
open AppTypes
open SvgCache
open DefaultParameters
open ErrorHandling
open SlideSvg

type MermaidPlacement =
    | NoMermaidGeometry
    | OneColumnPlacement
    | LeftColumnPlacement
    | RightColumnPlacement

type private MermaidGeometry =
    { WidthCm: float
      HeightCm: float }

type private MermaidScale =
    { X: float
      Y: float }

type private MermaidRenderResult =
    { Path: string
      Created: bool
      Iteration: int
      LectureName: string option
      SlideNumber: int
      TargetFontSize: int
      InputFontSize: int
      Scale: MermaidScale
      SizeErrorPctOpt: float option }

let private oneColumnGeometry =
    { WidthCm = defaultScreenSizes.OneColHolderSize.X
      HeightCm = defaultScreenSizes.OneColHolderSize.Y }

let private twoColumnGeometry =
    { WidthCm = defaultScreenSizes.TwoColHolderSize.X
      HeightCm = defaultScreenSizes.TwoColHolderSize.Y }

let private emuPerCm = 360000.0

let private scaleGeometry (pct: int) (geometry: MermaidGeometry) =
    let scale = float pct / 50.0

    { WidthCm = geometry.WidthCm * scale
      HeightCm = geometry.HeightCm * scale }

let private treeReducedGeometry (slideMetaOpt: SlideMeta option) (geometry: MermaidGeometry) =
    match slideMetaOpt |> Option.bind _.Tree with
    | Some tree ->
        let treeWidthPct = tree.WidthPct |> Option.defaultValue defaultTreeWidthPct
        let contentPct = 100 - treeWidthPct

        { WidthCm = geometry.WidthCm * float contentPct / 100.0
          HeightCm = geometry.HeightCm * float contentPct / 100.0 }
    | None ->
        geometry

let private colAdjustedGeometry (slideMetaOpt: SlideMeta option) (pctSelector: int -> int) (geometry: MermaidGeometry) =
    slideMetaOpt
    |> Option.bind _.ColAdjustWidthPct
    |> Option.map pctSelector
    |> Option.map (fun pct -> if pct = 50 then geometry else scaleGeometry pct geometry)
    |> Option.defaultValue geometry

/// When `lhsbig`/`rhsbig` applies on this side, extend the geometry's height by the
/// title-row vertical so Mermaid figures get sized for the upward-expanded placeholder.
let private bigExpandedGeometry
    (templateGeometry: TemplateLayoutGeometry option)
    (isBigSide: bool)
    (geometry: MermaidGeometry) =
    match templateGeometry, isBigSide with
    | Some tg, true ->
        let extraCm = float tg.UpwardExpansionEmu / emuPerCm
        { geometry with HeightCm = geometry.HeightCm + extraCm }
    | _ ->
        geometry

let private geometryForPlacement
    (templateGeometry: TemplateLayoutGeometry option)
    (slide: ParsedSlide)
    placement =
    let slideMeta = slide.SlideMeta
    let lhsBig = slideMeta |> Option.exists _.LhsBig
    let rhsBig = slideMeta |> Option.exists _.RhsBig

    match placement with
    | NoMermaidGeometry -> None
    | OneColumnPlacement ->
        oneColumnGeometry
        |> treeReducedGeometry slideMeta
        |> Some
    | LeftColumnPlacement ->
        twoColumnGeometry
        |> colAdjustedGeometry slideMeta id
        |> treeReducedGeometry slideMeta
        |> bigExpandedGeometry templateGeometry lhsBig
        |> Some
    | RightColumnPlacement ->
        twoColumnGeometry
        |> colAdjustedGeometry slideMeta (fun pct -> 100 - pct)
        |> treeReducedGeometry slideMeta
        |> bigExpandedGeometry templateGeometry rhsBig
        |> Some

let private clampFontSize (minFont: int) (maxFont: int) (fontSize: int) =
    fontSize |> max minFont |> min maxFont

let private quantizeScale (scale: float) =
    Math.Round(scale, 2, MidpointRounding.AwayFromZero)

let private formatScale (scale: float) =
    quantizeScale scale
    |> fun s -> s.ToString("0.00", CultureInfo.InvariantCulture)

let private formatScale2 (scale: MermaidScale) =
    $"{formatScale scale.X}x{formatScale scale.Y}"

let private unitScale = { X = 1.0; Y = 1.0 }

let private mergeScale (left: MermaidScale) (right: MermaidScale) =
    { X = left.X * right.X |> quantizeScale
      Y = left.Y * right.Y |> quantizeScale }

let private viewportSize (path: string) =
    File.ReadAllText path
    |> svgViewportSize

let private svgUnitToPtScale (target: MermaidGeometry) (actual: XYSize) =
    let widthPt = target.WidthCm * 72.0 / 2.54
    let heightPt = target.HeightCm * 72.0 / 2.54
    min (widthPt / actual.X) (heightPt / actual.Y)

let private apparentFontSize (inputFontSize: int) (target: MermaidGeometry) (actual: XYSize) =
    float inputFontSize * svgUnitToPtScale target actual

let private fontSizeErrorPct (targetFontSize: int) (inputFontSize: int) (target: MermaidGeometry) (actual: XYSize) =
    let apparent = apparentFontSize inputFontSize target actual
    (apparent / float targetFontSize - 1.0) * 100.0

let private slideLabel (slide: ParsedSlide option) =
    match slide with
    | Some s ->
        match s.SlideTitle with
        | Some title -> $"logical slide {s.SlideNumber} ({title})"
        | None -> $"logical slide {s.SlideNumber}"
    | None ->
        "unknown slide"

let private printMermaidRenderSummary (result: MermaidRenderResult) =
    let tolPct = DefaultParameters.mermaidDefaults.PositiveSizeErrorTolerance * 100.0
    let normalizedErrOpt =
        result.SizeErrorPctOpt
        |> Option.map (fun err -> if abs err <= tolPct then 0.0 else err)

    let errText =
        normalizedErrOpt
        |> Option.map (fun err -> sprintf "%+.1f%%" err)
        |> Option.defaultValue "n/a"

    let inputText =
        match normalizedErrOpt with
        | Some err when err < 0.0 -> $" input font size {result.InputFontSize}"
        | _ -> ""

    let lectureText = result.LectureName |> Option.defaultValue "unknown-lecture"
    printfn $"Mermaid {lectureText} slide {result.SlideNumber} iteration {result.Iteration} target font size {result.TargetFontSize}{inputText} scale={formatScale2 result.Scale} size error {errText}"

let private tryAdjustedScale (currentScale: MermaidScale) (targetFontSize: int) (inputFontSize: int) (target: MermaidGeometry) (actual: XYSize) =
    let apparent = apparentFontSize inputFontSize target actual
    let factor = apparent / float targetFontSize |> quantizeScale
    let desiredScale =
        { X = currentScale.X * factor |> quantizeScale
          Y = currentScale.Y * factor |> quantizeScale }

    if desiredScale.X > currentScale.X || desiredScale.Y > currentScale.Y then Some desiredScale else None

let renderMermaidSvg
        (info: MermaidMarkdownInfo)
        (deckMeta: DeckMetaData option)
        (slide: ParsedSlide option)
        (placement: MermaidPlacement)
        (mmd: MermaidBlockData) =
    let slideText = slideLabel slide
    let lectureName =
        deckMeta
        |> Option.bind _.SourceMdPath
        |> Option.map Path.GetFileNameWithoutExtension
        |> Option.orElse info.LectureName
    let slideNumber =
        match deckMeta, slide with
        | Some meta, Some slideData ->
            DeckMetaData.pptSlideNumber slideData.SlideNumber meta |> Option.defaultValue slideData.SlideNumber
        | _, Some slideData ->
            slideData.SlideNumber
        | _ ->
            0
    let targetFontSize =
        match mmd.FontSizePxOpt, deckMeta with
        | Some fontSize, _ -> fontSize
        | None, Some meta -> meta.GlobalMermaidFontSize
        | None, None -> DefaultParameters.deckDefaults.GlobalMermaidFontSize

    let geometryOpt = slide |> Option.bind (fun s -> geometryForPlacement info.TemplateLayoutGeometry s placement)
    let requestedScale =
        let s = mmd.ScaleOpt |> Option.defaultValue 1.0 |> quantizeScale
        { X = s; Y = s }
    let rawBase = addSvgVariantToCache info slide mmd.MermaidText targetFontSize 1.0 1.0
    let rawSize = viewportSize rawBase.Path
    // Aspect-fit padding is no longer applied here — mermaid SVGs are cached at their
    // natural aspect and `PptxLayout.applyTargetBoundsInAllSlides` aspect-fits the pic
    // shape at insertion time. We still drive font auto-sizing from the target geometry
    // so the rendered text-per-cm matches the placeholder area.
    let fitScale =
        geometryOpt
        |> Option.map (fun target -> apparentFontSize targetFontSize target rawSize / float targetFontSize)
        |> Option.defaultValue 1.0
    let autoScale =
        if fitScale > 1.0 then
            { X = quantizeScale fitScale
              Y = quantizeScale fitScale }
        else
            unitScale
    let baseScale = mergeScale requestedScale autoScale
    let baseResult = addSvgVariantToCache info slide mmd.MermaidText targetFontSize baseScale.X baseScale.Y

    let mkResult path created iteration inputFont scale errOpt =
        { Path = path
          Created = created
          Iteration = iteration
          LectureName = lectureName
          SlideNumber = slideNumber
          TargetFontSize = targetFontSize
          InputFontSize = inputFont
          Scale = scale
          SizeErrorPctOpt = errOpt }

    let finalResult =
        match geometryOpt, deckMeta with
        | None, _
        | _, None ->
            mkResult baseResult.Path baseResult.Created 1 targetFontSize baseScale None
        | Some target, Some _ when mmd.FontSizePxOpt.IsSome ->
            let errPct = fontSizeErrorPct targetFontSize targetFontSize target (viewportSize baseResult.Path)
            mkResult baseResult.Path baseResult.Created 1 targetFontSize baseScale (Some errPct)
        | Some target, Some meta ->
            let tolPct = DefaultParameters.mermaidDefaults.PositiveSizeErrorTolerance * 100.0
            let initialSize = viewportSize baseResult.Path
            let initialErrPct = fontSizeErrorPct targetFontSize targetFontSize target initialSize

            if initialErrPct > tolPct then
                match tryAdjustedScale baseScale targetFontSize targetFontSize target initialSize with
                | Some finalScale ->
                    let final = addSvgVariantToCache info slide mmd.MermaidText targetFontSize finalScale.X finalScale.Y
                    let finalErrPct = fontSizeErrorPct targetFontSize targetFontSize target (viewportSize final.Path)

                    if finalErrPct > tolPct then
                        let message = $"Mermaid autosizing produced an unexpected positive size error of {finalErrPct:F1}%% after scaling on {slideText}. Try simplifying the diagram or adjusting fontSize."
                        raiseStandardErrorSameMessage SvgProcessingError message

                    mkResult final.Path final.Created 2 targetFontSize finalScale (Some finalErrPct)
                | None ->
                    let message = $"Mermaid autosizing could not eliminate a size overflow of {initialErrPct:F1}%% on {slideText}. Simplify the diagram content, reduce fontSize, or increase colwidth for this slide."
                    raiseStandardErrorSameMessage SvgProcessingError message
            elif initialErrPct < -5.0 then
                let fit = svgUnitToPtScale target initialSize
                let desiredInputFontSize = float targetFontSize / fit |> Math.Ceiling |> int
                let actualInputFontSize =
                    desiredInputFontSize
                    |> clampFontSize meta.GlobalMermaidMinScaledFontSize meta.GlobalMermaidMaxInputFontSize

                if actualInputFontSize > targetFontSize then
                    let rerendered = addSvgVariantToCache info slide mmd.MermaidText actualInputFontSize baseScale.X baseScale.Y
                    let rerenderedSize = viewportSize rerendered.Path
                    let rerenderedErrPct = fontSizeErrorPct targetFontSize actualInputFontSize target rerenderedSize

                    if rerenderedErrPct > tolPct then
                        match tryAdjustedScale baseScale targetFontSize actualInputFontSize target rerenderedSize with
                        | Some finalScale ->
                            let final = addSvgVariantToCache info slide mmd.MermaidText actualInputFontSize finalScale.X finalScale.Y
                            let finalErrPct = fontSizeErrorPct targetFontSize actualInputFontSize target (viewportSize final.Path)

                            if finalErrPct > tolPct then
                                let message = $"Mermaid autosizing produced an unexpected positive size error of {finalErrPct:F1}%% after font adjustment on {slideText}. Try simplifying the diagram or adjusting fontSize."
                                raiseStandardErrorSameMessage SvgProcessingError message

                            mkResult final.Path final.Created 2 actualInputFontSize finalScale (Some finalErrPct)
                        | None ->
                            let message = $"Mermaid autosizing could not eliminate a size overflow of {rerenderedErrPct:F1}%% after font adjustment on {slideText}. Simplify the diagram content or increase colwidth for this slide."
                            raiseStandardErrorSameMessage SvgProcessingError message
                    else
                        mkResult rerendered.Path rerendered.Created 2 actualInputFontSize baseScale (Some rerenderedErrPct)
                else
                    mkResult baseResult.Path baseResult.Created 1 targetFontSize baseScale (Some initialErrPct)
            else
                mkResult baseResult.Path baseResult.Created 1 targetFontSize baseScale (Some initialErrPct)

    if finalResult.Created && mmd.FontSizePxOpt.IsNone && deckMeta.IsSome && geometryOpt.IsSome then
        printMermaidRenderSummary finalResult

    finalResult.Path
