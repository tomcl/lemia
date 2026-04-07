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

let private slideLayoutRelationshipType =
    "http://schemas.openxmlformats.org/officeDocument/2006/relationships/slideLayout"

let private slideMasterRelationshipType =
    "http://schemas.openxmlformats.org/officeDocument/2006/relationships/slideMaster"

type private PlaceholderInfo =
    { Type: string option
      Index: string option }

type private ShapeBounds =
    { Shape: XElement
      X: int64
      Y: int64
      Cx: int64
      Cy: int64 }

let private ensureDeleted (path: string) =
    if File.Exists path then File.Delete path

let private ensureDeletedDir (path: string) =
    if Directory.Exists path then Directory.Delete(path, true)

let private tryGetInt64Attr (name: string) (el: XElement) =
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

let private tryGetPlaceholderInfo (shape: XElement) =
    let tryGetAttr (name: string) (el: XElement) =
        let attr = el.Attribute(XName.Get name)
        if isNull attr then None else Some attr.Value

    match tryGetPlaceholder shape with
    | None -> None
    | Some ph ->
        Some
            { Type = tryGetAttr "type" ph
              Index = tryGetAttr "idx" ph }

let private shouldAdjustPlaceholder placeholderInfo =
    match placeholderInfo with
    | Some { Type = Some "ftr" }
    | Some { Type = Some "sldNum" }
    | Some { Type = Some "dt" } -> false
    | Some _ -> true
    | None -> false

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

let private tryGetShapeBounds (shape: XElement) =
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

let private setShapeHorizontalBounds (shape: XElement) (x: int64) (cx: int64) =
    match tryGetTransform shape with
    | Some(off, ext) ->
        off.SetAttributeValue(XName.Get "x", x)
        ext.SetAttributeValue(XName.Get "cx", cx)
        true
    | None -> false

let private isMainContentPlaceholder placeholderInfo =
    match placeholderInfo with
    | Some { Type = Some "title" }
    | Some { Type = Some "ctrTitle" }
    | Some { Type = Some "subTitle" }
    | Some { Type = Some "ftr" }
    | Some { Type = Some "sldNum" }
    | Some { Type = Some "dt" } -> false
    | Some _ -> true
    | None -> false

let private isProbablyBackgroundPicture (slideWidthEmu: int64) (slideHeightEmu: int64) (bounds: ShapeBounds) =
    bounds.X <= 0L &&
    bounds.Y <= 0L &&
    bounds.Cx >= (slideWidthEmu * 9L / 10L) &&
    bounds.Cy >= (slideHeightEmu * 9L / 10L)

let private tryGetOrCreateShapeTransform (shape: XElement) =
    match tryGetTransform shape with
    | Some transform -> Some transform
    | None ->
        match shape.Name.LocalName with
        | "sp"
        | "pic" ->
            let spPr = shape.Element(xname pNs "spPr")
            if isNull spPr then None
            else
                let xfrm = XElement(xname aNs "xfrm")
                let off = XElement(xname aNs "off")
                let ext = XElement(xname aNs "ext")
                xfrm.Add(off)
                xfrm.Add(ext)
                spPr.AddFirst(xfrm)
                Some(off, ext)
        | _ -> None

let private placeholderInfosMatch wanted candidate =
    wanted.Type = candidate.Type && wanted.Index = candidate.Index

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

let private getPlaceholderTransformSources (slidePath: string) : XDocument list =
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

let private tryFindInheritedTransform (sourceDocs: XDocument list) placeholderInfo =
    sourceDocs
    |> List.tryPick (fun doc ->
        doc.Descendants()
        |> Seq.tryPick (fun el ->
            match tryGetPlaceholderInfo el with
            | Some info when placeholderInfosMatch placeholderInfo info ->
                match tryGetTransform el with
                | Some _ -> Some el
                | None -> None
            | _ -> None)
        |> Option.bind tryGetTransform)

let private ensurePlaceholderTransformFromInheritance (sourceDocs: XDocument list) shape =
    match tryGetPlaceholderInfo shape, tryGetTransform shape with
    | Some placeholderInfo, None ->
        match tryFindInheritedTransform sourceDocs placeholderInfo, tryGetOrCreateShapeTransform shape with
        | Some((sourceOff, sourceExt)), Some(targetOff, targetExt) ->
            for attrName in [ "x"; "y" ] do
                match tryGetInt64Attr attrName sourceOff with
                | Some value -> targetOff.SetAttributeValue(XName.Get attrName, value)
                | None -> ()

            for attrName in [ "cx"; "cy" ] do
                match tryGetInt64Attr attrName sourceExt with
                | Some value -> targetExt.SetAttributeValue(XName.Get attrName, value)
                | None -> ()

            true
        | _ -> false
    | _ -> false

