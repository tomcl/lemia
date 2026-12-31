module PptxLayout

// Pure unified placeholder layout computation. Given a slide's layout type, metadata,
// slide size, and the layout-inherited bounds for title and main placeholders, returns
// the target bounds for the title, each main placeholder, and the optional tree-panel
// area. All metadata-driven layout adjustments (tree, treewidth, colwidth, lhsbig,
// rhsbig) flow through this single layered computation:
//
//   layout defaults  →  tree shrink  →  colwidth split  →  lhsbig/rhsbig
//
// Each layer is pure and order matters. Consumers (the post-Pandoc XML pass and the
// mermaid font-sizing path) read the same output, so layout decisions live in one place.
//
// The lower half of this module contains the post-Pandoc XML pass that reads inherited
// bounds, calls computeTargetBounds, and applies the targets to slide shapes. The pic
// branch reads each picture's intrinsic aspect (SVG via SlideSvg, raster via ImageSharp)
// to aspect-fit it inside its target.

open System
open System.IO
open System.Xml.Linq
open AppTypes
open DefaultParameters
open PptxHelpers
open SlideSvg
open Utilities

let private shrinkForTree
    (slideWidthEmu: int64)
    (treeWidthPct: int)
    (b: TargetBounds) : TargetBounds =
    let treeWidthEmu = slideWidthEmu * (int64 treeWidthPct) / 100L
    let gapEmu = slideWidthEmu * treeGapPct / 100L
    let contentLeft = treeWidthEmu + gapEmu
    let targetWidth = slideWidthEmu - contentLeft

    if targetWidth <= 0L then
        b
    else
        let newX = contentLeft + (b.X * targetWidth / slideWidthEmu)
        let newCx = max 1L (b.Cx * targetWidth / slideWidthEmu)
        { b with X = newX; Cx = newCx }

let private treePanelBounds
    (slideWidthEmu: int64)
    (slideHeightEmu: int64)
    (treeWidthPct: int) : TargetBounds =
    let treeWidthEmu = slideWidthEmu * (int64 treeWidthPct) / 100L
    { X = 0L
      Y = 0L
      Cx = treeWidthEmu
      Cy = slideHeightEmu }

let private applyTreeToTitle (slideWidthEmu: int64) (treeWidthPct: int option) (title: TargetBounds option) =
    match treeWidthPct, title with
    | Some pct, Some t -> Some (shrinkForTree slideWidthEmu pct t)
    | _ -> title

let private applyTreeToMain (slideWidthEmu: int64) (treeWidthPct: int option) (main: TargetBounds option) =
    match treeWidthPct, main with
    | Some pct, Some m -> Some (shrinkForTree slideWidthEmu pct m)
    | _ -> main

let private applyColWidth
    (colWidthPct: int option)
    (left: TargetBounds option)
    (right: TargetBounds option) : TargetBounds option * TargetBounds option =
    match colWidthPct, left, right with
    | Some pct, Some l, Some r when pct > 0 && pct < 100 ->
        let outerLeft = l.X
        let outerRight = r.X + r.Cx
        let gap = r.X - (l.X + l.Cx)
        let combinedWidth = outerRight - outerLeft - gap
        if combinedWidth <= 1L then
            left, right
        else
            let newLeftCx = combinedWidth * (int64 pct) / 100L |> max 1L |> min (combinedWidth - 1L)
            let newRightX = outerLeft + newLeftCx + gap
            let newRightCx = outerRight - newRightX
            Some { l with Cx = newLeftCx },
            Some { r with X = newRightX; Cx = newRightCx }
    | _ -> left, right

