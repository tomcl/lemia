module DeckQualityHelpers

open System
open BuildTypes
open System.IO
open BuildTypes
open SlideAssetsShared
open Utilities

/// Creates a hard-error deck problem describing unexpected extra output slide generation.
let extraSlideProblem (lecturePath: string option) (logicalSlideNumber: int option) (message: string) : DeckProblem =
    { Location =
        { LecturePath = lecturePath
          LogicalSlideNumber = logicalSlideNumber
          ProblemOutputSlideNumber = None
          Placeholder = None }
      Problem = QError(ExtraSlideGenerated, message) }

/// Formats the available problem location components onto one display line.
let private formatLocation (loc: DeckProblemLocation) =
    [
        match loc.LecturePath with
        | Some path -> yield $"Lecture: {path}"
        | None -> ()
        match loc.LogicalSlideNumber with
        | Some slide -> yield $"Logical slide: {slide}"
        | None -> ()
        match loc.ProblemOutputSlideNumber with
        | Some slide -> yield $"Output slide: {slide}"
        | None -> ()
        match loc.Placeholder with
        | Some placeholder -> yield $"Placeholder: {placeholder}"
        | None -> ()
    ]
    |> String.concat ", "

/// Formats one deck problem into a user-facing message including any location details.
let formatProblem (problem: DeckProblem) =
    let prefix =
        match formatLocation problem.Location with
        | "" -> ""
        | text -> text + Environment.NewLine

    match problem.Problem with
    | QError(_, message) -> prefix + message
    | QWarning(excess, status, message) ->
        prefix + $"{message} (excess={excess:F2}, status={status})"

/// Formats multiple deck problems separated by blank lines.
let formatProblems (problems: DeckProblem list) =
    problems
    |> List.map formatProblem
    |> String.concat (Environment.NewLine + Environment.NewLine)

/// Writes one formatted deck problem to stderr.
let printProblem (problem: DeckProblem) =
    eprintfn "%s" (formatProblem problem)

/// Writes a list of formatted deck problems to stderr.
let printProblems (problems: DeckProblem list) =
    problems |> List.iter printProblem

/// Raises when any deck problem in the list is an error.
let failIfAnyErrors (problems: DeckProblem list) =
    if problems |> List.exists (fun p -> match p.Problem with | QError _ -> true | _ -> false) then
        failwith (formatProblems problems)


/// Normalizes slide title text to the comparison form used for logical/output slide matching.
let private normalizeTitleText (text: string) =
    text
        .Replace("\u2018", "'")
        .Replace("\u2019", "'")
        .Replace("\u201C", "\"")
        .Replace("\u201D", "\"")
        .Replace("\u2013", "-")
        .Replace("\u2014", "-")
        .Replace("\u2026", "...")
        .Replace("\u00A0", " ")
        .Split([| ' '; '\t'; '\r'; '\n' |], StringSplitOptions.RemoveEmptyEntries)
    |> String.concat " "

/// Extracts the normalized title placeholder text from one unzipped slide XML file.
let private tryGetOutputSlideTitleText (slidePath: string) =
    let slideDoc = System.Xml.Linq.XDocument.Load slidePath
    let titleTypes = set [ "title"; "ctrTitle"; "subTitle" ]

    PptxHelpers.slideShapeElements (set [ "sp" ]) slideDoc
    |> Seq.tryPick (fun shape ->
        match PptxHelpers.tryGetPlaceholderInfo shape with
        | Some ph when ph.Type |> Option.exists titleTypes.Contains ->
            let text =
                shape.Descendants(PptxHelpers.xname PptxHelpers.aNs "t")
                |> Seq.map _.Value
                |> String.concat " "
                |> normalizeTitleText

            if String.IsNullOrWhiteSpace text then None else Some text
        | _ ->
            None)

/// Reads output slide numbers and normalized titles from an unzipped PPTX directory.
let getOutputSlides (unzipDir: string) =
    let slidesDir = Path.Combine(unzipDir, "ppt", "slides")

    if Directory.Exists slidesDir then
        Directory.GetFiles(slidesDir, "slide*.xml", SearchOption.TopDirectoryOnly)
        |> Array.choose (fun path ->
            let name = Path.GetFileNameWithoutExtension path

            if startsWithIgnoreCase "slide" name then
                let suffix = name.Substring("slide".Length)

                match Int32.TryParse suffix with
                | true, slideNumber when slideNumber > 0 ->
                    Some
                        { OutputSlideNumber = slideNumber
                          OSITitleText = tryGetOutputSlideTitleText path }
                | _ ->
                    None
            else
                None)
        |> Array.sortBy _.OutputSlideNumber
        |> Array.toList
    else
        []

