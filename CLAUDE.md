# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What This Project Does

**decaslides** is a cross-platform F# tool (Windows + macOS) that converts Pandoc-style markdown files into polished PowerPoint presentations. The pipeline: parse markdown + YAML metadata → generate assets (Mermaid diagrams, PowerPoint figure exports, named images) → run Pandoc to get a base `.pptx` → heavily post-process that PPTX with layout, fonts, tables, footers, tree panels, and quality corrections → open in PowerPoint. PowerPoint figure export (`.pptx → PNG`) is Windows-only because it drives PowerPoint via COM; everything else runs on either OS.

## Commands

```bash
# Default: initial build, then enter watch mode (rebuild + reopen on file save)
dotnet run

# One-shot build, exit when done (the previous default — use this in CI/scripts/tests)
dotnet run -- --nowatch

# Specific build target
dotnet run --project build.fsproj -- --target <Target>

# Available targets: Setup, BuildFiguresFromPptx, BuildMermaidSVGs, BuildPresentations,
#                    Default, Watch, Rebuild, Clean, CleanCache

# Useful build flags
dotnet run -- --log          # Print full processing log
dotnet run -- --savetmp      # Save intermediate markdown for debugging
dotnet run -- --debugmeta    # Print per-slide metadata
dotnet run -- --backtrace    # Full stack traces on errors
dotnet run -- --nowatch      # Skip the watch loop (one-shot build then exit)

# Run tests
dotnet test tests/DecaSlides.Tests
# or run directly with Expecto filter support:
dotnet run --project tests/DecaSlides.Tests/DecaSlides.Tests.fsproj
```

External prerequisites checked by the `Setup` target:

- **.NET 10 SDK** (both platforms).
- **Pandoc** — Windows: `%LOCALAPPDATA%\Pandoc\pandoc.exe` (or `%ProgramFiles%\Pandoc\pandoc.exe`); macOS: `/opt/homebrew/bin/pandoc` (or `/usr/local/bin/pandoc`); else first hit on `$PATH`. Override with `DECASLIDES_PANDOC=/path/to/pandoc`.
- **Mermaid CLI** (`mmdc`) — Windows: `%APPDATA%\npm\mmdc.cmd`; macOS: `/opt/homebrew/bin/mmdc` (or `/usr/local/bin/mmdc`); else `$PATH`. Override with `DECASLIDES_MMDC=/path/to/mmdc`.
- **Microsoft PowerPoint** (Windows only, used by `BuildFiguresFromPptx` for `.pptx → PNG` figure export). On macOS this target logs a one-line skip message and the rest of the pipeline runs unchanged.
- **Fonts** — Calibri/Consolas if installed; otherwise the bundled OFL fallbacks under `fonts/` (Carlito for body, JetBrains Mono for monospace) are loaded automatically. No manual install needed on macOS. The `fonts/` directory ships in the repo and is copied next to the binary at build time.

### Cross-platform / development env vars

- `DECASLIDES_FORCE_PLATFORM=windows|macos|linux` — pretend to be on a different OS for tool-discovery and Windows-only-feature gating. Lets a Windows dev box exercise the macOS code path; pair with `DECASLIDES_PANDOC` / `DECASLIDES_MMDC` to keep tools resolvable.
- `DECASLIDES_PANDOC` / `DECASLIDES_MMDC` — explicit paths to override the platform-specific search.

## Architecture

### Data Flow

```
lectures/*.md  →  Preprocess.fs  →  asset generation  →  Pandoc  →  PPTX post-processing  →  out/*.pptx
```

