module DeckQualityCorrect

open System
open System.IO
open System.Globalization
open BuildTypes
open ErrorHandling
open PptxFonts
open PptxHelpers
open Utilities
open DefaultParameters
open TextPlaceholderMeasurement

/// Determines precision of binary searches for firring font sizes.
let private autosizeTolerancePts = 0.05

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
let private findWrapSafeTextPts (minTextPts: float) (tolerancePts: float) (baseFontSizes: FontSizeSet) (placeholder: TextPlaceholderRef) (model: SlideTextModel) (sameLineBoundsOpt: BinarySearchBounds option) =
    match sameLineBoundsOpt with
    | None ->
        None
    | Some sameLineBounds ->
        let wrapSafeTextPts = sameLineBounds.Upper * (1.0 - wrapSafetyFraction)
        Some(max minTextPts (min sameLineBounds.Lower wrapSafeTextPts))

let private chooseUniformAutosizeFontSize (results: PlaceholderFontSearchResult list) =
    results
    |> List.map _.ChosenFontSize
    |> function
        | [] -> None
        | fontSizes :: rest ->
            rest
            |> List.fold (fun chosen candidate -> if candidate.TextPts < chosen.TextPts then candidate else chosen) fontSizes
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

let private applyPlaceholderFontAdjustments (slideMetaOpt: SlideMeta option) (fontSizing: SlideFontSizing) (model: SlideTextModel) (autosizeResultOpt: SlideAutosizeResult option) =
    let eligiblePlaceholders = getOrderedAutosizeEligibleTextPlaceholders model
    let adjustmentByPlaceholder = placeholderFontAdjustments slideMetaOpt eligiblePlaceholders

    let changed =
        eligiblePlaceholders
        |> List.fold (fun anyChanged placeholder ->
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
                    { fontSizing with FontSizes = adjustedFontSizes adjustPct baseFontSizes }

                applyFontSizesToPlaceholder placeholder.Id placeholderFontSizing model || anyChanged) false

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
                    let finalMeasurement = measureTextPlaceholder { fontSizing with FontSizes = chosenFontSize } result.Placeholder.Id model

                    { result with
                        ChosenFontSize = chosenFontSize
                        FinalMeasurement = finalMeasurement
                        Corrected = fitsHeight finalMeasurement })

    changed, adjustedResults

