# Markdown to PowerPoint Slides Conversion Toolchain

Builds lecture markdown into PowerPoint presentations with Pandoc, Mermaid rendering, PowerPoint figure export, and PPTX post-processing.

## What it does

This toolchain turns a lecture folder into a polished PowerPoint deck.

At a high level it:

- reads Pandoc-style markdown slides from `lectures/`
- renders Mermaid diagrams to PNG images
- exports figure slides from source PowerPoint files when needed
- copies and crops named image assets into the generated asset tree
- runs Pandoc to produce a `.pptx`
- post-processes the generated PPTX to apply slide metadata, LHS decoration panels, footer/layout fixes, font sizing, table adjustments, and paragraph spacing

The intended workflow is to edit markdown and supporting assets, then rebuild the deck. 
A typical lecture will rebuild within a few seconds and the generated PPTX is opened immediately for review. 
The build process is designed to be incremental, so only changed slides and assets are re-rendered.	 

## Get started

1. Install the requirements listed below.
2. Put lecture markdown under `lectures/`.
3. Add any supporting lecture-local assets alongside the lecture content, for example `.mmd`, `.pptx`, and `.png` files.
4. Ensure the PowerPoint template exists at `template/reference.pptx`.
5. Run the default build:
   - `dotnet run`
6. Find generated presentations under `out/`.

For a first example, inspect the sample material under `lectures/` and then run a build.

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

- `lectures/` → lecture markdown sources, sample decks, and lecture-local asset sources such as `.mmd`, `.pptx`, and `.png`
- `treeDir/` → source images used for left tree/image panels
- `template/` → reference PowerPoint template, including `reference.pptx`

### Build outputs and caches

- `assets/` → generated assets mirrored from lecture-relative paths
- `assetCache/` → reusable Mermaid PNG cache, tree-panel image cache, and presentation rebuild stamps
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
- `src/TransformAssetShared.fs` → shared asset path and collision helpers
- `src/TransformSlideHelpers.fs` → presentation helper functions used by slide generation
- `src/TransformSlidesAssetsPpt.fs` → PowerPoint-to-PNG asset generation
- `src/TransformSlidesAssetsMermaid.fs` → Mermaid asset generation from `.mmd` sources
- `src/TransformSlidesAssetsImages.fs` → named PNG asset generation
- `src/TransformSlides.fs` → presentation build orchestration and top-level slide generation
- `src/build.fs` → FAKE entry point and targets

## Output structure

Generated outputs mirror lecture-relative paths where practical:

- a lecture markdown file under `lectures/...` produces a presentation under `out/...`
- derived asset folders under `assets/...` use the source file stem with a trailing underscore to avoid collisions
- Mermaid PNGs are cached in `assetCache/` and copied into the required asset locations as needed
- presentation rebuild stamp files are stored under `assetCache/presentation/`
- PPTX post-processing runs after Pandoc generation to add tree images, adjust placeholders, and apply table column metadata

## Notes

- Slides are generated via Pandoc and then post-processed as Open XML
- Layout is controlled primarily by the PowerPoint template plus post-processing passes
- Mermaid diagrams are rendered automatically
- Table column width adjustment is controlled explicitly per column via metadata

# Markdown syntax

Markdown is Pandoc Markdown with embedded Mermaid and the extensions documented below.

Typically Pandoc slides consist of two columns mapped to "two contents placeholder" or "one contnet placeholder" layouts. Typically:

- LH textbox, RH image
- single textbox
- single image.

## Columns

Two columns are supported by a single `---` line delimiter. `::: Columns` syntax is not expected to be used.

## Trees

Any slide can be tagged with a "tree". In that case a nature picture will occupy whole height the LH 33% of the slide. the rest of the layout will be shrunk to fit the smaller space.

Tree panel images are loaded from `treeDir/`.

- add pictures by copying portrait `.jpg` or `.jpeg` files into `treeDir/`
- delete pictures by removing them from `treeDir/`
- images are used in filename sort order, so renaming a file changes its position in the sequence
- if you use `treeindex` or `startindex`, adding, deleting, or renaming files can shift which picture index each slide resolves to
- non-portrait images are ignored

## Mermaid

Mermaid diagrams use fenced code blocks with an optional attribute block on the opening fence:

- ```` ```mermaid{fontSize=24 padding=10}```` 

Supported attributes:

- `fontSize=<n>` sets the Mermaid render font size in pixels
- `padding=<n>` adds image padding around the rendered diagram before it is embedded

Example:

- ```` ```mermaid{fontSize=24 padding=10}````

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


