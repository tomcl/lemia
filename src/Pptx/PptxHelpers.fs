module PptxHelpers

// Foundational PPTX helpers used by every Pptx/* module: drawingml/presentationml XML
// namespaces (`pNs`, `aNs`, `xname`), placeholder/transform/shape readers
// (`tryGetPlaceholderInfo`, `tryGetShapeBounds`, `ensurePlaceholderTransformFromInheritance`),
// `slide{N}.xml` paths and iteration (`getSlidePath`, `slideFilesByNumber`), image-media
// plumbing (`copyImageIntoMedia`, `addImageRelationship`), packaging (`zipExpandedPptx`,
// `updateSlideInPlace`, `validatePptxFile`), and slide-title inspection (`getOutputSlides`,
// `normalizeTitleText`). Open this in any module that touches PPTX XML.

open System
open System.IO
open System.IO.Compression
open System.Xml.Linq
open DocumentFormat.OpenXml.Packaging
open DocumentFormat.OpenXml.Validation
open AppTypes
open ErrorHandling
open Utilities

let pNs = XNamespace.Get "http://schemas.openxmlformats.org/presentationml/2006/main"
let aNs = XNamespace.Get "http://schemas.openxmlformats.org/drawingml/2006/main"
let rNs = XNamespace.Get "http://schemas.openxmlformats.org/officeDocument/2006/relationships"
let private relNs = XNamespace.Get "http://schemas.openxmlformats.org/package/2006/relationships"

let xname (ns: XNamespace) local = XName.Get(local, ns.NamespaceName)

let private slideLayoutRelationshipType =
    "http://schemas.openxmlformats.org/officeDocument/2006/relationships/slideLayout"

let private slideMasterRelationshipType =
    "http://schemas.openxmlformats.org/officeDocument/2006/relationships/slideMaster"

type PlaceholderInfo =
    { Type: string option
      Index: string option }

type ShapeBounds =
    { Shape: XElement
      X: int64
      Y: int64
      Cx: int64
      Cy: int64 }

let bottomStripPct = 12L

/// Extra gap between the tree image panel and the content region,
/// expressed as a percentage of the full slide width.
let treeGapPct = 2L

let private ensureDeleted (path: string) =
    if File.Exists path then File.Delete path

let private ensureDeletedDir (path: string) =
    if Directory.Exists path then Directory.Delete(path, true)

let tryGetInt64Attr (name: string) (el: XElement) =
    let attr = el.Attribute(XName.Get name)
    if isNull attr then None
    else
        match Int64.TryParse attr.Value with
        | true, value -> Some value
        | _ -> None

let private tryGetPlaceholder (shape: XElement) =
    let tryGetPh nonVisualName =
        let nv = shape.Element(xname pNs nonVisualName)
        if isNull nv then None
        else
            let nvPr = nv.Element(xname pNs "nvPr")
            if isNull nvPr then None
            else
                let ph = nvPr.Element(xname pNs "ph")
                if isNull ph then None else Some ph

    match shape.Name.LocalName with
    | "sp" -> tryGetPh "nvSpPr"
    | "pic" -> tryGetPh "nvPicPr"
    | "graphicFrame" -> tryGetPh "nvGraphicFramePr"
    | _ -> None

let tryGetPlaceholderInfo (shape: XElement) =
    let tryGetAttr (name: string) (el: XElement) =
        let attr = el.Attribute(XName.Get name)
        if isNull attr then None else Some attr.Value

    match tryGetPlaceholder shape with
    | None -> None
    | Some ph ->
        Some
            { Type = tryGetAttr "type" ph
              Index = tryGetAttr "idx" ph }

let private tryGetTransform (shape: XElement) =
    let xfrm =
        match shape.Name.LocalName with
        | "sp"
        | "pic" ->
            let spPr = shape.Element(xname pNs "spPr")
            if isNull spPr then null
            else spPr.Element(xname aNs "xfrm")
        | "graphicFrame" -> shape.Element(xname pNs "xfrm")
        | _ -> null

    if isNull xfrm then None
    else
        let off = xfrm.Element(xname aNs "off")
        let ext = xfrm.Element(xname aNs "ext")
        if isNull off || isNull ext then None
        else Some(off, ext)

