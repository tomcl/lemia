module PptxEditing

open System
open System.IO
open System.IO.Compression
open System.Xml.Linq
open DocumentFormat.OpenXml.Packaging
open DocumentFormat.OpenXml.Validation
open BuildTypes
open Utilities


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

type SlideImagePaths =
    { PictureDir: string
      TreeCacheDir: string }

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

let private setShapeVerticalBounds (shape: XElement) (y: int64) (cy: int64) =
    match tryGetTransform shape with
    | Some(off, ext) ->
        off.SetAttributeValue(XName.Get "y", y)
        ext.SetAttributeValue(XName.Get "cy", cy)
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

let private bottomStripPct = 12L

/// Extra gap between the tree image panel and the content region,
/// expressed as a percentage of the full slide width.
let private treeGapPct = 2L

let private isWhollyInBottomStrip (slideHeightEmu: int64) (bounds: ShapeBounds) =
    let stripTop = slideHeightEmu * (100L - bottomStripPct) / 100L
    bounds.Y >= stripTop && bounds.Y + bounds.Cy <= slideHeightEmu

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

let private tryGetOrCreateShapeProperties (shape: XElement) =
    match shape.Name.LocalName with
    | "sp" ->
        let spPr = shape.Element(xname pNs "spPr")

        if isNull spPr then
            let created = XElement(xname pNs "spPr")
            let nvSpPr = shape.Element(xname pNs "nvSpPr")

            if isNull nvSpPr then
                shape.AddFirst created
            else
                nvSpPr.AddAfterSelf created

            Some created
        else
            Some spPr
    | "pic" ->
        let spPr = shape.Element(xname pNs "spPr")

        if isNull spPr then
            let created = XElement(xname pNs "spPr")
            let nvPicPr = shape.Element(xname pNs "nvPicPr")

            if isNull nvPicPr then
                shape.AddFirst created
            else
                nvPicPr.AddAfterSelf created

            Some created
        else
            Some spPr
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

let private ensurePlaceholderTransformFromInheritance (sourceDocs: XDocument list) shape =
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

let private tryGetBoundsForLeftTreeAdjustment
    (slideWidthEmu: int64)
    (slideHeightEmu: int64)
    (inheritedTransformSources: XDocument list)
    (shape: XElement) =

    ensurePlaceholderTransformFromInheritance inheritedTransformSources shape |> ignore

    match tryGetShapeBounds shape with
    | Some bounds when isProbablyBackgroundPicture slideWidthEmu slideHeightEmu bounds -> None
    | Some bounds when isWhollyInBottomStrip slideHeightEmu bounds -> None
    | Some bounds -> Some bounds
    | None -> None

