module AppTypes

// Central type hub: domain records and discriminated unions used across the build pipeline
// (`SlideMeta`, `Deck`, `DeckMetaData`, `ParsedSlide`, the various path records,
// `PresentationPostProcessState`, etc.) plus per-type companion modules with constructors
// and small helpers (`module SlideMeta`, `module DeckMetaData`, ...). Always opened with
// `open AppTypes` at the top of any module that touches the domain — never qualified at
// call sites.

open System
open System.Xml.Linq

/// Paths to externally installed tools used by the build pipeline.
type ToolPaths =
    { PandocExe: string
      MmdcCmd: string
      MermaidBrowserExe: string option }

/// Paths used when exporting `.pptx` figure sources into PNG assets.
type PptFigurePaths =
    { PptxTempDir: string
      PptxLecturesDir: string
      PptxAssetsDir: string }

/// Paths used when generating Mermaid diagram assets.
type MermaidPaths =
    { MermaidTempDir: string
      MermaidLecturesDir: string
      MermaidAssetsDir: string }

type NamedImagePaths =
    { LecturesDir: string
      AssetsDir: string }

/// Paths used when converting lecture markdown sources into presentations.
type PresentationPaths =
    { RepoRoot: string
      TempDir: string
      PictureDir: string
      AssetsDir: string
      AssetCacheDir: string
      LecturesDir: string
      OutDir: string
      ReferenceTemplate: string }


type XYSize = { X: float; Y: float }
    with static member toXYSize (x: float, y: float) = { X = x; Y = y }

/// Rectangular bounds in EMU (English Metric Units, 914400 per inch / 360000 per cm).
/// Used for placeholder/pic target bounds in pure layout calculations.
type TargetBounds =
    { X: int64
      Y: int64
      Cx: int64
      Cy: int64 }

/// Layout-inherited bounds for a slide's title and main content placeholders, read once
/// from `inheritedTransformSources`. Feeds the unified placeholder layout pass.
type LayoutInheritedBounds =
    { TitleBounds: TargetBounds option
      /// Left main content body (the tall placeholder) for two-column layouts.
      LeftMainBounds: TargetBounds option
      /// Right main content body (the tall placeholder) for two-column layouts.
      RightMainBounds: TargetBounds option
      /// Left top-of-column caption strip (small placeholder above `LeftMainBounds`),
      /// only present in Comparison-style layouts that ship two body slots per column.
      LeftCaptionBounds: TargetBounds option
      /// Right top-of-column caption strip, paired with `RightMainBounds`.
      RightCaptionBounds: TargetBounds option
      /// Sole main content (e.g., `idx=1` of "Title and Content") for one-column layouts.
      SoleMainBounds: TargetBounds option }

/// Output of the unified placeholder layout pass. Each field is the post-metadata target
/// bounds for the corresponding shape; `None` means the slide has no such shape (e.g., a
/// `Section` slide returns all-None).
type PlaceholderTargets =
    { TitleTarget: TargetBounds option
      LeftMainTarget: TargetBounds option
      RightMainTarget: TargetBounds option
      /// Caption strip target above the left body, present when the slide uses a
      /// caption + body pattern in its left column.
      LeftCaptionTarget: TargetBounds option
      /// Caption strip target above the right body.
      RightCaptionTarget: TargetBounds option
      SoleMainTarget: TargetBounds option
      /// Bounds for the left-edge tree-panel pic when `tree` metadata is set.
      TreePanelArea: TargetBounds option }

/// Within a column, distinguishes the small caption-strip slot from the main body slot.
/// Used by the placeholder-layout XML pass when a column has both a caption sp and a
/// table/body shape.
type ContentSlot =
    | MainBody
    | TopCaption


type FigureRenderPaths =
    { PptxPath: string
      WorkDir: string
      OutDir: string }

type RenderOptions =
    { RenderSize: XYSize
      WhiteThreshold: byte
      TrimPaddingPixels: int }


type ScreenSizes = {
    /// The width of the screen in pixels.
    ScreenSize: XYSize
    OneColHolderSize: XYSize
    TwoColHolderSize: XYSize
    ScreenPixelWidth: int
    }




type TreeSpec =
    { Index: int option
      WidthPct: int option
      /// File name, without its extension, of the picture for this slide.
      Picture: string option
      /// How the picture is made to fit the panel: 0 changes its shape, 100 crops it.
      CropPct: int option }


