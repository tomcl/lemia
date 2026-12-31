module DeckQualityCorrect

// Auto-corrects slide content after PPTX generation: text-placeholder autosize
// (binary search for the largest font that fits with a wrap-safety margin), per-slide
// font-size adjustments from metadata (`fontadjust`, `fontadjustlhs/rhs`),
// table font sizing, and `@@` vertical-spacing GUID-marker → spacer-paragraph rewriting.
// Final post-processing pass before zip; uses `PptxFonts` for size logic and
// `TextPlaceholderMeasurement` to evaluate fits.

open System
open System.IO
open System.Globalization
open AppTypes
open ErrorHandling
open PptxFonts
open PptxHelpers
open PptxSlideModel
open Utilities
open DefaultParameters
open TextPlaceholderMeasurement

/// Determines precision of binary searches for fitting font sizes.
/// 0.25 pt is well below the smallest user-perceptible step at typical body-text sizes,
/// and saves ~2 search iterations × 2 searches per placeholder vs 0.05.
let private autosizeTolerancePts = 0.25

/// Quantises a length in points to 0.1 pt with stable rounding so the same
/// geometry hashes to the same key across rebuilds.
let private quantisePt (value: float) =
    Math.Round(value, 1, MidpointRounding.AwayFromZero)

let private formatPtForKey (value: float) =
    (quantisePt value).ToString("F1", CultureInfo.InvariantCulture)

let private formatTextPtsForKey (value: float) =
    Math.Round(value, 2, MidpointRounding.AwayFromZero).ToString("F2", CultureInfo.InvariantCulture)

/// Cache-key prefix common to all measurements within one slide-placeholder pair.
/// The full key adds `|tp=<textPts>` per individual measurement.
let private buildPlaceholderKeyPrefix
        (slideKeyPrefix: string)
        (placeholder: TextPlaceholderRef) =
    let idStr = string placeholder.Id
    sprintf "%s|ph=%s|sz=%sx%s" slideKeyPrefix idStr (formatPtForKey placeholder.Size.X) (formatPtForKey placeholder.Size.Y)

let private buildMeasureKey (placeholderKeyPrefix: string) (textPts: float) =
    sprintf "%s|tp=%s" placeholderKeyPrefix (formatTextPtsForKey textPts)

/// Distance below line wrapping "cliff" that a chosen autosize bound must respect.
/// This is intended to ensure that when autosizing selects a font size very close to the point at which text would wrap, 
/// it errs on the side of choosing a slightly smaller font size that provides a safety margin against wrapping, 
/// rather than risking selecting a font size that causes text to wrap when it is very close to the line count boundary.
/// The height measurement is approximate, this offers some protection against overflow.
let private wrapSafetyFraction = 0.02

/// Determines whether the content of a placeholder measurement fits within the available height, 
/// indicating that no autosizing correction is needed.
let fitsHeight (measurement: PlaceholderMeasurement) =
    measurement.ContentHeight <= measurement.AvailableHeight

/// Calculates the percentage by which the content height exceeds the available height in a placeholder measurement
let excessPct (measurement: PlaceholderMeasurement) =
    ((measurement.ContentHeight / measurement.AvailableHeight) - 1.0) * 100.0

/// Performs a binary search to find the largest value within the specified bounds for which the provided predicate returns true.
let binarySearchLastTrue tolerance lower upper predicate =
    let rec loop low high =
        if high - low <= tolerance then
            { Lower = low; Upper = high }
        else
            let mid = (low + high) / 2.0

            if predicate mid then
                loop mid high
            else
                loop low mid

    loop lower upper

/// Performs a binary search to find the largest value within the specified bounds for which 
/// the provided function returns the expected integer result,
let private binarySearchLastSameInt tolerance lower upper valueAt expected =
    let rec loop low high =
        if high - low <= tolerance then
            { Lower = low; Upper = high }
        else
            let mid = (low + high) / 2.0

            if valueAt mid = expected then
                loop mid high
            else
                loop low mid

    loop lower upper

