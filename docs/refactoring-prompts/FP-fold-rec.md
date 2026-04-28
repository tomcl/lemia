Review this F# code for recursion/fold simplification.

Allowed transformations:
- Replace simple projection folds with List.map / Array.map / Seq.map.
- Replace optional-result accumulation with choose.
- Replace nested list accumulation with collect.
- Replace filtering folds with filter.
- Replace numeric/string aggregation with sumBy, maxBy, minBy, exists, forall, etc. where appropriate.
- Replace tuple accumulators with named records if the fold represents real state.
- Leave folds alone when they encode genuine state transitions, ordering dependencies, parser state, numbering state, warning accumulation, or multi-output state.

Rules:
- Preserve order exactly.
- Preserve laziness/eagerness semantics where relevant.
- Do not replace a stateful fold with map/collect merely because it looks shorter.
- Prefer clarity over cleverness.

Return:
1. Each fold/recursion site classified as:
   - replace with map/choose/collect/etc.;
   - keep as fold;
   - keep but improve accumulator/state representation.
2. Refactored code.
3. Explanation of semantic equivalence or reason for keeping the original structure.

Code:
[paste code here]