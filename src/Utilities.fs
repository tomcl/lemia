module Utilities

/// split a list into chunks at a delimiter, returning the delimiter as the first element of every chunk except possibly the first one. 
/// empty lists in the output are not allowed.
/// For example, SplitBefore (fun x -> x = ',') "a,b,c" would return ["a"; ","; "b"; ","; "c"].
let splitBeforeBy (isDelimiter: 'a -> bool) (input: 'a list) : 'a list list  =
    let rec loop (currentChunk: 'a list) (remaining: 'a list) : 'a list list =
        match remaining with
        | [] ->
            if List.isEmpty currentChunk then [] else [List.rev currentChunk]
        | x :: xs ->
            if isDelimiter x then
                let newChunk = [x]
                let restChunks = loop newChunk xs
                if List.isEmpty currentChunk then restChunks else (List.rev currentChunk) :: restChunks
            else
                loop (x :: currentChunk) xs
    loop [] input
    

