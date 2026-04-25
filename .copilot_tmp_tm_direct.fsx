#r "nuget: TextMateSharp, 2.0.3"
open System
open System.Collections.Generic
open TextMateSharp.Registry
open TextMateSharp.Grammars
let reg = Registry()
let grammar = reg.LoadGrammarFromPathSync("syntax/grammars/csharp.tmLanguage.json", 0, Dictionary<string,int>())
printfn "%A" (isNull (box grammar))
let res = grammar.TokenizeLine(LineText "public class X { int x = 1; }")
for t in res.Tokens do
  printfn "%d-%d %A" t.StartIndex t.EndIndex t.Scopes
