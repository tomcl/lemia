Refactor this F# caller/callee cluster for readability.

Goals:
- Clean up single-reference or private function boundaries.
- Reduce long argument lists where arguments form coherent groups.
- Introduce config/params/context records where useful.
- Preserve public API unless explicitly marked safe to change.
- Make the dynamic data argument prominent at call sites.

Preferred call shape:
    transform config data
    render renderConfig slide
    rewrite rewriteConfig pptx

Rules:
- Identify static/context arguments versus dynamic data arguments.
- Group repeated static arguments into records.
- Do not mix evolving state with config.
- Preserve partial application friendliness.
- Prefer function signatures that work naturally with List.map / List.collect / pipelines.
- Do not introduce records where the argument group has no coherent meaning.

Return:
1. Current boundary problems.
2. Proposed record types, if any.
3. Refactored signatures.
4. Refactored call sites.
5. Explanation of why the new boundary is clearer.

Code:
[paste caller/callee cluster here]