type TableCol =
    { TableIndex: int
      ColIndex: int
      ColAdjust: int }

type TableWidth =
    { TableIndex: int
      WidthAdjust: int }


type ContentRegion =
    | Sole
    | Left
    | Right


type SlidePosition =
    { SectionslidesBefore: int
      TitleText: string option }

type SlideMeta = {
    Tree : TreeSpec option;
    ColAdjustWidthPct: int option
    StartIndex: int option
    TableFontSize: int option
    TextFontSize: int option
    CodeFontSize: int option
    /// Per-slide override for the font size used in caption placeholders (small text
    /// strips above tables in two-column "comparison" slides).
    CaptionFontSize: int option
    FontAdjustPct: int option
    FontAdjustLHSPct: int option
    FontAdjustRHSPct: int option
    LineHeight: float option
    ParagraphSpace: float option
    BulletSpace: float option
    MermaidFontSize: int option
    MermaidMinFontSize: int option
    MermaidMaxFontSize: int option
    /// Multiplier (in percent) applied to the autosize-chosen wrappingWidth.
    /// 100 = use heuristic value as-is; 50 = halve; 200 = double. Forces pass 2 when ≠ 100.
    MermaidWrapMult: int option
    /// Multiplier (in percent) applied to the autosize-chosen pass-2 input font size.
    /// 100 = heuristic as-is. Forces pass 2 when ≠ 100.
    MermaidFontMult: int option
    /// When false, skip pass-2 autosize entirely (pass 1 + uniform fit only).
    MermaidSizeUp: bool option
    /// When true, render Mermaid diagrams with the ELK `LINEAR_SEGMENTS` node
    /// placement strategy instead of the default ELK layout.
    MermaidLinear: bool
    TableWidthAdjust: TableWidth list
    TableColAdjust: TableCol list
    /// Two-column slide only: expand the left main placeholder upward to align with
    /// the title's top, and shrink the title to align with the right main placeholder.
    LhsBig: bool
    /// Two-column slide only: expand the right main placeholder upward to align with
    /// the title's top, and shrink the title to align with the left main placeholder.
    RhsBig: bool
    /// Tag the output slide so that tools can leave it out of a published version, for
    /// example a slide with answers. The slide itself is not changed.
    NoPublish: bool
    }

module SlideMeta =
    let empty: SlideMeta =
        { Tree = None
          ColAdjustWidthPct = None
          StartIndex = None
          TableFontSize = None
          TextFontSize = None
          CodeFontSize = None
          CaptionFontSize = None
          FontAdjustPct = None
          FontAdjustLHSPct = None
          FontAdjustRHSPct = None
          LineHeight = None
          ParagraphSpace = None
          BulletSpace = None
          MermaidFontSize = None
          MermaidMinFontSize = None
          MermaidMaxFontSize = None
          MermaidWrapMult = None
          MermaidFontMult = None
          MermaidSizeUp = None
          MermaidLinear = false
          TableWidthAdjust = []
          TableColAdjust = []
          LhsBig = false
          RhsBig = false
          NoPublish = false }

    let isEmpty (md: SlideMeta) = md = empty

    let getMetaDebugging (md: SlideMeta) =
        let lines =
            [
                match md.Tree with
                | Some tree ->
                    let parts =
                        [
                            match tree.Index with
                            | Some index -> yield sprintf "index=%d" index
                            | None -> ()
                            match tree.WidthPct with
                            | Some width -> yield sprintf "width=%d%%" width
                            | None -> ()
                            match tree.Picture with
                            | Some picture -> yield sprintf "picture=%s" picture
                            | None -> ()
                            match tree.CropPct with
                            | Some crop -> yield sprintf "crop=%d%%" crop
                            | None -> ()
                        ]
                    let partsText = String.concat ", " parts

                    match parts with
                    | [] -> yield "tree: enabled"
                    | _ -> yield sprintf "tree: %s" partsText
                | None -> ()

                match md.ColAdjustWidthPct with
                | Some width -> yield sprintf "column width: %d%%" width
                | None -> ()

                match md.StartIndex with
                | Some index -> yield sprintf "start index: %d" index
                | None -> ()

                match md.FontAdjustPct with
                | Some pct -> yield sprintf "font adjust: %+d%%" pct
                | None -> ()

                match md.FontAdjustLHSPct with
                | Some pct -> yield sprintf "font adjust lhs: %+d%%" pct
                | None -> ()

                match md.FontAdjustRHSPct with
                | Some pct -> yield sprintf "font adjust rhs: %+d%%" pct
                | None -> ()

                match md.MermaidFontSize with
                | Some size -> yield sprintf "mermaid font size: %d" size
                | None -> ()

                match md.MermaidMinFontSize with
                | Some size -> yield sprintf "mermaid min font size: %d" size
                | None -> ()

                match md.MermaidMaxFontSize with
                | Some size -> yield sprintf "mermaid max font size: %d" size
                | None -> ()

                match md.MermaidWrapMult with
                | Some pct -> yield sprintf "mermaid wrap mult: %d%%" pct
                | None -> ()

                match md.MermaidFontMult with
                | Some pct -> yield sprintf "mermaid font mult: %d%%" pct
                | None -> ()

                match md.MermaidSizeUp with
                | Some sizeUp -> yield sprintf "mermaid size-up: %s" (if sizeUp then "yes" else "no")
                | None -> ()

                if md.MermaidLinear then yield "mermaid linear: enabled"

                match md.TableWidthAdjust with
                | [] -> ()
                | widths ->
                    yield "table widths:"

                    for tableWidth in widths do
                        yield sprintf "  - table %d: %d%%" tableWidth.TableIndex tableWidth.WidthAdjust

                match md.TableColAdjust with
                | [] -> ()
                | cols ->
                    yield "table column widths:"

                    for col in cols do
                        yield sprintf "  - table %d, column %d: %d%%" col.TableIndex col.ColIndex col.ColAdjust

                if md.LhsBig then yield "lhs big: enabled"
                if md.RhsBig then yield "rhs big: enabled"
                if md.NoPublish then yield "publish: no"
            ]

        String.concat Environment.NewLine lines


