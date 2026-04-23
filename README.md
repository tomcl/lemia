# lemia

Builds lecture markdown into PowerPoint presentations with Pandoc, Mermaid rendering, PowerPoint figure export, and PPTX post-processing.

This toolchain currently only works on Windows.

## What it does

This toolchain turns a lecture folder into a polished PowerPoint deck.

It is currently a Windows-only workflow because it depends on desktop Microsoft PowerPoint.

At a high level it:

- reads Pandoc-style markdown slides from `lectures/`
- renders Mermaid diagrams to PNG images
- exports figure slides from source PowerPoint files when needed
- copies and crops named image assets into the generated asset tree
- runs Pandoc to produce a `.pptx`
- post-processes the generated PPTX to apply slide metadata, LHS decoration panels, footer/layout fixes, font sizing, table adjustments, and paragraph spacing

The intended workflow is to edit markdown and supporting assets, then rebuild the deck.
A typical lecture often rebuilds within a few seconds, and the generated PPTX is opened immediately for review.
The build process is designed to be incremental, so only changed slides and assets are re-rendered.

For a quick tour of the main features, start with `lectures/samples/showcase.md`.

## Get started

### Published lemia release

The easiest way to try lemia is to download the published Windows release zip from the repository releases page.

1. Download the latest `lemia-win-x64.zip` release.
2. If Windows shows an **Unblock** checkbox in the zip file properties, tick it before extracting.
3. Extract the zip to a normal writable folder.
4. Run `Run-lemia.bat` from the extracted top-level folder.
5. If you need to add prerequisite software do so as instructed, then rerun 4.
6. Find the sample lecture sources under `workspace/lectures/samples/` and generated presentations under `workspace/out/`.

The published release includes:

- `app/` with the `lemia.exe` CLI and bundled template
- `workspace/lectures/samples/` with sample lecture markdown
- `workspace/treeDir/` with sample tree images

The published release still requires Windows, Microsoft PowerPoint, Pandoc, and Mermaid CLI (`mmdc`), but it does not require a local .NET SDK installation.

### Onboarding: the metadata that matters first

Most new users only need three per-slide metadata keys to get started:

- `tree` — turn on the left-hand tree / image panel for a slide
- `treewidth` — control how much width that left panel takes
- `colwidth` — control the left/right split on two-column slides

These are the most useful slide-level layout controls for ordinary authoring.

The most important deck-wide YAML settings to know early are:

- `textfontsize`
- `lineheight`
- `paragraphspace`

Advanced deck-wide YAML settings also include:

- `autosize: true|false` — enable or disable placeholder autosizing for the whole deck

Those are reasonable global defaults to configure for a lecture or course style.

Most other metadata options are better treated as advanced fine-tuning.

### Getting started for developers

#### Requirements

This workflow currently assumes:

- Windows
- Microsoft PowerPoint
- Pandoc
- Mermaid CLI (`mmdc`)
- .NET 8 SDK

#### First run

The repo already includes sample decks in `lectures/samples/`. To try the pipeline immediately:

**Clone this repo to a Windows PC**

1. Run the prerequisite check:
   ```
   .\setup.ps1
   ```
   This checks every requirement and prints a pass/fail with download links for anything missing.
2. Once all checks pass, build the sample decks:
   ```
   dotnet run
   ```
3. Find generated presentations under `out/`.

To create your own lecture, copy `lectures/samples/my-first-lecture.md` to `lectures/your-lecture-name.md` and edit it. Add lecture-local assets (`.mmd`, `.pptx`, `.png`) alongside the markdown file. The PowerPoint template at `template/reference.pptx` can be replaced with your own if you want a different slide design.

When starting out, focus first on:

- per-slide metadata: `tree`, `treewidth`, `colwidth`
- deck-wide YAML: `textfontsize`, `lineheight`, `paragraphspace`

Advanced text sizing controls:

- YAML `autosize: false` disables text placeholder autosizing for the whole presentation
- per-slide `fontadjust=<n>` adjusts eligible text placeholders by `n` percent after sizing
- per-slide `fontadjustlhs=<n>` / `fontadjustrhs=<n>` target the left/right eligible placeholder on two-column slides, or the sole eligible placeholder on one-column slides

Leave the many other metadata options for later unless you have a specific layout problem to solve.

Sample decks included:

- `lectures/samples/my-first-lecture.md` → annotated starter template; copy and adapt this
- `lectures/samples/showcase.md` → broad feature showcase
- `lectures/samples/mathsamples.md` → LaTeX math support checklist

For a quick syntax reference while authoring, see `CHEATSHEET.md`.

## Build

The commands in this section are the developer / repo-clone workflow.

Recommended command:

- `dotnet run`

Other useful commands:

- `dotnet run --project build.fsproj -- --target Default`
- `dotnet run --project build.fsproj -- --help`

Common targets include:

- `Setup`
- `BuildFiguresFromPptx`
- `BuildMermaidSVGs`
- `BuildPresentations`
- `Default`

## How authoring works

- lecture markdown lives under `lectures/`
- lecture-local asset sources can live alongside lecture content, for example `.mmd`, `.pptx`, and `.png`
- in practice, lectures are expected to start with a YAML front matter block to define the title slide and footer, and can also carry other deck-wide metadata
- generated assets are written under `assets/`
- reusable caches are written under `assetCache/`
- generated presentations are written under `out/`
- left-hand decoration panel images come from `treeDir/`

## Sample and asset conventions

### Lecture-local generated assets

The pipeline supports referencing generated assets by their expected asset paths.

Examples:

- `datapath.mmd` can provide `datapath.png`
- `testpptx.pptx` can provide exported images under `testpptx_/`, for example `testpptx_/slide_001.png`

Derived asset folders use the source file stem with a trailing underscore to avoid collisions.

### Tree panel images

Tree / left-hand decoration panel images are loaded from `treeDir/`.

The repo ships with placeholder images in `treeDir/`. Replace them with your own portrait `.jpg` or `.jpeg` files before use.

- add images by copying portrait `.jpg` or `.jpeg` files into `treeDir/`
- remove images by deleting them from `treeDir/`
- images are used in filename sort order
- renaming, adding, or deleting files can change which image index a slide resolves to
- if you use `treeindex` or `startindex`, keep this ordering in mind
- non-portrait images are ignored

## Repository structure

### Source inputs

- `lectures/` → lecture markdown sources, sample decks, and lecture-local asset sources such as `.mmd`, `.pptx`, and `.png`
- `lectures/samples/showcase.md` → sample lecture demonstrating the main slide-generation features
- `lectures/samples/mathsamples.md` → sample lecture focused on LaTeX math support and limitations
- `treeDir/` → source images used for left tree/image panels
- `template/` → reference PowerPoint template, including `reference.pptx`

### Build outputs and caches

- `assets/` → generated assets mirrored from lecture-relative paths
- `assetCache/` → reusable Mermaid PNG cache, tree-panel image cache, and presentation rebuild stamps
- `assetCache/presentation/` → presentation rebuild stamp files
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

## Markdown features

Markdown is Pandoc Markdown with embedded Mermaid and the extensions documented below.

### Slide structure

Slides are separated by `---` (a horizontal rule on its own line). Each heading or `---` in the source creates a new slide. For example:

```markdown
## Slide one

Content for slide one.

---

## Slide two

Content for slide two.
```

Typically Pandoc slides here are used as:

- LH textbox, RH image
- single textbox
- single image.

## Global metadata in YAML front matter

In practice, lecture markdown is expected to start with a YAML front matter block.

This is normally used to define the title slide and footer, and can also carry other deck-wide settings such as:

- `title`
- `subtitle`
- `author`
- `footer`
- `treedir`
- `textfontsize`
- `textsublistfontsize`
- `tablefontsize`

Example:

