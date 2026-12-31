module TreePictures

// Chooses tree pictures for slides that do not name one, and writes the choice into the
// markdown as `treepic=<name>`. After that the slide keeps its picture, whichever decks are
// built and whatever pictures are added. Run by the command `lemia pictures`, not by a build.

open System
open System.IO
open System.Security.Cryptography
open System.Text
open System.Text.RegularExpressions
open AppTypes
open ErrorHandling
open PreprocessParsing
open SlideImageRendering
open Utilities

/// A slide with a tree picture. LineIndex is its metadata line in the file, from 0.
type TreeLine =
    { LineIndex: int
      Tree: TreeSpec }

/// A picture used for a slide, whether it was there already or has just been chosen.
type PictureUse =
    { Lecture: string
      LineNumber: int
      Picture: string
      IsNew: bool }

let private pictureName (path: string) = Path.GetFileNameWithoutExtension path

/// The words in a metadata line, as the parser separates them.
let private treeWordPattern = Regex(@"(?<=^|[\s,=]|%%|<!--)tree(?=$|[\s,]|-->)", RegexOptions.IgnoreCase)

/// Finds the metadata lines that have `tree`, ignoring anything in a fenced block.
let findTreeLines (lines: string list) : TreeLine list =
    let treeOf (trimmed: string) =
        match trimmed with
        | StartsWith "<!--!" _ -> None
        | StartsWith "<!--" (EndsWith "-->" text)
        | StartsWith "%%" text -> (PreprocessMetadata.parseMetaLine text).Tree
        | _ -> None

    ((false, []), List.indexed lines)
    ||> List.fold (fun (inFence, found) (lineIndex, line) ->
        match inFence, line.Trim() with
        | true, trimmed -> trimmed <> "```", found
        | false, StartsWith "```" _ -> true, found
        | false, trimmed ->
            match treeOf trimmed with
            | Some tree -> false, { LineIndex = lineIndex; Tree = tree } :: found
            | None -> false, found)
    |> snd
    |> List.rev

/// An order that is always the same but unrelated to the file names, because pictures with
/// neighbouring names were often taken together and look alike.
let private shuffleKey (name: string) =
    MD5.HashData(Encoding.UTF8.GetBytes(name.ToLowerInvariant())) |> Convert.ToHexString

let private countOf (name: string) (names: string list) =
    names |> List.filter (equalsIgnoreCase name) |> List.length

/// Chooses a picture for each slide that has none: the one used least in the same lecture and,
/// of those, the one used least in all the lectures.
let choosePictures (pictureFiles: string array) (lectures: (string * string list) list) : PictureUse list =
    let names = pictureFiles |> Array.map pictureName |> Array.toList

    let existingPicture (lecture: string) (treeLine: TreeLine) =
        match treeLine.Tree with
        | { Picture = Some name } when countOf name names = 0 ->
            let message = $"{lecture}, line {treeLine.LineIndex + 1}: there is no portrait picture called '{name}'. Correct `treepic={name}`, or remove it to have a picture chosen."
            raisePresentationBuildError (MetadataError (message, message))
        | { Picture = Some name } -> names |> List.tryFind (equalsIgnoreCase name)
        | { Index = Some index } -> Some names[index % names.Length]
        | _ -> None

    let slides =
        lectures
        |> List.collect (fun (lecture, lines) ->
            findTreeLines lines
            |> List.map (fun treeLine -> lecture, treeLine, existingPicture lecture treeLine))

    let pictureUse lecture (treeLine: TreeLine) picture isNew =
        { Lecture = lecture
          LineNumber = treeLine.LineIndex + 1
          Picture = picture
          IsNew = isNew }

    let existing =
        slides
        |> List.choose (fun (lecture, treeLine, picture) ->
            picture |> Option.map (fun name -> pictureUse lecture treeLine name false))

    (existing, slides)
    ||> List.fold (fun uses (lecture, treeLine, picture) ->
        match picture with
        | Some _ -> uses
        | None ->
            let used = uses |> List.map _.Picture
            let usedHere = uses |> List.filter (fun u -> u.Lecture = lecture) |> List.map _.Picture
            let choice = names |> List.minBy (fun name -> countOf name usedHere, countOf name used, shuffleKey name)
            pictureUse lecture treeLine choice true :: uses)
    |> List.sortBy (fun u -> List.findIndex (fst >> (=) u.Lecture) lectures, u.LineNumber)

/// Adds `treepic=<name>` after `tree`, leaving the rest of the line as it is.
let addPictureToLine (name: string) (line: string) =
    treeWordPattern.Replace(line, (fun (m: Match) -> $"{m.Value} treepic={name}"), 1)

/// Chooses pictures for the given markdown files and saves the choices in them.
/// A file that needs no pictures is not written to.
let assignPictures (pictureDir: string) (mdPaths: string list) : PictureUse list =
    let pictureFiles = PictureProcessing.getPortraitFilesInDir pictureDir

    pictureFiles
    |> Array.map pictureName
    |> Array.tryFind (fun name -> Regex.IsMatch(name, @"[\s,=]"))
    |> Option.iter (fun name ->
        let message = $"The picture '{name}' in {pictureDir} has a space, comma or = in its name, so `treepic` cannot name it. Rename it."
        raisePresentationBuildError (MetadataError (message, message)))

    // splitting on \n alone leaves any \r in place, so that line endings do not change
    let lectures = mdPaths |> List.map (fun path -> path, (File.ReadAllText path).Split('\n') |> Array.toList)
    let uses = choosePictures pictureFiles lectures

    for path, lines in lectures do
        let added =
            uses
            |> List.filter (fun u -> u.IsNew && u.Lecture = path)
            |> List.map (fun u -> u.LineNumber, u.Picture)
            |> Map.ofList

        if not added.IsEmpty then
            let hasBom = File.ReadAllBytes path |> Array.truncate 3 = [| 0xEFuy; 0xBBuy; 0xBFuy |]

            let text =
                lines
                |> List.mapi (fun i line ->
                    match added.TryFind(i + 1) with
                    | Some name -> addPictureToLine name line
                    | None -> line)
                |> String.concat "\n"

            File.WriteAllText(path, text, UTF8Encoding hasBom)

    uses

/// What to tell the user: each new choice, then any pictures used more than once.
let report (pictureDir: string) (uses: PictureUse list) : string list =
    let where (u: PictureUse) = $"{Path.GetFileName u.Lecture} line {u.LineNumber}"
    let pictureCount = (PictureProcessing.getPortraitFilesInDir pictureDir).Length
    let landscapeCount =
        (Directory.GetFiles(pictureDir, "*.jpg").Length + Directory.GetFiles(pictureDir, "*.jpeg").Length) - pictureCount

    let repeatsInOneLecture =
        uses
        |> List.groupBy (fun u -> u.Lecture, u.Picture)
        |> List.filter (fun (_, group) -> group.Length > 1)

    [ for u in uses do
          if u.IsNew then $"{where u}: treepic={u.Picture}"

      for (_, picture), group in repeatsInOneLecture do
          let places = group |> List.map where |> String.concat ", "
          $"{picture} is used more than once in a lecture: {places}"

      let repeats = uses.Length - (uses |> List.distinctBy _.Picture).Length

      if repeats > 0 then
          $"{uses.Length} slides share {pictureCount} pictures. {max 0 (uses.Length - pictureCount)} more would be needed for no repeats."

      if landscapeCount > 0 then
          $"{landscapeCount} pictures in {pictureDir} are not used, because they are wider than they are tall." ]
