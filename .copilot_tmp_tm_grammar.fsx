#r "nuget: TextMateSharp, 2.0.3"
open TextMateSharp.Grammars
typeof<IGrammar>.GetMethods() |> Array.iter (fun m -> printfn "%O" m)
typeof<IToken>.GetProperties() |> Array.iter (fun p -> printfn "TOKEN %O" p)
typeof<ITokenizeLineResult>.GetProperties() |> Array.iter (fun p -> printfn "RES %O" p)