let private adjustShapeIntoRightRegion
    (targetLeft: int64)
    (slideWidth: int64)
    (targetWidth: int64)
    (bounds: ShapeBounds) =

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
            equalsIgnoreCase extAttr.Value extNoDot)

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
    let slideWidthEmu, slideHeightEmu = getSlideSizeEmu rootDir
    let inheritedTransformSources = getPlaceholderTransformSources slidePath
    let treeWidth = slideWidthEmu * int64 leftTreePanelPct / 100L
    let gap = slideWidthEmu * treeGapPct / 100L
    let reservedLeftWidth = treeWidth + gap
    let targetWidth = slideWidthEmu - reservedLeftWidth

    let candidates =
        slideDoc.Descendants(xname pNs "spTree")
        |> Seq.collect (fun spTree -> spTree.Descendants())
        |> Seq.filter (fun el ->
            match el.Name.LocalName with
            | "sp"
            | "pic"
            | "graphicFrame" -> true
            | _ -> false)
        |> Seq.choose (tryGetBoundsForLeftTreeAdjustment slideWidthEmu slideHeightEmu inheritedTransformSources)
        |> Seq.toList

    let changedCount =
        match candidates with
        | [] ->
            0
        | _ ->
            candidates
            |> Seq.sumBy (fun bounds ->
                if adjustShapeIntoRightRegion reservedLeftWidth slideWidthEmu targetWidth bounds then 1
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
        |> Seq.collect (fun spTree -> spTree.Descendants())
        |> Seq.filter (fun el ->
            match el.Name.LocalName with
            | "sp"
            | "pic"
            | "graphicFrame" -> true
            | _ -> false)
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

/// Returns true if a graphicFrame element contains an a:tbl (i.e. it is a table).
let private isTableGraphicFrame (shape: XElement) =
    shape.Name.LocalName = "graphicFrame" &&
    shape.Descendants(xname aNs "tbl") |> Seq.isEmpty |> not

/// Returns true if two bounds overlap vertically by at least minOverlap EMUs.
let private verticallyOverlaps (minOverlap: int64) (a: ShapeBounds) (b: ShapeBounds) =
    let overlapTop = max a.Y b.Y
    let overlapBot = min (a.Y + a.Cy) (b.Y + b.Cy)
    overlapBot - overlapTop >= minOverlap

/// Returns true if two bounds overlap horizontally (their X ranges intersect substantially).
let private horizontallyAligned (a: ShapeBounds) (b: ShapeBounds) =
    let overlapLeft = max a.X b.X
    let overlapRight = min (a.X + a.Cx) (b.X + b.Cx)
    let overlap = overlapRight - overlapLeft
    let minWidth = min a.Cx b.Cx
    // Require at least 50% of the narrower shape's width to overlap
    minWidth > 0L && overlap * 2L >= minWidth

/// Gap between a table repositioned above and the text placeholder moved below, as EMUs.
let private tableTextGapEmu = 72000L // ~0.08 inches

let private autoTableRowLineHeightEmu = 228600L
let private autoTableRowPaddingEmu = 90000L

let private estimateTableRowHeightEmu (row: XElement) =
    match tryGetInt64Attr "h" row with
    | Some h when h > 0L ->
        h
    | _ ->
        let paragraphCount =
            row.Elements(xname aNs "tc")
            |> Seq.map (fun cell ->
                cell.Descendants(xname aNs "p")
                |> Seq.length
                |> max 1)
            |> Seq.fold max 1

        int64 paragraphCount * autoTableRowLineHeightEmu + 2L * autoTableRowPaddingEmu

let private effectiveTableBottomEmu (shape: XElement) (bounds: ShapeBounds) =
    let tableHeight =
        shape.Descendants(xname aNs "tr")
        |> Seq.map estimateTableRowHeightEmu
        |> Seq.sum

    let effectiveHeight =
        if tableHeight > 0L then min tableHeight bounds.Cy else bounds.Cy

    bounds.Y + effectiveHeight

let private isMovableContentPlaceholder ph =
    match ph with
    | Some { Type = Some "title" }
    | Some { Type = Some "ctrTitle" }
    | Some { Type = Some "subTitle" }
    | Some { Type = Some "ftr" }
    | Some { Type = Some "sldNum" }
    | Some { Type = Some "dt" } -> false
    | Some _ -> true
    | None -> false

/// Fix overlapping table and text placeholders on a single slide.
/// When Pandoc generates a Comparison or Content-with-Caption layout, it sometimes
/// places an orphan graphicFrame (table) that overlaps a body/caption placeholder.
/// This function detects such collisions and moves the non-table placeholder below the table.
let private fixOverlappingTablePlaceholders (rootDir: string) (slidePath: string) =
    let slideDoc = XDocument.Load slidePath
    let slideWidthEmu, slideHeightEmu = getSlideSizeEmu rootDir
    let inheritedTransformSources = getPlaceholderTransformSources slidePath

    // Collect all shape-like elements with their bounds
    let allShapes =
        slideDoc.Descendants(xname pNs "spTree")
        |> Seq.collect (fun spTree -> spTree.Descendants())
        |> Seq.filter (fun el ->
            match el.Name.LocalName with
            | "sp" | "graphicFrame" -> true
            | _ -> false)
        |> Seq.toList

    // For each shape, get bounds (ensuring inherited transforms are materialised for placeholders)
    let shapesWithBounds =
        allShapes
        |> List.choose (fun shape ->
            ensurePlaceholderTransformFromInheritance inheritedTransformSources shape |> ignore
            tryGetShapeBounds shape
            |> Option.map (fun bounds -> shape, bounds))

    // Identify generated tables that overlap content placeholders.
    // Pandoc may still leave placeholder metadata on these table frames,
    // so placeholder presence alone is not enough to exclude them.
    let tables =
        shapesWithBounds
        |> List.filter (fun (shape, bounds) ->
            isTableGraphicFrame shape &&
            not (isProbablyBackgroundPicture slideWidthEmu slideHeightEmu bounds) &&
            not (isWhollyInBottomStrip slideHeightEmu bounds))

    // Identify slide text/content placeholders that might need moving.
    let spCandidates =
        shapesWithBounds
        |> List.filter (fun (shape, _) ->
            shape.Name.LocalName = "sp" &&
            isMovableContentPlaceholder (tryGetPlaceholderInfo shape))

    let mutable changed = false

    for (tableShape, tableBounds) in tables do
        let overlaps =
            spCandidates
            |> List.filter (fun (textShape, textBounds) ->
                horizontallyAligned tableBounds textBounds
                && verticallyOverlaps 1L tableBounds textBounds)

        match overlaps |> List.sortByDescending (fun (_, bounds) -> bounds.Y + bounds.Cy) with
        | [] ->
            ()
        | (textShape, textBounds) :: _ ->
            // Move the deepest overlapping text placeholder below the table,
            // shrinking it so its bottom edge stays fixed.
            let tableBottom = effectiveTableBottomEmu tableShape tableBounds
            let newTextY = tableBottom + tableTextGapEmu
            let maxBottom = slideHeightEmu * (100L - bottomStripPct) / 100L
            let textBottom = min (textBounds.Y + textBounds.Cy) maxBottom
            let newTextCy = max 1L (textBottom - newTextY)

            if newTextY < textBottom then
                setShapeVerticalBounds textShape newTextY newTextCy |> ignore
                changed <- true

    if changed then
        slideDoc.Save slidePath

    changed

let private unzipPptx (pptxPath: string) (unzipDirOpt: string option) =
    if not (File.Exists pptxPath) then
        failwithf "PPTX file not found: %s" pptxPath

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

let private updateSlideInPlace (pptxPath: string) (slideNumber: int) (update: string -> string -> string -> unit) (unzipDirOpt: string option) : string option =
    let unzipDir = unzipPptx pptxPath unzipDirOpt

    let slidePath = getSlidePath unzipDir slideNumber
    if not (File.Exists slidePath) then
        failwithf "Slide %d not found: %s" slideNumber slidePath

    let relsPath = getSlideRelsPath unzipDir slideNumber
    update unzipDir slidePath relsPath
    Some unzipDir

/// Re-zips a previously extracted PPTX archive when post-processing is complete.
let zipPptx (pptxPath: string) (unzipDirOpt: string option) : string option =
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

/// Validates a generated PPTX against the Open XML schema and fails with a concise summary when invalid.
let validatePptx (pptxPath: string) =
    if not (File.Exists pptxPath) then
        failwithf "PPTX file not found: %s" pptxPath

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
        failwithf "Generated PPTX failed Open XML validation: %s%s%s" pptxPath Environment.NewLine details



/// Ensures a PPTX is extracted, then adds an image to a given slide.
/// The image is inserted as a full-slide picture behind existing content.
let addImageToSlideInPlace (pptxPath: string) (imagePath: string) (slideNumber: int) (unzipDirOpt: string option) : string option =
    updateSlideInPlace pptxPath slideNumber (fun workDir slidePath relsPath ->
        let mediaFileName, _, ext = copyImageIntoMedia workDir imagePath
        ensureContentTypeDefault workDir ext

        let rId = addImageRelationship relsPath mediaFileName
        insertPictureIntoSlide slidePath rId mediaFileName
    ) unzipDirOpt

let shrinkSlidePlaceholdersForLeftTreeInPlace (pptxPath: string) (slideNumber: int) (leftTreePanelPct: int) (unzipDirOpt: string option) : string option =
    updateSlideInPlace pptxPath slideNumber (fun rootDir slidePath _ ->
        adjustSlidePlaceholdersForLeftTree leftTreePanelPct rootDir slidePath |> ignore
    ) unzipDirOpt

/// Fix overlapping table/text placeholders on a slide caused by Pandoc's PPTX writer.
let fixOverlappingTablePlaceholdersInPlace (pptxPath: string) (slideNumber: int) (unzipDirOpt: string option) : string option =
    updateSlideInPlace pptxPath slideNumber (fun rootDir slidePath _ ->
        fixOverlappingTablePlaceholders rootDir slidePath |> ignore
    ) unzipDirOpt

/// Fix overlapping table/text placeholders on all slides in a PPTX.
let fixAllOverlappingTablePlaceholders (pptxPath: string) (unzipDirOpt: string option) : string option =
    let unzipDir = unzipPptx pptxPath unzipDirOpt
    let slidesDir = Path.Combine(unzipDir, "ppt", "slides")

    if Directory.Exists slidesDir then
        let slideFiles =
            Directory.GetFiles(slidesDir, "slide*.xml", SearchOption.TopDirectoryOnly)
            |> Array.choose (fun path ->
                let name = Path.GetFileNameWithoutExtension path
                if startsWithIgnoreCase "slide" name then
                    match Int32.TryParse(name.Substring("slide".Length)) with
                    | true, n -> Some n
                    | _ -> None
                else
                    None)
            |> Array.sort

        let mutable anyFixed = false
        for slideNum in slideFiles do
            let slidePath = getSlidePath unzipDir slideNum
            if File.Exists slidePath then
                if fixOverlappingTablePlaceholders unzipDir slidePath then
                    printfn "Fixed overlapping table placeholders on slide %d" slideNum
                    anyFixed <- true

    Some unzipDir

/// Ensures a PPTX is extracted, then adjusts the two main placeholders on a slide so the vertical boundary between them moves.
/// The outside vertical edges stay the same, and the gap between the inner vertical edges also stays the same.
/// `leftPlaceholderWidthPct` is the percentage of the combined width of the two placeholders, excluding their gap,
/// that should be assigned to the left placeholder.
/// The main shapes are chosen as the best horizontally adjacent pair among non-title content placeholders and non-background pictures.
/// This is a heuristic that works for the default Pandoc two-column layouts, including text+image slides, but may not work for all layouts.
/// This function does nothing when no such adjacent pair can be found on the slide.
let adjustMainPlaceholders (pptxPath: string) (slideNumber: int) (leftPlaceholderWidthPct: int) (unzipDirOpt: string option) : string option =
    updateSlideInPlace pptxPath slideNumber (fun rootDir slidePath _ ->
        adjustMainPlaceholdersInSlide leftPlaceholderWidthPct rootDir slidePath
    ) unzipDirOpt

let advanceSlideImageState (state: SlideImageState) (slideMetadata: (int * SlideMetadata) list) =
    (state, slideMetadata)
    ||> List.fold (fun state (_slideNumber, md) ->
        let treeIndex = md.StartIndex |> Option.defaultValue state.TreeIndex

        match md.Tree with
        | None ->
            { state with TreeIndex = treeIndex }
        | Some _ ->
            { state with TreeIndex = treeIndex + 1 })

let addSlideImagesInPlace 
        (paths: SlideImagePaths) 
        (pictureFiles: string array) 
        (pptxPath: string)  
        (res: PreprocessResult )
        (state: SlideImageState) : SlideImageState =
    let treePaths: SlideImageRendering.TreeImagePaths =
        { CacheDir = paths.TreeCacheDir }

    let addImage (index:int) (slideNumber:int) (leftTreePanelPct: int) (unzipDirOpt: string option) =
        if pictureFiles.Length = 0 then
                failwithf $"No JPG files found in directory: {paths.PictureDir}. \
                    Please add some JPG images to this directory to make backgrounds and try again."
        let imagePath = pictureFiles.[index % pictureFiles.Length]
        let unzipDirOpt = shrinkSlidePlaceholdersForLeftTreeInPlace pptxPath slideNumber leftTreePanelPct unzipDirOpt
        let treePng = SlideImageRendering.getCachedLeftPanelSlidePng treePaths imagePath leftTreePanelPct
        printfn "Adding image %s to slide %d" imagePath slideNumber
        addImageToSlideInPlace pptxPath treePng slideNumber unzipDirOpt

    let state =
        ({| UnzipDirOpt = state.UnzipDirOpt; TreeIndex = state.TreeIndex |}, res.SlideMetadata)
        ||> List.fold (fun state (slideNumber, md) ->
            let treeIndex = md.StartIndex |> Option.defaultValue state.TreeIndex

            let unzipDirOpt, nextTreeIndex =
                match md.Tree with
                | None ->
                    state.UnzipDirOpt, treeIndex
                | Some tree ->
                    let imageIndex = tree.Index |> Option.defaultValue treeIndex
                    let unzipDirOpt = addImage imageIndex slideNumber (getWidthPct tree) state.UnzipDirOpt
                    unzipDirOpt, treeIndex + 1

            let unzipDirOpt =
                match md.ColAdjust with
                | None -> unzipDirOpt
                | Some colAdjust ->
                    adjustMainPlaceholders pptxPath slideNumber colAdjust unzipDirOpt

            {| UnzipDirOpt = unzipDirOpt; TreeIndex = nextTreeIndex |})

    { UnzipDirOpt = state.UnzipDirOpt
      TreeIndex = state.TreeIndex }
