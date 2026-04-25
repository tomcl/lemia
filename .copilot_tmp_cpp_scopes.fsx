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
let lang = repo.FindById("cpp")
let code = "#include <string>\n#include <vector>\n\ntemplate <typename T>\nT sum_positive(const std::vector<T>& values) {\n    T total = 0;\n    for (auto value : values) {\n        if (value > 0) { total += value; }\n    }\n    return total;\n}"
let seen = HashSet<string>()
parser.Parse(code, lang, Action<string, IList<Scope>>(fun text scopes -> let names = scopes |> Seq.map (fun s -> string s.Name) |> Seq.toList in for name in names do seen.Add(name) |> ignore; printfn "TEXT=[%s] SCOPES=[%s]" (text.Replace("\n","\\n")) (String.concat ">" names)))
printfn "---SEEN---"
seen |> Seq.sort |> Seq.iter (printfn "%s")
