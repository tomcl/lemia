module rec FSharpLexer

(*

A simple custom lexer for syntax highlighting F# source code.
string -> Token list -> string round trip should preserve characters exactly, including whitespace and comments,
but normalising newlines to Newline tokens.

*)

/// Tokens emitted by the lexer. Preserves all source characters —
/// whitespace and newlines are tokens so the emitter can reproduce
/// layout exactly. Comments are preserved as single tokens.
///
/// Interpolated strings are decomposed into a flat sequence:
///   StringStart "..."
///   StringFragment "literal text"
///   InterpolationStart
///   <normal tokens from the expression>
///   InterpolationEnd
///   StringFragment "more literal text"
///   StringEnd
/// This lets the classifier run normal rules on the interpolated
/// expressions without any nesting awareness.
type Token =
    | Identifier of string
    | Operator of string          // + - * / < > = | & ^ % ! ? ~ : . , ; and multi-char combos
    | Bracket of string           // ( ) [ ] { } [| |] {| |} [< >]
    | NumberLit of string         // full numeric literal including suffix
    | CharLit of string           // full literal including quotes
    | StringStart of string       // the opening quotes and any prefix (e.g. "\"", "@\"", "$\"", "\"\"\"")
    | StringEnd of string         // matching closer
    | StringFragment of string    // literal text inside a string (may contain escapes)
    | InterpolationStart          // the { inside an interpolated string
    | InterpolationEnd            // the matching }
    | Comment of string           // // line comment or (* block comment *), full text including delimiters
    | Whitespace of string        // runs of spaces/tabs (never contains newlines)
    | Newline                     // \n or \r\n, normalised to a single token
    | Unknown of string           // anything the lexer couldn't classify

/// Mutable cursor over the source. Hidden behind the Lexer API.
type private Cursor = {
    mutable Pos: int
    Source: string
}

module private Cur =
    let create (s: string) = { Pos = 0; Source = s }
    let atEnd (c: Cursor) = c.Pos >= c.Source.Length
    let peek (c: Cursor) =
        if atEnd c then '\000' else c.Source.[c.Pos]
    let peekAt (c: Cursor) (offset: int) =
        let i = c.Pos + offset
        if i < 0 || i >= c.Source.Length then '\000' else c.Source.[i]
    let advance (c: Cursor) =
        let ch = peek c
        c.Pos <- c.Pos + 1
        ch
    let startsWith (c: Cursor) (s: string) =
        if c.Pos + s.Length > c.Source.Length then false
        else
            let mutable i = 0
            let mutable ok = true
            while ok && i < s.Length do
                if c.Source.[c.Pos + i] <> s.[i] then ok <- false
                i <- i + 1
            ok
    let consume (c: Cursor) (s: string) =
        if startsWith c s then
            c.Pos <- c.Pos + s.Length
            true
        else false
    let substring (c: Cursor) (startPos: int) =
        c.Source.Substring(startPos, c.Pos - startPos)

// Character classification helpers.
let private isIdentStart ch =
    System.Char.IsLetter ch || ch = '_'

let private isIdentCont ch =
    System.Char.IsLetterOrDigit ch || ch = '_' || ch = '\''

let private isDigit ch = ch >= '0' && ch <= '9'

let private isHexDigit ch =
    isDigit ch
    || (ch >= 'a' && ch <= 'f')
    || (ch >= 'A' && ch <= 'F')

// Operator characters that combine freely into multi-char operators.
// Note: '.' is treated specially (tokenised on its own) because it's
// also the member access dot and combining it with surrounding operators
// would produce surprising results.
let private isOpChar ch =
    match ch with
    | '+' | '-' | '*' | '/' | '%' | '^' | '&' | '|'
    | '<' | '>' | '=' | '!' | '~' | '?' | '@' | ':' -> true
    | _ -> false

// Brackets we recognise as distinct single tokens or multi-char pairs.
// Returned as whichever longest match applies at the current position.
let private tryBracket (c: Cursor) =
    if Cur.consume c "[|" then Some "[|"
    elif Cur.consume c "|]" then Some "|]"
    elif Cur.consume c "{|" then Some "{|"
    elif Cur.consume c "|}" then Some "|}"
    elif Cur.consume c "[<" then Some "[<"
    elif Cur.consume c ">]" then Some ">]"
    else
        match Cur.peek c with
        | '(' | ')' | '[' | ']' | '{' | '}' ->
            let ch = Cur.advance c
            Some (string ch)
        | _ -> None

