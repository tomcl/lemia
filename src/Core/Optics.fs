(*
    Module: Optics
    File: Optics.fs
    Description: Provides lens, prism, and optic combinators for functional data access and update in the client application.
    Author: TJWC
    Copyright: (c) 2024 Imperial College London
    Notes: Used for composable and type-safe data manipulation.
*)
module Optics

open System

//  Optics

/// Lens from 'a -> 'b.
type Lens<'a, 'b> = ('a -> 'b) * ('b -> 'a -> 'a)

/// Prism from 'a -> 'b.
type Prism<'a, 'b> = ('a -> 'b option) * ('b -> 'a -> 'a)

//  Morphisms

/// Isomorphism between 'a <> 'b.
type Isomorphism<'a, 'b> = ('a -> 'b) * ('b -> 'a)

/// Epimorphism between 'a <> 'b.
type Epimorphism<'a, 'b> = ('a -> 'b option) * ('b -> 'a)


/// Functions for composing lenses and prisms with other optics, which
/// returns a new lens or prism based on the optic composed. Open `Optics.Operators`
/// to use the infix operator forms of these compositions, which is significantly
/// less verbose.

module Compose =

    /// Static overloads of the composition function for lenses (>->).
    /// These functions do not generally need to be called directly, but will
    /// be used when calling Compose.optic.
    type Lens =
        | Lens

        static member (>->)(Lens, (g2, s2): Lens<'b, 'c>) =
            fun ((g1, s1): Lens<'a, 'b>) -> (fun a -> g2 (g1 a)), (fun c a -> s1 (s2 c (g1 a)) a): Lens<'a, 'c>

        static member (>->)(Lens, (g2, s2): Prism<'b, 'c>) =
            fun ((g1, s1): Lens<'a, 'b>) -> (fun a -> g2 (g1 a)), (fun c a -> s1 (s2 c (g1 a)) a): Prism<'a, 'c>

        static member (>->)(Lens, (f, t): Isomorphism<'b, 'c>) =
            fun ((g, s): Lens<'a, 'b>) -> (fun a -> f (g a)), (fun c a -> s (t c) a): Lens<'a, 'c>

        static member (>->)(Lens, (f, t): Epimorphism<'b, 'c>) =
            fun ((g, s): Lens<'a, 'b>) -> (fun a -> f (g a)), (fun c a -> s (t c) a): Prism<'a, 'c>

    /// Compose a lens with an optic or morphism.
    let inline lens l o = (Lens >-> o) l

    /// Static overloads of the composition function for prisms (>?>).
    /// These functions do not generally need to be called directly, but will
    /// be used when calling Compose.optic.
    type Prism =
        | Prism

        static member (>?>)(Prism, (g2, s2): Lens<'b, 'c>) =
            fun ((g1, s1): Prism<'a, 'b>) ->
                (fun a -> Option.map g2 (g1 a)),
                (fun c a ->
                    Option.map (s2 c) (g1 a)
                    |> function
                        | Some b -> s1 b a
                        | _ -> a)
                : Prism<'a, 'c>

        static member (>?>)(Prism, (g2, s2): Prism<'b, 'c>) =
            fun ((g1, s1): Prism<'a, 'b>) ->
                (fun a -> Option.bind g2 (g1 a)),
                (fun c a ->
                    Option.map (s2 c) (g1 a)
                    |> function
                        | Some b -> s1 b a
                        | _ -> a)
                : Prism<'a, 'c>

        static member (>?>)(Prism, (f, t): Isomorphism<'b, 'c>) =
            fun ((g, s): Prism<'a, 'b>) -> (fun a -> Option.map f (g a)), (fun c a -> s (t c) a): Prism<'a, 'c>

        static member (>?>)(Prism, (f, t): Epimorphism<'b, 'c>) =
            fun ((g, s): Prism<'a, 'b>) -> (fun a -> Option.bind f (g a)), (fun c a -> s (t c) a): Prism<'a, 'c>

    /// Compose a prism with an optic or morphism.
    let inline prism p o = (Prism >?> o) p


/// Functions for using optics to operate on data structures, using the basic optic
/// operations of get, set and map. The functions are overloaded to take either lenses or
/// prisms, with the return type being inferred.
module Optic =

    /// Static overloads of the optic get function (^.). These functions do not generally
    /// need to be called directly, but will be used when calling Optic.get.
    type Get =
        | Get

        static member (^.)(Get, (g, _): Lens<'a, 'b>) = fun (a: 'a) -> g a: 'b

        static member (^.)(Get, (g, _): Prism<'a, 'b>) = fun (a: 'a) -> g a: 'b option

    /// Get a value using an optic.
    let inline get optic target = (Get ^. optic) target

    /// Static overloads of the optic set function (^=). These functions do
    /// not generally need to be called directly, but will be used when calling
    /// Optic.set.
    type Set =
        | Set

        static member (^=)(Set, (_, s): Lens<'a, 'b>) = fun (b: 'b) -> s b: 'a -> 'a

        static member (^=)(Set, (_, s): Prism<'a, 'b>) = fun (b: 'b) -> s b: 'a -> 'a

    /// Set a value using an optic.
    let inline set optic value = (Set ^= optic) value

    /// Static overloads of the optic map function (%=). These functions do not generally
    /// need to be called directly, but will be used when calling Optic.map.
    type Map =
        | Map

        static member (^%)(Map, (g, s): Lens<'a, 'b>) =
            fun (f: 'b -> 'b) -> (fun a -> s (f (g a)) a): 'a -> 'a

        static member (^%)(Map, (g, s): Prism<'a, 'b>) =
            fun (f: 'b -> 'b) ->
                (fun a ->
                    Option.map f (g a)
                    |> function
                        | Some b -> s b a
                        | _ -> a)
                : 'a -> 'a

    /// Modify a value using an optic.
    let inline map optic f = (Map ^% optic) f


/// Functions for creating or using lenses.

module Lens =

    /// Converts an isomorphism into a lens.
    let ofIsomorphism ((f, t): Isomorphism<'a, 'b>) : Lens<'a, 'b> = f, (fun b _ -> t b)

    let inline create (fGet: 'a -> 'b) (fPut: 'b -> 'a -> 'a) : Lens<'a, 'b> = fGet, fPut


/// Functions for creating or using prisms.
module Prism =

    /// Converts an epimorphism into a prism.
    let ofEpimorphism ((f, t): Epimorphism<'a, 'b>) : Prism<'a, 'b> = f, (fun b _ -> t b)

    let inline create (fGet: 'a -> 'b option) (fPut: 'b -> 'a -> 'a) : Prism<'a, 'b> = fGet, fPut

    let nonePrism: Prism<'a, 'b> = (fun _ -> None), (fun _ a -> a)

    let lensOf (defaultValue: 'b) (prism: Prism<'a, 'b>) : Lens<'a, 'b> =
        let (getP, setP) = prism

        let getL a =
            getP a |> Option.defaultValue defaultValue

        let setL b a = setP b a
        (getL, setL)


    let forceLensOf (errorMessage: string) (prism: Prism<'a, 'b>) : Lens<'a, 'b> =
        let (getP, setP) = prism

        let getL a =
            getP a |> Option.defaultWith (fun () -> failwith errorMessage)

        let setL b a = setP b a
        (getL, setL)

/// Various optics implemented for common types such as tuples,
/// lists and maps, along with an identity lens.
[<AutoOpen>]
module Optics =

    // Lens for the identity function (does not change the focus of operation).
    let id_: Lens<'a, 'a> = (fun x -> x), (fun x _ -> x)

    /// Isomorphism between a boxed and unboxed type.
    let box_<'a> : Isomorphism<obj, 'a> = unbox<'a>, box

    /// Lens to the first item of a tuple.
    let fst_: Lens<('a * 'b), 'a> = fst, (fun a t -> a, snd t)

    /// Lens to the second item of a tuple.
    let snd_: Lens<('a * 'b), 'b> = snd, (fun b t -> fst t, b)

    let invert_ (iso: Isomorphism<'a, 'b>) : Isomorphism<'b, 'a> = snd iso, fst iso

    module Array =

        /// Isomorphism to an list.
        let list_: Isomorphism<'v[], 'v list> = Array.toList, Array.ofList

        /// Prism to a value in a list that matches a predicate.
        let find_ (predicate: 'v -> bool) : Prism<'v array, 'v> =
            (function
            | a when Array.exists predicate a -> Some(Array.find predicate a)
            | _ -> None),
            (fun v a ->
                if Array.exists predicate a then
                    Array.map (fun x -> if predicate x then v else x) a
                else
                    // If no match, return the original list
                    a)

        /// Lens to a value in a array that matches a predicate.
        /// On set, if no match is found, the value is added to the array.
        /// On get, if no match is found, a default value is returned
        let findAddWithDefault_ (def: 'v) (predicate: 'v -> bool) : Lens<'v array, 'v> =
            (function
            | a when Array.exists predicate a -> (Array.find predicate a)
            | _ -> def),
            (fun v a ->
                if Array.exists predicate a then
                    Array.map (fun x -> if predicate x then v else x) a
                else
                    // If no match, return the original array with v added
                    Array.append [| v |] a)

        /// Prism to a value in a list that matches a predicate.
        /// On set, if no match is found, the value is added to the list.
        let findAdd_ (predicate: 'v -> bool) : Prism<'v array, 'v> =
            (function
            | a when Array.exists predicate a -> Some(Array.find predicate a)
            | _ -> None),
            (fun v a ->
                if Array.exists predicate a then
                    Array.map (fun x -> if predicate x then v else x) a
                else
                    // If no match, return the original list with v added
                    Array.append [| v |] a)

    module Choice =

        /// Prism to Choice1Of2.
        let choice1Of2_: Prism<Choice<_, _>, _> =
            (fun x ->
                match x with
                | Choice1Of2 v -> Some v
                | _ -> None),
            (fun v x ->
                match x with
                | Choice1Of2 _ -> Choice1Of2 v
                | _ -> x)

        /// Prism to Choice2Of2.
        let choice2Of2_: Prism<Choice<_, _>, _> =
            (fun x ->
                match x with
                | Choice2Of2 v -> Some v
                | _ -> None),
            (fun v x ->
                match x with
                | Choice2Of2 _ -> Choice2Of2 v
                | _ -> x)

    module Result =

        /// Prism to Ok.
        let ok_: Prism<Result<_, _>, _> =
            (fun x ->
                match x with
                | Ok v -> Some v
                | _ -> None),
            (fun v x ->
                match x with
                | Ok _ -> Ok v
                | _ -> x)

        /// Prism to Error.
        let error_: Prism<Result<_, _>, _> =
            (fun x ->
                match x with
                | Error v -> Some v
                | _ -> None),
            (fun v x ->
                match x with
                | Error _ -> Error v
                | _ -> x)

    module List =

        /// Prism to the head of a list.
        let head_: Prism<'v list, 'v> =
            (function
            | h :: _ -> Some h
            | _ -> None),
            (fun v ->
                function
                | _ :: t -> v :: t
                | l -> l)

        /// Prism to an indexed position in a list.
        let pos_ (i: int) : Prism<'v list, 'v> =
#if NET35
            (function
            | l when List.length l > i -> Some(List.nth l i)
#else
            (function
            | l when List.length l > i -> Some(List.item i l)
#endif
            | _ -> None),
            (fun v l -> List.mapi (fun i' x -> if i = i' then v else x) l)

        /// Prism to a value in a list that matches a predicate.
        let find_ (predicate: 'v -> bool) : Prism<'v list, 'v> =
            (function
            | l when List.exists predicate l -> Some(List.find predicate l)
            | _ -> None),
            (fun v l ->
                if List.exists predicate l then
                    List.map (fun x -> if predicate x then v else x) l
                else
                    // If no match, return the original list
                    l)

        /// Prism to a value in a list that matches a predicate.
        /// On set, if no match is found, the value is added to the list.
        let findAdd_ (predicate: 'v -> bool) : Prism<'v list, 'v> =
            (function
            | l when List.exists predicate l -> Some(List.find predicate l)
            | _ -> None),
            (fun v l ->
                if List.exists predicate l then
                    List.map (fun x -> if predicate x then v else x) l
                else
                    // If no match, return the original list with v added
                    v :: l)

        /// Lens to a value in a list that matches a predicate.
        /// On set, if no match is found, the value is added to the list.
        /// On get, if no match is found, a default value is returned
        let findAddWithDefault_ (def: 'v) (predicate: 'v -> bool) : Lens<'v list, 'v> =
            (function
            | l when List.exists predicate l -> (List.find predicate l)
            | _ -> def),
            (fun v l ->
                if List.exists predicate l then
                    List.map (fun x -> if predicate x then v else x) l
                else
                    // If no match, return the original list with v added
                    v :: l)

        /// Prism to the tail of a list.
        let tail_: Prism<'v list, 'v list> =
            (function
            | _ :: t -> Some t
            | _ -> None),
            (fun t ->
                function
                | h :: _ -> h :: t
                | [] -> [])

        /// Isomorphism to an array.
        let array_: Isomorphism<'v list, 'v[]> = List.toArray, List.ofArray

        /// Lens to map a list and a specific value to a bool
        /// bool = List.contains el l
        let contains_ (el: 'v) : Lens<'v list, bool> =
            (fun l -> List.contains el l),
            (fun b l ->
                if b then
                    if List.contains el l then l else el :: l
                else
                    List.filter ((<>) el) l)

    module Map =

        /// Prism to a value associated with a key in a map.
        let inline key_ (k: 'k) : Prism<Map<'k, 'v>, 'v> =
            Map.tryFind k, (fun v x -> if Map.containsKey k x then Map.add k v x else x)

        /// Lens to a value option associated with a key in a map.
        let inline value_ (k: 'k) : Lens<Map<'k, 'v>, 'v option> =
            Map.tryFind k,
            (fun v x ->
                match v with
                | Some v -> Map.add k v x
                | _ -> Map.remove k x)

        /// Unsafe lens to a value associated with a key in a map.
        /// Use only when maps are known to be complete
        let inline valueForce_ (getFailErrorMessage: string) (k: 'k) : Lens<Map<'k, 'v>, 'v> =
            ((Map.tryFind k)
             >> function
                 | Some v -> v
                 | None -> failwithf "%s" getFailErrorMessage),
            (fun v x -> Map.add k v x)

        /// Safe lens to a value associated with a key in a map.
        /// If the key does not exist defaultVal is returned
        let inline valueWithDefault_ (defaultVal: 'v) (k: 'k) : Lens<Map<'k, 'v>, 'v> =
            ((Map.tryFind k)
             >> function
                 | Some v -> v
                 | None -> defaultVal),
            (fun v x -> Map.add k v x)

        /// Weak Isomorphism to an array of key-value pairs.
        let array_: Isomorphism<Map<'k, 'v>, ('k * 'v)[]> = Map.toArray, Map.ofArray

        /// Weak Isomorphism to a list of key-value pairs.
        let list_: Isomorphism<Map<'k, 'v>, ('k * 'v) list> = Map.toList, Map.ofList

    module Option =
        /// Prism to the value in an Option.
        let value_: Prism<'v option, 'v> =
            id,
            (fun v ->
                function
                | Some _ -> Some v
                | None -> None)

        /// unsafe Lens to the value of an option
        let valueForce_<'v> : Lens<'v option, 'v> =
            Option.defaultWith (fun () -> failwithf "Error - incorrect use of Option.defaultWith Lens on 'None' data"),
            (fun v o -> Some v)

        /// Lens to the value in an Option. using a default value if the option is None.
        let withDefault_ (d: 'v) : Lens<'v option, 'v> =
            Option.defaultValue d, (fun v' v -> Some v')


/// Optional custom operators for working with optics. Provides more concise
/// syntactic options for working with the functions in the `Compose` and
/// `Optic` modules.
module Operators =

    /// Compose a lens with an optic or morphism.
    let inline (>->) l o = Compose.lens l o

    /// Compose a prism with an optic or morphism.
    let inline (>?>) p o = Compose.prism p o

    /// Get a value using an optic.
    let inline (^.) target optic = Optic.get optic target

    /// Set a value using an optic.
    let inline (^=) value optic = Optic.set optic value

    /// Modify a value using an optic.
    let inline (^%) f optic = Optic.map optic f