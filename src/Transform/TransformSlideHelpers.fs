module TransformSlideHelpers

open System
open System.IO
open BuildTypes
open ErrorHandling
open SlideAssetsShared
open Utilities

exception MissingAssetException of string

/// Returns the lecture-local source directory derived from the markdown file stem.
let srcDirFor (paths: PresentationPaths) (mdPath: string) =
    relToLectures paths.LecturesDir mdPath
    |> getRelativeDerivedDirectoryPath
    |> combineRootAndRelativePath paths.LecturesDir

/// Returns the shared asset directory that mirrors the markdown file's containing directory.
let sharedAssetDirFor (assetsDir: string) (lecturesDir: string) (mdPath: string) =
    relToLectures lecturesDir mdPath
    |> Path.GetDirectoryName
    |> combineRootAndRelativePath assetsDir

/// Returns the shared source directory that contains the markdown file.
let sharedSrcDirFor (paths: PresentationPaths) (mdPath: string) =
    relToLectures paths.LecturesDir mdPath
    |> Path.GetDirectoryName
    |> combineRootAndRelativePath paths.LecturesDir

/// Resolves `localPath` under `baseDir` and returns `None` when it escapes that root.
let tryResolveUnder (baseDir: string) (localPath: string) =
    let fullPath = Path.GetFullPath(Path.Combine(baseDir, localPath))
    let root = Path.GetFullPath baseDir
    let rootSep = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + string Path.DirectorySeparatorChar

    if startsWithIgnoreCase rootSep fullPath then
        Some fullPath
    else
        None

/// Resolves a local markdown image reference to the asset path expected for `mdPath`.
let tryResolveRef (paths: PresentationPaths) (refText: string) (mdPath: string) =
    match Preprocess.tryGetLocalImageReferencePath refText with
    | None -> Ok None
    | Some localPath when Path.IsPathRooted localPath ->
        Ok(Some(Path.GetFullPath localPath))
    | Some localPath ->
        let assetDir = assetDirFor paths.AssetsDir paths.LecturesDir mdPath
        let sharedAssetDir = sharedAssetDirFor paths.AssetsDir paths.LecturesDir mdPath

        match tryResolveUnder assetDir localPath, tryResolveUnder sharedAssetDir localPath with
        | Some localAsset, Some sharedAsset when File.Exists localAsset ->
            Ok(Some localAsset)
        | Some _, Some sharedAsset when File.Exists sharedAsset ->
            Ok(Some sharedAsset)
        | Some localAsset, Some _ ->
            Ok(Some localAsset)
        | _ ->
            Error "The relative reference escapes the lecture-local and shared asset directories."

/// Converts a derived slide-image asset path back into the corresponding source `.pptx` path when possible.
let private tryGetPptxSource (srcDir: string) (refPath: string) =
    let refDir = Path.GetDirectoryName refPath
    let refFile = Path.GetFileName refPath

    if String.IsNullOrWhiteSpace refDir
       || not (startsWithIgnoreCase "slide_" refFile)
       || not (equalsIgnoreCase (Path.GetExtension refFile) ".png") then
        None
    else
        let pptDir = Path.GetFileName refDir

        if String.IsNullOrWhiteSpace pptDir || not (pptDir.EndsWith("_", StringComparison.Ordinal)) then
            None
        else
            let pptStem = pptDir.Substring(0, pptDir.Length - 1)
            let parentDir = Path.GetDirectoryName refDir
            let relPptx =
                if String.IsNullOrWhiteSpace parentDir then
                    pptStem + ".pptx"
                else
                    Path.Combine(parentDir, pptStem + ".pptx")

            Some(Path.Combine(srcDir, relPptx))

