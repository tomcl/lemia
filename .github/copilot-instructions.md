# Copilot Instructions

## Project Guidelines
- In this codebase, the `MatchesNot` active pattern is intentionally defined to consume and drop the scanned character on a successful match, consistent with the other active patterns.
- When multiple path values are needed, pass them as a single paths record argument and reference them inside function bodies via record fields rather than separate path parameters.
- Defer path-structure cleanup until after dependency reduction and more real-world use; prioritize removing dependencies before improving tool discovery.
- Use a trailing underscore for any derived subdirectory named after a file stem, reserving that suffix to avoid collisions with sibling source files; handle any source names that already end with '_' explicitly if needed.
- For tree-slide shrinking in this repo, shrink every slide object except the tree background and objects lying wholly in the bottom strip of the slide, which represent footer, slide number, and datetime.
- For horizontal placeholder/tree resizing in this repo, table graphicFrames should be treated like text: resize them horizontally, proportionally scale their internal column width.
- For text placeholder overflow autofit in this repo, use WPF-based measurement, estimate math approximately, autofit ordinary text plus small amounts of math even if corner cases are imperfect, and place textbox height estimation code in a separate module under Quality.
- This project is Windows-only as it targets PowerPoint; cross-platform partial functionality can be forked separately if needed.
- For this repo's PPTX text placeholder measurement, the effective default body font should be treated as Calibri rather than Arial when no explicit typeface is present.

## Code Quality
- Prefer refactors in this codebase to be justified primarily by cleaner code and design clarity rather than speculative performance gains.
- Favor low-risk maintainability refactors that clearly simplify the code; helpers are acceptable, but wrapper layers that add complexity without clear simplification are not.