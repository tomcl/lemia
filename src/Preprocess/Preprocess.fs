module Preprocess

// Top-level markdown preprocessing entry point. Reads the lecture markdown, runs
// `PreprocessMetadata` for YAML/HTML-comment metadata, `PreprocessParsing` for the
// per-line parser, `PreprocessDeck` for deck assembly, and `MarkdownCreation` to emit the
// Pandoc-ready markdown plus an asset summary. Output is consumed by `TransformSlides`.

open System.IO
open System.Text
open AppTypes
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

/// Reads UTF-8 markdown source text from a file path.
let readMarkdown (inputMdPath: string) =
    File.ReadAllText(inputMdPath, Encoding.UTF8)

/// Extracts YAML front matter metadata from the source markdown text.
let extractYaml = PreprocessMetadata.getYamlFrontMatterMap

/// Parses markdown source into the temporary `ParseOutput` representation used by preprocessing.
let parseMarkdown = PreprocessParsing.parseMarkdown

/// Collapses supported fenced blocks into structured values after raw markdown parsing.
let collectBlocks = PreprocessParsing.collectBlocks

/// Resolves a markdown image target to a local file path when the target is file-based.
let tryGetLocalImageReferencePath = PreprocessParsing.tryGetLocalImageReferencePath

/// Collects markdown image targets from parsed markdown content.
let getMarkdownImageReferences = PreprocessDeck.getMarkdownImageReferences

let private getMermaidInfo
        (run: string -> string -> unit)
        (mmdcCmd: string)
        (paths: MermaidAssetPaths)
        (templateGeometry: TemplateLayoutGeometry option)
        (inputMdPath: string) =
    let mermaidInfo : MermaidMarkdownInfo =
        { RunMermaid = run
          MermaidCmd = mmdcCmd
          MermaidCacheDir = paths.AssetCacheDir
          LectureName = Some (Path.GetFileNameWithoutExtension inputMdPath)
          DeckMeta = None
          TemplateLayoutGeometry = templateGeometry }

    mermaidInfo

let private countEmbeddedMermaidBlocks (parsed: ParseOutput list) =
    parsed
    |> List.sumBy (function | MermaidBlock _ -> 1 | _ -> 0)

/// Builds transitional `SourceData` from deck-ready parsed markdown, keeping `Markdown` empty until the final render step.
let buildDeck (templateGeometry: TemplateLayoutGeometry option) (inputMdPath: string) (yaml: Map<string, string>) (parsed: ParseOutput list) : SourceData =
    let assetSummaries =
        [
            match countEmbeddedMermaidBlocks parsed with
            | 0 -> ()
            | mermaidCount -> yield "embedded Mermaid", mermaidCount
        ]

    let deck = PreprocessDeck.buildDeck templateGeometry inputMdPath yaml parsed assetSummaries

    { Deck = deck
      Markdown = ""
      ResolvedSlideData = [] }

/// Creates cached SVGs for embedded Mermaid blocks already discovered in `SourceData.Deck`.
let createMermaidSvgs (mermaidInfo: MermaidMarkdownInfo) (sourceData: SourceData) : SourceData =
    MarkdownCreation.cacheDeckMermaidSvgs { mermaidInfo with DeckMeta = Some sourceData.Deck.DeckMeta } sourceData.Deck

    sourceData

/// Renders Pandoc markdown into `SourceData.Markdown`.
let renderMarkdown (paths: MermaidAssetPaths) (mermaidInfo: MermaidMarkdownInfo) (sourceData: SourceData) : SourceData =
    { sourceData with
        Markdown =
            sourceData.Deck
            |> MarkdownCreation.deckToPandocMarkdown (Some paths) (Some { mermaidInfo with DeckMeta = Some sourceData.Deck.DeckMeta }) }

/// Preprocesses one markdown lecture into deck metadata and Pandoc markdown.
let preprocessMarkdown
        (run: string -> string -> unit)
        (mmdcCmd: string)
        (paths: MermaidAssetPaths)
        (templateGeometry: TemplateLayoutGeometry option)
        (inputMdPath: string)
    : SourceData =
    let mermaidInfo = getMermaidInfo run mmdcCmd paths templateGeometry inputMdPath
    let src = readMarkdown inputMdPath
    let yaml = extractYaml src

    src
    |> parseMarkdown
    |> collectBlocks
    |> buildDeck templateGeometry inputMdPath yaml
    |> createMermaidSvgs mermaidInfo
    |> renderMarkdown paths mermaidInfo