/// Guesses nearby asset references that may help a user correct a missing markdown image reference.
let private guessRefs (paths: PresentationPaths) (refPath: string) (mdPath: string) =
    let assetDir = assetDirFor paths.AssetsDir paths.LecturesDir mdPath
    let sharedAssetDir = sharedAssetDirFor paths.AssetsDir paths.LecturesDir mdPath
    let srcDir = srcDirFor paths mdPath
    let sharedSrcDir = sharedSrcDirFor paths mdPath
    let name = Path.GetFileName refPath
    let stem = Path.GetFileNameWithoutExtension refPath

    let containsIgnoreCase (needle: string) (haystack: string) =
        haystack.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0

    let matchesRef (path: string) =
        let candName = Path.GetFileName path
        let candStem = Path.GetFileNameWithoutExtension path

        equalsIgnoreCase candName name
        || equalsIgnoreCase candStem stem
        || containsIgnoreCase stem candName

    let slashPath (path: string) =
        path.Replace('\\', '/')

    let assetRefs =
        if Directory.Exists assetDir then
            Directory.GetFiles(assetDir, "*", SearchOption.AllDirectories)
            |> Array.choose (fun path ->
                if matchesRef path then
                    Some(Path.GetRelativePath(assetDir, path) |> slashPath)
                else
                    None)
        else
            [||]

    let sharedAssetRefs =
        if Directory.Exists sharedAssetDir then
            Directory.GetFiles(sharedAssetDir, "*", SearchOption.AllDirectories)
            |> Array.choose (fun path ->
                if matchesRef path then
                    Some(Path.GetRelativePath(sharedAssetDir, path) |> slashPath)
                else
                    None)
        else
            [||]

    let srcRefs =
        if Directory.Exists srcDir then
            Directory.GetFiles(srcDir, "*", SearchOption.AllDirectories)
            |> Array.choose (fun path ->
                if matchesRef path then
                    let relSrc = Path.GetRelativePath(srcDir, path)

                    match Path.GetExtension path with
                    | ext when equalsIgnoreCase ext ".mmd"
                               || equalsIgnoreCase ext ".png" ->
                        Some(Path.ChangeExtension(relSrc, ".png") |> slashPath)
                    | ext when equalsIgnoreCase ext ".pptx" ->
                        let refLeaf = Path.GetFileName refPath
                        let derivedDir = Path.GetFileNameWithoutExtension relSrc |> getDerivedDirectoryName
                        let parentDir = Path.GetDirectoryName relSrc
                        let relDir =
                            if String.IsNullOrWhiteSpace parentDir then derivedDir
                            else Path.Combine(parentDir, derivedDir)
                        Some(Path.Combine(relDir, refLeaf) |> slashPath)
                    | _ ->
                        None
                else
                    None)
        else
            [||]

    let sharedSrcRefs =
        if Directory.Exists sharedSrcDir then
            Directory.GetFiles(sharedSrcDir, "*", SearchOption.AllDirectories)
            |> Array.choose (fun path ->
                if matchesRef path then
                    let relSrc = Path.GetRelativePath(sharedSrcDir, path)

                    match Path.GetExtension path with
                    | ext when equalsIgnoreCase ext ".mmd"
                               || equalsIgnoreCase ext ".png" ->
                        Some(Path.ChangeExtension(relSrc, ".png") |> slashPath)
                    | ext when equalsIgnoreCase ext ".pptx" ->
                        let refLeaf = Path.GetFileName refPath
                        let derivedDir = Path.GetFileNameWithoutExtension relSrc |> getDerivedDirectoryName
                        let parentDir = Path.GetDirectoryName relSrc
                        let relDir =
                            if String.IsNullOrWhiteSpace parentDir then derivedDir
                            else Path.Combine(parentDir, derivedDir)
                        Some(Path.Combine(relDir, refLeaf) |> slashPath)
                    | _ ->
                        None
                else
                    None)
        else
            [||]

    [| assetRefs; sharedAssetRefs; srcRefs; sharedSrcRefs |]
    |> Array.concat
    |> Array.distinct
    |> Array.truncate 5
    |> Array.toList

/// Formats a user-facing missing-asset error for a markdown image reference.
let missingAssetMessage (paths: PresentationPaths) (refText: string) (mdPath: string) =
    let assetDir = assetDirFor paths.AssetsDir paths.LecturesDir mdPath
    let sharedAssetDir = sharedAssetDirFor paths.AssetsDir paths.LecturesDir mdPath
    let srcDir = srcDirFor paths mdPath
    let sharedSrcDir = sharedSrcDirFor paths mdPath
    let refText = refText.Trim()
    let display = collapseParentSegmentsForDisplay

    let heading =
        [
            "Missing asset referenced from markdown."
            $"  Markdown file: {display mdPath}"
            $"  Reference: {refText}"
        ]

    let body =
        match tryResolveRef paths refText mdPath with
        | Error reason ->
            [
                $"  This reference is invalid: {reason}"
                $"  Relative asset references for this markdown file must resolve under one of:"
                $"    - {display assetDir}"
                $"    - {display sharedAssetDir}"
            ]
        | Ok None ->
            [ "  This reference is not a local file path that the build can validate." ]
        | Ok(Some expectedPath) when File.Exists expectedPath ->
            [ $"  Asset exists at: {display expectedPath}" ]
        | Ok(Some expectedPath) ->
            let localRef = Preprocess.tryGetLocalImageReferencePath refText
            let expectedSources =
                match localRef with
                | Some localPath when not (Path.IsPathRooted localPath) ->
                    let sourcePng = Path.Combine(srcDir, localPath)
                    let sourceMermaid = Path.ChangeExtension(sourcePng, ".mmd")
                    let pptxSource = tryGetPptxSource srcDir localPath
                    let sharedSourcePng = Path.Combine(sharedSrcDir, localPath)
                    let sharedSourceMermaid = Path.ChangeExtension(sharedSourcePng, ".mmd")
                    let sharedPptxSource = tryGetPptxSource sharedSrcDir localPath
                    let sharedAssetPath = Path.Combine(sharedAssetDir, localPath)

                    [
                        $"  Expected generated asset: {display expectedPath}"
                        $"  Shared fallback asset: {display sharedAssetPath}"
                        $"  This would normally come from one of these source locations:"
                        $"    - lecture-local PNG: {display sourcePng}"
                        $"    - lecture-local Mermaid: {display sourceMermaid}"
                    ]
                    @
                    (match pptxSource with
                     | Some candidate -> [ $"    - lecture-local PowerPoint: {display candidate}" ]
                     | None -> [])
                    @
                    [
                        $"    - shared PNG: {display sharedSourcePng}"
                        $"    - shared Mermaid: {display sharedSourceMermaid}"
                    ]
                    @
                    (match sharedPptxSource with
                     | Some candidate -> [ $"    - shared PowerPoint: {display candidate}" ]
                     | None -> [])
                | Some localPath ->
                    [
                        $"  This is an absolute local file path, and it does not exist: {display expectedPath}"
                    ]
                | None ->
                    [ $"  Expected generated asset: {display expectedPath}" ]

            let guesses =
                match localRef with
                | Some localPath when not (Path.IsPathRooted localPath) ->
                    guessRefs paths localPath mdPath
                | _ ->
                    []

            if List.isEmpty guesses then
                expectedSources
            else
                expectedSources
                @ ("  Closest matching references:" :: (guesses |> List.map (fun guess -> $"    - {guess}")))

    String.concat Environment.NewLine (heading @ body)

