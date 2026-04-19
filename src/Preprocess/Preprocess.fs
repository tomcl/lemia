module Preprocess

open System.IO
open System.Text
open BuildTypes
open Utilities
open PreprocessMetadata
open PreprocessParsing
open PreprocessDeck


type MermaidAssetPaths = PreprocessParsing.MermaidAssetPaths

/// Transitional parsed markdown state carried between raw parsing and deck construction.
type ParsedMarkdown =
    { ParseOutput: ParseOutput list }

/// Syntax help text for supported slide metadata comments.
let metaDataSyntax = PreprocessMetadata.metaDataSyntax

/// Parses one slide metadata comment into structured slide metadata.
let parseMetaLine = PreprocessMetadata.parseMetaLine

/// Reads the optional `treedir` YAML setting from a markdown source file.
let getYamlTreeDir = PreprocessMetadata.getYamlTreeDir

/// Reads UTF-8 markdown source text from a file path.
let readMarkdown (inputMdPath: string) =
    File.ReadAllText(inputMdPath, Encoding.UTF8)

/// Extracts YAML front matter metadata from the source markdown text.
let extractYaml = PreprocessMetadata.getYamlFrontMatterMap

/// Parses markdown source into the temporary `ParseOutput` representation used by preprocessing.
let parseMarkdown (src: string) : ParsedMarkdown =
    { ParseOutput = PreprocessParsing.parseMarkdown src }

/// Collapses embedded Mermaid fences into `MermaidBlock` values after raw markdown parsing.
let collectMermaidBlocks (parsed: ParsedMarkdown) : ParsedMarkdown =
    { parsed with ParseOutput = PreprocessParsing.collectMermaidBlocks parsed.ParseOutput }

/// Rewrites parsed slide content into the restricted Pandoc-compatible form used by deprecated path 1.
let processSlideContent = PreprocessParsing.processSlideContent

/// Resolves a markdown image target to a local file path when the target is file-based.
let tryGetLocalImageReferencePath = PreprocessParsing.tryGetLocalImageReferencePath

/// Collects markdown image targets from parsed markdown content.
let getMarkdownImageReferences = PreprocessDeck.getMarkdownImageReferences

let private getMermaidInfo
        (run: string -> string -> unit)
        (mmdcCmd: string)
        (paths: MermaidAssetPaths)
        (inputMdPath: string) =
    let mermaidInfo : MermaidMarkdownInfo =
        { RunMermaid = run
          MermaidCmd = mmdcCmd
          MermaidCacheDir = paths.AssetCacheDir
          LectureName = Some (Path.GetFileNameWithoutExtension inputMdPath)
          DeckMeta = None }

    mermaidInfo

let private countEmbeddedMermaidBlocks (parsed: ParseOutput list) =
    parsed
    |> List.sumBy (function | MermaidBlock _ -> 1 | _ -> 0)

/// Builds transitional `SourceData` from deck-ready parsed markdown, keeping `Markdown` empty until the final render step.
let buildDeck (inputMdPath: string) (yaml: Map<string, string>) (parsed: ParsedMarkdown) : SourceData =
    let assetSummaries =
        [
            match countEmbeddedMermaidBlocks parsed.ParseOutput with
            | 0 -> ()
            | mermaidCount -> yield "embedded Mermaid", mermaidCount
        ]

    let deck = PreprocessDeck.buildDeck inputMdPath yaml parsed.ParseOutput assetSummaries

    { Deck = deck
      Markdown = ""
      ParsedMarkdown = parsed.ParseOutput
      ResolvedSlideData = [] }

/// Creates cached SVGs for embedded Mermaid blocks already discovered in `SourceData.ParsedMarkdown`.
let createMermaidSvgs (mermaidInfo: MermaidMarkdownInfo) (sourceData: SourceData) : SourceData =
    MarkdownCreation.cacheDeckMermaidSvgs { mermaidInfo with DeckMeta = Some sourceData.Deck.DeckMeta } sourceData.Deck

    sourceData

/// Renders deprecated path-1 markdown from `SourceData.ParsedMarkdown` for comparison purposes.
let renderMarkdownPath1 (paths: MermaidAssetPaths) (mermaidInfo: MermaidMarkdownInfo) (sourceData: SourceData) : string =
    sourceData.ParsedMarkdown
    |> processSlideContent
    |> MarkdownCreation.replaceMermaidBlocksWithLinks mermaidInfo
    |> parseOutputToMarkdownPath1 paths

/// Renders the active path-2 Pandoc markdown into `SourceData.Markdown`.
let renderMarkdown (paths: MermaidAssetPaths) (mermaidInfo: MermaidMarkdownInfo) (sourceData: SourceData) : SourceData =
    { sourceData with
        Markdown =
            sourceData.Deck
            |> MarkdownCreation.deckToPandocMarkdown (Some paths) (Some { mermaidInfo with DeckMeta = Some sourceData.Deck.DeckMeta }) }

