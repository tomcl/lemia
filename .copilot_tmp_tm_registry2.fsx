#r "nuget: TextMateSharp, 2.0.3"
open TextMateSharp.Registry
typeof<IRegistryOptions>.GetProperties() |> Array.iter (fun p -> printfn "PROP %O" p)
typeof<IRegistryOptions>.GetMethods() |> Array.iter (fun m -> printfn "METH %O" m)
