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
          SoleMainTarget = sole
          TreePanelArea = treePanel }
    | OneColumn _ ->
        let title = applyTreeToTitle slideWidthEmu treeWidthPct inherited.TitleBounds
        let sole = applyTreeToMain slideWidthEmu treeWidthPct inherited.SoleMainBounds
        { TitleTarget = title
          LeftMainTarget = None
          RightMainTarget = None
          SoleMainTarget = sole
          TreePanelArea = treePanel }
    | TwoColumn _ ->
        let title0 = applyTreeToTitle slideWidthEmu treeWidthPct inherited.TitleBounds
        let left0 = applyTreeToMain slideWidthEmu treeWidthPct inherited.LeftMainBounds
        let right0 = applyTreeToMain slideWidthEmu treeWidthPct inherited.RightMainBounds
        let left1, right1 = applyColWidth slideMeta.ColAdjustWidthPct left0 right0
        let title2, left2, right2 = applyBig slideMeta.LhsBig slideMeta.RhsBig title0 left1 right1
        { TitleTarget = title2
          LeftMainTarget = left2
          RightMainTarget = right2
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
          SoleMainBounds = sole }
    | OneColumn _ ->
        let sole =
            allMainShapes
            |> List.sortBy (fun b -> b.X)
            |> List.tryHead
        { TitleBounds = titleBounds
          LeftMainBounds = None
          RightMainBounds = None
          SoleMainBounds = sole }
    | TwoColumn _ ->
        let sorted = allMainShapes |> List.sortBy (fun b -> b.X)
        match sorted with
        | l :: rest when not (List.isEmpty rest) ->
            let r = List.last sorted
            { TitleBounds = titleBounds
              LeftMainBounds = Some l
              RightMainBounds = Some r
              SoleMainBounds = None }
        | _ ->
            { TitleBounds = titleBounds
              LeftMainBounds = None
              RightMainBounds = None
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

/// Classifies a list of non-title, non-footer main shapes into Left / Right / Sole. The
/// list must be in document order (Pandoc's emission order = markdown order). For
/// two-column layouts we sort stably by horizontal centre, then assign first→Left and
/// last→Right; document order is the tiebreaker when two shapes share an X position.
/// This handles the Pandoc quirk where a `<p:graphicFrame>` table in the right column is
/// emitted with the same `idx=1` and bounds as the left text placeholder — sorting alone
/// can't distinguish them, so we fall back to the order they appear in the slide XML.
let private classifyMainShapes
    (layout: PlaceHolderLayout)
    (targets: PlaceholderTargets)
    (shapes: (XElement * ShapeBounds) list)
    : (XElement * ShapeBounds * ContentRegion) list =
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

let private mainTargetForRegion (targets: PlaceholderTargets) (region: ContentRegion) =
    match region with
    | Left -> targets.LeftMainTarget
    | Right -> targets.RightMainTarget
    | Sole -> targets.SoleMainTarget

let private isBigForRegion (slideMeta: SlideMeta) (region: ContentRegion) =
    match region with
    | Left -> slideMeta.LhsBig
    | Right -> slideMeta.RhsBig
    | Sole -> false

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

    // Group by region. When Pandoc emits more than one shape in the same column
    // (e.g. an RHS column containing a text placeholder above a mermaid pic),
    // every shape would otherwise receive the full region target and collapse on
    // top of each other. For multi-shape regions, build a per-shape sub-target:
    // pick up the metadata-driven X/Cx from `computeTargetBounds`, translate Y
    // by the region-Y delta, and keep Cy from Pandoc. This preserves Pandoc's
    // vertical stacking (text gets its natural body height, pic stays at its
    // aspect-fit height) while applying the new column width and any upward
    // expansion from lhsbig/rhsbig.
    let shapesByRegion =
        classified |> List.groupBy (fun (_, _, region) -> region)

    let shapeWithSubTarget : (XElement * ShapeBounds * TargetBounds * ContentRegion * bool) list =
        shapesByRegion
        |> List.collect (fun (region, members) ->
            match mainTargetForRegion targets region with
            | None -> []
            | Some target ->
                let isMulti = List.length members > 1
                let pandocTop = members |> List.map (fun (_, b, _) -> b.Y) |> List.min
                let yDelta = target.Y - pandocTop

                members
                |> List.map (fun (shape, bounds, _) ->
                    let subTarget =
                        if not isMulti then target
                        else
                            { X = target.X
                              Y = bounds.Y + yDelta
                              Cx = target.Cx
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

let private needsLayoutPass (slideMeta: SlideMeta) =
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
        if needsLayoutPass slideMeta then
            let slidePath = getSlidePath state.UnzipDir slideNumber
            if File.Exists slidePath then
                applyTargetBoundsInSlide state.UnzipDir slidePath md.Layout slideMeta)

    state
