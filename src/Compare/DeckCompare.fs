module DeckCompare

// Compares two versions of one deck, usually as lemia built it and as it is after use in
// PowerPoint, and describes the differences slide by slide. Slides are matched by PowerPoint's
// slide id and shapes by shape id, neither of which changes when they are moved or edited.

open System
open DeckContent

type LineChange =
    | Kept of string
    | Deleted of string
    | Inserted of string

type SlideChange =
    | SlideAdded of copyOf: string option
    | SlideDeleted
    | SlideMoved
    | ShapeAdded of Shape
    | ShapeDeleted of Shape
    | ShapeMoved of Shape * before: Bounds option
    | ShapeRestyled of Shape
    | TextChanged of Shape * LineChange list
    | NotesChanged of LineChange list
    /// A property of the whole slide, such as its background, and what happened to it.
    | PropertyChanged of string

type DeckChanges =
    { Deck: string list
      /// Slides with changes. Deleted slides have their old number, and come last.
      Slides: (Slide * SlideChange list) list }

    member this.IsEmpty = this.Deck.IsEmpty && this.Slides.IsEmpty

/// The longest common subsequence of two lists, as pairs of indexes.
let private commonSubsequence (before: 'a array) (after: 'a array) : (int * int) list =
    let lengths = Array2D.zeroCreate (before.Length + 1) (after.Length + 1)

    for i in before.Length - 1 .. -1 .. 0 do
        for j in after.Length - 1 .. -1 .. 0 do
            lengths.[i, j] <-
                if before.[i] = after.[j] then 1 + lengths.[i + 1, j + 1]
                else max lengths.[i + 1, j] lengths.[i, j + 1]

    let rec walk i j =
        if i = before.Length || j = after.Length then []
        elif before.[i] = after.[j] then (i, j) :: walk (i + 1) (j + 1)
        elif lengths.[i + 1, j] >= lengths.[i, j + 1] then walk (i + 1) j
        else walk i (j + 1)

    walk 0 0

let compareLines (before: string list) (after: string list) : LineChange list =
    let before, after = List.toArray before, List.toArray after

    let changesUpTo (i, j) (nextI, nextJ) =
        [ yield! before.[i .. nextI - 1] |> Array.map Deleted
          yield! after.[j .. nextJ - 1] |> Array.map Inserted ]

    let changes, rest =
        (([], (0, 0)), commonSubsequence before after)
        ||> List.fold (fun (changes, position) (i, j) ->
            changes @ changesUpTo position (i, j) @ [ Kept before.[i] ], (i + 1, j + 1))

    changes @ changesUpTo rest (before.Length, after.Length)

/// Ids whose order, relative to the other ids in both lists, has changed. As few as possible.
let private movedIds (before: string list) (after: string list) : Set<string> =
    let inBoth = Set.intersect (Set.ofList before) (Set.ofList after)
    let before = before |> List.filter inBoth.Contains |> List.toArray
    let after = after |> List.filter inBoth.Contains |> List.toArray
    let inOrder = commonSubsequence before after |> List.map (fun (i, _) -> before.[i]) |> Set.ofList
    Set.difference inBoth inOrder

let private compareShape (before: Shape) (after: Shape) : SlideChange list =
    [ if before.Bounds <> after.Bounds then ShapeMoved(after, before.Bounds)
      // PowerPoint changes other details of a shape when its text is edited, so report only the text
      if before.Text <> after.Text then TextChanged(after, compareLines before.Text after.Text)
      elif before.Look <> after.Look then ShapeRestyled after ]

let private compareShapes (before: Shape list) (after: Shape list) : SlideChange list =
    let find (shapes: Shape list) (shape: Shape) =
        shapes |> List.tryFind (fun s -> s.Id = shape.Id && s.Kind = shape.Kind)

    [ for shape in after do
          match find before shape with
          | Some old -> yield! compareShape old shape
          | None -> ShapeAdded shape
      for shape in before do
          if (find after shape).IsNone then ShapeDeleted shape
      if not (movedIds (before |> List.map _.Id) (after |> List.map _.Id)).IsEmpty then
          PropertyChanged "the order of overlapping shapes changed" ]

