# DECA Slides Pipeline

## Build

- `dotnet fsi tools/build.fsx`

## Requirements

- pandoc
- mmdc (mermaid-cli)
- inkscape

## Structure

- lectures/    → markdown slides
- figsrc/      → diagram sources
- assets/      → generated SVGs
- template/    → reference.pptx
- out/         → generated pptx

## Notes

- Slides generated via Pandoc
- Layout controlled by PowerPoint template
- Mermaid diagrams auto-generated
