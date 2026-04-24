module MarkdownCreation

open System
open System.IO
open AutosizeMermaid
open BuildTypes
open ErrorHandling
open OtherLanguageClassify
open PreprocessParsing
open Utilities

let private approxMarkdownBlankLinePts = 18m

let private codeBlockPlaceholderPrefix = "LEMIA_CODEBLOCK_"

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

let private deckFontSizeOpt (pts: int) =
    if pts > 0 then Some pts else None

let private effectiveMarkdownTextFontPts (slideNumber: int) (deck: Deck) =
    getMetadataForSlide deck slideNumber
    |> fun md -> md.GlobalTextFontSize
    |> deckFontSizeOpt
    |> Option.map decimal
    |> Option.defaultValue approxMarkdownBlankLinePts

let private vSpaceBlankLines (slideNumber: int) (deck: Deck) (lineUnits: decimal) =
    let textPts = effectiveMarkdownTextFontPts slideNumber deck

    lineUnits * approxMarkdownBlankLinePts / textPts
    |> float
    |> Math.Ceiling
    |> int
    |> max 1
    |> List.replicate <| ""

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
    | VSpace (lineUnits, _) ->
        vSpaceBlankLines slideNumber deck lineUnits
    | MermaidBlock mmd ->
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

let mainPlaceHolderContentToPandocMarkdown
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
    |> List.collect (parseOutputToPandocMarkdown paths mermaidInfo deck (Some slide) effectivePlacement slide.SlideNumber)

let placeHolderLayoutToPandocMarkdown
        (paths: MermaidAssetPaths option)
        (mermaidInfo: MermaidMarkdownInfo option)
        (deck: Deck)
        (slide: ParsedSlide)
        (layout: PlaceHolderLayout)
    : string list =
    match layout with
    | TwoColumn (lhs, rhs) ->
        let lhsMD = mainPlaceHolderContentToPandocMarkdown paths mermaidInfo deck slide LeftColumnPlacement lhs
        let rhsMD = mainPlaceHolderContentToPandocMarkdown paths mermaidInfo deck slide RightColumnPlacement rhs
        twoColumnMarkdown lhsMD rhsMD
    | OneColumn content ->
        mainPlaceHolderContentToPandocMarkdown paths mermaidInfo deck slide OneColumnPlacement content
    | Section title ->
        [ $"# {title}" ]

let parsedSlideToPandocMarkdown (paths: MermaidAssetPaths option) (mermaidInfo: MermaidMarkdownInfo option) (deck: Deck) (slide: ParsedSlide) : string list =
    match slide.Layout with
    | Section s ->
        [ ""; $"{s}" ]
    | _ ->
        let titleText =
            slide.SlideTitle
            |> Option.defaultWith (fun () ->
                let message = $"Logical slide {slide.SlideNumber} is missing a slide title."
                raiseStandardErrorSameMessage MarkdownParsingError message)

        "" :: $"## {titleText}" :: placeHolderLayoutToPandocMarkdown paths mermaidInfo deck slide slide.Layout

let deckToPandocMarkdown (paths: MermaidAssetPaths option) (mermaidInfo: MermaidMarkdownInfo option) (deck: Deck) : string =
    let firstSlide =
        deck.FirstSlide
        |> List.collect (parseOutputToPandocMarkdown paths mermaidInfo deck None NoMermaidGeometry 0)

    let slides =
        deck.Slides
        |> List.collect (parsedSlideToPandocMarkdown paths mermaidInfo deck)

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