let private applyBig
    (lhsBig: bool)
    (rhsBig: bool)
    (title: TargetBounds option)
    (left: TargetBounds option)
    (right: TargetBounds option)
    : TargetBounds option * TargetBounds option * TargetBounds option =
    match lhsBig, rhsBig, title, left, right with
    | true, false, Some t, Some l, Some r ->
        let upward = l.Y - t.Y
        let newLeft = { l with Y = t.Y; Cy = l.Cy + upward }
        let newTitle = { t with X = r.X; Cx = r.Cx }
        Some newTitle, Some newLeft, Some r
    | false, true, Some t, Some l, Some r ->
        let upward = r.Y - t.Y
        let newRight = { r with Y = t.Y; Cy = r.Cy + upward }
        let newTitle = { t with X = l.X; Cx = l.Cx }
        Some newTitle, Some l, Some newRight
    | _ -> title, left, right

/// Caption targets share their column's X/Cx with the body but keep the layout's
/// caption Y/Cy. When the body has been expanded upward (lhsbig/rhsbig) past the
/// caption, the caption is dropped: combining big with captions doesn't have a
/// well-defined layout, so the slide falls back to body-only treatment.
let private captionTargetForBody
    (captionLayout: TargetBounds option)
    (bodyTarget: TargetBounds option) : TargetBounds option =
    match captionLayout, bodyTarget with
    | Some c, Some b when b.Y > c.Y ->
        Some { X = b.X; Y = c.Y; Cx = b.Cx; Cy = c.Cy }
    | _ ->
        None

/// Computes target bounds for title, main placeholders, and tree-panel area on one slide.
/// Pure: same inputs → same outputs, no I/O. Inputs:
///   - layout: from `PreprocessDeck` (which one-col / two-col / section the slide uses)
///   - slideMeta: per-slide metadata (tree, colwidth, lhsbig, rhsbig)
///   - slideWidthEmu / slideHeightEmu: from `presentation.xml`
///   - inherited: bounds read once from the slide's layout XML
let computeTargetBounds
    (layout: PlaceHolderLayout)
    (slideMeta: SlideMeta)
    (slideWidthEmu: int64)
    (slideHeightEmu: int64)
    (inherited: LayoutInheritedBounds)
    : PlaceholderTargets =

    let treeWidthPct =
        slideMeta.Tree
        |> Option.map (fun ts -> ts.WidthPct |> Option.defaultValue defaultTreeWidthPct)

    let treePanel =
        treeWidthPct
        |> Option.map (treePanelBounds slideWidthEmu slideHeightEmu)

    match layout with
    | Section _ ->
        // Section Header layouts have a title (and sometimes a subtitle body) positioned
        // across the slide. Tree is the only metadata that applies — colwidth, lhsbig,
        // rhsbig don't make sense here. Shrink title and any sole/body to the right of
        // the tree panel.
        let title = applyTreeToTitle slideWidthEmu treeWidthPct inherited.TitleBounds
        let sole = applyTreeToMain slideWidthEmu treeWidthPct inherited.SoleMainBounds
        { TitleTarget = title
          LeftMainTarget = None
          RightMainTarget = None
          LeftCaptionTarget = None
          RightCaptionTarget = None
          SoleMainTarget = sole
          TreePanelArea = treePanel }
    | OneColumn _ ->
        let title = applyTreeToTitle slideWidthEmu treeWidthPct inherited.TitleBounds
        let sole = applyTreeToMain slideWidthEmu treeWidthPct inherited.SoleMainBounds
        { TitleTarget = title
          LeftMainTarget = None
          RightMainTarget = None
          LeftCaptionTarget = None
          RightCaptionTarget = None
          SoleMainTarget = sole
          TreePanelArea = treePanel }
    | TwoColumn _ ->
        let title0 = applyTreeToTitle slideWidthEmu treeWidthPct inherited.TitleBounds
        let left0 = applyTreeToMain slideWidthEmu treeWidthPct inherited.LeftMainBounds
        let right0 = applyTreeToMain slideWidthEmu treeWidthPct inherited.RightMainBounds
        let left1, right1 = applyColWidth slideMeta.ColAdjustWidthPct left0 right0
        let title2, left2, right2 = applyBig slideMeta.LhsBig slideMeta.RhsBig title0 left1 right1
        let leftCaption = captionTargetForBody inherited.LeftCaptionBounds left2
        let rightCaption = captionTargetForBody inherited.RightCaptionBounds right2
        { TitleTarget = title2
          LeftMainTarget = left2
          RightMainTarget = right2
          LeftCaptionTarget = leftCaption
          RightCaptionTarget = rightCaption
          SoleMainTarget = None
          TreePanelArea = treePanel }

