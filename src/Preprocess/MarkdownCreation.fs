module MarkdownCreation

// Generates the final markdown fed to Pandoc from a parsed `Deck`: writes preamble,
// per-slide content with resolved Mermaid SVG paths (via `AutosizeMermaid.renderMermaidSvg`),
// explicit absolute image paths, and code-block GUID placeholders that
// `PptxCodeBlocks` decodes after Pandoc has run. Called from `Preprocess`.

open System.IO
open AutosizeMermaid
open AppHelpers
open AppTypes
open ErrorHandling
open OtherLanguageClassify
open PreprocessParsing
open Utilities

/// How the markdown generator should serialise content that has
/// non-deterministic or environment-dependent rendering.
/// `ForPandoc` emits the random GUID markerText for `VSpace` (so post-Pandoc
/// replacement can find it) and resolves Mermaid blocks via the asset pipeline.
/// `ForCacheKey` emits a deterministic `@@<lineUnits>` token and uses the raw
/// Mermaid source text — stable across rebuilds, suitable as a measurement-cache key.
type MarkdownMode =
    | ForPandoc
    | ForCacheKey

let private codeBlockPlaceholderPrefix = "LEMIA_CODEBLOCK_"

/// First paragraph of each column on a slide with stacked columns. Text before a table or picture
/// makes Pandoc use its "Comparison" layout, the only one where it keeps everything in a column.
/// `PptxFlow` removes it.
let columnStartMarker = "LEMIA_COLUMN_START"

let private withColumnStart (content: string list) =
    [ ""; columnStartMarker; "" ] @ content

let private isFSharpFenceSuffix (fenceSuffix: string) =
    let languageName = fenceSuffix.Trim()
    equalsIgnoreCase languageName "fsharp"
    || equalsIgnoreCase languageName "f#"

let codeBlockPlaceholderText (fenceSuffix: string) (lines: string list) =
    if isFSharpFenceSuffix fenceSuffix || isHandledLanguage fenceSuffix then
        let codeText = String.concat "\n" lines
        let hash = getStringHash256 (fenceSuffix.Trim() + "\n" + codeText)
        Some(codeBlockPlaceholderPrefix + hash)
    else
        None

let private toMarkdownAbsolutePath (path: string) =
    Path.GetFullPath(path).Replace('\\', '/')

let private createMermaidLinkWithPlacement
        (info: MermaidMarkdownInfo)
        (deckMeta: DeckMetaData option)
        (slide: ParsedSlide option)
        (placement: MermaidPlacement)
        (mmd: MermaidBlockData)
    : ParseOutput =
    let svgPath = renderMermaidSvg info deckMeta slide placement mmd
    MDLine $"![]({toMarkdownAbsolutePath svgPath})"

let createMermaidLink (info: MermaidMarkdownInfo) (mmd: MermaidBlockData) : ParseOutput =
    createMermaidLinkWithPlacement info None None NoMermaidGeometry mmd

let private createMermaidLinkForSlide (info: MermaidMarkdownInfo) (deck: Deck) (slide: ParsedSlide) placement (mmd: MermaidBlockData) : ParseOutput =
    createMermaidLinkWithPlacement info (Some (getMetadataForSlide deck slide.SlideNumber)) (Some slide) placement mmd

let replaceMermaidBlocksWithLinks (info: MermaidMarkdownInfo) (parsed: ParseOutput list) : ParseOutput list =
    parsed
    |> List.map (function
        | MermaidBlock mmd -> createMermaidLink info mmd
        | item -> item)

let private twoColumnMarkdown (col1: string list) (col2: string list) : string list =
    let colMark (s: string) =
        ":::" + if s = "" then "" else " " + s

    let column colContent =
        [ colMark "column" ] @ colContent @ [ colMark "" ]

    [ colMark "columns" ]
    @ column col1
    @ column col2
    @ [ colMark "" ]

let rec parseOutputToPandocMarkdown
        (vspaceMode: MarkdownMode)
        (paths: MermaidAssetPaths option)
        (mermaidInfo: MermaidMarkdownInfo option)
        (deck: Deck)
        (slide: ParsedSlide option)
        (placement: MermaidPlacement)
        (slideNumber: int)
        (item: ParseOutput)
    : string list =
    match item with
    | MDLine text ->
        match paths with
        | Some assetPaths -> [ PreprocessParsing.rewriteMarkdownImageReferences assetPaths text ]
        | None -> [ text ]
    | MDHeader _ -> []
    | MDSection _ -> []
    | MDRule -> [ "---" ]
    | VSpace (lineUnits, markerText) ->
        match vspaceMode with
        | ForPandoc -> [ ""; markerText; "" ]
        | ForCacheKey -> [ ""; $"@@{lineUnits}"; "" ]
    | MermaidBlock mmd ->
        match vspaceMode with
        | ForCacheKey ->
            // Cache-key mode: don't drive the SVG pipeline; emit the raw Mermaid source.
            // It's deterministic and doesn't change autosize-relevant text-placeholder geometry.
            [ ""; "```mermaid"; mmd.MermaidText; "```"; "" ]
        | ForPandoc ->
            match mermaidInfo with
            | Some info ->
                let rendered =
                    match slide with
                    | Some slideData -> createMermaidLinkForSlide info deck slideData placement mmd
                    | None -> createMermaidLink info mmd

                match rendered with
                | MDLine line -> [ line ]
                | _ -> raisePresentationBuildError (UnknownError "Mermaid link creation should produce a markdown image line.")
            | None ->
                raisePresentationBuildError (UnknownError $"Mermaid block on slide {slideNumber} requires Mermaid markdown creation info.")
    | CodeBlock (fenceSuffix, lines) ->
        match codeBlockPlaceholderText fenceSuffix lines with
        | Some placeholder -> [ placeholder ]
        | None -> [ "```" + fenceSuffix ] @ lines @ [ "```" ]
    | MetaData _ -> []