/// Finds the largest font size (in points) that fits within the same line count as the baseline while also respecting a wrap safety margin,
/// ensuring that the chosen font size does not cause text to wrap when it is close to the line count boundary or "cliff".
let private findWrapSafeTextPts (minTextPts: float) (sameLineBoundsOpt: BinarySearchBounds option) =
    match sameLineBoundsOpt with
    | None ->
        None
    | Some sameLineBounds ->
        let wrapSafeTextPts = sameLineBounds.Upper * (1.0 - wrapSafetyFraction)
        Some(max minTextPts (min sameLineBounds.Lower wrapSafeTextPts))

let private chooseUniformAutosizeFontSize (results: PlaceholderFontSearchResult list) =
    match results with
    | [] -> None
    | _ ->
        results
        |> List.map _.ChosenFontSize
        |> List.minBy _.TextPts
        |> Some

let private placeholderFontAdjustments (slideMetaOpt: SlideMeta option) (eligiblePlaceholders: TextPlaceholderRef list) =
    let generalAdjustment = slideMetaOpt |> Option.bind _.FontAdjustPct |> Option.defaultValue 0
    let lhsAdjustment = slideMetaOpt |> Option.bind _.FontAdjustLHSPct |> Option.defaultValue 0
    let rhsAdjustment = slideMetaOpt |> Option.bind _.FontAdjustRHSPct |> Option.defaultValue 0

    match eligiblePlaceholders with
    | [] ->
        Map.empty
    | [ placeholder ] ->
        Map.ofList [ placeholder.Id, generalAdjustment + lhsAdjustment + rhsAdjustment ]
    | placeholders ->
        let lhsId = placeholders |> List.head |> _.Id
        let rhsId = placeholders |> List.last |> _.Id

        placeholders
        |> List.map (fun placeholder ->
            let sideAdjustment =
                (if placeholder.Id = lhsId then lhsAdjustment else 0)
                + (if placeholder.Id = rhsId then rhsAdjustment else 0)

            placeholder.Id, generalAdjustment + sideAdjustment)
        |> Map.ofList

let private adjustedFontSizes (adjustPct: int) (fontSizes: FontSizeSet) =
    let adjustedTextPts = max 0.1 (fontSizes.TextPts * (1.0 + float adjustPct / 100.0))
    fontSizesAtTextPts fontSizes adjustedTextPts

let private applyPlaceholderFontAdjustments (skipIds: Set<TextPlaceholderId>) (slideMetaOpt: SlideMeta option) (fontSizing: SlideFontSizing) (model: SlideTextModel) (autosizeResultOpt: SlideAutosizeResult option) =
    let eligiblePlaceholders =
        getOrderedAutosizeEligibleTextPlaceholders model
        |> List.filter (fun p -> not (Set.contains p.Id skipIds))
    let adjustmentByPlaceholder = placeholderFontAdjustments slideMetaOpt eligiblePlaceholders

    let changed =
        (false, eligiblePlaceholders)
        ||> List.fold (fun anyChanged placeholder ->
            let adjustPct = adjustmentByPlaceholder |> Map.tryFind placeholder.Id |> Option.defaultValue 0

            if adjustPct = 0 then
                anyChanged
            else
                let baseFontSizes =
                    match autosizeResultOpt with
                    | Some autosizeResult ->
                        autosizeResult.PlaceholderResults
                        |> List.tryFind (fun result -> result.Placeholder.Id = placeholder.Id)
                        |> Option.map _.ChosenFontSize
                        |> Option.defaultValue fontSizing.FontSizes
                    | None ->
                        fontSizing.FontSizes

                let placeholderFontSizing =
                    fontSizingWithFontSizes fontSizing (adjustedFontSizes adjustPct baseFontSizes)

                applyFontSizesToPlaceholder placeholder.Id placeholderFontSizing model || anyChanged)

    let adjustedResults =
        match autosizeResultOpt with
        | None -> []
        | Some autosizeResult ->
            autosizeResult.PlaceholderResults
            |> List.map (fun result ->
                let adjustPct = adjustmentByPlaceholder |> Map.tryFind result.Placeholder.Id |> Option.defaultValue 0

                if adjustPct = 0 then
                    result
                else
                    let chosenFontSize = adjustedFontSizes adjustPct result.ChosenFontSize
                    let finalMeasurement = measureTextPlaceholder (fontSizingWithFontSizes fontSizing chosenFontSize) result.Placeholder.Id model

                    { result with
                        ChosenFontSize = chosenFontSize
                        FinalMeasurement = finalMeasurement
                        Corrected = fitsHeight finalMeasurement })

    changed, adjustedResults

