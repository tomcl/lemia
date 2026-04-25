#r @"C:\Users\admin\.nuget\packages\colorcode.core\2.0.15\lib\netstandard2.0\ColorCode.Core.dll"
open System
open System.Collections.Generic
open System.Threading
open ColorCode
open ColorCode.Common
open ColorCode.Compilation
open ColorCode.Parsing
let dict = Dictionary<string, ILanguage>()
for lang in Languages.All do dict.[lang.Id.ToLowerInvariant()] <- lang
let repo = LanguageRepository(dict)
let compiler = new LanguageCompiler(Dictionary<string, CompiledLanguage>(), new ReaderWriterLockSlim())
let parser = LanguageParser(compiler, repo)
let dump langId code =
  let lang = repo.FindById(langId)
  printfn "LANG=%s CODE=%s" langId code
  parser.Parse(code, lang, Action<string, IList<Scope>>(fun text scopes -> let names = scopes |> Seq.map (fun s -> string s.Name) |> String.concat ">" in printfn "TEXT=[%s] SCOPES=[%s]" text names))
  printfn "---"
dump "cpp" "int x = 123;"
dump "cpp" "double y = 3.14;"
dump "c#" "int x = 123;"
