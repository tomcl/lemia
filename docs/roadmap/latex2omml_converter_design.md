# Design plan: persistent LaTeX → OMML converter (Phase 1 of Pandoc replacement)

## Why this exists

Long-term, decaslides should own the full markdown → PPTX XML translation rather than post-patch what Pandoc emits. The current pipeline runs nine post-process fix-up steps to reshape Pandoc's output, and a non-trivial fraction of the F# codebase exists only to compensate for Pandoc's translation choices. Replacing Pandoc is a multi-month effort; the math helper described here is **staged infrastructure for that bigger plan**, not a one-off optimisation.

Math is chosen as the first cut because:

- The helper uses the *same* `texmath` library Pandoc invokes internally (`Text.TeXMath.Readers.TeX.readTeX` + `Text.TeXMath.Writers.OMML.writeOMML`). Output is byte-identical to Pandoc's by construction — compatibility is not at risk.
- The interface is a clean function `Text → Text` with no surrounding context to manage.
- It lets us de-risk all the infrastructure pieces (Haskell-toolchain distribution, persistent-server protocol, JSON-lines plumbing, process lifecycle, cache key strategy, CI release of platform binaries) on a contained problem before scaling them up to the bigger replacement work.

## Goal

A small Haskell helper, vendored as a build tool, that converts one LaTeX equation at a time to OMML XML over a persistent JSON-lines stdin/stdout protocol. F# starts it once per build, sends batched requests, caches results, and shuts it down at the end.

## Non-goals (for this phase)

- Not replacing Pandoc as the markdown engine. Pandoc still emits the deck.
- Not changing user-visible output. Helper-emitted OMML is byte-identical to what Pandoc would have produced.
- Not signing or notarising binaries (deferred — see Phase 3).

## High-level architecture

```text
F# slide build
  |
  | starts once per build
  v
latex2omml helper process (Haskell, persistent)
  |
  | internally:
  |   readTeX  : LaTeX -> [Exp]
  |   writeOMML: [Exp] -> XML.Element
  v
OMML XML returned to F#
  |
  v
F# splices OMML into the same slot Pandoc's OMML
occupies today (no change to PptxMath / measurement /
autosize layers)
```

## Protocol: JSON-lines over stdin/stdout

One request per line:

```json
{"id":"eq-001","display":true,"latex":"\\frac{a}{b}"}
```

One response per line:

```json
{"id":"eq-001","ok":true,"omml":"<m:oMathPara>...</m:oMathPara>","error":null}
```

Failure response:

```json
{"id":"eq-001","ok":false,"omml":null,"error":"parse error: ..."}
```

UTF-8 throughout. The Haskell process must use line-buffered stdout and not interleave writes from background threads.

### LaTeX-in-JSON escaping (footgun)

