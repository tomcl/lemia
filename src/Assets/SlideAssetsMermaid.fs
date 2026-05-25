module SlideAssetsMermaid

// Generates and stamps Mermaid diagram assets for a deck. Walks `.mmd` source files, runs
// the Mermaid CLI through `SvgCache`, and drops outputs into `assetCache/mermaid/`. One of
// three asset-source modules — alongside `SlideAssetsPpt` and `SlideAssetsImages`. Driven
// by the `BuildMermaidSVGs` build target.

open System
open System.IO
open System.Diagnostics
open AppTypes
open SlideSvg
open SlideAssetsShared
open Utilities
open DefaultParameters
open ErrorHandling

//------------------------------------------------------------------------------
// ------------------------ Mermaid asset pipeline -----------------------------
// ----------------------------------------------------------------------------

/// Scans `paths.LecturesDir` for Mermaid `.mmd` files and generates corresponding SVGs under `paths.AssetsDir`.
/// Inputs:
/// - `toolPaths.MmdcCmd` is the Mermaid CLI executable.
/// - `toolPaths.MermaidBrowserExe`, when present, is exported to Puppeteer so Mermaid
///   uses a system Chrome/Chromium instead of a bundled browser revision.
/// - `sharedDependencies` invalidate generated SVGs when newer.
/// Output:
/// - for each source file `x.mmd`, writes or refreshes the matching `x.svg` under `paths.AssetsDir`.
let generateMermaidSVGs (toolPaths: ToolPaths) (paths: MermaidPaths) (logEnabled: bool) (sharedDependencies: seq<string>) =
    let print = log logEnabled
    validateAssetCollisions paths.MermaidLecturesDir

    let runMmdc args =
        let psi = ProcessStartInfo()
        psi.FileName <- toolPaths.MmdcCmd
        psi.Arguments <- args
        psi.UseShellExecute <- false
        psi.RedirectStandardOutput <- true
        psi.RedirectStandardError <- true
        psi.CreateNoWindow <- true

        match toolPaths.MermaidBrowserExe with
        | Some browser when String.IsNullOrWhiteSpace (Environment.GetEnvironmentVariable "PUPPETEER_EXECUTABLE_PATH") ->
            psi.EnvironmentVariables.["PUPPETEER_EXECUTABLE_PATH"] <- browser
        | _ -> ()

        use p = new Process()
        p.StartInfo <- psi

        p.Start() |> ignore

        let stdout = p.StandardOutput.ReadToEnd()
        let stderr = p.StandardError.ReadToEnd()

        p.WaitForExit()

        if p.ExitCode <> 0 then
            let output =
                [ stdout; stderr ]
                |> List.filter (String.IsNullOrWhiteSpace >> not)
                |> String.concat Environment.NewLine

            let browserHint =
                match toolPaths.MermaidBrowserExe with
                | Some browser -> $"Using PUPPETEER_EXECUTABLE_PATH={browser}"
                | None when isMacOSPlatform () ->
                    "No Chrome/Chromium executable was auto-detected. Install Chromium (brew install --cask chromium) or set PUPPETEER_EXECUTABLE_PATH."
                | _ -> ""

            let details =
                [ output; browserHint ]
                |> List.filter (String.IsNullOrWhiteSpace >> not)
                |> String.concat Environment.NewLine

            match details with
            | "" -> raiseStandardErrorSystemMessage ExternalToolError $"Command failed with exit code {p.ExitCode}: {toolPaths.MmdcCmd} {args}"
            | text -> raiseStandardError ExternalToolError (Some text) $"Command failed with exit code {p.ExitCode}: {toolPaths.MmdcCmd} {args}{Environment.NewLine}{text}"

    let mmdFiles =
        Directory.GetFiles(paths.MermaidLecturesDir, "*.mmd", SearchOption.AllDirectories)

    /// Maps a source Mermaid file to its generated asset SVG path.
    let mmdToAssetPath (mmd: string) =
        let rel = relToLectures paths.MermaidLecturesDir mmd
        Path.ChangeExtension(Path.Combine(paths.MermaidAssetsDir, rel), ".svg")

    print $"Found {mmdFiles.Length} Mermaid files to process."

    for mmd in mmdFiles do
        let outSvg = mmdToAssetPath mmd
        let inputs = Seq.append [ mmd ] sharedDependencies

        if needsRebuild outSvg inputs then
            ensureDir (Path.GetDirectoryName outSvg)
            let args = sprintf "-i \"%s\" -o \"%s\" -e svg" mmd outSvg
            runMmdc args

            if not (File.Exists outSvg) then
                failwithf "Mermaid CLI did not generate expected SVG: %s" outSvg

            File.ReadAllText outSvg
            |> svgPowerPointText
            |> writeUtf8NoBom outSvg
        else
            print $"Mermaid up-to-date: {relToLectures paths.MermaidLecturesDir mmd}"
