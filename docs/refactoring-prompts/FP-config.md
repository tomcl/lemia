# Static Records

Review this F# code for opportunities to introduce coherent static config/params records.

Important style preference:
Large parts of this code have static or near-static parameters. Grouping these into records is usually a readability win. It is acceptable for functions to receive a coherent config record even if they only use some fields.

Rules:
- Identify repeated static argument groups.
- Prefer precise names such as PandocConfig, MermaidConfig, PptxRewriteConfig, BuildConfig, TreePanelOptions.
- Use Params where the record is an algorithm-specific parameter bundle.
- Use Config for static settings supplied from outside.
- Use Options for user-controllable choices.
- Use Context where the record represents an ambient processing environment.
- Do not create a vague mega-record unless the subsystem genuinely has one coherent environment.
- Do not mix static config fields with evolving accumulator state.
- Do not change public APIs unless explicitly requested; start with private/local boundaries.

Return:
1. Candidate records with fields.
2. Which functions should take each record.
3. A staged migration plan.
4. Refactored code if the change is local and safe.
5. Compatibility aliases if useful.

Code:
[paste module or caller/callee cluster here]

# Default Records

Refactor this F# defaults/constants module for readability by grouping related static values into records.

Style preference:
This file may have started as a flat list of constants. Now that the code exists, infer natural record boundaries from related groups of defaults. The goal is to make the structure of the defaults explicit.

Rules:
- Group related defaults into coherent records.
- Good candidate groups include typography defaults, Mermaid defaults, Pandoc defaults, PPTX rewrite defaults, placeholder autosize defaults, tree panel defaults, layout defaults, debug defaults, path/tool defaults.
- Prefer names such as TypographyDefaults, MermaidDefaults, TextPlaceholderDefaults, TreePanelDefaults.
- Keep static config separate from dynamic state.
- Where existing code may depend on flat names, preserve compatibility aliases initially.
- Reduce repeated prefixes by moving the prefix into the record name.
- Do not over-group unrelated values simply because they are in the same file.
- If a group has only one value, leave it flat unless the subsystem is clearly expected to grow.

Return:
1. Proposed record groups and rationale.
2. Refactored code.
3. Any compatibility aliases.
4. Any values you deliberately left flat.

Code:
[paste defaults module here]