/// Splits off the leading untitled logical slides, which represent section/title slides.
let rec private takeLeadingUntitledLogicalSlides acc (remaining: (int * SlidePosition) list) =
    match remaining with
    | (_, (pos: SlidePosition)) as slide :: rest when pos.TitleText.IsNone ->
        takeLeadingUntitledLogicalSlides (slide :: acc) rest
    | _ ->
        List.rev acc, remaining

/// Finds the next output slide whose normalized title matches the expected logical title.
let private tryFindMatchingTitledOutputSlide (expectedTitle: string) (slides: OutputSlideInfo list) =
    let expectedTitle = normalizeTitleText expectedTitle

    let rec loop skipped remaining =
        match remaining with
        | [] ->
            None
        | slide :: rest ->
            match slide.OSITitleText with
            | Some title when normalizeTitleText title = expectedTitle ->
                Some(List.rev skipped, slide, rest)
            | _ ->
                loop (slide :: skipped) rest

    loop [] slides

/// Trims initial output slides so leading logical section slides line up with the first titled logical slide.
let trimInitialOutputSlidesForLogicalDeck (logicalSlides: (int * SlidePosition) list) (outputSlides: OutputSlideInfo list) =
    let leadingSectionSlides, restLogical = takeLeadingUntitledLogicalSlides [] logicalSlides
    let sectionCount = leadingSectionSlides.Length

    match restLogical with
    | [] ->
        if outputSlides.Length <= sectionCount then
            Ok outputSlides
        else
            outputSlides |> List.skip (outputSlides.Length - sectionCount) |> Ok
    | (_, pos) :: _ ->
        match pos.TitleText with
        | None ->
            Error(None, "Expected titled logical slide after leading section slides.")
        | Some nextTitle ->
            match tryFindMatchingTitledOutputSlide nextTitle outputSlides with
            | None ->
                Ok outputSlides
            | Some(skipped, matched, restOutput) ->
                if skipped.Length < sectionCount then
                    Error(None, sprintf "Could not map %d section slide(s) before titled slide '%s'." sectionCount nextTitle)
                else
                    let keptSkipped =
                        skipped
                        |> List.skip (skipped.Length - sectionCount)

                    Ok(keptSkipped @ (matched :: restOutput))