/// Represents the result of attempting to autosize text within a single placeholder, 
/// including details about the original and final measurements, chosen font size, and whether any corrections were made.
/// Memoised single-placeholder autosize. `cache` is the shared (read-only) build cache;
/// any new measurements computed here are accumulated in a local additions map and
/// returned to the caller, who merges them into the next-rebuild cache.
/// Returning `None` for `placeholderKeyPrefixOpt` disables caching entirely (escape hatch).
let private autosizeSinglePlaceholder
        (cache: MeasureCache)
        (placeholderKeyPrefixOpt: string option)
        (fontSizing: SlideFontSizing)
        (placeholder: TextPlaceholderRef)
        (model: SlideTextModel)
    : PlaceholderFontSearchResult * MeasureCache =

    let mutable additions: MeasureCache = Map.empty

    let measureAt textPts =
        let lookupKey = placeholderKeyPrefixOpt |> Option.map (fun p -> buildMeasureKey p textPts)

        let fromCache =
            lookupKey
            |> Option.bind (fun k ->
                match Map.tryFind k cache with
                | Some m -> Some m
                | None -> Map.tryFind k additions)

        match fromCache with
        | Some m -> m
        | None ->
            let fontSizes = fontSizesAtTextPts fontSizing.FontSizes textPts
            let m = measureTextPlaceholderAtFontSize fontSizing placeholder.Id fontSizes model
            lookupKey |> Option.iter (fun k -> additions <- Map.add k m additions)
            m

    let maxTextPts = fontSizing.FontSizes.TextPts
    let minTextPts = min textPlaceholderAutosizeDefaults.MinFontPts maxTextPts
    let originalMeasurement = measureAt maxTextPts

    if (fontSizing.ExplicitSlideTextFont && textPlaceholderAutosizeDefaults.AllowExplicitFontSizes) || fitsHeight originalMeasurement then
        { Placeholder = placeholder
          OriginalMeasurement = originalMeasurement
          LargestFittingBounds = { Lower = maxTextPts; Upper = maxTextPts }
          LargestSameLineCountBounds = None
          ChosenFontSize = fontSizing.FontSizes
          FinalMeasurement = originalMeasurement
          UsedExplicitUserFont = fontSizing.ExplicitSlideTextFont
          Corrected = false }, additions
    else
        let fitsAt textPts = measureAt textPts |> fitsHeight

        let fittingBounds =
            if not (fitsAt minTextPts) then
                { Lower = minTextPts; Upper = minTextPts }
            elif fitsAt maxTextPts then
                { Lower = maxTextPts; Upper = maxTextPts }
            else
                binarySearchLastTrue autosizeTolerancePts minTextPts maxTextPts fitsAt

        let fittingTextPts = fittingBounds.Lower
        let sameLineBounds =
            let baselineLineCount = (measureAt fittingTextPts).TotalLineCount
            let maxLineCount = (measureAt maxTextPts).TotalLineCount

            if maxLineCount <= baselineLineCount || maxTextPts <= fittingTextPts then
                None
            else
                Some(binarySearchLastSameInt autosizeTolerancePts fittingTextPts maxTextPts
                        (fun textPts -> (measureAt textPts).TotalLineCount) baselineLineCount)

        let wrapSafeTextPtsOpt = findWrapSafeTextPts minTextPts sameLineBounds
        let chosenTextPts = wrapSafeTextPtsOpt |> Option.map (min fittingTextPts) |> Option.defaultValue fittingTextPts
        let chosenFontSize = fontSizesAtTextPts fontSizing.FontSizes chosenTextPts
        let finalMeasurement = measureAt chosenTextPts

        { Placeholder = placeholder
          OriginalMeasurement = originalMeasurement
          LargestFittingBounds = fittingBounds
          LargestSameLineCountBounds = sameLineBounds
          ChosenFontSize = chosenFontSize
          FinalMeasurement = finalMeasurement
          UsedExplicitUserFont = false
          Corrected = fitsHeight finalMeasurement }, additions

