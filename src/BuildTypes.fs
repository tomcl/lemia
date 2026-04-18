module BuildTypes


open System
open Optics

let private mkLens getter setter = Lens.create getter setter

/// Paths to externally installed tools used by the build pipeline.
type ToolPaths =
    { PandocExe: string
      MmdcCmd: string }

let pandocExe_ = mkLens (fun x -> x.PandocExe) (fun pandocExe x -> { x with PandocExe = pandocExe })
let mmdcCmd_ = mkLens (fun x -> x.MmdcCmd) (fun mmdcCmd x -> { x with MmdcCmd = mmdcCmd })

/// Paths used when exporting `.pptx` figure sources into PNG assets.
type PptFigurePaths =
    { PptxTempDir: string
      PptxLecturesDir: string
      PptxAssetsDir: string }

let pptxTempDir_ = mkLens (fun x -> x.PptxTempDir) (fun pptxTempDir x -> { x with PptxTempDir = pptxTempDir })
let pptxLecturesDir_ = mkLens (fun x -> x.PptxLecturesDir) (fun pptxLecturesDir x -> { x with PptxLecturesDir = pptxLecturesDir })
let pptxAssetsDir_ = mkLens (fun x -> x.PptxAssetsDir) (fun pptxAssetsDir x -> { x with PptxAssetsDir = pptxAssetsDir })

/// Paths used when generating Mermaid diagram assets.
type MermaidPaths =
    { MermaidTempDir: string
      MermaidLecturesDir: string
      MermaidAssetsDir: string }

let mermaidTempDir_ = mkLens (fun x -> x.MermaidTempDir) (fun mermaidTempDir x -> { x with MermaidTempDir = mermaidTempDir })
let mermaidLecturesDir_ = mkLens (fun x -> x.MermaidLecturesDir) (fun mermaidLecturesDir x -> { x with MermaidLecturesDir = mermaidLecturesDir })
let mermaidAssetsDir_ = mkLens (fun x -> x.MermaidAssetsDir) (fun mermaidAssetsDir x -> { x with MermaidAssetsDir = mermaidAssetsDir })

type NamedImagePaths =
    { LecturesDir: string
      AssetsDir: string }

let imgLecturesDir_ = mkLens (fun x -> x.LecturesDir) (fun lecturesDir x -> { x with LecturesDir = lecturesDir })
let imgAssetsDir_ = mkLens (fun x -> x.AssetsDir) (fun assetsDir x -> { x with AssetsDir = assetsDir })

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

let repoRoot_ = mkLens (fun x -> x.RepoRoot) (fun repoRoot x -> { x with RepoRoot = repoRoot })
let tempDir_ = mkLens (fun x -> x.TempDir) (fun tempDir x -> { x with TempDir = tempDir })
let pictureDir_ = mkLens (fun x -> x.PictureDir) (fun pictureDir x -> { x with PictureDir = pictureDir })
let assetsDir_ = mkLens (fun x -> x.AssetsDir) (fun assetsDir x -> { x with AssetsDir = assetsDir })
let assetCacheDir_ = mkLens (fun x -> x.AssetCacheDir) (fun assetCacheDir x -> { x with AssetCacheDir = assetCacheDir })
let lecturesDir_ = mkLens (fun x -> x.LecturesDir) (fun lecturesDir x -> { x with LecturesDir = lecturesDir })
let outDir_ = mkLens (fun x -> x.OutDir) (fun outDir x -> { x with OutDir = outDir })
let referenceTemplate_ = mkLens (fun x -> x.ReferenceTemplate) (fun referenceTemplate x -> { x with ReferenceTemplate = referenceTemplate })


type TreeSpec =
    { Index: int option
      WidthPct: int option }

let index_ = mkLens (fun x -> x.Index) (fun index x -> { x with Index = index })
let widthPct_ = mkLens (fun x -> x.WidthPct) (fun widthPct x -> { x with WidthPct = widthPct })


type TableCol =
    { TableIndex: int
      ColIndex: int
      ColAdjust: int }

let tableIndex_ = mkLens (fun x -> x.TableIndex) (fun tableIndex x -> { x with TableIndex = tableIndex })
let colIndex_ = mkLens (fun x -> x.ColIndex) (fun colIndex x -> { x with ColIndex = colIndex })
let colAdjust_ = mkLens (fun x -> x.ColAdjust) (fun colAdjust x -> { x with ColAdjust = colAdjust })


