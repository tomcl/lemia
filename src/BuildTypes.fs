module BuildTypes

type TreeSpec =
    { Index: int option
      WidthPct: int option }


type SlideMetadata =
    { Tree: TreeSpec option }

module SlideMetadata =
    let empty = { Tree = None }

type PreprocessResult =
    { Markdown: string
      SlideMetadata: (int * SlideMetadata) list }

type ParseOutput =
    | MDLine of string
    | MDHeader of string
    | MermaidBlock of mermaidText: string * hash: string * paddingOpt: int option
    | TreeMeta of TreeSpec

//-------------------- Low level type-related functions and constants ---------------------//

let defaultTreeWidthPct = 33

/// Get the width percentage for a tree, defaulting to 33% if not specified.
let getWidthPct (ts:TreeSpec) = ts.WidthPct |> Option.defaultValue defaultTreeWidthPct
