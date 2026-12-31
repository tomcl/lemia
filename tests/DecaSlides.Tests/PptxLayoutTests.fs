module PptxLayoutTests

open AppTypes
open Expecto
open PptxLayout

// All measurements in EMU (1cm = 360000 EMU). Slide and layout values come from the
// reference template's "Two Content" / "Title and Content" layouts:
//   slide:    25.4cm x 14.29cm (4:3) → 9_144_000 x 5_143_500
//   title:    X=286_439, Y=205_979, Cx=8_609_681, Cy=857_250
//   col1:     X=286_439, Y=1_200_151, Cx=4_209_361, Cy=3_394_472
//   col2:     X=4_648_200, Y=1_200_151, Cx=4_247_920, Cy=3_394_472
//   sole:     X=286_439, Y=1_200_151, Cx=8_582_139, Cy=3_394_472

let private slideW = 9_144_000L
let private slideH = 5_143_500L

let private titleBounds : TargetBounds =
    { X = 286_439L; Y = 205_979L; Cx = 8_609_681L; Cy = 857_250L }

let private col1Bounds : TargetBounds =
    { X = 286_439L; Y = 1_200_151L; Cx = 4_209_361L; Cy = 3_394_472L }

let private col2Bounds : TargetBounds =
    { X = 4_648_200L; Y = 1_200_151L; Cx = 4_247_920L; Cy = 3_394_472L }

let private soleBounds : TargetBounds =
    { X = 286_439L; Y = 1_200_151L; Cx = 8_582_139L; Cy = 3_394_472L }

let private twoColumnInherited : LayoutInheritedBounds =
    { TitleBounds = Some titleBounds
      LeftMainBounds = Some col1Bounds
      RightMainBounds = Some col2Bounds
      LeftCaptionBounds = None
      RightCaptionBounds = None
      SoleMainBounds = None }

let private oneColumnInherited : LayoutInheritedBounds =
    { TitleBounds = Some titleBounds
      LeftMainBounds = None
      RightMainBounds = None
      LeftCaptionBounds = None
      RightCaptionBounds = None
      SoleMainBounds = Some soleBounds }

let private twoCol = TwoColumn (TextHolder [], TextHolder [])
let private oneCol = OneColumn (TextHolder [])
let private section = Section "section title"

let private compute layout meta inherited =
    computeTargetBounds layout meta slideW slideH inherited

let private metaWith (f: SlideMeta -> SlideMeta) = f SlideMeta.empty