/// Resolves each logical slide number to the matching output slide number, failing on overflow-style mismatches.
let resolveLogicalSlidesToOutputSlides (slidePositions: (int * SlidePosition) list) (outputSlides: OutputSlideInfo list) : Result<(int * int) list, int option * string> =
    let extraOutputSlidesMessage (logicalSlide: int option) (remainingOutput: OutputSlideInfo list) =
        let extraCount = remainingOutput.Length
        let detail =
            remainingOutput
            |> List.choose _.OSITitleText
            |> List.truncate 3
            |> function
                | [] -> ""
                | titles -> sprintf " Extra output titles: %s." (titles |> List.map (sprintf "'%s'") |> String.concat ", ")

        let fix = " Reduce content on this slide, lower textfontsize, or split it into two slides."

        match logicalSlide with
        | Some slide ->
            Some slide, sprintf "Unexpected extra output slide(s) remained after logical slide %d (%d extra). This usually means the slide overflowed into a new output slide.%s%s" slide extraCount detail fix
        | None ->
            None, sprintf "Unexpected extra output slide(s) remained after logical deck mapping (%d extra). This usually means slide content overflowed into a new output slide.%s%s" extraCount detail fix

    let rec loop sectionsBefore lastLogicalSlide (remainingLogical: (int * SlidePosition) list) (remainingOutput: OutputSlideInfo list) acc =
        match remainingLogical with
        | [] ->
            match remainingOutput with
            | [] ->
                Ok(List.rev acc)
            | extras ->
                Error(extraOutputSlidesMessage lastLogicalSlide extras)
        | (_, (pos: SlidePosition)) :: _ when pos.TitleText.IsNone ->
            let sectionSlides, restLogical = takeLeadingUntitledLogicalSlides [] remainingLogical
            let sectionCount = sectionSlides.Length
            let lastSectionLogicalSlide = sectionSlides |> List.last |> fst

            let chosenSlidesAndNextOutput =
                match restLogical with
                | [] ->
                    if remainingOutput.Length < sectionCount then
                        Error(None, sprintf "Could not map %d section slide(s) at end of deck." sectionCount)
                    elif remainingOutput.Length > sectionCount then
                        Error(extraOutputSlidesMessage (Some lastSectionLogicalSlide) remainingOutput)
                    elif remainingOutput |> List.exists (fun slide -> slide.OSITitleText.IsSome) then
                        Error(Some lastSectionLogicalSlide, sprintf "Expected %d trailing untitled section slide(s) at end of deck." sectionCount)
                    else
                        Ok(remainingOutput, [])
                | (_, nextPos) :: _ ->
                    match nextPos.TitleText with
                    | None ->
                        Error(None, "Expected titled slide after section slides.")
                    | Some nextTitle ->
                        match tryFindMatchingTitledOutputSlide nextTitle remainingOutput with
                        | None ->
                            Error(None, sprintf "Could not find output slide with title '%s'." nextTitle)
                        | Some(skipped, matched, restOutput) ->
                            if skipped.Length < sectionCount then
                                Error(None, sprintf "Could not map %d section slide(s) before titled slide '%s'." sectionCount nextTitle)
                            else
                                Ok(skipped |> List.skip (skipped.Length - sectionCount), matched :: restOutput)

            match chosenSlidesAndNextOutput with
            | Error err -> Error err
            | Ok(chosenSlides, nextOutput) ->
                let mappedSectionsOrError =
                    ((Ok []), List.zip sectionSlides chosenSlides)
                    ||> List.fold (fun accResult ((logicalSlide, pos), outputSlide) ->
                        match accResult with
                        | Error err -> Error err
                        | Ok mappedSections ->
                            let index = mappedSections.Length
                            let outputPosition: SlidePosition =
                                { SectionslidesBefore = sectionsBefore + index
                                  TitleText = outputSlide.OSITitleText }

                            if outputPosition.SectionslidesBefore <> pos.SectionslidesBefore then
                                Error(None, sprintf "Section slide mapping mismatch for logical slide %d." logicalSlide)
                            else
                                Ok((logicalSlide, outputSlide.OutputSlideNumber) :: mappedSections))

                match mappedSectionsOrError with
                | Error err -> Error err
                | Ok mappedSections ->
                    loop (sectionsBefore + sectionCount) (Some lastSectionLogicalSlide) restLogical nextOutput (List.rev mappedSections @ acc)
        | (logicalSlide, (pos: SlidePosition)) :: restLogical ->
            match pos.TitleText with
            | None ->
                Error(Some logicalSlide, sprintf "Expected titled logical slide %d." logicalSlide)
            | Some title ->
                match tryFindMatchingTitledOutputSlide title remainingOutput with
                | None ->
                    Error(Some logicalSlide, sprintf "Could not find output slide for logical slide %d with title '%s'." logicalSlide title)
                | Some(skipped, matched, restOutput) ->
                    if skipped |> List.exists (fun slide -> slide.OSITitleText.IsSome) then
                        Error(Some logicalSlide, sprintf "Unexpected titled output slide encountered before logical slide %d titled '%s'." logicalSlide title)
                    else
                        let outputPosition: SlidePosition =
                            { SectionslidesBefore = sectionsBefore
                              TitleText = matched.OSITitleText }

                        let expectedTitle = pos.TitleText |> Option.map normalizeTitleText
                        let actualTitle = outputPosition.TitleText |> Option.map normalizeTitleText

                        if outputPosition.SectionslidesBefore <> pos.SectionslidesBefore || actualTitle <> expectedTitle then
                            Error(Some logicalSlide, sprintf "Titled slide mapping mismatch for logical slide %d. Expected title '%s'." logicalSlide title)
                        else
                            loop sectionsBefore (Some logicalSlide) restLogical restOutput ((logicalSlide, matched.OutputSlideNumber) :: acc)

    loop 0 None slidePositions outputSlides []