// ---------------------------------------------------------------------------
// XML application pass: read inherited bounds, run computeTargetBounds, apply.
// ---------------------------------------------------------------------------

let private contentShapeNames = set [ "sp"; "pic"; "graphicFrame" ]

let private toTargetBounds (b: ShapeBounds) : TargetBounds =
    { X = b.X; Y = b.Y; Cx = b.Cx; Cy = b.Cy }

let private isTitlePlaceholder (shape: XElement) =
    match tryGetPlaceholderInfo shape with
    | Some { Type = Some "title" }
    | Some { Type = Some "ctrTitle" } -> true
    | _ -> false

let private isFooterChromePlaceholder (shape: XElement) =
    match tryGetPlaceholderInfo shape with
    | Some { Type = Some "ftr" }
    | Some { Type = Some "sldNum" }
    | Some { Type = Some "dt" } -> true
    | _ -> false

/// Reads layout-inherited bounds for the title and main content placeholders. Uses the
/// first source doc (the layout) — master is consulted only as a fallback when the layout
/// lacks the placeholder. Two-column layouts give the two left-most/right-most main
/// content sps as Left/Right; one-column layouts give the single main as Sole.
let readLayoutInheritedBounds
    (layout: PlaceHolderLayout)
    (sourceDocs: XDocument list)
    : LayoutInheritedBounds =

    let allMainShapes =
        sourceDocs
        |> List.collect (fun doc ->
            doc.Descendants(xname pNs "sp")
            |> Seq.choose (fun sp ->
                let info = tryGetPlaceholderInfo sp
                if isTitlePlaceholder sp || isFooterChromePlaceholder sp then None
                elif info |> Option.exists (fun i -> i.Type = Some "subTitle") then None
                else
                    match info, tryGetShapeBounds sp with
                    | Some _, Some bounds -> Some (toTargetBounds bounds)
                    | _ -> None)
            |> Seq.toList)

    let titleBounds =
        sourceDocs
        |> List.tryPick (fun doc ->
            doc.Descendants(xname pNs "sp")
            |> Seq.tryPick (fun sp ->
                if isTitlePlaceholder sp then
                    tryGetShapeBounds sp |> Option.map toTargetBounds
                else None))

    match layout with
    | Section _ ->
        // Section Header layouts may carry a body subtitle alongside the title; treat it
        // like a one-column "sole" placeholder for tree-shrink purposes.
        let sole =
            allMainShapes
            |> List.sortBy (fun b -> b.X)
            |> List.tryHead
        { TitleBounds = titleBounds
          LeftMainBounds = None
          RightMainBounds = None
          LeftCaptionBounds = None
          RightCaptionBounds = None
          SoleMainBounds = sole }
    | OneColumn _ ->
        let sole =
            allMainShapes
            |> List.sortBy (fun b -> b.X)
            |> List.tryHead
        { TitleBounds = titleBounds
          LeftMainBounds = None
          RightMainBounds = None
          LeftCaptionBounds = None
          RightCaptionBounds = None
          SoleMainBounds = sole }
    | TwoColumn _ ->
        // Group main placeholders into columns by horizontal centre, then within each
        // column distinguish the body (largest Cy — the tall content slot) from an
        // optional caption strip (smaller Cy, sitting above the body in the layout).
        // This handles both the plain "Two Content" layout (one body per column) and
        // the "Comparison" layout (caption + body per column).
        let columns =
            allMainShapes
            |> List.groupBy (fun b -> b.X + b.Cx / 2L)
            |> List.sortBy fst
            |> List.map snd

        let pickCaptionAndBody (members: TargetBounds list) =
            match members |> List.sortByDescending (fun b -> b.Cy) with
            | [] -> None, None
            | [ only ] -> None, Some only
            | body :: rest ->
                let captionCandidate =
                    rest
                    |> List.filter (fun c -> c.Y < body.Y && c.Cy < body.Cy)
                    |> List.sortBy (fun c -> c.Y)
                    |> List.tryHead
                captionCandidate, Some body

        match columns with
        | leftCol :: _ when columns.Length >= 2 ->
            let rightCol = List.last columns
            let leftCaption, leftBody = pickCaptionAndBody leftCol
            let rightCaption, rightBody = pickCaptionAndBody rightCol
            { TitleBounds = titleBounds
              LeftMainBounds = leftBody
              RightMainBounds = rightBody
              LeftCaptionBounds = leftCaption
              RightCaptionBounds = rightCaption
              SoleMainBounds = None }
        | _ ->
            { TitleBounds = titleBounds
              LeftMainBounds = None
              RightMainBounds = None
              LeftCaptionBounds = None
              RightCaptionBounds = None
              SoleMainBounds = None }

