module AddImage

open System
open System.IO
open System.IO.Compression
open System.Xml.Linq
open System.Text.RegularExpressions
open BuildTypes


// PPTX / DrawingML namespaces
let private pNs = XNamespace.Get "http://schemas.openxmlformats.org/presentationml/2006/main"
let private aNs = XNamespace.Get "http://schemas.openxmlformats.org/drawingml/2006/main"
let private rNs = XNamespace.Get "http://schemas.openxmlformats.org/officeDocument/2006/relationships"
let private relNs = XNamespace.Get "http://schemas.openxmlformats.org/package/2006/relationships"

let private xname (ns: XNamespace) local = XName.Get(local, ns.NamespaceName)

let private ensureDeleted (path: string) =
    if File.Exists path then File.Delete path

let private ensureDeletedDir (path: string) =
    if Directory.Exists path then Directory.Delete(path, true)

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
    | x -> failwithf "Unsupported image extension: %s" x

let private getImageRelationshipType =
    "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image"

let private getSlidePath (rootDir: string) (slideNumber: int) =
    if slideNumber <= 0 then
        failwith "slideNumber must be >= 1"
    Path.Combine(rootDir, "ppt", "slides", $"slide{slideNumber}.xml")

let private getSlideRelsPath (rootDir: string) (slideNumber: int) =
    Path.Combine(rootDir, "ppt", "slides", "_rels", $"slide{slideNumber}.xml.rels")

let private getPresentationXmlPath (rootDir: string) =
    Path.Combine(rootDir, "ppt", "presentation.xml")

let private getContentTypesPath (rootDir: string) =
    Path.Combine(rootDir, "[Content_Types].xml")

let private getMediaDir (rootDir: string) =
    Path.Combine(rootDir, "ppt", "media")