// Line comment: // to end of line (exclusive of the newline itself).
let private readLineComment (c: Cursor) : Token =
    let start = c.Pos
    // consume //
    c.Pos <- c.Pos + 2
    while not (Cur.atEnd c) && Cur.peek c <> '\n' && Cur.peek c <> '\r' do
        c.Pos <- c.Pos + 1
    Comment (Cur.substring c start)

// Block comment: (* ... *), nested.
let private readBlockComment (c: Cursor) : Token =
    let start = c.Pos
    c.Pos <- c.Pos + 2  // consume (*
    let mutable depth = 1
    while depth > 0 && not (Cur.atEnd c) do
        if Cur.startsWith c "(*" then
            c.Pos <- c.Pos + 2
            depth <- depth + 1
        elif Cur.startsWith c "*)" then
            c.Pos <- c.Pos + 2
            depth <- depth - 1
        else
            c.Pos <- c.Pos + 1
    Comment (Cur.substring c start)

// Whitespace (spaces, tabs — not newlines).
let private readWhitespace (c: Cursor) : Token =
    let start = c.Pos
    while not (Cur.atEnd c) && (Cur.peek c = ' ' || Cur.peek c = '\t') do
        c.Pos <- c.Pos + 1
    Whitespace (Cur.substring c start)

// Newline, either \n or \r\n.
let private readNewline (c: Cursor) : Token =
    if Cur.startsWith c "\r\n" then c.Pos <- c.Pos + 2
    else c.Pos <- c.Pos + 1
    Newline

// Identifier or keyword-candidate. We emit Identifier and let the
// classifier decide if it's a keyword via the context lookup.
let private readIdentifier (c: Cursor) : Token =
    let start = c.Pos
    c.Pos <- c.Pos + 1  // first char already checked
    while not (Cur.atEnd c) && isIdentCont (Cur.peek c) do
        c.Pos <- c.Pos + 1
    Identifier (Cur.substring c start)

// Number: handles decimal, hex (0x...), octal (0o...), binary (0b...),
// exponent notation, type suffixes (L, u, f, m, etc.).
let private readNumber (c: Cursor) : Token =
    let start = c.Pos
    // 0x / 0o / 0b prefixes
    if Cur.peek c = '0' && (Cur.peekAt c 1 = 'x' || Cur.peekAt c 1 = 'X') then
        c.Pos <- c.Pos + 2
        while not (Cur.atEnd c) && (isHexDigit (Cur.peek c) || Cur.peek c = '_') do
            c.Pos <- c.Pos + 1
    elif Cur.peek c = '0' && (Cur.peekAt c 1 = 'o' || Cur.peekAt c 1 = 'O') then
        c.Pos <- c.Pos + 2
        while not (Cur.atEnd c) && ((Cur.peek c >= '0' && Cur.peek c <= '7') || Cur.peek c = '_') do
            c.Pos <- c.Pos + 1
    elif Cur.peek c = '0' && (Cur.peekAt c 1 = 'b' || Cur.peekAt c 1 = 'B') then
        c.Pos <- c.Pos + 2
        while not (Cur.atEnd c) && (Cur.peek c = '0' || Cur.peek c = '1' || Cur.peek c = '_') do
            c.Pos <- c.Pos + 1
    else
        // decimal integer part
        while not (Cur.atEnd c) && (isDigit (Cur.peek c) || Cur.peek c = '_') do
            c.Pos <- c.Pos + 1
        // fractional part — only if the char after . is a digit, otherwise
        // . is the member-access operator and not part of the number
        if Cur.peek c = '.' && isDigit (Cur.peekAt c 1) then
            c.Pos <- c.Pos + 1
            while not (Cur.atEnd c) && (isDigit (Cur.peek c) || Cur.peek c = '_') do
                c.Pos <- c.Pos + 1
        // exponent
        if Cur.peek c = 'e' || Cur.peek c = 'E' then
            c.Pos <- c.Pos + 1
            if Cur.peek c = '+' || Cur.peek c = '-' then c.Pos <- c.Pos + 1
            while not (Cur.atEnd c) && isDigit (Cur.peek c) do
                c.Pos <- c.Pos + 1
    // type suffix — any trailing identifier-like characters. This is lax;
    // a strict lexer would enumerate the valid suffixes (L, UL, f, m, etc.).
    // For highlighting, lax is fine.
    while not (Cur.atEnd c) && (System.Char.IsLetter (Cur.peek c)) do
        c.Pos <- c.Pos + 1
    NumberLit (Cur.substring c start)

