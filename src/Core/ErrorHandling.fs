module ErrorHandling

(*
This module defines the error handling strategy for the application.
Arbitrary code inside presentation building is allowed to throww structures exceptions.
These are converted to structured `PresentationBuildError` values at the buildOnePresentation error boundary.

Every exception must be classifiable according to whether it represents an expected possible user error,
or an unexpected software error that should be investigated and fixed by the engineering team.

The intent is that exceptions thrown from deep inside the code can carry rich information about the error context, 
and can be easily converted to user-friendly error messages when they are expected to be caused by user input or content issues.

This framework can be extended by adding new exception types and the corresponding D.U. and user error extraction cases.
For simple cases where no additiona data need be returned, the `StandardError` case can be used with a new `StandardErrorType` 
value to classify the error and provide a user message.
*)



type StandardErrorType =
    | MarkdownParsingError
    | MissingAssetError
    | OutputFileLocked
    | ExternalToolError
    | ImageProcessingError
    | SvgProcessingError
    | PptxFileError
    | DeckQualityError

type StandardErrorWrapper = {
    ErrorName: StandardErrorType
    UserMessage: string option
    SystemMessage: string
}


type PresentationBuildError =
    | AssetGenerationFailed of userMsg: string option * path: string * msg: string
    | PptxProcessingFailed of userMsg: string option * slide: int * msg: string
    | MetadataError of userMsg: string * msg: string // this is always a user reprotable error.
    | StandardError of StandardErrorWrapper
    | UnknownError of msg: string // this is always a software error that should be investigated and fixed by the engineering team.

exception PresentationBuilderException of PresentationBuildError

let raisePresentationBuildError (error: PresentationBuildError) : 'a =
    raise (PresentationBuilderException error)

let raiseUnknownError fmt =
    Printf.ksprintf (fun msg -> raisePresentationBuildError (UnknownError msg)) fmt

let raiseStandardError (errorName: StandardErrorType) (userMessage: string option) fmt =
    Printf.ksprintf (fun msg ->
        raisePresentationBuildError
            (StandardError
                { ErrorName = errorName
                  UserMessage = userMessage
                  SystemMessage = msg })) fmt

let raiseMetadataError (userMessage: string) fmt =
    Printf.ksprintf (fun msg -> raisePresentationBuildError (MetadataError (userMessage, msg))) fmt

let raiseAssetGenerationError (userMessage: string option) (path: string) fmt =
    Printf.ksprintf (fun msg -> raisePresentationBuildError (AssetGenerationFailed (userMessage, path, msg))) fmt

let raisePptxProcessingError (userMessage: string option) (slide: int) fmt =
    Printf.ksprintf (fun msg -> raisePresentationBuildError (PptxProcessingFailed (userMessage, slide, msg))) fmt


/// Extracts a user-friendly error message from a `PresentationBuildError` when available, 
/// Returning `None` for unknown or non-user errors.
/// The intent is that user-reportable error messages are formatted by the code that throws the exception. 
let getUserErrorMessage (error: PresentationBuildError) : string option =
    match error with
    | AssetGenerationFailed (Some userMsg, _, _) -> Some userMsg
    | PptxProcessingFailed (Some userMsg, _, _) -> Some userMsg
    | MetadataError (userMsg, _) -> Some userMsg
    | StandardError { UserMessage = Some userMsg } -> Some userMsg
    | UnknownError _ -> None
    | _ -> None

let getSystemErrorMessage (error: PresentationBuildError) : string =
    match error with
    | AssetGenerationFailed (_, path, msg) -> $"Asset generation failed for {path}: {msg}"
    | PptxProcessingFailed (_, slide, msg) -> $"PPTX processing failed for slide {slide}: {msg}"
    | MetadataError (_, msg) -> $"Metadata error: {msg}"
    | StandardError {ErrorName=name; SystemMessage=msg} -> $"Error type {name}: {msg}"
    | UnknownError msg -> $"Unknown error: {msg}"
