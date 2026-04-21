---
<!--! # YAML front matter: deck-wide settings. -->
<!--! These apply to every slide unless overridden per-slide. -->
<!--! -->
<!--! Required for a good title slide: title, subtitle, author, footer. -->
<!--! Font sizes are in points. Adjust to suit your content density. -->
title: My First Lecture
subtitle: A short description of this lecture
author: Your Name
footer: Course Name · Lecture 1
textfontsize: 22
textsublistfontsize: 18
tablefontsize: 16
---

# Section heading

<!--! Section headings (single #) create a divider slide with just the heading text. -->
<!--! Use them to mark the start of a new topic within a long lecture. -->

## Text slide

<!--! Each ## heading starts a new slide. The heading becomes the slide title. -->

This is a plain text slide. Use it for explanations, summaries, or reading material.

- Bullet points are the most common content type
- Nested bullets are supported:
  - Sub-item one
  - Sub-item two
- Use *italic* or **bold** for emphasis
- Inline `code` is rendered in a monospace font

## Two-column slide

<!-- colwidth=45 -->
<!--! The metadata comment above sets the left column to 45% of the slide width. -->
<!--! A --- line within a slide (between the ## and the next ##) splits into two columns. -->

Left column: text, lists, or explanations go here.

- Bullet in the left column
- Another left bullet

---

Right column: an image, diagram, or complementary content goes here.

- Bullet in the right column
- Or replace this with an image reference

## Mermaid diagram

<!--! Mermaid diagrams are written as fenced code blocks and rendered to PNG automatically. -->
<!--! fontSize increases text size manually relative to boxes. **It is -->
<!--! automatically adjusted as far as safe to make font larger on shrunk diagrams, so normally is not used.** -->
<!--! scale zooms the whole image by adding padding. **It is automatically adjusted to -->
<!--! make font size no larger than normal - so is not normally used** -->

A flow diagram rendered from Mermaid syntax:

---

```mermaid{fontSize=30 scale=1.4}
flowchart TD
    MD[Write markdown] --> Build[dotnet run]
    Build --> PPTX[Slide deck in out/]
    PPTX --> Review[Review in PowerPoint]
    Review -- Revise --> MD
```

## Table slide

<!-- table1col1=20 table1col2=55 table1col3=25 -->
<!--! Column widths above are percentages and must add up to 100. -->
<!--! Adjust them so each column is wide enough for its content. -->

| Feature | What it does | Where to learn more |
|---------|-------------|---------------------|
| YAML front matter | Sets title, footer, font sizes | Top of this file |
| Slide metadata | Per-slide layout overrides | CHEATSHEET.md |
| Mermaid blocks | Auto-renders diagrams | slides above |
| Tree panels | Left-hand image decoration | showcase.md |

## Getting started tips

When you are ready to create your own lecture:

1. Copy this file to `lectures/your-lecture-name.md`
2. Edit the YAML front matter at the top (title, author, footer)
3. Replace these slides with your own content
4. Run `dotnet run` — the result appears under `out/`

If a slide feels too full, reduce `textfontsize` in the YAML or split the slide into two.

For more features — tree panels, math, PowerPoint figure imports — see `lectures/samples/showcase.md`.
