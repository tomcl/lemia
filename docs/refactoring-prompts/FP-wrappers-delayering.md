# Wrapping and De-layering

You are refactoring F# code for readability, focusing specifically on wrapping and delayering.

Goal:
Improve readability by choosing the right level of function wrapping. Keep wrappers that clarify the code; remove wrappers that create unnecessary indirection.

Definitions:
A wrapper is a function or local binding whose main purpose is to call another function, partially apply another function, adapt argument order, hide a small expression, or label an operation.

Part 1 — Identify useful wrapping
Look for places where adding or keeping a wrapper would improve readability.

Useful wrappers may:
- label a meaningful stage in a local pipeline;
- give a local semantic role to a more general function;
- hide distracting partial application details;
- adapt argument order for a clear pipeline;
- isolate ugly library/API calls;
- centralise validation, error handling, logging, warning generation, path normalization, or defaulting;
- separate policy from mechanism;
- provide a public/API compatibility boundary;
- create a useful test seam;
- avoid repeated non-trivial expressions.

Be especially tolerant of local wrappers inside a function when they make the containing pipeline easier to read.

Part 2 — Identify delayering opportunities
Look for wrappers that should be removed, inlined, or coalesced.

Delayering candidates include:
- one-line private/module-level wrappers that merely delegate;
- wrappers whose names add less semantic value than their bodies;
- vague wrappers named process, handle, prepare, finalise, update, run, apply, doThing, etc.;
- wrappers that only restate the wrapped function;
- wrapper chains where A calls B and B is not used independently;
- private aliases around private functions;
- trivial field/projection wrappers called only once or twice;
- functions that exist only to make a pipeline appear higher-level while hiding the useful operation;
- wrappers introduced by previous over-extraction.

Important distinction:
Treat local wrappers differently from module-level wrappers.

For module-level/private wrappers:
- Be strict.
- Keep them only if they provide real semantic value, reuse, abstraction, boundary, validation, logging, error handling, test seam, API compatibility, or isolation of ugly implementation detail.
- If a private wrapper delegates to another private function, and the wrapped function is only called through it, coalesce them using the better name.

For local wrappers inside a function:
- Be more tolerant.
- Keep them when they label a meaningful pipeline stage, clarify partial application, adapt argument order, reduce visual clutter, or explain the operation’s role in this specific workflow.
- Inline them when their names are vague, decorative, merely restate the callee, or make the pipeline less transparent.

Rules:
- Preserve behaviour exactly.
- Preserve order of effects, logging, warnings, file operations, exception behaviour, and validation.
- Do not inline public API functions unless explicitly instructed.
- Do not inline repeated non-trivial logic if doing so creates duplication.
- Do not remove wrappers that are needed for public compatibility.
- Do not remove small functions whose names encode genuine domain concepts.
- Do not add wrappers merely to make code look point-free or pipeline-heavy.
- Prefer fewer, better-named layers over many shallow wrappers.
- Prefer local wrappers over module-level wrappers when the name is only useful to one local workflow.
- Promote a local wrapper to module-level only if it is genuinely reusable or expresses a stable domain concept.

Classification:
For each wrapper-like function or binding, classify it as one of:

1. Keep as useful abstraction.
2. Keep as local pipeline label.
3. Keep as public/API compatibility boundary.
4. Keep as validation/error/logging/defaulting boundary.
5. Inline at call site.
6. Coalesce with wrapped function.
7. Rename because the wrapper is useful but the name is weak.
8. Promote from local wrapper to helper.
9. Do not change.

Return:
1. A list of wrapper/delayering candidates.
2. For each candidate:
   - current name;
   - scope: local / private module-level / public;
   - number and nature of call sites if visible;
   - classification from the list above;
   - reason.
3. Refactored code.
4. Summary of wrappers added, kept, inlined, coalesced, renamed, or promoted.
5. Behaviour-sensitive areas to test.

Code:
[paste code here]