#r "nuget: TextMateSharp, 2.0.3"
open System
open TextMateSharp.Registry
let asm = typeof<Registry>.Assembly
asm.GetTypes() |> Array.map (fun t -> t.FullName) |> Array.filter (fun n -> not (isNull n) && (n.Contains("Registry") || n.Contains("Grammar") || n.Contains("Token") || n.Contains("Theme") || n.Contains("Scope"))) |> Array.sort |> Array.iter (printfn "%s")