/// Autosizes text within eligible placeholders on a slide according to the provided font sizing parameters,
/// returning details about the autosizing results and whether any changes were made to the slide model.
/// `slideKeyPrefixOpt = None` disables caching for this slide (escape hatch).
let private autosizeSlideTextPlaceholders
        (skipIds: Set<TextPlaceholderId>)
        (cache: MeasureCache)
        (slideKeyPrefixOpt: string option)
        (fontSizing: SlideFontSizing)
        (model: SlideTextModel)
    : SlideAutosizeResult * MeasureCache =
    let eligiblePlaceholders =
        getTextPlaceholders model
        |> List.filter isAutosizeEligibleTextPlaceholder
        |> List.filter (fun p -> not (Set.contains p.Id skipIds))

    let placeholderResults, additions =
        ((List.empty<PlaceholderFontSearchResult>, Map.empty<string, PlaceholderMeasurement>), eligiblePlaceholders)
        ||> List.fold (fun (results, additionsAcc) placeholder ->
            let placeholderKeyOpt = slideKeyPrefixOpt |> Option.map (fun s -> buildPlaceholderKeyPrefix s placeholder)
            let cacheView = mergeMeasureCaches cache additionsAcc
            let result, newAdditions = autosizeSinglePlaceholder cacheView placeholderKeyOpt fontSizing placeholder model
            results @ [ result ], mergeMeasureCaches additionsAcc newAdditions)

    let chosenUniformFontSize = chooseUniformAutosizeFontSize placeholderResults

    let finalResults, changed =
        match chosenUniformFontSize with
        | Some uniformFontSize when not fontSizing.ExplicitSlideTextFont && uniformFontSize.TextPts < fontSizing.FontSizes.TextPts - autosizeTolerancePts ->
            let changedText =
                let placeholderIds = eligiblePlaceholders |> List.map _.Id
                withPlaceholdersFontSize placeholderIds (fontSizingWithFontSizes fontSizing uniformFontSize) model |> ignore
                true

            let results =
                placeholderResults
                |> List.map (fun result ->
                    let finalMeasurement = measureTextPlaceholderAtFontSize fontSizing result.Placeholder.Id uniformFontSize model

                    { result with
                        ChosenFontSize = uniformFontSize
                        FinalMeasurement = finalMeasurement
                        Corrected = fitsHeight finalMeasurement })

            results, changedText
        | Some uniformFontSize ->
            let results =
                placeholderResults
                |> List.map (fun result ->
                    let finalMeasurement = measureTextPlaceholderAtFontSize fontSizing result.Placeholder.Id uniformFontSize model

                    { result with
                        ChosenFontSize = uniformFontSize
                        FinalMeasurement = finalMeasurement
                        Corrected = fitsHeight finalMeasurement })

            results, false
        | None ->
            [], false

    { EligiblePlaceholders = eligiblePlaceholders
      PlaceholderResults = finalResults
      ChosenUniformFontSize = chosenUniformFontSize
      Changed = changed }, additions

let private formatFontPts (fontPts: float) =
    fontPts.ToString("0.0", CultureInfo.InvariantCulture)

