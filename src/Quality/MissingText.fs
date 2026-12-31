module MissingText

// Stops the build if something in the markdown is not on its slide. Pandoc drops content that
// does not fit its slide layouts, without a warning. Pandoc's own JSON says what it read from the
// markdown; this module checks that all the text, and as many pictures, reached the slide. It runs
// straight after Pandoc, when code blocks and `@@` spacing are still placeholder text on both sides.

open System
open System.IO
open System.Text.Json
open System.Text.RegularExpressions
open System.Xml.Linq
open AppTypes
open ErrorHandling
open PptxHelpers
open Utilities

/// What Pandoc read for one slide: the text of each paragraph, heading, table cell or code block,
/// and the number of pictures and tables.
type SlideContent =
    { Texts: string list
      Pictures: int
      Tables: int
      /// Pictures with a size in the markdown. The size has no effect.
      SizedPictures: int }

let private spacingMarker = Regex("^[0-9a-f]{32}$", RegexOptions.Compiled)

/// Spacing, quotes and dashes can differ between the markdown and the slide.
let private lettersAndDigits (text: string) = String.filter Char.IsLetterOrDigit text

let private nodeType (node: JsonElement) =
    if node.ValueKind = JsonValueKind.Object then
        match node.TryGetProperty "t" with
        | true, name when name.ValueKind = JsonValueKind.String -> Some(name.GetString())
        | _ -> None
    else None

let private children (node: JsonElement) =
    match node.ValueKind with
    | JsonValueKind.Array -> node.EnumerateArray() |> Seq.toList
    | JsonValueKind.Object -> node.EnumerateObject() |> Seq.map _.Value |> Seq.toList
    | _ -> []

let private content (node: JsonElement) = node.GetProperty "c"

let private isNotes (div: JsonElement) =
    (content div).[0].[1].EnumerateArray() |> Seq.exists (fun name -> name.GetString() = "notes")

/// Text of a paragraph. Math is left out: it is not ordinary text on the slide.
let rec private inlineText (node: JsonElement) : string =
    match nodeType node with
    | Some "Str" -> (content node).GetString()
    | Some "Code" -> (content node).[1].GetString()
    | Some "Space" | Some "SoftBreak" | Some "LineBreak" -> " "
    | Some "Math" | Some "Image" | Some "Note" | Some "RawInline" -> ""
    | _ -> children node |> List.map inlineText |> String.concat ""

/// The nodes of a type that should be on the slide.
let rec private nodesOfType (wanted: string) (node: JsonElement) : JsonElement list =
    match nodeType node with
    | Some name when name = wanted -> [ node ]
    | Some "Note" -> []
    | Some "Div" when isNotes node -> []
    | _ -> children node |> List.collect (nodesOfType wanted)

let private hasSize (image: JsonElement) =
    (content image).[0].[2].EnumerateArray()
    |> Seq.exists (fun attribute -> List.contains (attribute.[0].GetString()) [ "width"; "height" ])

let rec private blockTexts (node: JsonElement) : string list =
    match nodeType node with
    | Some "Para" | Some "Plain" | Some "Header" -> [ inlineText node ]
    | Some "CodeBlock" -> [ (content node).[1].GetString() ]
    | Some "RawBlock" -> []
    | Some "Div" when isNotes node -> []
    | _ -> children node |> List.collect blockTexts

/// Contents of each slide and section slide, in order, from `pandoc -t json`.
let slidesFromPandocJson (json: string) : SlideContent list =
    use doc = JsonDocument.Parse json
    let startsSlide block = nodeType block = Some "Header" && (content block).[0].GetInt32() <= 2

    (([]: JsonElement list list), doc.RootElement.GetProperty("blocks").EnumerateArray() |> Seq.toList)
    ||> List.fold (fun slides block ->
        match slides with
        | _ when startsSlide block -> [ block ] :: slides
        | slide :: rest -> (block :: slide) :: rest
        | [] -> [])
    |> List.rev
    |> List.map (fun blocks ->
        let blocks = List.rev blocks
        { Texts = blocks |> List.collect blockTexts |> List.filter (fun text -> not (spacingMarker.IsMatch(text.Trim())))
          Pictures = blocks |> List.collect (nodesOfType "Image") |> List.length
          Tables = blocks |> List.collect (nodesOfType "Table") |> List.length
          SizedPictures = blocks |> List.collect (nodesOfType "Image") |> List.filter hasSize |> List.length })

let private occurrences (part: string) (whole: string) =
    let rec count (from: int) found =
        match whole.IndexOf(part, from, StringComparison.Ordinal) with
        | -1 -> found
        | index -> count (index + part.Length) (found + 1)
    count 0 0

/// The texts that are on the slide fewer times than in the markdown.
let missingTexts (slideText: string) (texts: string list) : string list =
    let slideText = lettersAndDigits slideText
    texts
    |> List.groupBy lettersAndDigits
    |> List.filter (fun (letters, same) -> letters <> "" && occurrences letters slideText < same.Length)
    |> List.map (fun (_, same) -> same.Head.Trim())

let private problemsOnSlide (slidePath: string) (expected: SlideContent) =
    let slideDoc = XDocument.Load slidePath
    let slideText = slideDoc.Descendants(xname aNs "t") |> Seq.map _.Value |> String.concat ""
    let pictures = slideDoc.Descendants(xname pNs "pic") |> Seq.length
    let tables = slideDoc.Descendants(xname aNs "tbl") |> Seq.length

    [ for text in missingTexts slideText expected.Texts do
          let shown = if text.Length > 80 then text.Substring(0, 77) + "..." else text
          $"text \"{shown}\""
      if tables < expected.Tables then
          $"{expected.Tables - tables} of {expected.Tables} tables"
      if pictures < expected.Pictures then
          $"{expected.Pictures - pictures} of {expected.Pictures} pictures" ]

/// Raises a user error that names each slide with something missing, and what is missing.
let failIfContentIsMissing (lecturePath: string) (pandocJson: string) (state: PresentationPostProcessState) =
    let deck = state.SourceData.Deck

    let slides =
        slidesFromPandocJson pandocJson
        |> List.mapi (fun index slide -> DeckMetaData.pptSlideNumber (index + 1) deck.DeckMeta, slide)

    for slideNumber, slide in slides do
        if slide.SizedPictures > 0 then
            log true $"{lecturePath}: Slide {defaultArg slideNumber 0}: the width or height set for a picture has no effect."

    let problems =
        slides
        |> List.collect (fun (slideNumber, expected) ->
            match slideNumber with
            | Some slideNumber when File.Exists(getSlidePath state.UnzipDir slideNumber) ->
                problemsOnSlide (getSlidePath state.UnzipDir slideNumber) expected
                |> List.map (fun problem -> $"  Slide {slideNumber}: {problem}")
            | _ -> [])

    if not problems.IsEmpty then
        let message =
            [ $"{lecturePath}: part of the markdown is missing from its slide."
              yield! problems
              "  Put each picture and table on its own line, not in a sentence, a list or a ::: block." ]
            |> String.concat Environment.NewLine
        raiseStandardError DeckQualityError (Some message) "Presentation build failed because content is missing from slides."

    state
