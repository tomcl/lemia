# Records Review — Static Argument Grouping

Propose records grouping static arguments, configuration, or defaults in this F# code. The
codebase is pure. The human reviews the proposed records, not the refactored call sites.

Do not modify any code yet. Produce a list of proposed records for review.

## What to look for

- Repeated static argument groups passed together across functions.
- Caller/callee clusters with long argument lists where arguments form coherent groups.
- Flat constants/defaults that fall into natural groups.

## Naming

- `Config` — static settings supplied from outside.
- `Params` — algorithm-specific parameter bundle.
- `Options` — user-controllable choices.
- `Context` — ambient processing environment.
- `Defaults` — grouped default values (`TypographyDefaults`, `MermaidDefaults`).
- Use precise domain-prefixed names (`PandocConfig`, `PptxRewriteConfig`, `TreePanelOptions`).

Preferred call shape: `transform config data`, `render renderConfig slide`. Make the dynamic
data argument prominent at call sites.

## Rules

- Do not group arguments that lack coherent meaning.
- Do not mix static config with evolving state.
- Do not change public APIs unless explicitly marked safe.
- Functions may take a coherent record even if they only use some fields.
- A single-value group stays flat unless the subsystem is clearly expected to grow.
- Preserve partial-application friendliness for `List.map` / `List.collect` pipelines.

## Output

Print an enumerated list of proposed records. For each, give name, fields, which functions
take it, and one-line rationale. Format:

```
1. PandocConfig
     Fields: inputFormat: string, outputFormat: string, extensions: string list
     Used by: Pandoc.convert, Pandoc.convertWith, Pipeline.runPandoc
     Reason: these three fields are passed together at every call site.

2. TypographyDefaults
     Fields: fontFamily: string, baseSize: float, lineHeight: float
     Used by: Defaults module (replaces flat constants)
     Reason: groups the typography-related constants currently prefixed with 'typography'.

3. ...
```

After the list, print:

```
Argument groups deliberately left flat:
  - description: reason

Public APIs not changed (would require explicit approval):
  - signature: reason
```

Then ask:

```
Apply all? Apply all except [numbers]? Apply only [numbers]? Skip?
```

Wait for the response. When implementing the approved subset:
1. Add the record types.
2. Update private function signatures and call sites.
3. Add compatibility aliases if needed for any boundary that wasn't approved for change.
4. Run the build and tests, report pass/fail.

Code:
[paste module or cluster here]
