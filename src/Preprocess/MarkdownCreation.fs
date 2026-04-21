module MarkdownCreation

open System
open System.Globalization
open System.IO
open System.Security.Cryptography
open BuildTypes
open DefaultParameters
open ErrorHandling
open Utilities
open PreprocessParsing
open SlideSvg

let private approxMarkdownBlankLinePts = 18m

let private deckFontSizeOpt (pts: int) =
    if pts > 0 then Some pts else None

let private effectiveMarkdownTextFontPts (slideNumber: int) (deck: Deck) =
    getMetadataForSlide deck slideNumber
    |> fun md -> md.GlobalTextFontSize
    |> deckFontSizeOpt
    |> Option.map decimal
    |> Option.defaultValue approxMarkdownBlankLinePts

let private vSpaceBlankLines (slideNumber: int) (deck: Deck) (lineUnits: decimal) =
    let textPts = effectiveMarkdownTextFontPts slideNumber deck

    lineUnits * approxMarkdownBlankLinePts / textPts
    |> float
    |> Math.Ceiling
    |> int
    |> max 1
    |> List.replicate <| ""

let private toMarkdownAbsolutePath (path: string) =
    Path.GetFullPath(path).Replace('\\', '/')

let private getHash256 (text: string) : string =
    use sha = SHA256.Create()
    let bytes = Text.Encoding.UTF8.GetBytes text
    let hash = sha.ComputeHash bytes
    hash |> Array.map (fun b -> b.ToString("x2")) |> String.concat ""

type private MermaidGeometry =
    { WidthCm: float
      HeightCm: float }

type private MermaidCacheResult =
    { Path: string
      Created: bool }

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

type MermaidPlacement =
    | NoMermaidGeometry
    | OneColumnPlacement
    | LeftColumnPlacement
    | RightColumnPlacement

let private oneColumnGeometry =
    { WidthCm = defaultScreenSizes.OneColHolderSize.X
      HeightCm = defaultScreenSizes.OneColHolderSize.Y }

let private twoColumnGeometry =
    { WidthCm = defaultScreenSizes.TwoColHolderSize.X
      HeightCm = defaultScreenSizes.TwoColHolderSize.Y }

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

let private geometryForPlacement (slide: ParsedSlide) placement =
    let slideMeta = slide.SlideMeta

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
        |> Some
    | RightColumnPlacement ->
        twoColumnGeometry
        |> colAdjustedGeometry slideMeta (fun pct -> 100 - pct)
        |> treeReducedGeometry slideMeta
        |> Some

let private clampFontSize (minFont: int) (maxFont: int) (fontSize: int) =
    fontSize |> max minFont |> min maxFont

let private quantizeScale (scale: float) =
    Math.Round(scale, 2, MidpointRounding.AwayFromZero)

let private quantizeScale2 (scale: MermaidScale) =
    { X = quantizeScale scale.X
      Y = quantizeScale scale.Y }

let private formatScale (scale: float) =
    quantizeScale scale
    |> fun s -> s.ToString("0.00", CultureInfo.InvariantCulture)

let private formatScale2 (scale: MermaidScale) =
    $"{formatScale scale.X}x{formatScale scale.Y}"

let private unitScale = { X = 1.0; Y = 1.0 }

let private sanitizeCachePrefixPart (text: string) =
    text
    |> Seq.map (fun ch -> if Char.IsLetterOrDigit ch then Char.ToLowerInvariant ch else '_')
    |> Seq.toArray
    |> String
    |> fun s -> s.Trim '_'

let private cacheDebugPrefix (info: MermaidMarkdownInfo) (slide: ParsedSlide option) =
    match info.LectureName, slide with
    | Some lectureName, Some slideData ->
        let lecturePart = sanitizeCachePrefixPart lectureName
        let pptSlideNumber =
            info.DeckMeta
            |> Option.bind (DeckMetaData.pptSlideNumber slideData.SlideNumber)
            |> Option.defaultValue slideData.SlideNumber
        if String.IsNullOrWhiteSpace lecturePart then
            ""
        else
            $"{lecturePart}_{pptSlideNumber}_"
    | _ ->
        ""

let private fitToAspectScale (target: MermaidGeometry) (actual: XYSize) =
    let targetAspect = target.WidthCm / target.HeightCm
    let actualAspect = actual.X / actual.Y

    if actualAspect < targetAspect then
        { X = quantizeScale (targetAspect / actualAspect)
          Y = 1.0 }
    elif actualAspect > targetAspect then
        { X = 1.0
          Y = quantizeScale (actualAspect / targetAspect) }
    else
        unitScale

