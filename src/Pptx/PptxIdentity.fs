module PptxIdentity

// Last pass over the slides before zipping. Makes each slide and shape identifiable after the
// deck has been saved in PowerPoint: stamps every slide with tags (a key made from its title,
// and `nopublish`), which PowerPoint keeps when a slide is moved or edited, and makes shape ids
// unique. Also removes the build machine's file paths, which Pandoc uses as picture descriptions.

open System
open System.IO
open System.Text.RegularExpressions
open System.Xml.Linq
open AppTypes
open PptxHelpers
open Utilities

/// PowerPoint tag names are upper case. They can be read with `Slide.Tags` in PowerPoint.
let keyTag = "LEMIA_KEY"
let noPublishTag = "LEMIA_NOPUBLISH"

/// `## What is an ALU?` gives `what-is-an-alu`; a second slide with that title gives `what-is-an-alu-2`.
/// Untitled slides are called `untitled`.
let slideKeys (titles: string option list) : string list =
    let slug (title: string option) =
        let words = Regex.Replace((defaultArg title "").ToLowerInvariant(), @"[^\p{L}\p{N}]+", "-").Trim '-'
        if words = "" then "untitled" else words

    let rec firstUnused used baseKey n =
        let key = if n = 1 then baseKey else $"{baseKey}-{n}"
        if Set.contains key used then firstUnused used baseKey (n + 1) else key

    (([], Set.empty), titles)
    ||> List.fold (fun (keys, used) title ->
        let key = firstUnused used (slug title) 1
        key :: keys, Set.add key used)
    |> fst
    |> List.rev

/// Output slides to withhold. An untitled slide is content that Pandoc moved off the slide before
/// it, so it is withheld with that slide.
let withheldSlides (marked: Set<int>) (slides: OutputSlideInfo list) : Set<int> =
    ((Set.empty, false), slides)
    ||> List.fold (fun (withheld, previous) slide ->
        let current = marked.Contains slide.OutputSlideNumber || (previous && slide.OSITitleText.IsNone)
        (if current then Set.add slide.OutputSlideNumber withheld else withheld), current)
    |> fst

/// Gives a new id to every shape whose id is 0 or already used on the slide. The first user keeps it.
let makeShapeIdsUnique (slideDoc: XDocument) =
    let idOf (el: XElement) = tryGetInt64Attr "id" el |> Option.defaultValue 0L
    let shapes = slideDoc.Descendants(xname pNs "cNvPr") |> Seq.toList
    let firstFree = 1L + (0L :: List.map idOf shapes |> List.max)

    ((Set.singleton 0L, firstFree), shapes)
    ||> List.fold (fun (used, free) shape ->
        let id = idOf shape
        if used.Contains id then
            shape.SetAttributeValue(XName.Get "id", free)
            used, free + 1L
        else
            Set.add id used, free)
    |> ignore

let private removeFilePathDescriptions (slideDoc: XDocument) =
    slideDoc.Descendants(xname pNs "cNvPr")
    |> Seq.choose (fun shape -> shape.Attribute(XName.Get "descr") |> Option.ofObj)
    |> Seq.filter (fun descr -> Path.IsPathRooted descr.Value)
    |> Seq.toList
    |> List.iter _.Remove()

let private addTags (unzipDir: string) (slideNumber: int) (slideDoc: XDocument) (tags: (string * string) list) =
    let tagsDir = Path.Combine(unzipDir, "ppt", "tags")
    Directory.CreateDirectory tagsDir |> ignore

    XDocument(
        XElement(
            xname pNs "tagLst",
            tags
            |> List.map (fun (name, value) ->
                XElement(xname pNs "tag", XAttribute(XName.Get "name", name), XAttribute(XName.Get "val", value)))))
        .Save(Path.Combine(tagsDir, $"tag{slideNumber}.xml"))

    ensureContentTypeOverride unzipDir $"/ppt/tags/tag{slideNumber}.xml" "application/vnd.openxmlformats-officedocument.presentationml.tags+xml"
    let rId = addSlideRelationship unzipDir slideNumber "tags" $"../tags/tag{slideNumber}.xml"
    let customData = XElement(xname pNs "custDataLst", XElement(xname pNs "tags", XAttribute(xname rNs "id", rId)))
    slideDoc.Root.Element(xname pNs "cSld").Element(xname pNs "spTree").AddAfterSelf customData

let identifySlidesAndShapes (state: PresentationPostProcessState) : PresentationPostProcessState =
    let slides = getOutputSlides state.UnzipDir

    let marked =
        state.SourceData.ResolvedSlideData
        |> List.filter (fun (_, data) -> data.SlideMeta |> Option.exists _.NoPublish)
        |> List.map fst
        |> Set.ofList

    let withheld = withheldSlides marked slides
    let keys = slides |> List.map _.OSITitleText |> slideKeys

    List.zip slides keys
    |> List.iter (fun (slide, key) ->
        let number = slide.OutputSlideNumber
        let slidePath = getSlidePath state.UnzipDir number
        let slideDoc = XDocument.Load(slidePath, LoadOptions.PreserveWhitespace)
        makeShapeIdsUnique slideDoc
        removeFilePathDescriptions slideDoc
        addTags state.UnzipDir number slideDoc [
            keyTag, key
            if withheld.Contains number then noPublishTag, "1"
        ]
        slideDoc.Save(slidePath, SaveOptions.DisableFormatting))

    if not withheld.IsEmpty then
        log state.Log $"""  not to be published: slides {withheld |> Seq.map string |> String.concat ", "}"""

    state
