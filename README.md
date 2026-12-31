# LEMIA

Builds lecture markdown into polished PowerPoint presentations.

lemia is a tool for university teaching: write slides in Markdown, get a PowerPoint deck. It handles layout, fonts, tables, diagrams, and left-hand decoration panels automatically. The build pipeline runs on Windows and macOS; one optional step (exporting figures from `.pptx` source files) requires Microsoft PowerPoint and is Windows-only.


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

The authoring loop is fast: run `lemia` (or `dotnet run`) once and it stays running in watch mode — edit a `.md` file and the updated deck reopens in PowerPoint at the slide you changed. Typical rebuilds take a few seconds. Only changed slides are re-rendered. Pass `--nowatch` for a one-shot build that exits when done.

## Is this for you?

Lemia is a good fit if you:

- write lecture slides regularly and want a plain-text source format
- want consistent layout and fonts across a whole deck without manual PowerPoint work
- want to write math in latex, and have excellent code syntax highlighting for many languages
- use Mermaid diagrams, LaTeX math, or need to embed exported PowerPoint figures
- want left-hand decoration panels (portrait images alongside slide content)

Lemia is **not** a general-purpose presentation tool. It is designed for university lecture decks with a specific layout style. You control layout through metadata in the markdown, not by dragging objects in PowerPoint. You can make changes to the generated powerpoint: but they will not persist regeneration from new markdown.

## Get started (end users — Windows release)

A pre-built Windows release ships as a zip. Download it, unzip, and follow the included `README.txt` — no .NET SDK required. The release includes sample lecture sources under `workspace/lectures/samples/`; start with `workspace/lectures/samples/my-first-lecture.md`.

Requirements for the release:

- Windows
- Microsoft PowerPoint
- Pandoc
- Mermaid CLI (`mmdc`)

## Get started (end users - macOS release)

