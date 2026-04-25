open System
open System.Collections.Generic
open System.IO
open System.Text.Json
[<CLIMutable>]
type SyntaxLanguage = { fence:string; scope:string; grammar:string; aliases:string array }
[<CLIMutable>]
type SyntaxManifest = { languages: SyntaxLanguage array; defaults: string array array; overrides: Dictionary<string, string array array> }
let text = File.ReadAllText("syntax/manifest.json")
try
    let options = JsonSerializerOptions(PropertyNameCaseInsensitive = true)
    let m = JsonSerializer.Deserialize<SyntaxManifest>(text, options)
    printfn "ok langs=%d defaults=%d overrides=%d" m.languages.Length m.defaults.Length m.overrides.Count
with ex ->
    printfn "%s" (ex.ToString())
