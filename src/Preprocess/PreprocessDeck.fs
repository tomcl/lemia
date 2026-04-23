module internal PreprocessDeck
open PreprocessParsing
open System
open BuildTypes
open ErrorHandling
open Utilities

let private mapSlideEntries (getEntries: ParseOutput list -> (int * 'a) list) (parsed: ParseOutput list) : Map<int, 'a> =
    parsed
    |> getEntries
    |> Map.ofList

type private SlideBlockItem =
    | BlockText of string
    | BlockOther

type private SlideBlockKind =
    | Eligible
    | Table
    | Ineligible

type private SlideUnit =
    | Block of SlideBlockKind
    | Marker of lineUnits: decimal * isDefault: bool

type private SlideBoundaryState =
    { ActiveDefault: decimal option
      PendingMarker: (decimal * bool) option
      PrevKind: SlideBlockKind option
      PrevEligibleIndex: int option
      EligibleCount: int
      Tweaks: ParagraphVSpace list }

let private isColumnMarkerLine (line: string) =
    let trimmed = line.Trim()
    trimmed = ":::" || startsWithIgnoreCase "::: " trimmed

let private tableSeparatorPattern =
    System.Text.RegularExpressions.Regex("^\|?(?:\s*:?-{3,}:?\s*\|)+\s*:?-{3,}:?\s*\|?$", System.Text.RegularExpressions.RegexOptions.Compiled)

let private isTableBlock (lines: string list) =
    let nonBlank = lines |> List.map _.Trim() |> List.filter ((<>) "")

    match nonBlank with
    | header :: separator :: _ when header.Contains "|" && tableSeparatorPattern.IsMatch separator -> true
    | _ -> false

let private classifySlideBlock (items: SlideBlockItem list) =
    match items with
    | [] -> Ineligible
    | _ when items |> List.exists (function | BlockOther -> true | _ -> false) -> Eligible
    | _ ->
        let lines =
            items
            |> List.choose (function | BlockText line -> Some line | BlockOther -> None)

        if lines |> List.forall isColumnMarkerLine then Ineligible
        elif isTableBlock lines then Table
        else Eligible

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

let private slideUnitsFromItems (items: ParseOutput list) =
    let flushBlock current acc =
        match current with
        | [] -> acc
        | _ -> Block(classifySlideBlock (List.rev current)) :: acc

    let rec loop current acc remaining =
        match remaining with
        | [] ->
            flushBlock current acc |> List.rev
        | VSpace(lineUnits, isDefault) :: rest ->
            loop [] (Marker(lineUnits, isDefault) :: flushBlock current acc) rest
        | MDLine line :: rest when String.IsNullOrWhiteSpace line ->
            loop [] (flushBlock current acc) rest
        | MDLine line :: rest ->
            loop (BlockText line :: current) acc rest
        | MermaidBlock _ :: rest ->
            loop (BlockOther :: current) acc rest
        | CodeBlock _ :: rest ->
            loop (BlockOther :: current) acc rest
        | MDRule :: rest ->
            loop [] (Block Ineligible :: flushBlock current acc) rest
        | MDHeader _ :: rest
        | MDSection _ :: rest
        | MetaData _ :: rest ->
            loop [] (flushBlock current acc) rest

    loop [] [] items

let private slideVSpaceFromItems (items: ParseOutput list) =
    let initialState =
        { ActiveDefault = None
          PendingMarker = None
          PrevKind = None
          PrevEligibleIndex = None
          EligibleCount = 0
          Tweaks = [] }

    let folder state unit =
        match unit with
        | Marker(lineUnits, isDefault) ->
            { state with PendingMarker = Some(lineUnits, isDefault) }
        | Block kind ->
            let nextEligibleCount =
                match kind with
                | Eligible -> state.EligibleCount + 1
                | _ -> state.EligibleCount

            let effectiveLineUnits =
                match state.PendingMarker with
                | Some(lineUnits, _) -> Some lineUnits
                | None -> state.ActiveDefault

            let tweaks =
                match state.PrevKind, state.PrevEligibleIndex, kind, state.PendingMarker, effectiveLineUnits with
                | prevKind, None, Eligible, Some(lineUnits, _), _ when prevKind <> Some Table ->
                    { BoundaryIndex = 0
                      Region = Sole
                      LineUnits = lineUnits }
                    :: state.Tweaks
                | Some Eligible, Some boundaryIndex, Eligible, _, Some lineUnits ->
                    { BoundaryIndex = boundaryIndex
                      Region = Sole
                      LineUnits = lineUnits }
                    :: state.Tweaks
                | _ -> state.Tweaks

            let activeDefault =
                match state.PendingMarker, state.PrevKind with
                | Some(lineUnits, true), Some _ -> Some lineUnits
                | _ -> state.ActiveDefault

            let prevEligibleIndex =
                match kind with
                | Eligible -> Some nextEligibleCount
                | _ -> None

            { ActiveDefault = activeDefault
              PendingMarker = None
              PrevKind = Some kind
              PrevEligibleIndex = prevEligibleIndex
              EligibleCount = nextEligibleCount
              Tweaks = tweaks }

    let finalState =
        items
        |> slideUnitsFromItems
        |> List.fold folder initialState

    List.rev finalState.Tweaks, finalState.ActiveDefault

let private slideVSpaceFromParsed (parsed: ParseOutput list) =
    slideItemsByNumber parsed
    |> List.choose (fun (slideNumber, items) ->
        let tweaks, defaultLineUnits = slideVSpaceFromItems items

        if tweaks.IsEmpty && defaultLineUnits.IsNone then None
        else Some(slideNumber, tweaks, defaultLineUnits))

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

    match nonBlankItems with
    | [ MermaidBlock _ ] -> MermaidHolder nonBlankItems
    | _ when nonBlankItems |> List.forall (function | MDLine _ -> true | _ -> false) -> TextHolder items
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

let private slideSpacingEntriesFromParsed (parsed: ParseOutput list) =
    slideVSpaceFromParsed parsed
    |> List.map (fun (slideNumber, tweaks, defaultLineUnits) ->
        slideNumber, (tweaks, defaultLineUnits))

let private buildSlide
    (slideMetaMap: Map<int, SlideMeta>)
    (slideSpacingMap: Map<int, ParagraphVSpace list * decimal option>)
    (slidePositionMap: Map<int, SlidePosition>)
    (slideNumber, items)
    : ParsedSlide =
    let paragraphVSpace, defaultParagraphVSpace =
        slideSpacingMap
        |> Map.tryFind slideNumber
        |> Option.defaultValue ([], None)

    { SlideNumber = slideNumber
      SlideMeta = slideMetaMap |> Map.tryFind slideNumber
      SlideTitle = tryGetSlideTitleFromItems items
      SlideInfo =
        { ParagraphVSpace = paragraphVSpace
          DefaultParagraphVSpace = defaultParagraphVSpace
          SlidePosition = slidePositionMap |> Map.tryFind slideNumber |> Option.defaultValue ResolvedOutputSlideData.emptyPosition }
      Layout = slideLayoutFromItems slideNumber items }

/// Builds the semantic `Deck` model from parsed markdown, YAML metadata, and derived preprocessing summaries.
let buildDeck (inputMdPath: string) (yaml: Map<string, string>) (parsed: ParseOutput list) (assetSummaries: (string * int) list) : Deck =
    let slideMetaMap =
        parsed
        |> mapSlideEntries slideMetadataEntriesFromParsed

    let slideSpacingMap =
        parsed
        |> mapSlideEntries slideSpacingEntriesFromParsed

    let slidePositionMap =
        parsed
        |> mapSlideEntries slidePositionsFromParsed

    let slides =
        parsed
        |> List.filter (function | MetaData _ -> false | _ -> true)
        |> slideItemsByNumber
        |> List.map (buildSlide slideMetaMap slideSpacingMap slidePositionMap)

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
      DeckInfo = DeckInfo.empty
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
