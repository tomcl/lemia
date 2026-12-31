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


/// Shrinks a tree picture that is taller than `maxHeight` or has photo data, which can include
/// where it was taken. Returns false if it was left alone.
let shrinkPicture (maxHeight: int) (path: string) =
    use image = Image.Load path
    let profiles = image.Metadata

    if image.Height <= maxHeight && isNull profiles.ExifProfile && isNull profiles.XmpProfile && isNull profiles.IptcProfile then
        false
    else
        image.Mutate(fun ctx ->
            ctx.AutoOrient() |> ignore
            if ctx.GetCurrentSize().Height > maxHeight then ctx.Resize(0, maxHeight) |> ignore)
        image.Metadata.ExifProfile <- null
        image.Metadata.XmpProfile <- null
        image.Metadata.IptcProfile <- null
        image.SaveAsJpeg(path, JpegEncoder(Quality = 85))
        true

let getPngSize (path: string) = PictureProcessing.dimensionsOfImage path

/// Quality and height for tree pictures: 150 pixels per inch on the slide, which is enough for
/// decoration. A deck can have many of them, and they are most of the size of its PDF.
let private treeJpegQuality = 80
let private treeSlideHeight = 844

/// The part of a picture to show in a panel of a different shape. `cropPct` is how much of the
/// difference is made up by cropping, equally from both sides. The rest is made up by stretching.
let cropToFit (cropPct: int) (width: int, height: int) (panelWidth: int, panelHeight: int) : Rectangle =
    let aspect = float width / float height
    let change = float panelWidth / float panelHeight / aspect
    let croppedAspect = aspect * Math.Pow(change, float cropPct / 100.0)

    if croppedAspect < aspect then
        let cropped = max 1 (int (Math.Round(float height * croppedAspect)))
        Rectangle((width - cropped) / 2, 0, cropped, height)
    else
        let cropped = max 1 (int (Math.Round(float width / croppedAspect)))
        Rectangle(0, (height - cropped) / 2, width, cropped)

let makeLeftPanelSlideImage
    (inputPath: string)
    (outputPath: string)
    (leftTreePanelPct: int)
    (cropPct: int)
    : unit =

    if not (File.Exists inputPath) then
        let message = $"Input image not found: {inputPath}"
        raisePresentationBuildError (AssetGenerationFailed (Some message, inputPath, message))

    let slideHeight = treeSlideHeight
    let slideWidth = int (Math.Round(float slideHeight * 16.0 / 9.0))
    let panelWidth = int (Math.Round(float slideWidth * float leftTreePanelPct / 100.0))

    use src = Image.Load<Rgba32>inputPath
    use canvas = new Image<Rgba32>(slideWidth, slideHeight, Color.White)

    // Crop, then stretch, to exactly fill the left panel.
    src.Mutate(fun ctx -> ctx.AutoOrient() |> ignore)
    let shown = cropToFit cropPct (src.Width, src.Height) (panelWidth, slideHeight)
    src.Mutate(fun ctx -> ctx.Crop(shown).Resize(panelWidth, slideHeight) |> ignore)

    // Draw resized image onto white canvas at x=0, y=0
    canvas.Mutate(fun ctx ->
        ctx.DrawImage(src, Point(0, 0), 1.0f) |> ignore
    )

    let outDir = Path.GetDirectoryName outputPath
    if not (String.IsNullOrWhiteSpace outDir) then
        Directory.CreateDirectory outDir |> ignore

    canvas.SaveAsJpeg(outputPath, JpegEncoder(Quality = treeJpegQuality))

/// Returns the cached left-panel slide image for a source tree image, rendering it on demand.
let getCachedLeftPanelSlideImage (paths: TreeImagePaths) (inputPath: string) (leftTreePanelPct: int) (cropPct: int) =
    if not (File.Exists inputPath) then
        let message = $"Input image not found: {inputPath}"
        raisePresentationBuildError (AssetGenerationFailed (Some message, inputPath, message))

    ensureDir paths.CacheDir

    let sourceHash = getFileHash256 inputPath
    let cacheKey = $"treepanel_{sourceHash}_{leftTreePanelPct}_{cropPct}_v4.jpg"
    let cachePath = Path.Combine(paths.CacheDir, cacheKey)

    if not (File.Exists cachePath) then
        makeLeftPanelSlideImage inputPath cachePath leftTreePanelPct cropPct

    cachePath
