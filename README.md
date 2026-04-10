# DECA Slides Pipeline

Builds lecture markdown into PowerPoint presentations with Pandoc, Mermaid rendering, PowerPoint figure export, and PPTX post-processing.

## Build

- `dotnet run --project build.fsproj -- --target Default`
- `dotnet run --project build.fsproj -- --help`

## Requirements

- Microsoft PowerPoint
- Pandoc
- Mermaid CLI (`mmdc`)
- .NET 8 SDK

## Repository structure

### Source inputs

- `lectures/` → lecture markdown sources and sample decks
- `figsrc/` → source material for figure assets
- `pptsrc/` → source `.pptx` files used for exported figure assets
- `template/` → reference PowerPoint template, including `reference.pptx`

### Build outputs and caches

- `assets/` → generated assets mirrored from lecture-relative paths
- `assetCache/` → reusable Mermaid PNG cache and tree-panel image cache
- `out/` → generated presentation `.pptx` files
- `temp/` / system temp dirs → transient intermediate files used during builds
- `.tmp/` → local scratch files created during development

### F# source layout

- `src/BuildTypes.fs` → shared pipeline types and slide metadata types
- `src/Utilities.fs` → common helpers
- `src/SlideImageRendering.fs` → left-panel tree image rendering and caching
- `src/PptFigureRendering.fs` → PowerPoint COM-based figure export helpers
- `src/PptxHelpers.fs` → low-level Open XML / PPTX helper functions
- `src/PptxEditing.fs` → slide-level PPTX post-processing and editing passes
- `src/Preprocess.fs` → markdown preprocessing, Mermaid handling, and metadata parsing
- `src/TransformSlides.fs` → orchestration for assets and presentation generation
- `src/build.fs` → FAKE entry point and targets

## Output structure

Generated outputs mirror lecture-relative paths where practical:

- a lecture markdown file under `lectures/...` produces a presentation under `out/...`
- derived asset folders under `assets/...` use the source file stem with a trailing underscore to avoid collisions
- Mermaid PNGs are cached in `assetCache/` and copied into the required asset locations as needed
- PPTX post-processing runs after Pandoc generation to add tree images, adjust placeholders, and apply table column metadata

## Slide metadata

Slide metadata is written as an HTML comment on a slide, for example:

- `<!-- tree treeindex=3 treewidth=33 -->`

Supported metadata:

- `tree` enables a left tree/image panel on the slide
- `treeindex=<n>` selects which source tree image index to use for that slide
- `treewidth=<n>` sets the tree panel width percentage
- `colwidth=<n>` adjusts the main two-column split so the left column gets `<n>` percent
- `startindex=<n>` resets the running tree image index from this slide onward
- `table<tableIndex>col<colIndex>=<n>` sets one table column width percentage, for example `table1col2=30`

Examples:

- `<!-- tree -->`
- `<!-- tree treewidth=40 -->`
- `<!-- tree treeindex=2 treewidth=35 startindex=2 -->`
- `<!-- colwidth=45 -->`
- `<!-- table1col1=20 table1col2=50 table1col3=30 -->`
- `<!-- table2col1=25 table2col2=75 -->`

## Vertical spacing markers

Standalone `@@` markers can be used in markdown to add extra vertical space between paragraph-like blocks.

Syntax:

- `@@f` adds `f` extra line units at that one paragraph boundary
- `@@f*` updates the running default paragraph spacing baseline from that point onward to `1 + f` line units

Rules:

- the marker line must contain only the marker, apart from surrounding whitespace
- markers are replaced by blank lines in emitted markdown
- markers apply between the nearest eligible blocks on either side
- markers around tables are ignored
- markers inside fenced code and mermaid blocks are ignored as spacing syntax
- spacing inside a list block is not supported; a marker inside a list will split the list

Examples:

- `@@0.5`
- `@@1`
- `@@1.5*`

## Notes

- Slides are generated via Pandoc and then post-processed as Open XML
- Layout is controlled primarily by the PowerPoint template plus post-processing passes
- Mermaid diagrams are rendered automatically
- Table column width adjustment is controlled explicitly per column via metadata
