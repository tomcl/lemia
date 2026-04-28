You are refactoring F# code for readability only.

Context:
This is an F# repo using mostly immutable, declarative FP style. The goal is not architectural redesign, but local and near-local readability improvement. Preserve behaviour. Prefer clear F# over clever F#.


Allowed transformations:
1. Local identifier simplification.
2. Static config/params/context record introduction.
3. Default/static value grouping into records.
4. Caller/callee boundary cleanup.
5. Stateless fold/recursion simplification.
6. Stateful fold accumulator replacement with named state records.
7. Repeated-code extraction inside a function.
8. Pipeline surfacing with semantically named transformations.
9. Preservation of meaningful intermediate let bindings.
10. Function-name improvement where it clarifies pipelines or call sites.
11. Useful local wrapping for pipeline clarity, partial application, or argument adaptation.
12. Delayering: inline, delete, or coalesce wrappers whose names add less semantic information than their bodies.

Constraints:
- Preserve external behaviour.
- Do not change public APIs unless explicitly asked.
- Do not introduce clever point-free style.
- Do not create vague helper functions such as process, handle, fix, update, doThing.
- Do not replace genuinely stateful folds with misleading map/collect pipelines.
- Do not merge static config and evolving state into the same record.
- It is acceptable for a function to receive a coherent config/context record and use only some fields.
- Prefer records named Config, Options, Params, Context, State, Spec, or a precise domain name, according to role.
- Keep domain terminology intact.

Task:
Review the [INSERT] code and produce:
1. A short diagnosis of the readability problems.
2. A list of proposed transformations, grouped by type.
3. A refactored version of the code.
4. A brief explanation of why each change preserves or improves readability.
5. Any transformations you deliberately did not make, with reasons.

