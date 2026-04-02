open System
open System.IO
open System.Diagnostics

let npmPath =
    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)
    |> fun p -> Path.Combine(p, "npm")

let mmdcPath = Path.Combine(npmPath, "mmdc.cmd")
let pandocPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Pandoc")
    
if not <| File.Exists mmdcPath then
    printfn "Mermaid-Cli mmdc not found at: {mmdcPath}"
    failwithf "Please install Mermaid-Cli globally using npm: npm install -g @mermaid-js/mermaid-cli"

if not <| File.Exists pandocPath then
    printfn $"Pandoc not found at: {pandocPath}"
    failwithf "Please install Pandoc: https://pandoc.org/installing.html"


let run cmd args =
    let psi = ProcessStartInfo()
    psi.FileName <- cmd
    psi.Arguments <- args
    psi.UseShellExecute <- true

    printfn ">> %s %s" cmd args

    let p = Process.Start(psi)
    p.WaitForExit()

    if p.ExitCode <> 0 then
        failwithf "Command failed: %s %s" cmd args

let repoRoot = __SOURCE_DIRECTORY__

let lecturesDir = Path.Combine(repoRoot, "lectures")
let figsrcDir = Path.Combine(repoRoot, "figsrc")
let assetsDir = Path.Combine(repoRoot, "assets")
let templateDir = Path.Combine(repoRoot, "template") 
let template = Path.Combine(templateDir, "reference.pptx")
let outDir = Path.Combine(repoRoot, "out")

// STEP 0: Ensure directories exist
let setupDirs =
    [lecturesDir;figsrcDir ;assetsDir;templateDir; outDir]
    |> List.iter (fun d -> 
        printfn "Ensuring directory exists: %s" d
        Directory.CreateDirectory d |> ignore)


// --- STEP 1: Mermaid -> SVG ---
let mmdFiles =
    Directory.GetFiles(figsrcDir, "*.mmd", SearchOption.AllDirectories)

for mmd in mmdFiles do
    let rel = Path.GetRelativePath(figsrcDir, mmd)
    let outSvg = Path.ChangeExtension(Path.Combine(assetsDir, rel), ".svg")
    let mmdcCmd = Path.Combine(mmdcPath, "mmdc")
    Directory.CreateDirectory(Path.GetDirectoryName(outSvg)) |> ignore

    printfn "Mermaid: %s" rel
    run mmdcCmd (sprintf "-i \"%s\" -o \"%s\"" mmd outSvg)

    // Crop using Inkscape
    printfn "Crop: %s" rel
    run "inkscape"
        (sprintf "\"%s\" --export-area-drawing --export-type=svg --export-filename=\"%s\"" outSvg outSvg)

// --- STEP 2: Markdown -> PPTX ---
let mdFiles = Directory.GetFiles(lecturesDir, "*.md")

for md in mdFiles do
    let pandocCmd = Path.Combine(pandocPath, "pandoc")
    let name = Path.GetFileNameWithoutExtension(md)
    let outPptx = Path.Combine(outDir, name + ".pptx")

    printfn "Pandoc: %s" name   

    run pandocCmd
        (sprintf "\"{md}\" -o \"{outPptx}\" --reference-doc=\"{template}\""   )

printfn "Build complete."