/// Represents the result of attempting to autosize text within a single placeholder, 
/// including details about the original and final measurements, chosen font size, and whether any corrections were made.
let private autosizeSinglePlaceholder (fontSizing: SlideFontSizing) (placeholder: TextPlaceholderRef) (model: SlideTextModel) =
    let originalMeasurement = measureTextPlaceholder fontSizing placeholder.Id model
    let maxTextPts = fontSizing.FontSizes.TextPts
    let minTextPts = min textPlaceholderAutosizeMinFontPts maxTextPts

    if (fontSizing.ExplicitSlideTextFont && allowExplicitFontSizes) || fitsHeight originalMeasurement then
        { Placeholder = placeholder
          OriginalMeasurement = originalMeasurement
          LargestFittingBounds = { Lower = maxTextPts; Upper = maxTextPts }
          LargestSameLineCountBounds = None
          ChosenFontSize = fontSizing.FontSizes
          FinalMeasurement = originalMeasurement
          UsedExplicitUserFont = fontSizing.ExplicitSlideTextFont
          Corrected = false }
    else
        let fittingBounds =
            let fitsAt textPts =
                measureTextPlaceholderAtFontSize fontSizing placeholder.Id (fontSizesAtTextPts fontSizing.FontSizes textPts) model
                |> fitsHeight

            if not (fitsAt minTextPts) then
                { Lower = minTextPts; Upper = minTextPts }
            elif fitsAt maxTextPts then
                { Lower = maxTextPts; Upper = maxTextPts }
            else
                binarySearchLastTrue autosizeTolerancePts minTextPts maxTextPts fitsAt

        let fittingTextPts = fittingBounds.Lower
        let sameLineBounds =
            let baselineLineCount =
                measureTextPlaceholderAtFontSize fontSizing placeholder.Id (fontSizesAtTextPts fontSizing.FontSizes fittingTextPts) model
                |> _.TotalLineCount

            let maxLineCount =
                measureTextPlaceholderAtFontSize fontSizing placeholder.Id (fontSizesAtTextPts fontSizing.FontSizes maxTextPts) model
                |> _.TotalLineCount

            if maxLineCount <= baselineLineCount || maxTextPts <= fittingTextPts then
                None
            else
                Some(binarySearchLastSameInt autosizeTolerancePts fittingTextPts maxTextPts (fun textPts ->
                    measureTextPlaceholderAtFontSize fontSizing placeholder.Id (fontSizesAtTextPts fontSizing.FontSizes textPts) model
                    |> _.TotalLineCount) baselineLineCount)

        let wrapSafeTextPtsOpt = findWrapSafeTextPts minTextPts autosizeTolerancePts fontSizing.FontSizes placeholder model sameLineBounds
        let chosenTextPts = wrapSafeTextPtsOpt |> Option.map (min fittingTextPts) |> Option.defaultValue fittingTextPts
        let chosenFontSize = fontSizesAtTextPts fontSizing.FontSizes chosenTextPts
        let finalMeasurement = measureTextPlaceholderAtFontSize fontSizing placeholder.Id chosenFontSize model

        { Placeholder = placeholder
          OriginalMeasurement = originalMeasurement
          LargestFittingBounds = fittingBounds
          LargestSameLineCountBounds = sameLineBounds
          ChosenFontSize = chosenFontSize
          FinalMeasurement = finalMeasurement
          UsedExplicitUserFont = false
          Corrected = fitsHeight finalMeasurement }

/// Autosizes text within eligible placeholders on a slide according to the provided font sizing parameters, 
/// returning details about the autosizing results and whether any changes were made to the slide model.
let private autosizeSlideTextPlaceholders (fontSizing: SlideFontSizing) (model: SlideTextModel) =
    let eligiblePlaceholders =
        getTextPlaceholders model
        |> List.filter isAutosizeEligibleTextPlaceholder

    let placeholderResults =
        eligiblePlaceholders
        |> List.map (fun placeholder -> autosizeSinglePlaceholder fontSizing placeholder model)

    let chosenUniformFontSize = chooseUniformAutosizeFontSize placeholderResults

    let finalResults, changed =
        match chosenUniformFontSize with
        | Some uniformFontSize when not fontSizing.ExplicitSlideTextFont && uniformFontSize.TextPts < fontSizing.FontSizes.TextPts - autosizeTolerancePts ->
            let changedText =
                let placeholderIds = eligiblePlaceholders |> List.map _.Id
                withPlaceholdersFontSize placeholderIds { fontSizing with FontSizes = uniformFontSize } model |> ignore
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
      Changed = changed }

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
/// This includes both applying explicit font sizes specified by the user and autosizing text to fit within 
/// placeholders when possible and necessary.
let applyFontSizingInSlide (deckMeta: DeckMetaData) (slideMdMap: Map<int, ResolvedOutputSlideData>) (slideNumber: int) (paths: SlidePaths) (logEnabled: bool) =
    let slideDataOpt = slideMdMap |> Map.tryFind slideNumber
    let slideMetaOpt = slideDataOpt |> Option.bind _.SlideMeta
    let fontSizing =
        slideDataOpt |> effectiveFontSizes deckMeta

    let model = readSlideTextModel paths

    let baseTextChanged =
        getTextPlaceholders model
        |> List.filter isAutosizeEligibleTextPlaceholder
        |> List.map _.Id
        |> fun placeholderIds ->
            placeholderIds
            |> List.fold (fun changed placeholderId -> applyFontSizesToPlaceholder placeholderId fontSizing model || changed) false

    let baseTableChanged = applyTableFontSizes model fontSizing.FontSizes
    let autosizeResultOpt =
        if deckMeta.AutosizeEnabled then
            Some(autosizeSlideTextPlaceholders fontSizing model)
        else
            None

    let adjustedChanged, adjustedResults = applyPlaceholderFontAdjustments slideMetaOpt fontSizing model autosizeResultOpt
    let autosizeChanged = autosizeResultOpt |> Option.exists _.Changed
    let changed = baseTextChanged || baseTableChanged || autosizeChanged || adjustedChanged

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

        if textPlaceholderAutosizeDebug then
            log true $"Text overflow diagnostic slide {slideNumber} {placeholderName}: fit={formatBoundsPts result.LargestFittingBounds} cliff={formatBoundsPtsOpt result.LargestSameLineCountBounds} originalLines={result.OriginalMeasurement.TotalLineCount} finalLines={result.FinalMeasurement.TotalLineCount} chosen={formatFontPts result.ChosenFontSize.TextPts}pt")

    if changed then
        log logEnabled $"Applied font sizing on slide {slideNumber}"

    changed