let private slideRelsPath (slidePath: string) =
    let dir = Path.GetDirectoryName slidePath
    let fileName = Path.GetFileName slidePath
    Path.Combine(dir, "_rels", fileName + ".rels")

/// Resolves a `<a:blip r:embed="rIdN">` relationship to the absolute path of the media
/// file inside the unzipped pptx tree, so the new pass can read the intrinsic aspect.
let private tryResolveMediaPath (slidePath: string) (rId: string) : string option =
    let relsPath = slideRelsPath slidePath
    if not (File.Exists relsPath) then None
    else
        try
            let relsDoc = XDocument.Load relsPath
            let relNs = XNamespace.Get "http://schemas.openxmlformats.org/package/2006/relationships"
            relsDoc.Root.Elements(xname relNs "Relationship")
            |> Seq.tryPick (fun rel ->
                let idAttr = rel.Attribute(XName.Get "Id")
                if isNull idAttr || idAttr.Value <> rId then None
                else
                    let typeAttr = rel.Attribute(XName.Get "Type")
                    let targetAttr = rel.Attribute(XName.Get "Target")
                    if isNull typeAttr || isNull targetAttr then None
                    elif not (typeAttr.Value.Contains "image") then None
                    else
                        let target = targetAttr.Value.Replace('/', Path.DirectorySeparatorChar)
                        Some (Path.GetFullPath(Path.Combine(Path.GetDirectoryName slidePath, target))))
        with _ -> None

let private picRId (pic: XElement) : string option =
    pic.Descendants(xname aNs "blip")
    |> Seq.tryPick (fun blip ->
        let attr = blip.Attribute(xname (XNamespace.Get "http://schemas.openxmlformats.org/officeDocument/2006/relationships") "embed")
        if isNull attr then None else Some attr.Value)

/// Reads the intrinsic aspect ratio (W/H) of an image file. SVG via the existing helper;
/// raster (png/jpg/gif/...) via SixLabors.ImageSharp's header-only `Identify`.
let private tryReadImageAspect (mediaPath: string) : float option =
    if not (File.Exists mediaPath) then None
    else
        try
            let ext = Path.GetExtension(mediaPath).ToLowerInvariant()
            if ext = ".svg" then
                let svgText = File.ReadAllText mediaPath
                let size = svgViewportSize svgText
                if size.Y > 0.0 then Some (size.X / size.Y) else None
            else
                let info = SixLabors.ImageSharp.Image.Identify(mediaPath)
                if isNull info then None
                elif info.Height > 0 then Some (float info.Width / float info.Height)
                else None
        with _ -> None

let private setBoundsIfChanged (shape: XElement) (target: TargetBounds) (current: ShapeBounds) =
    let mutable changed = false
    if current.X <> target.X || current.Cx <> target.Cx then
        if setShapeHorizontalBounds shape target.X target.Cx then changed <- true
    if current.Y <> target.Y || current.Cy <> target.Cy then
        if setShapeVerticalBounds shape target.Y target.Cy then changed <- true
    changed