let tryGetShapeBounds (shape: XElement) =
    match tryGetTransform shape with
    | None -> None
    | Some(off, ext) ->
        match
            tryGetInt64Attr "x" off,
            tryGetInt64Attr "y" off,
            tryGetInt64Attr "cx" ext,
            tryGetInt64Attr "cy" ext
        with
        | Some x, Some y, Some cx, Some cy ->
            Some
                { Shape = shape
                  X = x
                  Y = y
                  Cx = cx
                  Cy = cy }
        | _ -> None

let setShapeHorizontalBounds (shape: XElement) (x: int64) (cx: int64) =
    match tryGetTransform shape with
    | Some(off, ext) ->
        off.SetAttributeValue(XName.Get "x", x)
        ext.SetAttributeValue(XName.Get "cx", cx)
        true
    | None -> false

let setShapeVerticalBounds (shape: XElement) (y: int64) (cy: int64) =
    match tryGetTransform shape with
    | Some(off, ext) ->
        off.SetAttributeValue(XName.Get "y", y)
        ext.SetAttributeValue(XName.Get "cy", cy)
        true
    | None -> false

let isMainContentPlaceholder placeholderInfo =
    match placeholderInfo with
    | Some { Type = Some "title" }
    | Some { Type = Some "ctrTitle" }
    | Some { Type = Some "subTitle" }
    | Some { Type = Some "ftr" }
    | Some { Type = Some "sldNum" }
    | Some { Type = Some "dt" } -> false
    | Some _ -> true
    | None -> false

let isProbablyBackgroundPicture (slideWidthEmu: int64) (slideHeightEmu: int64) (bounds: ShapeBounds) =
    bounds.X <= 0L
    && bounds.Y <= 0L
    && bounds.Cx >= (slideWidthEmu * 9L / 10L)
    && bounds.Cy >= (slideHeightEmu * 9L / 10L)

let isWhollyInBottomStrip (slideHeightEmu: int64) (bounds: ShapeBounds) =
    let stripTop = slideHeightEmu * (100L - bottomStripPct) / 100L
    bounds.Y >= stripTop && bounds.Y + bounds.Cy <= slideHeightEmu

/// Returns true if a graphicFrame element contains an a:tbl (i.e. it is a table).
let isTableGraphicFrameShape (shape: XElement) =
    shape.Name.LocalName = "graphicFrame"
    && shape.Descendants(xname aNs "tbl") |> Seq.isEmpty |> not

let private tryCreateShapeTransform (shape: XElement) (x: int64) (y: int64) (cx: int64) (cy: int64) =
    match shape.Name.LocalName with
    | "sp"
    | "pic" ->
        let spPr = shape.Element(xname pNs "spPr")
        if isNull spPr then None
        else
            let off =
                XElement(
                    xname aNs "off",
                    XAttribute(XName.Get "x", x),
                    XAttribute(XName.Get "y", y)
                )
            let ext =
                XElement(
                    xname aNs "ext",
                    XAttribute(XName.Get "cx", cx),
                    XAttribute(XName.Get "cy", cy)
                )
            let xfrm = XElement(xname aNs "xfrm", off, ext)
            spPr.AddFirst xfrm
            Some(off, ext)
    | _ -> None

let private placeholderInfosMatch wanted candidate =
    let scorePart exactScore fallbackScore wantedValue candidateValue =
        match wantedValue, candidateValue with
        | Some wantedText, Some candidateText when wantedText = candidateText -> Some exactScore
        | Some _, Some _ -> None
        | None, None -> Some fallbackScore
        | Some _, None -> Some fallbackScore
        | None, Some _ -> Some 0

    match scorePart 4 1 wanted.Type candidate.Type, scorePart 2 1 wanted.Index candidate.Index with
    | Some typeScore, Some indexScore when typeScore + indexScore > 0 -> Some(typeScore + indexScore)
    | _ -> None

