module AppHelpers

// Free-standing helpers that work across multiple AppTypes types. Single-type companion
// helpers (DeckMetaData.applyOverrides, SlideMeta.getMetaDebugging, etc.) live in their
// type-companion modules in AppTypes. This module is for the queries that span types or
// don't naturally belong to any one of them.

open AppTypes

let private defaultTreeWidthPct = 33

/// Width percentage for a tree, defaulting to 33% when the slide doesn't specify one.
let getWidthPct (ts: TreeSpec) =
    ts.WidthPct |> Option.defaultValue defaultTreeWidthPct

let private layoutHasUserSpacingMarker (layout: PlaceHolderLayout) =
    let contentHasMarker = function
        | TextHolder items
        | MermaidHolder items
        | OtherContent items ->
            items |> List.exists (function | VSpace _ -> true | _ -> false)

    match layout with
    | TwoColumn (lhs, rhs) -> contentHasMarker lhs || contentHasMarker rhs
    | OneColumn content -> contentHasMarker content
    | Section _ -> false

/// Map of logical slide number → resolved slide data, restricted to slides that actually
/// carry authored metadata or derived spacing markers. Slides with neither don't appear.
let deckResolvedOutputSlideDataMap (deck: Deck) : Map<int, ResolvedOutputSlideData> =
    deck.Slides
    |> List.choose (fun slide ->
        let resolvedSlideData =
            { SlideMeta = slide.SlideMeta
              SlideInfo = slide.SlideInfo
              Layout = slide.Layout }

        let hasAuthoredMeta = slide.SlideMeta |> Option.exists (not << SlideMeta.isEmpty)
        let hasDerivedInfo = layoutHasUserSpacingMarker slide.Layout

        if hasAuthoredMeta || hasDerivedInfo then Some(slide.SlideNumber, resolvedSlideData)
        else None)
    |> Map.ofList

let deckSlidePositionsMap (deck: Deck) : Map<int, SlidePosition> =
    deck.Slides
    |> List.map (fun slide -> slide.SlideNumber, slide.SlideInfo.SlidePosition)
    |> Map.ofList

/// Effective deck metadata for a single logical slide: starts with the deck-level resolved
/// metadata, then layers any per-slide overrides (font sizes, line height, etc.) on top.
let getMetadataForSlide (deck: Deck) (slideNumber: int) : DeckMetaData =
    let slideMetaOpt =
        deck.Slides
        |> List.tryFind (fun slide -> slide.SlideNumber = slideNumber)
        |> Option.bind _.SlideMeta

    DeckMetaData.applySlideOverrides slideMetaOpt deck.DeckMeta
