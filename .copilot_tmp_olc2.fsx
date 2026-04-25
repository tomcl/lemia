#r "nuget: TextMateSharp, 2.0.3"
#load "src/quality/FSharpColorStyle.fs"
#load "src/quality/OtherLanguageClassify.fs"
open OtherLanguageClassify
let dump lang code =
  printfn "LANG=%s" lang
  match tryHighlight lang code with
  | None -> printfn "NONE"
  | Some lines ->
      for line in lines do
          printfn "%A" line
      printfn "---"
dump "csharp" "public class X { int x = 1; }"
dump "python" "def f(x):\n    return x + 1"
