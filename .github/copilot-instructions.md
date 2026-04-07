# Copilot Instructions

## Project Guidelines
- In this codebase, the `MatchesNot` active pattern is intentionally defined to consume and drop the scanned character on a successful match, consistent with the other active patterns.
- When multiple path values are needed, pass them as a single paths record argument and reference them inside function bodies via record fields rather than separate path parameters.
- Defer path-structure cleanup until after dependency reduction and more real-world use; prioritize removing dependencies before improving tool discovery.

## Code Style Preferences
- Avoid fully qualified names for `Utilities` helpers, but prefer fully qualified names for other cross-module references unless readability clearly favors a local open.
- Always `open BuildTypes`; values and types from `BuildTypes` should not be fully qualified.