/// Validates local markdown image references before Pandoc runs.
let validateMarkdownAssets (paths: PresentationPaths) (mdPath: string) =
    let parsed =
        File.ReadAllText mdPath
        |> Preprocess.parseMarkdown

    parsed
    |> Preprocess.getMarkdownImageReferences
    |> List.iter (fun refText ->
        match tryResolveRef paths refText mdPath with
        | Ok None ->
            ()
        | Ok(Some resolvedPath) when File.Exists resolvedPath ->
            ()
        | _ ->
            let userMessage = missingAssetMessage paths refText mdPath
            raiseStandardError MissingAssetError (Some userMessage) "Missing asset referenced from markdown '%s': %s" mdPath refText)
let private hasInterestingDebugMetadata (slide: ParsedSlide) =
    let hasDerivedInfo =
        slide.SlideInfo.ParagraphVSpace <> []
        || slide.SlideInfo.DefaultParagraphVSpace.IsSome

    let isPlainTreeSlide =
        match slide.SlideMeta with
        | Some
            { Tree = Some { WidthPct = None }
              ColAdjustWidthPct = None
              StartIndex = None
              TableFontSize = None
              TextFontSize = None
              TableColAdjust = [] } ->
            true
        | _ ->
            false

    hasDerivedInfo
    || (slide.SlideMeta.IsSome && not isPlainTreeSlide)

let private formatDerivedSlideInfo (info: SlideInfo) =
    [ match info.DefaultParagraphVSpace with
      | Some lineUnits ->
          yield sprintf "default paragraph spacing: %M line(s)" lineUnits
      | None -> ()

      match info.ParagraphVSpace with
      | [] -> ()
      | tweaks ->
          yield "paragraph spacing tweaks:"

          for tweak in tweaks do
              yield sprintf "  - boundary %d, region %A: %M line(s)" tweak.BoundaryIndex tweak.Region tweak.LineUnits ]

let private formatSlideDebugging (slide: ParsedSlide) =
    let authoredLines =
        slide.SlideMeta
        |> Option.map SlideMeta.getMetaDebugging
        |> Option.toList
        |> List.collect (fun text -> text.Split([| Environment.NewLine |], StringSplitOptions.None) |> Array.toList)

    authoredLines @ formatDerivedSlideInfo slide.SlideInfo

/// Prints readable per-slide semantic metadata details when debug metadata output is enabled.
let printMetaDebugging (relMd: string) (deck: Deck) =
    let print = log true
    match deck.Slides with
    | [] ->
        ()
    | _ ->
        print $"  metadata debug: {relMd}"
        let treeNums = 
            deck.Slides
            |> List.choose (fun slide ->
                slide.SlideMeta
                |> Option.bind (fun slideMeta -> slideMeta.Tree |> Option.map (fun _ -> slide.SlideNumber)))
        print $"    slides with trees: {treeNums:A}"
        deck.Slides
        |> List.filter hasInterestingDebugMetadata
        |> List.iter (fun slide ->
            let formattedMetadata =
                formatSlideDebugging slide
                |> String.concat (Environment.NewLine + "      ")

            print $"    Slide {slide.SlideNumber}"
            print $"      {formattedMetadata}"
            print "")

let private resolveTreePictureDir (paths: PresentationPaths) (treeDir: string) =
    if Path.IsPathRooted treeDir then
        Path.GetFullPath treeDir
    else
        Path.Combine(paths.RepoRoot, treeDir)
        |> Path.GetFullPath

let effectiveTreePictureDir (paths: PresentationPaths) (treeDirOverride: string option) (mdPath: string) =
    treeDirOverride
    |> Option.orElseWith (fun () -> Preprocess.getYamlTreeDir mdPath)
    |> Option.defaultValue paths.PictureDir
    |> resolveTreePictureDir paths