/// Adds a blank line between text and a table below it, and round a picture on its own line. Without
/// one, Pandoc makes the table ordinary text, and drops the picture or the text.
let private separateTablesAndPictures (items: ParseOutput list) : ParseOutput list =
    let isPictureAlone = function
        | MDLine line -> System.Text.RegularExpressions.Regex.IsMatch(line, @"^!\[[^\]]*\]\([^)]*\)(\{[^}]*\})?\s*$")
        | _ -> false

    let needsBlank before after =
        match before, after, contentLine before, contentLine after with
        | MDLine _, MDLine line, OtherLine, TableLine -> line.StartsWith "|"
        | MDLine _, MDLine _, (OtherLine | PictureLine), (OtherLine | PictureLine) -> isPictureAlone before || isPictureAlone after
        | _ -> false

    match items with
    | [] -> []
    | first :: _ ->
        first :: (List.pairwise items |> List.collect (fun (before, after) ->
            if needsBlank before after then [ MDLine ""; after ] else [ after ]))

let mainPlaceHolderContentToPandocMarkdown
        (vspaceMode: MarkdownMode)
        (paths: MermaidAssetPaths option)
        (mermaidInfo: MermaidMarkdownInfo option)
        (deck: Deck)
        (slide: ParsedSlide)
        (placement: MermaidPlacement)
        (content: MainPlaceHolderContent)
    : string list =
    let effectivePlacement =
        match content with
        | MermaidHolder _ -> placement
        | TextHolder _
        | OtherContent _ -> NoMermaidGeometry

    let items =
        match content with
        | TextHolder po
        | MermaidHolder po
        | OtherContent po -> po

    items
    |> separateTablesAndPictures
    |> List.collect (parseOutputToPandocMarkdown vspaceMode paths mermaidInfo deck (Some slide) effectivePlacement slide.SlideNumber)

let placeHolderLayoutToPandocMarkdown
        (vspaceMode: MarkdownMode)
        (paths: MermaidAssetPaths option)
        (mermaidInfo: MermaidMarkdownInfo option)
        (deck: Deck)
        (slide: ParsedSlide)
        (layout: PlaceHolderLayout)
    : string list =
    let isStacked = vspaceMode = ForPandoc && layoutNeedsStacking layout

    match layout with
    | TwoColumn (lhs, rhs) ->
        let lhsMD = mainPlaceHolderContentToPandocMarkdown vspaceMode paths mermaidInfo deck slide LeftColumnPlacement lhs
        let rhsMD = mainPlaceHolderContentToPandocMarkdown vspaceMode paths mermaidInfo deck slide RightColumnPlacement rhs
        if isStacked then
            twoColumnMarkdown (withColumnStart lhsMD) (withColumnStart rhsMD)
        else
            twoColumnMarkdown lhsMD rhsMD
    | OneColumn content ->
        let md = mainPlaceHolderContentToPandocMarkdown vspaceMode paths mermaidInfo deck slide OneColumnPlacement content
        // the second column is empty, and `PptxFlow` removes it
        if isStacked then twoColumnMarkdown (withColumnStart md) (withColumnStart []) else md
    | Section title ->
        [ $"# {title}" ]

let parsedSlideToPandocMarkdown (vspaceMode: MarkdownMode) (paths: MermaidAssetPaths option) (mermaidInfo: MermaidMarkdownInfo option) (deck: Deck) (slide: ParsedSlide) : string list =
    match slide.Layout with
    | Section s ->
        [ ""; $"{s}" ]
    | _ ->
        let titleText =
            slide.SlideTitle
            |> Option.defaultWith (fun () ->
                let message = $"Logical slide {slide.SlideNumber} is missing a slide title."
                raiseStandardErrorSameMessage MarkdownParsingError message)

        "" :: $"## {titleText}" :: placeHolderLayoutToPandocMarkdown vspaceMode paths mermaidInfo deck slide slide.Layout

let deckToPandocMarkdown (paths: MermaidAssetPaths option) (mermaidInfo: MermaidMarkdownInfo option) (deck: Deck) : string =
    let firstSlide =
        deck.FirstSlide
        |> List.collect (parseOutputToPandocMarkdown ForPandoc paths mermaidInfo deck None NoMermaidGeometry 0)

    let slides =
        deck.Slides
        |> List.collect (parsedSlideToPandocMarkdown ForPandoc paths mermaidInfo deck)

    firstSlide @ slides
    |> String.concat "\n"

let private cacheMermaidContentSvgs (info: MermaidMarkdownInfo) (deck: Deck) (slide: ParsedSlide) placement content =
    let effectivePlacement =
        match content with
        | MermaidHolder _ -> placement
        | TextHolder _
        | OtherContent _ -> NoMermaidGeometry

    let items =
        match content with
        | TextHolder po
        | MermaidHolder po
        | OtherContent po -> po

    let deckMeta = getMetadataForSlide deck slide.SlideNumber

    items
    |> List.iter (function
        | MermaidBlock mmd -> renderMermaidSvg info (Some deckMeta) (Some slide) effectivePlacement mmd |> ignore
        | _ ->())

let cacheDeckMermaidSvgs (info: MermaidMarkdownInfo) (deck: Deck) =
    deck.Slides
    |> List.iter (fun slide ->
        match slide.Layout with
        | Section _ -> ()
        | OneColumn content ->
            cacheMermaidContentSvgs info deck slide OneColumnPlacement content
        | TwoColumn (lhs, rhs) ->
            cacheMermaidContentSvgs info deck slide LeftColumnPlacement lhs
            cacheMermaidContentSvgs info deck slide RightColumnPlacement rhs)