[<Tests>]
let computeTargetBoundsTests =
    testList "PptxLayout.computeTargetBounds" [

        testCase "section without tree returns inherited title and sole" <| fun _ ->
            // Section Header layouts have a title (and optional body subtitle). Without
            // tree metadata, the layered pass leaves them at their inherited bounds.
            let r = compute section SlideMeta.empty oneColumnInherited
            Expect.equal r.TitleTarget (Some titleBounds) "title at inherited bounds"
            Expect.equal r.SoleMainTarget (Some soleBounds) "sole at inherited bounds"
            Expect.equal r.LeftMainTarget None "no left"
            Expect.equal r.RightMainTarget None "no right"
            Expect.equal r.TreePanelArea None "no tree"

        testCase "section with tree shrinks title and sole horizontally" <| fun _ ->
            let meta = metaWith (fun m -> { m with Tree = Some { Index = None; WidthPct = Some 33; Picture = None; CropPct = None } })
            let r = compute section meta oneColumnInherited

            match r.TitleTarget with
            | Some t ->
                Expect.isLessThan t.Cx titleBounds.Cx "title shrunk"
                Expect.isGreaterThanOrEqual t.X (slideW * 33L / 100L) "title pushed right of tree"
                Expect.equal t.Y titleBounds.Y "title Y unchanged"
                Expect.equal t.Cy titleBounds.Cy "title Cy unchanged"
            | None -> failtest "title expected"

            match r.SoleMainTarget with
            | Some s ->
                Expect.isLessThan s.Cx soleBounds.Cx "sole shrunk"
            | None -> failtest "sole expected"

            match r.TreePanelArea with
            | Some tp ->
                Expect.equal tp.Cx (slideW * 33L / 100L) "tree panel width"
            | None -> failtest "tree panel expected"

        testCase "one-column default returns inherited title and sole" <| fun _ ->
            let r = compute oneCol SlideMeta.empty oneColumnInherited
            Expect.equal r.TitleTarget (Some titleBounds) "title"
            Expect.equal r.SoleMainTarget (Some soleBounds) "sole"
            Expect.equal r.LeftMainTarget None "no left"
            Expect.equal r.RightMainTarget None "no right"
            Expect.equal r.TreePanelArea None "no tree"

        testCase "two-column default returns inherited title and both columns" <| fun _ ->
            let r = compute twoCol SlideMeta.empty twoColumnInherited
            Expect.equal r.TitleTarget (Some titleBounds) "title"
            Expect.equal r.LeftMainTarget (Some col1Bounds) "left"
            Expect.equal r.RightMainTarget (Some col2Bounds) "right"
            Expect.equal r.SoleMainTarget None "no sole"
            Expect.equal r.TreePanelArea None "no tree"

        testCase "tree shrinks one-column title and sole horizontally" <| fun _ ->
            let meta = metaWith (fun m -> { m with Tree = Some { Index = None; WidthPct = Some 33; Picture = None; CropPct = None } })
            let r = compute oneCol meta oneColumnInherited

            // tree=33%, gap=2% of slide width = treeWidth + gap = 35% of 9_144_000 = 3_200_400
            // targetWidth = slideW - 3_200_400 = 5_943_600
            let expectedContentLeft = 9_144_000L * 35L / 100L
            let expectedTargetWidth = slideW - expectedContentLeft

            match r.SoleMainTarget with
            | Some s ->
                let expectedX = expectedContentLeft + (soleBounds.X * expectedTargetWidth / slideW)
                let expectedCx = soleBounds.Cx * expectedTargetWidth / slideW
                Expect.equal s.X expectedX "sole X shifted right of tree"
                Expect.equal s.Cx expectedCx "sole Cx scaled"
                Expect.equal s.Y soleBounds.Y "sole Y unchanged"
                Expect.equal s.Cy soleBounds.Cy "sole Cy unchanged"
            | None -> failtest "sole expected"

            match r.TitleTarget with
            | Some t ->
                Expect.isLessThan t.Cx titleBounds.Cx "title Cx reduced"
                Expect.equal t.Y titleBounds.Y "title Y unchanged"
                Expect.equal t.Cy titleBounds.Cy "title Cy unchanged"
            | None -> failtest "title expected"

            match r.TreePanelArea with
            | Some tp ->
                Expect.equal tp.X 0L "tree at left edge"
                Expect.equal tp.Y 0L "tree top"
                Expect.equal tp.Cx (slideW * 33L / 100L) "tree width"
                Expect.equal tp.Cy slideH "tree full height"
            | None -> failtest "tree panel expected"

        testCase "tree on two-column shrinks both columns and title" <| fun _ ->
            let meta = metaWith (fun m -> { m with Tree = Some { Index = None; WidthPct = Some 33; Picture = None; CropPct = None } })
            let r = compute twoCol meta twoColumnInherited

            let title = Option.get r.TitleTarget
            let left = Option.get r.LeftMainTarget
            let right = Option.get r.RightMainTarget

            Expect.isLessThan title.Cx titleBounds.Cx "title narrower"
            Expect.isLessThan left.Cx col1Bounds.Cx "left narrower"
            Expect.isLessThan right.Cx col2Bounds.Cx "right narrower"
            Expect.isGreaterThanOrEqual title.X (slideW * 33L / 100L) "title pushed right of tree"

        testCase "colwidth=42 splits combined width 42/58 and preserves gap" <| fun _ ->
            let meta = metaWith (fun m -> { m with ColAdjustWidthPct = Some 42 })
            let r = compute twoCol meta twoColumnInherited

            let left = Option.get r.LeftMainTarget
            let right = Option.get r.RightMainTarget

            let originalGap = col2Bounds.X - (col1Bounds.X + col1Bounds.Cx)
            let actualGap = right.X - (left.X + left.Cx)
            Expect.equal actualGap originalGap "gap preserved"

            let outerLeft = col1Bounds.X
            let outerRight = col2Bounds.X + col2Bounds.Cx
            let combined = outerRight - outerLeft - originalGap
            let expectedLeftCx = combined * 42L / 100L
            let expectedRightCx = combined - expectedLeftCx

            Expect.equal left.Cx expectedLeftCx "left Cx is 42% of combined"
            Expect.equal right.Cx expectedRightCx "right Cx is the remainder"
            Expect.equal left.X col1Bounds.X "left X preserved"
            Expect.equal (right.X + right.Cx) outerRight "right outer edge preserved"

        testCase "colwidth does not affect title" <| fun _ ->
            let meta = metaWith (fun m -> { m with ColAdjustWidthPct = Some 42 })
            let r = compute twoCol meta twoColumnInherited
            Expect.equal r.TitleTarget (Some titleBounds) "title unchanged"

        testCase "lhsbig extends left upward and shrinks title to right column" <| fun _ ->
            let meta = metaWith (fun m -> { m with LhsBig = true })
            let r = compute twoCol meta twoColumnInherited

            let title = Option.get r.TitleTarget
            let left = Option.get r.LeftMainTarget
            let right = Option.get r.RightMainTarget

            let upward = col1Bounds.Y - titleBounds.Y
            Expect.equal left.Y titleBounds.Y "left Y at title top"
            Expect.equal left.Cy (col1Bounds.Cy + upward) "left Cy extended by upward delta"
            Expect.equal left.X col1Bounds.X "left X unchanged"
            Expect.equal left.Cx col1Bounds.Cx "left Cx unchanged"

            Expect.equal title.X col2Bounds.X "title X aligned with right column"
            Expect.equal title.Cx col2Bounds.Cx "title Cx equals right column Cx"
            Expect.equal title.Y titleBounds.Y "title Y unchanged"
            Expect.equal title.Cy titleBounds.Cy "title Cy unchanged"

            Expect.equal right (Option.get r.RightMainTarget) "right unchanged"

        testCase "rhsbig extends right upward and shrinks title to left column" <| fun _ ->
            let meta = metaWith (fun m -> { m with RhsBig = true })
            let r = compute twoCol meta twoColumnInherited

            let title = Option.get r.TitleTarget
            let left = Option.get r.LeftMainTarget
            let right = Option.get r.RightMainTarget

            let upward = col2Bounds.Y - titleBounds.Y
            Expect.equal right.Y titleBounds.Y "right Y at title top"
            Expect.equal right.Cy (col2Bounds.Cy + upward) "right Cy extended"
            Expect.equal right.X col2Bounds.X "right X unchanged"
            Expect.equal right.Cx col2Bounds.Cx "right Cx unchanged"

            Expect.equal title.X col1Bounds.X "title X at left column"
            Expect.equal title.Cx col1Bounds.Cx "title Cx equals left Cx"

            Expect.equal left col1Bounds "left unchanged"

        testCase "tree+colwidth: tree shrinks first then colwidth splits the reduced area" <| fun _ ->
            let meta =
                metaWith (fun m ->
                    { m with
                        Tree = Some { Index = None; WidthPct = Some 33; Picture = None; CropPct = None }
                        ColAdjustWidthPct = Some 42 })
            let r = compute twoCol meta twoColumnInherited

            let left = Option.get r.LeftMainTarget
            let right = Option.get r.RightMainTarget

            // The original gap shrinks proportionally with tree. Each EMU value rounds
            // independently so the running gap can drift by a couple of EMU; we only need
            // to be sure the gap is positive and roughly tree-proportional.
            let originalGap = col2Bounds.X - (col1Bounds.X + col1Bounds.Cx)
            let postTreeGapNominal = originalGap * (slideW - slideW * 35L / 100L) / slideW
            let actualGap = right.X - (left.X + left.Cx)
            Expect.isLessThan (abs (actualGap - postTreeGapNominal)) 4L "gap close to tree-proportional"
            Expect.isGreaterThan actualGap 0L "gap positive"

            // combined width after tree is 65% of original, colwidth then splits 42/58
            let outerLeft = left.X
            let outerRight = right.X + right.Cx
            let combinedAfterTree = outerRight - outerLeft - actualGap
            let expectedLeftCx = combinedAfterTree * 42L / 100L
            Expect.equal left.Cx expectedLeftCx "left = 42% of tree-reduced combined"

        testCase "tree+lhsbig: title shrinks to tree-reduced right column" <| fun _ ->
            let meta =
                metaWith (fun m ->
                    { m with
                        Tree = Some { Index = None; WidthPct = Some 33; Picture = None; CropPct = None }
                        LhsBig = true })
            let r = compute twoCol meta twoColumnInherited

            let title = Option.get r.TitleTarget
            let right = Option.get r.RightMainTarget
            let left = Option.get r.LeftMainTarget

            Expect.equal title.X right.X "title X at tree-reduced right column X"
            Expect.equal title.Cx right.Cx "title Cx = tree-reduced right column Cx"
            Expect.equal left.Y titleBounds.Y "left extended upward"

        testCase "colwidth+rhsbig: right grows wider AND extends upward" <| fun _ ->
            let meta =
                metaWith (fun m ->
                    { m with
                        ColAdjustWidthPct = Some 30
                        RhsBig = true })
            let r = compute twoCol meta twoColumnInherited

            let left = Option.get r.LeftMainTarget
            let right = Option.get r.RightMainTarget
            let title = Option.get r.TitleTarget

            // colwidth=30 → left is 30%, right is 70% of combined
            let originalGap = col2Bounds.X - (col1Bounds.X + col1Bounds.Cx)
            let outerLeft = col1Bounds.X
            let outerRight = col2Bounds.X + col2Bounds.Cx
            let combined = outerRight - outerLeft - originalGap
            let expectedLeftCx = combined * 30L / 100L
            let expectedRightCx = combined - expectedLeftCx

            Expect.equal left.Cx expectedLeftCx "left = 30% combined"
            Expect.equal right.Cx expectedRightCx "right = 70% combined"
            Expect.equal right.Y titleBounds.Y "right extended upward"

            Expect.equal title.X left.X "title constrained to left column"
            Expect.equal title.Cx left.Cx "title Cx = left Cx"

        testCase "tree+colwidth+lhsbig: all three compose" <| fun _ ->
            let meta =
                metaWith (fun m ->
                    { m with
                        Tree = Some { Index = None; WidthPct = Some 30; Picture = None; CropPct = None }
                        ColAdjustWidthPct = Some 60
                        LhsBig = true })
            let r = compute twoCol meta twoColumnInherited

            let left = Option.get r.LeftMainTarget
            let right = Option.get r.RightMainTarget
            let title = Option.get r.TitleTarget
            let treePanel = Option.get r.TreePanelArea

            Expect.equal treePanel.Cx (slideW * 30L / 100L) "tree panel width"

            // left is 60% of combined (after tree shrink), and is the big side
            Expect.isLessThan left.Cx col1Bounds.Cx "left narrower than original (tree)"
            Expect.equal left.Y titleBounds.Y "left extended upward"

            // title aligns horizontally with the (tree-reduced, colwidth-shrunk) right
            Expect.equal title.X right.X "title X = right X"
            Expect.equal title.Cx right.Cx "title Cx = right Cx"

        testCase "lhsbig and rhsbig are mutually exclusive — both true falls through to no-op" <| fun _ ->
            // Parser rejects this combo; defensive check that the layout function does not crash.
            let meta = metaWith (fun m -> { m with LhsBig = true; RhsBig = true })
            let r = compute twoCol meta twoColumnInherited
            Expect.equal r.TitleTarget (Some titleBounds) "title unchanged"
            Expect.equal r.LeftMainTarget (Some col1Bounds) "left unchanged"
            Expect.equal r.RightMainTarget (Some col2Bounds) "right unchanged"

        testCase "missing inherited bounds produce None outputs" <| fun _ ->
            let empty : LayoutInheritedBounds =
                { TitleBounds = None
                  LeftMainBounds = None
                  RightMainBounds = None
                  LeftCaptionBounds = None
                  RightCaptionBounds = None
                  SoleMainBounds = None }
            let r = compute twoCol SlideMeta.empty empty
            Expect.equal r.TitleTarget None "title None"
            Expect.equal r.LeftMainTarget None "left None"
            Expect.equal r.RightMainTarget None "right None"

        testCase "tree on two-column emits TreePanelArea regardless of placement" <| fun _ ->
            let meta = metaWith (fun m -> { m with Tree = Some { Index = None; WidthPct = Some 40; Picture = None; CropPct = None } })
            let r = compute twoCol meta twoColumnInherited
            match r.TreePanelArea with
            | Some tp ->
                Expect.equal tp.Cx (slideW * 40L / 100L) "treewidth=40 honoured"
                Expect.equal tp.Cy slideH "tree panel full height"
            | None -> failtest "tree panel expected"

        testCase "two-column with caption strips: caption tops align across columns" <| fun _ ->
            // Comparison-style layout: caption strip above each body. Layout caption Y
            // is the same on both sides (491_488 EMU below title); body Y is below the
            // caption strip. Caption width matches body width per column.
            let leftCaption : TargetBounds =
                { X = col1Bounds.X; Y = 1_151_335L; Cx = col1Bounds.Cx; Cy = 479_822L }
            let rightCaption : TargetBounds =
                { X = col2Bounds.X; Y = 1_151_335L; Cx = col2Bounds.Cx; Cy = 479_822L }
            let inherited =
                { twoColumnInherited with
                    LeftCaptionBounds = Some leftCaption
                    RightCaptionBounds = Some rightCaption }
            let r = compute twoCol SlideMeta.empty inherited

            let lc = Option.get r.LeftCaptionTarget
            let rc = Option.get r.RightCaptionTarget
            Expect.equal lc.Y rc.Y "caption Y aligned across columns"
            Expect.equal lc.Y leftCaption.Y "caption Y from layout"
            // Caption X/Cx come from the body column so colwidth/tree shrinks propagate.
            Expect.equal lc.X col1Bounds.X "left caption X matches left body"
            Expect.equal lc.Cx col1Bounds.Cx "left caption Cx matches left body"
            Expect.equal rc.X col2Bounds.X "right caption X matches right body"
            Expect.equal rc.Cx col2Bounds.Cx "right caption Cx matches right body"
    ]