In JSON the literal LaTeX `\frac{a}{b}` must be encoded as `"\\frac{a}{b}"` — `\f` is the form-feed control character. Both encoder (F# side) and decoder (Haskell side) must round-trip backslashes correctly. Add a unit test that round-trips a string containing `\\`, `\n` (literal `\n` in LaTeX), and Unicode characters end-to-end.

### Schemas

Request:

```text
id       : string  (echoed back; F# uses to correlate)
display  : bool    (true = display block, false = inline)
latex    : string  (the LaTeX source for one equation)
```

Response:

```text
id       : string
ok       : bool
omml     : string option  (raw OMML XML on success)
error    : string option  (human-readable diagnostic on failure)
```

Response `id` must match its request `id`.

## Haskell side

### Layout

```text
tools/latex2omml-src/
  latex2omml.cabal
  app/Main.hs
```

### Dependencies

```text
base, texmath, text, bytestring, aeson, xml
```

`containers` if needed; the listed set is sufficient for the initial version.

### Core conversion

```haskell
import qualified Data.Text as T
import Text.TeXMath (readTeX, writeOMML)
import Text.TeXMath.Types (DisplayType(..))
import Text.XML.Light (showTopElement)

latexToOmml :: Bool -> T.Text -> Either T.Text T.Text
latexToOmml display latex =
    let dt = if display then DisplayBlock else DisplayInline
    in case readTeX latex of
         Left err   -> Left err
         Right exps -> Right . T.pack . showTopElement $ writeOMML dt exps
```

(Adjust import paths for the actual `texmath` version — some versions expose only the umbrella `Text.TeXMath` module.)

### Modes

```text
latex2omml --server                    # primary mode for F# build
latex2omml --display "\frac{a}{b}"     # one-shot, for ad-hoc testing
latex2omml --inline  "x_i"             # one-shot, for ad-hoc testing
latex2omml --version                   # prints texmath version + helper version tag
```

In `--server` mode:

1. Set stdin/stdout encoding to UTF-8.
2. Set stdout to line buffering.
3. Read one line from stdin.
4. Decode JSON request.
5. Convert LaTeX → OMML.
6. Encode JSON response.
7. Write one line to stdout.
8. Repeat until EOF.

stderr is for diagnostics only — never protocol output.

`--version` exists so F# can pin the cache key on `texmath` version + helper-internal-version.

## F# side

### Process wrapper

A single module (working name `LatexToOmml`) exposes:

```fsharp
val convertEquation : display: bool -> latex: string -> string  // raw OMML XML
val shutdown        : unit -> unit
```

### Process-management requirements (do not skip any)

- `psi.UseShellExecute <- false`.
- Redirect stdin, stdout, stderr.
- `psi.StandardInputEncoding  <- Encoding.UTF8`.
- `psi.StandardOutputEncoding <- Encoding.UTF8`.
- Drain stderr on a background task; otherwise its pipe buffer (~64 KB) fills and the helper blocks on its next diagnostic write. Log drained stderr at debug level.
- Flush stdin after each request line.
- Read exactly one stdout line per request.
- Per-request timeout: default 5 seconds (math conversion is sub-millisecond; this catches a hung subprocess). Configurable via `DECASLIDES_LATEX2OMML_TIMEOUT_MS`.
- On cancellation / build failure: `Process.Kill(entireProcessTree = true)` and dispose the wrapper. Treat as `IDisposable` lifetime; idempotent shutdown.
- If a request times out, kill the process and rethrow with the LaTeX source and the originating slide / source-file location in the error message. The next request restarts the process.

For the first version, synchronous request/response is sufficient. Math conversion is single-digit milliseconds; parallel multiplexing is unnecessary.

## PPTX integration

Because `texmath` output is byte-identical to Pandoc's, the entire downstream pipeline (`src/Pptx/PptxMath.fs`, `src/Quality/MathMeasurements.fs`, the math-aware autosize logic in `src/Quality/TextPlaceholderLayout.fs` and `src/Quality/TextPlaceholderMeasurement.fs`) requires no change. The helper output goes into the same slot Pandoc-emitted OMML occupies today.

Two integration flavours, taken in sequence as separate PRs:

### Flavour A — validation-first (first PR)

Helper runs **alongside** Pandoc. For every math element Pandoc emits, ask the helper to emit the same element from the source LaTeX, and assert byte-equality (after canonical XML normalisation). No production behaviour changes. Deliverable: proof that the helper, the protocol, the F# wrapper, the cache strategy, and the cabal-built binary all work on a real workload.

### Flavour B — production replacement (follow-up PR)

Replace `$…$` and `$$…$$` in the markdown with marker placeholders before handing to Pandoc (same `LEMIA_*` placeholder trick already used for `@@` vertical spacers and `LEMIA_CODEBLOCK_*` for syntax-highlighted code). Generate OMML separately via the helper. Splice helper output at marker sites during post-processing. Pandoc no longer sees math.

Flavour A lands milestones 1–6 below without changing any user-visible output. Flavour B is a small follow-up once Flavour A has run on a few decks without diffs.

## Caching

Cache key:

```text
SHA256(
  "latex2omml-v1" +              // helper-internal version, bumped manually
  texmath-version-string +        // from `latex2omml --version`
  "display:" + display-flag +
  latex-source
)
```

Cache location: `assetCache/math/<hash>.omml` — matches the existing `assetCache/mermaid/` convention. (The bundled-fonts directory is at the repo root, not under `assets/`, because `assets/**/*` is gitignored as the local-persist build-output area; the math cache is a generated artefact and belongs under `assetCache/`.)

The cache key includes the display flag because inline and display OMML differ structurally (`m:oMath` vs `m:oMathPara`).

## Build & distribution

### Phase 1 — local cabal source build (initial PR)

The Haskell source ships in the repo. A FAKE target builds the helper into `tools/latex2omml-bin/<rid>/` on first run.

```bash
cd tools/latex2omml-src
cabal update
cabal install exe:latex2omml \
  --installdir ../latex2omml-bin/<rid> \
  --overwrite-policy=always
```

Where `<rid>` is one of `win-x64`, `osx-x64`, `osx-arm64`, `linux-x64`. F# selects the binary using `System.Runtime.InteropServices.RuntimeInformation`.

`setup.sh` and `setup.ps1` gain a check for `cabal` and `ghc`. If absent, print the install hint:

- Windows: `winget install GHCup.GHCup`
- macOS:   `brew install ghcup` then `ghcup install ghc && ghcup install cabal`

### Phase 2 — CI-built binaries

GitHub Actions matrix produces `win-x64`, `osx-x64`, `osx-arm64`, `linux-x64` binaries on every release tag. Binaries are attached to the GitHub release; `setup.sh`/`setup.ps1` download the asset for the host RID instead of requiring cabal locally. Phase 1 stays as the developer-mode fallback.

This is the path that meaningfully eliminates the GHCup onboarding cost. Worth doing reasonably soon — Phase 1 alone makes first-run on macOS noticeably worse (10+ minutes, ~1 GB of `~/.cabal`).

### Phase 3 — signed & notarised macOS binaries (deferred)

Blocked on the same Apple Developer-ID issue that has deferred a packaged macOS distribution of the main tool. When that account exists, `codesign --force --timestamp --options runtime --sign "Developer ID Application: ..." latex2omml` followed by `xcrun notarytool` for the helper. Until then, macOS users get a Gatekeeper warning on first run that they accept once.

## Onboarding impact

| Mode | First-run friction | Notes |
|---|---|---|
| Phase 1 only (cabal local build) | +10 min, +1 GB `~/.cabal`, occasional GHC pain on Apple Silicon | Acceptable for contributors, painful for users |
| Phase 2 (CI-built binaries downloaded by setup script) | +30 s download | Recommended target before users adopt math-helper path |
| Phase 3 (signed binaries) | invisible | Polish |

Phase 1 is the developer-mode default; Phase 2 should land before the production-replacement Flavour B PR ships.

## Validation strategy

Three layers, in order of cost:

### 1. Haskell unit tests

`cabal test`. Inputs:

```latex
x_i
x^2
x_i^2
\frac{a}{b}
\sqrt{x}
\sqrt[n]{x}
\sum_{i=0}^{n} i
\int_0^1 f(x)\,dx
\left( \frac{a}{b} \right)
\begin{matrix} a & b \\ c & d \end{matrix}
\text{hello}
\mathrm{ABC}
```

Assert: ok = true, response is valid JSON, `omml` parses as XML, root is `m:oMath` (inline) or `m:oMathPara` (display) as expected.

### 2. F# integration tests

Start the process, send a sequence of equations, verify:

- response `id` matches request `id`
- process stays alive across many requests
- malformed LaTeX → `ok = false` with diagnostic
- malformed JSON → controlled error, process recovers
- timeout fires correctly
- cancellation tree-kills the process

### 3. Byte-equality validation against Pandoc (the "Flavour A" deliverable)

Build every deck in `lectures/` twice: once with the existing pipeline, once with the helper running alongside and replacing Pandoc's OMML for each math element. Diff the resulting `.pptx` slide XML after canonical normalisation (namespace prefixes, attribute order, whitespace). Expect zero differences. Any diff is a bug in the wrapper or the protocol — not in the OMML, since `texmath` is the same code.

## Error policy

If conversion fails:

- Keep the original LaTeX source in the build error.
- Identify the slide and source markdown file.
- Fail the build by default.

A `--math-fallback=literal` mode that inserts the original LaTeX as plain text on failure is *not* recommended for teaching slides — silent fallback is easy to miss in review. Leave it unimplemented unless a concrete need arises.

## Milestones (revised order)

1. **Haskell one-shot mode** — `latex2omml --display`, `--inline`, `--version`.
2. **Haskell server mode** — `--server` with JSON-lines.
3. **F# process wrapper** — UTF-8 stdio, stderr drain, timeout, tree-kill on cancel.
4. **SHA cache** — `assetCache/math/<hash>.omml`, keyed on `(helper-version, texmath-version, display, latex)`.
5. **Validation harness (Flavour A)** — diff helper-OMML vs Pandoc-OMML byte-for-byte on every math element across the existing decks. Land this in CI as a regression gate.
6. **FAKE local-build target** — cabal install into `tools/latex2omml-bin/<rid>/`, with `setup.{sh,ps1}` GHCup-presence checks and hints.
7. **(later) CI-built binaries** — release-asset download path in `setup.{sh,ps1}`.
8. **(later) Production replacement (Flavour B)** — strip `$...$` from markdown handed to Pandoc, splice helper OMML at marker sites in post-processing.
9. **(deferred) macOS signing & notarisation** — when Apple Developer ID is available.

## Effort estimate

| Milestones | Focused-work days | Calendar |
|---|---|---|
| 1 + 2 (Haskell) | 1 | ½ week |
| 3 (F# wrapper) | 1 | ½ week |
| 4 (cache) | 0.5 | small |
| 5 (validation harness) | 0.5–1 | small |
| 6 (FAKE target + setup hooks) | 0.5 | small |
| **Subtotal: first stable end-to-end (Flavour A in CI)** | **~3.5–4 days** | **~1 week** |
| 7 (CI binaries) | 2–3 | one-off |
| 8 (Flavour B production replacement) | 1 | small |
| 9 (signing) | 2–3 | one-off; gated on Apple Dev account |

**Realistic total to a math-helper-in-production-pipeline state**: ~1 working week of focused effort plus the CI/binary-release work whenever you take that on.

## Open questions / decisions to make at implementation time

- Whether to ship Phase 1 (cabal local build) as the default or wait until Phase 2 (CI binaries) is also ready. Recommendation: ship Phase 1 first behind the validation-only Flavour A so only contributors need cabal; users see no change. Block Flavour B on Phase 2 landing.
- Whether `latex2omml-bin/` is gitignored or committed. Recommendation: gitignored — the FAKE target and the CI-binary download are both legitimate sources and we shouldn't have stale binaries in version control.
- How `latex2omml --version` formats output. Recommendation: one line, `texmath=<x.y.z> latex2omml=<helper-internal-version>`. Easy to parse, deterministic in the cache key.

## How this relates to the bigger Pandoc-replacement plan

This document covers Phase 1. The bigger plan is the Pandoc-replacement roadmap (separate doc); the four phases sketched there are:

- **Phase A** — build a `SlideXmlModel` and emitter, prove byte-equality against the current post-fixed Pandoc output for the existing decks. No functional change.
- **Phase B** — replace each post-fix pass one-by-one with model-direct emission. Old fixes deleted as their cases get covered.
- **Phase C** — replace the markdown reader. Pandoc is no longer in the runtime pipeline.
- **Phase D** — math via the `latex2omml` helper described in *this* document.

Phase D is sized in days because of texmath byte-identity. Phases A–C are each weeks-to-months. Land Phase D first as the cheapest, lowest-risk way to validate the *infrastructure pieces* (Haskell-binary distribution, persistent server lifecycle, validation-harness diff strategy) — those generalise directly to whatever later helpers Phase A–C might want.
