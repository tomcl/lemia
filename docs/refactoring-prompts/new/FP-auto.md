# Auto Refactor — Folds, Delayering, Pipelines

Apply three readability transformations to this F# code. The codebase is pure with no
laziness and no side effects outside clearly marked top-level pipelines, so order-of-effects
concerns do not apply.

This prompt runs unattended. Do the work, verify it, and report only build/test results.
Do not print refactor tables, classification lists, or rationale.

## Transformation 1 — Folds and recursion

Replace folds and recursion with standard combinators where appropriate:
- Projection folds → `List.map` / `Array.map` / `Seq.map`.
- Optional-result accumulation → `choose`.
- Nested list accumulation → `collect`.
- Filtering folds → `filter`.
- Numeric/string aggregation → `sumBy`, `maxBy`, `minBy`, `exists`, `forall`.

Keep folds when they encode genuine state transitions, ordering dependencies, parser state,
numbering state, warning accumulation, or multi-output state. Do not replace stateful folds
merely because the result is shorter.

## Transformation 2 — Delayering

Inline or coalesce wrappers that add no value:
- One-line private/module-level wrappers that merely delegate.
- Wrappers whose names add less semantic value than their bodies.
- Vague wrappers (`process`, `handle`, `prepare`, `finalise`, `update`, `run`, `apply`, `doThing`).
- Wrappers that only restate the wrapped function.
- Wrapper chains where A calls B and B is not used independently.
- Private aliases around private functions.
- Trivial projection wrappers called once or twice.

Keep wrappers that provide genuine domain naming, public/API compatibility, validation,
error handling, logging, defaulting, isolation of ugly library calls, or centralisation of
repeated non-trivial logic. Be tolerant of local wrappers inside a function that label
meaningful pipeline stages — Transformation 3 may add more of these.

Do not inline public API functions. Do not inline repeated non-trivial logic if it creates
duplication. Do not remove wrappers encoding genuine domain concepts.

## Transformation 3 — Pipeline surfacing and stage naming

Where dataflow is linear, express it as a `|>` pipeline. Keep named `let` bindings for
important domain values, branch points, reused values, or debugging boundaries.

Each pipeline stage should have a name that conveys what it does or produces. If the
function being applied does not already convey this, wrap it locally with a stage-named
function. Do not promote these wrappers to module level.

Naming style for stage wrappers:
- If multiple transformations of the same data are in scope (e.g. `slides`, `parsedSlides`,
  `filteredSlides`), use **result-style** names: `parsedSlides`, `filteredSlides`.
- Otherwise, use **action-style** names: `parseSlides`, `filterEmpty`, `render`.
- Avoid `to` prefixes inside pipelines — `|>` already implies transformation.

Do not add a wrapper if the function already has a stage-appropriate name, the pipeline
binding name already conveys the stage, or the wrapper would duplicate visible information.

Avoid pipelines built from vague functions (`process`, `handle`, `update`, `fix`) — rename
or wrap with semantic names. Break excessively long pipelines into named phases. No
point-free cleverness.

## Rules across all three transformations

- Preserve behaviour exactly.
- Preserve order of effects, logging, warnings, file operations, exception behaviour, and
  validation.
- Do not change public APIs.
- Do not change function signatures unless private/local and clearly safe.

## Verification

After applying the transformations:
1. Run the project build.
2. Run the test suite.
3. If either fails, revert the failing transformation(s) and retry. If build or tests cannot
   be made to pass, revert all changes in this run.

## Output

Report only:
- Build result (pass/fail).
- Test result (pass/fail, count if relevant).
- Whether any transformation was reverted, and which.
- Nothing else.

Code:
[paste code or file references here]
