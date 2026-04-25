#r ""nuget: TextMateSharp, 2.0.3""
open System.IO
open System.Text
open TextMateSharp.Internal.Themes.Reader
let bytes = Encoding.UTF8.GetBytes(@"{"name":"minimal","settings":[{"settings":{"foreground":"1A1A1A"}}]}")
use ms = new MemoryStream(bytes)
use sr = new StreamReader(ms)
let theme = ThemeReader.ReadThemeSync(sr)
printfn "%A" (isNull (box theme))
