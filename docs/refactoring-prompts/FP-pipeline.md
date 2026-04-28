# Pipeline surfacing

Refactor this F# code to improve pipeline readability.

Style preference:
Pipelines are desirable when the sequence of semantically named transformations tells the story better than intermediate let bindings. Function names should carry semantic information. Intermediate let bindings should remain where they name important domain values, branch points, reused values, or debugging boundaries.

Rules:
- Surface pipelines when the dataflow is linear.
- Improve helper/function names where that makes the pipeline readable.
- Keep named let bindings for important domain concepts.
- Avoid pipelines made from vague functions such as process, handle, update, fix.
- Avoid excessively long pipelines if breaking them into named phases is clearer.
- Do not introduce point-free cleverness.

Return:
1. Candidate linear flows.
2. Proposed pipeline structure.
3. Refactored code.
4. Intermediate values deliberately preserved, with reasons.

Code:
[paste code here]