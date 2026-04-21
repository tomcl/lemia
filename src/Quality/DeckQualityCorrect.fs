module DeckQualityCorrect

open System
open System.IO
open System.Globalization
open BuildTypes
open PptxFonts
open Utilities
open DefaultParameters
open TextPlaceholderMeasurement

let private autosizeTolerancePts = 0.05
let private wrapSafetyFraction = 0.02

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

let private findLargestFittingTextPts (minTextPts: float) (maxTextPts: float) (tolerancePts: float) (baseFontSizes: FontSizeSet) (placeholder: TextPlaceholderRef) (model: SlideTextModel) =
    let fitsAt textPts =
        let fontSizing =
            { FontSizes = baseFontSizes
              LineHeightMultiple = textPlaceholderDefaultLineSpacingMultiple
              ParagraphSpacingLines = textPlaceholderDefaultParagraphSpacingLines
              ExplicitSlideTextFont = false }

        measureTextPlaceholderAtFontSize fontSizing placeholder.Id (fontSizesAtTextPts baseFontSizes textPts) model
        |> fitsHeight

    if not (fitsAt minTextPts) then
        { Lower = minTextPts; Upper = minTextPts }
    elif fitsAt maxTextPts then
        { Lower = maxTextPts; Upper = maxTextPts }
    else
        binarySearchLastTrue tolerancePts minTextPts maxTextPts fitsAt

let private findLargestSameLineCountTextPts (fittingTextPts: float) (maxTextPts: float) (tolerancePts: float) (baseFontSizes: FontSizeSet) (placeholder: TextPlaceholderRef) (model: SlideTextModel) =
    let fontSizing =
        { FontSizes = baseFontSizes
          LineHeightMultiple = textPlaceholderDefaultLineSpacingMultiple
          ParagraphSpacingLines = textPlaceholderDefaultParagraphSpacingLines
          ExplicitSlideTextFont = false }

    let baselineLineCount =
        measureTextPlaceholderAtFontSize fontSizing placeholder.Id (fontSizesAtTextPts baseFontSizes fittingTextPts) model
        |> _.TotalLineCount

    let maxLineCount =
        measureTextPlaceholderAtFontSize fontSizing placeholder.Id (fontSizesAtTextPts baseFontSizes maxTextPts) model
        |> _.TotalLineCount

    if maxLineCount <= baselineLineCount || maxTextPts <= fittingTextPts then
        None
    else
        Some(binarySearchLastSameInt tolerancePts fittingTextPts maxTextPts (fun textPts ->
            measureTextPlaceholderAtFontSize fontSizing placeholder.Id (fontSizesAtTextPts baseFontSizes textPts) model
            |> _.TotalLineCount) baselineLineCount)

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

let private autosizeSinglePlaceholder (fontSizing: SlideFontSizing) (placeholder: TextPlaceholderRef) (model: SlideTextModel) =
    let originalMeasurement = measureTextPlaceholder fontSizing.LineHeightMultiple fontSizing.ParagraphSpacingLines placeholder.Id model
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

let applyFontSizingInSlide (deckMeta: DeckMetaData) (slideMdMap: Map<int, ResolvedOutputSlideData>) (slideNumber: int) (paths: SlidePaths) (logEnabled: bool) =
    let fontSizing =
        slideMdMap
        |> Map.tryFind slideNumber
        |> effectiveFontSizes deckMeta

    let model = readSlideTextModel paths

    let baseTextChanged =
        getTextPlaceholders model
        |> List.filter isAutosizeEligibleTextPlaceholder
        |> List.map _.Id
        |> fun placeholderIds ->
            placeholderIds
            |> List.fold (fun changed placeholderId -> applyFontSizesToPlaceholder placeholderId fontSizing model || changed) false

    let baseTableChanged = applyTableFontSizes model fontSizing.FontSizes
    let autosizeResult = autosizeSlideTextPlaceholders fontSizing model
    let changed = baseTextChanged || baseTableChanged || autosizeResult.Changed

    if changed then
        saveSlideTextModel paths model

    autosizeResult.PlaceholderResults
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


let private hasAnyFontSizing (deckMeta: DeckMetaData) (slideMdMap: Map<int, ResolvedOutputSlideData>) =
    deckMeta.GlobalTextFontSize > 0
    || deckMeta.GlobalTextSubListFontSize > 0
    || deckMeta.GlobalTableFontSize > 0
    || (slideMdMap
        |> Map.exists (fun _ slideData ->
            slideData.SlideMeta
            |> Option.exists (fun md -> md.TextFontSize.IsSome || md.TableFontSize.IsSome)))

/// Applies deck-level and per-slide font-size overrides to PPTX slide content.
/// This pass works on resolved output-slide compatibility metadata because it edits
/// the generated PPTX slides after logical-to-output slide mapping.
let private applyFontSizesInAllSlides (state: PresentationPostProcessState) =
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

/// Applies any enabled warning-level deck corrections and returns the updated state with emitted problems.
/// Font autosizing currently applies regardless of the AutoCorrectWarnings setting.
let applyWarningCorrections (state: PresentationPostProcessState) : PresentationPostProcessState * DeckProblem list =
    applyFontSizesInAllSlides state, []


