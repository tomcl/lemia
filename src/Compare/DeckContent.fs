module DeckContent

// Reads the content of a `.pptx` for comparison: slides, shapes, text, positions, pictures, notes
// and animations. PowerPoint rewrites most of a deck's XML whenever it saves, and keeps
// presentation state (current slide, zoom, rehearsed timings, spelling marks) in the same file.
// `appearance` removes all that, so that a deck which was only presented and saved reads the same.

open System
open System.IO
open System.IO.Compression
open System.Security.Cryptography
open System.Text
open System.Xml.Linq
open PptxHelpers

type ShapeKind =
    | Text
    | Picture
    | Table
    | Ink
    | Line
    | Group
    | Other

/// Position and size in EMU.
type Bounds = { X: int64; Y: int64; Cx: int64; Cy: int64 }

type Shape =
    { Id: string
      Name: string
      Kind: ShapeKind
      Bounds: Bounds option
      /// One string for each paragraph, or for each row of a table.
      Text: string list
      /// Everything else about the shape, as a hash.
      Look: string }

type Slide =
    { /// PowerPoint's own slide id. It never changes, and a copied slide gets a new one.
      Id: string
      Number: int
      Key: string option
      Title: string option
      NoPublish: bool
      Shapes: Shape list
      Notes: string list
      Comments: string list
      Hidden: bool
      Animation: string option
      Transition: string option
      /// Hash of the background and the name of the layout.
      Setting: string }

type DeckContent =
    { Slides: Slide list
      /// Hash of the slide size.
      SlideSize: string
      /// Hash of the slide masters, layouts and themes.
      Design: string }

type private Package = Map<string, byte array>

let private mcNs = XNamespace.Get "http://schemas.openxmlformats.org/markup-compatibility/2006"
let private mathNs = XNamespace.Get "http://schemas.openxmlformats.org/officeDocument/2006/math"

let private hash (data: byte array) =
    (SHA256.HashData data |> Convert.ToHexString).Substring(0, 16)

let private hashText (text: string) = hash (Encoding.UTF8.GetBytes text)

let private readPackage (path: string) : Package =
    // PowerPoint may have the file open
    use file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)
    use zip = new ZipArchive(file, ZipArchiveMode.Read)

    zip.Entries
    |> Seq.map (fun entry ->
        use stream = entry.Open()
        use memory = new MemoryStream()
        stream.CopyTo memory
        entry.FullName, memory.ToArray())
    |> Map.ofSeq

let private loadXml (package: Package) (part: string) =
    use stream = new MemoryStream(package.[part])
    XDocument.Load(stream, LoadOptions.PreserveWhitespace).Root

let private attr (name: string) (el: XElement) =
    el.Attribute(XName.Get name) |> Option.ofObj |> Option.map _.Value

let private child (ns: XNamespace) name (el: XElement) =
    el.Element(xname ns name) |> Option.ofObj

type private Link =
    { Type: string
      /// A part of the package, or a web address.
      Target: string }

/// The relationships of one part, by id.
let private linksOf (package: Package) (part: string) : Map<string, Link> =
    let folder = part.Substring(0, part.LastIndexOf '/')
    let relsPart = $"{folder}/_rels/{part.Substring(folder.Length + 1)}.rels"

    if not (package.ContainsKey relsPart) then
        Map.empty
    else
        (loadXml package relsPart).Elements()
        |> Seq.map (fun rel ->
            let target = rel.Attribute(XName.Get "Target").Value
            let resolved =
                if attr "TargetMode" rel = Some "External" then target
                else Uri(Uri $"http://deck/{part}", target).AbsolutePath.TrimStart '/' |> Uri.UnescapeDataString
            let relType = rel.Attribute(XName.Get "Type").Value
            rel.Attribute(XName.Get "Id").Value,
            { Type = relType.Substring(relType.LastIndexOf '/' + 1); Target = resolved })
        |> Map.ofSeq

let private linkedParts linkType (links: Map<string, Link>) =
    links |> Map.toList |> List.map snd |> List.filter (fun link -> link.Type = linkType) |> List.map _.Target

// ------------------------------- appearance -------------------------------

/// Elements that hold editing or presentation state, or data that is read separately.
/// `normAutofit` is added when a slide is first displayed and its text does not fit.
let private ignoredElements = set [ "extLst"; "endParaRPr"; "custDataLst"; "creationId"; "modId"; "normAutofit" ]
let private ignoredAttributes =
    set [ "dirty"; "err"; "smtClean"; "lang"; "altLang"; "noProof"; "bmk" ]

/// Elements that mean the same when empty as when missing.
let private optionalWhenEmpty = set [ "rPr"; "pPr" ]

/// `AlternateContent` holds one thing in two forms, for new and old versions of PowerPoint. Use the new.
let rec private unwrap (el: XElement) : XElement list =
    if el.Name = xname mcNs "AlternateContent" then
        child mcNs "Choice" el
        |> Option.map (fun choice -> choice.Elements() |> Seq.toList |> List.collect unwrap)
        |> Option.defaultValue []
    else
        [ el ]