let private formatSignedPct (value: float) =
    sprintf "%+.1f%%" value

let private formatBoundsPts (bounds: BinarySearchBounds) =
    $"[{formatFontPts bounds.Lower}, {formatFontPts bounds.Upper}]pt"

let private formatBoundsPtsOpt (boundsOpt: BinarySearchBounds option) =
    match boundsOpt with
    | Some bounds -> formatBoundsPts bounds
    | None -> "n/a"

/// Applies deck-level and per-slide font-size overrides to content of a single PPTX slide.
/// Also runs the autosize binary search and writes back any chosen font sizes.
/// `slideKeyPrefixOpt` keys the measurement cache for this slide (None disables caching).
/// Returns `(changed, additions)` — `additions` are the new measurements computed during
/// this call, to be merged into the deck-level cache by the caller.
let applyFontSizingInSlide
        (cache: MeasureCache)
        (slideKeyPrefixOpt: string option)
        (deckMeta: DeckMetaData)
        (slideMdMap: Map<int, ResolvedOutputSlideData>)
        (slideNumber: int)
        (paths: SlidePaths)
        (logEnabled: bool)
    : bool * MeasureCache =
    let slideDataOpt = slideMdMap |> Map.tryFind slideNumber
    let slideMetaOpt = slideDataOpt |> Option.bind _.SlideMeta
    let fontSizing =
        slideDataOpt |> effectiveFontSizes deckMeta

    let model = readSlideTextModel paths

    // Caption sps (the small text strips above tables in two-column "comparison"
    // layouts) are styled with a separate font sizing record derived from the
    // deck/slide `captionfontsize` metadata, and are excluded from autosize and
    // per-side fontadjust.
    let captionPlaceholderIds : Set<TextPlaceholderId> =
        PptxLayout.getCaptionShapes model.SlideDoc model.InheritedTransformSources
        |> List.choose tryGetTextPlaceholderId
        |> Set.ofList

    let captionSizing = captionFontSizing fontSizing

    let baseTextChanged =
        let placeholderIds =
            getTextPlaceholders model
            |> List.filter isAutosizeEligibleTextPlaceholder
            |> List.map _.Id
        (false, placeholderIds)
        ||> List.fold (fun changed placeholderId ->
            let sizingForPlaceholder =
                if Set.contains placeholderId captionPlaceholderIds then captionSizing
                else fontSizing
            applyFontSizesToPlaceholder placeholderId sizingForPlaceholder model || changed)

    // Caption overflow fit: when a caption's text content exceeds the layout-supplied
    // caption Cy (the "fill the gap to the table top" default from `PptxLayout`), grow
    // *both* captions to the larger required height and push *both* tables down by the
    // same delta. Keeps caption tops and table tops aligned across columns. Captions are
    // not auto-sized — text uses the user's `captionfontsize` and we make the box fit it.
    let captionFitChanged =
        let pairs = PptxLayout.getCaptionAndBodyPairs model.SlideDoc model.InheritedTransformSources
        match pairs with
        | [] -> false
        | _ ->
            let overflowPtsByPair =
                pairs
                |> List.map (fun (sp, _, _, _) ->
                    match tryGetTextPlaceholderId sp with
                    | Some id ->
                        let m = measureTextPlaceholder captionSizing id model
                        max 0.0 (m.ContentHeight - m.AvailableHeight)
                    | None -> 0.0)

            let maxOverflowPts = overflowPtsByPair |> List.fold max 0.0
            if maxOverflowPts <= 0.0 then false
            else
                let extraEmu = int64 (System.Math.Round(maxOverflowPts * 12700.0))
                let mutable anyChanged = false
                for (sp, spBounds, gf, gfBounds) in pairs do
                    if setShapeVerticalBounds sp spBounds.Y (spBounds.Cy + extraEmu) then anyChanged <- true
                    if setShapeVerticalBounds gf (gfBounds.Y + extraEmu) gfBounds.Cy then anyChanged <- true
                anyChanged

    let baseTableChanged = applyTableFontSizes model fontSizing.FontSizes
    let autosizeResultOpt, additions =
        if deckMeta.AutosizeEnabled then
            let result, adds = autosizeSlideTextPlaceholders captionPlaceholderIds cache slideKeyPrefixOpt fontSizing model
            Some result, adds
        else
            None, Map.empty

    let adjustedChanged, adjustedResults = applyPlaceholderFontAdjustments captionPlaceholderIds slideMetaOpt fontSizing model autosizeResultOpt
    let autosizeChanged = autosizeResultOpt |> Option.exists _.Changed
    let changed = baseTextChanged || captionFitChanged || baseTableChanged || autosizeChanged || adjustedChanged

    if changed then
        saveSlideTextModel paths model

    adjustedResults
    |> List.filter (fun result -> not (fitsHeight result.OriginalMeasurement))
    |> List.iter (fun result ->
        let placeholderName = result.Placeholder.Name |> Option.defaultValue "content placeholder"
        let originalText = formatSignedPct (excessPct result.OriginalMeasurement)
        let finalText = formatSignedPct (excessPct result.FinalMeasurement)
        let finalSummary =
            if result.UsedExplicitUserFont then
                $"user fixed font={formatFontPts result.ChosenFontSize.TextPts}pt"
            else
                $"final={finalText} font={formatFontPts result.ChosenFontSize.TextPts}pt"

        log true $"Text overflow slide {slideNumber} {placeholderName}: original={originalText} {finalSummary}"

        if debugDefaults.AutosizeDiagnostics then
            log true $"Text overflow diagnostic slide {slideNumber} {placeholderName}: fit={formatBoundsPts result.LargestFittingBounds} cliff={formatBoundsPtsOpt result.LargestSameLineCountBounds} originalLines={result.OriginalMeasurement.TotalLineCount} finalLines={result.FinalMeasurement.TotalLineCount} chosen={formatFontPts result.ChosenFontSize.TextPts}pt")

    if changed then
        log logEnabled $"Applied font sizing on slide {slideNumber}"

    changed, additions