type ContentRegion =
    | Sole
    | Left
    | Right


type ParagraphVSpace =
    { BoundaryIndex: int
      Region: ContentRegion
      LineUnits: decimal }

let boundaryIndex_ = mkLens (fun x -> x.BoundaryIndex) (fun boundaryIndex x -> { x with BoundaryIndex = boundaryIndex })
let region_ = mkLens (fun x -> x.Region) (fun region x -> { x with Region = region })
let lineUnits_ = mkLens (fun x -> x.LineUnits) (fun lineUnits x -> { x with LineUnits = lineUnits })

type SlidePosition =
    { SectionslidesBefore: int
      TitleText: string option }

let sectionslidesBefore_ = mkLens (fun x -> x.SectionslidesBefore) (fun sectionslidesBefore x -> { x with SectionslidesBefore = sectionslidesBefore })
let titleText_ = mkLens (fun x -> x.TitleText) (fun titleText x -> { x with TitleText = titleText })

type SlideMeta = {
    Tree : TreeSpec option; 
    ColAdjustWidthPct: int option
    StartIndex: int option
    TableFontSize: int option
    TextFontSize: int option
    MermaidFontSize: int option
    MermaidMinFontSize: int option
    MermaidMaxFontSize: int option
    TableColAdjust: TableCol list
    }

let slideMetaTree_ = mkLens (fun x -> x.Tree) (fun tree x -> { x with Tree = tree })
let slideMetaColAdjustWidthPct_ = mkLens (fun x -> x.ColAdjustWidthPct) (fun colAdjustWidthPct x -> { x with ColAdjustWidthPct = colAdjustWidthPct })
let slideMetaStartIndex_ = mkLens (fun x -> x.StartIndex) (fun startIndex x -> { x with StartIndex = startIndex })
let slideMetaTableFontSize_ = mkLens (fun x -> x.TableFontSize) (fun tableFontSize x -> { x with TableFontSize = tableFontSize })
let slideMetaTextFontSize_ = mkLens (fun x -> x.TextFontSize) (fun textFontSize x -> { x with TextFontSize = textFontSize })
let slideMetaMermaidFontSize_ = mkLens (fun x -> x.MermaidFontSize) (fun mermaidFontSize x -> { x with MermaidFontSize = mermaidFontSize })
let slideMetaMermaidMinFontSize_ = mkLens (fun x -> x.MermaidMinFontSize) (fun mermaidMinFontSize x -> { x with MermaidMinFontSize = mermaidMinFontSize })
let slideMetaMermaidMaxFontSize_ = mkLens (fun x -> x.MermaidMaxFontSize) (fun mermaidMaxFontSize x -> { x with MermaidMaxFontSize = mermaidMaxFontSize })
let slideMetaTableColAdjust_ = mkLens (fun x -> x.TableColAdjust) (fun tableColAdjust x -> { x with TableColAdjust = tableColAdjust })

module SlideMeta =
    let empty: SlideMeta =
        { Tree = None
          ColAdjustWidthPct = None
          StartIndex = None
          TableFontSize = None
          TextFontSize = None
          MermaidFontSize = None
          MermaidMinFontSize = None
          MermaidMaxFontSize = None
          TableColAdjust = [] }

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

                match md.MermaidFontSize with
                | Some size -> yield sprintf "mermaid font size: %d" size
                | None -> ()

                match md.MermaidMinFontSize with
                | Some size -> yield sprintf "mermaid min font size: %d" size
                | None -> ()

                match md.MermaidMaxFontSize with
                | Some size -> yield sprintf "mermaid max font size: %d" size
                | None -> ()

                match md.TableColAdjust with
                | [] -> ()
                | cols ->
                    yield "table column widths:"

                    for col in cols do
                        yield sprintf "  - table %d, column %d: %d%%" col.TableIndex col.ColIndex col.ColAdjust
            ]

        String.concat Environment.NewLine lines

type XYSize = { X: float; Y: float }
    with static member toXYSize (x: float, y: float) = { X = x; Y = y }