There is no pre-built macOS release yet. For now, macOS users should follow the instructions for [First run: Macos](#first-run-macos).

You do **not** need a Microsoft developer account. 

All other prerequisites can be installed with Homebrew; see [First run: macOS](#first-run-macos).

## Get started (developers / building from source)

### Requirements

NB - on macOS these can all be installed via `brew` as detailed under [First run: macOS](#first-run-macos).

- .NET 10 SDK (Windows or macOS)
- Pandoc
- Mermaid CLI (`mmdc`) — on macOS, install Chromium with Homebrew so Mermaid has a local headless browser available
- Chrome
- **Windows only**: Microsoft PowerPoint (used by `BuildFiguresFromPptx` to export `.pptx → PNG` figures; the rest of the pipeline runs without it)

### First run: Windows

1. Clone this repo to a Windows PC.
2. Run the prerequisite check:
   ```
   .\setup.ps1
   ```
   This checks every requirement and prints a pass/fail with download links for anything missing.
3. Once all checks pass, build the sample decks and enter watch mode:
   ```
   dotnet run
   ```
   This does an initial build, then watches `lectures/`, `template/`, and `treeDir/`.
   Edit any markdown and the relevant deck rebuilds and reopens automatically. Pass
   `--nowatch` to do a one-shot build and exit.
4. Find generated presentations under `out/`.

### First run: macOS

1. Open Terminal.

2. Install Apple's Command Line Tools:
   ```
   xcode-select --install
   ```
   This is a macOS command, not a Homebrew command.

3. Install Homebrew if you do not already have it:
   ```
   /bin/bash -c "$(curl -fsSL https://raw.githubusercontent.com/Homebrew/install/HEAD/install.sh)"
   ```
   Then verify it:
   ```
   brew --version
   ```

4. Install the required tools with Homebrew:
   ```
   brew install --cask dotnet-sdk chromium
   brew install pandoc mermaid-cli
   ```
   Chromium is installed explicitly so Mermaid can render diagrams without depending on Puppeteer's bundled browser download, which can have version mismatch issues.

5. Clone this repo and move into it:
   ```
   git clone <repo-url>
   cd <repo-folder>
   ```


6. Build the sample decks and enter watch mode:
   ```
   dotnet run
   ```
   Watch mode does an initial build, then keeps running and rebuilds any deck whose
   markdown you edit. Add `--nowatch` for a one-shot build that exits when done.

7. Find generated presentations under `out/`. Open them in Keynote or Microsoft PowerPoint for Mac.

`BuildFiguresFromPptx` is skipped automatically on macOS (it requires PowerPoint COM); the rest of the pipeline runs unchanged.

#### Troubleshooting macOS install

If `./setup.sh` will not execute give it execute permission:
```
chmod +x ./setup.sh
```

If `mmdc` still fails with a Puppeteer / Chromium error, point Puppeteer at the Homebrew-installed Chromium explicitly:
```
brew install --cask chromium
export PUPPETEER_EXECUTABLE_PATH="/Applications/Chromium.app/Contents/MacOS/Chromium"
```

### Tool-discovery overrides

The build searches platform-specific locations for Pandoc and Mermaid CLI, then falls back to `$PATH`. Override the search with:

- `DECASLIDES_PANDOC=/path/to/pandoc`
- `DECASLIDES_MMDC=/path/to/mmdc`
- `DECASLIDES_FORCE_PLATFORM=windows|macos|linux` — exercise a different platform's code paths (e.g. test the macOS path on Windows; pair with the override env vars above so tools still resolve)

To create your own lecture, copy `lectures/samples/my-first-lecture.md` to `lectures/your-lecture-name.md` and edit it. Add lecture-local assets (`.mmd`, `.pptx`, `.png`) alongside the markdown file. The PowerPoint template at `template/reference.pptx` can be replaced with your own if you want a different slide design.

For a quick syntax reference while authoring, see `CHEATSHEET.md`.

Sample decks included:

- `lectures/samples/my-first-lecture.md` — annotated starter template; copy and adapt this
- `lectures/samples/showcase.md` — broad feature showcase (macOS uses `showcase-macos.md` instead, since one slide demonstrates the Windows-only PowerPoint figure export; both produce `out/samples/showcase.pptx`)
- `lectures/samples/mathsamples.md` — LaTeX math support

### Build targets

- `dotnet run` — initial build, then watch mode (the default)
- `dotnet run --project build.fsproj -- --nowatch` — initial build, then exit (the previous default; use this in CI/scripts)
- `dotnet run --project build.fsproj -- --target <Target>`
- `dotnet run --project build.fsproj -- --help`

Available targets: `ListTargets`, `Restore`, `CompileApp`, `CompileTests`, `Compile`, `Test`, `VerifyFast`, `Verify`, `Setup`, `BuildFiguresFromPptx`, `BuildMermaidSVGs`, `BuildPresentations`, `Watch`, `Default`, `Rebuild`, `Clean`, `CleanCache`, `PublishCliApp`, `PrepareWorkspaceSkeleton`, `WriteLaunchers`, `AssembleDistribution`, `ZipDistribution`, `Publish`, `CountLines`

Useful flags: `--log`, `--savetmp`, `--debugmeta`, `--backtrace`, `--noopen`, `--nowatch`, `--lecture <path>`

### Agent quick commands

- `dotnet run --project build.fsproj -- --target ListTargets` — machine-friendly list of supported targets
- `dotnet run --project build.fsproj -- --target Compile` — compile app and tests quickly
- `dotnet run --project build.fsproj -- --target Test` — run tests from `tests/DecaSlides.Tests/DecaSlides.Tests.fsproj`
- `dotnet run --project build.fsproj -- --target Test --testfilter "FullyQualifiedName~DeckQuality"` — run a filtered subset of tests
- `dotnet run --project build.fsproj -- --target VerifyFast` — compile plus tests
- `dotnet run --project build.fsproj -- --target Verify` — alias target that depends on `VerifyFast`
- `dotnet run --project build.fsproj -- --nowatch --target BuildPresentations --noopen` — one-shot build of all presentations without auto-opening PowerPoint
- `dotnet run --project build.fsproj -- --nowatch --target BuildPresentations --lecture "samples/my-first-lecture.md" --noopen` — build exactly one markdown lecture file (no watch loop)
- `dotnet run --project build.fsproj` — initial full build, then watches `lectures/`, `template/`, and `treeDir/`. Lecture markdown is parsed once at startup so the *first* edit can detect a single-slide change. On each save rebuilds stale decks and (when exactly one rebuilt and a single slide changed) reopens it in PowerPoint at the changed slide.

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

A `##` heading starts a slide. `#` headings make section slides with no other content; a bare `---` also separates columns on a two-column slide.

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
- `slidenumberprefix` — text before each slide number: `L2.` numbers slides L2.1, L2.2 and so on
- `treedir` — folder of portrait images for left-hand decoration panels
- `treecrop` — how those images are made to fit, unless a slide has its own `treecrop`
- `textfontsize`, `textsublistfontsize`, `tablefontsize` , `codefontsize` — global font sizes
- `lineheight`, `paragraphspace` — global spacing
- `bulletspace` — fraction (0.0-1.0) of `paragraphspace` applied at text→bullet and bullet→bullet boundaries; bullet→text uses the full `paragraphspace`
- `autosize: true|false` — enable or disable placeholder autosizing


## Per-slide metadata

Add a single `%%` metadata line anywhere on a slide:

```
%% tree treewidth=35 colwidth=45
```

Common keys:

- `tree` — enable left-hand image panel on this slide
- `treewidth=<n>` — tree panel width as a percentage
- `treepic=<name>` — which tree image to use, by file name without `.jpg`
- `treecrop=<n>` — how the image is made to fit the panel: 0 changes its shape, 100 crops it, and 50 (the default) does half of each
- `table<i>width=<n>` — scale table `i` width by `n/100`
- `table<i>col<j>=<n>` — column width percentage for table `i`, column `j`
- `colwidth=<pct>` — left column width percentage on two-column slides
- `nopublish` — tag the slide so that tools can leave it out of a published version, for example because it has answers. The slide itself is unchanged. The tag is stored in the `.pptx` as the PowerPoint slide tag `LEMIA_NOPUBLISH`
- `lhsbig` / `rhsbig` — on two-column slides, expand the chosen main placeholder upward to align with the title's top edge; the title shrinks horizontally to span only the other (non-big) placeholder. Mutually exclusive.

Advanced Keys:

- `fontadjust=<pct>` — %age adjust the font size, typically for small corrections to text autosizing
- `startindex=<n>` — reset running tree image index from this slide
- `textfontsize=<n>` — text font size for this slide
- `tablefontsize=<n>` — table font size for this slide
- `codefontsize=<n>  — code font size for this slide
- `table<i>width=<n>` — scale table `i` width by `n/100`; adjusted columns scale with it
- `lineheight=<g>` — line height size for this slide in lines
- `paragraphspace=<f>` — extra spacing between paragraphs for this slide in lines
- `bulletspace=<f>` — fraction (0.0-1.0) of `paragraphspace` used at text→bullet and bullet→bullet boundaries
- `fontadjust=<n>` — adjust eligible text placeholders by `n` percent after sizing
- `fontadjustlhs=<n>` / `fontadjustrhs=<n>` — target left or right placeholder
- `treeindex=<n>` — which tree image to use, by position in the folder. `treepic` is safer, as adding an image can change the positions


Examples:

```
%% tree
%% tree treewidth=40
%% tree treeindex=2 treewidth=35 startindex=2
%% textfontsize=24
%% colwidth=45
%% table1width=80
%% table1col1=20 table1col2=50 table1col3=30
%% lhsbig
%% rhsbig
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

## Text with tables and pictures

A column can hold text, tables, pictures and Mermaid diagrams in any order, one below the other. This is the same on a slide without columns, and in either or both columns of a two-column slide:

```markdown
## A table with text above and below

Text above the table.

| Instruction | Meaning |
|---|---|
| `MOV R0, #1` | R0 := 1 |

Text below the table.
```

What works:

| In one column | Result |
|---|---|
| Text above, below, or above and below a table, picture or diagram | Works |
| Several tables, pictures or diagrams, with or without text between | Works |
| Headings (`###`), lists, code blocks and math, above or below | Works |
| Math and code in table cells | Works |
| Picture caption (`![caption](file.png)`) or table caption (`Table: caption`) | Works. The caption is below |
| `tree`, `colwidth`, `lhsbig`, `rhsbig`, table widths, `@@` spacing | Work |

What does not work:

| In one column | Result |
|---|---|
| More than fits, when text is at its smallest size (12pt) | The build stops |
| Text that does not fit at the size set by `textfontsize=<n>` | The build stops |
| Picture inside a sentence, or two pictures on one line | The build stops |
| Picture or table inside a list or a `:::` block | The build stops |
| Picture size, e.g. `![](file.png){width=80%}` | The size is ignored, with a message |
| Text beside a picture or table in the same column | Use two columns |

If a column is too full, pictures are made smaller first, then all the text on the slide. Table text keeps its size: use `tablefontsize=<n>` to change it.

The build also stops if any other text, table or picture in the markdown is not on its slide. The message gives the slide number and what is missing. This does not check math.

## Tree panels

Any slide can carry a left-hand decoration panel by adding `tree` to its metadata:

```
%% tree treewidth=35
```

Portrait `.jpg` / `.jpeg` images are loaded from the folder specified by `treedir` in the YAML front matter. Replace the sample images in `treeDir/` with your own before use.

By default images are given to slides in filename order, so a slide's image can change when slides or images are added, or when only some decks are built. To give each slide an image that it keeps, run:

```
lemia pictures treeDir lectures
```

For each `tree` slide that has no `treepic` or `treeindex`, this chooses the image used least in that lecture and then in all the lectures, and writes it into the markdown as `treepic=<name>`. It leaves slides that already have one alone, and reports images used more than once in a lecture. Give markdown files or folders.

`lemia shrink photo.jpg ...` makes photos at most 1600 pixels tall and removes the data stored with them, such as where they were taken. It overwrites the files. Slides show them at 150 pixels per inch.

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

Standard latex math works for inline and display math, fractions, roots, scripts, matrices, and aligned equations. Check output visually in PowerPoint.

See `lectures/samples/mathsamples.md` for practical examples and known limitations.

## Syntax Colouring

Fenced code blocks will be syntax highlighted using the specified language: see `lectures\samples\syntaxdemo.md` for examples.

The syntax higlighting is done using `TextMate` - as in Visual Studio Code. You can add new languages by adding a syntax file to the app `syntax` directory and editing the manifest file there to include it and define a text tag after an opening fence to enable highlighting.

The FSharp syntax highlinghting uses a custom parser to provide slightly nicer results.

## Vertical spacing markers

Standalone `@@` markers add extra vertical space at paragraph boundaries:

- `@@0.5` — add 0.5 line units at this boundary

Rules: marker must be on its own line; ignored around tables and inside fenced blocks; a marker inside a list splits the list into two blocks.

## Comparing two versions of a deck

```
lemia compare before.pptx after.pptx
```

This lists what changed, slide by slide: slides added, deleted or moved; shapes, text boxes and ink added, deleted, moved or reformatted; and changed text, notes, animations and slide master. The exit code is 0 for no changes, 2 for changes and 1 for an error.

It ignores what PowerPoint changes by itself when a deck is presented and saved: the current slide, rehearsed timings, spelling marks, table heights and text fitting. PowerPoint also rewrites a deck the first time it saves it, so for `before.pptx` use a copy that PowerPoint has saved once, not the file that lemia wrote.

lemia also stores a key made from the title in each slide, as the tag `LEMIA_KEY`. It stays with the slide when the slide is moved or edited in PowerPoint.

## Repository structure

### Source inputs (tracked in git)

- `lectures/` — lecture markdown and lecture-local assets (`.mmd`, `.pptx`, `.png`)
- `treeDir/` — portrait images for tree panels (sample images shipped under `treeSamples/`)
- `template/reference.pptx` — PowerPoint reference template
- `fonts/` — bundled OFL fallback fonts (Carlito, JetBrains Mono); used when Calibri / Consolas aren't installed
- `syntax/` — TextMate grammars for fenced-block syntax highlighting

### Build outputs / caches (gitignored)

- `assets/` — generated per-lecture assets (Mermaid PNGs, exported PowerPoint figures)
- `assetCache/` — rebuild stamps and shared caches
- `out/` — generated `.pptx` files
- `bin/`, `obj/` — .NET build artefacts; `bin/Debug/net10.0/fonts/` receives the bundled fonts at build time

### F# source layout

- `src/Core/` — `Optics.fs`, `ErrorHandling.fs`, `AppTypes.fs`, `AppOptics.fs`, `AppHelpers.fs`, `DefaultParameters.fs`, `Utilities.fs` (shared types, lens declarations, cross-type helpers, and platform plumbing; `Utilities.currentPlatform` drives platform dispatch)
- `src/Preprocess/` — markdown parsing, metadata, Mermaid SVG caching, pandoc-input emission
- `src/Assets/` — per-asset-type pipelines (Mermaid, PowerPoint figures, named images, tree images)
- `src/Pptx/` — PPTX post-processing passes (editing, fonts, footer, alignment, math, line editing)
- `src/Quality/` — measurement and autosize (`TextMeasurer.fs` is the SixLabors-backed measurement; `DeckQualityDetect/Correct.fs` drive autosize)
- `src/Transform/` — top-level build orchestration
- `src/build.fs`, `src/Program.fs` — Fake build script and CLI entry

## Notes and limitations

- Builds on Windows and macOS; Linux is supported on a best-effort basis (same code paths as macOS)
- The `BuildFiguresFromPptx` step requires Microsoft PowerPoint via COM and runs only on Windows; the rest of the pipeline runs unchanged on macOS
- Layout is controlled by the PowerPoint template plus post-processing; not by dragging objects
- Table column widths are set explicitly per column via metadata
- Pictures and tables must be on their own line, not in a sentence, a list or a `:::` block: see [Text with tables and pictures](#text-with-tables-and-pictures)
- Tree images must be portrait `.jpg` / `.jpeg`
- Some math constructs need visual checking in PowerPoint or Keynote
- Slide content overrun is detected; major overrun is a hard error
- Close the deck in PowerPoint before rebuilding it (Windows holds an exclusive lock; on macOS Office uses an advisory companion file and the rebuild may fail with a Pandoc write error instead)

## Dependence on Pandoc Markdown

lemia wraps and extends Pandoc Markdown -> Powerpoint conversion with:

- embedded source mermaid images
- geometry configuration
- autosizing of text and mermaid text
- LHS decorative panels
- more usable columns syntax
- latex allowed in tables
- text, tables and pictures in any order in a column

On Windows platforms:

- automatic cropping and sizing of embedded pptx slide images
- File watch & display mode with automatic redisplay of any slide chnaged on save of source

## Roadmap

- Remove Pandoc dependence, use haskel latex -> powerpoint conversion directly
- Make mixed image + text in one column layouts work nicely

## Troubleshooting

**Pandoc not found** — Windows: install via the .msi from <https://pandoc.org/installing.html>. macOS: `brew install pandoc`. Override the search path with `DECASLIDES_PANDOC=/path/to/pandoc`.

**Mermaid CLI not found** — Windows: install Node.js, then `npm install -g @mermaid-js/mermaid-cli`. macOS: `brew install mermaid-cli`. Override with `DECASLIDES_MMDC=/path/to/mmdc`.

**Mermaid fails with a Puppeteer / Chromium error on macOS** — install Chromium yourself and point Puppeteer at it:
```
brew install --cask chromium
export PUPPETEER_EXECUTABLE_PATH="/Applications/Chromium.app/Contents/MacOS/Chromium"
```

**PowerPoint not found (Windows)** — install desktop Microsoft PowerPoint, or set `DECASLIDES_FORCE_PLATFORM=macos` to skip the PowerPoint-only `BuildFiguresFromPptx` step (you'll lose the `.pptx → PNG` figure export feature only).

**Missing asset** — check the referenced path; confirm the source or generated asset exists in the expected lecture-local location. On Linux and case-sensitive macOS APFS, file extensions are case-sensitive: name lecture and tree-image assets with lowercase extensions (`.png`, `.jpg`, `.jpeg`, `.mmd`, `.pptx`, `.md`). On Windows and the default macOS APFS this happens transparently; on case-sensitive volumes a `Foo.PNG` asset will silently fail to be picked up by the build.

**No portrait tree images found** — add portrait `.jpg` / `.jpeg` files to `treeDir/` (lowercase extensions on case-sensitive volumes — see the *Missing asset* note), or omit `treedir` from YAML and don't use `tree` on any slide.

**PPTX locked during rebuild (Windows)** — close the generated presentation in PowerPoint and rebuild.

**PPTX rebuild fails on macOS while the deck is open** — close the deck in PowerPoint for Mac or Keynote and rebuild. macOS doesn't surface the lock as cleanly as Windows; you'll typically see a Pandoc "permission denied" or write failure rather than the friendly "close PowerPoint" error.

**Fonts look wrong on macOS** — by default the build resolves Calibri/Consolas if installed and falls back to the bundled Carlito / JetBrains Mono OFL fonts under `fonts/`. If Calibri or Consolas exists on the macOS system but the metrics surprise you, the bundled fallbacks are deterministic — uninstall the system copies, or rename the family at the `TextMeasurer.fs:resolveFamily` priority list.

## Tests

```bash
dotnet test tests/DecaSlides.Tests
# or with Expecto filter support:
dotnet run --project tests/DecaSlides.Tests/DecaSlides.Tests.fsproj
```
