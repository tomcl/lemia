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
- For PPTX text placeholder autosizing in this repo, prefer an algorithm that operates on one placeholder at a time rather than multiple placeholders together when refactoring for clarity.
- Prefer protected placeholder ids as a discriminated union carrying uint32 by kind; keep autosize eligibility as a bool helper on a placeholder-ref record that also carries dimensions via XYSize.
- Group related font sizes into a single record including text, sublist, and table sizes; keep font-size internals as float and round only at output boundaries.
- Prefer declarative measurement by applying candidate sizes to in-memory copies and only mutating SlideTextModel at the final top-level step.
- For this repo's PPTX autosize refactor, keep DIP confined inside WPF measurement functions, with inputs/outputs elsewhere using point-based float values by default; in WPF functions convert inputs to DIP immediately and use Pts/Dip suffixes in names within that layer and at its interfaces.
- Use 'lemia' as the app name for this repo and its packaged/distributed executable.
- For this repo's text-placeholder cleanup, unify all fenced code blocks through placeholder hashing and post-processing replacement; build a normalized measurement model from XML first and only later write normalized font sizes back through XML; control paragraph spacing centrally; preserve user-authored vertical space inserted from markdown as a separate post-processing concern while deciding consistently when to use spacer paragraphs versus XML paragraph before/after spacing.
- In this repo's transform pipeline, treat the unzip directory as stable through post-processing; do not assume later passes switch to a different active unzip directory when reasoning about final slide XML.
- For this repo's @@ and code-block marker design, when postprocessing is done per placeholder/ParseOutput stream using known Sole/LHS/RHS layout, marker uniqueness only needs to hold per placeholder stream rather than per slide; emit marker text to Pandoc, let Pandoc place it in the corresponding placeholder paragraph stream, then match and replace markers during placeholder-specific postprocessing.

## Onboarding Documentation
- Emphasize tree, treewidth, and colwidth as the key per-slide metadata for beginners.
- Highlight global YAML settings like text font size, line spacing, and paragraph spacing as important deck-wide configuration, while treating the many other metadata options as advanced.

## Code Quality
- Prefer refactors in this codebase to be justified primarily by cleaner code and design clarity rather than speculative performance gains.
- Favor low-risk maintainability refactors that clearly simplify the code; helpers are acceptable, but wrapper layers that add complexity without clear simplification are not.

## Code Formatting
- Preserve any characters after opening ``` in generic code fences and pass them through to Pandoc so syntax highlighting is retained for code blocks.
- In this repo's fenced code block handling, only the direct suffix in an opening fence of the form ```xxx should be treated as the language name; do not infer language from Pandoc attribute lists or other suffix parsing.
- Use a tuple for `ParseOutput.CodeBlock`: `string * string list`, preserving the opening fence suffix separately from the code lines.
- In this repo, paragraphs are only code if they come from substituted hash markers representing fenced code blocks. Inline quoted/code text must remain an ordinary text paragraph with inline quote styling, even if the inline quote is the only word in the paragraph.