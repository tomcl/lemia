# Repetition Review — Helper Extraction

Propose helper extractions to reduce repeated similar code in this F# function or module.
The codebase is pure. The human reviews the proposed abstractions — the failure mode
(merging cases that look similar but differ semantically) does not break compilation, so
the abstraction itself is what needs checking.

Do not modify any code yet. Produce a list of proposed extractions for review.

## Rules

- Extract only when the helper has a meaningful domain name.
- Do not hide important differences behind an over-general helper.
- Prefer small local functions over module-level functions unless reuse is clear.
- Avoid vague helper names (`applyStuff`, `processItem`, `handleCase`).
- Preserve behaviour exactly.

## Output

Print an enumerated list of proposed extractions. For each, name the pattern, show what
varies between cases, give the proposed helper signature and scope, and explain why the
abstraction is legitimate. Format:

```
1. Pattern: rendering a heading with optional anchor
     Locations: Render.heading (line 42), Render.section (line 78), Render.callout (line 103)
     What is shared: the heading-with-anchor markup structure.
     What differs: heading level (parameterised as int), anchor presence (parameterised as
       string option).
     Proposed helper: renderHeadingWithAnchor : level:int -> anchor:string option ->
       text:string -> string
     Scope: local to Render module.
     Why legitimate: the three call sites do exactly the same thing modulo the two
       parameters; no semantic difference is hidden.

2. ...
```

After the list, print:

```
Repetition deliberately left in place:
  - locations: what looks similar, why the cases actually differ semantically
```

Then ask:

```
Apply all? Apply all except [numbers]? Apply only [numbers]? Skip?
```

Wait for the response. When implementing the approved subset, run the build and tests and
report pass/fail.

Code:
[paste function or module here]