type MermaidBlockData =
    { MermaidText: string
      /// post-generation SVG scale requested from mermaid block attributes and applied during rendering.
      ScaleOpt: float option
      FontSizePxOpt: int option
    }

type ParseOutput =
    | MDLine of string
    | MDHeader of string
    | MDSection of string
    | MDRule
    | VSpace of lineUnits: decimal * markerText: string
    | MermaidBlock of MermaidBlockData
      /// stores the original opening fence suffix after ``` plus the code lines.
    | CodeBlock of string * string list
    | MetaData of SlideMeta


with member this.IsHeader = match this with | MDHeader _ | MDSection _ -> true | _ -> false


type MainPlaceHolderContent =
    | TextHolder of ParseOutput list
    | MermaidHolder of ParseOutput list
    | OtherContent of ParseOutput list

/// FirstSlideLayout is used when the first slide has a YAML block that specifies global slide metadata
/// and also makes an initial title slide in pandoc output.
/// In this case the parseOutput contains the YAML content passed to pandoc.
/// TwoColumn and OneColumn are guaranteed to generate pandoc output in two or one columns.
/// A column breaks is determined by the presence of a column break marker in the markdown.
/// All markdown content (other than the optional initial YAML) must be below a slide or section header.
type PlaceHolderLayout =
    | TwoColumn of LHS: MainPlaceHolderContent * RHS: MainPlaceHolderContent
    | OneColumn of MainPlaceHolderContent
    /// Section break slides have restricted format with only a MDSection title.
    /// These slides may have a metadata line, but it is an error for them to contain other content.
    | Section of title: string




type SlideInfo =
    {
      SlidePosition: SlidePosition }

module SlideInfo =
    let empty: SlideInfo =
        { SlidePosition =
            { SectionslidesBefore = 0
              TitleText = None } }

type ResolvedOutputSlideData =
    { SlideMeta: SlideMeta option
      SlideInfo: SlideInfo
      Layout: PlaceHolderLayout }

module ResolvedOutputSlideData =
    let emptyPosition: SlidePosition =
        { SectionslidesBefore = 0
          TitleText = None }

    let empty: ResolvedOutputSlideData =
        { SlideMeta = None
          SlideInfo = SlideInfo.empty
          Layout = OneColumn(OtherContent []) }

