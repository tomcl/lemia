module TransformSlides

open System
open System.IO
open Fake.Core
open Fake.IO
open Fake.Core.TargetOperators
open Fake.IO.Globbing.Operators
open Preprocess
open Utilities

let programFilesX86 =
    Environment.GetFolderPath Environment.SpecialFolder.ProgramFilesX86

let localAppData =
    Environment.GetFolderPath Environment.SpecialFolder.LocalApplicationData

let npmPath =
    Environment.GetFolderPath Environment.SpecialFolder.ApplicationData
    |> fun p -> Path.Combine(p, "npm")

let tempDir = 
    let p = System.IO.Path.Combine(System.IO.Path.GetTempPath(), System.IO.Path.GetRandomFileName())
    System.IO.Directory.CreateDirectory(p) |> ignore
    p


/// expected location of Pandoc executable. Pandoc is often installed in the user's local app data folder on Windows.
let pandocPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pandoc")

//----------------------------------------------------------------------------------------------------
//---------------------- Derived paths for tools and binaries -----------------------------------------
let pandocExe = Path.Combine(pandocPath, "pandoc.exe")

let mmdcCmd = Path.Combine(npmPath, "mmdc.cmd")

/// pdfcrop.exe is part of MiKTeX, but its location can vary based on installation and architecture. We check common locations to find it.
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


//------------------------------------------------------------------------------
// ------------------ Utility functions for running commands -------------------
// -----------------------------------------------------------------------------
    
let cleanDir (p: string) =
    if Directory.Exists p then
        Directory.Delete(p, true)
    Directory.CreateDirectory(p) |> ignore

/// delets all files in given directory, but leaves subdirectories intact
/// If directory doe snot exist, create it.
let deleteFilesOnly dir =
    ensureDir dir
    Directory.GetFiles(dir)
    |> Array.iter File.Delete

let quote (s: string) = "\"" + s + "\""

let private latestWriteTimeUtc (paths: seq<string>) =
    paths
    |> Seq.filter (String.IsNullOrWhiteSpace >> not)
    |> Seq.filter File.Exists
    |> Seq.map File.GetLastWriteTimeUtc
    |> Seq.fold max DateTime.MinValue

let private needsRebuild (outputPath: string) (inputPaths: seq<string>) =
    not (File.Exists outputPath)
    || latestWriteTimeUtc inputPaths > File.GetLastWriteTimeUtc outputPath

let private writeStampFile (stampPath: string) =
    ensureDir (Path.GetDirectoryName stampPath)
    File.WriteAllText(stampPath, DateTime.UtcNow.ToString("O"))

let private getFilesRecursive (dir: string) =
    if Directory.Exists dir then
        Directory.GetFiles(dir, "*", SearchOption.AllDirectories)
    else
        [||]



//------------------------------------------------------------------------------
// ------------------ Functions to create assets and output --------------------
// -----------------------------------------------------------------------------


// PowerPoint SaveAs format constants
// 32 = PDF
let ppSaveAsPDF = 32

/// Used to update a set of png assets from a pptx file.
/// This is used to generate figures in the markdown lectures.
/// When mermaid is not good enough for the diagrams we want to create, 
/// we can create them in PowerPoint and export them as pngs to be included in the markdown.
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

let buildPptFigures (tempDir: string) (sharedDependencies: seq<string>) (pptxPath: string) (pptAssetsDir: string) =
    let baseName = Path.GetFileNameWithoutExtension pptxPath
    let outDir = Path.Combine(pptAssetsDir, baseName)
    let stampPath = Path.Combine(outDir, ".buildstamp")
    let inputs = Seq.append [ pptxPath ] sharedDependencies

    if not (needsRebuild stampPath inputs) then
        printfn "PowerPoint figures up-to-date: %s" baseName
    else
        cleanDir outDir

        let workDir = Path.Combine(tempDir, baseName)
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
            run pdfcropCmd (sprintf "%s %s" (quote pagePdf) (quote croppedPdf))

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

let pptxFiles (figDir: string) =
    if Directory.Exists figDir then
        Directory.GetFiles(figDir, "*.pptx", SearchOption.AllDirectories)
    else
        [||]

let pptxFigureBuild (sharedDependencies: seq<string>) (figDir: string) (pptAssetsDir: string) =
    for pptx in pptxFiles figDir do
        buildPptFigures tempDir sharedDependencies pptx pptAssetsDir

    printfn "PowerPoint figure build complete."