```yaml
---
title: Sample lecture
footer: Lecture footer text
treedir: treeDir
textfontsize: 22
textsublistfontsize: 18
tablefontsize: 16
---
```

The font-size keys apply globally to the whole deck.

## Columns

Two columns are supported by a single `---` line delimiter. `::: Columns` syntax is not expected to be used.

## Trees

Any slide can be tagged with a `tree`. In that case a left-hand decoration image occupies the full slide height on the left, and the remaining layout is shrunk to fit the reduced space.

## Mermaid

Mermaid diagrams use fenced code blocks with an optional attribute block on the opening fence:

- ```` ```mermaid{fontSize=24 padding=10}```` 

Supported attributes:

- `fontSize=<n>` sets the Mermaid render font size in pixels
- `scale=<f>` adds padding around the diagram, making it appear smaller within its placeholder (e.g. `scale=1.5`). Must be ≥ 1.0; higher values add more whitespace around the diagram.
- `padding=<n>` adds image padding around the rendered diagram before it is embedded

Example:

- ```` ```mermaid{fontSize=24 scale=1.5 padding=10}````

## Math

Standard Pandoc math often works well in this workflow, including:

- inline math
- display math
- many common fractions, roots, scripts, matrices, and aligned equations

Math output should still be checked visually in PowerPoint.

For practical examples and limitations, see:

- `lectures/samples/mathsamples.md`

## Slide metadata

Slide metadata is written as a `%%` metadata line on a slide, for example:

- `%% tree treeindex=3 treewidth=33`

Supported metadata:

- `tree` enables a left tree/image panel on the slide
- `treeindex=<n>` selects which source tree image index to use for that slide
- `treewidth=<n>` sets the tree panel width percentage
- `colwidth=<n>` adjusts the main two-column split so the left column gets `<n>` percent
- `startindex=<n>` resets the running tree image index from this slide onward
- `textfontsize=<n>` sets the text font size for that slide
- `tablefontsize=<n>` sets the table font size for that slide
- `table<tableIndex>col<colIndex>=<n>` sets one table column width percentage, for example `table1col2=30`

Examples:

- `%% tree`
- `%% tree treewidth=40`
- `%% tree treeindex=2 treewidth=35 startindex=2`
- `%% textfontsize=24`
- `%% tablefontsize=16`
- `%% colwidth=45`
- `%% table1col1=20 table1col2=50 table1col3=30`
- `%% table2col1=25 table2col2=75`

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

## Notes and limitations

- this is currently a Windows-only workflow
- slides are generated via Pandoc and then post-processed as Open XML
- layout is controlled primarily by the PowerPoint template plus post-processing passes
- Mermaid diagrams are rendered automatically
- table column width adjustment is controlled explicitly per column via metadata
- this is not a full LaTeX document build workflow
- some math constructs may compile but still need visual checking in PowerPoint
- tree images must be portrait `.jpg` / `.jpeg`
- some layout behavior depends on Pandoc placeholder selection and the PowerPoint template
- slide content overrun is detected and reported; major overrun is a hard error

## Troubleshooting

Common problems:

- PowerPoint not found  
  Install desktop Microsoft PowerPoint.

- Pandoc not found  
  Install Pandoc and ensure the expected executable path exists.

- Mermaid CLI not found  
  Install Mermaid CLI globally, for example via npm.

- Missing asset referenced from markdown  
  Check the referenced path and confirm the source asset or generated asset exists in the expected lecture-local or shared location.

- No portrait tree images found  
  Add portrait `.jpg` or `.jpeg` files to `treeDir/`.

- PPTX locked during rebuild  
  Close the generated presentation in PowerPoint and rebuild.

## Notes for developers

- Pandoc produces the initial `.pptx`
- Open XML post-processing then applies metadata-driven layout and formatting fixes
- asset generation is split from presentation generation
- sample decks under `lectures/samples/` should be kept aligned with repo features as the pipeline evolves


