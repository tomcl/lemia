module MarkdownCreation

open System
open System.IO
open System.Security.Cryptography
open SixLabors.ImageSharp
open SixLabors.ImageSharp.PixelFormats
open SixLabors.ImageSharp.Processing
open BuildTypes
open Utilities

let private approxMarkdownBlankLinePts = 18m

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

let private getHash256 (text: string) : string =
    use sha = SHA256.Create()
    let bytes = Text.Encoding.UTF8.GetBytes text
    let hash = sha.ComputeHash bytes
    hash |> Array.map (fun b -> b.ToString("x2")) |> String.concat ""

let private getPaddedName (inputPng: string) (pad: int) =
    inputPng.[.. inputPng.Length - 5] + $"_padded{pad}.png"

let private addPadding (inputPng: string) (pad: int) =
    let outputPng = getPaddedName inputPng pad
    let w, h = SlideImageRendering.getPngSize inputPng
    let padX = (w * pad) / 200
    let padY = (h * pad) / 200

    if File.Exists outputPng then
        outputPng
    else
        use src = Image.Load<Rgba32> inputPng
        use padded = new Image<Rgba32>(w + (2 * padX), h + (2 * padY), Color.White)

        padded.Mutate(fun ctx ->
            ctx.DrawImage(src, Point(padX, padY), 1.0f) |> ignore)

        padded.SaveAsPng outputPng
        outputPng

let addPNGToCacheIfNeeded (info: MermaidMarkdownInfo) (mermaidText: string) (pad: int) : string =
    ensureDir info.MermaidCacheDir

    let hash = getHash256 mermaidText
    let pngPath = Path.Combine(info.MermaidCacheDir, hash + ".png")

    if not (File.Exists pngPath) then
        let mmdPath = Path.Combine(info.MermaidCacheDir, hash + ".mmd")
        writeUtf8NoBom mmdPath mermaidText

        let args = $"-i \"{mmdPath}\" -o \"{pngPath}\" -e png -s 3"
        info.RunMermaid info.MermaidCmd args

        if not (File.Exists pngPath) then
            failwithf "Mermaid CLI did not generate expected PNG: %s" pngPath

        if File.Exists mmdPath then
            File.Delete mmdPath

    if pad <> 0 then addPadding pngPath pad else pngPath

let createMermaidLink (info: MermaidMarkdownInfo) (mmd: MermaidBlockData) : ParseOutput =
    let pngPath = addPNGToCacheIfNeeded info mmd.MermaidText (mmd.PaddingPxOpt |> Option.defaultValue 0)
    MDLine $"![]({toMarkdownAbsolutePath pngPath})"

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

let rec parseOutputToPandocMarkdown (paths: PreprocessParsing.MermaidAssetPaths option) (mermaidInfo: MermaidMarkdownInfo option) (deck: Deck) (slideNumber: int) (item: ParseOutput) : string list =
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
            match createMermaidLink info mmd with
            | MDLine line -> [ line ]
            | _ -> failwith "Mermaid link creation should produce a markdown image line."
        | None ->
            failwithf "Mermaid block on slide %d requires Mermaid markdown creation info." slideNumber
    | MetaData _ -> []

let mainPlaceHolderContentToPandocMarkdown (paths: PreprocessParsing.MermaidAssetPaths option) (mermaidInfo: MermaidMarkdownInfo option) (deck: Deck) (slideNumber: int) (content: MainPlaceHolderContent) : string list =
    match content with
    | TextHolder po
    | MermaidHolder po
    | OtherContent po ->
        po |> List.collect (parseOutputToPandocMarkdown paths mermaidInfo deck slideNumber)

let placeHolderLayoutToPandocMarkdown (paths: PreprocessParsing.MermaidAssetPaths option) (mermaidInfo: MermaidMarkdownInfo option) (deck: Deck) (slideNumber: int) (layout: PlaceHolderLayout) : string list =
    match layout with
    | TwoColumn (lhs, rhs) ->
        let lhsMD = mainPlaceHolderContentToPandocMarkdown paths mermaidInfo deck slideNumber lhs
        let rhsMD = mainPlaceHolderContentToPandocMarkdown paths mermaidInfo deck slideNumber rhs
        twoColumnMarkdown lhsMD rhsMD
    | OneColumn content ->
        mainPlaceHolderContentToPandocMarkdown paths mermaidInfo deck slideNumber content
    | Section title ->
        [ $"# {title}" ]

let parsedSlideToPandocMarkdown (paths: PreprocessParsing.MermaidAssetPaths option) (mermaidInfo: MermaidMarkdownInfo option) (deck: Deck) (slide: ParsedSlide) : string list =
    match slide.Layout with
    | Section s ->
        [ ""; $"{s}" ]
    | _ ->
        let titleText =
            slide.SlideTitle
            |> Option.defaultWith (fun () -> failwithf "Logical slide %d is missing a slide title." slide.SlideNumber)

        "" :: $"## {titleText}" :: placeHolderLayoutToPandocMarkdown paths mermaidInfo deck slide.SlideNumber slide.Layout

let deckToPandocMarkdown (paths: PreprocessParsing.MermaidAssetPaths option) (mermaidInfo: MermaidMarkdownInfo option) (deck: Deck) : string =
    let firstSlide =
        deck.FirstSlide
        |> List.collect (parseOutputToPandocMarkdown paths mermaidInfo deck 0)

    let slides =
        deck.Slides
        |> List.collect (parsedSlideToPandocMarkdown paths mermaidInfo deck)

    firstSlide @ slides
    |> String.concat "\n"
