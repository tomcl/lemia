module OtherLanguageClassify

open System.Collections.Generic
open System.Threading
open ColorCode
open ColorCode.Common
open ColorCode.Compilation
open ColorCode.Parsing
open FSharpColorStyle

let private builtInLanguagesById =
    let languages = Dictionary<string, ILanguage>()

    for language in Languages.All do
        languages.[language.Id.ToLowerInvariant()] <- language

    languages

let private languageRepository = LanguageRepository(builtInLanguagesById)
let private languageCompiler = new LanguageCompiler(Dictionary<string, CompiledLanguage>(), new ReaderWriterLockSlim())
let private languageParser = LanguageParser(languageCompiler, languageRepository)

let private normalizeLanguageName (fenceSuffix: string) =
    let languageName = fenceSuffix.Trim().ToLowerInvariant()
    if languageName = "fsharp" then "f#" else languageName

let private tryResolveLanguage (fenceSuffix: string) =
    let languageName = normalizeLanguageName fenceSuffix

    if languageName = "" then
        None
    else
        match builtInLanguagesById.TryGetValue languageName with
        | true, language -> Some language
        | _ ->
            Languages.All
            |> Seq.tryFind (fun language -> language.HasAlias languageName)

let tryGetHandledLanguage (fenceSuffix: string) =
    match tryResolveLanguage fenceSuffix with
    | Some language when language.Id <> "f#" -> Some language.Id
    | _ -> None

let isHandledLanguage (fenceSuffix: string) =
    tryGetHandledLanguage fenceSuffix |> Option.isSome

let handledLanguages () =
    builtInLanguagesById.Values
    |> Seq.map _.Id
    |> Seq.filter (fun id -> id <> "f#")
    |> Seq.distinct
    |> Seq.sort
    |> Seq.toList

let private styleForScopes (scopes: IList<Scope>) =
    let scopeNames = scopes |> Seq.map _.Name |> Set.ofSeq

    if scopeNames.Contains ScopeName.Comment
       || scopeNames.Contains ScopeName.HtmlComment
       || scopeNames.Contains ScopeName.XmlComment then
        LightTheme.styleFor ClsComment
    elif scopeNames.Contains ScopeName.String
         || scopeNames.Contains ScopeName.StringCSharpVerbatim
         || scopeNames.Contains ScopeName.StringEscape
         || scopeNames.Contains ScopeName.HtmlAttributeValue
         || scopeNames.Contains ScopeName.XmlAttributeValue
         || scopeNames.Contains ScopeName.JsonString then
        LightTheme.styleFor ClsString
    elif scopeNames.Contains ScopeName.Number
         || scopeNames.Contains ScopeName.JsonNumber then
        LightTheme.styleFor ClsNumber
    elif scopeNames.Contains ScopeName.Keyword
         || scopeNames.Contains ScopeName.ControlKeyword
         || scopeNames.Contains ScopeName.PreprocessorKeyword
         || scopeNames.Contains ScopeName.PseudoKeyword then
        LightTheme.styleFor ClsKeyword
    elif scopeNames.Contains ScopeName.Type
         || scopeNames.Contains ScopeName.ClassName
         || scopeNames.Contains ScopeName.NameSpace
         || scopeNames.Contains ScopeName.Constructor
         || scopeNames.Contains ScopeName.TypeVariable
         || scopeNames.Contains ScopeName.Predefined then
        LightTheme.styleFor ClsTypeOrCase
    else
        LightTheme.styleFor ClsDefault

let tryHighlight (languageName: string) (code: string) : (RunStyle * string) list list option =
    match tryResolveLanguage languageName with
    | Some language when language.Id <> "f#" ->
        let lines = ResizeArray<ResizeArray<RunStyle * string>>()
        let mutable currentLine = ResizeArray<RunStyle * string>()

        let flushLine () =
            lines.Add currentLine
            currentLine <- ResizeArray<RunStyle * string>()

        let appendSegment style (text: string) =
            let parts = text.Replace("\r\n", "\n").Split('\n')

            parts
            |> Array.iteri (fun index part ->
                if part <> "" then
                    currentLine.Add(style, part)

                if index < parts.Length - 1 then
                    flushLine ())

        languageParser.Parse(code, language, System.Action<string, IList<Scope>>(fun text scopes ->
            appendSegment (styleForScopes scopes) text))

        lines.Add currentLine
        lines
        |> Seq.map Seq.toList
        |> Seq.toList
        |> Some
    | _ ->
        None