let private getPartRelsPath (partPath: string) =
    let partDir = Path.GetDirectoryName partPath
    let partName = Path.GetFileName partPath
    Path.Combine(partDir, "_rels", partName + ".rels")

let private tryResolveRelatedPartPath (partPath: string) (relationshipType: string) =
    let relsPath = getPartRelsPath partPath
    if not (File.Exists relsPath) then None
    else
        let relsDoc = XDocument.Load relsPath
        relsDoc.Root.Elements(xname relNs "Relationship")
        |> Seq.tryPick (fun rel ->
            let typeAttr = rel.Attribute(XName.Get "Type")
            let targetAttr = rel.Attribute(XName.Get "Target")
            if isNull typeAttr || isNull targetAttr || typeAttr.Value <> relationshipType then None
            else
                let relativeTarget = targetAttr.Value.Replace('/', Path.DirectorySeparatorChar)
                Some(Path.GetFullPath(Path.Combine(Path.GetDirectoryName partPath, relativeTarget))))

let getPlaceholderTransformSources (slidePath: string) : XDocument list =
    let layoutPathOpt = tryResolveRelatedPartPath slidePath slideLayoutRelationshipType
    let masterPathOpt = layoutPathOpt |> Option.bind (fun layoutPath -> tryResolveRelatedPartPath layoutPath slideMasterRelationshipType)

    [
        match layoutPathOpt with
        | Some path when File.Exists path -> XDocument.Load path
        | _ -> ()

        match masterPathOpt with
        | Some path when File.Exists path -> XDocument.Load path
        | _ -> ()
    ]

/// Makes the slide use the first layout of the given type, for example "obj" or "twoObj".
let setSlideLayout (rootDir: string) (slidePath: string) (layoutType: string) =
    let layoutFile =
        Directory.GetFiles(Path.Combine(rootDir, "ppt", "slideLayouts"), "*.xml")
        |> Array.sort
        |> Array.tryFind (fun path ->
            let typeAttr = (XDocument.Load path).Root.Attribute(XName.Get "type")
            not (isNull typeAttr) && typeAttr.Value = layoutType)
        |> Option.defaultWith (fun () ->
            raiseStandardErrorSameMessage PptxFileError $"The template has no slide layout of type '{layoutType}'.")

    let relsPath = getPartRelsPath slidePath
    let relsDoc = XDocument.Load relsPath
    relsDoc.Root.Elements(xname relNs "Relationship")
    |> Seq.filter (fun rel -> rel.Attribute(XName.Get "Type").Value = slideLayoutRelationshipType)
    |> Seq.iter (fun rel -> rel.SetAttributeValue(XName.Get "Target", $"../slideLayouts/{Path.GetFileName layoutFile}"))
    relsDoc.Save relsPath

let private tryFindInheritedTransform (sourceDocs: XDocument list) placeholderInfo =
    sourceDocs
    |> List.collect (fun doc ->
        doc.Descendants()
        |> Seq.choose (fun el ->
            match tryGetPlaceholderInfo el with
            | Some info ->
                match placeholderInfosMatch placeholderInfo info, tryGetTransform el with
                | Some score, Some transform -> Some(score, transform)
                | _ -> None
            | None ->
                None)
        |> Seq.toList)
    |> List.sortByDescending fst
    |> List.tryHead
    |> Option.map snd

let ensurePlaceholderTransformFromInheritance (sourceDocs: XDocument list) shape =
    match tryGetPlaceholderInfo shape, tryGetTransform shape with
    | Some placeholderInfo, None ->
        match tryFindInheritedTransform sourceDocs placeholderInfo with
        | Some(sourceOff, sourceExt) ->
            match
                tryGetInt64Attr "x" sourceOff,
                tryGetInt64Attr "y" sourceOff,
                tryGetInt64Attr "cx" sourceExt,
                tryGetInt64Attr "cy" sourceExt
            with
            | Some x, Some y, Some cx, Some cy ->
                match tryCreateShapeTransform shape x y cx cy with
                | Some _ -> true
                | None -> false
            | _ -> false
        | _ -> false
    | _ -> false

