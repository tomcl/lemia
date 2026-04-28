Refactor this F# [INSERT CODE REFERENCE] by improving local identifier names only.

Rules:
- Shorten names when the variable scope is small and the surrounding function/pipeline gives enough context.
- Keep longer names where there are several similar values or where the value represents an important domain concept.
- Do not change function signatures unless the names are private/local and clearly safe to change.
- Do not change behaviour or structure except where needed for naming clarity.
- Avoid meaningless names except for very local conventional cases such as x, xs, acc, i, line, lines, slide, slides.

Return:
1. The renamed code.
2. A table of old name → new name.
3. Any names you left long, with reasons.

