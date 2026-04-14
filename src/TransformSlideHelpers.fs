module TransformSlideHelpers

open System
open System.IO
open BuildTypes
open TransformAssetShared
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
            eprintfn "%s" (missingAssetMessage paths refText mdPath)
            raise (MissingAssetException "Missing asset"))

type private OutputSlideInfo =
    { SlideNumber: int
      TitleText: string option }

let private normalizeTitleText (text: string) =
    text
        .Replace("\u2018", "'")
        .Replace("\u2019", "'")
        .Replace("\u201C", "\"")
        .Replace("\u201D", "\"")
        .Replace("\u2013", "-")
        .Replace("\u2014", "-")
        .Replace("\u2026", "...")
        .Replace("\u00A0", " ")
        .Split([| ' '; '\t'; '\r'; '\n' |], StringSplitOptions.RemoveEmptyEntries)
    |> String.concat " "

let private tryGetOutputSlideTitleText (slidePath: string) =
    let slideDoc = System.Xml.Linq.XDocument.Load slidePath
    let titleTypes = set [ "title"; "ctrTitle"; "subTitle" ]

    PptxHelpers.slideShapeElements (set [ "sp" ]) slideDoc
    |> Seq.tryPick (fun shape ->
        match PptxHelpers.tryGetPlaceholderInfo shape with
        | Some ph when ph.Type |> Option.exists titleTypes.Contains ->
            let text =
                shape.Descendants(PptxHelpers.xname PptxHelpers.aNs "t")
                |> Seq.map _.Value
                |> String.concat " "
                |> normalizeTitleText

            if String.IsNullOrWhiteSpace text then None else Some text
        | _ ->
            None)

let private getOutputSlides (unzipDir: string) =
    let slidesDir = Path.Combine(unzipDir, "ppt", "slides")

    if Directory.Exists slidesDir then
        Directory.GetFiles(slidesDir, "slide*.xml", SearchOption.TopDirectoryOnly)
        |> Array.choose (fun path ->
            let name = Path.GetFileNameWithoutExtension path

            if startsWithIgnoreCase "slide" name then
                let suffix = name.Substring("slide".Length)

                match Int32.TryParse suffix with
                | true, slideNumber when slideNumber > 0 ->
                    Some
                        { SlideNumber = slideNumber
                          TitleText = tryGetOutputSlideTitleText path }
                | _ ->
                    None
            else
                None)
        |> Array.sortBy _.SlideNumber
        |> Array.toList
    else
        []

let rec private takeLeadingUntitledLogicalSlides acc (remaining: (int * SlidePosition) list) =
    match remaining with
    | (_, (pos: SlidePosition)) as slide :: rest when pos.TitleText.IsNone ->
        takeLeadingUntitledLogicalSlides (slide :: acc) rest
    | _ ->
        List.rev acc, remaining

let private tryFindMatchingTitledOutputSlide (expectedTitle: string) (slides: OutputSlideInfo list) =
    let expectedTitle = normalizeTitleText expectedTitle

    let rec loop skipped remaining =
        match remaining with
        | [] ->
            None
        | slide :: rest ->
            match slide.TitleText with
            | Some title when normalizeTitleText title = expectedTitle ->
                Some(List.rev skipped, slide, rest)
            | _ ->
                loop (slide :: skipped) rest

    loop [] slides

let private trimInitialOutputSlidesForLogicalDeck (logicalSlides: (int * SlidePosition) list) (outputSlides: OutputSlideInfo list) =
    let leadingSectionSlides, restLogical = takeLeadingUntitledLogicalSlides [] logicalSlides
    let sectionCount = leadingSectionSlides.Length

    match restLogical with
    | [] ->
        if outputSlides.Length <= sectionCount then
            outputSlides
        else
            outputSlides |> List.skip (outputSlides.Length - sectionCount)
    | (_, pos) :: _ ->
        let nextTitle =
            pos.TitleText
            |> Option.defaultWith (fun () -> failwith "Expected titled logical slide after leading section slides.")

        match tryFindMatchingTitledOutputSlide nextTitle outputSlides with
        | None ->
            outputSlides
        | Some(skipped, matched, restOutput) ->
            if skipped.Length < sectionCount then
                failwithf "Could not map %d section slide(s) before titled slide '%s'." sectionCount nextTitle

            let keptSkipped =
                skipped
                |> List.skip (skipped.Length - sectionCount)

            keptSkipped @ (matched :: restOutput)