let tryGetInheritedPlaceholderBounds (sourceDocs: XDocument list) (shape: XElement) =
    match tryGetPlaceholderInfo shape with
    | Some placeholderInfo ->
        tryFindInheritedTransform sourceDocs placeholderInfo
        |> Option.bind (fun (off, ext) ->
            match
                tryGetInt64Attr "x" off,
                tryGetInt64Attr "y" off,
                tryGetInt64Attr "cx" ext,
                tryGetInt64Attr "cy" ext
            with
            | Some x, Some y, Some cx, Some cy ->
                Some
                    { Shape = shape
                      X = x
                      Y = y
                      Cx = cx
                      Cy = cy }
            | _ -> None)
    | None ->
        None

let adjustShapeIntoRightRegion (targetLeft: int64) (slideWidth: int64) (targetWidth: int64) (bounds: ShapeBounds) =
    let newLeft = targetLeft + (bounds.X * targetWidth / slideWidth)
    let newWidth = max 1L (bounds.Cx * targetWidth / slideWidth)

    if newLeft = bounds.X && newWidth = bounds.Cx then
        false
    else
        setShapeHorizontalBounds bounds.Shape newLeft newWidth

let private getImageContentType (ext: string) =
    match ext.Trim().ToLowerInvariant() with
    | ".png" -> "image/png"
    | ".jpg"
    | ".jpeg" -> "image/jpeg"
    | ".gif" -> "image/gif"
    | ".bmp" -> "image/bmp"
    | ".tif"
    | ".tiff" -> "image/tiff"
    | ".webp" -> "image/webp"
    | x -> raiseStandardErrorSameMessage ImageProcessingError $"Unsupported image extension: {x}"

let private getImageRelationshipType =
    "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image"

let getSlidePath (rootDir: string) (slideNumber: int) =
    if slideNumber <= 0 then
        raisePresentationBuildError (UnknownError "slideNumber must be >= 1")
    Path.Combine(rootDir, "ppt", "slides", $"slide{slideNumber}.xml")

/// Lists `slide{N}.xml` files under an unzipped PPTX directory, sorted by slide number ascending.
/// Returns `[||]` if the slides directory is absent.
let slideFilesByNumber (rootDir: string) : (int * string)[] =
    let slidesDir = Path.Combine(rootDir, "ppt", "slides")
    if not (Directory.Exists slidesDir) then
        [||]
    else
        Directory.GetFiles(slidesDir, "slide*.xml", SearchOption.TopDirectoryOnly)
        |> Array.choose (fun path ->
            let name = Path.GetFileNameWithoutExtension path
            if startsWithIgnoreCase "slide" name then
                match Int32.TryParse(name.Substring("slide".Length)) with
                | true, n -> Some(n, path)
                | _ -> None
            else
                None)
        |> Array.sortBy fst

let private getSlideRelsPath (rootDir: string) (slideNumber: int) =
    Path.Combine(rootDir, "ppt", "slides", "_rels", $"slide{slideNumber}.xml.rels")

let private getPresentationXmlPath (rootDir: string) =
    Path.Combine(rootDir, "ppt", "presentation.xml")

let private getContentTypesPath (rootDir: string) =
    Path.Combine(rootDir, "[Content_Types].xml")

let private getMediaDir (rootDir: string) =
    Path.Combine(rootDir, "ppt", "media")

let private nextImageFileName (mediaDir: string) (ext: string) =
    Directory.CreateDirectory mediaDir |> ignore

    let existingNums =
        Directory.GetFiles(mediaDir, "image*.*", SearchOption.TopDirectoryOnly)
        |> Array.choose (fun p ->
            let name = Path.GetFileNameWithoutExtension p
            if startsWithIgnoreCase "image" name then
                let suffix = name.Substring("image".Length)
                match Int32.TryParse suffix with
                | true, n -> Some n
                | _ -> None
            else
                None)

    let nextNum =
        if existingNums.Length = 0 then 1 else Array.max existingNums + 1

    $"image{nextNum}{ext}"

