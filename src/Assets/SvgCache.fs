module SvgCache

// On-disk cache for Mermaid SVG variants. Given a Mermaid source plus font-size and scale
// parameters, looks up or invokes the Mermaid CLI (`mmdc -e svg`) to render an SVG,
// post-processes it for PowerPoint compatibility (`SlideSvg.svgPowerPointText`), and
// stamps the output under `assetCache/`. Cache key is a SHA-256 of the configured front
// matter + body. Driven by `AutosizeMermaid` during preprocessing.

open System
open System.Globalization
open System.IO
open System.Security.Cryptography
open AppTypes
open DefaultParameters
open ErrorHandling
open SlideSvg
open Utilities

type SvgVariantResult =
    { Path: string
      Created: bool }

type private MermaidScale =
    { X: float
      Y: float }

let private getHash256 (text: string) : string =
    use sha = SHA256.Create()
    let bytes = Text.Encoding.UTF8.GetBytes text
    let hash = sha.ComputeHash bytes
    hash |> Array.map (fun b -> b.ToString("x2")) |> String.concat ""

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

let private addMermaidFrontMatter (mermaidLinear: bool) (wrappingWidthOpt: float option) (fontSize: int) (mermaidText: string) =
    let wrappingWidthText =
        match wrappingWidthOpt with
        | Some wrap -> $"""wrappingWidth: {wrap.ToString("0.###", CultureInfo.InvariantCulture)}"""
        | None -> ""

    let elkText =
        if mermaidLinear then
            "\n  elk:\n    nodePlacementStrategy: LINEAR_SEGMENTS"
        else
            ""

    let layoutType =
        if mermaidLinear then
            printfn "Using linear Mermaid layout for this slide, with elk nodePlacementStrategy: LINEAR_SEGMENTS"
            "elk"
        else
            mermaidDefaults.LayoutType


    $"""---
config:
  theme: base
  layout: {layoutType}{elkText}
  flowchart:
    defaultRenderer: {layoutType}
    htmlLabels: true
    useMaxWidth: false
    {wrappingWidthText}
  themeVariables:
    fontSize: {fontSize}px
---

{mermaidText}"""

let private cacheStem (prefix: string) (hash: string) (fontSize: int) (scale: MermaidScale) =
    $"{prefix}{hash}_font={fontSize}_scale={formatScale2 scale}"

let addSvgVariantToCache
        (info: MermaidMarkdownInfo)
        (slide: ParsedSlide option)
        (mermaidText: string)
        (fontSize: int)
        (wrappingWidthOpt: float option)
        (xScale: float)
        (yScale: float)
    : SvgVariantResult =
    let scale = { X = xScale; Y = yScale }

    if scale.X < 1.0 || scale.Y < 1.0 then
        let message = $"Mermaid scale must be >= 1.0 in both dimensions, got {formatScale2 scale}"
        raiseStandardErrorSameMessage SvgProcessingError message

    ensureDir info.MermaidCacheDir

    let actualScale = quantizeScale2 scale
    let mermaidLinear =
        slide
        |> Option.bind (fun s -> s.SlideMeta)
        |> Option.map (fun m -> m.MermaidLinear)
        |> Option.defaultValue false
    let configuredText = addMermaidFrontMatter mermaidLinear wrappingWidthOpt fontSize mermaidText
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
    addSvgVariantToCache info None mermaidText fontSize None xScale yScale
    |> _.Path