/// A standard form of an element without editing state. `linkText` gives what a relationship id refers to.
let rec private describe (linkText: string -> string) (el: XElement) : string =
    let name = el.Name.LocalName

    let attributes =
        el.Attributes()
        |> Seq.filter (fun a -> not a.IsNamespaceDeclaration && not (ignoredAttributes.Contains a.Name.LocalName))
        |> Seq.filter (fun a -> not (name = "fld" && a.Name.LocalName = "id"))
        |> Seq.map (fun a -> a.Name.LocalName, (if a.Name.Namespace = rNs then linkText a.Value else a.Value))
        |> Seq.sort
        |> Seq.map (fun (key, value) -> $" {key}={value}")
        |> String.concat ""

    let children =
        el.Elements()
        |> Seq.collect unwrap
        |> Seq.filter (fun e -> not (ignoredElements.Contains e.Name.LocalName))
        |> Seq.toList
        |> describeAll linkText

    if attributes = "" && children = "" && optionalWhenEmpty.Contains name then ""
    else $"<{name}{attributes}>{children}</>"

/// Describes sibling elements. Text is left out, and runs of text with the same formatting are
/// joined, because PowerPoint splits and joins runs as it likes.
and private describeAll linkText (elements: XElement list) : string =
    (([], ""), elements)
    ||> List.fold (fun (parts, previousRun) el ->
        let part = describe linkText el
        if el.Name = xname aNs "r" && part = previousRun then parts, previousRun
        else part :: parts, (if el.Name = xname aNs "r" then part else ""))
    |> fst
    |> List.rev
    |> String.concat ""

let private appearance (package: Package) (links: Map<string, Link>) (el: XElement) =
    let linkText id =
        match Map.tryFind id links with
        | Some link ->
            match Map.tryFind link.Target package with
            | Some data -> hash data
            | None -> link.Target
        | None -> ""

    hashText (describe linkText el)

// ------------------------------- text -------------------------------

let private paragraphText (paragraph: XElement) : string =
    let rec text (el: XElement) =
        if el.Name = xname aNs "fld" then "<" + (attr "type" el |> Option.defaultValue "field") + ">"
        elif el.Name = xname aNs "br" then "\n"
        elif el.Name = xname aNs "t" || el.Name = xname mathNs "t" then el.Value
        else el.Elements() |> Seq.collect unwrap |> Seq.map text |> String.concat ""

    text paragraph

/// Descendants, using one form of each `AlternateContent`.
let rec private descendants (el: XElement) : XElement seq =
    el.Elements() |> Seq.collect unwrap |> Seq.collect (fun e -> Seq.append [ e ] (descendants e))

let private named ns name (elements: XElement seq) = elements |> Seq.filter (fun e -> e.Name = xname ns name)

let private paragraphs (el: XElement) =
    descendants el |> named aNs "p" |> Seq.map paragraphText |> Seq.toList

let private shapeText (kind: ShapeKind) (el: XElement) =
    match kind with
    | Table ->
        descendants el
        |> named aNs "tr"
        |> Seq.map (fun row ->
            row.Elements(xname aNs "tc") |> Seq.map (paragraphs >> String.concat "\n") |> String.concat " | ")
        |> Seq.toList
    | _ -> paragraphs el

// ------------------------------- shapes and slides -------------------------------

let private shapeKind (el: XElement) =
    match el.Name.LocalName with
    | "sp" -> Text
    | "pic" -> Picture
    | "graphicFrame" when isTableGraphicFrameShape el -> Table
    | "contentPart" -> Ink
    | "cxnSp" -> Line
    | "grpSp" -> Group
    | _ -> Other

/// Reads a shape. Its position is removed from `el`, so that `Look` does not depend on it.
let private readShape package links (el: XElement) : Shape =
    let properties = descendants el |> Seq.tryFind (fun e -> e.Name.LocalName = "cNvPr")
    let kind = shapeKind el

    let transform =
        el.Elements()
        |> Seq.collect (fun e -> Seq.append [ e ] (e.Elements()))
        |> Seq.tryFind (fun e -> e.Name.LocalName = "xfrm")

    let bounds =
        transform
        |> Option.bind (fun xfrm ->
            match child aNs "off" xfrm, child aNs "ext" xfrm with
            | Some off, Some ext ->
                match tryGetInt64Attr "x" off, tryGetInt64Attr "y" off, tryGetInt64Attr "cx" ext, tryGetInt64Attr "cy" ext with
                | Some x, Some y, Some cx, Some cy ->
                    // the size of a table comes from its rows and columns, which are part of `Look`,
                    // and PowerPoint only works it out when the slide is displayed
                    if kind = Table then Some { X = x; Y = y; Cx = 0L; Cy = 0L }
                    else Some { X = x; Y = y; Cx = cx; Cy = cy }
                | _ -> None
            | _ -> None)

    let id = properties |> Option.bind (attr "id") |> Option.defaultValue ""
    let text = shapeText kind el

    transform
    |> Option.iter (fun xfrm ->
        // a turned or flipped shape looks different, so keep those attributes
        xfrm.Elements() |> Seq.filter (fun e -> e.Name.LocalName = "off" || e.Name.LocalName = "ext") |> Seq.toList |> List.iter _.Remove()
        if not xfrm.HasAttributes && not xfrm.HasElements then xfrm.Remove())
    properties |> Option.iter (fun p -> p.SetAttributeValue(XName.Get "id", null))

    { Id = id
      Name = properties |> Option.bind (attr "name") |> Option.defaultValue ""
      Kind = kind
      Bounds = bounds
      Text = text
      Look = appearance package links el }