let private nextRelationshipId (relsDoc: XDocument) =
    let ids =
        relsDoc.Root.Elements(xname relNs "Relationship")
        |> Seq.choose (fun e ->
            let idAttr = e.Attribute(XName.Get "Id")
            if isNull idAttr then None
            else
                let v = idAttr.Value
                if startsWithIgnoreCase "rId" v then
                    match Int32.TryParse(v.Substring 3) with
                    | true, n -> Some n
                    | _ -> None
                else
                    None)
        |> Seq.toArray

    let nextNum = if ids.Length = 0 then 1 else Array.max ids + 1
    $"rId{nextNum}"

let private nextShapeId (slideDoc: XDocument) =
    let ids =
        slideDoc.Descendants(xname pNs "cNvPr")
        |> Seq.choose (fun e ->
            let attr = e.Attribute(XName.Get "id")
            if isNull attr then None
            else
                match UInt32.TryParse attr.Value with
                | true, n -> Some n
                | _ -> None)
        |> Seq.toArray

    let nextNum = if ids.Length = 0 then 1u else Array.max ids + 1u
    nextNum

/// Reads the title and main-placeholder vertical bounds from the reference template's
/// "Two Content" slide layout. Used once per presentation to drive `lhsbig`/`rhsbig`
/// upward expansion in both Mermaid sizing and PPTX post-processing. Returns `None`
/// when the template cannot be opened or the expected layout/placeholders are missing.
let tryReadTemplateLayoutGeometry (templatePath: string) : TemplateLayoutGeometry option =
    if not (File.Exists templatePath) then None
    else
        try
            use zip = ZipFile.OpenRead templatePath
            let isTwoContentLayout (entry: ZipArchiveEntry) =
                if not (entry.FullName.StartsWith("ppt/slideLayouts/slideLayout", StringComparison.Ordinal)) then false
                elif not (entry.FullName.EndsWith(".xml", StringComparison.Ordinal)) then false
                else
                    use s = entry.Open()
                    let doc = XDocument.Load s
                    let cSld = doc.Root.Element(xname pNs "cSld")
                    if isNull cSld then false
                    else
                        let nameAttr = cSld.Attribute(XName.Get "name")
                        not (isNull nameAttr) && nameAttr.Value = "Two Content"

            let layoutEntry =
                zip.Entries
                |> Seq.tryFind isTwoContentLayout

            match layoutEntry with
            | None -> None
            | Some entry ->
                use stream = entry.Open()
                let doc = XDocument.Load stream
                let shapes = doc.Descendants(xname pNs "sp") |> Seq.toList
                let titleBoundsOpt =
                    shapes
                    |> List.tryPick (fun sp ->
                        match tryGetPlaceholderInfo sp with
                        | Some { Type = Some "title" } -> tryGetShapeBounds sp
                        | _ -> None)
                let mainTopYOpt =
                    shapes
                    |> List.choose (fun sp ->
                        match tryGetPlaceholderInfo sp with
                        | Some info when isMainContentPlaceholder (Some info) -> tryGetShapeBounds sp
                        | _ -> None)
                    |> List.map _.Y
                    |> function
                        | [] -> None
                        | ys -> Some (List.min ys)
                match titleBoundsOpt, mainTopYOpt with
                | Some title, Some mainTopY when mainTopY > title.Y ->
                    Some
                        { TitleY = title.Y
                          TitleCy = title.Cy
                          MainTopY = mainTopY }
                | _ -> None
        with _ -> None

let getSlideSizeEmu (rootDir: string) =
    let presPath = getPresentationXmlPath rootDir
    let doc = XDocument.Load presPath
    let sldSz = doc.Root.Element(xname pNs "sldSz")
    if isNull sldSz then
        12192000L, 6858000L
    else
        let cx = Int64.Parse(sldSz.Attribute(XName.Get "cx").Value)
        let cy = Int64.Parse(sldSz.Attribute(XName.Get "cy").Value)
        cx, cy

