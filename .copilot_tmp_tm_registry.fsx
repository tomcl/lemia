#r "nuget: TextMateSharp, 2.0.3"
open TextMateSharp.Registry
typeof<Registry>.GetConstructors() |> Array.iter (fun c -> printfn "%O" c)
typeof<Registry>.GetMethods() |> Array.filter (fun m -> m.DeclaringType = typeof<Registry>) |> Array.iter (fun m -> printfn "%O" m)
typeof<IRegistryOptions>.GetMembers() |> Array.iter (printfn "%O")
