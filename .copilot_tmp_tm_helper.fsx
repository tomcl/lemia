#r "nuget: TextMateSharp, 2.0.3"
open System
open TextMateSharp.Grammars
open TextMateSharp.Registry
typeof<GrammarHelper>.GetMethods() |> Array.iter (fun m -> printfn "%O" m)
printfn "---DefaultLocator---"
typeof<DefaultLocator>.GetConstructors() |> Array.iter (fun c -> printfn "%O" c)
typeof<DefaultLocator>.GetMethods() |> Array.iter (fun m -> if m.DeclaringType = typeof<DefaultLocator> then printfn "%O" m)
