#r "nuget: TextMateSharp, 2.0.3"
#load "src/quality/FSharpColorStyle.fs"
#load "src/quality/OtherLanguageClassify.fs"
open OtherLanguageClassify
printfn "%A" (tryGetHandledLanguage "csharp")
printfn "%A" (handledLanguages())