/// A stacked column may be this much too high. There is room for it above the footer.
let private maxStackOverflow = 0.03

/// Sizes the text and positions the shapes of a slide with stacked columns. Returns the
/// problem if a column does not fit.
let private applyStackedFontSizingInSlide (deckMeta: DeckMetaData) (data: ResolvedOutputSlideData) (slideNumber: int) (paths: SlidePaths) =
    let fontSizing = effectiveFontSizes deckMeta (Some data)
    let model = readSlideTextModel paths

    getTextPlaceholders model
    |> List.filter isAutosizeEligibleTextPlaceholder
    |> List.iter (fun placeholder -> applyFontSizesToPlaceholder placeholder.Id fontSizing model |> ignore)
    applyTableFontSizes model fontSizing.FontSizes |> ignore

    let canShrinkText = deckMeta.AutosizeEnabled && not fontSizing.ExplicitSlideTextFont
    let result = PptxFlow.stackColumns canShrinkText data fontSizing paths model
    saveSlideTextModel paths model

    let overflow = result.Fullness - 1.0

    if overflow > maxStackOverflow then
        let reason = if canShrinkText then "the smallest text size" else "the text size set for it"
        Some $"  Slide {slideNumber}: a column is {formatSignedPct (overflow * 100.0)} too high at {reason}, {formatFontPts result.TextPts}pt."
    else
        if result.TextPts < fontSizing.FontSizes.TextPts then
            log true $"Text overflow slide {slideNumber}: font={formatFontPts result.TextPts}pt so that the column fits"
        None

let private failIfColumnsOverflow (problems: string list) =
    if not problems.IsEmpty then
        let message =
            [ "A slide with text and a table or picture is too full."
              yield! problems
              "  Reduce content on the slide, or split it into two slides." ]
            |> String.concat System.Environment.NewLine
        ErrorHandling.raiseStandardError ErrorHandling.DeckQualityError (Some message) "Presentation build failed due to slide content overflow."

