#r "nuget: TextMateSharp, 2.0.3"
let t = typeof<TextMateSharp.Internal.Types.IRawGrammar>
t.GetMethods() |> Array.iter (fun m -> printfn "%O" m)