let private tryGetMainShapeBounds (slideWidthEmu: int64) (slideHeightEmu: int64) (inheritedTransformSources: XDocument list) (shape: XElement) =
    match tryGetPlaceholderInfo shape with
    | Some placeholderInfo when isMainContentPlaceholder (Some placeholderInfo) ->
        ensurePlaceholderTransformFromInheritance inheritedTransformSources shape |> ignore
        tryGetShapeBounds shape
    | Some _ ->
        None
    | None when shape.Name.LocalName = "pic" ->
        match tryGetShapeBounds shape with
        | Some bounds when not (isProbablyBackgroundPicture slideWidthEmu slideHeightEmu bounds) -> Some bounds
        | _ -> None
    | _ ->
        None

let private adjustPlaceholderIntoRightRegion (leftTreePanelPct: int) (slideWidthEmu: int64) (shape: XElement) =
    if not (shouldAdjustPlaceholder (tryGetPlaceholderInfo shape)) then
        false
    else
        match tryGetTransform shape with
        | None -> false
        | Some(off, ext) ->
            match tryGetInt64Attr "x" off, tryGetInt64Attr "cx" ext with
            | Some x, Some cx ->
                let reservedLeftWidth = slideWidthEmu * int64 leftTreePanelPct / 100L
                let remainingWidth = slideWidthEmu - reservedLeftWidth
                let newLeft = reservedLeftWidth + (x * remainingWidth / slideWidthEmu)
                let newWidth = max 1L (cx * remainingWidth / slideWidthEmu)

                if newLeft = x && newWidth = cx then
                    false
                else
                    off.SetAttributeValue(XName.Get "x", newLeft)
                    ext.SetAttributeValue(XName.Get "cx", newWidth)
                    true
            | _ -> false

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

let private adjustSlidePlaceholdersForLeftTree (leftTreePanelPct: int) (rootDir: string) (slidePath: string) =
    let slideDoc = XDocument.Load slidePath
    let slideWidthEmu, _ = getSlideSizeEmu rootDir
    let inheritedTransformSources = getPlaceholderTransformSources slidePath
    let slideShapes =
        slideDoc.Descendants(xname pNs "spTree")
        |> Seq.collect (fun spTree -> spTree.Elements())
        |> Seq.toList

    let changedCount =
        slideShapes
        |> Seq.filter (fun el -> shouldAdjustPlaceholder (tryGetPlaceholderInfo el))
        |> Seq.sumBy (fun el ->
            let inherited = ensurePlaceholderTransformFromInheritance inheritedTransformSources el
            if adjustPlaceholderIntoRightRegion leftTreePanelPct slideWidthEmu el then 1
            elif inherited then 0
            else 0)

    if changedCount > 0 then
        slideDoc.Save slidePath

    changedCount

let private adjustMainPlaceholdersInSlide (leftPlaceholderWidthPct: int) (rootDir: string) (slidePath: string) =
    if leftPlaceholderWidthPct <= 0 || leftPlaceholderWidthPct >= 100 then
        failwith "leftPlaceholderWidthPct must be between 1 and 99"

    let slideDoc = XDocument.Load slidePath
    let slideWidthEmu, slideHeightEmu = getSlideSizeEmu rootDir
    let inheritedTransformSources = getPlaceholderTransformSources slidePath

    let candidates =
        slideDoc.Descendants(xname pNs "spTree")
        |> Seq.collect (fun spTree -> spTree.Elements())
        |> Seq.choose (tryGetMainShapeBounds slideWidthEmu slideHeightEmu inheritedTransformSources)
        |> Seq.sortBy (fun bounds -> bounds.X)
        |> Seq.toList

    let bestPair =
        candidates
        |> List.allPairs candidates
        |> List.choose (fun (left, right) ->
            if obj.ReferenceEquals(left.Shape, right.Shape) || left.X >= right.X then
                None
            else
                let leftRight = left.X + left.Cx
                let gap = right.X - leftRight
                let verticalOverlap = min (left.Y + left.Cy) (right.Y + right.Cy) - max left.Y right.Y

                if gap < 0L || verticalOverlap <= 0L then
                    None
                else
                    let span = right.X + right.Cx - left.X
                    Some(left, right, verticalOverlap, span))
        |> List.sortByDescending (fun (_, _, overlap, span) -> overlap, span)
        |> List.tryHead

    match bestPair with
    | Some(left, right, _, _) ->
        let gap = right.X - (left.X + left.Cx)
        let outerLeft = left.X
        let outerRight = right.X + right.Cx
        let combinedWidth = outerRight - outerLeft - gap

        if combinedWidth > 1L then
            let rawLeftWidth = combinedWidth * int64 leftPlaceholderWidthPct / 100L
            let newLeftWidth = rawLeftWidth |> max 1L |> min (combinedWidth - 1L)
            let newRightX = outerLeft + newLeftWidth + gap
            let newRightWidth = outerRight - newRightX

            let leftChanged =
                left.X <> outerLeft || left.Cx <> newLeftWidth

            let rightChanged =
                right.X <> newRightX || right.Cx <> newRightWidth

            if leftChanged || rightChanged then
                setShapeHorizontalBounds left.Shape outerLeft newLeftWidth |> ignore
                setShapeHorizontalBounds right.Shape newRightX newRightWidth |> ignore
                slideDoc.Save slidePath
    | None ->
        ()

