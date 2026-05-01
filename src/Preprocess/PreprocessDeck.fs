module internal PreprocessDeck

// Assembles a `Deck` from the `ParseOutput list` produced by `PreprocessParsing`: groups
// items by slide number, classifies layouts (`OneColumn`, `TwoColumn`, `Section`),
// resolves slide positions (section context, title text), and builds the
// `ResolvedSlideData` map. `module internal` — consumed by `Preprocess.fs` and the test
// project.

open PreprocessParsing
open System
open AppTypes
open ErrorHandling
open Utilities

let private mapSlideEntries (getEntries: ParseOutput list -> (int * 'a) list) (parsed: ParseOutput list) : Map<int, 'a> =
    parsed
    |> getEntries
    |> Map.ofList

/// Groups parsed markdown items by logical slide number, excluding pre-header content.
let slideItemsByNumber (parsed: ParseOutput list) =
    let folder (currentSlide, acc) item =
        match item with
        | MDHeader _ | MDSection _ ->
            let nextSlide = currentSlide + 1
            nextSlide, (nextSlide, item) :: acc
        | _ ->
            if currentSlide = 0 then
                currentSlide, acc
            else
                currentSlide, (currentSlide, item) :: acc

    ((0, []), parsed)
    ||> List.fold folder
    |> snd
    |> List.rev
    |> List.groupBy fst
    |> List.map (fun (slideNumber, items) -> slideNumber, items |> List.map snd)

let private headingTitleText (line: string) =
    line.Trim().TrimStart('#').Trim()

let private tryGetSlideTitleFromItems (items: ParseOutput list) =
    items
    |> List.tryPick (function | MDHeader line -> Some(headingTitleText line) | _ -> None)

let private removeInitialBlanks (items: ParseOutput list) =
    items
    |> List.skipWhile (function | MDLine s when String.IsNullOrWhiteSpace s -> true | _ -> false)

let private slidePositionsFromParsed (parsed: ParseOutput list) : (int * SlidePosition) list =
    let folder (currentSlide, sectionsBefore, acc) item =
        match item with
        | MDSection _ ->
            let nextSlide = currentSlide + 1
            let pos =
                { SectionslidesBefore = sectionsBefore
                  TitleText = None }

            nextSlide, sectionsBefore + 1, (nextSlide, pos) :: acc
        | MDHeader line ->
            let nextSlide = currentSlide + 1
            let pos =
                { SectionslidesBefore = sectionsBefore
                  TitleText = Some(headingTitleText line) }

            nextSlide, sectionsBefore, (nextSlide, pos) :: acc
        | _ ->
            currentSlide, sectionsBefore, acc

    ((0, 0, []), parsed)
    ||> List.fold folder
    |> fun (_, _, positions) -> List.rev positions

let private classifyPlaceHolderContent (items: ParseOutput list) : MainPlaceHolderContent =
    let nonBlankItems =
        items
        |> List.filter (function | MDLine line when String.IsNullOrWhiteSpace line -> false | _ -> true)

    let isTextLike = function
        | MDLine _
        | VSpace _ -> true
        | _ -> false

    match nonBlankItems with
    | [ MermaidBlock _ ] -> MermaidHolder nonBlankItems
    | _ when nonBlankItems |> List.forall isTextLike -> TextHolder items
    | _ -> OtherContent items

let private slideLayoutFromItems (slideNumber: int) (items: ParseOutput list) : PlaceHolderLayout =
    match removeInitialBlanks items with
    | MDSection title :: rest when removeInitialBlanks rest = [] ->
        Section title
    | MDSection line :: rest ->
        let message = $"Section slide {slideNumber}:{line} contains unexpected content {rest} below the section heading."
        raiseStandardErrorSameMessage MarkdownParsingError message
    | MDHeader hdr :: rest ->
        match splitBeforeBy (function | MDRule -> true | _ -> false) rest with
        | [ lhsItems; (_rule :: rhsItems) ] ->
            TwoColumn(classifyPlaceHolderContent lhsItems, classifyPlaceHolderContent rhsItems)
        | [ _bodyItems ] ->
            OneColumn(classifyPlaceHolderContent rest)
        | [] ->
            OneColumn(OtherContent [])
        | _chunks ->
            let message = $"Slide {slideNumber}{hdr} contains more than one horizontal rule, which is not supported."
            raiseStandardErrorSameMessage MarkdownParsingError message
    | _ ->
        let message = $"Expected logical slide {slideNumber} to start with a slide or section header."
        raiseStandardErrorSameMessage MarkdownParsingError message

let private slideMetadataEntriesFromParsed (parsed: ParseOutput list) =
    PreprocessMetadata.slideCommentMetadataFromParsed parsed
    |> List.choose (fun (slideNumber, slideMeta) ->
        if slideNumber > 0 then Some(slideNumber, slideMeta) else None)

let private validateBigPlaceholderMeta (slideNumber: int) (slideMetaOpt: SlideMeta option) (layout: PlaceHolderLayout) =
    match slideMetaOpt with
    | Some md when md.LhsBig || md.RhsBig ->
        match layout with
        | TwoColumn _ -> ()
        | _ ->
            let key = if md.LhsBig then "lhsbig" else "rhsbig"
            let message = $"Slide {slideNumber}: '{key}' metadata is only valid on two-column slides."
            raiseStandardErrorSameMessage MarkdownParsingError message
    | _ -> ()

let private buildSlide
    (slideMetaMap: Map<int, SlideMeta>)
    (slidePositionMap: Map<int, SlidePosition>)
    (slideNumber, items)
    : ParsedSlide =
    let layout = slideLayoutFromItems slideNumber items
    let slideMeta = slideMetaMap |> Map.tryFind slideNumber
    validateBigPlaceholderMeta slideNumber slideMeta layout
    { SlideNumber = slideNumber
      SlideMeta = slideMeta
      SlideTitle = tryGetSlideTitleFromItems items
      SlideInfo =
        { SlidePosition = slidePositionMap |> Map.tryFind slideNumber |> Option.defaultValue ResolvedOutputSlideData.emptyPosition }
      Layout = layout }

/// Builds the semantic `Deck` model from parsed markdown, YAML metadata, and derived preprocessing summaries.
let buildDeck
        (templateGeometry: TemplateLayoutGeometry option)
        (inputMdPath: string)
        (yaml: Map<string, string>)
        (parsed: ParseOutput list)
        (assetSummaries: (string * int) list)
    : Deck =
    let slideMetaMap =
        parsed
        |> mapSlideEntries slideMetadataEntriesFromParsed

    let slidePositionMap =
        parsed
        |> mapSlideEntries slidePositionsFromParsed

    let slides =
        parsed
        |> List.filter (function | MetaData _ -> false | _ -> true)
        |> slideItemsByNumber
        |> List.map (buildSlide slideMetaMap slidePositionMap)

    let hasTitleSlide = not (Map.isEmpty yaml)
    let deckMeta =
        DeckMetaData.applyOverrides (PreprocessMetadata.deckMetaOverridesFromYaml yaml) DefaultParameters.deckDefaults
        |> fun meta ->
            { meta with
                SourceMdPath = Some inputMdPath
                SlideNumberingStart = if hasTitleSlide then 2 else 1 }

    { Slides = slides
      HasTitleSlide = hasTitleSlide
      DeckMeta = deckMeta
      DeckInfo = { DeckInfo.empty with TemplateLayoutGeometry = templateGeometry }
      AssetSummaries = assetSummaries }

let private tryGetMarkdownText = function
    | MDLine line
    | MDHeader line
    | MDSection line -> Some line
    | _ -> None

/// Collects all markdown image targets preserved in parsed markdown content.
let getMarkdownImageReferences (parsed: ParseOutput list) =
    parsed
    |> List.collect (fun item ->
        item
        |> tryGetMarkdownText
        |> Option.map getImageReferenceTargets
        |> Option.defaultValue [])