/// Aspect-preserving max-fit of a pic into its target, with positioning rule applied.
/// The pic is sized to fill the target as much as possible while preserving its intrinsic
/// aspect ratio — the dimension that underfits is padded with slide background. Vertical
/// positioning differs by region: regular columns put the pic at the column top (with
/// whitespace below); big columns centre the pic in the enlarged area.
let private fitPicToTarget
    (target: TargetBounds)
    (isBigSide: bool)
    (imgAspect: float) : TargetBounds =

    let availAspect =
        if target.Cy > 0L then float target.Cx / float target.Cy else imgAspect

    let newCx, newCy =
        if availAspect >= imgAspect then
            // target wider than image — fit by height, pad horizontally
            let cy = max 1L target.Cy
            let cx = max 1L (int64 (System.Math.Round(float cy * imgAspect)))
            cx, cy
        else
            // target taller than image — fit by width, pad vertically
            let cx = max 1L target.Cx
            let cy = max 1L (int64 (System.Math.Round(float cx / imgAspect)))
            cx, cy

    let newX = target.X + (target.Cx - newCx) / 2L
    let newY =
        if isBigSide then
            target.Y + (target.Cy - newCy) / 2L
        else
            target.Y

    { X = newX; Y = newY; Cx = newCx; Cy = newCy }

/// Within a single column, distinguish a caption sp from a main body shape. The caption
/// pattern is one `<p:sp>` plus one `<p:graphicFrame>` (table) — Pandoc emits this for
/// markdown that has paragraph(s) followed by a table. We accept either document order:
/// `fixOverlappingTablePlaceholders` may have moved the sp below the graphicFrame before
/// this pass sees the slide.
let private assignSlotsWithinRegion
    (members: (XElement * ShapeBounds * ContentRegion) list)
    : (XElement * ShapeBounds * ContentRegion * ContentSlot) list =
    let isSp (s: XElement) = s.Name.LocalName = "sp"
    let isGraphicFrame (s: XElement) = s.Name.LocalName = "graphicFrame"
    match members with
    | [ (a, ab, region); (b, bb, _) ] when isSp a && isGraphicFrame b ->
        [ (a, ab, region, TopCaption); (b, bb, region, MainBody) ]
    | [ (a, ab, region); (b, bb, _) ] when isGraphicFrame a && isSp b ->
        [ (a, ab, region, MainBody); (b, bb, region, TopCaption) ]
    | _ ->
        members |> List.map (fun (s, b, r) -> (s, b, r, MainBody))