let ensureContentTypeDefault (rootDir: string) (ext: string) =
    let ctPath = getContentTypesPath rootDir
    let doc = XDocument.Load ctPath
    let root = doc.Root

    let extNoDot = ext.Trim().TrimStart('.')
    let exists =
        root.Elements()
        |> Seq.exists (fun e ->
            let extAttr = e.Attribute(XName.Get "Extension")
            e.Name.LocalName = "Default"
            && not (isNull extAttr)
            && equalsIgnoreCase extAttr.Value extNoDot)

    if not exists then
        let ct = getImageContentType ext
        root.Add(
            XElement(
                root.Name.Namespace + "Default",
                XAttribute(XName.Get "Extension", extNoDot),
                XAttribute(XName.Get "ContentType", ct)
            )
        )
        doc.Save ctPath

/// Declares the content type of one part, for example `/ppt/tags/tag1.xml`.
let ensureContentTypeOverride (rootDir: string) (partName: string) (contentType: string) =
    let ctPath = getContentTypesPath rootDir
    let doc = XDocument.Load ctPath
    let name = doc.Root.Name.Namespace + "Override"

    let exists =
        doc.Root.Elements name
        |> Seq.exists (fun e -> e.Attribute(XName.Get "PartName").Value = partName)

    if not exists then
        doc.Root.Add(XElement(name, XAttribute(XName.Get "PartName", partName), XAttribute(XName.Get "ContentType", contentType)))
        doc.Save ctPath

let private ensureSlideRelsExists (relsPath: string) =
    if not (File.Exists relsPath) then
        Directory.CreateDirectory(Path.GetDirectoryName relsPath) |> ignore
        let doc =
            XDocument(
                XElement(
                    xname relNs "Relationships"
                )
            )
        doc.Save relsPath

let copyImageIntoMedia (rootDir: string) (imagePath: string) =
    if not (File.Exists imagePath) then
        let message = $"Image file not found: {imagePath}"
        raisePresentationBuildError (AssetGenerationFailed (Some message, imagePath, message))

    let ext = Path.GetExtension imagePath
    let mediaDir = getMediaDir rootDir
    let newName = nextImageFileName mediaDir ext
    let destPath = Path.Combine(mediaDir, newName)
    File.Copy(imagePath, destPath, false)
    newName, destPath, ext

let private addRelationship (relsPath: string) (relationshipType: string) (target: string) =
    ensureSlideRelsExists relsPath
    let relsDoc = XDocument.Load relsPath
    let rId = nextRelationshipId relsDoc

    let rel =
        XElement(
            xname relNs "Relationship",
            XAttribute(XName.Get "Id", rId),
            XAttribute(XName.Get "Type", relationshipType),
            XAttribute(XName.Get "Target", target)
        )

    relsDoc.Root.Add rel
    relsDoc.Save relsPath
    rId

let addImageRelationship (relsPath: string) (mediaFileName: string) =
    addRelationship relsPath getImageRelationshipType $"../media/{mediaFileName}"

/// Links a slide to another part. `relationshipName` is the last word of the relationship type,
/// for example `tags`. `target` is relative to the slides folder. Returns the relationship id.
let addSlideRelationship (rootDir: string) (slideNumber: int) (relationshipName: string) (target: string) =
    addRelationship (getSlideRelsPath rootDir slideNumber) $"{rNs.NamespaceName}/{relationshipName}" target

