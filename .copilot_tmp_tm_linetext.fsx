#r "nuget: TextMateSharp, 2.0.3"
open System
open TextMateSharp.Grammars
typeof<LineText>.GetConstructors() |> Array.iter (fun c -> printfn "%O" c)
typeof<IStateStack>.FullName |> printfn "%s"
