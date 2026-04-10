---
title: DECA Test Lecture
subtitle: Pandoc PPTX layout and Mermaid test
author: Thomas Clarke
---

# Section Header Test



## Normal content slide

This is a normal title-and-content slide.

- Bullet one
- Bullet two
- Bullet three

## Single image slide

![Datapath test](datapath.png)

## Text then image


This slide should help test the layout Pandoc chooses when text is followed by a figure.

![](datapath.png)

## Mermaid default font size with padding

This Mermaid block has no attributes, so your preprocessor should apply the default Mermaid text size.

---

```mermaid{padding=100}
flowchart LR
    RF[Register File] --> MUX1[MUX1]
    IMM[Immediate] --> MUX1
    MUX1 --> ALU[ALU]
    ALU --> RD[Writeback]
```

## Mermaid default font size

This Mermaid block has no attributes, so your preprocessor should apply the default Mermaid text size.

---

```mermaid
flowchart LR
    RF[Register File] --> MUX1[MUX1]
    IMM[Immediate] --> MUX1
    MUX1 --> ALU[ALU]
    ALU --> RD[Writeback]
```

## Mermaid explicit text test

```mermaid {fontSize=18}
flowchart LR
    A[Test A] --> B[Test B]
```

## padding slide

- Some test here!

## Image size test 100

![](datapath.png)

## Image size test 70

![](datapath.png){width=70%}

## Image size test 8cm

![](datapath.png){width=8cm}

## Two content test with tree layout

<!-- Tree treewidth=40  -->

::: columns
::: column
- Left 1
- Left 2
:::

::: column
- Right 1
- Right 2
:::
:::

## Two content test

<!-- Tree treewidth=33 colwidth=30  -->

::: columns
::: column
- Left 1
- Left 2
:::

::: column
- Right 1
- Right 2
:::
:::
## Two content test (using rule)

<!-- Tree treewidth=33 colwidth=30  -->


- Left 1
- Left 2

---

- Right 1
- Right 2


## Two text + image two content

<!-- colwidth=30  -->

::: columns
::: column
- Left 1
- Left 2
:::

::: column
![](datapath.png)
:::
:::

## Two image + text two content

<!-- colwidth=30  -->

::: columns
::: column
![](datapath.png)
:::

::: column
- Left 1
- Left 2
:::
:::

## Two image two content

<!-- colwidth=30  -->

::: columns
::: column
![](datapath.png)
:::

::: column
![](datapath.png)
:::
:::

## Comparison test

::: columns
::: column
Some text first.

![](datapath.png)
:::

::: column
- A
- B
:::
:::

## Comparison test (50%)

::: columns
::: column
Some text first.

![](datapath.png)
:::

::: column
- A
- B
:::
:::

## Table column metadata test

<!-- table1col1=20 table1col2=50 table1col3=30 -->

| Name | Description | Notes |
| --- | --- | --- |
| ALU | Arithmetic and logic unit | Long explanatory text to encourage a wider middle column |
| RF | Register file | Short |
| PC | Program counter | Medium length note |