let private aspectPaddedSize (actual: XYSize) (scale: MermaidScale) =
    XYSize.toXYSize(actual.X * scale.X, actual.Y * scale.Y)

let private mergeScale (left: MermaidScale) (right: MermaidScale) =
    { X = left.X * right.X |> quantizeScale
      Y = left.Y * right.Y |> quantizeScale }

// wrappingWidth: {wrappingWidth.ToString("0.###", CultureInfo.InvariantCulture)}
// tempo

let private addMermaidFrontMatter (fontSize: int) (mermaidText: string) =
    let fontSizeIncrease = float fontSize / float defaultMermaidFontSizePx
    let wrappingWidth =
        defaultMermaidWrappingWidth
        * (fontSizeIncrease / (1.0 + (fontSizeIncrease - 1.0) / dynamicWrappingIncreaseDivisor))
    let wrappingWidthText = 
        if dynamicWrappingIncreaseDivisor >= 1.0 then 
            $"""wrappingWidth: {wrappingWidth.ToString("0.###", CultureInfo.InvariantCulture)}""" 
        else ""

    $"""---
config:
  theme: base
  layout: {DefaultParameters.mermaidLayoutType}
  flowchart:
    defaultRenderer: {DefaultParameters.mermaidLayoutType}
    htmlLabels: true
    useMaxWidth: false
    {wrappingWidthText}
  themeVariables:
    fontSize: {fontSize}px
---

{mermaidText}"""

let private cacheStem (prefix: string) (hash: string) (fontSize: int) (scale: MermaidScale) =
    $"{prefix}{hash}_font={fontSize}_scale={formatScale2 scale}"

let private addSvgVariantToCache
        (info: MermaidMarkdownInfo)
        (slide: ParsedSlide option)
        (mermaidText: string)
        (fontSize: int)
        (scale: MermaidScale)
    : MermaidCacheResult =
    if scale.X < 1.0 || scale.Y < 1.0 then
        let message = $"Mermaid scale must be >= 1.0 in both dimensions, got {formatScale2 scale}"
        raiseStandardErrorSameMessage SvgProcessingError message

    ensureDir info.MermaidCacheDir

    let actualScale = quantizeScale2 scale
    let configuredText = addMermaidFrontMatter fontSize mermaidText
    let hash = getHash256 configuredText
    let prefix = cacheDebugPrefix info slide
    let baseStem = cacheStem prefix hash fontSize unitScale
    let baseSvgPath = Path.Combine(info.MermaidCacheDir, baseStem + ".svg")
    let mutable created = false

    if not (File.Exists baseSvgPath) then
        created <- true
        let mmdPath = Path.Combine(info.MermaidCacheDir, baseStem + ".mmd")
        writeUtf8NoBom mmdPath configuredText
        let args = $"-i \"{mmdPath}\" -o \"{baseSvgPath}\" -e svg"
        info.RunMermaid info.MermaidCmd args

        if not (File.Exists baseSvgPath) then
            let message = $"Mermaid CLI did not generate expected SVG: {baseSvgPath}"
            raisePresentationBuildError (AssetGenerationFailed (Some message, baseSvgPath, message))

        File.ReadAllText baseSvgPath
        |> svgPowerPointText
        |> writeUtf8NoBom baseSvgPath

        if File.Exists mmdPath then
            File.Delete mmdPath

    if actualScale = unitScale then
        { Path = baseSvgPath
          Created = created }
    else
        let scaledStem = cacheStem prefix hash fontSize actualScale
        let scaledSvgPath = Path.Combine(info.MermaidCacheDir, scaledStem + ".svg")
        let scaledCreated = not (File.Exists scaledSvgPath)

        if scaledCreated then
            created <- true
            File.ReadAllText baseSvgPath
            |> fun svg -> svgScaleXY svg actualScale.X actualScale.Y
            |> writeUtf8NoBom scaledSvgPath

        { Path = scaledSvgPath
          Created = created || scaledCreated }

let addSVGToCacheIfNeeded
        (info: MermaidMarkdownInfo)
        (mermaidText: string)
        (fontSize: int)
        (xScale: float)
        (yScale: float)
    : string =
    addSvgVariantToCache info None mermaidText fontSize { X = xScale; Y = yScale }
    |> _.Path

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
    let tolPct = DefaultParameters.mermaidPositiveSizeErrorTolerance * 100.0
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

