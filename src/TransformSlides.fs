module TransformSlides

open System
open System.IO
open Utilities

/// Paths to externally installed tools used by the slide transformation pipeline.
type ToolPaths =
    { PandocExe: string
      MmdcCmd: string
      PdfcropCmd: string }

/// Paths used when exporting `.pptx` figure sources into PNG assets.
type PptFigurePaths =
    { TempDir: string
      FigDir: string
      PptAssetsDir: string }

/// Paths used when generating Mermaid diagram assets.
type MermaidPaths =
    { FigSrcDir: string
      AssetsDir: string }

/// Paths used when converting lecture markdown sources into presentations.
type PresentationPaths =
    { TempDir: string
      PictureDir: string
      AssetsDir: string
      LecturesDir: string
      OutDir: string
      ReferenceTemplate: string }

/// Discovers the expected installation paths for Pandoc, Mermaid CLI, and `pdfcrop.exe`.
/// The returned record may contain paths that do not exist; callers are expected to validate them.
let discoverToolPaths () =
    let localAppData =
        Environment.GetFolderPath Environment.SpecialFolder.LocalApplicationData

    let npmPath =
        Environment.GetFolderPath Environment.SpecialFolder.ApplicationData
        |> fun p -> Path.Combine(p, "npm")

    let pandocPath =
        Path.Combine(localAppData, "Pandoc")

    let pdfcropCmd =
            [
                @"C:\Program Files\MiKTeX\miktex\bin\x64\pdfcrop.exe"
                @"C:\Program Files\MiKTeX\miktex\bin\pdfcrop.exe"
                @"C:\Program Files (x86)\MiKTeX\miktex\bin\pdfcrop.exe"
                Path.Combine(localAppData, "Programs", "MiKTeX", "miktex", "bin", "x64", "pdfcrop.exe")
                Path.Combine(localAppData, "Programs", "MiKTeX", "miktex", "bin", "pdfcrop.exe")
            ] 
            |> List.tryFind File.Exists
            |> Option.defaultValue ""

    { PandocExe = Path.Combine(pandocPath, "pandoc.exe")
      MmdcCmd = Path.Combine(npmPath, "mmdc.cmd")
      PdfcropCmd = pdfcropCmd }


//------------------------------------------------------------------------------
// ---------------------- PowerPoint export primitives -------------------------
// -----------------------------------------------------------------------------


// PowerPoint SaveAs format constants
// 32 = PDF
let ppSaveAsPDF = 32

/// Exports a single PowerPoint presentation to PDF via COM automation.
let exportPptxToPdf (pptxPath: string) (pdfPath: string) =
    let pptType = Type.GetTypeFromProgID("PowerPoint.Application")
    if isNull pptType then
        failwith "PowerPoint COM automation is unavailable."

    let app = Activator.CreateInstance(pptType)
    try
        // app.Visible <- 0
        pptType.InvokeMember(
            "Visible",
            Reflection.BindingFlags.SetProperty,
            null, app, [| box 0 |]
        ) |> ignore

        let presentations =
            pptType.InvokeMember(
                "Presentations",
                Reflection.BindingFlags.GetProperty,
                null, app, [||]
            )

        let presType = presentations.GetType()

        // Open(FileName, ReadOnly, Untitled, WithWindow)
        let presentation =
            presType.InvokeMember(
                "Open",
                Reflection.BindingFlags.InvokeMethod,
                null, presentations,
                [| box pptxPath; box true; box false; box false |]
            )

        let presentationType = presentation.GetType()

        // SaveAs(FileName, FileFormat)
        presentationType.InvokeMember(
            "SaveAs",
            Reflection.BindingFlags.InvokeMethod,
            null, presentation,
            [| box pdfPath; box ppSaveAsPDF |]
        ) |> ignore

        presentationType.InvokeMember(
            "Close",
            Reflection.BindingFlags.InvokeMethod,
            null, presentation, [||]
        ) |> ignore
    finally
        pptType.InvokeMember(
            "Quit",
            Reflection.BindingFlags.InvokeMethod,
            null, app, [||]
        ) |> ignore


//------------------------------------------------------------------------------
// ---------------------- PowerPoint figure asset pipeline ---------------------
// -----------------------------------------------------------------------------