/// Classifies a list of non-title, non-footer main shapes into Left / Right / Sole and a
/// per-shape `ContentSlot`. The list must be in document order. For two-column layouts we
/// sort stably by horizontal centre, then assign first→Left and last→Right; document
/// order is the tiebreaker when two shapes share an X position.
/// Within each region, an `sp` + `graphicFrame` pair is split into a caption slot and a
/// body slot — captions inherit the layout's caption strip target, the body inherits the
/// main-body target, so the two columns end up vertically aligned.
let private classifyMainShapes
    (layout: PlaceHolderLayout)
    (targets: PlaceholderTargets)
    (shapes: (XElement * ShapeBounds) list)
    : (XElement * ShapeBounds * ContentRegion * ContentSlot) list =
    let regionTagged : (XElement * ShapeBounds * ContentRegion) list =
        match layout with
        | Section _ ->
            shapes |> List.map (fun (s, b) -> (s, b, Sole))
        | OneColumn _ ->
            shapes |> List.map (fun (s, b) -> (s, b, Sole))
        | TwoColumn _ ->
            let withIndex = shapes |> List.mapi (fun i (s, b) -> (i, s, b))
            let sorted = withIndex |> List.sortBy (fun (i, _, b) -> b.X + b.Cx / 2L, i)
            let count = List.length sorted
            match count with
            | 0 -> []
            | 1 ->
                let _, s, b = sorted.[0]
                let region =
                    match targets.LeftMainTarget, targets.RightMainTarget with
                    | Some l, Some r ->
                        let dividerX = (l.X + l.Cx + r.X) / 2L
                        let centre = b.X + b.Cx / 2L
                        if centre < dividerX then Left else Right
                    | Some _, None -> Left
                    | None, Some _ -> Right
                    | None, None -> Left
                [ (s, b, region) ]
            | _ ->
                let dividerX =
                    match targets.LeftMainTarget, targets.RightMainTarget with
                    | Some l, Some r -> (l.X + l.Cx + r.X) / 2L
                    | _ -> System.Int64.MaxValue
                sorted
                |> List.mapi (fun rank (_, s, b) ->
                    let region =
                        if rank = 0 then Left
                        elif rank = count - 1 then Right
                        else
                            let centre = b.X + b.Cx / 2L
                            if centre < dividerX then Left else Right
                    (s, b, region))
                // restore document order so doc-order ties are predictable downstream
                |> List.sortBy (fun (s, _, _) ->
                    shapes |> List.findIndex (fun (s', _) -> obj.ReferenceEquals(s, s')))

    regionTagged
    |> List.groupBy (fun (_, _, region) -> region)
    // process each region independently, then concatenate. The outer order is not
    // important since the caller groups by region before applying targets.
    |> List.collect (fun (_, members) -> assignSlotsWithinRegion members)

let private mainTargetForRegion (targets: PlaceholderTargets) (region: ContentRegion) =
    match region with
    | Left -> targets.LeftMainTarget
    | Right -> targets.RightMainTarget
    | Sole -> targets.SoleMainTarget

let private captionTargetForRegion (targets: PlaceholderTargets) (region: ContentRegion) =
    match region with
    | Left -> targets.LeftCaptionTarget
    | Right -> targets.RightCaptionTarget
    | Sole -> None

let private isBigForRegion (slideMeta: SlideMeta) (region: ContentRegion) =
    match region with
    | Left -> slideMeta.LhsBig
    | Right -> slideMeta.RhsBig
    | Sole -> false

/// Visual gap inserted between an expanded caption strip's bottom edge and the body
/// shape (table) below it. Matches `PptxTables.tableTextGapEmu` so a caption-strip +
/// table combination looks the same as the manually-corrected overlap layout.
let private captionToBodyGapEmu = 72000L

