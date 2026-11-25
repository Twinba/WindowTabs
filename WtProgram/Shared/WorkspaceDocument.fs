namespace Bemo
open System
open System.Collections.Generic
open System.IO
open System.Text.RegularExpressions
open Bemo.Json

/// The raw tree owns unknown fields; typed projections never replace it during migration.
module WorkspaceDocument =
    let version = 4
    let clone (value:JObject) = value.DeepClone() :?> JObject
    let text (obj:JObject) key fallback =
        match obj.[key] with
        | null -> fallback
        | value when value.Type=JTokenType.String -> value.Value<string>()
        | _ -> raise(InvalidDataException("Invalid text: "+key))
    let objects (obj:JObject) key =
        match obj.[key] with
        | null -> []
        | :? JArray as array -> array |> Seq.map(function :? JObject as item -> item | _ -> raise(InvalidDataException("Expected object in "+key))) |> List.ofSeq
        | _ -> raise(InvalidDataException("Expected array: "+key))
    let schema (root:JObject) =
        match root.["workspaceSchemaVersion"] with
        | null -> 1
        | token when token.Type=JTokenType.Integer -> token.Value<int>()
        | _ -> raise(InvalidDataException("Invalid workspaceSchemaVersion"))
    let id (obj:JObject) key =
        let value = text obj key ""
        match Guid.TryParse value with
        | true,guid when guid<>Guid.Empty -> guid
        | _ -> raise(InvalidDataException("Invalid or missing "+key))
    let fingerprint (root:JObject) =
        let token = root.["workspaces"]
        string(schema root)+":"+(if isNull token then "missing" else token.ToString(Formatting.None))
    let same (left:JToken) (right:JToken) =
        if isNull left || isNull right then isNull left && isNull right
        else left.ToString(Formatting.None)=right.ToString(Formatting.None)

    let private number (obj:JObject) key fallback =
        match obj.[key] with
        | null -> fallback
        | value when value.Type=JTokenType.Integer -> value.Value<int>()
        | _ -> raise(InvalidDataException("Invalid number: "+key))
    let private flag (obj:JObject) key =
        match obj.[key] with null -> () | value when value.Type=JTokenType.Boolean -> () | _ -> raise(InvalidDataException("Invalid flag: "+key))
    let private rectangle (obj:JObject) =
        for key in ["x";"y"] do number obj key 0 |> ignore
        for key in ["width";"height"] do
            let value = number obj key 0
            if value<=0 || value>100000 then raise(InvalidDataException("Invalid rectangle: "+key))

    let private validateLayout (group:JObject) =
        match group.["tabLayout"] with
        | null -> ()
        | :? JObject as layout ->
            for key in ["iconsOnly";"transparentMode";"keepWindowSizes";"independentWindows"] do flag layout key
            for key in ["normalAlignment";"insideAlignment"] do
                if not(List.contains (text layout key "Center") ["Left";"Center";"Right"]) then raise(InvalidDataException("Invalid alignment"))
            if not(List.contains (text layout "position" "Horizontal") ["Horizontal";"Bottom";"Left";"Right"]) then raise(InvalidDataException("Invalid tab position"))
            number layout "columnWidth" 200 |> ignore
            match layout.["rowPosition"] with
            | null -> ()
            | value when value.Type=JTokenType.Float || value.Type=JTokenType.Integer ->
                let number = value.Value<float>()
                if Double.IsNaN number || number<0.0 || number>1.0 then raise(InvalidDataException("Invalid rowPosition"))
            | _ -> raise(InvalidDataException("Invalid rowPosition"))
        | _ -> raise(InvalidDataException("Invalid tabLayout"))

    /// Overlay changed known values only. Absent defaults and unknown descendants stay raw.
    let rec patch (raw:JObject) (baseline:JObject) (current:JObject) =
        let result = clone raw
        for property in current.Properties() do
            let before = baseline.[property.Name]
            if not(same before property.Value) then
                result.[property.Name] <-
                    match raw.[property.Name],before,property.Value with
                    | (:? JObject as original),(:? JObject as old),(:? JObject as next) -> patch original old next :> JToken
                    | (:? JArray as original),(:? JArray as old),(:? JArray as next) ->
                        let identity (item:JObject) =
                            ["slotId";"groupId";"workspaceId"] |> List.tryPick(fun key ->
                                match item.[key] with null -> None | token -> Some(key,token.Value<string>()))
                        let find key value (items:JArray) = items |> Seq.tryPick(function
                            | :? JObject as obj when text obj key ""=value -> Some obj
                            | _ -> None)
                        JArray(next |> Seq.map(fun item ->
                            match item with
                            | :? JObject as obj ->
                                match identity obj with
                                | Some(key,value) ->
                                    match find key value original,find key value old with
                                    | Some raw,Some baseline -> patch raw baseline obj :> obj
                                    | _ -> obj.DeepClone() :> obj
                                | _ -> obj.DeepClone() :> obj
                            | _ -> item.DeepClone() :> obj)) :> JToken
                    | _ -> property.Value.DeepClone()
        for property in baseline.Properties() do
            if isNull current.[property.Name] then result.Remove(property.Name) |> ignore
        result

    let prepare (newId:unit -> Guid) (root:JObject) =
        let sourceVersion = schema root
        if sourceVersion<1 || sourceVersion>version then raise(InvalidDataException("Unsupported workspace schema"))
        let result = clone root
        let workspaces = objects result "workspaces"
        let workspaceIds,groupIds,slotIds = HashSet<Guid>(),HashSet<Guid>(),HashSet<Guid>()
        let reserve (seen:HashSet<Guid>) key (obj:JObject) =
            if not(isNull obj.[key]) then
                let value = id obj key
                if not(seen.Add value) then raise(InvalidDataException("Duplicate "+key+": "+string value))
            elif sourceVersion=version then raise(InvalidDataException("Missing "+key))
        // Reserve the whole input before allocating, so a late existing identity cannot collide.
        for workspace in workspaces do
            reserve workspaceIds "workspaceId" workspace
            for group in objects workspace "groups" do
                reserve groupIds "groupId" group
                for slot in objects group "windows" do reserve slotIds "slotId" slot
        let assign (seen:HashSet<Guid>) key (obj:JObject) =
            let value =
                if not(isNull obj.[key]) then id obj key
                else
                    let mutable next,attempts = Guid.Empty,0
                    while next=Guid.Empty && attempts<32 do
                        attempts <- attempts+1
                        let candidate = newId()
                        if candidate<>Guid.Empty && seen.Add candidate then next <- candidate
                    if next=Guid.Empty then raise(InvalidDataException("Unable to allocate "+key))
                    next
            obj.[key] <- JValue(value.ToString("D"))
        for workspace in workspaces do
            assign workspaceIds "workspaceId" workspace
            text workspace "name" "Workspace" |> ignore
            for group in objects workspace "groups" do
                assign groupIds "groupId" group
                text group "name" "Group" |> ignore
                validateLayout group
                let slots = objects group "windows"
                for slot in slots do
                    assign slotIds "slotId" slot
                    let title = text slot "title" null
                    text slot "name" "Window" |> ignore
                    text slot "processPath" "" |> ignore
                    number slot "zorder" 0 |> ignore
                    if isNull title || title.Length>4096 then raise(InvalidDataException("Invalid window title"))
                    let kind = match slot.["matchType"] with null -> 0 | value when value.Type=JTokenType.Integer -> value.Value<int>() | _ -> -1
                    if kind<0 || kind>4 then raise(InvalidDataException("Invalid matchType"))
                    if kind=4 then Regex(title,RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds 100.0) |> ignore
                if not slots.IsEmpty then
                    match group.["placement"] with
                    | :? JObject as placement ->
                        let frame = match placement.["rcNormalPosition"] with :? JObject as frame -> frame | _ -> placement
                        rectangle frame
                        number placement "showCmd" 1 |> ignore
                        for key in ["ptMinPosition";"ptMaxPosition"] do
                            match placement.[key] with
                            | null -> ()
                            | :? JObject as point -> number point "x" -1 |> ignore; number point "y" -1 |> ignore
                            | _ -> raise(InvalidDataException("Invalid placement point"))
                    | _ -> raise(InvalidDataException("Missing placement"))
                match group.["split"] with
                | null -> ()
                | :? JObject as split ->
                    flag split "parked"
                    match split.["frame"] with :? JObject as frame -> rectangle frame | _ -> raise(InvalidDataException("Missing split frame"))
                    let panes = objects split "panes"
                    if panes.Length<2 then raise(InvalidDataException("Split needs two panes"))
                    let used = HashSet<int>()
                    for pane in panes do
                        flag pane "focused"
                        match pane.["levels"] with
                        | :? JArray as levels ->
                            for level in levels do
                                if level.Type<>JTokenType.String || not(List.contains (level.Value<string>()) ["L";"R";"T";"B"]) then raise(InvalidDataException("Invalid split level"))
                        | _ -> raise(InvalidDataException("Missing split levels"))
                        match pane.["ratios"] with
                        | null -> ()
                        | :? JArray as ratios ->
                            for ratio in ratios do
                                if ratio.Type<>JTokenType.Float && ratio.Type<>JTokenType.Integer then raise(InvalidDataException("Invalid split ratio"))
                                if Double.IsNaN(ratio.Value<float>()) || Double.IsInfinity(ratio.Value<float>()) then raise(InvalidDataException("Invalid split ratio"))
                        | _ -> raise(InvalidDataException("Invalid split ratios"))
                        let index = match pane.["window"] with token when not(isNull token) && token.Type=JTokenType.Integer -> token.Value<int>() | _ -> -1
                        if index<0 || index>=slots.Length || not(used.Add index) then raise(InvalidDataException("Invalid split window index"))
                        let target = id slots.[index] "slotId"
                        if sourceVersion=version && (isNull pane.["slotId"] || id pane "slotId"<>target) then
                            raise(InvalidDataException("Split slotId and window disagree"))
                        if sourceVersion<version && not(isNull pane.["slotId"]) && id pane "slotId"<>target then
                            raise(InvalidDataException("Conflicting split slotId"))
                        pane.["slotId"] <- JValue(target.ToString("D"))
                | _ -> raise(InvalidDataException("Invalid split"))
        result.["workspaceSchemaVersion"] <- JValue(version)
        result

    let parse text = JObject.ParseStrict text

    /// Validate before the settings import replaces any current data; keep legacy bytes as read.
    let validateImport text =
        let root = parse text
        prepare Guid.NewGuid root |> ignore
        root

    /// A copy is a new tree, including pane references; importing collisions is never implicit.
    let copy (workspace:JObject) =
        let result = clone workspace
        result.Remove("workspaceId") |> ignore
        for group in objects result "groups" do
            group.Remove("groupId") |> ignore
            for slot in objects group "windows" do slot.Remove("slotId") |> ignore
            match group.["split"] with
            | :? JObject as split -> for pane in objects split "panes" do pane.Remove("slotId") |> ignore
            | _ -> ()
        let root = JObject(JProperty("workspaceSchemaVersion",3),JProperty("workspaces",JArray(result)))
        (objects (prepare Guid.NewGuid root) "workspaces").Head
