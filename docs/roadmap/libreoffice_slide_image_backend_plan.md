# Design plan: LibreOffice headless backend for PPTX slide image export

## Goal

Add a cross-platform backend to an F#/FAKE slide-generation pipeline that exports `.pptx` slides as images, primarily PNG and optionally SVG, using LibreOffice/Impress in headless mode.

The purpose is to support slide image extraction on macOS and Linux, where Windows PowerPoint COM automation is unavailable. On Windows, PowerPoint COM can remain the highest-fidelity backend, with LibreOffice available as a fallback.

## Scope

This plan covers exporting generated PowerPoint decks to per-slide images.

Primary target:

```text
.pptx -> slide-001.png, slide-002.png, ...
```

Secondary/optional target:

```text
.pptx -> slide-001.svg, slide-002.svg, ...
```

PNG should be treated as the reliable default. SVG may be useful, but should be considered less predictable because export may contain odd text positioning, rasterised effects, or LibreOffice-specific SVG structure.

## Strategic decision

Use LibreOffice as an external executable dependency, not as incorporated source code.

Do not attempt to embed or port LibreOffice rendering/import code. PPTX import, Impress layout, rendering, font handling, drawing-layer conversion, and export filters are distributed across a very large C++ codebase and UNO component model. The intended integration route is command-line execution or UNO automation.

## Backend abstraction

Define a small backend-neutral interface in F#.

Example conceptual API:

```fsharp
type SlideImageFormat =
    | Png
    | Svg

// Which renderer/exporter to use.
type SlideImageBackend =
    | PowerPointCom
    | LibreOfficeHeadless

// Export options.
type SlideExportOptions =
    { Backend: SlideImageBackend option
      Format: SlideImageFormat
      OutputDir: string
      WidthPx: int option
      HeightPx: int option
      TimeoutSeconds: int
      Force: bool }

val exportSlidesAsImages : pptxPath: string -> options: SlideExportOptions -> string list
```

Backend selection policy:

```text
Windows:
  Prefer PowerPoint COM if available and user has not forced LibreOffice.
  Use LibreOffice if COM is unavailable or explicitly requested.

macOS:
  Use LibreOffice headless.

Linux:
  Use LibreOffice headless.
```

The rest of the slide pipeline should not care which backend was used.

## LibreOffice execution model

Use the installed LibreOffice command-line executable:

```text
soffice
libreoffice
/Applications/LibreOffice.app/Contents/MacOS/soffice
```

The F# code should locate LibreOffice using a small search strategy.

### Candidate paths

Windows:

```text
C:\Program Files\LibreOffice\program\soffice.exe
C:\Program Files (x86)\LibreOffice\program\soffice.exe
```

macOS:

```text
/Applications/LibreOffice.app/Contents/MacOS/soffice
```

Linux:

```text
/usr/bin/libreoffice
/usr/bin/soffice
```

Also check `PATH`.

## Export routes to evaluate

There are two plausible implementation routes.

## Route A: direct command-line conversion

Try this first because it is simple.

Example:

```bash
soffice --headless --convert-to png --outdir out input.pptx
```

Possible variants:

```bash
soffice --headless --convert-to svg --outdir out input.pptx
soffice --headless --invisible --nologo --nodefault --nofirststartwizard --convert-to png --outdir out input.pptx
```

Advantages:

```text
- simplest integration
- no Python/UNO script required
- easy to run from F# ProcessStartInfo
- good first prototype
```

Risks:

```text
- may export only some formats or naming patterns depending on LibreOffice version
- may not provide enough control over resolution
- may export whole document rather than per-slide images in a way that needs post-processing
- may be hard to select individual slides
```

Prototype this route first and inspect the actual output naming and fidelity on Windows and macOS.

## Route B: UNO automation helper script

If direct `--convert-to` is insufficient, use a small Python script that drives LibreOffice through UNO.

The F# pipeline would start LibreOffice in listening/headless mode, then call a Python/UNO helper to:

```text
1. open the PPTX in Impress
2. iterate over slides/pages
3. export each slide/page to PNG or SVG
4. close the document
```

This route can provide better control over per-slide export and options.

Possible shape:

```text
F# build process
  -> starts soffice --headless --accept=socket,...
  -> runs export_slides.py input.pptx outputDir png
  -> Python UNO connects to LibreOffice
  -> exports each slide
```

Advantages:

```text
- more control
- easier to guarantee one output file per slide
- can control selected pages and possibly export dimensions/filter options
```

Disadvantages:

```text
- more moving parts
- Python/UNO installation path differs by platform
- LibreOffice's bundled Python vs system Python can be confusing
- connection lifecycle and stale soffice processes need care
```

Use this route only if Route A is inadequate.

## Recommended implementation phases

## Phase 1: discovery and direct conversion prototype

Implement a small F# function:

```fsharp
val findLibreOffice : unit -> string option
val runLibreOfficeConvert : sofficePath: string -> pptxPath: string -> outDir: string -> format: SlideImageFormat -> string list
```

Behaviour:

```text
- create output directory
- run soffice with --headless and --convert-to
- capture stdout/stderr
- enforce timeout
- fail if exit code non-zero
- enumerate produced files
```

Test with known generated decks:

```text
- simple title slide
- text-heavy slide
- Mermaid SVG/PNG figure slide
- slide with tree-image side panel
- slide with LaTeX/OMML equation
- section header slide
```

Record output naming conventions and fidelity.

## Phase 2: cache exported images

Cache exports by a key containing:

```text
SHA256 of PPTX file contents
LibreOffice version string
export format
export settings
backend name
```

LibreOffice version can be obtained with:

```bash
soffice --version
```

Cache directory example:

```text
assets/generated/slide-renders/<hash>/slide-001.png
assets/generated/slide-renders/<hash>/slide-002.png
```

Do not assume image output is reproducible across LibreOffice versions or operating systems.

## Phase 3: backend selection and fallback

Implement backend selection:

```text
if backend explicitly specified:
  use it or fail clearly
else:
  if Windows and PowerPoint COM available:
    use PowerPoint COM
  else if LibreOffice available:
    use LibreOffice
  else:
    fail with installation guidance
```

Expose configuration flags:

```text
--slide-image-backend=com
--slide-image-backend=libreoffice
--slide-image-backend=auto
--slide-image-format=png
--slide-image-format=svg
```

Default:

```text
backend=auto
format=png
```

## Phase 4: optional UNO route

Only implement this if direct command-line conversion does not give acceptable per-slide control.

Create:

```text
tools/libreoffice/export_slides.py
```

The script should:

```text
- accept input PPTX path, output dir, format, optional width/height
- connect to a headless LibreOffice instance
- open the deck read-only
- iterate slides
- export each slide with deterministic file names
- return JSON summary to stdout
- use stderr for diagnostics
```

F# should treat the script like another external build helper.

## Process management requirements

When invoking LibreOffice from F#:

```text
- use ProcessStartInfo
- UseShellExecute = false
- redirect stdout and stderr
- set working directory deliberately
- quote paths correctly
- handle spaces in paths
- enforce timeout
- kill process tree on timeout if possible
- log exact command line in verbose mode
```

LibreOffice can occasionally leave background processes. The implementation should make failures obvious and avoid silently reusing stale user-profile state.

Consider using a temporary LibreOffice user profile for deterministic headless runs:

```text
-env:UserInstallation=file:///path/to/temp/libreoffice-profile
```

This can avoid conflicts with an already-running GUI LibreOffice instance and improve reproducibility.

## Image resolution policy

PowerPoint COM allows fairly explicit control of export resolution. LibreOffice command-line export may not.

Initial policy:

```text
- accept LibreOffice's default PNG resolution for Phase 1
- measure output dimensions
- if dimensions are too low, either:
    - use filter options if available and reliable, or
    - post-scale only when appropriate, or
    - switch to UNO route for better control
```

For slide-preview or thumbnail features, default LibreOffice resolution may be enough.

For projector-quality slide images, target approximately:

```text
16:9 slide:
  1920x1080 minimum
  2560x1440 good
  3200x1800 excellent
```

If the output is below the target, fail or warn rather than silently producing poor images.

## Fidelity expectations

LibreOffice will not be identical to PowerPoint.

Likely differences:

```text
- text metrics and wrapping
- font substitution
- bullet spacing
- gradients, shadows, transparency
- SVG rendering differences
- chart/SmartArt/media handling
- some OfficeArt effects
```

For this pipeline, the input decks are generated and controlled, so fidelity can be improved by constraining slide design:

```text
- use common fonts available on all target systems
- avoid SmartArt
- avoid complex PowerPoint-only effects
- prefer plain shapes, images, and text boxes
- use explicit image assets rather than Office-native effects where possible
- test templates on both PowerPoint and LibreOffice
```

## PNG vs SVG policy

Default to PNG.

PNG advantages:

```text
- visually stable
- easy to compare
- easy to cache
- works for slide thumbnails/previews
- independent of downstream font availability
```

SVG risks:

```text
- text may be exported as positioned fragments
- some effects may rasterise anyway
- output structure may change between LibreOffice versions
- not guaranteed to preserve semantic shape structure
```

SVG should be behind an explicit option and treated as experimental until tested.

## Error handling

Fail clearly on:

```text
- LibreOffice not found
- unsupported OS/backend combination
- non-zero exit code
- timeout
- no output files produced
- fewer output files than expected
- unreadable output images
- output resolution below configured minimum
```

Error messages should include:

```text
- input PPTX path
- backend used
- LibreOffice executable path
- LibreOffice version
- command attempted
- stdout/stderr tail
```

## Validation tests

Create a small test deck corpus:

```text
01-title.pptx
02-text-wrapping.pptx
03-two-column-image.pptx
04-mermaid-svg.pptx
05-mermaid-png.pptx
06-tree-panel.pptx
07-equations.pptx
08-section-header.pptx
```

For each backend/platform, record:

```text
- number of exported images
- dimensions
- file size
- visual inspection notes
- known differences from PowerPoint COM export
```

Automated tests:

```text
- output count equals slide count
- every image parses/loads
- dimensions meet minimum threshold
- cache hit/miss behaviour works
- timeout behaviour works
```

Optional visual regression:

```text
- compare PNGs against reference images using perceptual/image difference
- allow tolerance because different renderers will not be pixel-identical
```

## Configuration example

Example project configuration:

```yaml
slideImageExport:
  backend: auto
  format: png
  minWidth: 1920
  minHeight: 1080
  timeoutSeconds: 120
  cache: true
  libreOfficePath: null
```

Allow environment override:

```text
LIBREOFFICE_PATH=/Applications/LibreOffice.app/Contents/MacOS/soffice
DECA_SLIDE_IMAGE_BACKEND=libreoffice
```

## Installation guidance for users

If LibreOffice is missing, emit a concise platform-specific message.

Windows:

```text
Install LibreOffice and ensure soffice.exe is available at:
C:\Program Files\LibreOffice\program\soffice.exe
or set LIBREOFFICE_PATH.
```

macOS:

```text
Install LibreOffice.app in /Applications,
or set LIBREOFFICE_PATH to:
/Applications/LibreOffice.app/Contents/MacOS/soffice
```

Linux:

```text
Install LibreOffice using your package manager,
or set LIBREOFFICE_PATH to the soffice/libreoffice executable.
```

## Recommended initial implementation choice

Start with direct `soffice --headless --convert-to png` because it is simple and may be sufficient.

Keep the F# backend abstraction clean so that a later UNO implementation can replace the internal LibreOffice export method without changing the rest of the slide pipeline.

The final architecture should be:

```text
F# slide pipeline
  -> backend-independent slide image export API
      -> PowerPoint COM backend on Windows
      -> LibreOffice headless backend on macOS/Linux/fallback
  -> cache exported slide images
  -> report fidelity/resolution issues clearly
```

## Non-goals

Do not:

```text
- embed LibreOffice source code
- port LibreOffice rendering logic
- require LibreOffice for users who only use PowerPoint COM on Windows
- promise pixel-identical output with PowerPoint
- make SVG the default before testing
```

## Success criteria

The feature is successful if:

```text
- macOS users can export generated PPTX slides to PNG without PowerPoint COM
- Windows users can still use PowerPoint COM for best fidelity
- LibreOffice output is good enough for controlled generated decks
- failures are explicit and diagnosable
- exported images are cached
- backend choice is configurable
```