1. **Preprocess.fs** — Parses YAML front matter, per-slide HTML comment metadata, `@@` vertical spacing markers, Mermaid fences, and image references. The largest file (~40 KB).
2. **TransformSlides.fs** — Top-level orchestration: dependency tracking (only rebuilds changed presentations), coordinates asset generation, calls Pandoc, runs post-processing pipeline.
3. **Asset generation** — Three separate modules under `src/Assets/`: `SlideAssetsMermaid.fs` (Mermaid → SVG via `mmdc`, cached through `SvgCache.fs` / `AutosizeMermaid.fs`), `SlideAssetsPpt.fs` (PowerPoint COM figure export), `SlideAssetsImages.fs` (named PNG copying).
4. **PPTX post-processing** — Multiple focused modules run sequentially after Pandoc:
   - `PptxEditing.fs` — metadata-driven layout, placeholder sizing, tree panel
   - `PptxFonts.fs` — font size application per region/level
   - `PptxFooter.fs` — footer and decoration insertion
   - `PptxAlign.fs` — image alignment (runs *after* table-overlap correction)
   - `PptxMath.fs` — LaTeX math
   - `PptxCodeBlocks.fs` — replaces code-block placeholders with highlighted runs
   - `PptxFlow.fs` — stacked columns: slides where a column has a table or picture and anything else. `MarkdownCreation` starts each column of these with a marker, so that Pandoc uses its Comparison layout and keeps everything; this module removes the markers, then measures and stacks each column. `AppHelpers.layoutNeedsStacking` selects the slides. It replaces autosize for them
   - `PptxIdentity.fs` — last pass: slide tags (`LEMIA_KEY`, `LEMIA_NOPUBLISH`), unique shape ids, no local file paths in picture descriptions
5. **Quality pipeline** — `DeckQualityDetect.fs` detects issues (overrun, missing assets, placeholder problems); `DeckQualityCorrect.fs` auto-corrects slide contents - e.g. by autosizing. `MissingText.fs` runs straight after Pandoc and stops the build if any text, table or picture in the markdown (read back as `pandoc -t json`) is not on its slide.
6. **Deck comparison** (`src/Compare/`, command `lemia compare a.pptx b.pptx`) — separate from the build. `DeckContent.fs` reads a `.pptx` and drops everything PowerPoint changes by itself; `DeckCompare.fs` matches slides and shapes by id and reports the differences.

### Key Shared Types

Cross-module types live in `src/Core/AppTypes.fs`: `SlideMeta`, `TreeSpec`, `TableCol`, `ContentRegion`, path records (`PresentationPaths`, `MermaidPaths`, `PptFigurePaths`), `ToolPaths`, plus the type-companion modules `module DeckMetaData`, `module SlideMeta`, etc. with their constructors and methods. Always `open AppTypes` — never fully qualify its types. Free helpers that span types (`getMetadataForSlide`, `deckSlidePositionsMap`, `deckResolvedOutputSlideDataMap`, `getWidthPct`) live in `AppHelpers.fs` — `open AppHelpers` only where you use them. Lens declarations live in `AppOptics.fs` and are currently unused at call sites; record `with` syntax is preferred.

`Utilities.fs` provides logging (`log`), process execution (`run`), file I/O helpers, `needsRebuild`, and `writeStampFile`. Use `Utilities` helpers unqualified; use fully-qualified names for all other cross-module references unless readability clearly favors a local `open`.

### Tree Images (Left Panel)

Portrait JPEGs in `treeDir/` are loaded, cached in `assetCache/tree-images/`, and assigned to slides by `treepic` (file name), `treeindex` or a running index. `Preprocess/TreePictures.fs` (command `lemia pictures`) chooses a picture for slides without one and writes `treepic` into the markdown; a build never edits markdown. When shrinking slide objects for tree panels, shrink everything *except* the tree background and objects wholly within the bottom footer strip.

### Incremental Builds

Modification times of source markdown, assets, and template are compared against stamp files in `assetCache/presentation/`. Only changed presentations are rebuilt.

## Code Conventions

