module ErrorHandling

(*
This module defines the error handling strategy for the application.
Arbitrary code inside presentation building is allowed to throww structures exceptions.
These are converted to structured `PresentationBuildError` values at the buildOnePresentation error boundary.

Every exception must be classiiable according to whether it represents an expected possible user error,
or an unexpected software error that should be investigated and fixed by the engineering team.

The intent is that exceptions thrown from deep inside the code can carry rich information about the error context, 
and can be easily converted to user-friendly error messages when they are expected to be caused by user input or content issues.

This framework can be extended by adding new exception types and the corresponding D.U. and usr error extraction cases.
*)

exception AssetGenerationFailedException of isUser: bool * path: string * msg: string
exception PptxProcessingFailedException of isUser: bool * slide: int * msg: string
exception UserAssetProblemException of isUser: bool * path: string * msg: string
exception MetaDataErrorException of msg: string
exception MarkdownParsingErrorException of isUser: bool * msg: string

type PresentationBuildError =
    | AssetGenerationFailed of isUser: bool * path: string * msg: string
    | PptxProcessingFailed of isUser: bool * slide: int * msg: string
    | MetadataError of msg: string // this is always a user reprotable error.
    | MarkdownParsingError of isUser: bool * msg: string
    | UnknownError of msg: string // this is always a software error that should be investigated and fixed by the engineering team.

/// Converts exceptions thrown during presentation building into structured `PresentationBuildError` values 
/// for easier handling outside rebuildOnePresentation error boundary.
/// The `isUser` flag indicates whether the error is should be reported to and corrected by the user.
let convertExceptionToError (ex: exn) : PresentationBuildError =
    match ex with
    | AssetGenerationFailedException (isUser, path, msg) -> AssetGenerationFailed (isUser, path, msg)
    | PptxProcessingFailedException (isUser, slide, msg) -> PptxProcessingFailed (isUser, slide, msg)
    | UserAssetProblemException (isUser, path, msg) -> AssetGenerationFailed (isUser, path, msg)
    | MetaDataErrorException msg -> MetadataError msg
    | MarkdownParsingErrorException (isUser, msg) -> MarkdownParsingError (isUser, msg)
    | _ -> UnknownError $"Unexpected error: {ex.Message}"

/// Extracts a user-friendly error message from a `PresentationBuildError` when available, 
/// Returning `None` for unknown or non-user errors.
/// The intent is that user-reportable error messages are formatted by the code that throws the exception. 
let getUserErrorMessage (error: PresentationBuildError) : string option =
    match error with
    | AssetGenerationFailed (isUser, path, msg) when isUser -> Some msg
    | PptxProcessingFailed (isUser, slide, msg) when isUser -> Some msg
    | MetadataError msg -> Some msg
    | MarkdownParsingError (isUser, msg) when isUser -> Some msg
    | UnknownError msg -> None
    | _ -> None
