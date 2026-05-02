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

/// Pass-2 inputs computed from a pass-1 measurement and effective deck metadata.
/// `WrappingWidth` is in SVG px; `InputFontSize` in px.
type private Pass2Plan =
    { WrappingWidth: float
      InputFontSize: int
      PredictedFit: float
      AspectRatio: float
      Pass1Fit: float }

/// Decide whether pass 2 should run, and if so what (wrap, font) to use.
/// Returns None when pass 1 alone is sufficient.
let private planPass2
        (target: MermaidGeometry)
        (pass1Size: XYSize)
        (targetFontSize: int)
        (meta: DeckMetaData) =
    if not meta.GlobalMermaidSizeUp then
        None
    else
        let targetWidthPt = target.WidthCm * 72.0 / 2.54
        let targetHeightPt = target.HeightCm * 72.0 / 2.54
        let targetAspect = target.WidthCm / target.HeightCm
        let svgAspect = pass1Size.X / pass1Size.Y
        let aspectRatio = targetAspect / svgAspect
        let pass1Fit = svgUnitToPtScale target pass1Size
        let predFit = sqrt (targetWidthPt * targetHeightPt / (pass1Size.X * pass1Size.Y))

        let wrapMultPct = meta.GlobalMermaidWrapMult
        let fontMultPct = meta.GlobalMermaidFontMult
        let aspectTol = mermaidDefaults.AspectTolerance
        let fitTol = 0.05

        let aspectMismatch = abs (log aspectRatio) > log (1.0 + aspectTol)
        let fitMismatch = abs (pass1Fit - 1.0) > fitTol
        let userTweak = wrapMultPct <> 100 || fontMultPct <> 100

        if not (aspectMismatch || fitMismatch || userTweak) then
            None
        else
            let wrapBase = mermaidDefaults.WrappingWidth
            let wrapHeuristic = wrapBase * sqrt aspectRatio
            let wrapWithMult = wrapHeuristic * float wrapMultPct / 100.0
            let wrapMin = wrapBase * mermaidDefaults.MinWrappingWidthFactor
            let wrapMax = wrapBase * mermaidDefaults.MaxWrappingWidthFactor
            let wrap2 = wrapWithMult |> max wrapMin |> min wrapMax

            let fontHeuristic = float targetFontSize / predFit
            let fontWithMult = fontHeuristic * float fontMultPct / 100.0
            let font2 =
                fontWithMult
                |> max (float meta.GlobalMermaidMinScaledFontSize)
                |> min (float meta.GlobalMermaidMaxInputFontSize)
                |> Math.Round
                |> int

            Some
                { WrappingWidth = wrap2
                  InputFontSize = font2
                  PredictedFit = predFit
                  AspectRatio = aspectRatio
                  Pass1Fit = pass1Fit }

/// Apply final uniform pad so apparent_pt → target if there's slack, then handle overflow
/// via the existing shrink-scale fallback. Returns (path, created, scale, errPct).
let private finaliseRender
        (info: MermaidMarkdownInfo)
        (slide: ParsedSlide option)
        (mmd: MermaidBlockData)
        (target: MermaidGeometry)
        (slideText: string)
        (targetFontSize: int)
        (inputFontSize: int)
        (wrappingWidthOpt: float option)
        (renderedPath: string)
        (renderedCreated: bool)
        (requestedScale: MermaidScale) =
    let renderedSize = viewportSize renderedPath
    let fitScale = apparentFontSize inputFontSize target renderedSize / float targetFontSize
    let autoScale =
        if fitScale > 1.0 then
            { X = quantizeScale fitScale; Y = quantizeScale fitScale }
        else
            unitScale
    let baseScale = mergeScale requestedScale autoScale
    let baseResult = addSvgVariantToCache info slide mmd.MermaidText inputFontSize wrappingWidthOpt baseScale.X baseScale.Y
    let baseSize = viewportSize baseResult.Path
    let baseErrPct = fontSizeErrorPct targetFontSize inputFontSize target baseSize
    let tolPct = mermaidDefaults.PositiveSizeErrorTolerance * 100.0

    if baseErrPct > tolPct then
        match tryAdjustedScale baseScale targetFontSize inputFontSize target baseSize with
        | Some finalScale ->
            let final = addSvgVariantToCache info slide mmd.MermaidText inputFontSize wrappingWidthOpt finalScale.X finalScale.Y
            let finalErrPct = fontSizeErrorPct targetFontSize inputFontSize target (viewportSize final.Path)

            if finalErrPct > tolPct then
                let message = $"Mermaid autosizing produced an unexpected positive size error of {finalErrPct:F1}%% after scaling on {slideText}. Try simplifying the diagram or adjusting fontSize."
                raiseStandardErrorSameMessage SvgProcessingError message

            final.Path, final.Created || baseResult.Created, finalScale, Some finalErrPct
        | None ->
            let message = $"Mermaid autosizing could not eliminate a size overflow of {baseErrPct:F1}%% on {slideText}. Simplify the diagram content, reduce fontSize, or increase colwidth for this slide."
            raiseStandardErrorSameMessage SvgProcessingError message
    else
        baseResult.Path, baseResult.Created, baseScale, Some baseErrPct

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
    let pass1 = addSvgVariantToCache info slide mmd.MermaidText targetFontSize None 1.0 1.0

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
            mkResult pass1.Path pass1.Created 1 targetFontSize requestedScale None
        | Some target, Some _ when mmd.FontSizePxOpt.IsSome ->
            let path, created, scale, errPct =
                finaliseRender info slide mmd target slideText targetFontSize targetFontSize None pass1.Path pass1.Created requestedScale
            mkResult path created 1 targetFontSize scale errPct
        | Some target, Some meta ->
            let pass1Size = viewportSize pass1.Path

            match planPass2 target pass1Size targetFontSize meta with
            | None ->
                let path, created, scale, errPct =
                    finaliseRender info slide mmd target slideText targetFontSize targetFontSize None pass1.Path pass1.Created requestedScale
                mkResult path created 1 targetFontSize scale errPct
            | Some plan ->
                let pass2 = addSvgVariantToCache info slide mmd.MermaidText plan.InputFontSize (Some plan.WrappingWidth) 1.0 1.0
                let path, created, scale, errPct =
                    finaliseRender info slide mmd target slideText targetFontSize plan.InputFontSize (Some plan.WrappingWidth) pass2.Path pass2.Created requestedScale
                mkResult path (created || pass2.Created) 2 plan.InputFontSize scale errPct

    if finalResult.Created && mmd.FontSizePxOpt.IsNone && deckMeta.IsSome && geometryOpt.IsSome then
        printMermaidRenderSummary finalResult

    finalResult.Path
