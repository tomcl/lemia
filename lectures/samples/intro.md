---
title: LEMIA Screendshots
subtitle: What You Get Screenshots for LEMIA
author: Tom Clarke
footer: Introduction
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

Left column: text, lists, or explanations, or a table goes here.

- `colwidth` metadata in markdown adjust the width of the left column.
- Bullet in the left column
- Another left bullet

---

```mermaid
flowchart TD
    MD[Write markdown] --> Build[Run Lemia]
    Build --> PPTX[Slide deck in out/]
    PPTX --> Review[Review in PowerPoint]
    Review -- Revise --> MD
```


## One-column slide with tree


%% tree 
<!--! `colwidth` is one of the most useful metadata keys for new users. -->
<!--! The metadata line above combines `tree`, `treewidth`, and `colwidth`. -->
<!--! A --- line within a slide (between the ## and the next ##) splits into two columns. -->

Any slide (one or two column) can have a "tree" added.

- `tree` metadata puts a tree image into a LHS panel, shrinking the rest of the slide.
- `treewidth` can be used to determine the percentage of the slide used for this.
- trees are typically nature or abstract pictures used to provide visual resets.
- default `tree` width is 33% if no `treewidth` is specified.






## Mermaid diagram



```mermaid
flowchart LR
    MD[Write markdown] --> Build[Run Lemia]
    Build --> PPTX[Slide deck in out/]
    PPTX --> Review[Review in PowerPoint]
    Review -- Revise --> MD
```

## Table slide

%% table1col1=20 table1col2=55 table1col3=25
<!--! Column widths above are percentages and must add up to 100. -->
<!--! Adjust them so each column is wide enough for its content. -->

| Feature | What it does | Where to learn more |
|---------|-------------|---------------------|
| YAML front matter | Sets title, footer, font sizes | Top of this file |
| Slide metadata | Per-slide layout overrides | CHEATSHEET.md |
| Mermaid blocks | Auto-renders diagrams | slides above |
| Tree panels | Left-hand image decoration | the showcase deck |

## Math Supported



Latex maths is well supported and translated into powerpoint equations:

```
$$
\frac{\sqrt{x^2 + y^2}}{1 + \alpha_1^2}
$$


In line math $x^2+y^2 = A_2$
```

---

$$
\frac{\sqrt{x^2 + y^2}}{1 + \alpha_1^2}
$$


In line math $x^2+y^2 = A_2$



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