let private nextImageFileName (mediaDir: string) (ext: string) =
    Directory.CreateDirectory(mediaDir) |> ignore

    let existingNums =
        Directory.GetFiles(mediaDir, "image*.*", SearchOption.TopDirectoryOnly)
        |> Array.choose (fun p ->
            let name = Path.GetFileNameWithoutExtension(p)
            if name.StartsWith("image", StringComparison.OrdinalIgnoreCase) then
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
                if v.StartsWith("rId", StringComparison.OrdinalIgnoreCase) then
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

let private getSlideSizeEmu (rootDir: string) =
    let presPath = getPresentationXmlPath rootDir
    let doc = XDocument.Load presPath
    let sldSz = doc.Root.Element(xname pNs "sldSz")
    if isNull sldSz then
        // Standard widescreen fallback: 13.333" x 7.5"
        12192000L, 6858000L
    else
        let cx = Int64.Parse(sldSz.Attribute(XName.Get "cx").Value)
        let cy = Int64.Parse(sldSz.Attribute(XName.Get "cy").Value)
        cx, cy

let private ensureContentTypeDefault (rootDir: string) (ext: string) =
    let ctPath = getContentTypesPath rootDir
    let doc = XDocument.Load ctPath
    let root = doc.Root

    let extNoDot = ext.Trim().TrimStart('.')
    let exists =
        root.Elements()
        |> Seq.exists (fun e ->
            e.Name.LocalName = "Default" &&
            let extAttr = e.Attribute(XName.Get "Extension")
            not (isNull extAttr) &&
            extAttr.Value.Equals(extNoDot, StringComparison.OrdinalIgnoreCase))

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

let private copyImageIntoMedia (rootDir: string) (imagePath: string) =
    if not (File.Exists imagePath) then
        failwithf "Image file not found: %s" imagePath

    let ext = Path.GetExtension imagePath
    let mediaDir = getMediaDir rootDir
    let newName = nextImageFileName mediaDir ext
    let destPath = Path.Combine(mediaDir, newName)
    File.Copy(imagePath, destPath, false)
    newName, destPath, ext

let private addImageRelationship (relsPath: string) (mediaFileName: string) =
    ensureSlideRelsExists relsPath
    let relsDoc = XDocument.Load relsPath
    let rId = nextRelationshipId relsDoc

    let rel =
        XElement(
            xname relNs "Relationship",
            XAttribute(XName.Get "Id", rId),
            XAttribute(XName.Get "Type", getImageRelationshipType),
            XAttribute(XName.Get "Target", $"../media/{mediaFileName}")
        )

    relsDoc.Root.Add rel
    relsDoc.Save relsPath
    rId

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

let private insertPictureIntoSlide (slidePath: string) (relationshipId: string) (imageName: string) =
    let slideDoc = XDocument.Load slidePath
    let shapeTree =
        slideDoc.Descendants(xname pNs "spTree")
        |> Seq.tryHead
        |> Option.defaultWith (fun () -> failwithf "No p:spTree found in slide: %s" slidePath)

    let shapeId = nextShapeId slideDoc
    let slideRootDir =
        Directory.GetParent(Directory.GetParent(slidePath).FullName).FullName // .../ppt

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

    // Put it behind normal slide content by inserting after the two mandatory group props
    let children = shapeTree.Elements() |> Seq.toList
    if children.Length >= 2 then
        children.[1].AddAfterSelf pic
    else
        shapeTree.Add pic

    slideDoc.Save slidePath



/// Unzips a PPTX, adds an image to a given slide, rezips, and replaces the original PPTX.
/// The image is inserted as a full-slide picture behind existing content.
let addImageToSlideInPlace (pptxPath: string) (imagePath: string) (slideNumber: int) : unit =
    if not (File.Exists pptxPath) then
        failwithf "PPTX file not found: %s" pptxPath

    let fullPptxPath = Path.GetFullPath pptxPath
    let workDir =
        Path.Combine(
            Path.GetDirectoryName fullPptxPath,
            ".pptx_edit_" + Path.GetFileNameWithoutExtension(fullPptxPath) + "_" + Guid.NewGuid().ToString("N")
        )

    let tempPptx = fullPptxPath + ".tmp"

    ensureDeleted tempPptx
    ensureDeletedDir workDir

    try
        ZipFile.ExtractToDirectory(fullPptxPath, workDir)

        let slidePath = getSlidePath workDir slideNumber
        if not (File.Exists slidePath) then
            failwithf "Slide %d not found: %s" slideNumber slidePath

        let relsPath = getSlideRelsPath workDir slideNumber

        let mediaFileName, _, ext = copyImageIntoMedia workDir imagePath
        ensureContentTypeDefault workDir ext

        let rId = addImageRelationship relsPath mediaFileName
        insertPictureIntoSlide slidePath rId mediaFileName

        ensureDeleted tempPptx
        ZipFile.CreateFromDirectory(workDir, tempPptx)

        ensureDeleted fullPptxPath
        File.Move(tempPptx, fullPptxPath)

    finally
        ensureDeleted tempPptx
        ensureDeletedDir workDir

let getFilesInDir (dir: string) : string[] =
    Directory.GetFiles(dir, "*.jpg")
    |> Array.sort
    |> fun files ->
        if files.Length = 0 then
            failwithf $"No JPG files found in directory: {dir}. \
                Please add some JPG images to this directory to make backgrounds and try again."
        else
            files

let addSlideImagesInPlace (imageDir: string) (pptxPath: string)  (res: PreprocessResult ): unit =
    let tmpPath = Path.Combine(Path.GetTempPath(), "slide_image.png")
    let files = getFilesInDir imageDir
    let addImage (index:int) (slideNumber:int) =
        let imagePath = files.[index % files.Length]
        SlideImage.makeLeftPanelSlidePng imagePath tmpPath
        printfn "Adding image %s to slide %d" imagePath slideNumber
        addImageToSlideInPlace pptxPath tmpPath slideNumber
    (0, res.SlideMetadata)
    ||> List.fold (fun nextIndex (slideNumber, md) ->
        match md.Tree with
        | None -> nextIndex
        | Some {Index = None} ->
            addImage nextIndex slideNumber
            nextIndex + 1
        | Some {Index = Some idx} ->           
            addImage idx slideNumber
            nextIndex + 1)
    |> ignore

        