type ParsedSlide =
    {
      /// logical slide number in the source markdown, starting at 1 for the first slide.
      /// Pandoc may inbtroduce "overflow" slides but this is an error that will stop processing.
      /// with no such errors than logical slide number should match the output slide number,
      /// but in the presence of overflow slides, logical slide number will be less than output slide number.
      SlideNumber: int
      /// Each slide may have a single optional metadata line
      SlideMeta: SlideMeta option
      SlideInfo: SlideInfo
      SlideTitle: string option
      /// The layout of the slide, determined by the presence a possible column break or
      /// (first slide only) a YAML block, and used to guide downstream processing.
      Layout: PlaceHolderLayout
    }


type DeckMetaOverrides =
    {
      /// Authored YAML override for deck author.
      AuthorOverride: string option
      /// Authored YAML override for deck title.
      TitleOverride: string option
      /// Authored YAML override for deck subtitle.
      SubtitleOverride: string option
      /// Authored YAML override for deck footer text.
      FooterTextOverride: string option
      /// Authored YAML override for the text before each slide number, for example `L2.`.
      SlideNumberPrefixOverride: string option
      /// Authored YAML override for how tree pictures are cropped (percent).
      GlobalTreeCropOverride: int option
      /// Authored YAML override for global main text font size.
      GlobalTextFontSizeOverride: int option
      /// Authored YAML override for global code and block-quote font size.
      GlobalCodeFontSizeOverride: int option
      /// Authored YAML override for global sublist text font size.
      GlobalTextSubListFontSizeOverride: int option
      /// Authored YAML override for global table font size.
      GlobalTableFontSizeOverride: int option
      /// Authored YAML override for global caption font size (small caption strips
      /// above tables in two-column "comparison" slides).
      GlobalCaptionFontSizeOverride: int option
      /// Authored YAML override for global text line-height multiple.
      GlobalTextLineHeightOverride: float option
      /// Authored YAML override for global paragraph spacing before non-initial paragraphs, in line units.
      GlobalTextParagraphSpacingOverride: float option
      /// Authored YAML override for the fraction of paragraph spacing applied at text→bullet and bullet→bullet boundaries.
      GlobalTextBulletSpacingFractionOverride: float option
      /// Authored YAML override for global Mermaid font size.
      GlobalMermaidFontSizeOverride: int option
      /// Authored YAML override for global Mermaid minimum font size.
      GlobalMermaidMinScaledFontSizeOverride: int option
      /// Authored YAML override for global Mermaid maximum font size.
      GlobalMermaidMaxInputFontSizeOverride: int option
      /// Authored YAML override for global Mermaid wrapping-width multiplier (percent).
      GlobalMermaidWrapMultOverride: int option
      /// Authored YAML override for global Mermaid pass-2 font multiplier (percent).
      GlobalMermaidFontMultOverride: int option
      /// Authored YAML override for global Mermaid size-up enable flag.
      GlobalMermaidSizeUpOverride: bool option
      /// Authored YAML override for whether warning auto-correction is enabled.
      AutoCorrectWarningsOverride: bool option
      /// Authored YAML override for whether text placeholder autosizing is enabled.
      AutosizeEnabledOverride: bool option }

module DeckMetaOverrides =
    let empty: DeckMetaOverrides =
        { AuthorOverride = None
          TitleOverride = None
          SubtitleOverride = None
          FooterTextOverride = None
          SlideNumberPrefixOverride = None
          GlobalTreeCropOverride = None
          GlobalTextFontSizeOverride = None
          GlobalCodeFontSizeOverride = None
          GlobalTextSubListFontSizeOverride = None
          GlobalTableFontSizeOverride = None
          GlobalCaptionFontSizeOverride = None
          GlobalTextLineHeightOverride = None
          GlobalTextParagraphSpacingOverride = None
          GlobalTextBulletSpacingFractionOverride = None
          GlobalMermaidFontSizeOverride = None
          GlobalMermaidMinScaledFontSizeOverride = None
          GlobalMermaidMaxInputFontSizeOverride = None
          GlobalMermaidWrapMultOverride = None
          GlobalMermaidFontMultOverride = None
          GlobalMermaidSizeUpOverride = None
          AutoCorrectWarningsOverride = None
          AutosizeEnabledOverride = None }

