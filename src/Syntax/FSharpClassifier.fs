module FSharpClassifier

// Semantic classifier for F# tokens emitted by `FSharpLexer`. Walks the token stream,
// elaborates a `Context` of currently-visible names (keywords, nominal/type names, active
// patterns), and emits a `Classification` tag (from `FSharpColorStyle`) per token.
// Consumed by `PptxCodeBlocks` for fenced F# code blocks.

open FSharpLexer

/// Classification context: the sets of names the classifier uses to
/// decide what each Identifier token is. Three sets, flat lookup:
///   - Keywords: the F# reserved words. Populated once, never changed.
///   - NominalNames: types, DU cases, modules, built-in types.
///     All folded into ClsTypeOrCase.
///   - ActivePatterns: kept separately during scanning, but at
///     classification time they also resolve to ClsTypeOrCase.
///     Separation is preserved so the decision to merge colours
///     can be reversed later without reworking elaboration.
type Context = {
    Keywords: Set<string>
    NominalNames: Set<string>
    ActivePatterns: Set<string>
}

module Context =

    /// Initial context: F# keywords and a starter set of built-in types
    /// and commonly-used module names. Both types and modules land in
    /// NominalNames because they share a colour. Extend either set as
    /// new names come up in practice — cheap and compositional.
    let empty : Context = {
        Keywords = Set.ofList [
            "abstract"; "and"; "as"; "assert"; "base"; "begin"; "class"
            "default"; "delegate"; "do"; "done"; "downcast"; "downto"
            "elif"; "else"; "end"; "exception"; "extern"
            "false"; "finally"; "fixed"; "for"; "fun"; "function"
            "global"; "if"; "in"; "inherit"; "inline"; "interface"; "internal"
            "lazy"; "let"; "match"; "member"; "module"; "mutable"
            "namespace"; "new"; "not"; "null"
            "of"; "open"; "or"; "override"
            "private"; "public"; "rec"; "return"
            "static"; "struct"; "then"; "to"; "true"; "try"; "type"
            "upcast"; "use"; "val"; "void"; "when"; "while"; "with"; "yield"
        ]

        NominalNames = Set.ofList [
            // built-in primitives
            "int"; "int32"; "int64"; "uint32"; "uint64"
            "nativeint"; "unativeint"
            "float"; "float32"; "double"; "single"; "decimal"
            "bool"; "string"; "char"
            "byte"; "sbyte"; "int16"; "uint16"
            "unit"; "obj"; "exn"; "void"

            // built-in generics (both constructor and abbreviation forms)
            "option"; "voption"; "list"; "array"; "seq"; "ref"
            "Option"; "ValueOption"; "Result"; "Choice"
            "Async"; "Task"; "Lazy"; "Nullable"
            "Map"; "Set"; "Dictionary"; "ResizeArray"; "HashSet"

            // common modules (same colour as types — intentional)
            "List"; "Seq"; "Array"; "String"; "Char"
            "Option"; "Result"; "Async"; "Task"; "Map"; "Set"
            "Math"; "Console"; "File"; "Directory"; "Path"
            "System"; "IO"; "Text"; "Collections"; "Generic"
        ]

        ActivePatterns = Set.empty
    }

    let addNominal (name: string) (ctx: Context) =
        { ctx with NominalNames = ctx.NominalNames.Add name }

    let addActivePattern (name: string) (ctx: Context) =
        { ctx with ActivePatterns = ctx.ActivePatterns.Add name }

// ---------------------------------------------------------------------------
// Elaboration: scan a token stream and add discovered declarations to the
// context. Run this first on the prelude, then on the fragment, folding
// into the same context. The result is used by `classify`.
// ---------------------------------------------------------------------------

/// Is this token "structural" — something the elaborator cares about?
/// Whitespace, newlines, and comments are skipped during pattern matching
/// so declarations can span them.
let private isStructural (t: Token) =
    match t with
    | Whitespace _ | Newline | Comment _ -> false
    | _ -> true

/// Drop leading non-structural tokens and return the rest.
let private skipTrivia (tokens: Token list) =
    tokens |> List.skipWhile (isStructural >> not)

