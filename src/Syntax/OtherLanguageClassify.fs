module OtherLanguageClassify

// Non-F# syntax classification using TextMate grammars (via `TextMateSharp`). Loads
// bundled grammars and theme rules from `syntax/`, maps theme scopes to the shared
// `Classification` enum (from `FSharpColorStyle`) so both F# and non-F# classifiers
// produce a uniform output. Consumed by `PptxCodeBlocks` to highlight non-F# fenced code
// blocks.

open System
open System.Collections.Generic
open System.IO
open System.Text.Json
open FSharpColorStyle
open TextMateSharp.Grammars
open TextMateSharp.Internal.Grammars.Reader
open TextMateSharp.Internal.Types
open TextMateSharp.Internal.Themes.Reader
open TextMateSharp.Registry
open TextMateSharp.Themes

[<CLIMutable>]
type SyntaxLanguage =
    { fence: string
      scope: string
      grammar: string
      aliases: string array }

[<CLIMutable>]
type SyntaxManifest =
    { languages: SyntaxLanguage array
      defaults: string array array
      overrides: Dictionary<string, string array array> }

type private ResolvedLanguage =
    { CanonicalFence: string
      ScopeName: string }

type private SyntaxRegistryOptions(grammarByScope: IReadOnlyDictionary<string, IRawGrammar>) =
    let defaultLocator = DefaultLocator()
    let defaultTheme =
        let themeJson =
            """
            {
              \"name\": \"lemia-default\",
              \"settings\": [
                {
                  \"settings\": {
                    \"foreground\": \"#1A1A1A\"
                  }
                }
              ]
            }
            """

        let bytes = System.Text.Encoding.UTF8.GetBytes(themeJson)
        use stream = new MemoryStream(bytes)
        use reader = new StreamReader(stream)
        ThemeReader.ReadThemeSync(reader)

    interface IRegistryOptions with
        member _.GetGrammar(scopeName: string) =
            match grammarByScope.TryGetValue scopeName with
            | true, grammar -> grammar
            | _ -> null

        member _.GetInjections(_scopeName: string) =
            upcast Array.empty<string>

        member _.GetDefaultTheme() =
            defaultTheme

        member _.GetTheme(themeName: string) =
            match defaultLocator.GetTheme(themeName) with
            | null -> defaultTheme
            | theme -> theme

let private normalizeFenceSuffix (fenceSuffix: string) =
    fenceSuffix.Trim().ToLowerInvariant()

let private candidateManifestPaths () =
    [ Path.Combine(Directory.GetCurrentDirectory(), "syntax", "manifest.json")
      Path.Combine(AppContext.BaseDirectory, "syntax", "manifest.json") ]

let private findManifestPath () =
    candidateManifestPaths ()
    |> List.tryFind File.Exists
    |> Option.defaultWith (fun () -> failwith "Could not find syntax/manifest.json for other-language highlighting.")

let private normalizeMappings (mappings: string array array) =
    mappings
    |> Array.choose (function
        | [| scopeFragment; semanticClass |] -> Some(scopeFragment, semanticClass)
        | _ -> None)
    |> Array.toList

let private parseClassification (semanticClass: string) =
    match semanticClass.Trim().ToLowerInvariant() with
    | "keyword" -> ClsKeyword
    | "preprocessor" -> ClsPreprocessor
    | "typeorcase" -> ClsTypeOrCase
    | "string" -> ClsString
    | "number" -> ClsNumber
    | "comment" -> ClsComment
    | _ -> ClsDefault