type DeckMetaData =
    {
      /// Authored YAML overrides before deck defaults are applied.
      Overrides: DeckMetaOverrides
      SourceMdPath: string option
      SlideNumberingStart: int
      Author: string option
      Title: string option
      Subtitle: string option
      /// Effective resolved deck footer text. No footer is represented as the empty string.
      FooterText: string
      /// Text before each slide number, for example `L2.` to number slides L2.1, L2.2 and so on.
      SlideNumberPrefix: string
      /// Effective deck-level `treecrop`, in percent.
      GlobalTreeCrop: int
      GlobalTextFontSize: int
      GlobalCodeFontSize: int
      GlobalTextSubListFontSize: int
      GlobalTableFontSize: int
      /// Effective deck-level caption font size in points.
      GlobalCaptionFontSize: int
      GlobalTextLineHeight: float
      GlobalTextParagraphSpacing: float
      GlobalTextBulletSpacingFraction: float
      GlobalMermaidFontSize: int
      GlobalMermaidMinScaledFontSize: int
      GlobalMermaidMaxInputFontSize: int
      /// Effective deck-level Mermaid wrappingWidth multiplier (percent). Default 100.
      GlobalMermaidWrapMult: int
      /// Effective deck-level Mermaid pass-2 font multiplier (percent). Default 100.
      GlobalMermaidFontMult: int
      /// When false, the deck disables pass-2 mermaid autosize globally.
      GlobalMermaidSizeUp: bool
      AutoCorrectWarnings: bool
      AutosizeEnabled: bool
    }

