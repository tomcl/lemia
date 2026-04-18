---
title: Pandoc to PPTX LaTeX math samples
subtitle: Practical examples of what usually works, what is limited, and what usually does not survive
---

## Math support checklist

Use this deck as a quick visual test for the Pandoc → PPTX math pipeline.

The slides below are grouped into:

- things that usually work well
- things that often need checking in PowerPoint
- things that are better treated as unsupported in this workflow

## Usually works: inline and display math

Inline math inside text usually works:

- Pythagoras: $a^2 + b^2 = c^2$
- Einstein: $E = mc^2$
- Probability: $P(A \mid B) = \frac{P(B \mid A)P(A)}{P(B)}$
- Summation: $\sum_{i=1}^{n} i = \frac{n(n+1)}{2}$

Display math usually works too:

$$
\int_0^1 x^2\,dx = \frac{1}{3}
$$

$$
\lim_{n \to \infty} \left(1 + \frac{1}{n}\right)^n = e
$$

## Usually works: fractions, roots, scripts, accents

$$
\frac{\sqrt{x^2 + y^2}}{1 + \alpha_1^2}
$$

$$
x_{i,j}^{(t+1)} = \hat{x}_{i,j}^{(t)} + \overline{\epsilon}
$$

$$
\vec{v} = \langle v_1, v_2, v_3 \rangle, \qquad \theta \in [0, 2\pi]
$$

$$
\binom{n}{k} = \frac{n!}{k!(n-k)!}
$$

## Usually works: aligned equations, cases, matrices

$$
\begin{aligned}
f(x) &= x^2 + 2x + 1 \\
f'(x) &= 2x + 2
\end{aligned}
$$

$$
f(x) =
\begin{cases}
0 & x < 0 \\
x^2 & x \ge 0
\end{cases}
$$

$$
A =
\begin{bmatrix}
1 & 2 & 3 \\
4 & 5 & 6
\end{bmatrix}
$$

## Usually works: math in bullets and tables

- Linear model: $y = X\beta + \epsilon$
- Dot product: $u \cdot v = \sum_i u_i v_i$
- Normal distribution: $X \sim \mathcal{N}(\mu, \sigma^2)$

| Concept | Sample math |
| --- | --- |
| Mean | $\mu = \frac{1}{n}\sum_i x_i$ |
| Variance | $\sigma^2 = \frac{1}{n}\sum_i (x_i-\mu)^2$ |
| Logistic | $\sigma(x) = \frac{1}{1 + e^{-x}}$ |

## Often limited: check the PPTX result carefully

These often compile, but are worth checking visually in PowerPoint because spacing, operator layout, stretching, or styling may differ from full LaTeX output.

$$
\left( \frac{a+b}{c+d} \right)^{n}
$$

$$
\operatorname{arg\,max}_x f(x)
$$

$$
\mathbf{A}\mathbf{x} = \mathbf{b}, \qquad \text{subject to } x \ge 0
$$

$$
\underline{x} \le x \le \overline{x}
$$

## Usually not supported as full LaTeX workflow features

The Pandoc → PPTX route is not a full LaTeX document build.

The following are better treated as unsupported or unreliable in this workflow:

- document preamble commands such as `\usepackage{...}`
- custom macro definitions such as `\newcommand`
- equation labels and cross-references such as `\label` and `\ref`
- theorem, proof, and similar document environments
- TikZ / PGFPlots drawings
- package-dependent commands that rely on external LaTeX packages

## Literal examples of things to avoid

These are shown literally so the sample deck itself still builds.

```latex
\usepackage{amsmath}
\usepackage{tikz}
\newcommand{\R}{\mathbb{R}}
```

```latex
\begin{theorem}
For all x \in \R, ...
\end{theorem}
```

```latex
\begin{tikzpicture}
\draw (0,0) -- (1,1);
\end{tikzpicture}
```

```latex
\begin{equation}
E = mc^2
\label{eq:einstein}
\end{equation}
As shown in Equation~\ref{eq:einstein}.
```

## How to use this sample deck

- build this markdown into PPTX
- inspect each slide in PowerPoint rather than assuming LaTeX-quality output
- treat the earlier slides as good candidates for normal use
- treat the later literal examples as patterns to avoid in this workflow
- if you need a new construct, add it here first and test it before relying on it in lecture material