/// Checks if there are any font sizing overrides specified at the deck level or in any slide metadata,
/// in fact there is always a deck-level override - so this function is irrelevant. It therefore
/// always returns true and should be removed.
let private hasAnyFontSizing (deckMeta: DeckMetaData) (slideMdMap: Map<int, ResolvedOutputSlideData>) =
    deckMeta.GlobalTextFontSize > 0
    || deckMeta.GlobalTextSubListFontSize > 0
    || deckMeta.GlobalTableFontSize > 0
    || (slideMdMap
        |> Map.exists (fun _ slideData ->
            slideData.SlideMeta
            |> Option.exists (fun md -> md.TextFontSize.IsSome || md.TableFontSize.IsSome)))

/// Applies deck-level and per-slide font-size overrides to PPTX slide content.
/// This includes both applying explicit font sizes specified by the user and autosizing text to fit within
/// placeholders when possible and necessary.
let applyFontSizesInAllSlides (state: PresentationPostProcessState) =
    let deckMeta = state.SourceData.Deck.DeckMeta

    let slideMdMap =
        state.SourceData.ResolvedSlideData
        |> Map.ofList

    if not (hasAnyFontSizing deckMeta slideMdMap) then
        state
    else
        let slidesDir = Path.Combine(state.UnzipDir, "ppt", "slides")

        if Directory.Exists slidesDir then
            Directory.GetFiles(slidesDir, "slide*.xml", SearchOption.TopDirectoryOnly)
            |> Array.choose (fun path ->
                let name = Path.GetFileNameWithoutExtension path

                if startsWithIgnoreCase "slide" name then
                    match Int32.TryParse(name.Substring("slide".Length)) with
                    | true, number -> Some(number, path)
                    | _ -> None
                else
                    None)
            |> Array.sortBy fst
            |> Array.iter (fun (slideNumber, slidePath) ->
                let slidePaths =
                    { RootDir = state.UnzipDir
                      SlidePath = slidePath }

                applyFontSizingInSlide deckMeta slideMdMap slideNumber slidePaths state.Log
                |> ignore)

        state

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

    let slidesDir = Path.Combine(state.UnzipDir, "ppt", "slides")

    if Directory.Exists slidesDir then
        Directory.GetFiles(slidesDir, "slide*.xml", SearchOption.TopDirectoryOnly)
        |> Array.choose (fun path ->
            let name = Path.GetFileNameWithoutExtension path

            if startsWithIgnoreCase "slide" name then
                match Int32.TryParse(name.Substring("slide".Length)) with
                | true, number -> Some(number, path)
                | _ -> None
            else
                None)
        |> Array.sortBy fst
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
    let slidesDir = Path.Combine(state.UnzipDir, "ppt", "slides")

    if Directory.Exists slidesDir then
        Directory.GetFiles(slidesDir, "slide*.xml", SearchOption.TopDirectoryOnly)
        |> Array.iter (fun slidePath ->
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




