module SlideImageRendering

// Renders portrait JPEGs from `treeDir/` into the cached tree-panel PNG used as the
// left-side slide background. Crops, resizes, and orients (EXIF) via SixLabors.ImageSharp;
// the result is written under `assetCache/tree-images/` keyed by source mtime. Used by
// `PptxEditing.addSlideImagesInPlace` during PPTX post-processing.

open System
open System.IO
open SixLabors.ImageSharp
open SixLabors.ImageSharp.Formats.Jpeg
open SixLabors.ImageSharp.Metadata.Profiles.Exif
open SixLabors.ImageSharp.PixelFormats
open SixLabors.ImageSharp.Processing
open ErrorHandling
open Utilities

type TreeImagePaths =
    { CacheDir: string }

module PictureProcessing =
    let dimensionsOfImage (path: string) =
        try
            let info = Image.Identify path

            if isNull info then
                let message = $"Failed to identify image {path}"
                raisePresentationBuildError (AssetGenerationFailed (Some message, path, message))

            let orientation =
                match info.Metadata.ExifProfile with
                | null -> None
                | profile ->
                    match profile.TryGetValue(ExifTag.Orientation) with 
                    | true, value -> Some value.Value 
                    | false, _ -> None

            match orientation with
            | Some value when value >= 5us && value <= 8us ->
                info.Height, info.Width
            | _ ->
                info.Width, info.Height
        with
        | ex ->
            let message = $"Failed to load image {path}: {ex.Message}"
            raisePresentationBuildError (AssetGenerationFailed (Some message, path, message))

    let private isPortraitImage (path: string) =
        let width, height = dimensionsOfImage path
        height > width
           

    let getPortraitFilesInDir (dir: string) : string[] =
        if not (Directory.Exists dir) then
            let message = $"Tree image directory not found: {dir}. Create the directory and add portrait (taller-than-wide) JPG images to it."
            raisePresentationBuildError (AssetGenerationFailed (Some message, dir, message))

        let allJpgs =
            [|
                yield! Directory.GetFiles(dir, "*.jpg")
                yield! Directory.GetFiles(dir, "*.jpeg")
            |]
            |> Array.sort

        let portrait = allJpgs |> Array.filter isPortraitImage

        if portrait.Length = 0 then
            let detail =
                if allJpgs.Length > 0 then
                    $" {allJpgs.Length} JPG file(s) were found but none are portrait (height must be greater than width) — landscape images are ignored."
                else
                    " No JPG files were found in this directory."
            let message = $"No portrait JPG files found in tree image directory: {dir}.{detail} Add portrait (taller-than-wide) JPG images and try again."
            raisePresentationBuildError (AssetGenerationFailed (Some message, dir, message))
        else
            portrait


let getPngSize (path: string) = PictureProcessing.dimensionsOfImage path

let private treeJpegQuality = 90

let makeLeftPanelSlideImage
    (inputPath: string)
    (outputPath: string)
    (leftTreePanelPct: int)
    : unit =

    if not (File.Exists inputPath) then
        let message = $"Input image not found: {inputPath}"
        raisePresentationBuildError (AssetGenerationFailed (Some message, inputPath, message))

    let slideHeight = 1600
    let slideWidth = int (Math.Round(float slideHeight * 16.0 / 9.0))   // 2844
    let panelWidth = int (Math.Round(float slideWidth * float leftTreePanelPct / 100.0))

    use src = Image.Load<Rgba32>inputPath
    use canvas = new Image<Rgba32>(slideWidth, slideHeight, Color.White)

    // Stretch source image to exactly fill the left panel.
    // This does NOT preserve aspect ratio, as requested.
    src.Mutate(fun ctx ->
        ctx.AutoOrient() |> ignore
        ctx.Resize(panelWidth, slideHeight) |> ignore
    )

    // Draw resized image onto white canvas at x=0, y=0
    canvas.Mutate(fun ctx ->
        ctx.DrawImage(src, Point(0, 0), 1.0f) |> ignore
    )

    let outDir = Path.GetDirectoryName outputPath
    if not (String.IsNullOrWhiteSpace outDir) then
        Directory.CreateDirectory outDir |> ignore

    canvas.SaveAsJpeg(outputPath, JpegEncoder(Quality = treeJpegQuality))

/// Returns the cached left-panel slide image for a source tree image, rendering it on demand.
let getCachedLeftPanelSlideImage (paths: TreeImagePaths) (inputPath: string) (leftTreePanelPct: int) =
    if not (File.Exists inputPath) then
        let message = $"Input image not found: {inputPath}"
        raisePresentationBuildError (AssetGenerationFailed (Some message, inputPath, message))

    ensureDir paths.CacheDir

    let sourceHash = getFileHash256 inputPath
    let cacheKey = $"treepanel_{sourceHash}_{leftTreePanelPct}_v2.jpg"
    let cachePath = Path.Combine(paths.CacheDir, cacheKey)

    if not (File.Exists cachePath) then
        makeLeftPanelSlideImage inputPath cachePath leftTreePanelPct

    cachePath