/// Pattern helpers for the elaborator. We match against structural tokens
/// only, so declarations aren't disrupted by intervening whitespace.
let private (|Ident|_|) (t: Token) =
    match t with Identifier s -> Some s | _ -> None

let private (|Op|_|) (s: string) (t: Token) =
    match t with Operator op when op = s -> Some () | _ -> None

let private (|Kw|_|) (s: string) (t: Token) =
    match t with Identifier kw when kw = s -> Some () | _ -> None

/// Is this name the kind of thing we treat as nominal?
/// Uppercase first letter is our syntactic convention for types/cases.
let private looksNominal (name: string) =
    name.Length > 0 && System.Char.IsUpper name.[0]

/// Extract the active-pattern names from a parenthesised active-pattern
/// header. Given the structural tokens *inside* the outer parens of
///   let (|Name1|Name2|_|) x = ...
/// — i.e. the sequence starting with `|`, interspersed with identifiers
/// and `|`s — collect the identifiers. Stops at the first non-pattern
/// token. Returns (names, remainingTokens).
let private readActivePatternNames (tokens: Token list) =
    let rec loop acc ts =
        match ts with
        | Operator "|" :: Identifier name :: rest -> loop (name :: acc) rest
        | Operator "|" :: Operator "_" :: rest -> loop acc rest
        | Operator "|" :: rest -> loop acc rest       // trailing |
        | _ -> List.rev acc, ts
    loop [] tokens

/// Walk the token list, recognise declaration forms, and fold discovered
/// names into the context.
///
/// Recognised forms (all line- or span-based, no full parsing):
///
///   type Name ...                      -> Name is nominal
///   type Name<...> ...                 -> Name is nominal
///   type Name = | Case1 | Case2 ...    -> Name + cases are nominal
///   type Name = Case of ...            -> Name + Case are nominal
///   | Case of ...                      -> Case is nominal (inside type block)
///   let (|A|B|_|) ...                  -> A, B are active patterns
///
/// We don't attempt to scope: every name found goes into the global sets
/// for the whole fragment. This matches the "no clashes" assumption.
let rec elaborateContext (tokens: Token list) (ctx: Context) : Context =
    match skipTrivia tokens with
    | [] -> ctx

    // let (|Name1|Name2|...|) — active pattern definition
    | Kw "let" :: rest ->
        let rest = skipTrivia rest
        // optional `rec`, `inline`, etc.
        let rest = 
            match rest with
            | Kw "rec" :: r | Kw "inline" :: r -> skipTrivia r
            | _ -> rest
        match rest with
        | Bracket "(" :: inner ->
            let inner = skipTrivia inner
            let names, after = readActivePatternNames inner
            if not (List.isEmpty names) then
                // Expect closing ')'; skip tokens until we find it, then continue.
                let afterParen =
                    after
                    |> List.skipWhile (fun t -> 
                        match t with Bracket ")" -> false | _ -> true)
                    |> (function _ :: r -> r | [] -> [])
                let ctx' =
                    (ctx, names)
                    ||> List.fold (fun c n -> Context.addActivePattern n c)
                elaborateContext afterParen ctx'
            else
                elaborateContext rest ctx
        | _ ->
            elaborateContext rest ctx

    // type Name ... — type declaration
    | Kw "type" :: rest ->
        let rest = skipTrivia rest
        match rest with
        | Identifier name :: afterName when looksNominal name ->
            let ctx = Context.addNominal name ctx
            // Walk forward to find '=' or end of declaration, collecting
            // DU cases introduced by '|' along the way (and the one-liner
            // first-case-after-= form).
            let rec readBody (inBody: bool) (afterEq: bool) ts c =
                match skipTrivia ts with
                | [] -> c, []
                // A new top-level let/type/module/namespace/open ends the body.
                | Kw "let" :: _ 
                | Kw "type" :: _ 
                | Kw "module" :: _
                | Kw "namespace" :: _
                | Kw "open" :: _ when inBody ->
                    c, ts
                // '=' enters the body.
                | Operator "=" :: r ->
                    readBody true true r c
                // After '=' or '|', an uppercase identifier is a DU case.
                | Operator "|" :: r when inBody ->
                    match skipTrivia r with
                    | Identifier n :: r2 when looksNominal n ->
                        let c' = Context.addNominal n c
                        readBody true false r2 c'
                    | r2 ->
                        readBody true false r2 c
                | Identifier n :: r when afterEq && looksNominal n && inBody ->
                    let c' = Context.addNominal n c
                    readBody true false r c'
                // Trivia and other tokens: skip and continue.
                | _ :: r -> readBody inBody afterEq r c
            let ctx', remaining = readBody false false afterName ctx
            elaborateContext remaining ctx'
        | _ ->
            elaborateContext rest ctx

    // Any other token: skip and continue.
    | _ :: rest ->
        elaborateContext rest ctx

