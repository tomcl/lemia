# State Record Replacement for Complex Folds

Refactor this F# fold/recursive loop by improving its state representation.

Rules:
- If the accumulator represents real evolving state, prefer a named record over a tuple.
- Keep static config separate from state.
- Give fields domain names.
- Preserve state transition semantics exactly.
- Do not replace with map/collect if the operation is genuinely stateful.
- Keep the transition function readable and local if possible.

Return:
1. The inferred state model.
2. A proposed State record.
3. Refactored fold/loop code.
4. Explanation of each state transition.
5. Any fields that should remain outside the state because they are static config.

Code:
[paste code here]