/// Checks whether deck-level or slide-level font sizing is configured.
let private hasAnyFontSizing (deckMeta: DeckMetaData) (slideMdMap: Map<int, ResolvedOutputSlideData>) =
    deckMeta.GlobalTextFontSize > 0
    || deckMeta.GlobalCodeFontSize > 0
    || deckMeta.GlobalTextSubListFontSize > 0
    || deckMeta.GlobalTableFontSize > 0
    || (slideMdMap
        |> Map.exists (fun _ slideData ->
            slideData.SlideMeta
            |> Option.exists (fun md -> md.TextFontSize.IsSome || md.CodeFontSize.IsSome || md.TableFontSize.IsSome)))

/// Stable string capturing all per-deck inputs that affect text-placeholder layout.
/// `string` on records gives a deterministic, parameterised representation.
let private deckCacheString (deckMeta: DeckMetaData) =
    sprintf "tFS=%d|cFS=%d|sFS=%d|tabFS=%d|lh=%s|ps=%s|bs=%s|asEn=%b"
        deckMeta.GlobalTextFontSize
        deckMeta.GlobalCodeFontSize
        deckMeta.GlobalTextSubListFontSize
        deckMeta.GlobalTableFontSize
        (deckMeta.GlobalTextLineHeight.ToString("F4", CultureInfo.InvariantCulture))
        (deckMeta.GlobalTextParagraphSpacing.ToString("F4", CultureInfo.InvariantCulture))
        (deckMeta.GlobalTextBulletSpacingFraction.ToString("F4", CultureInfo.InvariantCulture))
        deckMeta.AutosizeEnabled

/// Builds a `Map<outputSlideNumber, slideKeyPrefix>` from the parsed deck.
/// The prefix encodes deckMeta + per-slide source markdown (cache-key form, with
/// deterministic VSpace + Mermaid serialisation) + slide metadata. Entries missing
/// from the map signal "don't cache this slide" — the autosize layer handles that.
let private buildSlideKeyPrefixes (state: PresentationPostProcessState) : Map<int, string> =
    let deck = state.SourceData.Deck
    let deckStr = deckCacheString deck.DeckMeta

    deck.Slides
    |> List.choose (fun slide ->
        match DeckMetaData.pptSlideNumber slide.SlideNumber deck.DeckMeta with
        | None -> None
        | Some outputNumber ->
            let slideMd =
                MarkdownCreation.parsedSlideToPandocMarkdown
                    MarkdownCreation.ForCacheKey
                    None
                    None
                    deck
                    slide
                |> String.concat "\n"
            let slideMetaStr =
                slide.SlideMeta
                |> Option.map SlideMeta.getMetaDebugging
                |> Option.defaultValue "(no slide meta)"
            let prefix = sprintf "deck=[%s]|slide=[%s]|md=[%s]" deckStr slideMetaStr slideMd
            Some(outputNumber, prefix))
    |> Map.ofList