let private renderMermaidSvg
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

    let geometryOpt = slide |> Option.bind (fun s -> geometryForPlacement s placement)
    let requestedScale = { X = (mmd.ScaleOpt |> Option.defaultValue 1.0 |> quantizeScale); Y = 1.0 }
    let rawBase = addSvgVariantToCache info slide mmd.MermaidText targetFontSize unitScale
    let rawSize = viewportSize rawBase.Path
    let aspectScale =
        geometryOpt
        |> Option.map (fun target -> fitToAspectScale target rawSize)
        |> Option.defaultValue unitScale
    let fitScale =
        geometryOpt
        |> Option.map (fun target -> apparentFontSize targetFontSize target (aspectPaddedSize rawSize aspectScale) / float targetFontSize)
        |> Option.defaultValue 1.0
    let autoScale =
        if fitScale > 1.0 then
            { X = quantizeScale fitScale
              Y = quantizeScale fitScale }
        else
            unitScale
    let baseScale = mergeScale requestedScale (mergeScale aspectScale autoScale)
    let baseResult = addSvgVariantToCache info slide mmd.MermaidText targetFontSize baseScale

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
        | Some target, Some meta when mmd.FontSizePxOpt.IsSome ->
            let errPct = fontSizeErrorPct targetFontSize targetFontSize target (viewportSize baseResult.Path)
            mkResult baseResult.Path baseResult.Created 1 targetFontSize baseScale (Some errPct)
        | Some target, Some meta ->
            let tolPct = DefaultParameters.mermaidPositiveSizeErrorTolerance * 100.0
            let initialSize = viewportSize baseResult.Path
            let initialErrPct = fontSizeErrorPct targetFontSize targetFontSize target initialSize

            if initialErrPct > tolPct then
                match tryAdjustedScale baseScale targetFontSize targetFontSize target initialSize with
                | Some finalScale ->
                    let final = addSvgVariantToCache info slide mmd.MermaidText targetFontSize finalScale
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
                    let rerendered = addSvgVariantToCache info slide mmd.MermaidText actualInputFontSize baseScale
                    let rerenderedSize = viewportSize rerendered.Path
                    let rerenderedErrPct = fontSizeErrorPct targetFontSize actualInputFontSize target rerenderedSize

                    if rerenderedErrPct > tolPct then
                        match tryAdjustedScale baseScale targetFontSize actualInputFontSize target rerenderedSize with
                        | Some finalScale ->
                            let final = addSvgVariantToCache info slide mmd.MermaidText actualInputFontSize finalScale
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

let private createMermaidLinkWithPlacement
        (info: MermaidMarkdownInfo)
        (deckMeta: DeckMetaData option)
        (slide: ParsedSlide option)
        (placement: MermaidPlacement)
        (mmd: MermaidBlockData)
    : ParseOutput =
    let svgPath = renderMermaidSvg info deckMeta slide placement mmd
    MDLine $"![]({toMarkdownAbsolutePath svgPath})"

let createMermaidLink (info: MermaidMarkdownInfo) (mmd: MermaidBlockData) : ParseOutput =
    createMermaidLinkWithPlacement info None None NoMermaidGeometry mmd

let private createMermaidLinkForSlide (info: MermaidMarkdownInfo) (deck: Deck) (slide: ParsedSlide) placement (mmd: MermaidBlockData) : ParseOutput =
    createMermaidLinkWithPlacement info (Some (getMetadataForSlide deck slide.SlideNumber)) (Some slide) placement mmd

let replaceMermaidBlocksWithLinks (info: MermaidMarkdownInfo) (parsed: ParseOutput list) : ParseOutput list =
    parsed
    |> List.map (function
        | MermaidBlock mmd -> createMermaidLink info mmd
        | item -> item)

let private twoColumnMarkdown (col1: string list) (col2: string list) : string list =
    let colMark (s: string) =
        ":::" + if s = "" then "" else " " + s

    let column colContent =
        [ colMark "column" ] @ colContent @ [ colMark "" ]

    [ colMark "columns" ]
    @ column col1
    @ column col2
    @ [ colMark "" ]

let rec parseOutputToPandocMarkdown
        (paths: MermaidAssetPaths option)
        (mermaidInfo: MermaidMarkdownInfo option)
        (deck: Deck)
        (slide: ParsedSlide option)
        (placement: MermaidPlacement)
        (slideNumber: int)
        (item: ParseOutput)
    : string list =
    match item with
    | MDLine text ->
        match paths with
        | Some assetPaths -> [ PreprocessParsing.rewriteMarkdownImageReferences assetPaths text ]
        | None -> [ text ]
    | MDHeader _ -> []
    | MDSection _ -> []
    | MDRule -> [ "---" ]
    | VSpace (lineUnits, _) ->
        vSpaceBlankLines slideNumber deck lineUnits
    | MermaidBlock mmd ->
        match mermaidInfo with
        | Some info ->
            let rendered =
                match slide with
                | Some slideData -> createMermaidLinkForSlide info deck slideData placement mmd
                | None -> createMermaidLink info mmd

            match rendered with
            | MDLine line -> [ line ]
            | _ -> raisePresentationBuildError (UnknownError "Mermaid link creation should produce a markdown image line.")
        | None ->
            raisePresentationBuildError (UnknownError $"Mermaid block on slide {slideNumber} requires Mermaid markdown creation info.")
    | MetaData _ -> []