let x_ = mkLens (fun x -> x.X) (fun xValue x -> { x with X = xValue })
let y_ = mkLens (fun x -> x.Y) (fun yValue x -> { x with Y = yValue })

type MermaidGenDetails =
    { 
      /// size of generated mermaid image in pixels.
      MSize: XYSize
      /// from attributes of mermaid block, or defaults when not specified
      MFontSize: int option
      /// from attributes of mermaid block, in pixels. NB MSize includes 2*padding in its dimensions
      MPadding: int 
    }

let mSize_ = mkLens (fun x -> x.MSize) (fun mSize x -> { x with MSize = mSize })
let mFontSize_ = mkLens (fun x -> x.MFontSize) (fun mFontSize x -> { x with MFontSize = mFontSize })
let mPadding_ = mkLens (fun x -> x.MPadding) (fun mPadding x -> { x with MPadding = mPadding })



type MermaidBlockInfo =
    { MermaidText: string
      /// hash of the mermaid text, used for caching
      Hash: string
      /// padding in pixels from attributes, used for diagnostics and downstream processing
      PaddingPxOpt: int option
      /// font size in points from attributes, used for diagnostics and downstream processing
      FontSizePxOpt: int option
    }

let mermaidText_ = mkLens (fun x -> x.MermaidText) (fun mermaidText x -> { x with MermaidText = mermaidText })
let hash_ = mkLens (fun x -> x.Hash) (fun hash x -> { x with Hash = hash })
let paddingPxOpt_ = mkLens (fun x -> x.PaddingPxOpt) (fun paddingPxOpt x -> { x with PaddingPxOpt = paddingPxOpt })
let fontSizePxOpt_ = mkLens (fun x -> x.FontSizePxOpt) (fun fontSizePxOpt x -> { x with FontSizePxOpt = fontSizePxOpt })

type ParseOutput =
    | MDLine of string
    | MDHeader of string
    | MDSection of string
    | MDRule
    | VSpace of lineUnits: decimal * isDefault: bool
    | MermaidBlock of MermaidBlockInfo
    | MetaData of SlideMeta


with member this.IsHeader = match this with | MDHeader _ | MDSection _ -> true | _ -> false


type MainPlaceHolderContent =
    | TextHolder of ParseOutput list
    | MermaidHolder of MermaidBlockInfo * ParseOutput list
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
      ParagraphVSpace: ParagraphVSpace list
      DefaultParagraphVSpace: decimal option
      SlidePosition: SlidePosition }

let paragraphVSpace_ = mkLens (fun x -> x.ParagraphVSpace) (fun paragraphVSpace x -> { x with ParagraphVSpace = paragraphVSpace })
let defaultParagraphVSpace_ = mkLens (fun x -> x.DefaultParagraphVSpace) (fun defaultParagraphVSpace x -> { x with DefaultParagraphVSpace = defaultParagraphVSpace })
let slidePosition_ = mkLens (fun x -> x.SlidePosition) (fun slidePosition x -> { x with SlidePosition = slidePosition })

module SlideInfo =
    let empty: SlideInfo =
        { ParagraphVSpace = []
          DefaultParagraphVSpace = None
          SlidePosition =
            { SectionslidesBefore = 0
              TitleText = None } }

type ResolvedOutputSlideData =
    { SlideMeta: SlideMeta option
      SlideInfo: SlideInfo }

let resolvedOutputSlideDataSlideMeta_ = mkLens (fun x -> x.SlideMeta) (fun slideMeta x -> { x with SlideMeta = slideMeta })
let resolvedOutputSlideDataSlideInfo_ = mkLens (fun x -> x.SlideInfo) (fun slideInfo x -> { x with SlideInfo = slideInfo })

module ResolvedOutputSlideData =
    let emptyPosition: SlidePosition =
        { SectionslidesBefore = 0
          TitleText = None }

    let empty: ResolvedOutputSlideData =
        { SlideMeta = None
          SlideInfo = SlideInfo.empty }

