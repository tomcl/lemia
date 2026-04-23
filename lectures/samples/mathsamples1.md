---
title: Pandoc to PPTX LaTeX math samples
subtitle: Practical examples of what usually works, what is limited, and what usually does not survive
---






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
$$
\lim_{n \to \infty} \left(1 + \frac{1}{n}\right)^n = e
$$


Here is a final paragraph.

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