let private makePicElement (shapeId: uint32) (name: string) (relationshipId: string) (x: int64) (y: int64) (cx: int64) (cy: int64) =
    XElement(
        xname pNs "pic",
        XElement(
            xname pNs "nvPicPr",
            XElement(
                xname pNs "cNvPr",
                XAttribute(XName.Get "id", shapeId),
                XAttribute(XName.Get "name", name)
            ),
            XElement(
                xname pNs "cNvPicPr"
            ),
            XElement(
                xname pNs "nvPr"
            )
        ),
        XElement(
            xname pNs "blipFill",
            XElement(
                xname aNs "blip",
                XAttribute(xname rNs "embed", relationshipId)
            ),
            XElement(
                xname aNs "stretch",
                XElement(xname aNs "fillRect")
            )
        ),
        XElement(
            xname pNs "spPr",
            XElement(
                xname aNs "xfrm",
                XElement(
                    xname aNs "off",
                    XAttribute(XName.Get "x", x),
                    XAttribute(XName.Get "y", y)
                ),
                XElement(
                    xname aNs "ext",
                    XAttribute(XName.Get "cx", cx),
                    XAttribute(XName.Get "cy", cy)
                )
            ),
            XElement(
                xname aNs "prstGeom",
                XAttribute(XName.Get "prst", "rect"),
                XElement(xname aNs "avLst")
            )
        )
    )

let insertPictureIntoSlide (slidePath: string) (relationshipId: string) (imageName: string) =
    let slideDoc = XDocument.Load slidePath
    let shapeTree =
        slideDoc.Descendants(xname pNs "spTree")
        |> Seq.tryHead
        |> Option.defaultWith (fun () -> raiseStandardErrorSameMessage PptxFileError $"No p:spTree found in slide: {slidePath}")

    let shapeId = nextShapeId slideDoc
    let slideRootDir =
        Directory.GetParent(Directory.GetParent(slidePath).FullName).FullName

    let rootDir =
        Directory.GetParent(slideRootDir).FullName

    let cx, cy = getSlideSizeEmu rootDir

    let pic =
        makePicElement
            shapeId
            imageName
            relationshipId
            0L
            0L
            cx
            cy

    let children = shapeTree.Elements() |> Seq.toList
    if children.Length >= 2 then
        children.[1].AddAfterSelf pic
    else
        shapeTree.Add pic

    slideDoc.Save slidePath

let slideShapeElements (shapeNames: Set<string>) (slideDoc: XDocument) =
    slideDoc.Descendants(xname pNs "spTree")
    |> Seq.collect (fun spTree -> spTree.Descendants())
    |> Seq.filter (fun el -> shapeNames.Contains el.Name.LocalName)

let unzipPptx (pptxPath: string) (unzipDirOpt: string option) =
    if not (File.Exists pptxPath) then
        raiseStandardErrorSameMessage PptxFileError $"PPTX file not found: {pptxPath}"

    let fullPptxPath = Path.GetFullPath pptxPath

    let unzipDir =
        match unzipDirOpt with
        | Some unzipDir -> unzipDir
        | None ->
            Path.Combine(
                Path.GetDirectoryName fullPptxPath,
                ".pptx_edit_" + Path.GetFileNameWithoutExtension fullPptxPath + "_" + Guid.NewGuid().ToString("N")
            )

    if not (Directory.Exists unzipDir) then
        ensureDeletedDir unzipDir
        ZipFile.ExtractToDirectory(fullPptxPath, unzipDir)

    unzipDir

let updateSlideInPlace (pptxPath: string) (slideNumber: int) (update: string -> string -> string -> unit) (unzipDirOpt: string option) : string option =
    let unzipDir = unzipPptx pptxPath unzipDirOpt

    let slidePath = getSlidePath unzipDir slideNumber
    if not (File.Exists slidePath) then
        let message = $"Slide {slideNumber} not found: {slidePath}"
        raisePresentationBuildError (PptxProcessingFailed (Some message, slideNumber, message))

    let relsPath = getSlideRelsPath unzipDir slideNumber
    update unzipDir slidePath relsPath
    Some unzipDir

let discardExpandedPptx (unzipDirOpt: string option) : string option =
    match unzipDirOpt with
    | Some unzipDir when Directory.Exists unzipDir ->
        ensureDeletedDir unzipDir
        None
    | _ ->
        None