type ParsedSlide =
    { 
      /// logical slide number in the source markdown, starting at 1 for the first slide. 
      /// Pandoc may inbtroduce "overflow2 slides but this is an error that will stop processing.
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



let slideNumber_ = mkLens (fun x -> x.SlideNumber) (fun slideNumber x -> { x with SlideNumber = slideNumber })
let slideMeta_ = mkLens (fun x -> x.SlideMeta) (fun slideMeta x -> { x with SlideMeta = slideMeta })
let slideTitle_ = mkLens (fun x -> x.SlideTitle) (fun slideTitle x -> { x with SlideTitle = slideTitle })
let slideInfo_ = mkLens (fun x -> x.SlideInfo) (fun slideInfo x -> { x with SlideInfo = slideInfo })
let layout_ = mkLens (fun x -> x.Layout) (fun layout x -> { x with Layout = layout })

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
      /// Authored YAML override for global main text font size.
      GlobalTextFontSizeOverride: int option
      /// Authored YAML override for global sublist text font size.
      GlobalTextSubListFontSizeOverride: int option
      /// Authored YAML override for global table font size.
      GlobalTableFontSizeOverride: int option
      /// Authored YAML override for global Mermaid font size.
      GlobalMermaidFontSizeOverride: int option
      /// Authored YAML override for global Mermaid minimum font size.
      GlobalMermaidMinScaledFontSizeOverride: int option
      /// Authored YAML override for global Mermaid maximum font size.
      GlobalMermaidMaxInputFontSizeOverride: int option
      /// Authored YAML override for whether warning auto-correction is enabled.
      AutoCorrectWarningsOverride: bool option }

let authorOverride_ = mkLens (fun x -> x.AuthorOverride) (fun authorOverride x -> { x with AuthorOverride = authorOverride })
let titleOverride_ = mkLens (fun x -> x.TitleOverride) (fun titleOverride x -> { x with TitleOverride = titleOverride })
let subtitleOverride_ = mkLens (fun x -> x.SubtitleOverride) (fun subtitleOverride x -> { x with SubtitleOverride = subtitleOverride })
let footerTextOverride_ = mkLens (fun x -> x.FooterTextOverride) (fun footerTextOverride x -> { x with FooterTextOverride = footerTextOverride })
let globalTextFontSizeOverride_ = mkLens (fun x -> x.GlobalTextFontSizeOverride) (fun globalTextFontSizeOverride x -> { x with GlobalTextFontSizeOverride = globalTextFontSizeOverride })
let globalTextSubListFontSizeOverride_ = mkLens (fun x -> x.GlobalTextSubListFontSizeOverride) (fun globalTextSubListFontSizeOverride x -> { x with GlobalTextSubListFontSizeOverride = globalTextSubListFontSizeOverride })
let globalTableFontSizeOverride_ = mkLens (fun x -> x.GlobalTableFontSizeOverride) (fun globalTableFontSizeOverride x -> { x with GlobalTableFontSizeOverride = globalTableFontSizeOverride })
let globalMermaidFontSizeOverride_ = mkLens (fun x -> x.GlobalMermaidFontSizeOverride) (fun globalMermaidFontSizeOverride x -> { x with GlobalMermaidFontSizeOverride = globalMermaidFontSizeOverride })
let globalMermaidMinFontSizeOverride_ = mkLens (fun x -> x.GlobalMermaidMinScaledFontSizeOverride) (fun globalMermaidMinFontSizeOverride x -> { x with GlobalMermaidMinScaledFontSizeOverride = globalMermaidMinFontSizeOverride })
let globalMermaidMaxFontSizeOverride_ = mkLens (fun x -> x.GlobalMermaidMaxInputFontSizeOverride) (fun globalMermaidMaxFontSizeOverride x -> { x with GlobalMermaidMaxInputFontSizeOverride = globalMermaidMaxFontSizeOverride })
let autoCorrectWarningsOverride_ = mkLens (fun x -> x.AutoCorrectWarningsOverride) (fun autoCorrectWarningsOverride x -> { x with AutoCorrectWarningsOverride = autoCorrectWarningsOverride })

module DeckMetaOverrides =
    let empty: DeckMetaOverrides =
        { AuthorOverride = None
          TitleOverride = None
          SubtitleOverride = None
          FooterTextOverride = None
          GlobalTextFontSizeOverride = None
          GlobalTextSubListFontSizeOverride = None
          GlobalTableFontSizeOverride = None
          GlobalMermaidFontSizeOverride = None
          GlobalMermaidMinScaledFontSizeOverride = None
          GlobalMermaidMaxInputFontSizeOverride = None
          AutoCorrectWarningsOverride = None }