module DeckMetaData =
    let applyOverrides (overrides: DeckMetaOverrides) (defaults: DeckMetaData) : DeckMetaData =
        { defaults with
            Overrides = overrides
            SourceMdPath = defaults.SourceMdPath
            SlideNumberingStart = defaults.SlideNumberingStart
            Author = overrides.AuthorOverride |> Option.orElse defaults.Author
            Title = overrides.TitleOverride |> Option.orElse defaults.Title
            Subtitle = overrides.SubtitleOverride |> Option.orElse defaults.Subtitle
            FooterText = overrides.FooterTextOverride |> Option.defaultValue defaults.FooterText
            SlideNumberPrefix = overrides.SlideNumberPrefixOverride |> Option.defaultValue defaults.SlideNumberPrefix
            GlobalTreeCrop = overrides.GlobalTreeCropOverride |> Option.defaultValue defaults.GlobalTreeCrop
            GlobalTextFontSize = overrides.GlobalTextFontSizeOverride |> Option.defaultValue defaults.GlobalTextFontSize
            GlobalCodeFontSize = overrides.GlobalCodeFontSizeOverride |> Option.defaultValue defaults.GlobalCodeFontSize
            GlobalTextSubListFontSize = overrides.GlobalTextSubListFontSizeOverride |> Option.defaultValue defaults.GlobalTextSubListFontSize
            GlobalTableFontSize = overrides.GlobalTableFontSizeOverride |> Option.defaultValue defaults.GlobalTableFontSize
            GlobalCaptionFontSize = overrides.GlobalCaptionFontSizeOverride |> Option.defaultValue defaults.GlobalCaptionFontSize
            GlobalTextLineHeight = overrides.GlobalTextLineHeightOverride |> Option.defaultValue defaults.GlobalTextLineHeight
            GlobalTextParagraphSpacing = overrides.GlobalTextParagraphSpacingOverride |> Option.defaultValue defaults.GlobalTextParagraphSpacing
            GlobalTextBulletSpacingFraction = overrides.GlobalTextBulletSpacingFractionOverride |> Option.defaultValue defaults.GlobalTextBulletSpacingFraction
            GlobalMermaidFontSize = overrides.GlobalMermaidFontSizeOverride |> Option.defaultValue defaults.GlobalMermaidFontSize
            GlobalMermaidMinScaledFontSize = overrides.GlobalMermaidMinScaledFontSizeOverride |> Option.defaultValue defaults.GlobalMermaidMinScaledFontSize
            GlobalMermaidMaxInputFontSize = overrides.GlobalMermaidMaxInputFontSizeOverride |> Option.defaultValue defaults.GlobalMermaidMaxInputFontSize
            GlobalMermaidWrapMult = overrides.GlobalMermaidWrapMultOverride |> Option.defaultValue defaults.GlobalMermaidWrapMult
            GlobalMermaidFontMult = overrides.GlobalMermaidFontMultOverride |> Option.defaultValue defaults.GlobalMermaidFontMult
            GlobalMermaidSizeUp = overrides.GlobalMermaidSizeUpOverride |> Option.defaultValue defaults.GlobalMermaidSizeUp
            AutoCorrectWarnings = overrides.AutoCorrectWarningsOverride |> Option.defaultValue defaults.AutoCorrectWarnings
            AutosizeEnabled = overrides.AutosizeEnabledOverride |> Option.defaultValue defaults.AutosizeEnabled }

    let applySlideOverrides (slideMetaOpt: SlideMeta option) (deckMeta: DeckMetaData) : DeckMetaData =
        match slideMetaOpt with
        | None ->
            deckMeta
        | Some slideMeta ->
            { deckMeta with
                GlobalTextFontSize = slideMeta.TextFontSize |> Option.defaultValue deckMeta.GlobalTextFontSize
                GlobalCodeFontSize = slideMeta.CodeFontSize |> Option.defaultValue deckMeta.GlobalCodeFontSize
                GlobalTableFontSize = slideMeta.TableFontSize |> Option.defaultValue deckMeta.GlobalTableFontSize
                GlobalCaptionFontSize = slideMeta.CaptionFontSize |> Option.defaultValue deckMeta.GlobalCaptionFontSize
                GlobalTextLineHeight = slideMeta.LineHeight |> Option.defaultValue deckMeta.GlobalTextLineHeight
                GlobalTextParagraphSpacing = slideMeta.ParagraphSpace |> Option.defaultValue deckMeta.GlobalTextParagraphSpacing
                GlobalTextBulletSpacingFraction = slideMeta.BulletSpace |> Option.defaultValue deckMeta.GlobalTextBulletSpacingFraction
                GlobalMermaidFontSize = slideMeta.MermaidFontSize |> Option.defaultValue deckMeta.GlobalMermaidFontSize
                GlobalMermaidMinScaledFontSize = slideMeta.MermaidMinFontSize |> Option.defaultValue deckMeta.GlobalMermaidMinScaledFontSize
                GlobalMermaidMaxInputFontSize = slideMeta.MermaidMaxFontSize |> Option.defaultValue deckMeta.GlobalMermaidMaxInputFontSize
                GlobalMermaidWrapMult = slideMeta.MermaidWrapMult |> Option.defaultValue deckMeta.GlobalMermaidWrapMult
                GlobalMermaidFontMult = slideMeta.MermaidFontMult |> Option.defaultValue deckMeta.GlobalMermaidFontMult
                GlobalMermaidSizeUp = slideMeta.MermaidSizeUp |> Option.defaultValue deckMeta.GlobalMermaidSizeUp }

    let pptSlideNumber (logicalSlideNumber: int) (meta: DeckMetaData) =
        if logicalSlideNumber <= 0 then None
        else Some (meta.SlideNumberingStart + logicalSlideNumber - 1)

    let getYamlEntries (meta: DeckMetaData) : (string * string) list =
        let stringEntries =
            [ "author", meta.Overrides.AuthorOverride
              "title", meta.Overrides.TitleOverride
              "subtitle", meta.Overrides.SubtitleOverride
              "footer", meta.Overrides.FooterTextOverride
              "slidenumberprefix", meta.Overrides.SlideNumberPrefixOverride ]
            |> List.choose (fun (key, valueOpt) ->
                valueOpt |> Option.map (fun value -> ( key, value )))

        let intEntries =
            [ "treecrop", meta.Overrides.GlobalTreeCropOverride
              "textfontsize", meta.Overrides.GlobalTextFontSizeOverride
              "codefontsize", meta.Overrides.GlobalCodeFontSizeOverride
              "textsublistfontsize", meta.Overrides.GlobalTextSubListFontSizeOverride
              "tablefontsize", meta.Overrides.GlobalTableFontSizeOverride
              "captionfontsize", meta.Overrides.GlobalCaptionFontSizeOverride
              "mermaidfontsize", meta.Overrides.GlobalMermaidFontSizeOverride
              "mermaidminfontsize", meta.Overrides.GlobalMermaidMinScaledFontSizeOverride
              "mermaidmaxfontsize", meta.Overrides.GlobalMermaidMaxInputFontSizeOverride
              "mermaidwrapmult", meta.Overrides.GlobalMermaidWrapMultOverride
              "mermaidfontmult", meta.Overrides.GlobalMermaidFontMultOverride ]
            |> List.choose (fun (key, valueOpt) ->
                valueOpt |> Option.map (fun value -> ( key, string value )))

        let floatEntries =
            [ "lineheight", meta.Overrides.GlobalTextLineHeightOverride
              "paragraphspace", meta.Overrides.GlobalTextParagraphSpacingOverride
              "bulletspace", meta.Overrides.GlobalTextBulletSpacingFractionOverride ]
            |> List.choose (fun (key, valueOpt) ->
                valueOpt |> Option.map (fun value -> ( key, value.ToString(System.Globalization.CultureInfo.InvariantCulture) )))

        let boolEntries =
            [ "autocorrectwarnings", meta.Overrides.AutoCorrectWarningsOverride
              "autosize", meta.Overrides.AutosizeEnabledOverride
              "mermaidsizeup", meta.Overrides.GlobalMermaidSizeUpOverride ]
            |> List.choose (fun (key, valueOpt) ->
                valueOpt |> Option.map (fun value -> ( key, if value then "true" else "false" )))

        stringEntries @ intEntries @ floatEntries @ boolEntries