/// Rebuilds the PNG figure set for a single source PowerPoint file when the output stamp is stale.
/// Output is written under `paths.PptAssetsDir/<source file stem>/` using `paths.TempDir` as a working area.
let buildPptFigures (toolPaths: ToolPaths) (paths: PptFigurePaths) (sharedDependencies: seq<string>) (pptxPath: string) =
    let baseName = Path.GetFileNameWithoutExtension pptxPath
    let outDir = Path.Combine(paths.PptAssetsDir, baseName)
    let stampPath = Path.Combine(outDir, ".buildstamp")
    let inputs = Seq.append [ pptxPath ] sharedDependencies

    if not (needsRebuild stampPath inputs) then
        printfn "PowerPoint figures up-to-date: %s" baseName
    else
        cleanDir outDir

        let workDir = Path.Combine(paths.TempDir, baseName)
        cleanDir workDir

        let mergedPdf = Path.Combine(workDir, baseName + ".pdf")

        printfn "Exporting PowerPoint to PDF: %s" baseName
        exportPptxToPdf pptxPath mergedPdf

        // Split PDF into one page per file
        let splitPattern = Path.Combine(workDir, baseName + "-%03d.pdf")
        run "pdfseparate" (sprintf "%s %s" (quote mergedPdf) (quote splitPattern))

        let pagePdfs =
            Directory.GetFiles(workDir, baseName + "-*.pdf")
            |> Array.sort

        for pagePdf in pagePdfs do
            let stem = Path.GetFileNameWithoutExtension pagePdf
            let croppedPdf = Path.Combine(workDir, stem + ".cropped.pdf")

            // Crop margins
            run toolPaths.PdfcropCmd (sprintf "%s %s" (quote pagePdf) (quote croppedPdf))

            // Render to PNG
            // pdftoppm -png OUTPREFIX creates OUTPREFIX-1.png for a one-page PDF
            let pngPrefix = Path.Combine(outDir, stem)
            run "pdftoppm" (sprintf "-png %s %s" (quote croppedPdf) (quote pngPrefix))

            // Rename xxx-1.png -> xxx.png
            let generatedPng = pngPrefix + "-1.png"
            let finalPng = pngPrefix + ".png"
            if File.Exists generatedPng then
                if File.Exists finalPng then File.Delete finalPng
                File.Move(generatedPng, finalPng)

        writeStampFile stampPath

/// Returns all `.pptx` files under the figure source directory, or an empty array if it does not exist.
let pptxFiles (figDir: string) =
    if Directory.Exists figDir then
        Directory.GetFiles(figDir, "*.pptx", SearchOption.AllDirectories)
    else
        [||]

/// Scans `paths.FigDir` for `.pptx` files and exports stale ones to PNG assets under `paths.PptAssetsDir`.
/// Output is written per source file into a subdirectory named after the source file stem.
let pptxFigureBuild (toolPaths: ToolPaths) (paths: PptFigurePaths) (sharedDependencies: seq<string>) =
    for pptx in pptxFiles paths.FigDir do
        buildPptFigures toolPaths paths sharedDependencies pptx

    printfn "PowerPoint figure build complete."


//------------------------------------------------------------------------------
// ------------------------ Mermaid asset pipeline -----------------------------
// -----------------------------------------------------------------------------

/// Scans `paths.FigSrcDir` for Mermaid `.mmd` files and generates corresponding PNGs under `paths.AssetsDir`.
/// Inputs:
/// - `toolPaths.MmdcCmd` is the Mermaid CLI executable.
/// - `sharedDependencies` invalidate generated PNGs when newer.
/// Output:
/// - for each source file `x.mmd`, writes or refreshes the matching `x.png` under `paths.AssetsDir`.
let generateMermaidSVGs (toolPaths: ToolPaths) (paths: MermaidPaths) (sharedDependencies: seq<string>) =
    // NB - Mermaid crop not yet implemented."
    let mmdFiles =
        Directory.GetFiles(paths.FigSrcDir, "*.mmd", SearchOption.AllDirectories)

    let mmdToAssetPath (mmd: string) =
        let rel = Path.GetRelativePath(paths.FigSrcDir, mmd)
        Path.ChangeExtension(Path.Combine(paths.AssetsDir, rel), ".png")

    printfn "Found %d Mermaid files to process." mmdFiles.Length

    for mmd in mmdFiles do
        let outPng = mmdToAssetPath mmd
        let inputs = Seq.append [ mmd ] sharedDependencies

        if needsRebuild outPng inputs then
            ensureDir (Path.GetDirectoryName outPng)
            let args = sprintf "-i \"%s\" -o \"%s\" -e png -s 3" mmd outPng
            run toolPaths.MmdcCmd args
        else
            printfn "Mermaid up-to-date: %s" (Path.GetFileName mmd)