type DeckMetaData =
    { 
      /// Authored YAML overrides before deck defaults are applied.
      Overrides: DeckMetaOverrides
      Author: string option
      Title: string option
      Subtitle: string option
      /// Effective resolved deck footer text. No footer is represented as the empty string.
      FooterText: string
      GlobalTextFontSize: int
      GlobalTextSubListFontSize: int
      GlobalTableFontSize: int
      GlobalMermaidFontSize: int
      GlobalMermaidMinScaledFontSize: int
      GlobalMermaidMaxInputFontSize: int
      AutoCorrectWarnings: bool
    }

let overrides_ = mkLens (fun x -> x.Overrides) (fun overrides x -> { x with Overrides = overrides })
let author_ = mkLens (fun x -> x.Author) (fun author x -> { x with Author = author })
let title_ = mkLens (fun x -> x.Title) (fun title x -> { x with Title = title })
let subtitle_ = mkLens (fun x -> x.Subtitle) (fun subtitle x -> { x with Subtitle = subtitle })
let footerText_ = mkLens (fun x -> x.FooterText) (fun footerText x -> { x with FooterText = footerText })
let globalTextFontSize_ = mkLens (fun x -> x.GlobalTextFontSize) (fun globalTextFontSize x -> { x with GlobalTextFontSize = globalTextFontSize })
let globalTextSubListFontSize_ = mkLens (fun x -> x.GlobalTextSubListFontSize) (fun globalTextSubListFontSize x -> { x with GlobalTextSubListFontSize = globalTextSubListFontSize })
let globalTableFontSize_ = mkLens (fun x -> x.GlobalTableFontSize) (fun globalTableFontSize x -> { x with GlobalTableFontSize = globalTableFontSize })
let globalMermaidFontSize_ = mkLens (fun x -> x.GlobalMermaidFontSize) (fun globalMermaidFontSize x -> { x with GlobalMermaidFontSize = globalMermaidFontSize })
let globalMermaidMinFontSize_ = mkLens (fun x -> x.GlobalMermaidMinScaledFontSize) (fun globalMermaidMinFontSize x -> { x with GlobalMermaidMinScaledFontSize = globalMermaidMinFontSize })
let globalMermaidMaxFontSize_ = mkLens (fun x -> x.GlobalMermaidMaxInputFontSize) (fun globalMermaidMaxFontSize x -> { x with GlobalMermaidMaxInputFontSize = globalMermaidMaxFontSize })
let autoCorrectWarnings_ = mkLens (fun x -> x.AutoCorrectWarnings) (fun autoCorrectWarnings x -> { x with AutoCorrectWarnings = autoCorrectWarnings })

