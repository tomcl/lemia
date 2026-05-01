# State Record Review — Stateful Folds and Loops

Propose state record representations for stateful folds or recursive loops in this F# code.
The codebase is pure. The human reviews the proposed state model, not the refactored
transitions.

Apply only when the accumulator represents real evolving state. If the operation is not
genuinely stateful (just projection, filtering, aggregation), it belongs in the auto-fold
pass — flag it but do not propose a state record.

Do not modify any code yet. Produce a list of proposed state records for review.

## Rules

- Replace tuple accumulators with named records giving fields domain names.
- Keep static config separate from state — config is not part of the state record.
- Preserve state transition semantics exactly.
- Keep the transition function readable and local where possible.

## Output

Print an enumerated list of proposed state records. For each, give the location, the
inferred state model, the proposed record, and the static config kept outside it. Format:

```
1. Module.functionName (line N)
     Current accumulator: (int * string list * Map<string, int>)
     Inferred state: numbering counter, accumulated warnings, symbol table
     Proposed record: NumberingState
       counter: int
       warnings: string list
       symbols: Map<string, int>
     Static config kept outside state: maxDepth, formatStyle
     Transitions: increment counter on heading; append on warning; insert on definition.

2. ...
```

After the list, print:

```
Folds flagged as not genuinely stateful (belong in auto-fold pass):
  - location: reason
```

Then ask:

```
Apply all? Apply all except [numbers]? Apply only [numbers]? Skip?
```

Wait for the response. When implementing the approved subset, run the build and tests and
report pass/fail.

Code:
[paste code or file references here]