/// Title and main-placeholder vertical geometry, in EMU, read once from the reference
/// template's "Two Content" slide layout. Used to size Mermaid figures for `lhsbig`/`rhsbig`
/// slides in preprocessing and to drive the post-processing big-placeholder pass.
type TemplateLayoutGeometry =
    { TitleY: int64
      TitleCy: int64
      MainTopY: int64 }
    /// EMU added above the main placeholder when expanded upward to the title's top.
    member this.UpwardExpansionEmu = this.MainTopY - this.TitleY

/// derived and computed metadata information about the deck, used for processing
type DeckInfo =
    {
      /// Geometry of the reference template's two-content layout, populated once per
      /// presentation. `None` when the template could not be parsed (e.g., empty test
      /// stub) — downstream code falls back to default behaviour in that case.
      TemplateLayoutGeometry: TemplateLayoutGeometry option
    }

module DeckInfo =
    let empty: DeckInfo =
        { TemplateLayoutGeometry = None }

type Deck =
    {
      Slides: ParsedSlide list
      /// When true, Pandoc front matter is expected to generate an initial title slide.
      HasTitleSlide: bool
      DeckMeta: DeckMetaData
      DeckInfo: DeckInfo
      AssetSummaries: (string * int) list
    }

    member this.FirstSlide : ParseOutput list =
        let yamlEntries = DeckMetaData.getYamlEntries this.DeckMeta

        if not this.HasTitleSlide || List.isEmpty yamlEntries then
            []
        else
            [
                [MDRule]
                yamlEntries |> List.map (fun (key,value) -> MDLine $"{key}: {value}")
                [MDRule]
            ] |> List.concat

type MermaidMarkdownInfo =
    { RunMermaid: string -> string -> unit
      MermaidCmd: string
      MermaidCacheDir: string
      LectureName: string option
      DeckMeta: DeckMetaData option
      TemplateLayoutGeometry: TemplateLayoutGeometry option }


type SourceData =
    { Deck: Deck
      Markdown: string
      /// Output-slide metadata resolved later during PPTX post-processing.
      /// This is empty immediately after preprocessing and is populated after
      /// logical slide data from Deck has been mapped onto output slide numbers.
      ResolvedSlideData: (int * ResolvedOutputSlideData) list
      }

type BuildState =
    { TreeIndex: int
    }


module BuildState =
    let empty =
        { TreeIndex = 0}

type PresentationPostProcessState =
    { SourceData: SourceData
      UnzipDir: string
      Log: bool
      AdjustedSlides: Set<int>
      SlideImageState: BuildState }


type OutputSlideInfo =
    { OutputSlideNumber: int
      OSITitleText: string option }

type DeckProblemLocation =
    { LecturePath: string option
      LogicalSlideNumber: int option
      ProblemOutputSlideNumber: int option
      Placeholder: string option }

type DeckWarningStatus =
    | WarningDetected
    | WarningCorrected
    | WarningCorrectionIncomplete

type DeckErrorKind =
    | ExtraSlideGenerated
    | SeverePlaceholderOverflow

type DeckQualityProblem =
    | QError of DeckErrorKind * string
    | QWarning of excess: float * status: DeckWarningStatus * message: string

type DeckProblem =
    { Location: DeckProblemLocation
      Problem: DeckQualityProblem }