let private updateSlideInPlace (pptxPath: string) (slideNumber: int) (update: string -> string -> string -> unit) =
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
        update workDir slidePath relsPath

        ensureDeleted tempPptx
        ZipFile.CreateFromDirectory(workDir, tempPptx)

        ensureDeleted fullPptxPath
        File.Move(tempPptx, fullPptxPath)

    finally
        ensureDeleted tempPptx
        ensureDeletedDir workDir



/// Unzips a PPTX, adds an image to a given slide, rezips, and replaces the original PPTX.
/// The image is inserted as a full-slide picture behind existing content.
let addImageToSlideInPlace (pptxPath: string) (imagePath: string) (slideNumber: int) : unit =
    updateSlideInPlace pptxPath slideNumber (fun workDir slidePath relsPath ->
        let mediaFileName, _, ext = copyImageIntoMedia workDir imagePath
        ensureContentTypeDefault workDir ext

        let rId = addImageRelationship relsPath mediaFileName
        insertPictureIntoSlide slidePath rId mediaFileName
    )

let shrinkSlidePlaceholdersForLeftTreeInPlace (pptxPath: string) (slideNumber: int) (leftTreePanelPct: int) : unit =
    updateSlideInPlace pptxPath slideNumber (fun rootDir slidePath _ ->
        adjustSlidePlaceholdersForLeftTree leftTreePanelPct rootDir slidePath |> ignore
    )

/// Unzips a PPTX, adjusts the two main placeholders on a slide so the vertical boundary between them moves.
/// The outside vertical edges stay the same, and the gap between the inner vertical edges also stays the same.
/// `leftPlaceholderWidthPct` is the percentage of the combined width of the two placeholders, excluding their gap,
/// that should be assigned to the left placeholder.
/// The main shapes are chosen as the best horizontally adjacent pair among non-title content placeholders and non-background pictures.
/// This is a heuristic that works for the default Pandoc two-column layouts, including text+image slides, but may not work for all layouts.
/// This function does nothing when no such adjacent pair can be found on the slide.
let adjustMainPlaceholders (pptxPath: string) (slideNumber: int) (leftPlaceholderWidthPct: int) : unit =
    updateSlideInPlace pptxPath slideNumber (fun rootDir slidePath _ ->
        adjustMainPlaceholdersInSlide leftPlaceholderWidthPct rootDir slidePath
    )

let addSlideImagesInPlace 
        (pictureDir: string) 
        (pictureFiles: string array) 
        (pptxPath: string)  
        (res: PreprocessResult ): unit =
    let tmpPath = Path.Combine(Path.GetTempPath(), "slide_image.png")
    let addImage (index:int) (slideNumber:int) (leftTreePanelPct: int) =
        if pictureFiles.Length = 0 then
                failwithf $"No JPG files found in directory: {pictureDir}. \
                    Please add some JPG images to this directory to make backgrounds and try again."
        let imagePath = pictureFiles.[index % pictureFiles.Length]
        shrinkSlidePlaceholdersForLeftTreeInPlace pptxPath slideNumber leftTreePanelPct
        SlideImage.makeLeftPanelSlidePng imagePath tmpPath leftTreePanelPct
        printfn "Adding image %s to slide %d" imagePath slideNumber
        addImageToSlideInPlace pptxPath tmpPath slideNumber
    (0, res.SlideMetadata)
    ||> List.fold (fun nextIndex (slideNumber, md) ->
        match md.Tree with
        | None -> nextIndex
        | Some tree when tree.Index.IsNone ->
            addImage nextIndex slideNumber (getWidthPct tree)
            nextIndex + 1
        | Some tree ->
            addImage tree.Index.Value slideNumber (getWidthPct tree)
            nextIndex + 1)
    |> ignore
    res.SlideMetadata
    |> List.iter (fun (slideNumber, md) ->
        match md.ColAdjust with
        | None -> ()
        | Some colAdjust ->
            adjustMainPlaceholders pptxPath slideNumber colAdjust)
    

        