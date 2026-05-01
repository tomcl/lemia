---
title: DECA Slides Showcase
subtitle: A compact tour of the markdown to PowerPoint pipeline
author: Sample deck
footer: DECA Slides Showcase
textfontsize: 22
textsublistfontsize: 18
tablefontsize: 16
---

# Showcase section

## Welcome

This sample deck is intended to show the main features of the repository in one place.

It demonstrates:

- normal text slides
- two-column slides using a single `---` rule
- two-column slides with `lhsbig` / `rhsbig` upward expansion
- Mermaid blocks rendered during preprocessing
- images backed by lecture-local `.mmd` and `.pptx` sources
- tree / left-panel decoration metadata
- table column metadata
- syntax highlighted code
- vertical spacing markers
- inline and display math

## Mermaid block with attributes

This slide shows an embedded Mermaid block with explicit render attributes.

---

```mermaid{fontSize=20 scale=1.50}
flowchart LR
    MD[Markdown] --> PP[Preprocess]
    PP --> PNG[Rendered PNG assets]
    PP --> P[Pandoc]
    P --> PPTX[PPTX output]
    PPTX --> FIX[Post-processing passes]
```

## Mermaid source used as an image asset

This image reference points to `datapath.svg`, which can be generated from the lecture-local source file `datapath.mmd`.

![](datapath.svg)

## PowerPoint figure source used as an image asset

This image reference points to an exported slide image generated from the lecture-local source file `testpptx.pptx`.

![](testpptx_/slide_001.png)

## Two-column slide using a rule delimiter

%% colwidth=42

The left column is ordinary markdown content.

- bullets are supported
- normal paragraphs are supported
- images or math can appear on either side

---

![](datapath.svg){width=88%}

## Two-column slide with rhsbig

%% rhsbig

The title shrinks to span only the left column. The right placeholder
expands upward to align with the top of the title row, so a tall image
or diagram has more vertical room.

- mutually exclusive with `lhsbig`
- only valid on two-column slides

---

![](datapath.svg){width=92%}

## Two-column slide with lhsbig

%% lhsbig

```mermaid{fontSize=18}
flowchart TB
    A[Source markdown] --> B[Preprocess]
    B --> C[Mermaid SVG cache]
    B --> D[Pandoc]
    D --> E[PPTX post-processing]
    E --> F[Final .pptx]
```

---

The right column is the title-aligned column when `lhsbig` is set.

- the left column gets the upward expansion
- mermaid sized for the taller box during preprocessing

## Tree panel slide

%% tree treewidth=38

A tree slide adds a left-hand decoration panel and shrinks the normal slide content to make room for it.

Use this for section breaks, themed slides, or visual separation.

## Tree index and running index control

%% tree treeindex=1 treewidth=35 startindex=1

Tree images come from `treeDir/` and are selected by index.

Useful metadata knobs are:

- `tree`
- `treeindex=<n>`
- `treewidth=<n>`
- `startindex=<n>`

## Vertical spacing markers

These markers adjust spacing between paragraph-like blocks.

First paragraph with default spacing.

@@0.5

Second paragraph with extra space above it.

@@1.0*

Third paragraph after updating the running default paragraph spacing.

- A list can still follow
- but spacing inside a single list block is not supported

## Math support

Inline math works in normal text, for example $a^2 + b^2 = c^2$ and $\sigma(x) = \frac{1}{1 + e^{-x}}$.

Display math also works:

$$
\begin{aligned}
Ax &= b \\
x^* &= \operatorname{arg\,min}_x \|Ax - b\|_2^2
\end{aligned}
$$

## Table metadata

%% table1col1=18 table1col2=52 table1col3=30 

The table below uses explicit per-column and whole table width metadata.

| Feature | What it does | Notes |
| --- | --- | --- |
| Mermaid | Renders diagrams to PNG | Supports `fontSize` and `scale` |
| Tree panel | Adds a left-hand image panel | Controlled per slide |
| Tables | Can be post-adjusted | Per-column metadata is supported |
| Math | Pandoc math into PPTX | Check visual output in PowerPoint |

## Syntax Highlighting Code

```fsharp
/// Platforms the build supports as first-class targets. 
type Platform =
    | Windows
    | MacOS
    | Linux

let currentPlatform : Platform =
    let overrideValue =
        Environment.GetEnvironmentVariable "DECASLIDES_FORCE_PLATFORM"
        |> Option.ofObj
        |> Option.map (fun s -> s.Trim().ToLowerInvariant())
        |> Option.filter (String.IsNullOrEmpty >> not)
```

and another block:

```c
int func(int n)
{
    return (n + 1); // here is a C comment
};
```

## Combined feature slide

%% tree treewidth=34 colwidth=60

This slide combines tree metadata with a two-column layout.

- left side: text
- right side: rendered image asset


---

![](testpptx_/slide_001.png){width=82%}

## Closing slide

This showcase should give a quick visual smoke test for the main repo features.

If you add a new feature, consider adding a small slide here so it stays easy to verify in PowerPoint.
