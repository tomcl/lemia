#r "nuget: TextMateSharp, 2.0.3"
open System
let t = typeof<TextMateSharp.Internal.Types.IRawGrammar>
t.GetProperties() |> Array.iter (fun p -> printfn "%s : %s" p.Name p.PropertyType.FullName)
