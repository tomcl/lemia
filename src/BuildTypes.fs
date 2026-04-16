module BuildTypes

open System

/// Paths to externally installed tools used by the build pipeline.
type ToolPaths =
    { PandocExe: string
      MmdcCmd: string }

/// Paths used when exporting `.pptx` figure sources into PNG assets.
type PptFigurePaths =
    { TempDir: string
      LecturesDir: string
      AssetsDir: string }

/// Paths used when generating Mermaid diagram assets.
type MermaidPaths =
    { TempDir: string
      LecturesDir: string
      AssetsDir: string }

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


type TreeSpec =
    { Index: int option
      WidthPct: int option }


type TableCol =
    { TableIndex: int
      ColIndex: int
      ColAdjust: int }


type ContentRegion =
    | Sole
    | Left
    | Right


type ParagraphVSpace =
    { BoundaryIndex: int
      Region: ContentRegion
      LineUnits: decimal }

type SlidePosition =
    { SectionslidesBefore: int
      TitleText: string option }

type SlideMetadata = {
    Tree : TreeSpec option; 
    ColAdjust: int option
    StartIndex: int option
    TableFontSize: int option
    TextFontSize: int option
    TableColAdjust: TableCol list
    ParagraphVSpace: ParagraphVSpace list
    DefaultParagraphVSpace: decimal option
    SlidePosition: SlidePosition
    }

module SlideMetadata =
    let emptyPosition: SlidePosition =
        { SectionslidesBefore = 0
          TitleText = None }

    let empty: SlideMetadata =
        { Tree = None
          ColAdjust = None
          StartIndex = None
          TableFontSize = None
          TextFontSize = None
          TableColAdjust = []
          ParagraphVSpace = []
          DefaultParagraphVSpace = None
          SlidePosition = emptyPosition }

    let isEmpty (md: SlideMetadata) = md = empty


    let getMetaDebugging (md: SlideMetadata) =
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

                match md.ColAdjust with
                | Some width -> yield sprintf "column width: %d%%" width
                | None -> ()

                match md.StartIndex with
                | Some index -> yield sprintf "start index: %d" index
                | None -> ()

                match md.DefaultParagraphVSpace with
                | Some lineUnits -> yield sprintf "default paragraph spacing: %M line(s)" lineUnits
                | None -> ()

                match md.ParagraphVSpace with
                | [] -> ()
                | tweaks ->
                    yield "paragraph spacing tweaks:"

                    for tweak in tweaks do
                        yield sprintf "  - boundary %d, region %A: %M line(s)" tweak.BoundaryIndex tweak.Region tweak.LineUnits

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

type MermaidGenDetails =
    { 
      /// size of generated mermaid image in pixels.
      MSize: XYSize
      /// from attributes of mermaid block, or defaults when not specified
      MFontSize: int option
      /// from attributes of mermaid block, in pixels. NB MSize includes 2*padding in its dimensions
      MPadding: int 
    }



type MermaidBlockInfo =
    { MermaidText: string
      /// hash of the mermaid text, used for caching
      Hash: string
      /// padding in pixels from attributes, used for diagnostics and downstream processing
      PaddingPxOpt: int option
      /// font size in points from attributes, used for diagnostics and downstream processing
      FontSizePxOpt: int option
    }

type ParseOutput =
    | MDLine of string
    | MDHeader of string
    | MDSection of string
    | MDRule
    | VSpace of lineUnits: decimal * isDefault: bool
    | MermaidBlock of MermaidBlockInfo
    | MetaData of SlideMetadata


with member this.IsHeader = match this with | MDHeader _ | MDSection _ -> true | _ -> false


type MainPlaceHolderContent =
    | TextHolder of ParseOutput list
    | MermaidHolder of MermaidBlockInfo
    | OtherContent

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


type ParsedSlide =
    { 
      /// logical slide number in the source markdown, starting at 1 for the first slide. 
      /// Pandoc may inbtroduce "overflow2 slides but this is an error that will stop processing.
      /// with no such errors than logical slide number should match the output slide number, 
      /// but in the presence of overflow slides, logical slide number will be less than output slide number.
      SlideNumber: int
      /// Each slide may have a single optional metadata line
      MetaLine: SlideMetadata option
      /// The layout of the slide, determined by the presence a possible column break or 
      /// (first slide only) a YAML block, and used to guide downstream processing.
      Layout: PlaceHolderLayout 
    }

type Deck =
    { 
    /// The first slide contains YAML per-presnetation metadata recognised by Pandoc (different from this repo's per-slide metadata).
    /// In addition this YAML data, if present before the first slide or section header, causes pandoc to create an initial title slide.
    /// If the presentation has no initial FirstSlideLayout then Pandoc uses per-presentation defaults and creates no initial title slide.
    /// The first slide of the presentation (logical number 1) then derives from the first slide or section header.
      FirstSlide: ParseOutput list option
      Slides: ParsedSlide list
      FooterText: string option
      GlobalTextFontSize: int option
      GlobalTextSubListFontSize: int option
      GlobalTableFontSize: int option
      AssetSummaries: (string * int) list 
    }


type PreprocessResult =
    { Markdown: string
      ParsedMarkdown: ParseOutput list
      SlidePositions: (int * SlidePosition) list
      SlideMetadata: (int * SlideMetadata) list
      FooterText: string option
      GlobalTextFontSize: int option
      GlobalTextSubListFontSize: int option
      GlobalTableFontSize: int option
      MainPlaceHolderContent: (int * MainPlaceHolderContent) list
      MermaidBlockInfo: (string * MermaidGenDetails) list
      AutoCorrectWarnings: bool
      AssetSummaries: (string * int) list }

type SlideImageState =
    { TreeIndex: int }

module SlideImageState =
    let empty =
        { TreeIndex = 0 }

type PresentationPostProcessState =
    { ParseOutput: PreprocessResult
      UnzipDir: string
      Log: bool
      AdjustedSlides: Set<int>
      SlideImageState: SlideImageState }


type OutputSlideInfo =
    { OutputSlideNumber: int
      OSITitleText: string option }

type DeckProblemLocation =
    { LecturePath: string option
      LogicalSlideNumber: int option
      OutputSlideNumber: int option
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
//-------------------- Low level type-related functions and constants ---------------------//

let defaultTreeWidthPct = 33

/// Get the width percentage for a tree, defaulting to 33% if not specified.
let getWidthPct (ts:TreeSpec) = ts.WidthPct |> Option.defaultValue defaultTreeWidthPct