module DeckMetaData =
    let applyOverrides (overrides: DeckMetaOverrides) (defaults: DeckMetaData) : DeckMetaData =
        { defaults with
            Overrides = overrides
            Author = overrides.AuthorOverride |> Option.orElse defaults.Author
            Title = overrides.TitleOverride |> Option.orElse defaults.Title
            Subtitle = overrides.SubtitleOverride |> Option.orElse defaults.Subtitle
            FooterText = overrides.FooterTextOverride |> Option.defaultValue defaults.FooterText
            GlobalTextFontSize = overrides.GlobalTextFontSizeOverride |> Option.defaultValue defaults.GlobalTextFontSize
            GlobalTextSubListFontSize = overrides.GlobalTextSubListFontSizeOverride |> Option.defaultValue defaults.GlobalTextSubListFontSize
            GlobalTableFontSize = overrides.GlobalTableFontSizeOverride |> Option.defaultValue defaults.GlobalTableFontSize
            GlobalMermaidFontSize = overrides.GlobalMermaidFontSizeOverride |> Option.defaultValue defaults.GlobalMermaidFontSize
            GlobalMermaidMinScaledFontSize = overrides.GlobalMermaidMinScaledFontSizeOverride |> Option.defaultValue defaults.GlobalMermaidMinScaledFontSize
            GlobalMermaidMaxInputFontSize = overrides.GlobalMermaidMaxInputFontSizeOverride |> Option.defaultValue defaults.GlobalMermaidMaxInputFontSize
            AutoCorrectWarnings = overrides.AutoCorrectWarningsOverride |> Option.defaultValue defaults.AutoCorrectWarnings }

    let applySlideOverrides (slideMetaOpt: SlideMeta option) (deckMeta: DeckMetaData) : DeckMetaData =
        match slideMetaOpt with
        | None ->
            deckMeta
        | Some slideMeta ->
            { deckMeta with
                GlobalTextFontSize = slideMeta.TextFontSize |> Option.defaultValue deckMeta.GlobalTextFontSize
                GlobalTableFontSize = slideMeta.TableFontSize |> Option.defaultValue deckMeta.GlobalTableFontSize
                GlobalMermaidFontSize = slideMeta.MermaidFontSize |> Option.defaultValue deckMeta.GlobalMermaidFontSize
                GlobalMermaidMinScaledFontSize = slideMeta.MermaidMinFontSize |> Option.defaultValue deckMeta.GlobalMermaidMinScaledFontSize
                GlobalMermaidMaxInputFontSize = slideMeta.MermaidMaxFontSize |> Option.defaultValue deckMeta.GlobalMermaidMaxInputFontSize }

    let getYamlEntries (meta: DeckMetaData) : (string * string) list =
        let stringEntries =
            [ "author", meta.Overrides.AuthorOverride
              "title", meta.Overrides.TitleOverride
              "subtitle", meta.Overrides.SubtitleOverride
              "footer", meta.Overrides.FooterTextOverride ]
            |> List.choose (fun (key, valueOpt) ->
                valueOpt |> Option.map (fun value -> ( key, value )))

        let intEntries =
            [ "textfontsize", meta.Overrides.GlobalTextFontSizeOverride
              "textsublistfontsize", meta.Overrides.GlobalTextSubListFontSizeOverride
              "tablefontsize", meta.Overrides.GlobalTableFontSizeOverride
              "mermaidfontsize", meta.Overrides.GlobalMermaidFontSizeOverride
              "mermaidminfontsize", meta.Overrides.GlobalMermaidMinScaledFontSizeOverride
              "mermaidmaxfontsize", meta.Overrides.GlobalMermaidMaxInputFontSizeOverride ]
            |> List.choose (fun (key, valueOpt) ->
                valueOpt |> Option.map (fun value -> ( key, string value )))

        let boolEntries =
            [ "autocorrectwarnings", meta.Overrides.AutoCorrectWarningsOverride ]
            |> List.choose (fun (key, valueOpt) ->
                valueOpt |> Option.map (fun value -> ( key, if value then "true" else "false" )))

        stringEntries @ intEntries @ boolEntries

/// derived and computed metadata information about the deck, used for processing 
type DeckInfo =
    { 
      Dummy: unit
      //SourceMdPath: string
     // OutputPptxPath: string
      //ReferenceTemplate: string
      //ToolPaths: ToolPaths
    }

let dummy_ = mkLens (fun x -> x.Dummy) (fun dummy x -> { x with Dummy = dummy })

module DeckInfo =
    let empty: DeckInfo =
        { Dummy = () }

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

let slides_ = mkLens (fun x -> x.Slides) (fun slides x -> { x with Slides = slides })
let hasTitleSlide_ = mkLens (fun x -> x.HasTitleSlide) (fun hasTitleSlide x -> { x with HasTitleSlide = hasTitleSlide })
let deckMeta_ = mkLens (fun x -> x.DeckMeta) (fun deckMeta x -> { x with DeckMeta = deckMeta })
let deckInfo_ = mkLens (fun x -> x.DeckInfo) (fun deckInfo x -> { x with DeckInfo = deckInfo })
let assetSummaries_ = mkLens (fun x -> x.AssetSummaries) (fun assetSummaries x -> { x with AssetSummaries = assetSummaries })

let deckResolvedOutputSlideDataMap (deck: Deck) : Map<int, ResolvedOutputSlideData> =
    deck.Slides
    |> List.choose (fun slide ->
        let resolvedSlideData =
            { SlideMeta = slide.SlideMeta
              SlideInfo = slide.SlideInfo }

        let hasAuthoredMeta = slide.SlideMeta |> Option.exists (not << SlideMeta.isEmpty)
        let hasDerivedInfo =
            slide.SlideInfo.ParagraphVSpace <> []
            || slide.SlideInfo.DefaultParagraphVSpace.IsSome

        if hasAuthoredMeta || hasDerivedInfo then Some(slide.SlideNumber, resolvedSlideData)
        else None)
    |> Map.ofList

