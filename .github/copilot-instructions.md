# Copilot Instructions

## Project Guidelines
- In this codebase, the `MatchesNot` active pattern is intentionally defined to consume and drop the scanned character on a successful match, consistent with the other active patterns.
- When multiple path values are needed, pass them as a single paths record argument and reference them inside function bodies via record fields rather than separate path parameters.
- Defer path-structure cleanup until after dependency reduction and more real-world use; prioritize removing dependencies before improving tool discovery.
- Use a trailing underscore for any derived subdirectory named after a file stem, reserving that suffix to avoid collisions with sibling source files; handle any source names that already end with '_' explicitly if needed.
- For tree-slide shrinking in this repo, shrink every slide object except the tree background and objects lying wholly in the bottom strip of the slide, which represent footer, slide number, and datetime.
- For horizontal placeholder/tree resizing in this repo, table graphicFrames should be treated like text: resize them horizontally, proportionally scale their internal column widths, determine left/right membership for colwidth by horizontal center, do not vertically scale them, and do not top-align them.
- For PPTX table column width adjustment in this repo, prefer per-column manual metadata control if PowerPoint smart adjustment is not practical or reliable.
- For PPTX paragraph-spacing in this repo, a separate spacer paragraph is considered the safest approach for boundaries around code/quote blocks.
- For PPTX font sizing in this repo, user-specified sizes are integers; only implicit sublist sizes are derived by rounding the float result to the nearest allowed integer, and level-1 bulleted text uses the same size as non-bulleted text.
- New post-processing for Pandoc PPTX image alignment should live in a separate module `PptxAlign` and run after table-overlap correction, skipping slides where table-overlap correction made adjustments.
- For placeholder width-driven image height adjustment in this repo, when there is no non-image placeholder to cap against (including the two-image case), use the fixed 9.43cm constant height cap rather than peer image height.
- Prefer file sections within one module over creating extra module boundaries just for structure; move any non-local shared types to `BuildTypes`. Keep asset concerns separate from presentation concerns, and consider separating PPT asset generation from Mermaid asset generation while keeping the top-level presentation pipeline together when cohesion is strong.
- In this repo, the YAML header in lecture markdown is expected in practice for most/all lectures to define the title slide and slide footer, and may also carry other optional global metadata.
- For slide-overrun handling in this repo, distinguish two cases: (1) major overrun that really needs additional slide creation should be treated as a hard error that stops generation with a clear message; (2) text that overruns a placeholder should be automatically detected, flagged, and optionally auto-corrected via metadata. Major overrun should also be treated as either (a) unexpected extra slide creation detectable via logical/output slide mapping or (b) text exceeding placeholder height by 100% or more; minor overrun auto-correction tools should include column-size adjustment and font-size reduction. Additionally, increasing font size in highly compressed Mermaid tables is considered a straightforward high-value auto-quality improvement. Automatic column adjustment should apply only to two-column slides where one side is an image or table; do not use per-column font adjustment across columns because it looks odd and is an unlikely corner case. Use only two severity levels: error and warning. Allow users to set global YAML metadata to enable automatic correction of warnings. Overflowing content must be treated as a hard error even when the overflowing slide is the last slide in the deck.

## PPTX Quality Handling
- For PPTX quality handling in this repo, prefer two modules `checkPptx` and `autoCorrectPptx`; reuse the existing pre/post slide mapping work to detect extra slide generation when helpful.
- Use a 3-level outcome model of warning, warning with successful correction, warning with attempted but unsuccessful/incomplete correction, and error.
- Prefer a sum/product structure like `PptxProblem = { Position; QProblem }` with location and problem separated.

## Build Orchestration Guidelines
- Prefer avoiding mutability in build orchestration; pass parsed args explicitly to the few targets that need them rather than capturing mutable build options.

## Code Style Preferences
- In F#, use exceptions for genuinely unexpected situations or when a monadic return would clearly reduce code quality; for expected control flow where it improves clarity, prefer `Result`.
- Avoid fully qualified names for `Utilities` helpers, but prefer fully qualified names for other cross-module references unless readability clearly favors a local open.
- Always `open BuildTypes`; values and types from `BuildTypes` should not be fully qualified.
- Use the repo `Utilities` helpers for case-insensitive prefix/suffix checks; note their F#-style argument order is reversed relative to instance `StartsWith`/`EndsWith` methods.
- For readability passes, prefer shorter local names and add XML comments when shortened top-level function or parameter names would otherwise be unclear.

## Markdown Guidelines
- Prefer generated markdown to use explicit absolute image paths instead of relying on Pandoc resource-path lookup for asset resolution.
- For markdown vertical spacing in this repo, allow `@@*` anywhere rather than restricting it by context, to avoid user confusion. Use line-only syntax `@@f` and `@@f*`; do not model explicit `::: columns`, treat such markers as sole content for parsing and apply post-processing broadly if needed. `@@` markers sit on paragraph boundaries and mean spacing inserted between the surrounding paragraphs. Ignore `@@` markers around tables. Treat list blocks as paragraph-like boundaries for spacing before or after the list, but do not support spacing inside a list block; an `@@` line inside a list will break it into two blocks because it is replaced by a newline.