let private resolveLogicalSlidesToOutputSlides (slidePositions: (int * SlidePosition) list) (outputSlides: OutputSlideInfo list) : (int * int) list =
    let failMapping fmt =
        Printf.ksprintf failwith fmt

    let rec loop sectionsBefore (remainingLogical: (int * SlidePosition) list) (remainingOutput: OutputSlideInfo list) acc =
        match remainingLogical with
        | [] ->
            List.rev acc
        | (_, (pos: SlidePosition)) :: _ when pos.TitleText.IsNone ->
            let sectionSlides, restLogical = takeLeadingUntitledLogicalSlides [] remainingLogical
            let sectionCount = sectionSlides.Length

            let chosenSlides, nextOutput =
                match restLogical with
                | [] ->
                    let untitledOutput = remainingOutput |> List.filter (fun slide -> slide.TitleText.IsNone)

                    if untitledOutput.Length < sectionCount then
                        failMapping "Could not map %d section slide(s) at end of deck." sectionCount

                    untitledOutput |> List.skip (untitledOutput.Length - sectionCount), []
                | (_, nextPos) :: _ ->
                    let nextTitle = nextPos.TitleText |> Option.defaultWith (fun () -> failMapping "Expected titled slide after section slides.")

                    match tryFindMatchingTitledOutputSlide nextTitle remainingOutput with
                    | None ->
                        failMapping "Could not find output slide with title '%s'." nextTitle
                    | Some(skipped, matched, restOutput) ->
                        if skipped.Length < sectionCount then
                            failMapping "Could not map %d section slide(s) before titled slide '%s'." sectionCount nextTitle

                        skipped |> List.skip (skipped.Length - sectionCount), matched :: restOutput

            let mappedSections =
                (sectionSlides, chosenSlides)
                ||> List.mapi2 (fun index (logicalSlide, pos) outputSlide ->
                    let outputPosition: SlidePosition =
                        { SectionslidesBefore = sectionsBefore
                          + index
                          TitleText = outputSlide.TitleText }

                    if outputPosition.SectionslidesBefore <> pos.SectionslidesBefore then
                        failMapping "Section slide mapping mismatch for logical slide %d." logicalSlide

                    logicalSlide, outputSlide.SlideNumber)

            loop (sectionsBefore + sectionCount) restLogical nextOutput (List.rev mappedSections @ acc)
        | (logicalSlide, (pos: SlidePosition)) :: restLogical ->
            let title = pos.TitleText |> Option.defaultWith (fun () -> failMapping "Expected titled logical slide %d." logicalSlide)

            match tryFindMatchingTitledOutputSlide title remainingOutput with
            | None ->
                failMapping "Could not find output slide for logical slide %d with title '%s'." logicalSlide title
            | Some(skipped, matched, restOutput) ->
                if skipped |> List.exists (fun slide -> slide.TitleText.IsSome) then
                    failMapping "Unexpected titled output slide encountered before logical slide %d titled '%s'." logicalSlide title

                let outputPosition: SlidePosition =
                    { SectionslidesBefore = sectionsBefore
                      TitleText = matched.TitleText }

                let expectedTitle = pos.TitleText |> Option.map normalizeTitleText
                let actualTitle = outputPosition.TitleText |> Option.map normalizeTitleText

                if outputPosition.SectionslidesBefore <> pos.SectionslidesBefore || actualTitle <> expectedTitle then
                    failMapping "Titled slide mapping mismatch for logical slide %d. Expected title '%s'." logicalSlide title

                loop sectionsBefore restLogical restOutput ((logicalSlide, matched.SlideNumber) :: acc)

    loop 0 slidePositions outputSlides []

/// Resolves logical slide metadata to the output slide numbers in the unzipped PPTX deck.
let resolveOutputSlideMetadata (state: PresentationPostProcessState) =
    let allOutputSlides = getOutputSlides state.UnzipDir
    let outputSlides = allOutputSlides |> trimInitialOutputSlidesForLogicalDeck state.ParseOutput.SlidePositions
    let slideNumberMap =
        resolveLogicalSlidesToOutputSlides state.ParseOutput.SlidePositions outputSlides
        |> Map.ofList

    let resolvedSlideMetadata =
        state.ParseOutput.SlideMetadata
        |> List.map (fun (logicalSlide, md) ->
            let outputSlide =
                if logicalSlide = 0 then
                    allOutputSlides
                    |> List.tryHead
                    |> Option.map _.SlideNumber
                    |> Option.defaultWith (fun () -> failwith "Could not resolve output slide for leading untitled slide metadata.")
                else
                    slideNumberMap
                    |> Map.tryFind logicalSlide
                    |> Option.defaultWith (fun () -> failwithf "Could not resolve output slide for logical slide %d." logicalSlide)

            outputSlide, md)

    { state with ParseOutput = { state.ParseOutput with SlideMetadata = resolvedSlideMetadata } }

let printMetaDebugging (relMd: string) (slideMetadata: (int * SlideMetadata) list) =
    let print = log true
    match slideMetadata with
    | [] ->
        ()
    | _ ->
        print $"  metadata debug: {relMd}"
        let treeNums = 
            slideMetadata 
            |> List.choose (fun (n,smd) -> smd.Tree |> Option.map (fun _ -> n))
        print $"    slides with trees: {treeNums:A}"
        slideMetadata
        |> List.filter (fun (n, smd) -> 
            match smd with 
            | {
                Tree = Some {WidthPct=None}
                ColAdjust=None
                StartIndex=None
                TableColAdjust=[]
                ParagraphVSpace=[]
                DefaultParagraphVSpace=None
                SlidePosition=_
               } -> false
            | _ -> true)
        |> List.iter (fun (slideNumber, md) ->
            let formattedMetadata =
                (SlideMetadata.getMetaDebugging md).Split([| Environment.NewLine |], StringSplitOptions.None)
                |> Array.toList
                |> String.concat (Environment.NewLine + "      ")

            print $"    Slide {slideNumber}"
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
