# decaslides Cheat Sheet

Quick reference for the most common patterns. For full details see `README.md`.

---

## Deck-wide YAML front matter

Place at the very top of the file, before any slides.

```yaml
---
title: Lecture Title
subtitle: Optional subtitle
author: Your Name
footer: Course Name · Lecture 1
textfontsize: 22          # body text size (points)
textsublistfontsize: 18   # nested bullet size
tablefontsize: 16         # table cell size
---
```

---

## Slide structure

| Syntax | Effect |
|--------|--------|
| `## Slide title` | Starts a new slide |
| `# Section heading` | Divider slide (heading only, no body) |
| `---` between two `##` blocks | Splits the current slide into two columns |

---

## Text formatting

```markdown
Normal paragraph text.

- Bullet point
  - Nested bullet
- Another bullet

*italic*   **bold**   `inline code`
```

---

## Two-column slide

```markdown
## My slide title

<!-- colwidth=45 -->

Left column content here.

---

Right column content here (or an image).
```

`colwidth=45` makes the left column 45 % of the slide width. Omit for an equal split.

---

## Text with tables and pictures

Text, tables, pictures and diagrams can be in any order, one below the other. This works on a slide without columns, and in each column of a two-column slide.

- Put each picture and table on its own line. The build stops if one is in a sentence, a list or a `:::` block.
- If a column is too full, pictures are made smaller, then text. The build stops if it still does not fit.
- For text beside a table or picture, use two columns.

---

## Images

```markdown
![](myimage.png)
![A caption below the picture](myimage.png)
```

lemia chooses the size of a picture. `{width=80%}` has no effect.

Place the image file alongside your markdown file. Supported sources:

| File | Provides |
|------|----------|
| `diagram.mmd` | `diagram.png` (auto-rendered Mermaid) |
| `figures.pptx` | `figures_/slide_001.png`, `slide_002.png`, … |
| `photo.png` | `photo.png` (copied directly) |

---

## Mermaid diagrams

````markdown
```mermaid{fontSize=20 scale=1.4}
flowchart LR
    A[Step one] --> B[Step two] --> C[Done]
```
````

| Attribute | Effect |
|-----------|--------|
| `fontSize=<n>` | Text size inside the diagram (pixels) |
| `scale=<f>` | Add padding around the diagram, making it appear smaller (e.g. `scale=1.5`). Must be ≥ 1.0. |
| `padding=<n>` | Extra whitespace around the diagram |

---

## Per-slide metadata

Add a comment line immediately after the `##` heading:

```markdown
## My slide

<!-- tree treewidth=38 colwidth=45 textfontsize=20 -->
```

| Key | Effect |
|-----|--------|
| `tree` | Add left-hand image panel |
| `treewidth=<n>` | Panel width as % of slide (e.g. `38`) |
| `treepic=<name>` | Which tree image to use, by file name. `lemia pictures treeDir lectures` adds this to slides without one |
| `treecrop=<n>` | Fit the image by changing its shape (0), cropping (100) or half of each (50, the default) |
| `treeindex=<n>` | Which tree image to use (by sort order in `treeDir/`) |
| `startindex=<n>` | Reset running tree image index from this slide |
| `colwidth=<n>` | Left column width % on a two-column slide |
| `lhsbig` / `rhsbig` | On two-column slides, expand the chosen main placeholder upward to the title's top; title shrinks to span only the other side. Mutually exclusive. |
| `nopublish` | Tag the slide so that tools can leave it out of a published version, e.g. a slide with answers |
| `textfontsize=<n>` | Override body text size for this slide only |
| `tablefontsize=<n>` | Override table font size for this slide only |
| `table1col1=<n> table1col2=<n> …` | Set column widths (%) for the first table |

---

## Vertical spacing

Insert `@@` markers on their own line to adjust spacing between blocks:

```markdown
First paragraph.

@@0.5

Second paragraph with extra space above it.

@@1.0*

Third paragraph — also updates the running default spacing.
```

`@@f` adds `f` extra line units at that boundary.  
`@@f*` adds `f` units *and* sets a new default from this point onward.

---

## Build commands

| Command | Effect |
|---------|--------|
| `dotnet run` | Build everything (default) |
| `dotnet run -- --log` | Build and print the full processing log |
| `dotnet run -- --savetmp` | Save intermediate markdown for debugging |
| `dotnet run -- --target Rebuild` | Force a full rebuild (ignore cached stamps) |
| `dotnet run -- --target Clean` | Delete all generated outputs |

---

## Common problems

| Symptom | Fix |
|---------|-----|
| Build fails immediately | Run `.\setup.ps1` to check prerequisites |
| "File is locked" | Close the `.pptx` in PowerPoint, then rebuild |
| Missing image on a slide | Check the file name and extension; the file must be alongside the markdown |
| Slide content runs off the bottom | Reduce `textfontsize`, shorten content, or split into two slides |
| Tree panel is blank | Add portrait `.jpg` files to `treeDir/` and check `treedir:` in YAML |
| Mermaid diagram not rendering | Check Mermaid CLI is installed: `.\setup.ps1` |
