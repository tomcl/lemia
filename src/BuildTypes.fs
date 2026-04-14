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

type ParseOutput =
    | MDLine of string
    | MDHeader of string
    | MDSection of string
    | MDRule
    | VSpace of lineUnits: decimal * isDefault: bool
    | MermaidBlock of mermaidText: string * hash: string * paddingOpt: int option
    | MetaData of SlideMetadata

with member this.IsHeader = match this with | MDHeader _ | MDSection _ -> true | _ -> false


type PreprocessResult =
    { Markdown: string
      SlidePositions: (int * SlidePosition) list
      SlideMetadata: (int * SlideMetadata) list
      FooterText: string option
      GlobalTextFontSize: int option
      GlobalTextSubListFontSize: int option
      GlobalTableFontSize: int option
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