// ---------------------------------------------------------------------------
// Classification: walk a token list and classify each one.
// Not recursive in a structural sense — we don't descend into token contents.
// But interpolated strings require a mode change: tokens between
// StringStart and StringEnd are part of a string, except tokens between
// InterpolationStart and InterpolationEnd which revert to normal code.
// ---------------------------------------------------------------------------

open FSharpColorStyle
open Context

/// The classifier's traversal mode. `InString` means we're between
/// StringStart and StringEnd. `InInterpolation` means we're between
/// InterpolationStart and InterpolationEnd, nested inside a string.
/// Interpolations can't nest strings in practice (F# allows it but
/// nobody writes it); if they do, we handle it correctly by stacking.
type private Mode =
    | Normal
    | InString
    | InInterpolation

/// Classify a single identifier according to the context.
let private classifyIdentifier (ctx: Context) (name: string) : Classification =
    if ctx.Keywords.Contains name then ClsKeyword
    elif ctx.ActivePatterns.Contains name then ClsTypeOrCase
    elif ctx.NominalNames.Contains name then ClsTypeOrCase
    else ClsDefault

/// Classify a single token in a given mode. Returns the classification
/// and the new mode to use for subsequent tokens.
let private classifyToken (ctx: Context) (mode: Mode) (tok: Token)
    : Classification * Mode =
    match mode, tok with
    // String bracketing: transitions.
    | _, StringStart _ -> ClsString, InString
    | InString, StringEnd _ -> ClsString, Normal
    | InInterpolation, StringEnd _ -> ClsString, Normal   // shouldn't happen
    | InString, InterpolationStart -> ClsDefault, InInterpolation
    | InInterpolation, InterpolationEnd -> ClsDefault, InString

    // Everything inside a string that isn't an interpolation boundary is string.
    | InString, _ -> ClsString, InString

    // Inside an interpolation, classify normally.
    | InInterpolation, Identifier name ->
        classifyIdentifier ctx name, InInterpolation
    | InInterpolation, NumberLit _ -> ClsNumber, InInterpolation
    | InInterpolation, CharLit _ -> ClsString, InInterpolation
    | InInterpolation, Comment _ -> ClsComment, InInterpolation
    | InInterpolation, _ -> ClsDefault, InInterpolation

    // Normal mode.
    | Normal, Identifier name -> classifyIdentifier ctx name, Normal
    | Normal, NumberLit _ -> ClsNumber, Normal
    | Normal, CharLit _ -> ClsString, Normal
    | Normal, Comment _ -> ClsComment, Normal
    | Normal, _ -> ClsDefault, Normal

/// Classify a token list. Returns (Classification, Token) pairs in order.
/// Not recursive — it's a left-fold threading the mode state.
let classify (ctx: Context) (tokens: Token list)
    : (Classification * Token) list =
    let rec loop mode acc ts =
        match ts with
        | [] -> List.rev acc
        | t :: rest ->
            let cls, newMode = classifyToken ctx mode t
            loop newMode ((cls, t) :: acc) rest
    loop Normal [] tokens

let colourString (code: string) : (RunStyle * Token) list =
    let tokens = FSharpLexer.tokenise code
    let ctx = 
        Context.empty
        |> elaborateContext tokens
    classify ctx tokens
    |> List.map (fun (cls, tok) -> (LightTheme.styleFor cls, tok))