let deckSlidePositionsMap (deck: Deck) : Map<int, SlidePosition> =
    deck.Slides
    |> List.map (fun slide -> slide.SlideNumber, slide.SlideInfo.SlidePosition)
    |> Map.ofList

let getMetadataForSlide (deck: Deck) (slideNumber: int) : DeckMetaData =
    let slideMetaOpt =
        deck.Slides
        |> List.tryFind (fun slide -> slide.SlideNumber = slideNumber)
        |> Option.bind _.SlideMeta

    DeckMetaData.applySlideOverrides slideMetaOpt deck.DeckMeta


type SourceData =
    { Deck: Deck
      Markdown: string
      ParsedMarkdown: ParseOutput list
      /// Output-slide metadata resolved later during PPTX post-processing.
      /// This is empty immediately after preprocessing and is populated after
      /// logical slide data from Deck has been mapped onto output slide numbers.
      ResolvedSlideData: (int * ResolvedOutputSlideData) list
      MermaidBlockInfo: (string * MermaidGenDetails) list
      }

let deck_ = mkLens (fun x -> x.Deck) (fun deck x -> { x with Deck = deck })
let markdown_ = mkLens (fun x -> x.Markdown) (fun markdown x -> { x with Markdown = markdown })
let parsedMarkdown_ = mkLens (fun x -> x.ParsedMarkdown) (fun parsedMarkdown x -> { x with ParsedMarkdown = parsedMarkdown })
let resolvedSlideData_ = mkLens (fun x -> x.ResolvedSlideData) (fun resolvedSlideData x -> { x with ResolvedSlideData = resolvedSlideData })
let mermaidBlockInfo_ = mkLens (fun x -> x.MermaidBlockInfo) (fun mermaidBlockInfo x -> { x with MermaidBlockInfo = mermaidBlockInfo })

type SlideImageState =
    { TreeIndex: int }

let treeIndex_ = mkLens (fun x -> x.TreeIndex) (fun treeIndex x -> { x with TreeIndex = treeIndex })

module SlideImageState =
    let empty =
        { TreeIndex = 0 }

type PresentationPostProcessState =
    { SourceData: SourceData
      UnzipDir: string
      Log: bool
      AdjustedSlides: Set<int>
      SlideImageState: SlideImageState }

let sourceData_ = mkLens (fun x -> x.SourceData) (fun sourceData x -> { x with SourceData = sourceData })
let unzipDir_ = mkLens (fun x -> x.UnzipDir) (fun unzipDir x -> { x with UnzipDir = unzipDir })
let log_ = mkLens (fun x -> x.Log) (fun log x -> { x with Log = log })
let adjustedSlides_ = mkLens (fun x -> x.AdjustedSlides) (fun adjustedSlides x -> { x with AdjustedSlides = adjustedSlides })
let slideImageState_ = mkLens (fun x -> x.SlideImageState) (fun slideImageState x -> { x with SlideImageState = slideImageState })


type OutputSlideInfo =
    { OutputSlideNumber: int
      OSITitleText: string option }

let outputSlideNumber_ = mkLens (fun x -> x.OutputSlideNumber) (fun outputSlideNumber x -> { x with OutputSlideNumber = outputSlideNumber })
let osiTitleText_ = mkLens (fun x -> x.OSITitleText) (fun osiTitleText x -> { x with OSITitleText = osiTitleText })

type DeckProblemLocation =
    { LecturePath: string option
      LogicalSlideNumber: int option
      ProblemOutputSlideNumber: int option
      Placeholder: string option }

let lecturePath_ = mkLens (fun x -> x.LecturePath) (fun lecturePath x -> { x with LecturePath = lecturePath })
let logicalSlideNumber_ = mkLens (fun x -> x.LogicalSlideNumber) (fun logicalSlideNumber x -> { x with LogicalSlideNumber = logicalSlideNumber })
let problemOutputSlideNumber_ = mkLens (fun x -> x.ProblemOutputSlideNumber) (fun problemOutputSlideNumber x -> { x with ProblemOutputSlideNumber = problemOutputSlideNumber })
let placeholder_ = mkLens (fun x -> x.Placeholder) (fun placeholder x -> { x with Placeholder = placeholder })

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

