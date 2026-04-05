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