let deleteStaleExpandedPptxDirs (pptxPath: string) =
    let fullPptxPath = Path.GetFullPath pptxPath
    let outDir = Path.GetDirectoryName fullPptxPath

    if not (String.IsNullOrWhiteSpace outDir) && Directory.Exists outDir then
        let prefix = ".pptx_edit_" + Path.GetFileNameWithoutExtension fullPptxPath + "_"

        Directory.GetDirectories(outDir, prefix + "*", SearchOption.TopDirectoryOnly)
        |> Array.iter ensureDeletedDir

let zipExpandedPptx (pptxPath: string) (unzipDirOpt: string option) : string option =
    match unzipDirOpt with
    | None ->
        None
    | Some unzipDir when not (Directory.Exists unzipDir) ->
        None
    | Some unzipDir ->
        let fullPptxPath = Path.GetFullPath pptxPath
        let tempPptx = fullPptxPath + ".tmp"

        ensureDeleted tempPptx

        try
            ZipFile.CreateFromDirectory(unzipDir, tempPptx)
            ensureDeleted fullPptxPath
            File.Move(tempPptx, fullPptxPath)
        finally
            ensureDeleted tempPptx
            ensureDeletedDir unzipDir

        None

let validatePptxFile (pptxPath: string) =
    if not (File.Exists pptxPath) then
        raiseStandardErrorSameMessage PptxFileError $"PPTX file not found: {pptxPath}"

    use doc = PresentationDocument.Open(pptxPath, false)
    let validator = OpenXmlValidator()
    let errors = validator.Validate(doc) |> Seq.truncate 12 |> Seq.toList

    if not errors.IsEmpty then
        let formatError (err: ValidationErrorInfo) =
            let part =
                if isNull err.Part then ""
                else err.Part.Uri.ToString()

            let path =
                if isNull err.Path then ""
                else err.Path.XPath

            match part, path with
            | "", "" -> $"- {err.Description}"
            | _, "" -> $"- {err.Description} [{part}]"
            | "", _ -> $"- {err.Description} [{path}]"
            | _ -> $"- {err.Description} [{part} {path}]"

        let details = errors |> List.map formatError |> String.concat Environment.NewLine
        let userMessage = $"Generated PPTX failed Open XML validation: {pptxPath}{Environment.NewLine}{details}"
        raiseStandardError PptxFileError (Some userMessage) $"Generated PPTX failed Open XML validation: {pptxPath}{Environment.NewLine}{details}"

/// Normalizes slide title text to the comparison form used for logical/output slide matching.
let normalizeTitleText (text: string) =
    text
        .Replace("‘", "'")
        .Replace("’", "'")
        .Replace("“", "\"")
        .Replace("”", "\"")
        .Replace("–", "-")
        .Replace("—", "-")
        .Replace("…", "...")
        .Replace(" ", " ")
        .Split([| ' '; '\t'; '\r'; '\n' |], StringSplitOptions.RemoveEmptyEntries)
    |> String.concat " "

/// Extracts the normalized title placeholder text from one unzipped slide XML file.
let private tryGetOutputSlideTitleText (slidePath: string) =
    let slideDoc = XDocument.Load slidePath
    let titleTypes = set [ "title"; "ctrTitle"; "subTitle" ]

    slideShapeElements (set [ "sp" ]) slideDoc
    |> Seq.tryPick (fun shape ->
        match tryGetPlaceholderInfo shape with
        | Some ph when ph.Type |> Option.exists titleTypes.Contains ->
            let text =
                shape.Descendants(xname aNs "t")
                |> Seq.map _.Value
                |> String.concat " "
                |> normalizeTitleText

            if String.IsNullOrWhiteSpace text then None else Some text
        | _ ->
            None)

/// Reads output slide numbers and normalized titles from an unzipped PPTX directory.
let getOutputSlides (unzipDir: string) =
    slideFilesByNumber unzipDir
    |> Array.choose (fun (slideNumber, path) ->
        if slideNumber > 0 then
            Some
                { OutputSlideNumber = slideNumber
                  OSITitleText = tryGetOutputSlideTitleText path }
        else
            None)
    |> Array.toList