/// --- Generate Mermaid diagrams as PNGs ---
/// For each Mermaid .mmd file in the figsrc directory, we run the Mermaid CLI 
/// to generate a corresponding PNG file in the assets directory.
let generateMermaidSVGs figSrcDir assetsDir (sharedDependencies: seq<string>) =
    // NB - Mermaid crop not yet implemented."
    let mmdFiles =
        Directory.GetFiles(figSrcDir, "*.mmd", SearchOption.AllDirectories)

    let mmdToAssetPath (mmd: string) =
        let rel = Path.GetRelativePath(figSrcDir, mmd)
        Path.ChangeExtension(Path.Combine(assetsDir, rel), ".png")

    printfn "Found %d Mermaid files to process." mmdFiles.Length

    for mmd in mmdFiles do
        let outPng = mmdToAssetPath mmd
        let inputs = Seq.append [ mmd ] sharedDependencies

        if needsRebuild outPng inputs then
            ensureDir (Path.GetDirectoryName outPng)
            let args = sprintf "-i \"%s\" -o \"%s\" -e png -s 3" mmd outPng
            run mmdcCmd args
        else
            printfn "Mermaid up-to-date: %s" (Path.GetFileName mmd)


/// --- Markdown -> PPTX ---
/// For each markdown file in the lectures directory, we preprocess it to handle Mermaid diagrams and extract metadata, 
/// then run Pandoc to convert it to PPTX using a reference template. 
/// Finally, we post-process the generated PPTX to add slide background images based on the extracted metadata.
let createPresentationFiles pictureDir assetsDir lecturesDir outDir (referenceTemplate: string) (sharedDependencies: seq<string>) =
    let pictureFiles = SlideImage.PictureProcessing.getPortraitFilesInDir pictureDir
    printfn $"Found {pictureFiles.Length} portrait images for slide backgrounds in {pictureDir}." 
    let mdFiles = Directory.GetFiles(lecturesDir, "*.md", SearchOption.AllDirectories)

    let generatedPngPath = Path.Combine(assetsDir, "generated")
    ensureDir generatedPngPath

    for md in mdFiles do
        let relMd = Path.GetRelativePath(lecturesDir, md)
        let relDir = Path.GetDirectoryName relMd
        let name = Path.GetFileNameWithoutExtension md

        let getSubDir path =
            if String.IsNullOrWhiteSpace(relDir) then path
            else Path.Combine(path, relDir)
            |> fun dir -> ensureDir dir; dir

        let outSubdir = getSubDir outDir
        let tempSubdir = getSubDir tempDir

        let outPptx = Path.Combine(outSubdir, name + ".pptx")
        let out1md = Path.Combine(outSubdir, name + "tmp" + ".md")
        let tempMd = Path.Combine(tempSubdir, name + ".md")

        // lecture-specific assets still live under assets/<relative lecture path without extension>
        let relStem = Path.ChangeExtension(relMd, null)
        let lectureAssetDir = Path.Combine(assetsDir, relStem)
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
                    [| md; referenceTemplate |]
                    lectureAssetFiles
                    sharedDependencies |> Seq.toArray
                ]

        if needsRebuild outPptx inputs then
            // ------------Preprocess markdown to handle Mermaid and extract metadata-----------------
            let parseOutput = preprocessMarkdownWithMermaid run mmdcCmd generatedPngPath md
            //printfn $"Preprocessed markdown for: {relMd} is %1000A{parseOutput.SlideMetadata}"
            // run panDoc to convert preprocessed markdown to pptx, 
            // using reference template and with resource path set to include the 
            //generated PNGs and lecture-specific assets
            ensureDir (Path.GetDirectoryName tempMd)
            Preprocess.writeUtf8NoBom tempMd parseOutput.Markdown
            Preprocess.writeUtf8NoBom out1md parseOutput.Markdown
            let args =
                $""" "{tempMd}" -o "{outPptx}" --reference-doc="{referenceTemplate}" --resource-path="{allAssetPaths}" """ 
            printfn "Pandoc: %s" relMd
            run pandocExe args

            //----------------Post-processing of pptx file to add slide background images----------------
            //AddImage.addSlideImagesInPlace pictureDir pictureFiles outPptx parseOutput
        else
            printfn "Presentation up-to-date: %s" relMd
        


    printfn "presentation build complete."
