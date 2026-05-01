# Naming Review — Local Identifiers

Propose improvements to local identifier names in this F# code. The codebase is pure. This
pass is run before a human reads or works on this section.

Do not modify any code yet. Produce a list of proposed renames for review.

## Rules

- Shorten names when scope is small and the surrounding pipeline gives context.
- Keep longer names where multiple similar values coexist or the value is an important
  domain concept.
- Fix vague names (`data`, `result`, `temp`, `item`) regardless of scope.
- Do not propose changes to function signatures unless private/local and clearly safe.
- Do not propose structural or behavioural changes.
- Permitted short conventional names: `x`, `xs`, `acc`, `i`, `line`, `lines`, `slide`, `slides`.

## Output

Print an enumerated list of proposed renames, grouped by module and function. Format:

```
ModuleName
  functionName
    1. oldName → newName
    2. oldName → newName
  otherFunction
    3. oldName → newName

OtherModule
  someFunction
    4. oldName → newName
```

Numbering is continuous across the whole list so individual items can be referenced.

After the list, print:

```
Names left long (not proposed for change):
  - name (location): reason
  - name (location): reason
```

Then ask:

```
Apply all? Apply all except [numbers]? Apply only [numbers]? Skip?
```

Wait for the response before making any changes. When implementing, apply only the
approved subset, then run the build and report pass/fail.

Code:
[paste code or file references here]
