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

/// True when at least one PowerPoint process is currently running. Used to avoid
/// launching PowerPoint via `Activator.CreateInstance` when there's nothing to query.
let isPowerPointRunning () =
    try
        System.Diagnostics.Process.GetProcessesByName("POWERPNT").Length > 0
    with _ ->
        false

let private normalizeFullPath (p: string) =
    try Path.GetFullPath(p).ToLowerInvariant()
    with _ -> p.ToLowerInvariant()

let private tryGetIntProperty (target: obj) (name: string) : int option =
    try
        match getProperty target name with
        | :? int as i -> Some i
        | other when not (isNull other) ->
            match Int32.TryParse(string other) with
            | true, i -> Some i
            | _ -> None
        | _ -> None
    with _ ->
        None

let private tryReadActiveSlideIndex (presentation: obj) : int option =
    let viaWindowView () =
        try
            let windows = getProperty presentation "Windows"
            let count = getProperty windows "Count" :?> int
            if count < 1 then None
            else
                let win = invokeMethod windows "Item" [| box 1 |]
                let view = getProperty win "View"
                let slide = getProperty view "Slide"
                tryGetIntProperty slide "SlideIndex"
        with _ -> None

    let viaSelection () =
        try
            let windows = getProperty presentation "Windows"
            let count = getProperty windows "Count" :?> int
            if count < 1 then None
            else
                let win = invokeMethod windows "Item" [| box 1 |]
                let selection = getProperty win "Selection"
                let slideRange = getProperty selection "SlideRange"
                let rangeCount = getProperty slideRange "Count" :?> int
                if rangeCount < 1 then None
                else
                    let slide = invokeMethod slideRange "Item" [| box 1 |]
                    tryGetIntProperty slide "SlideIndex"
        with _ -> None

    [ viaWindowView; viaSelection ]
    |> List.tryPick (fun probe -> probe () |> Option.filter (fun n -> n > 0))

/// On Windows, captures the active slide of every PowerPoint presentation whose file
/// lies under `outDir` and closes each one without saving (so the deck unlocks for
/// rebuild). Returns the list of `(fullPath, slideIndex)` so the caller can later
/// reopen at the same slide. Returns `[]` when PowerPoint isn't running or available.
/// Logs each capture and any failures via `report`.
let captureAndCloseOpenPresentationsUnder (report: string -> unit) (outDir: string) : (string * int) list =
    if not (isPowerPointAvailable ()) || not (isPowerPointRunning ()) then
        []
    else
        try
            let pptType = getPowerPointType ()
            let app = Activator.CreateInstance pptType
            let presentations = getProperty app "Presentations"
            let count = getProperty presentations "Count" :?> int
            let outDirNorm = normalizeFullPath outDir
            let trailingSep =
                if outDirNorm.EndsWith(string Path.DirectorySeparatorChar)
                   || outDirNorm.EndsWith(string Path.AltDirectorySeparatorChar)
                then outDirNorm
                else outDirNorm + string Path.DirectorySeparatorChar

            let collected =
                [ for i in 1 .. count ->
                    let pres = invokeMethod presentations "Item" [| box i |]
                    let path =
                        try getProperty pres "FullName" :?> string
                        with _ -> ""
                    pres, path ]

            let captured =
                collected
                |> List.choose (fun (pres, path) ->
                    if String.IsNullOrEmpty path then None
                    else
                        let norm = normalizeFullPath path
                        if norm.StartsWith trailingSep then
                            let detected = tryReadActiveSlideIndex pres
                            let slideIdx = detected |> Option.defaultValue 1
                            let detectionLabel =
                                match detected with
                                | Some _ -> "captured"
                                | None -> "could not read active slide; defaulting to"
                            report (sprintf "Watch capture: %s slide %d of %s" detectionLabel slideIdx (Path.GetFileName path))
                            Some (Path.GetFullPath path, slideIdx, pres)
                        else None)

            // Close each captured presentation. Set Saved=true first so PowerPoint
            // won't prompt about discarding view-state changes.
            for (_, _, pres) in captured do
                try
                    setProperty pres "Saved" (box -1)
                with _ -> ()
                try
                    invokeMethod pres "Close" [||] |> ignore
                with ex ->
                    report (sprintf "Watch capture: Close failed: %s" ex.Message)

            GC.KeepAlive presentations
            GC.KeepAlive app

            captured |> List.map (fun (path, idx, _) -> path, idx)
        with ex ->
            report (sprintf "Watch capture failed: %s" ex.Message)
            []

let private tryActivateFirstWindow (presentation: obj) =
    try
        let windows = getProperty presentation "Windows"
        let count = getProperty windows "Count" :?> int
        if count >= 1 then
            let win = invokeMethod windows "Item" [| box 1 |]
            invokeMethod win "Activate" [||] |> ignore
    with _ ->
        ()

let private tryGotoSlide (app: obj) (presentation: obj) (slideIndex: int) : bool =
    let viaPresentationWindow () =
        try
            let windows = getProperty presentation "Windows"
            let count = getProperty windows "Count" :?> int
            if count < 1 then false
            else
                let win = invokeMethod windows "Item" [| box 1 |]
                let view = getProperty win "View"
                invokeMethod view "GotoSlide" [| box slideIndex; box false |] |> ignore
                true
        with _ -> false

    let viaActiveWindow () =
        try
            let activeWin = getProperty app "ActiveWindow"
            if isNull activeWin then false
            else
                let view = getProperty activeWin "View"
                invokeMethod view "GotoSlide" [| box slideIndex; box false |] |> ignore
                true
        with _ -> false

    let viaSlideSelect () =
        try
            let slides = getProperty presentation "Slides"
            let slide = invokeMethod slides "Item" [| box slideIndex |]
            invokeMethod slide "Select" [||] |> ignore
            true
        with _ -> false

    [ viaPresentationWindow; viaActiveWindow; viaSlideSelect ]
    |> List.exists (fun probe -> probe ())

/// Opens a presentation in PowerPoint and, if `slideIndexOpt` is Some, navigates to
/// that slide. Out-of-range indices clamp to the last slide. Logs the attempt via
/// `report` so stale captures or COM oddities are visible to the user.
let openPresentationAtSlide (report: string -> unit) (pptxPath: string) (slideIndexOpt: int option) =
    if not (File.Exists pptxPath) then
        failwithf "Presentation not found: %s" pptxPath

    let pptType = getPowerPointType ()
    let app = Activator.CreateInstance pptType

    setProperty app "Visible" (box -1)

    let presentations = getProperty app "Presentations"
    let pres = invokeMethod presentations "Open" [| box pptxPath; box false; box false; box true |]

    // Activate the freshly-opened window so GotoSlide targets it (otherwise on a
    // fast reopen the previously focused window may still be "active").
    tryActivateFirstWindow pres

    match slideIndexOpt with
    | Some requested when requested > 0 ->
        let slideCount =
            try getProperty pres "Slides" |> fun s -> getProperty s "Count" :?> int
            with _ -> 0
        let safeIndex =
            if slideCount > 0 then min requested slideCount
            else requested
        if tryGotoSlide app pres safeIndex then
            report (sprintf "Watch reopen: %s at slide %d" (Path.GetFileName pptxPath) safeIndex)
        else
            report (sprintf "Watch reopen: could not navigate %s to slide %d (slideCount=%d)" (Path.GetFileName pptxPath) safeIndex slideCount)
    | _ ->
        report (sprintf "Watch reopen: %s (no captured slide)" (Path.GetFileName pptxPath))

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
