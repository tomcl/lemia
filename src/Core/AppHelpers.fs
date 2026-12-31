module AppHelpers

// Free-standing helpers that work across multiple AppTypes types. Single-type companion
// helpers (DeckMetaData.applyOverrides, SlideMeta.getMetaDebugging, etc.) live in their
// type-companion modules in AppTypes. This module is for the queries that span types or
// don't naturally belong to any one of them.

open AppTypes
open DefaultParameters

/// Width percentage for a tree, defaulting to 33% when the slide doesn't specify one.
let getWidthPct (ts: TreeSpec) =
    ts.WidthPct |> Option.defaultValue defaultTreeWidthPct

let private layoutExists (test: ParseOutput list -> bool) (layout: PlaceHolderLayout) =
    let contentPasses = function
        | TextHolder items
        | MermaidHolder items
        | OtherContent items -> test items

    match layout with
    | TwoColumn (lhs, rhs) -> contentPasses lhs || contentPasses rhs
    | OneColumn content -> contentPasses content
    | Section _ -> false

let private layoutHasUserSpacingMarker =
    layoutExists (List.exists (function | VSpace _ -> true | _ -> false))

type ContentLine =
    | BlankLine
    | TableLine
    | TableCaptionLine
    | PictureLine
    | OtherLine

/// The line of dashes under a table's header, which every kind of table has.
let private tableRule = System.Text.RegularExpressions.Regex(@"^\s*([|+]\s*)?:?[-=]+:?(\s*[|+]\s*:?[-=]*:?|\s+[-=]+)+\s*$")

let contentLine (item: ParseOutput) =
    match item with
    | VSpace _
    | MetaData _ -> BlankLine
    | MermaidBlock _ -> PictureLine
    | MDLine line when tableRule.IsMatch line -> TableLine
    | MDLine line ->
        let line = line.Trim()
        if line = "" || line.StartsWith "<!--" then BlankLine
        elif line.StartsWith "|" then TableLine
        elif line.StartsWith "![" then PictureLine
        elif line.StartsWith "Table:" || (line.StartsWith ":" && not (line.StartsWith ":::")) then TableCaptionLine
        else OtherLine
    | _ -> OtherLine

/// True if a column has a table or picture, and anything else. Pandoc drops whatever comes below a
/// table or picture. It turns text above one into a small caption, which can overlap the table, or
/// puts the text beside it. So these slides are built another way: see `PptxFlow`.
let layoutNeedsStacking (layout: PlaceHolderLayout) =
    layout
    |> layoutExists (fun items ->
        let lines = items |> List.map contentLine
        let blocks =
            // a table is one block, however many lines it has
            (([], BlankLine), lines)
            ||> List.fold (fun (blocks, previous) line ->
                match line with
                | BlankLine -> blocks, line
                | TableLine when previous = TableLine -> blocks, line
                | _ -> line :: blocks, line)
            |> fst
        blocks.Length > 1 && blocks |> List.exists (fun line -> line = TableLine || line = PictureLine))

/// Map of logical slide number → resolved slide data, restricted to slides that actually
/// carry authored metadata or derived spacing markers, or have stacked columns. Others don't appear.
let deckResolvedOutputSlideDataMap (deck: Deck) : Map<int, ResolvedOutputSlideData> =
    deck.Slides
    |> List.choose (fun slide ->
        let data =
            { SlideMeta = slide.SlideMeta
              SlideInfo = slide.SlideInfo
              Layout = slide.Layout }

        let hasAuthoredMeta = slide.SlideMeta |> Option.exists (not << SlideMeta.isEmpty)
        let hasDerivedInfo = layoutHasUserSpacingMarker slide.Layout || layoutNeedsStacking slide.Layout

        if hasAuthoredMeta || hasDerivedInfo then Some(slide.SlideNumber, data)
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