// Character literal: 'c', '\n', '\u0041', '\x41', '\'', etc.
let private readCharLit (c: Cursor) : Token =
    let start = c.Pos
    c.Pos <- c.Pos + 1  // opening '
    // Either an escape sequence or a single character, then closing '.
    // We're lenient: consume until the next unescaped '.
    if Cur.peek c = '\\' then
        c.Pos <- c.Pos + 1
        // consume escape contents — usually 1 char, sometimes more (\uXXXX)
        // For highlighting, consume a reasonable run of identifier-like chars.
        if not (Cur.atEnd c) then c.Pos <- c.Pos + 1
        while not (Cur.atEnd c) && Cur.peek c <> '\'' && Cur.peek c <> '\n' do
            c.Pos <- c.Pos + 1
    elif not (Cur.atEnd c) && Cur.peek c <> '\'' then
        c.Pos <- c.Pos + 1
    if Cur.peek c = '\'' then c.Pos <- c.Pos + 1
    // F# also has byte-char 'c'B
    if Cur.peek c = 'B' then c.Pos <- c.Pos + 1
    CharLit (Cur.substring c start)

/// Read a string literal starting at the current position.
/// Handles:
///   - plain strings "..."
///   - verbatim @"..."
///   - triple-quoted """..."""
///   - interpolated $"..." with {expr}
///   - combinations: $@"...", $"""...""", @$"..."
///
/// Emits a sequence of tokens. Interpolated expressions are recursively
/// lexed and their tokens inlined between InterpolationStart/End.
let private readString (c: Cursor) (emit: Token -> unit) =
    // Determine prefix and quote style.
    let start = c.Pos
    let mutable isVerbatim = false
    let mutable isInterp = false
    // Consume prefix chars: $ and @ in either order.
    while Cur.peek c = '$' || Cur.peek c = '@' do
        if Cur.peek c = '$' then isInterp <- true
        if Cur.peek c = '@' then isVerbatim <- true
        c.Pos <- c.Pos + 1
    // Determine quote style.
    let isTriple = Cur.startsWith c "\"\"\""
    let quote =
        if isTriple then
            c.Pos <- c.Pos + 3
            "\"\"\""
        else
            c.Pos <- c.Pos + 1
            "\""
    emit (StringStart (c.Source.Substring(start, c.Pos - start)))

    // Read fragments and interpolations until the closing quote.
    let fragStart = ref c.Pos

    let flushFragment () =
        if c.Pos > !fragStart then
            emit (StringFragment (c.Source.Substring(!fragStart, c.Pos - !fragStart)))
            fragStart := c.Pos

    let mutable finished = false
    while not finished && not (Cur.atEnd c) do
        // End of string?
        if isTriple then
            if Cur.startsWith c "\"\"\"" then
                flushFragment ()
                let endStart = c.Pos
                c.Pos <- c.Pos + 3
                emit (StringEnd (c.Source.Substring(endStart, c.Pos - endStart)))
                finished <- true
            else
                c.Pos <- c.Pos + 1
        else
            match Cur.peek c with
            | '"' when isVerbatim && Cur.peekAt c 1 = '"' ->
                // "" inside verbatim = escaped quote, part of content
                c.Pos <- c.Pos + 2
            | '"' ->
                flushFragment ()
                let endStart = c.Pos
                c.Pos <- c.Pos + 1
                emit (StringEnd (c.Source.Substring(endStart, c.Pos - endStart)))
                finished <- true
            | '\\' when not isVerbatim ->
                // Skip escape: \n, \t, \", \\, \uXXXX, etc.
                c.Pos <- c.Pos + 1
                if not (Cur.atEnd c) then c.Pos <- c.Pos + 1
            | '{' when isInterp && Cur.peekAt c 1 = '{' ->
                // Escaped brace — part of content.
                c.Pos <- c.Pos + 2
            | '}' when isInterp && Cur.peekAt c 1 = '}' ->
                c.Pos <- c.Pos + 2
            | '{' when isInterp ->
                flushFragment ()
                c.Pos <- c.Pos + 1
                emit InterpolationStart
                // Lex tokens until the matching closing brace.
                // We maintain a depth counter to allow nested braces inside
                // the expression (e.g. record or anonymous record literals).
                let mutable depth = 1
                while depth > 0 && not (Cur.atEnd c) do
                    match Cur.peek c with
                    | '{' ->
                        depth <- depth + 1
                        emit (Bracket "{")
                        c.Pos <- c.Pos + 1
                    | '}' ->
                        depth <- depth - 1
                        if depth = 0 then
                            c.Pos <- c.Pos + 1
                            emit InterpolationEnd
                        else
                            emit (Bracket "}")
                            c.Pos <- c.Pos + 1
                    | _ ->
                        // Lex one token inside the interpolation by recursive
                        // dispatch. We reuse the main token dispatcher below
                        // via the `stepOne` function passed in by the caller.
                        // See main lexer loop — we inline the logic here to
                        // avoid circular definitions.
                        stepOneToken c emit
                fragStart := c.Pos
            | '\n' | '\r' when not isTriple && not isVerbatim ->
                // Plain string can't span a newline; close it defensively.
                flushFragment ()
                emit (StringEnd "")
                finished <- true
            | _ ->
                c.Pos <- c.Pos + 1

    if not finished then
        // Unterminated string: flush whatever we have.
        flushFragment ()
        emit (StringEnd "")

