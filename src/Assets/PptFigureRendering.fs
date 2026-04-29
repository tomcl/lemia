module PptFigureRendering

// PowerPoint COM driver for converting `.pptx` figure sources to PNG assets. Windows-only;
// drives PowerPoint via Office Interop to render slides at a target resolution and trims
// surrounding white margins. The rest of the build pipeline runs on either OS, but this
// renderer is gated to Windows (skipped with a one-line message on macOS). Used by
// `SlideAssetsPpt`.

open System
open System.IO
open System.Reflection
open SixLabors.ImageSharp
open SixLabors.ImageSharp.PixelFormats
open SixLabors.ImageSharp.Processing
open Utilities
open AppTypes
open DefaultParameters



let isPowerPointAvailable () =
    not (isNull (Type.GetTypeFromProgID("PowerPoint.Application")))

let private getPowerPointType () =
    match Type.GetTypeFromProgID("PowerPoint.Application") with
    | null -> failwith "PowerPoint COM automation is unavailable. Please install Microsoft PowerPoint."
    | pptType -> pptType

let private getProperty (target: obj) (name: string) =
    target.GetType().InvokeMember(name, BindingFlags.GetProperty, null, target, [||])

let private setProperty (target: obj) (name: string) (value: obj) =
    target.GetType().InvokeMember(name, BindingFlags.SetProperty, null, target, [| value |])
    |> ignore

let private invokeMethod (target: obj) (name: string) (args: obj array) =
    target.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, target, args)

let openPresentation (pptxPath: string) =
    if not (File.Exists pptxPath) then
        failwithf "Presentation not found: %s" pptxPath

    let pptType = getPowerPointType ()
    let app = Activator.CreateInstance pptType

    setProperty app "Visible" (box -1)

    let presentations = getProperty app "Presentations"
    invokeMethod presentations "Open" [| box pptxPath; box false; box false; box true |]
    |> ignore

    GC.KeepAlive presentations
    GC.KeepAlive app

let private tryGetSlideNumber (path: string) =
    let name = Path.GetFileNameWithoutExtension path
    if startsWithIgnoreCase "Slide" name then
        match Int32.TryParse(name.Substring("Slide".Length)) with
        | true, slideNumber when slideNumber > 0 -> Some slideNumber
        | _ -> None
    else
        None

let private exportedSlideFiles (workDir: string) =
    Directory.GetFiles(workDir, "Slide*.*", SearchOption.TopDirectoryOnly)
    |> Array.choose (fun path ->
        tryGetSlideNumber path
        |> Option.map (fun slideNumber -> slideNumber, path))
    |> Array.sortBy fst

let private exportSlidesToPng (options: RenderOptions) (paths: FigureRenderPaths) =
    Directory.CreateDirectory(paths.WorkDir) |> ignore

    let pptType = getPowerPointType ()
    let app = Activator.CreateInstance pptType

    try
        setProperty app "Visible" (box -1)

        let presentations = getProperty app "Presentations"
        let presentation =
            invokeMethod presentations "Open" [| box paths.PptxPath; box true; box false; box false |]

        try
            invokeMethod presentation "Export" [| box paths.WorkDir; box "PNG"; box options.RenderSize.X; box options.RenderSize.Y |]
            |> ignore
        finally
            invokeMethod presentation "Close" [||] |> ignore
    finally
        invokeMethod app "Quit" [||] |> ignore

    let slides = exportedSlideFiles paths.WorkDir
    if slides.Length = 0 then
        failwithf "PowerPoint did not export any slide images for: %s" paths.PptxPath

    slides

let private isBackgroundPixel (whiteThreshold: byte) (pixel: Rgba32) =
    pixel.A = 0uy
    || (pixel.R >= whiteThreshold && pixel.G >= whiteThreshold && pixel.B >= whiteThreshold)

let private tryFindForegroundBounds (options: RenderOptions) (image: Image<Rgba32>) =
    let mutable minX = image.Width
    let mutable minY = image.Height
    let mutable maxX = -1
    let mutable maxY = -1

    image.ProcessPixelRows(fun accessor ->
        for y in 0 .. image.Height - 1 do
            let row = accessor.GetRowSpan y
            for x in 0 .. image.Width - 1 do
                if not (isBackgroundPixel options.WhiteThreshold row[x]) then
                    if x < minX then minX <- x
                    if y < minY then minY <- y
                    if x > maxX then maxX <- x
                    if y > maxY then maxY <- y)

    if maxX < minX || maxY < minY then
        None
    else
        let padding = max 0 options.TrimPaddingPixels
        let x = max 0 (minX - padding)
        let y = max 0 (minY - padding)
        let right = min (image.Width - 1) (maxX + padding)
        let bottom = min (image.Height - 1) (maxY + padding)
        Some(Rectangle(x, y, right - x + 1, bottom - y + 1))

let private trimWhiteMarginsInPlace (options: RenderOptions) (imagePath: string) =
    use image = Image.Load<Rgba32>imagePath

    match tryFindForegroundBounds options image with
    | Some bounds when bounds.Width < image.Width || bounds.Height < image.Height ->
        image.Mutate(fun ctx -> ctx.Crop bounds |> ignore)
        image.SaveAsPng imagePath
    | _ ->
        ()

let cropWhiteMarginsToPng (options: RenderOptions) (inputPath: string) (outputPath: string) =
    use image = Image.Load<Rgba32>inputPath

    match tryFindForegroundBounds options image with
    | Some bounds when bounds.Width < image.Width || bounds.Height < image.Height ->
        image.Mutate(fun ctx -> ctx.Crop bounds |> ignore)
    | _ ->
        ()

    let outDir = Path.GetDirectoryName outputPath
    if not (String.IsNullOrWhiteSpace outDir) then
        Directory.CreateDirectory outDir |> ignore

    image.SaveAsPng outputPath

let private finalSlidePath (paths: FigureRenderPaths) (slideNumber: int) =
    let slideNumberText = slideNumber.ToString("000")
    Path.Combine(paths.OutDir, $"slide_{slideNumberText}.png")

let exportTrimmedSlides (options: RenderOptions) (paths: FigureRenderPaths) =
    Directory.CreateDirectory(paths.OutDir) |> ignore

    exportSlidesToPng options paths
    |> Array.iter (fun (slideNumber, workPath) ->
        let outPath = finalSlidePath paths slideNumber
        cropWhiteMarginsToPng options workPath outPath
        if File.Exists workPath then File.Delete workPath)
