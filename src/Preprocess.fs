module Preprocess

open System.IO
open System.Text
open BuildTypes

type MermaidAssetPaths = PreprocessMarkdownParsing.MermaidAssetPaths

let metaDataSyntax = PreprocessMetadata.metaDataSyntax
let parseMetaLine = PreprocessMetadata.parseMetaLine
let getYamlTreeDir = PreprocessMetadata.getYamlTreeDir
let parseMarkdown = PreprocessMarkdownParsing.parseMarkdown
let processSlideContent = PreprocessMarkdownParsing.processSlideContent
let tryGetLocalImageReferencePath = PreprocessMarkdownParsing.tryGetLocalImageReferencePath
let getMarkdownImageReferences = PreprocessDeck.getMarkdownImageReferences

let preprocessMarkdown
        (run: string -> string -> unit)
        (mmdcCmd: string)
        (paths: MermaidAssetPaths)
        (inputMdPath: string)
    : SourceData =
    let src = File.ReadAllText(inputMdPath, Encoding.UTF8)
    let yaml = PreprocessMetadata.getYamlFrontMatterMap src
    let parsed = src |> PreprocessMarkdownParsing.parseMarkdown
    let mermaidInfo : MermaidMarkdownInfo =
        { RunMermaid = run
          MermaidCmd = mmdcCmd
          MermaidCacheDir = paths.AssetCacheDir }

    let processed = parsed |> PreprocessMarkdownParsing.processSlideContent

    let mermaidCount =
        processed
        |> List.sumBy (function | MermaidBlock _ -> 1 | _ -> 0)

    let markdown =
        processed
        |> MarkdownCreation.replaceMermaidBlocksWithLinks mermaidInfo
        |> PreprocessMarkdownParsing.renderProcessedMarkdown paths

    let assetSummaries =
        [
            if mermaidCount > 0 then
                "embedded Mermaid", mermaidCount
        ]

    let deck = PreprocessDeck.buildDeck yaml parsed assetSummaries

    { Deck = deck
      Markdown = markdown
      ParsedMarkdown = parsed
      ResolvedSlideData = [] }




