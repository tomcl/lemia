# LEMIA

Builds lecture markdown into polished PowerPoint presentations.

lemia is a Windows tool for university teaching: write slides in Markdown, get a PowerPoint deck. It handles layout, fonts, tables, diagrams, and left-hand decoration panels automatically.

## What you get

<!-- TODO: replace placeholder paths with real screenshots -->

A clean slide with left-hand tree panel and bulleted content:

![Slide with tree panel](docs/images/screenshot-tree-panel.PNG)

A two-column layout with text and image:

![Two-column slide](docs/images/screenshot-two-column.PNG)

A Mermaid diagram rendered automatically from a fenced code block:

![Mermaid diagram slide](docs/images/screenshot-mermaid.PNG)

A table with controlled column widths:

![Table slide](docs/images/screenshot-table.PNG)

![Inline and dispaly latx math](docs/images/screenshot-math.PNG)

The authoring loop is fast: edit a `.md` file, run lemia, and the updated deck opens in PowerPoint. Typical rebuilds take a few seconds. Only changed slides are re-rendered.

## Is this for you?

Lemia is a good fit if you:

- write lecture slides regularly and want a plain-text source format
- want consistent layout and fonts across a whole deck without manual PowerPoint work
- use Mermaid diagrams, LaTeX math, or need to embed exported PowerPoint figures
- want left-hand decoration panels (portrait images alongside slide content)

lemia is **not** a general-purpose presentation tool. It is designed for university lecture decks with a specific layout style. You control layout through metadata in the markdown, not by dragging objects in PowerPoint.

lemia is Windows-only. It requires desktop Microsoft PowerPoint.

## Get started (end users)

Download the published release and follow the included `README.txt`. No .NET SDK or developer tooling required.

The release includes sample lecture sources under `workspace/lectures/samples/`. Start with `workspace/lectures/samples/my-first-lecture.md`.

Requirements for the release:

- Windows
- Microsoft PowerPoint
- Pandoc
- Mermaid CLI (`mmdc`)

## Get started (developers)

### Requirements

- Windows
- Microsoft PowerPoint
- Pandoc
- Mermaid CLI (`mmdc`)
- .NET 8 SDK

### First run

1. Clone this repo to a Windows PC.
2. Run the prerequisite check:
   ```
   .\setup.ps1
   ```
   This checks every requirement and prints a pass/fail with download links for anything missing.
3. Once all checks pass, build the sample decks:
   ```
   dotnet run
   ```
4. Find generated presentations under `out/`.

To create your own lecture, copy `lectures/samples/my-first-lecture.md` to `lectures/your-lecture-name.md` and edit it. Add lecture-local assets (`.mmd`, `.pptx`, `.png`) alongside the markdown file. The PowerPoint template at `template/reference.pptx` can be replaced with your own if you want a different slide design.

For a quick syntax reference while authoring, see `CHEATSHEET.md`.

Sample decks included:

- `lectures/samples/my-first-lecture.md` — annotated starter template; copy and adapt this
- `lectures/samples/showcase.md` — broad feature showcase
- `lectures/samples/mathsamples.md` — LaTeX math support

### Build targets

- `dotnet run` — default build (recommended)
- `dotnet run --project build.fsproj -- --target <Target>`
- `dotnet run --project build.fsproj -- --help`

Available targets: `Setup`, `BuildFiguresFromPptx`, `BuildMermaidSVGs`, `BuildPresentations`, `Default`, `Rebuild`, `Clean`, `CleanCache`

Useful flags: `--log`, `--savetmp`, `--debugmeta`, `--backtrace`

## How authoring works

Lecture markdown lives under `lectures/`. Each `.md` file produces one `.pptx` under `out/`.

A minimal lecture looks like:

```markdown
---
title: My Lecture
footer: Course name · Week 1
textfontsize: 22
---

## First slide

Content for the first slide.

---

## Second slide

Left column content.

---

![](my-image.png)
```

A `##` or `#` heading starts a slide; a bare `---` also separates columns on a two-column slide.

For a full annotated example, open `lectures/samples/my-first-lecture.md`.

## Global metadata (YAML front matter)

Every lecture should start with a YAML front matter block:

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

Key settings:

- `title`, `subtitle`, `author` — title slide content
- `footer` — footer text on every slide
- `treedir` — folder of portrait images for left-hand decoration panels
- `textfontsize`, `textsublistfontsize`, `tablefontsize` — global font sizes
- `lineheight`, `paragraphspace` — global spacing
- `autosize: true|false` — enable or disable placeholder autosizing


## Per-slide metadata

Add a single `%%` metadata line anywhere on a slide:

```
%% tree treewidth=35 colwidth=45
```

Common keys:

- `tree` — enable left-hand image panel on this slide
- `treewidth=<n>` — tree panel width as a percentage
- `table<i>col<j>=<n>` — column width percentage for table `i`, column `j`
- `colwidth=<pct>` — left column width percentage on two-column slides

Advanced Keys:

- `fontadjust=<pct>` — %age adjust the font size, typically for small corrections to text autosizing
- `startindex=<n>` — reset running tree image index from this slide
- `textfontsize=<n>` — text font size for this slide
- `tablefontsize=<n>` — table font size for this slide
- `fontadjust=<n>` — adjust eligible text placeholders by `n` percent after sizing
- `fontadjustlhs=<n>` / `fontadjustrhs=<n>` — target left or right placeholder
- `treeindex=<n>` — which tree image to use


Examples:

```
%% tree
%% tree treewidth=40
%% tree treeindex=2 treewidth=35 startindex=2
%% textfontsize=24
%% colwidth=45
%% table1col1=20 table1col2=50 table1col3=30
```

## Columns

A single `---` delimiter between content blocks on the same slide creates a two-column layout — left column before the delimiter, right column after:

```markdown
## Two-column slide

Left column text.

---

![](right-image.png)
```

Use `colwidth=<n>` in the slide metadata to control the left column width percentage.

## Tree panels

Any slide can carry a left-hand decoration panel by adding `tree` to its metadata:

```
%% tree treewidth=35
```

Portrait `.jpg` / `.jpeg` images are loaded from the folder specified by `treedir` in the YAML front matter. Images are assigned to slides in filename sort order. Replace the sample images in `treeDir/` with your own before use.

Tree panels are optional — slides without `tree` in their metadata are unaffected.

## Mermaid

Fenced Mermaid blocks are rendered automatically:

````markdown
```mermaid{fontSize=24 scale=1.5 padding=10}
graph TD
    A --> B
```
````

Supported attributes: `fontSize=<n>`, `scale=<f>` (≥ 1.0, adds whitespace), `padding=<n>`.

## Math

Standard Pandoc math works for inline and display math, fractions, roots, scripts, matrices, and aligned equations. Check output visually in PowerPoint.

See `lectures/samples/mathsamples.md` for practical examples and known limitations.

## Vertical spacing markers

Standalone `@@` markers add extra vertical space at paragraph boundaries:

- `@@0.5` — add 0.5 line units at this boundary
- `@@1.5*` — add 1.5 units and update the running default from here

Rules: marker must be on its own line; ignored around tables and inside fenced blocks; a marker inside a list splits the list into two blocks.

## Repository structure

### Source inputs

- `lectures/` — lecture markdown and lecture-local assets (`.mmd`, `.pptx`, `.png`)
- `treeDir/` — portrait images for tree panels
- `template/reference.pptx` — PowerPoint template

### Build outputs

- `assets/` — generated assets
- `assetCache/` — Mermaid PNG cache, tree-panel image cache, rebuild stamps
- `out/` — generated `.pptx` files

### F# source layout

- `src/BuildTypes.fs` — shared pipeline types
- `src/Utilities.fs` — common helpers
- `src/Preprocess.fs` — markdown preprocessing and metadata parsing
- `src/TransformSlides.fs` — presentation build orchestration
- `src/PptxEditing.fs` — PPTX post-processing passes
- `src/PptxFonts.fs` — font sizing
- `src/PptxFooter.fs` — footer and decoration
- `src/PptxAlign.fs` — image alignment
- `src/PptxMath.fs` — LaTeX math
- `src/PptxLineEditing.fs` — line-level spacing
- `src/DeckQualityDetect.fs` — overrun and quality detection
- `src/DeckQualityCorrect.fs` — auto-correction of quality warnings
- `src/SlideImageRendering.fs` — tree image rendering and caching
- `src/TransformSlidesAssetsMermaid.fs` — Mermaid asset generation
- `src/TransformSlidesAssetsPpt.fs` — PowerPoint figure export
- `src/TransformSlidesAssetsImages.fs` — named PNG asset generation

## Notes and limitations

- Windows-only; requires desktop Microsoft PowerPoint
- Layout is controlled by the PowerPoint template plus post-processing; not by dragging objects
- Table column widths are set explicitly per column via metadata
- Tree images must be portrait `.jpg` / `.jpeg`
- Some math constructs need visual checking in PowerPoint
- Slide content overrun is detected; major overrun is a hard error
- Close PowerPoint before rebuilding a deck that is currently open

## Troubleshooting

**PowerPoint not found** — Install desktop Microsoft PowerPoint.

**Pandoc not found** — Install Pandoc and ensure the expected executable path exists.

**Mermaid CLI not found** — Install Mermaid CLI globally via npm.

**Missing asset** — Check the referenced path; confirm the source or generated asset exists in the expected lecture-local location.

**No portrait tree images found** — Add portrait `.jpg` / `.jpeg` files to `treeDir/`, or omit `treedir` from YAML and don't use `tree` on any slide.

**PPTX locked during rebuild** — Close the generated presentation in PowerPoint and rebuild.

## Tests

```bash
dotnet test tests/DecaSlides.Tests
# or with Expecto filter support:
dotnet run --project tests/DecaSlides.Tests/DecaSlides.Tests.fsproj
```
