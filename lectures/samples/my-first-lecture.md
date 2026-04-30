---
<!--! # YAML front matter: deck-wide settings. -->
<!--! These apply to every slide unless overridden per-slide. -->
<!--! -->
<!--! Required for a good title slide: title, subtitle, author, footer. -->
<!--! Font sizes are in points. They are deck-wide defaults; changing them per slide is advanced use. -->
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

%% colwidth=60
<!--! colwidth is one of the most useful metadata keys for new users. -->
<!--! The metadata line above sets the left column width. -->
<!--! A --- line within a slide (between the ## and the next ##) splits into two columns. -->

Left column: text, lists, or explanations go here.

`colwidth` metadata in markdown adjust the width of the left column.

- Bullet in the left column
- Another left bullet

---

Right column: an image, diagram, or complementary content goes here.

- Bullet in the right column
- Or replace this with an image reference

## Two-column slide with tree


%% tree treewidth=25 colwidth=60
<!--! colwidth is one of the most useful metadata keys for new users. -->
<!--! The metadata line above combines tree, treewidth, and colwidth. -->
<!--! A --- line within a slide (between the ## and the next ##) splits into two columns. -->

Left column: text, lists, or explanations go here.

- `tree` metadata puts a tree image into a LHS panel, shrinking the rest of the slide.
- `treewidth` can be used to determine the percentage of the slide used for this.
- trees are typically nature or abstract pictures used to provide visual resets.
- default `tree` width is 33% if no `treewidth` is specified.




---

Right column: an image, diagram, or complementary content goes here.

- Bullet in the right column
- Or replace this with an image reference

## Mermaid diagram

<!--! Mermaid diagrams are written as fenced code blocks and rendered automatically. -->
<!--! Mermaid text is autosized, so per-slide Mermaid font adjustments are advanced use. -->
<!--! Likewise, per-slide text font adjustments are advanced use because ordinary slide text is also autosized. -->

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

%% table1col1=20 table1col2=55 table1col3=25 table1width=80
<!--! Column widths above are percentages and must add up to 100. -->
<!--! Adjust them so each column is wide enough for its content. -->

| Feature | What it does | Where to learn more |
|---------|-------------|---------------------|
| YAML front matter | Sets title, footer, font sizes | Top of this file |
| Slide metadata | Per-slide layout overrides | CHEATSHEET.md |
| Mermaid blocks | Auto-renders diagrams | slides above |
| Tree panels | Left-hand image decoration | the showcase deck |

## Getting started tips

<!--! For most new users, the most important metadata keys to learn are tree, treewidth, and colwidth. -->
<!--! They control the most common layout adjustments without needing advanced tuning. -->

When you are ready to create your own lecture:

1. Copy this file to `lectures/your-lecture-name.md`
2. Edit the YAML front matter at the top (title, author, footer)
3. Replace these slides with your own content
4. Run `dotnet run` — the result appears under `out/`

If a slide feels too full, first split the slide into two or use `colwidth`, `tree`, or `treewidth` to improve the layout.

Leave per-slide font-size metadata for later unless you have a specific reason to override the autosizing.

For more features — tree panels, math, PowerPoint figure imports — see the showcase deck under `lectures/samples/` (`showcase.md` on Windows, `showcase-macos.md` on macOS).
