#r "nuget: TextMateSharp, 2.0.3"
open TextMateSharp.Internal.Themes.Reader
typeof<ThemeReader>.GetMethods() |> Array.iter (fun m -> printfn "%O" m)