//------------------------------------------------------------------------------
// ---------------------- Markdown-to-presentation pipeline --------------------
// -----------------------------------------------------------------------------

/// Builds stale presentation files from markdown sources.
/// Inputs:
/// - `paths.PictureDir` provides portrait images for later slide-image post-processing.
/// - `paths.AssetsDir` contains lecture assets and the shared generated Mermaid PNG cache.
/// - `paths.LecturesDir` is scanned for source `.md` files.
/// - `paths.OutDir` receives generated `.pptx` files and intermediate markdown snapshots.
/// - `paths.TempDir` receives preprocessed temporary markdown files.
/// - `paths.ReferenceTemplate` is passed to Pandoc as the reference document.
/// - `toolPaths.MmdcCmd` and `toolPaths.PandocExe` are used during preprocessing and PPTX generation.
/// - `sharedDependencies` invalidate presentation outputs when newer.
/// Output:
/// - for each stale markdown file, writes a preprocessed temp markdown file and a corresponding `.pptx` in `paths.OutDir`.
let createPresentationFiles (toolPaths: ToolPaths) (paths: PresentationPaths) (sharedDependencies: seq<string>) =
    let pictureFiles = SlideImageRendering.PictureProcessing.getPortraitFilesInDir paths.PictureDir
    printfn $"Found {pictureFiles.Length} portrait images for slide backgrounds in {paths.PictureDir}." 
    let mdFiles = Directory.GetFiles(paths.LecturesDir, "*.md", SearchOption.AllDirectories)

    let generatedPngPath = Path.Combine(paths.AssetsDir, "generated")
    ensureDir generatedPngPath

    for md in mdFiles do
        let relMd = Path.GetRelativePath(paths.LecturesDir, md)
        let relDir = Path.GetDirectoryName relMd
        let name = Path.GetFileNameWithoutExtension md

        let getSubDir path =
            if String.IsNullOrWhiteSpace(relDir) then path
            else Path.Combine(path, relDir)
            |> fun dir -> ensureDir dir; dir

        let outSubdir = getSubDir paths.OutDir
        let tempSubdir = getSubDir paths.TempDir

        let outPptx = Path.Combine(outSubdir, name + ".pptx")
        let out1md = Path.Combine(outSubdir, name + "tmp" + ".md")
        let tempMd = Path.Combine(tempSubdir, name + ".md")

        // lecture-specific assets still live under assets/<relative lecture path without extension>
        let relStem = Path.ChangeExtension(relMd, null)
        let lectureAssetDir = Path.Combine(paths.AssetsDir, relStem)
        let assetPath = Path.Combine("assets", relStem)

        // shared generated PNG cache
        let generatedPngResourcePath = Path.Combine("assets", "generated")

        let allAssetPaths =
            [ "."; assetPath; generatedPngResourcePath ]
            |> String.concat ";"

        let lectureAssetFiles = getFilesRecursive lectureAssetDir
        let inputs =
            Seq.concat
                [
                    [| md; paths.ReferenceTemplate |]
                    lectureAssetFiles
                    sharedDependencies |> Seq.toArray
                ]

        if needsRebuild outPptx inputs then
            // ------------Preprocess markdown to handle Mermaid and extract metadata-----------------
            let parseOutput = Preprocess.preprocessMarkdownWithMermaid run toolPaths.MmdcCmd generatedPngPath md
            //printfn $"Preprocessed markdown for: {relMd} is %1000A{parseOutput.SlideMetadata}"
            // run panDoc to convert preprocessed markdown to pptx, 
            // using reference template and with resource path set to include the 
            //generated PNGs and lecture-specific assets
            ensureDir (Path.GetDirectoryName tempMd)
            writeUtf8NoBom tempMd parseOutput.Markdown
            writeUtf8NoBom out1md parseOutput.Markdown
            let args =
                $""" "{tempMd}" -o "{outPptx}" --reference-doc="{paths.ReferenceTemplate}" --resource-path="{allAssetPaths}" """ 
            printfn "Pandoc: %s" relMd
            run toolPaths.PandocExe args

            //----------------Post-processing of pptx file to add slide background images----------------
            //PptxEditing.addSlideImagesInPlace paths.PictureDir pictureFiles outPptx parseOutput
        else
            printfn "Presentation up-to-date: %s" relMd
        


    printfn "presentation build complete."