let mainPlaceHolderContentToPandocMarkdown
        (paths: MermaidAssetPaths option)
        (mermaidInfo: MermaidMarkdownInfo option)
        (deck: Deck)
        (slide: ParsedSlide)
        (placement: MermaidPlacement)
        (content: MainPlaceHolderContent)
    : string list =
    let effectivePlacement =
        match content with
        | MermaidHolder _ -> placement
        | TextHolder _
        | OtherContent _ -> NoMermaidGeometry

    let items =
        match content with
        | TextHolder po
        | MermaidHolder po
        | OtherContent po -> po

    items
    |> List.collect (parseOutputToPandocMarkdown paths mermaidInfo deck (Some slide) effectivePlacement slide.SlideNumber)

let placeHolderLayoutToPandocMarkdown
        (paths: MermaidAssetPaths option)
        (mermaidInfo: MermaidMarkdownInfo option)
        (deck: Deck)
        (slide: ParsedSlide)
        (layout: PlaceHolderLayout)
    : string list =
    match layout with
    | TwoColumn (lhs, rhs) ->
        let lhsMD = mainPlaceHolderContentToPandocMarkdown paths mermaidInfo deck slide LeftColumnPlacement lhs
        let rhsMD = mainPlaceHolderContentToPandocMarkdown paths mermaidInfo deck slide RightColumnPlacement rhs
        twoColumnMarkdown lhsMD rhsMD
    | OneColumn content ->
        mainPlaceHolderContentToPandocMarkdown paths mermaidInfo deck slide OneColumnPlacement content
    | Section title ->
        [ $"# {title}" ]

let parsedSlideToPandocMarkdown (paths: MermaidAssetPaths option) (mermaidInfo: MermaidMarkdownInfo option) (deck: Deck) (slide: ParsedSlide) : string list =
    match slide.Layout with
    | Section s ->
        [ ""; $"{s}" ]
    | _ ->
        let titleText =
            slide.SlideTitle
            |> Option.defaultWith (fun () ->
                let message = $"Logical slide {slide.SlideNumber} is missing a slide title."
                raiseStandardErrorSameMessage MarkdownParsingError message)

        "" :: $"## {titleText}" :: placeHolderLayoutToPandocMarkdown paths mermaidInfo deck slide slide.Layout

let deckToPandocMarkdown (paths: MermaidAssetPaths option) (mermaidInfo: MermaidMarkdownInfo option) (deck: Deck) : string =
    let firstSlide =
        deck.FirstSlide
        |> List.collect (parseOutputToPandocMarkdown paths mermaidInfo deck None NoMermaidGeometry 0)

    let slides =
        deck.Slides
        |> List.collect (parsedSlideToPandocMarkdown paths mermaidInfo deck)

    firstSlide @ slides
    |> String.concat "\n"

let private cacheMermaidContentSvgs (info: MermaidMarkdownInfo) (deck: Deck) (slide: ParsedSlide) placement content =
    let effectivePlacement =
        match content with
        | MermaidHolder _ -> placement
        | TextHolder _
        | OtherContent _ -> NoMermaidGeometry

    let items =
        match content with
        | TextHolder po
        | MermaidHolder po
        | OtherContent po -> po

    let deckMeta = getMetadataForSlide deck slide.SlideNumber

    items
    |> List.iter (function
        | MermaidBlock mmd -> renderMermaidSvg info (Some deckMeta) (Some slide) effectivePlacement mmd |> ignore
        | _ -> ())

let cacheDeckMermaidSvgs (info: MermaidMarkdownInfo) (deck: Deck) =
    deck.Slides
    |> List.iter (fun slide ->
        match slide.Layout with
        | Section _ -> ()
        | OneColumn content ->
            cacheMermaidContentSvgs info deck slide OneColumnPlacement content
        | TwoColumn (lhs, rhs) ->
            cacheMermaidContentSvgs info deck slide LeftColumnPlacement lhs
            cacheMermaidContentSvgs info deck slide RightColumnPlacement rhs)