let private slideTags (package: Package) links =
    linkedParts "tags" links
    |> List.collect (fun part ->
        (loadXml package part).Elements()
        |> Seq.choose (fun tag -> Option.map2 (fun name value -> name, value) (attr "name" tag) (attr "val" tag))
        |> Seq.toList)
    |> Map.ofList

let private isTitle (el: XElement) =
    match tryGetPlaceholderInfo el with
    | Some { Type = Some("title" | "ctrTitle") } -> true
    | _ -> false

/// Animations that act on a shape. PowerPoint also writes an empty timing tree, which means nothing.
let private animation package links (slide: XElement) =
    child pNs "timing" slide
    |> Option.filter (fun timing -> descendants timing |> named pNs "spTgt" |> Seq.isEmpty |> not)
    |> Option.map (appearance package links)

/// The visual effect between slides. Rehearsed timings are ignored.
let private transition package links (slide: XElement) =
    slide.Elements()
    |> Seq.collect unwrap
    |> named pNs "transition"
    |> Seq.tryHead
    |> Option.bind (fun el -> el.Elements() |> Seq.tryFind (fun e -> e.Name.LocalName <> "extLst"))
    |> Option.map (appearance package links)

let private notesText (package: Package) links =
    linkedParts "notesSlide" links
    |> List.collect (fun part ->
        descendants (loadXml package part)
        |> named pNs "sp"
        |> Seq.filter (fun sp -> tryGetPlaceholderInfo sp |> Option.exists (fun ph -> ph.Type = Some "body"))
        |> Seq.collect paragraphs
        |> Seq.toList)
    |> List.filter ((<>) "")

let private commentText (package: Package) links =
    linkedParts "comments" links
    |> List.collect (fun part ->
        (loadXml package part).DescendantNodes()
        |> Seq.choose (function :? XText as text when not (String.IsNullOrWhiteSpace text.Value) -> Some text.Value | _ -> None)
        |> Seq.toList)

let private readSlide (package: Package) (number: int, id: string, part: string) : Slide =
    let slide = loadXml package part
    let links = linksOf package part
    let tags = slideTags package links
    let content = slide.Element(xname pNs "cSld")

    let shapes =
        content.Element(xname pNs "spTree").Elements()
        |> Seq.collect unwrap
        |> Seq.filter (fun el -> not (Set.contains el.Name.LocalName (set [ "nvGrpSpPr"; "grpSpPr"; "extLst" ])))
        |> Seq.toList

    let title = shapes |> List.tryFind isTitle |> Option.map (paragraphs >> String.concat " ") |> Option.filter ((<>) "")

    let layoutName =
        linkedParts "slideLayout" links
        |> List.map (fun layout -> (loadXml package layout).Element(xname pNs "cSld") |> attr "name" |> Option.defaultValue "")
        |> String.concat ""

    let background = child pNs "bg" content |> Option.map (appearance package links) |> Option.defaultValue ""

    { Id = id
      Number = number
      Key = Map.tryFind PptxIdentity.keyTag tags
      Title = title
      NoPublish = tags.ContainsKey PptxIdentity.noPublishTag
      Shapes = shapes |> List.map (readShape package links)
      Notes = notesText package links
      Comments = commentText package links
      Hidden = (attr "show" slide = Some "0")
      Animation = animation package links slide
      Transition = transition package links slide
      Setting = layoutName + background }

let readDeck (path: string) : DeckContent =
    let package = readPackage path
    let presentation = loadXml package "ppt/presentation.xml"
    let links = linksOf package "ppt/presentation.xml"

    let slides =
        presentation.Descendants(xname pNs "sldId")
        |> Seq.mapi (fun i el -> i + 1, el.Attribute(XName.Get "id").Value, links.[el.Attribute(xname rNs "id").Value].Target)
        |> Seq.toList

    let design =
        package
        |> Map.toList
        |> List.map fst
        |> List.filter (fun part ->
            part.EndsWith ".xml"
            && [ "ppt/slideMasters/"; "ppt/slideLayouts/" ] |> List.exists part.StartsWith)
        |> List.map (fun part -> appearance package (linksOf package part |> Map.filter (fun _ link -> link.Type = "image")) (loadXml package part))
        |> List.sort
        |> String.concat ""

    { Slides = slides |> List.map (readSlide package)
      SlideSize = child pNs "sldSz" presentation |> Option.map (appearance package links) |> Option.defaultValue ""
      Design = hashText design }