let private applyTargetBoundsInSlide
    (rootDir: string)
    (slidePath: string)
    (layout: PlaceHolderLayout)
    (slideMeta: SlideMeta) =

    let slideDoc = XDocument.Load slidePath
    let slideWidthEmu, slideHeightEmu = getSlideSizeEmu rootDir
    let inheritedSources = getPlaceholderTransformSources slidePath
    let inherited = readLayoutInheritedBounds layout inheritedSources
    let targets = computeTargetBounds layout slideMeta slideWidthEmu slideHeightEmu inherited

    let mutable changed = false

    let shapes = slideShapeElements contentShapeNames slideDoc |> Seq.toList

    // Pass 1: prepare all shapes (materialise inherited transforms) and split into
    // title vs main-content. Footer-chrome and background pics are filtered out.
    let mutable mainShapes : (XElement * ShapeBounds) list = []

    for shape in shapes do
        ensurePlaceholderTransformFromInheritance inheritedSources shape |> ignore
        match tryGetShapeBounds shape with
        | None -> ()
        | Some bounds ->
            if isProbablyBackgroundPicture slideWidthEmu slideHeightEmu bounds then ()
            elif isWhollyInBottomStrip slideHeightEmu bounds then ()
            elif isFooterChromePlaceholder shape then ()
            elif isTitlePlaceholder shape then
                match targets.TitleTarget with
                | Some t -> if setBoundsIfChanged shape t bounds then changed <- true
                | None -> ()
            else
                mainShapes <- (shape, bounds) :: mainShapes

    // Restore document order — `mainShapes` was prepended.
    let mainShapesInOrder = List.rev mainShapes

    // Pass 2: classify mains as a group (so doc order can break ties when two shapes
    // share an X position — Pandoc's table-in-right-column quirk emits two shapes at
    // identical bounds), then apply targets.
    let classified = classifyMainShapes layout targets mainShapesInOrder

    // Group by region and assign each shape its sub-target. Three cases per region:
    //
    //  1. Caption-and-body pattern (one `sp` + one `graphicFrame`): the sp goes to the
    //     caption strip target, expanded vertically to fill the gap up to the body
    //     target's top (minus a small visual gap). The graphicFrame goes to the full
    //     body target. This produces caption-tops aligned across columns and body-tops
    //     aligned across columns, regardless of where Pandoc placed each shape.
    //
    //  2. Multi-shape region without a caption pattern (e.g. text + mermaid pic): keep
    //     the existing sub-target logic — same X/Cx as the body target, translate Y by
    //     a region-wide delta, preserve Pandoc's per-shape Cy. This preserves vertical
    //     stacking when the slide intentionally has more than one body element.
    //
    //  3. Single-shape region: the shape gets the full body target.
    let shapeWithSubTarget : (XElement * ShapeBounds * TargetBounds * ContentRegion * bool) list =
        classified
        |> List.groupBy (fun (_, _, region, _) -> region)
        |> List.collect (fun (region, members) ->
            match mainTargetForRegion targets region with
            | None -> []
            | Some bodyTarget ->
                let captionMember =
                    members
                    |> List.tryFind (fun (_, _, _, slot) -> slot = TopCaption)

                match captionMember, captionTargetForRegion targets region with
                | Some _, Some captionTargetLayout ->
                    let captionMaxBottom = bodyTarget.Y - captionToBodyGapEmu
                    let captionCy = max 1L (captionMaxBottom - captionTargetLayout.Y)
                    let captionTarget = { captionTargetLayout with Cy = captionCy }
                    members
                    |> List.map (fun (shape, bounds, _, slot) ->
                        let chosen =
                            match slot with
                            | TopCaption -> captionTarget
                            | MainBody -> bodyTarget
                        (shape, bounds, chosen, region, false))
                | _ ->
                    let isMulti = List.length members > 1
                    let pandocTop = members |> List.map (fun (_, b, _, _) -> b.Y) |> List.min
                    let yDelta = bodyTarget.Y - pandocTop

                    members
                    |> List.map (fun (shape, bounds, _, _) ->
                        let subTarget =
                            if not isMulti then bodyTarget
                            else
                                { X = bodyTarget.X
                                  Y = bounds.Y + yDelta
                                  Cx = bodyTarget.Cx
                                  Cy = bounds.Cy }
                        (shape, bounds, subTarget, region, isMulti)))

    for (shape, bounds, subTarget, region, isMulti) in shapeWithSubTarget do
        // `isBig` opens the region upward when lhsbig/rhsbig is set. For multi-shape
        // regions the sub-target already encodes proportional vertical placement, so
        // disable the big-side centering — otherwise pics would be re-centered inside
        // their proportional slot and lose the stacking.
        let isBig = (not isMulti) && isBigForRegion slideMeta region
        if shape.Name.LocalName = "pic" then
            let aspectOpt =
                picRId shape
                |> Option.bind (tryResolveMediaPath slidePath)
                |> Option.bind tryReadImageAspect
            match aspectOpt with
            | Some imgAspect ->
                let fitted = fitPicToTarget subTarget isBig imgAspect
                if setBoundsIfChanged shape fitted bounds then changed <- true
            | None ->
                if setBoundsIfChanged shape subTarget bounds then changed <- true
        else
            if setBoundsIfChanged shape subTarget bounds then changed <- true
            if isTableGraphicFrameShape shape && bounds.Cx <> subTarget.Cx then
                if PptxTables.scaleTableColumnsForWidthChange shape bounds.Cx subTarget.Cx then
                    changed <- true

    if changed then slideDoc.Save slidePath