let private loadSyntaxConfiguration =
    lazy
        let manifestPath = findManifestPath ()
        let syntaxRoot = Path.GetDirectoryName manifestPath
        let options = JsonSerializerOptions(PropertyNameCaseInsensitive = true)
        let manifest = JsonSerializer.Deserialize<SyntaxManifest>(File.ReadAllText manifestPath, options)

        if isNull (box manifest) then
            failwith "syntax/manifest.json could not be parsed."

        let grammarDir = Path.Combine(syntaxRoot, "grammars")
        let grammarByScope = Dictionary<string, IRawGrammar>(StringComparer.OrdinalIgnoreCase)

        if Directory.Exists grammarDir then
            for grammarPath in Directory.GetFiles(grammarDir, "*.json", SearchOption.AllDirectories) do
                use reader = new StreamReader(grammarPath)
                let grammar: IRawGrammar = GrammarReader.ReadGrammarSync(reader)
                let scopeName = grammar.GetScopeName()

                if not (String.IsNullOrWhiteSpace scopeName) then
                    grammarByScope.[scopeName] <- grammar

        let languagesByFence = Dictionary<string, ResolvedLanguage>(StringComparer.OrdinalIgnoreCase)

        for language in manifest.languages do
            let resolved =
                { CanonicalFence = normalizeFenceSuffix language.fence
                  ScopeName = language.scope }

            if resolved.CanonicalFence <> "" then
                languagesByFence.[resolved.CanonicalFence] <- resolved

            for alias in language.aliases do
                let normalizedAlias = normalizeFenceSuffix alias
                if normalizedAlias <> "" then
                    languagesByFence.[normalizedAlias] <- resolved

        let defaultMappings = manifest.defaults |> normalizeMappings
        let overrideMappings =
            if isNull (box manifest.overrides) then
                Dictionary<string, (string * string) list>(StringComparer.OrdinalIgnoreCase)
            else
                let dict = Dictionary<string, (string * string) list>(StringComparer.OrdinalIgnoreCase)
                for kvp in manifest.overrides do
                    dict.[normalizeFenceSuffix kvp.Key] <- kvp.Value |> normalizeMappings
                dict

        let registry = Registry(SyntaxRegistryOptions(grammarByScope))
        languagesByFence, defaultMappings, overrideMappings, registry

let private tryResolveLanguage (fenceSuffix: string) =
    let normalizedFence = normalizeFenceSuffix fenceSuffix
    let languagesByFence, _, _, _ = loadSyntaxConfiguration.Value

    if normalizedFence = "" || normalizedFence = "f#" || normalizedFence = "fsharp" then
        None
    else
        match languagesByFence.TryGetValue normalizedFence with
        | true, language -> Some language
        | _ -> None

let tryGetHandledLanguage (fenceSuffix: string) =
    tryResolveLanguage fenceSuffix |> Option.map _.CanonicalFence

let isHandledLanguage (fenceSuffix: string) =
    tryGetHandledLanguage fenceSuffix |> Option.isSome

let handledLanguages () =
    let languagesByFence, _, _, _ = loadSyntaxConfiguration.Value

    languagesByFence.Values
    |> Seq.map _.CanonicalFence
    |> Seq.distinct
    |> Seq.sort
    |> Seq.toList

let private tryMatchScopeMapping (mappings: (string * string) list) (scopes: string list) =
    mappings
    |> List.tryPick (fun (scopeFragment, semanticClass) ->
        let normalizedFragment = scopeFragment.ToLowerInvariant()

        scopes
        |> List.tryFind (fun scope -> scope.ToLowerInvariant().Contains normalizedFragment)
        |> Option.map (fun _ -> parseClassification semanticClass))

let private classificationForScopes (canonicalFence: string) (scopes: string list) =
    let _, defaultMappings, overrideMappings, _ = loadSyntaxConfiguration.Value
    let overrideMappingsForLanguage =
        match overrideMappings.TryGetValue canonicalFence with
        | true, mappings -> mappings
        | _ -> []

    match tryMatchScopeMapping overrideMappingsForLanguage scopes with
    | Some classification -> classification
    | None ->
        match tryMatchScopeMapping defaultMappings scopes with
        | Some classification -> classification
        | None -> ClsDefault

let tryHighlight (languageName: string) (code: string) : (RunStyle * string) list list option =
    match tryResolveLanguage languageName with
    | None -> None
    | Some language ->
        let _, _, _, registry = loadSyntaxConfiguration.Value
        let grammar = registry.LoadGrammar(language.ScopeName)

        if isNull (box grammar) then
            None
        else
            let normalizedCode = code.Replace("\r\n", "\n")
            let inputLines = normalizedCode.Split('\n') |> Array.toList
            let mutable ruleStack = null

            inputLines
            |> List.map (fun line ->
                let result = grammar.TokenizeLine(LineText line, ruleStack, TimeSpan.FromSeconds 1.0)
                ruleStack <- result.RuleStack

                result.Tokens
                |> Seq.choose (fun token ->
                    let startIndex = max 0 token.StartIndex
                    let endIndex = min line.Length token.EndIndex

                    if endIndex <= startIndex then
                        None
                    else
                        let text = line.Substring(startIndex, endIndex - startIndex)
                        let scopes = token.Scopes |> Seq.toList
                        let cls = classificationForScopes language.CanonicalFence scopes
                        Some(LightTheme.styleFor cls, text))
                |> Seq.toList)
            |> Some
