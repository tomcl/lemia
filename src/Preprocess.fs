module Preprocess

open System.IO
open System.Text
open BuildTypes
open Utilities
open PreprocessMetadata
open PreprocessParsing
open PreprocessDeck


type MermaidAssetPaths = PreprocessParsing.MermaidAssetPaths

/// Syntax help text for supported slide metadata comments.
let metaDataSyntax = PreprocessMetadata.metaDataSyntax

/// Parses one slide metadata comment into structured slide metadata.
let parseMetaLine = PreprocessMetadata.parseMetaLine

/// Reads the optional `treedir` YAML setting from a markdown source file.
let getYamlTreeDir = PreprocessMetadata.getYamlTreeDir

/// Parses markdown source into the temporary `ParseOutput` representation.
let parseMarkdown = PreprocessParsing.parseMarkdown

/// Rewrites parsed slide content into the restricted Pandoc-compatible form used by preprocessing.
let processSlideContent = PreprocessParsing.processSlideContent

/// Resolves a markdown image target to a local file path when the target is file-based.
let tryGetLocalImageReferencePath = PreprocessParsing.tryGetLocalImageReferencePath

/// Collects markdown image targets from parsed markdown content.
let getMarkdownImageReferences = PreprocessDeck.getMarkdownImageReferences

let private readMarkdownSource
        (run: string -> string -> unit)
        (mmdcCmd: string)
        (paths: MermaidAssetPaths)
        (inputMdPath: string) =
    let src = File.ReadAllText(inputMdPath, Encoding.UTF8)
    let yaml = PreprocessMetadata.getYamlFrontMatterMap src
    let parsed = src |> PreprocessParsing.parseMarkdown
    let mermaidInfo : MermaidMarkdownInfo =
        { RunMermaid = run
          MermaidCmd = mmdcCmd
          MermaidCacheDir = paths.AssetCacheDir }

    let processed = parsed |> PreprocessParsing.processSlideContent

    let mermaidCount =
        processed
        |> List.sumBy (function | MermaidBlock _ -> 1 | _ -> 0)

    let assetSummaries =
        [
            if mermaidCount > 0 then
                "embedded Mermaid", mermaidCount
        ]

    let deck = PreprocessDeck.buildDeck yaml parsed assetSummaries
    parsed, processed, mermaidInfo, deck, assetSummaries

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

/// Generates and saves both markdown preprocessing passes for one source file so their outputs can be compared.
let compareMarkdownPasses
        (run: string -> string -> unit)
        (mmdcCmd: string)
        (paths: MermaidAssetPaths)
        (inputMdPath: string)
        (outputDir: string)
    : MarkdownPassComparison =
    let _, processed, mermaidInfo, deck, _ = readMarkdownSource run mmdcCmd paths inputMdPath

    let pass1 =
        processed
        |> MarkdownCreation.replaceMermaidBlocksWithLinks mermaidInfo
        |> PreprocessParsing.parseOutputToMarkdownPass1 paths

    let pass2 =
        deck
        |> MarkdownCreation.deckToPandocMarkdown (Some paths) (Some mermaidInfo)

    let pass1LineCount, pass2LineCount, mismatchCount, firstDiffLine, firstDiffPass1, firstDiffPass2 =
        compareLines pass1 pass2

    ensureDir outputDir

    let pass1Path = Path.Combine(outputDir, "pass1.md")
    let pass2Path = Path.Combine(outputDir, "pass2.md")
    let summaryPath = Path.Combine(outputDir, "summary.txt")
    let summary =
        [ $"Source: {Path.GetFullPath inputMdPath}"
          $"Pass1Path: {pass1Path}"
          $"Pass2Path: {pass2Path}"
          $"Equal: {pass1 = pass2}"
          $"Pass1LineCount: {pass1LineCount}"
          $"Pass2LineCount: {pass2LineCount}"
          $"MismatchCount: {mismatchCount}"
          match firstDiffLine with
          | Some lineNo ->
              $"FirstDifferenceLine: {lineNo}"
              $"Pass1Line: {firstDiffPass1}"
              $"Pass2Line: {firstDiffPass2}"
          | None ->
              "FirstDifferenceLine: <none>" ]
        |> String.concat "\n"

    writeUtf8NoBom pass1Path pass1
    writeUtf8NoBom pass2Path pass2
    writeUtf8NoBom summaryPath summary

    { Pass1Markdown = pass1
      Pass2Markdown = pass2
      OutputDir = outputDir
      Pass1Path = pass1Path
      Pass2Path = pass2Path
      SummaryPath = summaryPath
      Summary = summary }

/// Preprocesses one markdown lecture into deck metadata, parsed markdown, and the active pass-2 Pandoc markdown.
let preprocessMarkdown
        (run: string -> string -> unit)
        (mmdcCmd: string)
        (paths: MermaidAssetPaths)
        (inputMdPath: string)
    : SourceData =
    let parsed, processed, mermaidInfo, deck, _ = readMarkdownSource run mmdcCmd paths inputMdPath

    let markdown =
        deck
        |> MarkdownCreation.deckToPandocMarkdown (Some paths) (Some mermaidInfo)

    { Deck = deck
      Markdown = markdown
      ParsedMarkdown = parsed
      ResolvedSlideData = [] }