let private splitLines (text: string) =
    text.Replace("\r\n", "\n").Split('\n') |> Array.toList

let private compareLines (pass1: string) (pass2: string) =
    let pass1Lines = splitLines pass1
    let pass2Lines = splitLines pass2
    let sharedCount = min pass1Lines.Length pass2Lines.Length

    let mismatchCount =
        [ 0 .. sharedCount - 1 ]
        |> List.sumBy (fun i -> if pass1Lines[i] = pass2Lines[i] then 0 else 1)
        |> fun count -> count + abs (pass1Lines.Length - pass2Lines.Length)

    let firstDiffLine =
        [ 0 .. sharedCount - 1 ]
        |> List.tryFind (fun i -> pass1Lines[i] <> pass2Lines[i])
        |> Option.map ((+) 1)
        |> Option.orElse (if pass1Lines.Length <> pass2Lines.Length then Some(sharedCount + 1) else None)

    let firstDiffPass1 =
        firstDiffLine
        |> Option.bind (fun lineNo -> pass1Lines |> List.tryItem (lineNo - 1))
        |> Option.defaultValue "<no line>"

    let firstDiffPass2 =
        firstDiffLine
        |> Option.bind (fun lineNo -> pass2Lines |> List.tryItem (lineNo - 1))
        |> Option.defaultValue "<no line>"

    pass1Lines.Length, pass2Lines.Length, mismatchCount, firstDiffLine, firstDiffPass1, firstDiffPass2

/// Generates and saves both markdown preprocessing paths for one source file so their outputs can be compared.
let compareMarkdownPaths
        (run: string -> string -> unit)
        (mmdcCmd: string)
        (paths: MermaidAssetPaths)
        (inputMdPath: string)
        (outputDir: string)
    : MarkdownPassComparison =
    let mermaidInfo = getMermaidInfo run mmdcCmd paths inputMdPath
    let src = readMarkdown inputMdPath
    let yaml = extractYaml src

    let sourceData =
        src
        |> parseMarkdown
        |> collectMermaidBlocks
        |> buildDeck inputMdPath yaml
        |> createMermaidSvgs mermaidInfo

    let path1 =
        sourceData
        |> renderMarkdownPath1 paths mermaidInfo

    let path2 =
        sourceData
        |> renderMarkdown paths mermaidInfo
        |> _.Markdown

    let pass1LineCount, pass2LineCount, mismatchCount, firstDiffLine, firstDiffPass1, firstDiffPass2 =
        compareLines path1 path2

    ensureDir outputDir

    let pass1Path = Path.Combine(outputDir, "path1.md")
    let pass2Path = Path.Combine(outputDir, "path2.md")
    let summaryPath = Path.Combine(outputDir, "summary.txt")
    let summary =
        [ $"Source: {Path.GetFullPath inputMdPath}"
          $"Path1Path: {pass1Path}"
          $"Path2Path: {pass2Path}"
          $"Equal: {path1 = path2}"
          $"Path1LineCount: {pass1LineCount}"
          $"Path2LineCount: {pass2LineCount}"
          $"MismatchCount: {mismatchCount}"
          match firstDiffLine with
          | Some lineNo ->
              $"FirstDifferenceLine: {lineNo}"
              $"Path1Line: {firstDiffPass1}"
              $"Path2Line: {firstDiffPass2}"
          | None ->
              "FirstDifferenceLine: <none>" ]
        |> String.concat "\n"

    writeUtf8NoBom pass1Path path1
    writeUtf8NoBom pass2Path path2
    writeUtf8NoBom summaryPath summary

    { Path1Markdown = path1
      Path2Markdown = path2
      OutputDir = outputDir
      Pass1Path = pass1Path
      Pass2Path = pass2Path
      SummaryPath = summaryPath
      Summary = summary }

/// Preprocesses one markdown lecture into deck metadata, parsed markdown, and the active path-2 Pandoc markdown.
let preprocessMarkdown
        (run: string -> string -> unit)
        (mmdcCmd: string)
        (paths: MermaidAssetPaths)
        (inputMdPath: string)
    : SourceData =
    let mermaidInfo = getMermaidInfo run mmdcCmd paths inputMdPath
    let src = readMarkdown inputMdPath
    let yaml = extractYaml src

    src
    |> parseMarkdown
    |> collectMermaidBlocks
    |> buildDeck inputMdPath yaml
    |> createMermaidSvgs mermaidInfo
    |> renderMarkdown paths mermaidInfo