let location_ = mkLens (fun x -> x.Location) (fun location x -> { x with Location = location })
let problem_ = mkLens (fun x -> x.Problem) (fun problem x -> { x with Problem = problem })



//-------------------- Low level type-related functions and constants ---------------------//

let private defaultTreeWidthPct = 33

/// Get the width percentage for a tree, defaulting to 33% if not specified.
let getWidthPct (ts:TreeSpec) = ts.WidthPct |> Option.defaultValue defaultTreeWidthPct




//-------------------------------------------------------------------------------------------------------//
//-------------------- Functions for converting parsed content into Pandoc Markdown ---------------------//
//-------------------------------------------------------------------------------------------------------//

let private approxMarkdownBlankLinePts = 18m

let private deckFontSizeOpt (pts: int) =
    if pts > 0 then Some pts else None

let private effectiveMarkdownTextFontPts (slideNumber: int) (deck: Deck) =
    getMetadataForSlide deck slideNumber
    |> fun md -> md.GlobalTextFontSize
    |> deckFontSizeOpt
    |> Option.map decimal
    |> Option.defaultValue approxMarkdownBlankLinePts

let private vSpaceBlankLines (slideNumber: int) (deck: Deck) (lineUnits: decimal) =
    let textPts = effectiveMarkdownTextFontPts slideNumber deck

    lineUnits * approxMarkdownBlankLinePts / textPts
    |> float
    |> Math.Ceiling
    |> int
    |> max 1
    |> List.replicate <| ""
            
/// Create Pandoc Markdown syntax for two columns, given the content of each column as a list of ParseOutput.
/// the returned value is a list of ParseOutput representing the full markdown for the two columns, 
/// including the necessary column markers.
let twoColumnMD (col1: string list) (col2: string list) : string list=
    let colMark (s:string) = 
        ":::" + if s = "" then "" else " " + s
    let column colContent = 
        [ colMark "column" ] @ colContent @ [ colMark "" ]
    
    [ colMark "columns" ] @
    column col1 @
    column col2 @
    [ colMark "" ]

/// When this function is called, the mermaid block should have been processed and the image has been generated and cached, 
/// so we can construct the link to the cached image based on the hash.
let getMermaidCacheLink (mmInfo: MermaidBlockInfo) : string option =
    failwithf "not inmplemented"

type ParseOutput with
    member this.ToPandocMarkdown (slideNumber: int) (deck: Deck) =
        match this with
        | MDLine text -> [ text ]
        | MDHeader text -> [ $"## {text}" ]
        | MDSection text -> [ $"# {text}" ]
        | MDRule -> [ "---" ]
        | VSpace (lineUnits, isDefault) -> 
            vSpaceBlankLines slideNumber deck lineUnits
        | MermaidBlock mmInfo -> [ getMermaidCacheLink mmInfo |> Option.defaultValue "" ]
        | MetaData metaData -> []

type MainPlaceHolderContent with
    member this.ToPandocMarkdown (slideNumber: int) (deck: Deck) =
        match this with
        | TextHolder po -> po
        | MermaidHolder (mmInfo, po) -> po
        | OtherContent po -> po
        |> List.collect (fun po -> po.ToPandocMarkdown slideNumber deck)

type PlaceHolderLayout with
    member this.ToPandocMarkdown (slideNumber: int) (deck: Deck) =
        match this with
        | TwoColumn (lhs, rhs) ->
            let lhsMD = lhs.ToPandocMarkdown slideNumber deck
            let rhsMD = rhs.ToPandocMarkdown slideNumber deck
            twoColumnMD lhsMD rhsMD
        | OneColumn content ->
            content.ToPandocMarkdown slideNumber deck
        | Section title ->             
            [ $"# {title}" ]


type ParsedSlide with
    member this.ToPandocMarkdown (deck: Deck) =
        let titleText = this.SlideTitle |> Option.defaultValue ""
        match this.Layout with
        | Section s -> [ "" ; $"""# {s}"""]
        | _ -> "" :: $"""# {titleText}""" :: this.Layout.ToPandocMarkdown this.SlideNumber deck


