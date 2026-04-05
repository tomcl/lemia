module SlideImage

open System
open System.IO
open SixLabors.ImageSharp
open SixLabors.ImageSharp.PixelFormats
open SixLabors.ImageSharp.Processing
open BuildTypes

let getPngSize (path: string) =
    use img = System.Drawing.Image.FromFile(path)
    img.Width, img.Height

let makeLeftPanelSlidePng
    (inputPath: string)
    (outputPath: string)
    (leftTreePanelPct: int)
    : unit =

    if not (File.Exists inputPath) then
        failwithf "Input image not found: %s" inputPath

    let slideHeight = 1600
    let slideWidth = int (Math.Round(float slideHeight * 16.0 / 9.0))   // 2844
    let panelWidth = int (Math.Round(float slideWidth * float leftTreePanelPct / 100.0))

    use src = Image.Load<Rgba32>(inputPath)
    use canvas = new Image<Rgba32>(slideWidth, slideHeight, Color.Transparent)

    // Stretch source image to exactly fill the left panel.
    // This does NOT preserve aspect ratio, as requested.
    src.Mutate(fun ctx ->
        ctx.Resize(panelWidth, slideHeight) |> ignore
    )

    // Draw resized image onto transparent canvas at x=0, y=0
    canvas.Mutate(fun ctx ->
        ctx.DrawImage(src, Point(0, 0), 1.0f) |> ignore
    )

    let outDir = Path.GetDirectoryName outputPath
    if not (String.IsNullOrWhiteSpace outDir) then
        Directory.CreateDirectory outDir |> ignore

    canvas.SaveAsPng(outputPath)