/// Lex one token from the cursor and pass it to the emit callback.
/// This is the main dispatcher. Extracted as a function so that
/// string-interpolation expressions can recursively invoke it.
let private stepOneToken (c: Cursor) (emit: Token -> unit) : unit =
    if Cur.atEnd c then () else

    let ch = Cur.peek c

    // Newline.
    if ch = '\n' || ch = '\r' then
        emit (readNewline c)

    // Whitespace.
    elif ch = ' ' || ch = '\t' then
        emit (readWhitespace c)

    // Line comment.
    elif Cur.startsWith c "//" then
        emit (readLineComment c)

    // Block comment.
    elif Cur.startsWith c "(*" then
        emit (readBlockComment c)

    // String literal (with optional $ and @ prefixes).
    elif ch = '"' || ch = '@' && Cur.peekAt c 1 = '"'
                 || ch = '$' && (Cur.peekAt c 1 = '"' || Cur.peekAt c 1 = '@')
                 || ch = '@' && Cur.peekAt c 1 = '$' then
        readString c emit

    // Character literal.
    elif ch = '\'' then
        // Careful: single quote is also valid in identifiers (e.g. `let x' = ...`).
        // It's a char literal only if we're not in an identifier context, which
        // the dispatcher guarantees (we only get here when starting a new token).
        emit (readCharLit c)

    // Number.
    elif isDigit ch then
        emit (readNumber c)

    // Identifier.
    elif isIdentStart ch then
        emit (readIdentifier c)

    // Bracket.
    elif (match tryBracket c with Some b -> emit (Bracket b); true | None -> false) then
        ()

    // Operator. Greedy: consume a run of operator chars.
    // Exception: '.' is always a single-char token so that `x.y` tokenises as
    // Identifier "x", Operator ".", Identifier "y" rather than a stray op chain.
    elif ch = '.' then
        c.Pos <- c.Pos + 1
        emit (Operator ".")

    elif isOpChar ch then
        let start = c.Pos
        while not (Cur.atEnd c) && isOpChar (Cur.peek c) do
            c.Pos <- c.Pos + 1
        emit (Operator (Cur.substring c start))

    // Punctuation that isn't an operator: , ;
    elif ch = ',' || ch = ';' then
        c.Pos <- c.Pos + 1
        emit (Operator (string ch))

    // Backtick-quoted identifier: ``name with spaces``
    elif ch = '`' && Cur.peekAt c 1 = '`' then
        let start = c.Pos
        c.Pos <- c.Pos + 2
        while not (Cur.atEnd c) && not (Cur.startsWith c "``") do
            c.Pos <- c.Pos + 1
        if Cur.startsWith c "``" then c.Pos <- c.Pos + 2
        emit (Identifier (Cur.substring c start))

    // Unknown character — emit and advance so we never loop.
    else
        let start = c.Pos
        c.Pos <- c.Pos + 1
        emit (Unknown (Cur.substring c start))

/// Main entry point: tokenise a source string.
let tokenise (source: string) : Token list =
    let cursor = Cur.create source
    let tokens = System.Collections.Generic.List<Token>()
    let emit t = tokens.Add t
    while not (Cur.atEnd cursor) do
        stepOneToken cursor emit
    List.ofSeq tokens