- **`MatchesNot` active pattern** intentionally consumes and drops the scanned character on a successful match — this is by design.
- **Path arguments** — when multiple paths are needed, pass a single paths record and access fields inside the function. Never use multiple separate path parameters.
- **Derived subdirectories** named after a file stem use a trailing underscore (e.g., `slide.pptx_/`) to avoid collisions with sibling source files.
- **Tree/placeholder resizing** — tables are treated like text for horizontal resize (proportionally scale column widths by horizontal center membership, no vertical scaling, no top-alignment).
- **Table column widths** — prefer per-column manual metadata control; PowerPoint smart adjustment is not used.
- **Paragraph spacing** — use a separate spacer paragraph at boundaries around code/quote blocks.
- **Font sizing** — user-specified sizes are integers; implicit sublist sizes are derived by rounding floats; level-1 bulleted text uses the same size as non-bulleted text.
- **Image height cap** — when there is no non-image placeholder peer (including two-image slides), cap height at the fixed constant `9.43cm`.
- **Module structure** — prefer file sections within one module over extra module boundaries. Non-local shared types go in `AppTypes`; cross-type free helpers in `AppHelpers`; lens declarations in `AppOptics`. Keep asset concerns separate from presentation concerns.
- **`@@` spacing markers** — allowed anywhere (not context-restricted). Sit on paragraph boundaries. Ignored around tables. `@@` inside a list breaks it into two blocks.
- **Generated markdown** — use explicit absolute image paths, not Pandoc resource-path lookup.
- **File-extension casing** — lecture and tree-image asset extensions must be lowercase (`.png`, `.jpg`, `.jpeg`, `.mmd`, `.pptx`, `.md`, `.svg`). Asset enumeration uses `Directory.GetFiles(..., "*.png")`-style globs which are case-sensitive on Linux and case-sensitive APFS; mixed-case extensions silently disappear there. Internal extension comparisons use `equalsIgnoreCase` so reads on existing decks still work; the constraint is on filenames authored into `lectures/` and `treeDir/`.
- Use `Result` for expected control flow; exceptions for genuinely unexpected situations. Where monadic return complicates code too much is it acceptable to have an exception -> Result boundary and use exceptions for e.g. user errors.
- Use Optics where this makes the code more readable, but note F# nested record read and update expressions may be better. 
- Optics operators should never be used except `>->` and `>?>` for composing lenses and prisms. 
- Optics `map`, `set`, `get` functions should be partially qualified: `Optic.map, Optic.set` etc for readability. 
- `Optics` module should be opened where Optics are used and (if optics are composed) `Operators` submodule.
- **Fold layout** — write folds in Don Syme's two-line `(initState, collection) ||> Module.fold folder` form, with the tuple on one line and `||> Module.fold ...` on the next. The folder is usually an inline lambda; named-function folders are fine when they carry semantic information. Applies to `List.fold`, `Array.fold`, `Seq.fold`, `Map.fold`, `Set.fold`. Example:
  ```fsharp
  (false, paragraphs)
  ||> List.fold (fun changed p -> setSize p || changed)
  ```
  When the collection is a non-trivial pipeline, let-bind it first so the tuple stays a simple expression.

## Test Structure

Tests use **Expecto**. Test files link selected source files directly (no separate library project):

| File | Covers |
|------|--------|
| `PreprocessTests.fs` | `parseMetaLine`, `preprocessMarkdownWithMermaid` |
| `PathLogicTests.fs` | Path normalization, asset directory derivation |
| `SlideMappingTests.fs` | Logical-to-output slide number mapping |
| `DeckQualityDetectTests.fs` | Quality detection logic |
| `HandleCodeBlocksTests.fs` | `PptxCodeBlocks.applyCodeBlocksInAllSlides` (filename predates the module rename) |
| `TextPlaceholderMeasurementTests.fs` | Text-placeholder height/line-count measurement |
| `SyntaxClassifierTests.fs` | F# lexer round-trip and `Classifier.classify` / `elaborateContext` |
| `TreePictureTests.fs` | `TreePictures`, `treepic` / `treecrop` parsing and `cropToFit` |
| `DeckCompareTests.fs` | `PptxIdentity`, `DeckContent` and `DeckCompare` |
| `Program.fs` | Expecto test runner entry point |
| `TestHelpers.fs` | `withTempDir`, fixture builders, `createSlideXml` |

## Slide Metadata Syntax

**YAML front matter** (most lectures):
```yaml
---
title: Lecture Title
footer: Footer text
slidenumberprefix: L2.
treedir: treeDir
treecrop: 50
textfontsize: 22
textsublistfontsize: 18
tablefontsize: 16
codefontsize: 15
autocorrectwarnings: yes
paragraphspace: 0.5
lineheight: 0.9
---
```

**Per-slide Metadata line**
One optional line per slide.
```
%% tree treeindex=2 treewidth=35 colwidth=45 table1col2=30 textfontsize=24 startindex=4
```

**Vertical spacing markers** (standalone lines):
```
@@0.5      # Insert 0.5 units spacing at boundary
```
