#r "nuget: TextMateSharp, 2.0.3"
open System
let t = typeof<TextMateSharp.Internal.Grammars.Reader.GrammarReader>
t.GetMethods() |> Array.iter (fun m -> printfn "%O" m)
t.GetConstructors() |> Array.iter (fun c -> printfn "%O" c)