/// Applies deck-level and per-slide font-size overrides to PPTX slide content.
/// Threads a `MeasureCache` through every slide's autosize call so unchanged slides
/// hit on subsequent rebuilds (notably under watch mode). Returns the state plus the
/// cache extended with all newly-computed measurements.
let applyFontSizesInAllSlides (cache: MeasureCache) (state: PresentationPostProcessState) : PresentationPostProcessState * MeasureCache =
    let deckMeta = state.SourceData.Deck.DeckMeta

    let slideMdMap =
        state.SourceData.ResolvedSlideData
        |> Map.ofList

    if not (hasAnyFontSizing deckMeta slideMdMap) then
        state, cache
    else
        let slideKeyPrefixes = buildSlideKeyPrefixes state

        // Per-slide work is independent: each slide reads/writes its own XML file,
        // shares only the immutable input `cache`, and produces its own additions
        // map. Run them in parallel, then merge — additions from different slides
        // can collide on a key only if their content is identical, in which case
        // measurement is deterministic and the duplicate computation is harmless.
        let perSlideResults =
            slideFilesByNumber state.UnzipDir
            |> Array.Parallel.map (fun (slideNumber, slidePath) ->
                let slidePaths =
                    { RootDir = state.UnzipDir
                      SlidePath = slidePath }

                match Map.tryFind slideNumber slideMdMap with
                | Some data when AppHelpers.layoutNeedsStacking data.Layout ->
                    Map.empty, applyStackedFontSizingInSlide deckMeta data slideNumber slidePaths
                | _ ->
                    let slideKeyOpt = Map.tryFind slideNumber slideKeyPrefixes
                    let _changed, slideAdditions =
                        applyFontSizingInSlide cache slideKeyOpt deckMeta slideMdMap slideNumber slidePaths state.Log
                    slideAdditions, None)

        perSlideResults |> Array.toList |> List.choose snd |> failIfColumnsOverflow

        let additions =
            (Map.empty, Array.map fst perSlideResults) ||> Array.fold mergeMeasureCaches

        state, mergeMeasureCaches cache additions

let private userSpacingMarkersFromLayout (layout: PlaceHolderLayout) =
    let fromContent = function
        | TextHolder items
        | MermaidHolder items
        | OtherContent items ->
            items |> List.choose (function | VSpace(units, marker) -> Some(marker, units) | _ -> None)

    match layout with
    | TwoColumn (lhs, rhs) -> fromContent lhs @ fromContent rhs
    | OneColumn content -> fromContent content
    | Section _ -> []

/// Replaces user vertical-spacing GUID markers (emitted by the markdown preprocessor for `@@`
/// lines) with synthetic spacer paragraphs of the requested LineUnits height. Runs once per
/// slide as a structural normalization, before measurement and autosize see the slide.
let replaceUserSpacingMarkersInAllSlides (state: PresentationPostProcessState) =
    let deckMeta = state.SourceData.Deck.DeckMeta

    let slideMdMap =
        state.SourceData.ResolvedSlideData
        |> Map.ofList

    slideFilesByNumber state.UnzipDir
    |> Array.iter (fun (slideNumber, slidePath) ->
        match slideMdMap |> Map.tryFind slideNumber with
        | None -> ()
        | Some slideData ->
            let markers = userSpacingMarkersFromLayout slideData.Layout

            if not (List.isEmpty markers) then
                let slidePaths = { RootDir = state.UnzipDir; SlidePath = slidePath }
                let model = readSlideTextModel slidePaths
                let textPts = (effectiveFontSizes deckMeta (Some slideData)).FontSizes.TextPts

                if replaceUserSpacingMarkersInSlide markers textPts model then
                    saveSlideTextModel slidePaths model)

    state

let private guidMarkerRegex = System.Text.RegularExpressions.Regex("^[0-9a-f]{32}$", System.Text.RegularExpressions.RegexOptions.Compiled)

/// Sanity check after marker replacement: any `<a:t>` whose value matches the 32-hex GUID
/// shape would mean a `@@` marker survived into the final XML, which corrupts the slide.
let assertNoUnreplacedUserSpacingMarkers (state: PresentationPostProcessState) =
    slideFilesByNumber state.UnzipDir
    |> Array.iter (fun (_, slidePath) ->
        let doc = System.Xml.Linq.XDocument.Load slidePath

        let leaks =
            doc.Descendants(xname aNs "t")
            |> Seq.map _.Value
            |> Seq.filter guidMarkerRegex.IsMatch
            |> Seq.toList

        match leaks with
        | [] -> ()
        | _ ->
            let slideName = Path.GetFileNameWithoutExtension slidePath
            let leakSummary = leaks |> List.distinct |> String.concat ", "
            let message = $"Unreplaced user vertical-spacing markers in {slideName}: {leakSummary}"
            raisePresentationBuildError (UnknownError message))

    state