let private needsLayoutPass (layout: PlaceHolderLayout) (slideMeta: SlideMeta) =
    match layout with
    // pictures still need their aspect ratio
    | _ when AppHelpers.layoutNeedsStacking layout -> true
    // Always run for two-column slides so caption strips above tables get aligned
    // across columns even when no other layout metadata is set. The pass is a
    // structural identity for plain two-column slides where Pandoc already placed
    // shapes at their inherited bounds, since `setBoundsIfChanged` skips no-op writes.
    | TwoColumn _ -> true
    | _ ->
        slideMeta.Tree.IsSome
        || slideMeta.ColAdjustWidthPct.IsSome
        || slideMeta.LhsBig
        || slideMeta.RhsBig

/// Post-Pandoc pass that owns metadata-driven main-placeholder layout. For each output
/// slide whose resolved metadata includes `tree`, `colwidth`, `lhsbig`, or `rhsbig`,
/// runs the layered target-bounds computation and applies it to the slide XML. Pic
/// shapes are aspect-fitted (intrinsic image aspect read on demand); text and table
/// placeholders are set to target bounds, with table columns rescaled when the width
/// changes. Replaces `adjustMainPlaceholdersInSlide` (colwidth),
/// `adjustSlidePlaceholdersForLeftTree` (tree shrink), and the placeholder-mutation
/// half of `applyBigPlaceholderInSlide`.
let applyTargetBoundsInAllSlides (state: PresentationPostProcessState) =
    let slideMdMap =
        state.SourceData.ResolvedSlideData
        |> Map.ofList

    slideMdMap
    |> Map.iter (fun slideNumber md ->
        let slideMeta = md.SlideMeta |> Option.defaultValue SlideMeta.empty
        if needsLayoutPass md.Layout slideMeta then
            let slidePath = getSlidePath state.UnzipDir slideNumber
            if File.Exists slidePath then
                applyTargetBoundsInSlide state.UnzipDir slidePath md.Layout slideMeta)

    state

/// Returns `(captionSp, bodyShape)` pairs detected on a slide — one such pair per column
/// that has exactly one `<p:sp>` plus one `<p:graphicFrame>` (Pandoc's caption + table
/// emission). Used by font-sizing to apply caption-specific font sizes, to skip caption
/// placeholders in autosize, and by the caption-content-fit pass to grow caption Cy.
/// Materialises layout-inherited transforms before reading bounds. Order doesn't matter
/// — we survive the table-overlap fix that may have moved the sp below the graphicFrame.
let getCaptionAndBodyPairs (slideDoc: XDocument) (inheritedSources: XDocument list) =
    let allMains =
        slideShapeElements contentShapeNames slideDoc
        |> Seq.choose (fun shape ->
            ensurePlaceholderTransformFromInheritance inheritedSources shape |> ignore
            match tryGetShapeBounds shape with
            | Some bounds ->
                if isFooterChromePlaceholder shape || isTitlePlaceholder shape then None
                else Some (shape, bounds)
            | None -> None)
        |> Seq.toList

    allMains
    |> List.groupBy (fun (_, b) -> b.X + b.Cx / 2L)
    |> List.choose (fun (_, members) ->
        let sps = members |> List.filter (fun (s, _) -> s.Name.LocalName = "sp")
        let frames = members |> List.filter (fun (s, _) -> s.Name.LocalName = "graphicFrame")
        match sps, frames with
        | [ (sp, spBounds) ], [ (gf, gfBounds) ] -> Some (sp, spBounds, gf, gfBounds)
        | _ -> None)

/// Convenience: just the caption sps (drops the body half of each pair). Used by the
/// font-sizing pass to identify which placeholders should receive caption-specific sizing.
let getCaptionShapes (slideDoc: XDocument) (inheritedSources: XDocument list) =
    getCaptionAndBodyPairs slideDoc inheritedSources
    |> List.map (fun (sp, _, _, _) -> sp)
