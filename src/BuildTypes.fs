module BuildTypes


type TreeSpec =
    { Index: int option
      WidthPct: int option }


type TableCol =
    { TableIndex: int
      ColIndex: int
      ColAdjust: int }

type SlideMetadata = {
    Tree : TreeSpec option; 
    ColAdjust: int option
    StartIndex: int option
    TableColAdjust: TableCol list
    }

module SlideMetadata =
    let empty: SlideMetadata = {Tree = None; ColAdjust = None; StartIndex = None; TableColAdjust = []}

type ParseOutput =
    | MDLine of string
    | MDHeader of string
    | MDSection of string
    | MDRule
    | MermaidBlock of mermaidText: string * hash: string * paddingOpt: int option
    | MetaData of SlideMetadata

with member this.IsHeader = match this with | MDHeader _ | MDSection _ -> true | _ -> false


type PreprocessResult =
    { Markdown: string
      SlideMetadata: (int * SlideMetadata) list
      AssetSummaries: (string * int) list }

type SlideImageState =
    { UnzipDirOpt: string option
      TreeIndex: int }

module SlideImageState =
    let empty =
        { UnzipDirOpt = None
          TreeIndex = 0 }
//-------------------- Low level type-related functions and constants ---------------------//

let defaultTreeWidthPct = 33

/// Get the width percentage for a tree, defaulting to 33% if not specified.
let getWidthPct (ts:TreeSpec) = ts.WidthPct |> Option.defaultValue defaultTreeWidthPct