let private compareSlide (before: Slide) (after: Slide) : SlideChange list =
    let optional name (before: string option) (after: string option) =
        match before, after with
        | None, Some _ -> [ PropertyChanged $"{name} added" ]
        | Some _, None -> [ PropertyChanged $"{name} removed" ]
        | _ when before <> after -> [ PropertyChanged $"{name} changed" ]
        | _ -> []

    [ yield! compareShapes before.Shapes after.Shapes
      if before.Notes <> after.Notes then NotesChanged(compareLines before.Notes after.Notes)
      if before.Comments <> after.Comments then PropertyChanged "comments changed"
      if before.Hidden <> after.Hidden then PropertyChanged(if after.Hidden then "slide hidden" else "slide no longer hidden")
      if before.NoPublish <> after.NoPublish then PropertyChanged "nopublish tag changed"
      yield! optional "animation" before.Animation after.Animation
      yield! optional "transition" before.Transition after.Transition
      if before.Setting <> after.Setting then PropertyChanged "slide layout or background changed" ]

let compareDecks (before: DeckContent) (after: DeckContent) : DeckChanges =
    let find (slides: Slide list) (slide: Slide) = slides |> List.tryFind (fun s -> s.Id = slide.Id)
    let moved = movedIds (before.Slides |> List.map _.Id) (after.Slides |> List.map _.Id)

    let changesTo (slide: Slide) =
        match find before.Slides slide with
        | Some old -> [ if moved.Contains slide.Id then SlideMoved
                        yield! compareSlide old slide ]
        | None -> [ SlideAdded slide.Key ]

    let deleted = before.Slides |> List.filter (fun slide -> (find after.Slides slide).IsNone)

    { Deck =
        [ if before.SlideSize <> after.SlideSize then "slide size changed"
          if before.Design <> after.Design then "slide master or layouts changed" ]
      Slides =
        [ yield! after.Slides |> List.map (fun slide -> slide, changesTo slide) |> List.filter (snd >> List.isEmpty >> not)
          yield! deleted |> List.map (fun slide -> slide, [ SlideDeleted ]) ] }

// ------------------------------- report -------------------------------

let private emuPerCm = 360000.0

let private position (bounds: Bounds option) =
    let cm (emu: int64) = (float emu / emuPerCm).ToString("0.0", Globalization.CultureInfo.InvariantCulture)
    match bounds with
    | Some b when b.Cx = 0L && b.Cy = 0L -> $"{cm b.X},{cm b.Y} cm"
    | Some b -> $"{cm b.X},{cm b.Y} cm, size {cm b.Cx} x {cm b.Cy}"
    | None -> "its position in the layout"

let private oneLine (text: string) = text.Replace("\r", "").Replace("\n", " / ").Replace("\v", " / ")

let private shapeName (shape: Shape) =
    let kind =
        match shape.Kind with
        | Text -> "text"
        | Picture -> "picture"
        | Table -> "table"
        | Ink -> "ink"
        | Line -> "line"
        | Group -> "group"
        | Other -> "object"
    $"{kind} \"{shape.Name}\""

let private lineReport (changes: LineChange list) =
    changes
    |> List.choose (function
        | Kept _ -> None
        | Deleted text -> Some $"      - {oneLine text}"
        | Inserted text -> Some $"      + {oneLine text}")

let private changeReport (change: SlideChange) : string list =
    match change with
    | SlideAdded(Some key) -> [ $"slide added, as a copy of {key}" ]
    | SlideAdded None -> [ "slide added" ]
    | SlideDeleted -> [ "slide deleted" ]
    | SlideMoved -> [ "slide moved" ]
    | ShapeAdded shape ->
        $"added {shapeName shape} at {position shape.Bounds}"
        :: (shape.Text |> List.filter ((<>) "") |> List.map (fun text -> $"      + {oneLine text}"))
    | ShapeDeleted shape -> [ $"deleted {shapeName shape}" ]
    | ShapeMoved(shape, before) -> [ $"moved or resized {shapeName shape}, from {position before} to {position shape.Bounds}" ]
    | ShapeRestyled shape -> [ $"changed the formatting or picture of {shapeName shape}" ]
    | TextChanged(shape, lines) -> $"changed the text of {shapeName shape}" :: lineReport lines
    | NotesChanged lines -> "changed the notes" :: lineReport lines
    | PropertyChanged text -> [ text ]

let report (changes: DeckChanges) : string list =
    [ yield! changes.Deck |> List.map (fun text -> $"Whole deck: {text}")
      for slide, slideChanges in changes.Slides do
          let title = slide.Title |> Option.map oneLine |> Option.defaultValue "(untitled)"
          $"Slide {slide.Number}: {title}"
          for change in slideChanges do
              match changeReport change with
              | first :: rest ->
                  $"  {first}"
                  yield! rest
              | [] -> () ]
