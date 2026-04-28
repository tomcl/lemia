# Reducing Repetion

Refactor this F# function to reduce repeated similar code.

Rules:
- Extract local helpers only when the helper has a meaningful domain name.
- Do not hide important differences behind an over-general helper.
- Prefer small local functions over module-level functions unless reuse is clear.
- Preserve the order of effects, warnings, logging, and file operations.
- Preserve behaviour exactly.
- Avoid vague helper names such as applyStuff, processItem, handleCase.

Return:
1. Repeated code patterns identified.
2. The extracted helper or restructured code.
3. The refactored function.
4. Explanation of why the abstraction is legitimate.
5. Any repetition deliberately left in place because the cases differ semantically.

Code:
[paste function here]