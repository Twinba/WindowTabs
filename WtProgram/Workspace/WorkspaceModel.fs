namespace Bemo
open System
open System.Collections.Generic
open System.Drawing
open System.IO
open System.Text.RegularExpressions
open System.Windows.Forms
open Bemo.Win32.Forms
open Bemo.Json

/// One field of an edit dialog; the settings UI builds the controls.
type EditField =
    | TextField of caption:string * editor:IPropEditor
    | ChoiceField of caption:string * choices:string[] * selected:int ref

type IEditInfo =
    abstract member title : string
    abstract member fields : EditField list
    abstract member ok : unit -> unit

[<AllowNullLiteral>]
type IWorkspaceNode =
    inherit INode
    abstract member beginEdit : unit -> IEditInfo
    abstract member remove : unit -> unit
    abstract member removed: IEvent<unit>

type WorkspaceWindowTitleMatchType =
    | ExactMatch = 0
    | StartsWith = 1
    | EndsWith = 2
    | Contains = 3
    | RegEx = 4

/// One persisted group in the saved-workspace editor. Slot identities, rather than live HWNDs,
/// make the edit valid while every window is closed too.
type WorkspaceGroupEdit = { groupId:GroupId option; name:string; slots:SlotId list }

module MatchTypeText =
    let label (value:WorkspaceWindowTitleMatchType) =
        match value with
        | WorkspaceWindowTitleMatchType.ExactMatch -> tr Strings.Workspaces.exactMatch
        | WorkspaceWindowTitleMatchType.StartsWith -> tr Strings.Workspaces.startsWith
        | WorkspaceWindowTitleMatchType.EndsWith -> tr Strings.Workspaces.endsWith
        | WorkspaceWindowTitleMatchType.Contains -> tr Strings.Workspaces.contains
        | WorkspaceWindowTitleMatchType.RegEx -> tr Strings.Workspaces.regularExpression
        | other -> string other

type WorkspaceWindow() as this = 
    inherit Dynamic()
    let removedEvent = Event<_>()
    let data = ModelObject()
    let mutable savedProcessPath = ""
    let mutable original : (JObject * JObject) option = None
    member val slotId : SlotId option = None with get,set
    member val launchTarget : WorkspaceLaunchTarget option = None with get,set
    member val capturedHwnd = IntPtr.Zero with get,set
    member private _.keepRaw(raw,baseline) = original <- Some(WorkspaceDocument.clone raw,baseline)
    member this.ensureIdentity() = if this.slotId.IsNone then this.slotId <- Some(SlotId(Guid.NewGuid()))

    member this.name 
        with get() = data.get("name").cast<string>()
        and set(value) = data.set("name", value)

    member _.processPath with get() = savedProcessPath and set(value) = savedProcessPath <- value

    member this.title 
        with get() = data.get("title").cast<string>()
        and set(value) = data.set("title", value)

    member this.matchType 
        with get() = data.get("matchType").cast<WorkspaceWindowTitleMatchType>()
        and set(value) = data.set("matchType", value)

    member this.zorder 
        with get() = data.get("zorder").cast<int>()
        and set(value) = data.set("zorder", value)

    member this.children = List2<Dynamic>()
    interface IWorkspaceNode with
        member x.showSettings = true
        member x.remove() =
            removedEvent.Trigger()
        member x.removed = removedEvent.Publish
        member x.beginEdit() =
            let nameEditor = TextEditor() :> IPropEditor
            nameEditor.value <- this.name
            let titleEditor = TextEditor() :> IPropEditor
            titleEditor.value <- this.title
            let targetEditor = TextEditor() :> IPropEditor
            targetEditor.value <- (match this.serialize().["launchTarget"] with null -> "" | value -> value.ToString())
            let matchTypes = [| WorkspaceWindowTitleMatchType.ExactMatch; WorkspaceWindowTitleMatchType.StartsWith;
                               WorkspaceWindowTitleMatchType.EndsWith; WorkspaceWindowTitleMatchType.Contains;
                               WorkspaceWindowTitleMatchType.RegEx |]
            let matchTypeIndex = ref (Array.IndexOf(matchTypes,this.matchType))
            { new IEditInfo with
                member x.title = this.name
                member x.fields =
                    [ TextField(tr Strings.Common.name, nameEditor)
                      TextField(tr Strings.Common.title, titleEditor)
                      ChoiceField(tr Strings.Workspaces.matchMethod, matchTypes |> Array.map MatchTypeText.label, matchTypeIndex)
                      TextField(tr Strings.Workspaces.launchTarget,targetEditor) ]
                member x.ok() =
                    let matchType = matchTypes.[max 0 matchTypeIndex.Value]
                    WindowTitleMatcher.compile (int matchType) (titleEditor.value.cast<string>()) |> ignore
                    let target = targetEditor.value.cast<string>()
                    let parsed = if String.IsNullOrWhiteSpace target then None else Some(WorkspaceWindow.readTarget(JObject.ParseStrict target))
                    this.name <- nameEditor.value.cast<string>()
                    this.title <- titleEditor.value.cast<string>()
                    this.matchType <- matchType
                    this.launchTarget <- parsed
            }

    member private this.known() =
        let obj = JObject()
        this.slotId |> Option.iter(fun (SlotId id) -> obj.["slotId"] <- JValue(id.ToString("D")))
        obj.setString("name", this.name)
        obj.setString("title", this.title)
        obj.setString("processPath", this.processPath)
        obj.setInt32("zorder", this.zorder)
        obj.setInt32("matchType", int32(this.matchType))
        this.launchTarget |> Option.iter(fun target ->
            let value = JObject()
            value.["arguments"] <- JArray(target.arguments |> List.map(fun arg -> arg :> obj))
            value.setString("workingDirectory",target.workingDirectory)
            value.setString("identityArgument",target.identityArgument)
            if target.requiresConfirmation then value.["requiresConfirmation"] <- JValue(true)
            obj.["launchTarget"] <- value)
        obj

    static member readTarget(obj:JObject) =
        let args = match obj.["arguments"] with
                   | :? JArray as args -> args |> Seq.map(fun arg ->
                       if arg.Type<>JTokenType.String then invalidArg "arguments" "Expected strings"
                       arg.Value<string>()) |> Seq.toList
                   | _ -> invalidArg "arguments" "Expected an argument array"
        let target = {arguments=args;workingDirectory=WorkspaceData.text obj "workingDirectory" "";identityArgument=WorkspaceData.text obj "identityArgument" "";requiresConfirmation=(match obj.["requiresConfirmation"] with null -> false | value when value.Type=JTokenType.Boolean -> value.Value<bool>() | _ -> invalidArg "requiresConfirmation" "Expected a boolean")}
        WorkspaceTargets.validate target
        target

    member this.serialize() =
        let current = this.known()
        match original with Some(raw,baseline) -> WorkspaceDocument.patch raw baseline current | _ -> current

    static member deserialize(obj:JObject) =
        let window = WorkspaceWindow()
        window.name <- WorkspaceData.text obj "name" "Window"
        window.title <- WorkspaceData.text obj "title" ""
        window.processPath <- WorkspaceData.text obj "processPath" ""
        window.zorder <- WorkspaceData.number obj "zorder" 0
        window.matchType <- enum<WorkspaceWindowTitleMatchType>(WorkspaceData.number obj "matchType" 0)
        match obj.["launchTarget"] with
        | :? JObject as target -> window.launchTarget <- Some(WorkspaceWindow.readTarget target)
        | null -> ()
        | _ -> invalidArg "launchTarget" "Expected a launch target object"
        if not(isNull obj.["slotId"]) then window.slotId <- Some(SlotId(WorkspaceDocument.id obj "slotId"))
        window.keepRaw(obj,window.known())
        window
    
    
and 
    [<AllowNullLiteral>]
    WorkspaceGroup() as this =
    inherit Dynamic()
    [<DefaultValue>] val mutable name : string
    [<DefaultValue>] val mutable placement : OSWindowPlacement
    [<DefaultValue>] val mutable workspace : Workspace
    let mutable _windows  = System.Collections.Generic.List<Dynamic>()
    let removedEvent = Event<_>()
    let mutable original : (JObject * JObject) option = None
    let mutable originalSplit : SavedSplit option = None
    let mutable originalSlots : SlotId option list = []
    member val tabLayout : GroupTabLayout option = None with get,set
    member val split : SavedSplit option = None with get,set
    member val groupId : GroupId option = None with get,set
    member this.ensureIdentity() =
        if this.groupId.IsNone then this.groupId <- Some(GroupId(Guid.NewGuid()))
        for window in this.windows.list do (window :?> WorkspaceWindow).ensureIdentity()
    member private this.keepRaw(raw,baseline) =
        original <- Some(WorkspaceDocument.clone raw,baseline)
        originalSplit <- this.split
        originalSlots <- this.windows.list |> List.map(fun window -> (window :?> WorkspaceWindow).slotId)

    member this.addWindow(window) =
        _windows.Add(window)
        window.cast<IWorkspaceNode>().removed.Add <| fun()-> this.removeWindow(window)

    /// Replaces the persisted order without firing the last-window removal event. Callers use
    /// newly deserialized slot objects so a moved slot keeps just its destination subscription.
    member this.replaceWindows(windows:WorkspaceWindow list) =
        _windows.Clear()
        for window in windows do this.addWindow window

    member this.removeWindow(window) =
        _windows.Remove(window).ignore
        // A group without windows restores nothing, so deleting its last window deletes it too.
        if _windows.Count=0 then removedEvent.Trigger()

    member this.windows : List2<Dynamic> = List2(_windows)
    member this.children = this.windows
    
    interface IWorkspaceNode with
        member x.showSettings = false
        member x.remove() =
            removedEvent.Trigger()
        member x.removed = removedEvent.Publish
        member x.beginEdit() =
            let nameEditor = TextEditor() :> IPropEditor
            nameEditor.value <- this?name
            { new IEditInfo with
                member x.title = this?name
                member x.fields = [TextField(tr Strings.Common.name, nameEditor)]
                member x.ok() = this?name <- nameEditor.value.cast<string>()
            }
    
    member private this.known() =
        let placementObj = WorkspaceData.writePlacement this.placement
        let windowObjects = this.children.map <| fun child -> child?serialize()
        let groupObj = JObject()
        this.groupId |> Option.iter(fun (GroupId id) -> groupObj.["groupId"] <- JValue(id.ToString("D")))
        groupObj.setString("name", this.name)
        groupObj.setObject("placement", placementObj)
        groupObj.setObjectArray("windows", windowObjects)
        this.tabLayout |> Option.iter(fun layout -> groupObj.["tabLayout"] <- WorkspaceData.writeTabLayout layout)
        this.split |> Option.iter(fun split ->
            let windows = this.windows.list |> List.map(fun window -> (window :?> WorkspaceWindow).slotId)
            let remap = original.IsSome && this.split=originalSplit && not originalSlots.IsEmpty
            let panes = split.panes |> List.choose(fun (index,pane) ->
                if not remap then Some(index,pane)
                elif index<originalSlots.Length then
                    match originalSlots.[index] with
                    | Some id -> windows |> List.tryFindIndex((=) (Some id)) |> Option.map(fun index -> index,pane)
                    | _ -> Some(index,pane)
                else None)
            if panes.Length>=2 then
                let saved = WorkspaceData.writeSplit {split with panes=panes}
                for token in saved.["panes"] :?> JArray do
                    let pane = token :?> JObject
                    let index = pane.["window"].Value<int>()
                    if index>=0 && index<windows.Length then windows.[index] |> Option.iter(fun (SlotId id) -> pane.["slotId"] <- JValue(id.ToString("D")))
                groupObj.["split"] <- saved)
        groupObj

    member this.serialize() =
        let current = this.known()
        match original with Some(raw,baseline) -> WorkspaceDocument.patch raw baseline current | _ -> current

    static member deserialize(obj:JObject) =
        let group = WorkspaceGroup(
            name = WorkspaceData.text obj "name" "Group",
            placement = WorkspaceData.placement (obj.getObject("placement").Value))
        obj.getObjectArray("windows").Value.map(WorkspaceWindow.deserialize).iter(group.addWindow)
        match obj.["tabLayout"] with
        | :? JObject as layout -> group.tabLayout <- Some(WorkspaceData.tabLayout layout)
        | _ -> ()
        match obj.["split"] with
        | :? JObject as split -> group.split <- (try Some(WorkspaceData.split split) with _ -> None)
        | _ -> ()
        if not(isNull obj.["groupId"]) then group.groupId <- Some(GroupId(WorkspaceDocument.id obj "groupId"))
        group.keepRaw(obj,group.known())
        group


and 
    [<AllowNullLiteral>]
    Workspace() as this =
    inherit Dynamic()
    let removedEvent = Event<_>()
    [<DefaultValue>] val mutable name : string
    let mutable _groups  = System.Collections.Generic.List<Dynamic>()
    let mutable original : (JObject * JObject) option = None
    member val workspaceId : WorkspaceId option = None with get,set
    member this.ensureIdentity() =
        if this.workspaceId.IsNone then this.workspaceId <- Some(WorkspaceId(Guid.NewGuid()))
        for group in this.groups.list do (group :?> WorkspaceGroup).ensureIdentity()
    member private _.keepRaw(raw,baseline) = original <- Some(WorkspaceDocument.clone raw,baseline)
    
    member this.addGroup(group) =
        group.cast<IWorkspaceNode>().removed.Add <| fun()-> this.removeGroup(group)
        _groups.Add(group)

    /// Keeps subscriptions on groups that already belong to this workspace, and subscribes only
    /// groups created by the edit. The given order is the order restored and shown.
    member this.replaceGroups(groups:WorkspaceGroup list) =
        let existing = HashSet<WorkspaceGroup>(_groups |> Seq.cast<WorkspaceGroup>,HashIdentity.Reference)
        _groups.Clear()
        for group in groups do
            if existing.Contains group then _groups.Add(group)
            else this.addGroup group

    member this.removeGroup(group) =
        _groups.Remove(group).ignore

    member this.groups : List2<Dynamic> = List2(_groups)
    member this.children = this.groups

    interface IWorkspaceNode with
        member x.showSettings = false
        member x.remove() =
            removedEvent.Trigger()
        member x.removed = removedEvent.Publish
        member x.beginEdit() =
            let nameEditor = TextEditor() :> IPropEditor
            nameEditor.value <- this?name
            { new IEditInfo with
                member x.title = this?name
                member x.fields = [TextField(tr Strings.Common.name, nameEditor)]
                member x.ok() = this?name <- nameEditor.value.cast<string>()
            }

    member private this.known() =
        let layoutObj = JObject()
        this.workspaceId |> Option.iter(fun (WorkspaceId id) -> layoutObj.["workspaceId"] <- JValue(id.ToString("D")))
        layoutObj.setString("name", this.name)
        layoutObj.setObjectArray("groups", this.children.map <| fun child-> child?serialize())
        layoutObj

    member this.serialize() =
        let current = this.known()
        match original with
        | Some(raw,baseline) ->
            let result = WorkspaceDocument.patch raw baseline current
            // Empty legacy groups are invisible to the editor, but remain part of the document.
            let groups = ResizeArray<JObject>(WorkspaceDocument.objects result "groups" |> List.filter(fun group -> not ((WorkspaceDocument.objects group "windows").IsEmpty)))
            WorkspaceDocument.objects raw "groups" |> List.iteri(fun index group ->
                if (WorkspaceDocument.objects group "windows").IsEmpty then groups.Insert(min index groups.Count,WorkspaceDocument.clone group))
            result.["groups"] <- JArray(groups |> Seq.map(fun value -> value :> obj))
            result
        | _ -> current

    static member deserialize(obj:JObject) =
        let groups = WorkspaceDocument.objects obj "groups" |> List.filter(fun group -> not ((WorkspaceDocument.objects group "windows").IsEmpty)) |> List.map WorkspaceGroup.deserialize
        let ws = Workspace(
            name = WorkspaceData.text obj "name" "Workspace"
        )
        groups |> List.iter ws.addGroup
        if not(isNull obj.["workspaceId"]) then ws.workspaceId <- Some(WorkspaceId(WorkspaceDocument.id obj "workspaceId"))
        ws.keepRaw(obj,ws.known())
        ws

type WindowResolver(?windows:List2<IntPtr * string * string>) =
    let mutable remaining =
        match windows with
        | Some windows -> windows
        | None ->
            let os = OS()
            Services.program.appWindows.choose(fun hwnd ->
                try
                    let window = os.windowFromHwnd(hwnd)
                    let title = window.text
                    let path = try window.pid.processPath with _ -> ""
                    if (WorkspaceRuntime.registry.Owner hwnd).IsNone && not(WorkspaceRuntime.unresolved hwnd) then Some(hwnd,title,path) else None
                with _ -> None)

    /// Without samePath any window with the title matches, e.g. an app updated into a new folder.
    member _.resolve(windowInfo:WorkspaceWindow,samePath) =
        let isMatch = WindowTitleMatcher.compile (int windowInfo.matchType) windowInfo.title
        let matched = remaining.tryFind(fun (_,title,path) ->
            (not samePath || String.IsNullOrEmpty windowInfo.processPath ||
             String.Equals(windowInfo.processPath,path,StringComparison.OrdinalIgnoreCase)) && isMatch title)
        matched.map(fun (hwnd,_,_) ->
            remaining <- remaining.where(fun (candidate,_,_) -> candidate<>hwnd)
            hwnd)

    /// Ignores the title, so an editor or browser showing another document still matches.
    /// The same path wins over the same exe name, then the most similar title, then list order.
    member _.resolveApp(windowInfo:WorkspaceWindow) =
        let saved = windowInfo.processPath
        if String.IsNullOrEmpty saved then None else
        let exeName (path:string) = try Path.GetFileName(path) with _ -> ""
        let savedExe = exeName saved
        let samePrefix (title:string) =
            let savedTitle = if isNull windowInfo.title then "" else windowInfo.title
            let title = if isNull title then "" else title
            let limit = min savedTitle.Length title.Length
            let mutable i = 0
            while i < limit && savedTitle.[i] = title.[i] do i <- i+1
            i
        let rank (_,title,path:string) =
            if String.Equals(saved,path,StringComparison.OrdinalIgnoreCase) then Some(0,-samePrefix title)
            elif savedExe<>"" && String.Equals(savedExe,exeName path,StringComparison.OrdinalIgnoreCase) then Some(1,-samePrefix title)
            else None
        let candidates = remaining.choose(fun window -> rank window |> Option.map(fun r -> r,window))
        if candidates.isEmpty then None else
        let _,(hwnd,_,_) = (candidates.sortBy fst).head
        remaining <- remaining.where(fun (candidate,_,_) -> candidate<>hwnd)
        Some hwnd

/// Why a saved window was not found, as the restore log and notice say it.
type MissingReason =
    /// Saved without the path of its app.
    | UnknownApp
    /// A Store app, which cannot be started by its path.
    | StoreApp
    /// Its app is open, but every window of it went to another saved window or none was there.
    | NoWindowLeft
    /// Its app was started, but showed no window in time.
    | NoWindowAfterStart
    | StartFailed of string
    /// The app's file is no longer there.
    | AppGone
    /// Its app is not running and was not started.
    | NotRunning

/// The saved list is tab order; z-order only determines which restored window sits on top.
module WorkspaceRestore =
    type private Slot =
        | Unmatched of Dynamic
        | Matched of WorkspaceWindow * IntPtr
        | Failed

    /// Every saved window first claims a window of its own app, anywhere in the workspace, so
    /// the title-only fallback cannot take the window of another saved app with the same title.
    /// Only after every title pass does a window whose title changed take any window of its app.
    let resolve (resolver:WindowResolver) (groups:List2<'group * List2<Dynamic>>) missing failed =
        let pass find slot =
            match slot with
            | Unmatched item ->
                try
                    let window = item :?> WorkspaceWindow
                    match find window with
                    | Some hwnd -> Matched(window,hwnd)
                    | None -> slot
                with ex -> failed ex; Failed
            | _ -> slot
        let passAll find (groups:List2<'group * List2<Slot>>) = groups.map(fun (group,slots) -> group,slots.map(pass find))
        groups.map(fun (group,windows) -> group,windows.map Unmatched)
        |> passAll (fun window -> resolver.resolve(window,true))
        |> passAll (fun window -> resolver.resolve(window,false))
        |> passAll resolver.resolveApp
        |> fun resolved -> resolved.map(fun (group,slots) ->
            group,slots.choose(function
                | Matched(window,hwnd) -> Some(window,hwnd)
                | Unmatched item -> missing item; None
                | Failed -> None))

    let zorder (windows:List2<WorkspaceWindow * IntPtr>) =
        windows.sortBy(fun (window,_) -> window.zorder).map snd

    /// Store apps run inside ApplicationFrameHost, which cannot start them by its path.
    let isStoreHost (path:string) =
        String.Equals(Path.GetFileName path,"ApplicationFrameHost.exe",StringComparison.OrdinalIgnoreCase)

    /// A saved window as the result names it: its app and its full title.
    let describe (item:Dynamic) =
        match item with
        | :? WorkspaceWindow as window -> window.name,(if isNull window.title then "" else window.title.Trim())
        | _ -> string item,""

    /// The apps worth starting for windows that were not found: one per path, only when none of
    /// its windows is open (a running app is asked for nothing), the file exists and it can be
    /// started by its path, which Store apps behind ApplicationFrameHost cannot.
    let launchable (openPaths:string seq) (exists:string -> bool) (paths:string seq) =
        let running = HashSet<string>(openPaths,StringComparer.OrdinalIgnoreCase)
        paths
        |> Seq.filter(fun path ->
            not(String.IsNullOrEmpty path) && not(running.Contains path) &&
            not(isStoreHost path) && exists path)
        |> Seq.distinctBy(fun path -> path.ToUpperInvariant())
        |> List.ofSeq

    /// Why a saved window was not found, in the order `launchable` decides whether to start its
    /// app: `launches` are the apps started, each with the error when it would not start.
    let whyMissing (openPaths:string seq) (exists:string -> bool) (launches:(string*string option) list) (path:string) =
        let same (other:string) = String.Equals(other,path,StringComparison.OrdinalIgnoreCase)
        if String.IsNullOrEmpty path then UnknownApp
        else
            match launches |> List.tryFind(fst >> same) with
            | Some(_,Some error) -> StartFailed error
            | launched ->
                if isStoreHost path then StoreApp
                elif openPaths |> Seq.exists same then NoWindowLeft
                elif launched.IsSome then NoWindowAfterStart
                elif not(exists path) then AppGone
                else NotRunning

    let reasonText = function
        | UnknownApp -> tr Strings.Notices.unknownApp
        | StoreApp -> tr Strings.Notices.storeApp
        | NoWindowLeft -> tr Strings.Notices.noWindowLeft
        | NoWindowAfterStart -> tr Strings.Notices.noWindowAfterStart
        | StartFailed error -> tr (Strings.Notices.startFailed error)
        | AppGone -> tr Strings.Notices.appGone
        | NotRunning -> tr Strings.Notices.notRunning

    /// Apps started once that opened fewer windows than were saved, as most do: started again
    /// once for each window still missing. Only apps that started and run now; an app that
    /// restores its own windows found them all on the first start.
    let startAgain (openPaths:string seq) (launches:(string*string option) list) (paths:string list) =
        let same (path:string) (other:string) = String.Equals(other,path,StringComparison.OrdinalIgnoreCase)
        paths |> List.filter(fun path ->
            not(String.IsNullOrEmpty path) &&
            launches |> List.exists(fun (started,error) -> same path started && error.IsNone) &&
            openPaths |> Seq.exists(same path))

/// What a restore did, for the result shown afterwards. Missing and failed windows are
/// (app, title or error) pairs; a failure that concerns no single window has no app.
type WorkspaceRestoreResult = {
    workspace:string
    ownership:WorkspaceId option
    layoutWorkspace:WorkspaceId option
    restored:int
    missing:(string*string) list
    failed:(string*string) list
    /// The windows not found, with their saved group, for another try once their apps run.
    pending:(Dynamic*WorkspaceWindow) list
    /// Where each saved group went, so another try adds to the same group.
    groups:(Dynamic*IGroup) list
    /// The window found for each saved window so far, so a split whose panes arrive over
    /// several tries, one open and one started, is rebuilt once they are all there.
    placed:(Dynamic*IntPtr) list
    /// Apps of windows not found that are not running and can be started.
    launchable:string list
    /// The windows restored, as (app, title) pairs.
    windows:(string*string) list
    /// The apps with a window open when the try ended, to say why a window was not found.
    openApps:string list
    /// The apps started before this try, each with the error when it would not start.
    launches:(string*string option) list }
    with
    static member Of(workspace,restored,missing,failed) =
        { workspace=workspace; ownership=None; layoutWorkspace=None; restored=restored; missing=missing; failed=failed; pending=[]; groups=[]; placed=[]; launchable=[]
          windows=[]; openApps=[]; launches=[] }
    /// A second try after starting apps: everything restored so far counts, what is still
    /// missing is what the second try did not find, and apps that would not start count as failed.
    member first.Then(second:WorkspaceRestoreResult,launchFailures:(string*string) list) =
        let failure (path:string) =
            launchFailures |> List.tryFind(fun (app,_) -> String.Equals(app,Path.GetFileName path,StringComparison.OrdinalIgnoreCase)) |> Option.map snd
        { second with restored=first.restored+second.restored; failed=first.failed@launchFailures@second.failed
                      windows=first.windows@second.windows
                      launches=first.launches@(first.launchable |> List.map(fun path -> path,failure path)) }
    /// The windows not found, as (app, title, reason).
    member result.notFound(exists:string -> bool) =
        result.pending |> List.map(fun (_,window) ->
            let app,title = WorkspaceRestore.describe window
            app,title,WorkspaceRestore.whyMissing result.openApps exists result.launches window.processPath)
    /// The notice's list, in the message's order: a note of the apps restored, with how many
    /// windows of each, then each window left out, by its title with its app and why under
    /// it, and each failure. The notice cuts the entries to its height itself.
    member result.noticeLines(exists:string -> bool) =
        let named (app:string) (detail:string) =
            if String.IsNullOrEmpty app then Entry(detail,"")
            else Entry(app,detail)
        let notFound = result.notFound exists
        // An app that would not start is said once, with its windows.
        let explained = notFound |> List.choose(function app,_,StartFailed error -> Some(app.ToLowerInvariant(),error) | _ -> None)
        let left =
            (notFound |> List.map(fun (app,title,why) ->
                let reason = WorkspaceRestore.reasonText why
                if String.IsNullOrEmpty title then named app reason
                elif String.IsNullOrEmpty app then Entry(title,reason)
                else Entry(title,app+" · "+reason)))
            @ (result.failed |> List.filter(fun (app,error) -> not(List.contains (app.ToLowerInvariant(),error) explained))
                             |> List.map(fun (app,error) -> named app error))
        let restored =
            result.windows |> List.countBy(fun (app,_) -> app.ToLowerInvariant())
            |> List.map(fun (app,count) -> if count=1 then app else sprintf "%s ×%d" app count)
        (if restored.IsEmpty then [] else [Note(tr (Strings.Notices.restoredApps (String.concat ", " restored)))]) @ left

/// Starts apps by their path, once for each time a path is given, and waits, on this UI thread,
/// for their windows: done once each start has added a window to those its app had and no new one has
/// appeared for a moment (an app restoring its session can open several), or after a time limit
/// for an app that never shows one.
module WorkspaceLaunch =
    let start (paths:string list) (complete:(string*string) list -> unit) =
        let os = OS()
        let same (path:string) (other:string) = String.Equals(other,path,StringComparison.OrdinalIgnoreCase)
        let counts (apps:string list) =
            let running = Services.program.appWindows.choose(fun hwnd -> try Some(os.windowFromHwnd(hwnd).pid.processPath) with _ -> None).list
            apps |> List.map(fun path -> running |> List.filter(same path) |> List.length)
        let apps = paths |> List.distinctBy(fun path -> path.ToUpperInvariant())
        let before = counts apps
        let failures = ResizeArray<string*string>()
        let started =
            paths |> List.filter(fun path ->
                try
                    Diagnostics.Process.Start(Diagnostics.ProcessStartInfo(path,UseShellExecute=true,
                                                                            WorkingDirectory=Path.GetDirectoryName(path))) |> ignore
                    true
                with ex -> failures.Add(Path.GetFileName(path),ex.Message); false)
        if started.IsEmpty then complete (List.ofSeq failures)
        else
            let wanted = List.map2 (fun path count -> count+(started |> List.filter(same path) |> List.length)) apps before
            let clock = Diagnostics.Stopwatch.StartNew()
            let mutable last = []
            let mutable changed = 0L
            let timer = new Timer(Interval=250)
            timer.Tick.Add(fun _ ->
                let now = counts apps
                if now<>last then
                    last <- now
                    changed <- clock.ElapsedMilliseconds
                let settled = List.forall2 (>=) now wanted && clock.ElapsedMilliseconds-changed>=1500L
                if settled || clock.ElapsedMilliseconds>=20000L then
                    DebugLog.writef "Apps started %A: windows %A of %A wanted, %s after %d ms, failures %A"
                        apps now wanted (if settled then "settled" else "timed out") clock.ElapsedMilliseconds (List.ofSeq failures)
                    timer.Stop()
                    timer.Dispose()
                    complete (List.ofSeq failures))
            timer.Start()

type IWorkspaceModel =
    abstract member list : List2<Workspace>
    abstract member create : string -> unit
    abstract member restore : int
    abstract member update : int * Workspace -> unit
    abstract member delete : int -> unit
      
module private WorkspaceCatalogAccess =
    let private fallbacks = Runtime.CompilerServices.ConditionalWeakTable<ISettings,WorkspaceCatalogStore>()
    let get (settings:ISettings) =
        let supplied = match settings with :? IWorkspaceCatalogSettings as access -> access.workspaceCatalog | _ -> None
        supplied |> Option.defaultWith(fun () ->
            fallbacks.GetValue(settings,fun settings -> WorkspaceCatalogStore((fun () -> settings.root.ToString()),(fun root -> settings.root <- root),(fun _ -> ()))))

type WorkspaceModel(?launchSlot:WorkspaceWindow -> WorkspaceLaunchReceipt, ?inventory:unit -> IntPtr list,
                    ?schedule:(unit -> bool) -> unit, ?clock:unit -> DateTime, ?closeWindow:IntPtr -> unit,
                    ?identityArguments:IntPtr -> string list, ?readProfileContext:IntPtr -> ProcessCommandLine.Observation,
                    ?readProcessEnvironment:int -> ProcessCommandLine.EnvironmentObservation,
                    ?chromePolicyConfigured:unit -> bool, ?terminalWindowImage:string -> bool,
                    ?codexWindowImage:string -> bool, ?captureLaunchTarget:IntPtr -> WorkspaceLaunchTarget option) as this =
    inherit Dynamic()
    let os = OS()
    let workspaceAddedEvt = Event<_>()
    let selectedChangedEvt = Event<_>()
    let canRestoreChangedEvt = Event<_>()
    let _workspaces = System.Collections.Generic.List<Workspace>()
    let mutable _selected = null : obj
    let mutable loading = false
    let mutable creating = false
    let mutable readOnly = false
    let mutable recovery : JToken option = None
    let mutable catalogRevision : string option = None
    let mutable lastSave : WorkspaceSaveTicket option = None
    let receipts = Dictionary<SlotId,WorkspaceLaunchReceipt>()
    // A profile witness is process-local. Manual bindings and recovered claims cannot create one.
    let launchProfiles = Dictionary<SlotId,WorkspaceProfileWitness>()
    let now = defaultArg clock (fun () -> DateTime.UtcNow)
    let candidates = defaultArg inventory (fun () -> Services.program.appWindows.list)
    let recoveryInventory() = match inventory with Some read -> read() | None -> OS().windowsInZorder.map(fun window -> window.hwnd).list
    let suppliedIdentityArguments = identityArguments
    let identityArguments = defaultArg identityArguments (fun hwnd -> WorkspaceTargets.arguments (os.windowFromHwnd(hwnd).pid.commandLine))
    let readProcessEnvironment = defaultArg readProcessEnvironment (fun pid ->
        ProcessCommandLine.ReadEnvironmentObserved(pid,"VSCODE_DEV","VSCODE_PORTABLE","VSCODE_APPDATA","APPDATA","USERPROFILE","LOCALAPPDATA"))
    let chromePolicyConfigured = defaultArg chromePolicyConfigured WorkspaceTargets.chromePolicyConfigured
    let terminalWindowImage = defaultArg terminalWindowImage WorkspaceTargets.isWindowsTerminalWindow
    let codexWindowImage = defaultArg codexWindowImage WorkspaceTargets.isCodexDesktopWindow
    let suppliedLaunchAdapter = launchSlot.IsSome
    let explorerPath hwnd = Bemo.Win32.ExplorerWindowPath.TryGetPath(hwnd) |> Option.ofObj
    let captureTarget = defaultArg captureLaunchTarget (fun hwnd ->
        try
            let window=os.windowFromHwnd hwnd
            let folder=if WorkspaceTargets.isExplorerExecutable window.pid.processPath then explorerPath hwnd else None
            WorkspaceTargets.capture window.pid.processPath window.pid.commandLine folder
            |> Option.map(fun target -> WorkspaceTargets.preferredShortcut window.pid.processPath target |> Option.defaultValue target)
        with _ -> None)
    let launchSlot = defaultArg launchSlot (fun slot ->
        let target = slot.launchTarget |> Option.defaultWith(fun () -> invalidOp "Specific launch target required")
        WorkspaceTargets.validate target
        match WorkspaceTargets.codexThreadId target with
        | Some thread ->
            let start = Diagnostics.ProcessStartInfo(target.identityArgument)
            start.UseShellExecute <- true
            Diagnostics.Process.Start start |> ignore
            CodexThreadRequest thread
        | None when (WorkspaceTargets.explorerFolder slot.processPath target).IsSome ->
            let folder=(WorkspaceTargets.explorerFolder slot.processPath target).Value
            Diagnostics.Process.Start(Diagnostics.ProcessStartInfo(slot.processPath,String.concat " " (target.arguments |> List.map WorkspaceTargets.quote),UseShellExecute=false)) |> ignore
            ExplorerRequest folder
        | None when (WorkspaceTargets.shortcutPath target).IsSome ->
            let shortcut=(WorkspaceTargets.shortcutPath target).Value
            let start=Diagnostics.ProcessStartInfo(shortcut)
            start.UseShellExecute<-true
            start.WorkingDirectory<-target.workingDirectory
            Diagnostics.Process.Start start |> ignore
            ShortcutRequest shortcut
        | None ->
            let terminalTitle = if WorkspaceTargets.isTerminalLauncher slot.processPath then Some("WindowTabs-"+Guid.NewGuid().ToString("N")) else None
            let arguments=terminalTitle |> Option.map(fun title -> WorkspaceTargets.withTerminalReceiptTitle title target) |> Option.defaultValue target.arguments
            let start = Diagnostics.ProcessStartInfo(slot.processPath,String.concat " " (arguments |> List.map WorkspaceTargets.quote))
            start.UseShellExecute <- false
            start.WorkingDirectory <- target.workingDirectory
            use appProcess = Diagnostics.Process.Start start
            match terminalTitle with
            | Some title -> TerminalLaunch title
            | None -> ProcessLaunch(appProcess.Id,appProcess.StartTime.ToUniversalTime().Ticks))
    let requestClose = defaultArg closeWindow (fun hwnd ->
        if not(WinUserApi.PostMessage(hwnd,WindowMessages.WM_CLOSE,IntPtr.Zero,IntPtr.Zero)) then invalidOp "Window did not accept a close request")
    let schedule = defaultArg schedule (fun step ->
        let timer = new Timer(Interval=100)
        timer.Tick.Add(fun _ -> if step() then timer.Stop(); timer.Dispose())
        timer.Start())
    /// Each group's tab layout and split as last read from its thread, by group token, so the
    /// session can be written at exit without waiting on the groups. The split names its windows
    /// by handle: by their places in the list read then, it named the wrong windows once a tab
    /// had closed or moved since.
    let layouts = Dictionary<int,GroupTabLayout option * (bool * Rect * (IntPtr * SavedPane) list) option>()
    /// A shortcut saves through a model of its own, so an open Settings page reads the list again.
    static let savedEvt = Event<WorkspaceModel>()

    do
        Observable.init(this)

    /// The saved workspaces changed; the model that wrote them is given.
    static member saved = savedEvt.Publish

    member this.workspaces =  _workspaces.list
    member _.isReadOnly = readOnly
    member _.lastSaveTicket = lastSave
    member this.workspaceAdded = workspaceAddedEvt.Publish

    member private this.synchronizeMembership() =
        let definitions = this.workspaces.list |> List.collect(fun ws ->
            match ws.workspaceId with
            | None -> []
            | Some workspace -> ws.groups.list |> List.collect(fun item ->
                let group = item :?> WorkspaceGroup
                group.windows.list |> List.choose(fun item ->
                    let window = item :?> WorkspaceWindow
                    match group.groupId,window.slotId with
                    | Some group,Some slot -> Some({workspace=workspace;slot=slot},group)
                    | _ -> None)))
        WorkspaceRuntime.synchronize definitions (recoveryInventory())

    member this.selected
        with get() = _selected
        and set(value) =
            _selected <- value
            selectedChangedEvt.Trigger(value)
            canRestoreChangedEvt.Trigger(this.canRestore)

    member this.selectedChanged = selectedChangedEvt.Publish

    member private this.newWorkspaceName() =
        let nextNumber = this.workspaces.choose(fun(w) -> w.name.Replace("Workspace ", "").tryToInt()).maxBy 0 id + 1
        sprintf "Workspace %A" nextNumber

    /// The groups as they are. Their tab layouts and splits are read on their own threads
    /// unless `fromCache`, which takes what was last read, for a save that cannot wait.
    member private this.createWorkspace(fromCache:bool, namedCapture:bool, groupTokens:Set<int> option,
                                        validateGroup:(int * IntPtr list -> bool) option, complete:Workspace -> unit) =
        let zorder = os.windowZorders
        let groups = Services.desktop.groups.choose(fun group ->
            let live = group.windows.where(fun hwnd -> WinUserApi.IsWindow hwnd && (zorder.tryFind hwnd).IsSome)
            let token=(group :?> GroupInfo).group.groupToken
            let valid = validateGroup |> Option.forall(fun check -> try check(token,live.list) with _ -> false)
            if live.isEmpty || (groupTokens |> Option.exists(fun tokens -> not(tokens.Contains token))) ||
               (namedCapture && (live.list |> List.exists(fun hwnd -> (WorkspaceRuntime.registry.Owner hwnd).IsSome))) || not valid then None
            else Some(group,live)).enumerate.map <| fun (i, (group,live)) ->
            let windowsInZorder = live.sortBy(zorder.find)
            let innerZorder = Map2(windowsInZorder.enumerate.map(fun(innerZorder, hwnd) -> hwnd, innerZorder))
            let wsGroup = WorkspaceGroup(
                name = sprintf "Group %d" (i + 1),
                placement = (
                    let hwnd = windowsInZorder.head
                    os.windowFromHwnd(hwnd).placement)
            )
            live.enumerate.iter <| fun (j, hwnd) ->
                let window = os.windowFromHwnd(hwnd)
                let ww = WorkspaceWindow()
                ww.name <- window.pid.exeName
                ww.title <- window.text
                ww.processPath <- window.pid.processPath
                ww.zorder <- innerZorder.find(hwnd)
                ww.matchType <- WorkspaceWindowTitleMatchType.ExactMatch
                ww.capturedHwnd <- hwnd
                if namedCapture then ww.launchTarget <- captureTarget hwnd
                wsGroup.addWindow(ww)
            // The split names its windows by their place in the list just saved.
            let indexOf = Map2(live.enumerate.map(fun (j,hwnd) -> hwnd,j))
            let toSaved (parked:bool,frame:Rect,panes:(IntPtr * SavedPane) list) =
                let panes = panes |> List.choose(fun (hwnd,pane) -> indexOf.tryFind hwnd |> Option.map(fun index -> index,pane))
                if panes.Length>=2 then Some {parked=parked;frame=frame;panes=panes} else None
            group :?> GroupInfo,wsGroup,toSaved

        let ws = Workspace(
            name = this.newWorkspaceName()
        )

        let mutable remaining = groups.count
        if remaining=0 then complete ws
        elif fromCache then
            groups.iter(fun (info,saved,toSaved) ->
                match layouts.TryGetValue info.group.groupToken with
                | true,(layout,split) ->
                    saved.tabLayout <- layout
                    saved.split <- split |> Option.bind toSaved
                | _ -> ()
                ws.addGroup(saved))
            complete ws
        else
            // Group STAs read their own layout; saving never blocks them from reading settings.
            groups.iter(fun (info,saved,toSaved) ->
                info.captureLayout(fun captured ->
                    captured |> Option.iter(fun (layout,_,split) ->
                        saved.tabLayout <- Some layout
                        saved.split <- split |> Option.bind toSaved
                        layouts.[info.group.groupToken] <- (saved.tabLayout,split))
                    remaining <- remaining-1
                    if remaining=0 then
                        groups.iter(fun (_,group,_) -> ws.addGroup(group))
                        complete ws))

    /// Resolve explicit identities without moving, activating or closing a window.
    member private this.resolveOwned(workspace:Workspace,saved:List2<Dynamic * List2<Dynamic>>,lost:Dynamic -> unit) =
        let allSlots = this.workspaces.list |> List.collect(fun ws -> ws.groups.list |> List.collect(fun item ->
            let group = item :?> WorkspaceGroup
            group.windows.list |> List.map(fun item -> ws,group,item :?> WorkspaceWindow)))
        let owners = WorkspaceRuntime.registry.Owners |> Map.ofList
        let matchesWith ownerOf (ws:Workspace,group:WorkspaceGroup,slot:WorkspaceWindow) hwnd =
            match ws.workspaceId,group.groupId,slot.slotId with
            | Some workspace,Some group,Some slotId ->
                match ownerOf hwnd with
                | Some owner -> owner.slot={workspace=workspace;slot=slotId} && owner.group=group
                | None ->
                    match slot.launchTarget,receipts.TryGetValue slotId with
                    | Some target,(true,receipt) when WorkspaceTargets.automaticTarget slot.processPath target ->
                        try
                            let window = os.windowFromHwnd hwnd
                            let authorized =
                                match receipt,WorkspaceRuntime.observe hwnd with
                                | ProcessLaunch(pid,started),Some observed -> observed.pid=pid && observed.processStarted=started
                                | ProfileProcessLaunch(started,previous),Some observed -> WorkspaceTargets.profileProcessReceiptCurrent started previous observed
                                | TerminalWindowLaunch(previous,title),Some observed -> WorkspaceTargets.terminalWindowReceiptCurrent previous title window.text observed && terminalWindowImage window.pid.processPath
                                | CodexThreadLaunch(previous,_),Some observed -> WorkspaceTargets.codexThreadReceiptCurrent previous observed && codexWindowImage window.pid.processPath
                                | ExplorerWindowLaunch(previous,folder),Some observed ->
                                    WorkspaceTargets.isExplorerExecutable window.pid.processPath &&
                                    WorkspaceTargets.explorerWindowReceiptCurrent previous folder (defaultArg (explorerPath hwnd) "") observed
                                | ShortcutWindowLaunch(previous,_),Some observed ->
                                    WorkspaceTargets.shortcutWindowReceiptCurrent previous slot.processPath slot.title target window.pid.processPath window.text (identityArguments hwnd) observed
                                | WindowLaunch expected,Some observed -> observed=expected
                                | _ -> false
                            authorized &&
                            match receipt with
                            | WindowLaunch _ -> WorkspaceTargets.matchesWindowReceipt slot.processPath target window.pid.processPath (identityArguments hwnd)
                            | ProcessLaunch _ | ProfileProcessLaunch _ -> WorkspaceTargets.matchesProcessReceipt slot.processPath slot.title target window.pid.processPath window.text (identityArguments hwnd)
                            | TerminalWindowLaunch _ -> true // Authorization above binds a fresh official Terminal window to its unguessable title.
                            | CodexThreadLaunch _ -> true // The official deep link and a sole fresh Codex window form the receipt.
                            | ExplorerWindowLaunch _ -> true // Authorization above binds a fresh Explorer window to its observed folder.
                            | ShortcutWindowLaunch _ -> true // Exact Shell link plus a sole fresh exact-title window form the receipt.
                            | TerminalLaunch _ | CodexThreadRequest _ | ExplorerRequest _ | ShortcutRequest _ -> false
                        with _ -> false
                    | _ -> false
            | _ -> false
        let matches = matchesWith (fun hwnd -> Map.tryFind hwnd owners)
        let matchesCurrent = matchesWith WorkspaceRuntime.registry.Owner
        let plan = WorkspaceAssignment.plan allSlots (candidates() |> List.distinct) matches
        saved.map(fun (group,windows) -> group,windows.choose(fun item ->
            let entry = plan |> List.tryFind(fun ((ws,_,slot),_) -> obj.ReferenceEquals(ws,workspace) && obj.ReferenceEquals(slot,item))
            match entry with
            | Some((ws,g,slot),Some hwnd) ->
                let reference = {workspace=ws.workspaceId.Value;slot=slot.slotId.Value}
                let previousOwner = WorkspaceRuntime.registry.Owner hwnd
                match WorkspaceRuntime.stamp hwnd with
                | Some observation when WorkspaceTargets.receiptStillCurrent
                                            (fun () -> matchesCurrent (ws,g,slot) hwnd)
                                            WorkspaceRuntime.observe observation &&
                                        WorkspaceRuntime.claim(reference,g.groupId.Value,observation) ->
                    match previousOwner,launchProfiles.TryGetValue reference.slot,receipts.TryGetValue reference.slot with
                    | None,(true,profile),(true,receipt) ->
                        try
                            let causal =
                                match receipt with
                                | ProcessLaunch(pid,start) -> observation.pid=pid && observation.processStarted=start
                                | ProfileProcessLaunch(start,previous) -> WorkspaceTargets.profileProcessReceiptCurrent start previous observation
                                | TerminalWindowLaunch(previous,title) -> WorkspaceTargets.terminalWindowReceiptCurrent previous title (os.windowFromHwnd(hwnd).text) observation
                                | CodexThreadLaunch(previous,_) -> WorkspaceTargets.codexThreadReceiptCurrent previous observation && codexWindowImage (os.windowFromHwnd(hwnd).pid.processPath)
                                | ExplorerWindowLaunch(previous,folder) -> WorkspaceTargets.explorerWindowReceiptCurrent previous folder (defaultArg (explorerPath hwnd) "") observation
                                | ShortcutWindowLaunch(previous,_) ->
                                    let window=os.windowFromHwnd hwnd
                                    WorkspaceTargets.shortcutWindowReceiptCurrent previous slot.processPath slot.title slot.launchTarget.Value window.pid.processPath window.text (identityArguments hwnd) observation
                                | TerminalLaunch _ | CodexThreadRequest _ | ExplorerRequest _ | ShortcutRequest _ -> false
                                | WindowLaunch window -> window=observation
                            let image=(os.windowFromHwnd hwnd).pid.processImage
                            let actual=WorkspaceTargets.isolatedProfileArguments (identityArguments hwnd)
                            if causal && image.ProcessStartedUtcTicks=observation.processStarted &&
                               Bemo.Win32.WorkspaceProfilePath.ResolveFile image.LookupPath=profile.imageId &&
                               (actual |> Option.exists(fun p -> String.Equals(profile.path,p,StringComparison.OrdinalIgnoreCase) &&
                                                                  profile.directory.IsSameExistingDirectory(Bemo.Win32.WorkspaceProfilePath.ObserveDirectory p))) &&
                               WorkspaceRuntime.observe hwnd=Some observation then
                                WorkspaceRuntime.registry.RememberProfile({slot=reference;group=g.groupId.Value;window=observation},profile)
                        with _ -> () // Optional corroboration. Future unreadable contexts still block.
                    | _ -> ()
                    Some(slot,hwnd)
                | _ -> lost item; None
            | _ -> lost item; None))

    /// Restores saved groups of windows; a group already restored into (by an earlier try)
    /// takes the windows found now.
    member private this.restoreInto(name:string, saved:List2<Dynamic * List2<Dynamic>>, existing:(Dynamic*IGroup) list, placedBefore:(Dynamic*IntPtr) list, ?named:Workspace, ?layoutWorkspace:Workspace) =
        let resolver = WindowResolver()
        let errors = ResizeArray<string*string>()
        let mutable restored = 0
        let restoredWindows = ResizeArray<string*string>()
        let placedAll = ResizeArray<Dynamic*IntPtr>(placedBefore)
        let missing = ResizeArray<string*string>()
        let notFound = HashSet<obj>(HashIdentity.Reference)
        let lost (item:Dynamic) =
            notFound.Add(item) |> ignore
            missing.Add(WorkspaceRestore.describe item)
        let used = ResizeArray<Dynamic*IGroup>(existing |> List.filter(fun (_,group) -> not (group :?> GroupInfo).isExited))
        let current (group:WorkspaceGroup) (slot:WorkspaceWindow) hwnd =
            try
                match named,WorkspaceRuntime.registry.Owner hwnd with
                | None,None -> not(WorkspaceRuntime.unresolved hwnd) && WinUserApi.IsWindow hwnd
                | _,Some claim ->
                    (named |> Option.orElse layoutWorkspace) |> Option.exists(fun workspace ->
                        Some claim.slot.workspace=workspace.workspaceId && Some claim.slot.slot=slot.slotId && Some claim.group=group.groupId &&
                        WorkspaceRuntime.observe hwnd=Some claim.window)
                | _ -> false
            with _ -> false
        TemporaryState.run Services.program.suspendTabMonitoring Services.program.resumeTabMonitoring (fun () ->
            let owners = Map2(Services.desktop.groups.collect(fun group -> group.windows.map(fun hwnd -> hwnd,group)))
            let groups =
                match named with
                | None ->
                    let owned = layoutWorkspace |> Option.bind(fun ws -> ws.workspaceId) |> Option.map WorkspaceRuntime.registry.Snapshot |> Option.defaultValue []
                    let bound (item:Dynamic) =
                        let slot = item :?> WorkspaceWindow
                        owned |> List.tryFind(fun claim -> Some claim.slot.slot=slot.slotId) |> Option.map(fun claim -> slot,claim.window.hwnd)
                    let remaining = saved.map(fun (group,windows) -> group,windows.where(fun item -> (bound item).IsNone))
                    let legacy = WorkspaceRestore.resolve resolver remaining lost (fun ex -> errors.Add("",ex.Message))
                    saved.map(fun (group,windows) ->
                        let found = legacy.tryFind(fun (other,_) -> obj.ReferenceEquals(other,group)) |> Option.map snd |> Option.defaultValue(List2())
                        let protectedGroup = windows.list |> List.exists(fun item -> (bound item).IsSome)
                        group,windows.choose(fun item ->
                            match bound item with
                            | Some window -> Some window
                            | None when protectedGroup ->
                                if not(notFound.Contains item) then lost item
                                None
                            | None -> found.tryFind(fun (slot,_) -> obj.ReferenceEquals(slot,item))))
                | Some workspace ->
                    this.resolveOwned(workspace,saved,lost)
            groups.iter(fun (groupInfo:Dynamic,resolved) ->
                if not resolved.isEmpty then
                    let mutable destination = used |> Seq.tryFind(fun (each,_) -> obj.ReferenceEquals(each,groupInfo)) |> Option.map snd
                    if named.IsSome && destination.IsNone then
                        destination <- Services.desktop.groups.list |> List.tryFind(fun group ->
                            not group.windows.isEmpty && (group.windows.list |> List.forall(fun hwnd ->
                                WorkspaceRuntime.registry.Owner hwnd |> Option.exists(fun owner ->
                                    owner.slot.workspace=named.Value.workspaceId.Value && owner.group=(groupInfo :?> WorkspaceGroup).groupId.Value))))
                    destination |> Option.iter(fun group ->
                        if not(used |> Seq.exists(fun (saved,_) -> obj.ReferenceEquals(saved,groupInfo))) then used.Add(groupInfo,group))
                    let successful = ResizeArray<WorkspaceWindow * IntPtr>()
                    let monitors = Mon.all.map(fun mon -> mon.displayRect,mon.workRect).list
                    let placement = WorkspaceData.fitPlacement monitors (groupInfo?placement)
                    resolved.iter(fun (saved,hwnd) ->
                        try
                            let window = os.windowFromHwnd(hwnd)
                            let compatible = destination |> Option.forall(fun target ->
                                WorkspaceRuntime.canJoin((target :?> GroupInfo).group.groupToken,hwnd,target.windows.list))
                            if compatible && current (groupInfo :?> WorkspaceGroup) saved hwnd then
                                // Complete native placement before detaching from the old group.
                                WinUserApi.ShowWindow(hwnd,ShowWindowCommands.SW_RESTORE) |> ignore
                                if not(current (groupInfo :?> WorkspaceGroup) saved hwnd) then invalidOp "Workspace window changed before placement"
                                // Kept on screen by its visible frame: the window frame sticks out of the
                                // work area by its invisible border, which pulled every edge window in.
                                window.setPlacement(WorkspaceData.fitPlacementOf monitors window.bounds window.visibleBounds (groupInfo?placement))
                                if destination.IsNone then
                                    let next = Services.desktop.createGroup(Services.settings.getValue("combineIconsInTaskbar").cast<bool>())
                                    let protectedOwner =
                                        if named.IsSome then named
                                        elif resolved.list |> List.forall(fun (_,hwnd) -> (WorkspaceRuntime.registry.Owner hwnd).IsSome) then layoutWorkspace
                                        else None
                                    protectedOwner |> Option.iter(fun ws -> WorkspaceRuntime.registry.Reserve((next :?> GroupInfo).group.groupToken,ws.workspaceId.Value,(groupInfo :?> WorkspaceGroup).groupId.Value))
                                    (groupInfo :?> WorkspaceGroup).tabLayout |> Option.iter(fun layout ->
                                        (next :?> GroupInfo).invokeGroup(fun () -> (next :?> GroupInfo).group.applyTabLayout(layout)))
                                    destination <- Some next
                                    used.Add(groupInfo,next)
                                if not(current (groupInfo :?> WorkspaceGroup) saved hwnd) then invalidOp "Workspace window changed before transfer"
                                owners.tryFind(hwnd).iter(fun owner -> owner.removeWindow(hwnd))
                                destination.Value.addWindow(hwnd,false)
                                successful.Add(saved,hwnd)
                                restored <- restored+1
                                restoredWindows.Add(WorkspaceRestore.describe saved)
                            else lost saved
                        with ex -> errors.Add(fst (WorkspaceRestore.describe saved),ex.Message))
                    try
                        let verified = successful |> Seq.filter(fun (slot,hwnd) -> current (groupInfo :?> WorkspaceGroup) slot hwnd)
                        os.setZorder(WorkspaceRestore.zorder (List2(verified)))
                    with ex -> errors.Add("",ex.Message)
                    // The split comes back among the windows found, those of an earlier try too,
                    // once they are all in the group, its frame kept on screen on its own: the
                    // placement's correction allows for a window frame that sticks out by its
                    // invisible border, which a visible frame does not.
                    let windows = (groupInfo?windows : List2<Dynamic>).list
                    let found = successful |> Seq.map(fun (saved,hwnd) -> saved :> Dynamic,hwnd) |> List.ofSeq
                    placedAll.AddRange found
                    let present =
                        (placedBefore |> List.filter(fun (saved,_) -> windows |> List.exists(fun item -> obj.ReferenceEquals(item,saved)))) @ found
                    match destination,(groupInfo :?> WorkspaceGroup).split with
                    | Some group,Some split when present.Length>=2 ->
                        let byIndex =
                            present |> List.choose(fun (saved,hwnd) ->
                                windows |> List.tryFindIndex(fun item -> obj.ReferenceEquals(item,saved)) |> Option.map(fun index -> index,hwnd))
                            |> Map.ofList
                        let panes = split.panes |> List.choose(fun (index,pane) -> byIndex.TryFind index |> Option.map(fun hwnd -> hwnd,pane))
                        match SplitPersistence.rebuild panes with
                        | GroupLayout.Single -> ()
                        | layout ->
                            let frame = WorkspaceData.fitRect (Mon.all.map(fun mon -> mon.workRect).list) split.frame
                            let info = group :?> GroupInfo
                            info.invokeGroup(fun () ->
                                if present |> List.forall(fun (slot,hwnd) -> current (groupInfo :?> WorkspaceGroup) (slot :?> WorkspaceWindow) hwnd) then
                                    info.group.restoreLayout(layout,frame))
                    | _ -> ()))
        let pending =
            saved.list |> List.collect(fun (groupInfo,windows) ->
                windows.list |> List.choose(fun item ->
                    match item with
                    | :? WorkspaceWindow as window when notFound.Contains(item) -> Some(groupInfo,window)
                    | _ -> None))
        let openPaths = Services.program.appWindows.choose(fun hwnd -> try Some(os.windowFromHwnd(hwnd).pid.processPath) with _ -> None).list
        { workspace=name; ownership=(named |> Option.bind(fun ws -> ws.workspaceId)); layoutWorkspace=(layoutWorkspace |> Option.bind(fun ws -> ws.workspaceId)); restored=restored; missing=List.ofSeq missing; failed=List.ofSeq errors; pending=pending
          groups=List.ofSeq used
          placed=List.ofSeq placedAll
          launchable=(if named.IsSome then [] else WorkspaceRestore.launchable openPaths File.Exists (pending |> List.map(fun (_,window) -> window.processPath)))
          windows=List.ofSeq restoredWindows; openApps=openPaths; launches=[] }

    member private this.restoreWorkspace(workspace:Workspace,?strict:bool) =
        this.restoreInto(workspace.name,workspace.children.map(fun groupInfo -> groupInfo,(groupInfo?windows : List2<Dynamic>)),[],[],
            ?named=(if defaultArg strict false && workspace.workspaceId.IsSome then Some workspace else None),
            ?layoutWorkspace=(if not(defaultArg strict false) && workspace.workspaceId.IsSome then Some workspace else None))

    member this.restoreOwnedNamed(name:string) =
        let ws = this.named name
        if readOnly || catalogRevision<>Some(WorkspaceDocument.fingerprint((WorkspaceCatalogAccess.get Services.settings).Read())) then invalidOp "Stale or read-only workspace catalog"
        if not(WorkspaceRuntime.beginOperation ws.workspaceId.Value) then invalidOp "Workspace operation already active"
        try
            let result=this.restoreWorkspace(ws,strict=true)
            let mutable enriched=false
            for (claim:WorkspaceMembership) in WorkspaceRuntime.registry.Snapshot ws.workspaceId.Value do
                let slot : WorkspaceWindow =
                    ws.groups.list |> List.pick(fun groupItem ->
                        (groupItem :?> WorkspaceGroup).windows.list |> List.tryPick(fun slotItem ->
                            let candidate=slotItem :?> WorkspaceWindow
                            if candidate.slotId=Some claim.slot.slot then Some candidate else None))
                if slot.launchTarget.IsNone then
                    match captureTarget claim.window.hwnd with
                    | Some target -> slot.launchTarget<-Some target; enriched<-true
                    | None ->
                        match WorkspaceTargets.standaloneExecutable slot.processPath with
                        | Some target -> slot.launchTarget<-Some target; enriched<-true
                        | None -> ()
            if enriched then this.saveSettings(); this.confirmCatalog()
            result
        finally WorkspaceRuntime.endOperation ws.workspaceId.Value

    /// Tries the windows an earlier restore did not find again, after their apps have started.
    member this.retry(result:WorkspaceRestoreResult) =
        let saved = result.pending |> List.groupBy fst |> List.map(fun (groupInfo,windows) -> groupInfo,List2(windows |> List.map(fun (_,window) -> window :> Dynamic)))
        let named = result.ownership |> Option.map(fun id ->
            this.workspaces.tryFind(fun ws -> ws.workspaceId=Some id) |> Option.defaultWith(fun () -> invalidOp "Stale named restore result"))
        let layout = result.layoutWorkspace |> Option.map(fun id ->
            this.workspaces.tryFind(fun ws -> ws.workspaceId=Some id) |> Option.defaultWith(fun () -> invalidOp "Stale layout restore result"))
        this.restoreInto(result.workspace,List2(saved),result.groups,result.placed,?named=named,?layoutWorkspace=layout)

    member this.addWorkspace(ws:Workspace) =
        if not loading then ws.ensureIdentity()
        ws.cast<IWorkspaceNode>().removed.Add <| fun() -> this.onWorkspaceRemoved(ws)
        _workspaces.Add(ws)
        this.saveSettings()
        // Reading the list again after a shortcut's save is no new workspace to open up.
        if not loading then workspaceAddedEvt.Trigger(ws)
         
    /// `added` is told the workspace once it is saved.
    member this.create(?added:Workspace -> unit, ?groups:int list, ?name:string,
                       ?validateGroup:(int * IntPtr list -> bool), ?rejected:(unit -> unit)) =
        if not readOnly && not creating then
            creating <- true
            try
                let selected=groups |> Option.map Set.ofList
                this.createWorkspace(false,true,selected,validateGroup,fun ws ->
                    creating <- false
                    let incomplete = validateGroup.IsSome && (selected |> Option.exists(fun tokens -> ws.groups.count<>tokens.Count))
                    if incomplete then rejected |> Option.iter(fun notify -> notify())
                    elif not readOnly then
                        name |> Option.iter(fun value -> if String.IsNullOrWhiteSpace value then invalidArg "name" "Workspace name required" else ws.name <- value.Trim())
                        this.addWorkspace(ws)
                        this.confirmCatalog()
                        for item in ws.groups.list do
                            let group = item :?> WorkspaceGroup
                            for item in group.windows.list do
                                let slot = item :?> WorkspaceWindow
                                WorkspaceRuntime.stamp slot.capturedHwnd |> Option.iter(fun observation ->
                                    if WorkspaceRuntime.claim({workspace=ws.workspaceId.Value;slot=slot.slotId.Value},group.groupId.Value,observation) then
                                        Services.desktop.groups.list |> List.tryFind(fun live -> live.windows.list |> List.contains slot.capturedHwnd)
                                        |> Option.iter(fun live -> WorkspaceRuntime.registry.Reserve((live :?> GroupInfo).group.groupToken,ws.workspaceId.Value,group.groupId.Value)))
                        this.markUsed ws
                        added |> Option.iter(fun f -> f ws))
            with _ ->
                creating <- false
                reraise()

    /// The restore shortcut brings back the workspace last saved or restored, by its name.
    member private this.markUsed(ws:Workspace) =
        let root = Services.settings.root
        root.setString("lastWorkspace",ws.name)
        Services.settings.root <- root

    /// The workspace last saved or restored; the newest one when that one is gone or renamed.
    member this.lastUsed : Workspace option =
        let name = Services.settings.root.getString("lastWorkspace")
        let named = name |> Option.bind(fun name -> this.workspaces.tryFind(fun ws -> ws.name=name))
        named |> Option.orElse(List.tryLast this.workspaces.list)

    /// What restoring the last used workspace did, or None when none is saved.
    member this.restoreLast() =
        this.lastUsed |> Option.map(fun ws ->
            this.markUsed ws
            this.restoreWorkspace ws)

    /// What restoring the workspace of that name did, or None when there is none.
    member this.restoreNamed(name:string) =
        this.workspaces.tryFind(fun ws -> ws.name=name) |> Option.map(fun ws ->
            this.markUsed ws
            this.restoreWorkspace ws)

    member private this.named(name:string) : Workspace =
        let matches = this.workspaces.list |> List.filter(fun ws ->
            ws.name=name || (ws.workspaceId |> Option.exists(fun (WorkspaceId id) -> String.Equals(id.ToString("D"),name,StringComparison.OrdinalIgnoreCase))))
        match matches with [ws] when ws.workspaceId.IsSome -> ws | _ -> invalidArg "name" "Workspace name must identify exactly one named workspace"

    member private this.confirmCatalog() : unit =
        match Services.settings with
        | :? IWorkspaceCatalogSettings as settings when settings.flushWorkspace() -> ()
        | _ -> invalidOp "Confirmed durable settings required"

    member this.slotContext(slotId:SlotId) =
        this.workspaces.list |> List.pick(fun ws ->
            ws.groups.list |> List.tryPick(fun item ->
                let group = item :?> WorkspaceGroup
                group.windows.list |> List.tryPick(fun item ->
                    let slot = item :?> WorkspaceWindow
                    if slot.slotId=Some slotId then Some(ws,group,slot) else None)))

    member _.groupEdits(ws:Workspace) =
        ws.groups.list |> List.map(fun item ->
            let group = item :?> WorkspaceGroup
            { groupId=group.groupId; name=group.name
              slots=group.windows.list |> List.choose(fun item -> (item :?> WorkspaceWindow).slotId) })

    /// Applies an edit to the saved definition itself. It never reads or rearranges the live
    /// desktop: closed slots, their unknown JSON and their stable identities remain editable.
    member this.rearrangeGroups(ws:Workspace,edits:WorkspaceGroupEdit list) =
        if readOnly || ws.workspaceId.IsNone || not(this.workspaces.list |> List.exists(fun value -> obj.ReferenceEquals(value,ws))) then
            invalidOp "Workspace is unavailable for editing"
        if WorkspaceRuntime.operationActive ws.workspaceId.Value then invalidOp "Workspace operation already active"
        if edits.IsEmpty || edits |> List.exists(fun edit -> edit.slots.IsEmpty || String.IsNullOrWhiteSpace edit.name) then
            invalidArg "edits" "Each saved group needs a name and at least one window"
        let ids = edits |> List.collect(fun edit -> edit.slots)
        let expected =
            ws.groups.list |> List.collect(fun item ->
                (item :?> WorkspaceGroup).windows.list |> List.choose(fun item -> (item :?> WorkspaceWindow).slotId))
        if ids.Length<>(List.distinct ids |> List.length) || Set.ofList ids<>Set.ofList expected then
            invalidArg "edits" "Every saved window must occur exactly once"
        let groupIds = edits |> List.choose(fun edit -> edit.groupId)
        if groupIds.Length<>(List.distinct groupIds |> List.length) then invalidArg "edits" "A saved group cannot occur twice"
        let existing =
            ws.groups.list |> List.map(fun item ->
                let group=item :?> WorkspaceGroup
                group.groupId.Value,group) |> Map.ofList
        if groupIds |> List.exists(fun id -> not(existing.ContainsKey id)) then invalidArg "edits" "Unknown saved group"
        let slots =
            ws.groups.list |> List.collect(fun item ->
                let group=item :?> WorkspaceGroup
                group.windows.list |> List.map(fun item ->
                    let slot=item :?> WorkspaceWindow
                    slot.slotId.Value,(group,slot))) |> Map.ofList
        let clone (slot:WorkspaceWindow) = WorkspaceWindow.deserialize(slot.serialize())
        let changed = edits |> List.map(fun edit ->
            let group =
                match edit.groupId with
                | Some id -> existing.[id]
                | None ->
                    let source,_ = slots.[edit.slots.Head]
                    let created=WorkspaceGroup(name=edit.name.Trim(),placement=source.placement)
                    created.ensureIdentity()
                    created
            group.name <- edit.name.Trim()
            let windows = edit.slots |> List.mapi(fun index id ->
                let _,slot=slots.[id]
                let copy=clone slot
                copy.zorder <- index
                copy)
            group.replaceWindows windows
            group)
        ws.replaceGroups changed
        this.saveSettings()
        this.confirmCatalog()

    member this.setLaunchTarget(slotId:SlotId,executable:string,title:string,target:WorkspaceLaunchTarget) =
        let ws,_,slot = this.slotContext slotId
        if readOnly || WorkspaceRuntime.operationActive ws.workspaceId.Value then invalidOp "Workspace is unavailable for editing"
        if not(Path.IsPathRooted executable) || String.IsNullOrWhiteSpace title then invalidArg "target" "Executable path and expected title required"
        WorkspaceTargets.absolutePath executable |> ignore
        if target.workingDirectory<>"" then WorkspaceTargets.absolutePath target.workingDirectory |> ignore
        WorkspaceTargets.validate target
        if not suppliedLaunchAdapter then WorkspaceTargets.validateProgram executable target
        slot.processPath <- executable
        slot.title <- title
        slot.launchTarget <- Some target
        this.saveSettings()
        this.confirmCatalog()

    /// Explicit observations from the picker, not captions, authorize addition of new slots.
    member this.addSlotsNamed(name:string,groupId:GroupId option,selected:WorkspaceWindowInstance list) =
        let ws = this.named name
        if readOnly || WorkspaceRuntime.operationActive ws.workspaceId.Value then invalidOp "Workspace is unavailable for editing"
        if selected.IsEmpty || (selected |> List.map(fun value -> value.hwnd) |> List.distinct).Length<>selected.Length then invalidArg "selected" "Select distinct application windows"
        let available = Set.ofList(candidates())
        for window in selected do
            if not(available.Contains window.hwnd) || WorkspaceRuntime.observe window.hwnd<>Some window ||
               (WorkspaceRuntime.registry.Owner window.hwnd).IsSome || WorkspaceRuntime.unresolved window.hwnd then invalidOp "Selected window is unavailable or already assigned"
        this.confirmCatalog()
        let destination =
            match groupId with
            | Some id -> ws.groups.list |> List.map(fun item -> item :?> WorkspaceGroup) |> List.find(fun group -> group.groupId=Some id)
            | None -> WorkspaceGroup(name="Group "+string(ws.groups.count+1),placement=(os.windowFromHwnd selected.Head.hwnd).placement)
        let highest = destination.windows.list |> List.fold(fun value item -> max value (item :?> WorkspaceWindow).zorder) -1
        if int64 highest + int64 selected.Length > int64 Int32.MaxValue then invalidOp "No remaining window order values in this group"
        let added = selected |> List.mapi(fun index observed ->
            let window = os.windowFromHwnd observed.hwnd
            let slot = WorkspaceWindow(name=window.pid.exeName,title=window.text,processPath=window.pid.processPath,
                                       matchType=WorkspaceWindowTitleMatchType.ExactMatch,zorder=highest+1+index)
            slot.launchTarget <- captureTarget observed.hwnd
            slot.ensureIdentity()
            destination.addWindow slot
            slot,observed)
        destination.ensureIdentity()
        if groupId.IsNone then ws.addGroup destination
        this.saveSettings()
        this.confirmCatalog()
        for slot,window in added do
            if not(WorkspaceRuntime.claim({workspace=ws.workspaceId.Value;slot=slot.slotId.Value},destination.groupId.Value,window)) then
                invalidOp "Slot saved but live membership could not be confirmed"
        let (WorkspaceId id) = ws.workspaceId.Value
        this.restoreOwnedNamed(id.ToString("D"))

    /// Explicit user selection; never infer ownership from a title or executable.
    member this.bindNamed(name:string,slotId:SlotId,hwnd:IntPtr,?expected:WorkspaceWindowInstance) =
        let ws = this.named name
        if readOnly || catalogRevision<>Some(WorkspaceDocument.fingerprint((WorkspaceCatalogAccess.get Services.settings).Read())) then invalidOp "Stale or read-only workspace catalog"
        if not(candidates() |> List.contains hwnd) then invalidArg "hwnd" "Select an application window"
        if WorkspaceRuntime.operationActive ws.workspaceId.Value then invalidOp "Workspace operation already active"
        let boundWorkspace,group,slot = this.slotContext slotId
        if not(obj.ReferenceEquals(boundWorkspace,ws)) then invalidArg "slotId" "Select a slot in this workspace"
        this.confirmCatalog()
        if expected |> Option.exists(fun value -> WorkspaceRuntime.observe hwnd<>Some value) then invalidOp "Selected window changed"
        match WorkspaceRuntime.stamp hwnd with
        | Some observation when WorkspaceRuntime.claim({workspace=ws.workspaceId.Value;slot=slotId},group.groupId.Value,observation) ->
            if slot.launchTarget.IsNone then
                slot.launchTarget <- captureTarget hwnd
                this.saveSettings()
                this.confirmCatalog()
        | _ -> invalidOp "Window or slot already belongs to another workspace"

    /// Update only live, owned slots. Closed definitions and their raw JSON/split references remain intact.
    member this.mergeNamed(name:string) =
        if readOnly then invalidOp "Workspace catalog is read-only"
        let ws = this.named name
        if not(WorkspaceRuntime.beginOperation ws.workspaceId.Value) then invalidOp "Workspace operation already active"
        try
            let updates=ResizeArray<unit -> unit>()
            let readCurrent (claim:WorkspaceMembership) read =
                let current() = WorkspaceRuntime.observe claim.window.hwnd=Some claim.window && WorkspaceRuntime.registry.Owner claim.window.hwnd=Some claim
                if not(current()) then invalidOp "Workspace membership changed during merge"
                let value=read (os.windowFromHwnd claim.window.hwnd)
                if not(current()) then invalidOp "Workspace membership changed during merge"
                value
            for item in ws.groups.list do
                let group = item :?> WorkspaceGroup
                let live = WorkspaceRuntime.registry.Snapshot ws.workspaceId.Value |> List.filter(fun claim -> claim.group=group.groupId.Value)
                for item in group.windows.list do
                    let slot = item :?> WorkspaceWindow
                    live |> List.tryFind(fun claim -> claim.slot.slot=slot.slotId.Value) |> Option.iter(fun claim ->
                        if slot.launchTarget.IsNone then
                            let title,path,target=readCurrent claim (fun window -> window.text,window.pid.processPath,captureTarget claim.window.hwnd)
                            updates.Add(fun () -> slot.title<-title;slot.processPath<-path;slot.launchTarget<-target))
                live |> List.tryHead |> Option.iter(fun claim ->
                    let placement=readCurrent claim (fun window -> window.placement)
                    updates.Add(fun () -> group.placement<-placement))
            for update in updates do update()
            this.saveSettings()
            this.confirmCatalog()
        finally WorkspaceRuntime.endOperation ws.workspaceId.Value

    /// A persisted checkpoint and one operation lock cover the entire close/open transaction.
    member this.runNamed(name:string,operation:string,complete:WorkspaceRestoreResult -> unit) =
        this.runWorkspace(this.named name,operation,complete)

    member this.openById(id:WorkspaceId,complete:WorkspaceRestoreResult -> unit) =
        match this.workspaces.list |> List.filter(fun ws -> ws.workspaceId=Some id) with
        | [ws] -> this.runWorkspace(ws,"open",complete)
        | _ -> invalidOp "Shortcut workspace identity is missing or ambiguous"

    /// Named definitions that cannot yet reopen every slot. Loading first backfills every
    /// target supported by a still-verifiable persisted membership.
    member this.incompleteWorkspaces =
        this.workspaces.list |> List.choose(fun ws ->
            let missing = ws.groups.list |> List.collect(fun item ->
                (item :?> WorkspaceGroup).windows.list |> List.map(fun item -> item :?> WorkspaceWindow)
                |> List.filter(fun slot -> slot.launchTarget.IsNone))
            if ws.workspaceId.IsSome && not missing.IsEmpty then Some(ws,missing) else None)

    member this.deleteNamed(name:string) =
        if readOnly then invalidOp "Workspace catalog is read-only"
        let ws=this.named name
        _workspaces.Remove(ws) |> ignore
        this.saveSettings()
        this.confirmCatalog()

    member private this.runWorkspace(ws:Workspace,operation:string,complete:WorkspaceRestoreResult -> unit) =
        if not(List.contains operation ["open";"close";"restart"]) then invalidArg "operation" "Unknown workspace operation"
        if readOnly then invalidOp "Workspace catalog is read-only"
        let workspace = ws.workspaceId.Value
        if not(WorkspaceRuntime.beginOperation workspace) then invalidOp "Workspace operation already active"
        let mutable finished = false
        let mutable suspended = false
        let operationReceipts = HashSet<SlotId>()
        let cleanup() =
            for slot in operationReceipts do
                receipts.Remove slot |> ignore
                launchProfiles.Remove slot |> ignore
            WorkspaceRuntime.endOperation workspace
            if suspended then
                suspended <- false
                Services.program.resumeTabMonitoring()
        let mutable latest = WorkspaceRestoreResult.Of(ws.name,0,[],[])
        let finish (result:WorkspaceRestoreResult) =
            if not finished then
                finished <- true
                cleanup()
                complete result
        let stable() =
            let current = (WorkspaceCatalogAccess.get Services.settings).Read() |> WorkspaceDocument.fingerprint
            catalogRevision=Some current
        let slots = ws.groups.list |> List.collect(fun item -> (item :?> WorkspaceGroup).windows.list |> List.map(fun item -> item :?> WorkspaceWindow))
        let targetFailure (slot:WorkspaceWindow) =
            let label =
                if String.IsNullOrWhiteSpace slot.title || String.Equals(slot.name,slot.title,StringComparison.OrdinalIgnoreCase) then slot.name
                else slot.name+" — "+slot.title
            tr (Strings.Workspaces.specificTargetRequired (operation="restart") label)
        let incompleteResult (missing:WorkspaceWindow list) =
            {latest with pending=[];missing=[];failed=latest.failed@(missing |> List.map(fun slot -> slot.name,targetFailure slot))}
        let validateTarget (slot:WorkspaceWindow) =
            let target = slot.launchTarget |> Option.defaultWith(fun () -> invalidOp (targetFailure slot))
            WorkspaceTargets.absolutePath slot.processPath |> ignore
            if target.workingDirectory<>"" then WorkspaceTargets.absolutePath target.workingDirectory |> ignore
            WorkspaceTargets.validate target
            if not suppliedLaunchAdapter then WorkspaceTargets.validateProgram slot.processPath target
            if String.IsNullOrWhiteSpace slot.title || not(Path.IsPathRooted slot.processPath) || not(File.Exists slot.processPath) then invalidOp "Specific launch executable/title unavailable"
            if target.workingDirectory<>"" && not(Directory.Exists target.workingDirectory) then invalidOp "Launch working directory unavailable"
            match WorkspaceTargets.codexThreadId target with
            | Some _ ->
                let configuredImage=Bemo.Win32.WorkspaceProfilePath.ResolveFile slot.processPath
                let relevant = WorkspaceRuntime.currentCandidates WorkspaceRuntime.observe (candidates()) |> List.filter(fun (hwnd,_) ->
                    try
                        let image=(os.windowFromHwnd(hwnd).pid.processPath)
                        String.Equals(Bemo.Win32.WorkspaceProfilePath.ResolveFile image,configuredImage,StringComparison.OrdinalIgnoreCase) || codexWindowImage image
                    with error -> raise(InvalidOperationException("Cannot verify a possible Codex desktop window",error)))
                let ownedByThisWorkspace = relevant |> List.forall(fun (hwnd,_) ->
                    WorkspaceRuntime.registry.Owner hwnd |> Option.exists(fun claim -> claim.slot.workspace=workspace))
                if not relevant.IsEmpty && not(operation="restart" && ownedByThisWorkspace) then
                    invalidOp "Codex thread open is blocked while another Codex window could be reused"
            | None -> ()
            match WorkspaceTargets.isolatedProfile target with
            | None -> ()
            | Some profile ->
                let physical = Bemo.Win32.WorkspaceProfilePath.ObserveDirectory profile
                let same candidate = physical.SameAs(Bemo.Win32.WorkspaceProfilePath.ObserveDirectory candidate)
                for other in this.workspaces.list do
                    if other.workspaceId<>ws.workspaceId then
                        for item in other.groups.list do
                            for item in (item :?> WorkspaceGroup).windows.list do
                                let otherSlot = item :?> WorkspaceWindow
                                if otherSlot.launchTarget |> Option.bind WorkspaceTargets.isolatedProfile |> Option.exists same then
                                    invalidOp "The isolated profile is shared by another named workspace"
                let executable = Bemo.Win32.WorkspaceProfilePath.ResolveFile slot.processPath
                let current = WorkspaceRuntime.currentCandidates WorkspaceRuntime.observe (candidates())
                for hwnd,before in current do
                    let owner = WorkspaceRuntime.registry.Owner hwnd
                    if not(owner |> Option.exists(fun claim -> claim.slot.workspace=workspace)) then
                        let mutable pid=0
                        let mutable relation="unknown-image"
                        let mutable readState="not-read"
                        let mutable reason="candidate-identity-unavailable"
                        let block value = reason<-value; invalidOp value
                        try
                            pid<-before.pid
                            let candidate = os.windowFromHwnd hwnd
                            let image=candidate.pid.processImage
                            readState<-image.Status
                            if isNull image.Image then block "candidate-image-unavailable"
                            if image.ProcessStartedUtcTicks<>before.processStarted then block "candidate-image-changed"
                            let candidateExecutable = Bemo.Win32.WorkspaceProfilePath.ResolveFile image.LookupPath
                            let sameFile=String.Equals(executable,candidateExecutable,StringComparison.OrdinalIgnoreCase)
                            let related=WorkspaceTargets.mayShareProfile slot.processPath image.LookupPath sameFile
                            relation<-if sameFile then "same-image" elif related then "related-family" else "different-image-unconfirmed-context"
                            let args =
                                match suppliedIdentityArguments,readProfileContext with
                                | Some read,None -> readState<-"injected";read hwnd
                                | _ ->
                                    let observed=match readProfileContext with Some read -> read hwnd | None -> ProcessCommandLine.ReadObserved pid
                                    readState<-observed.Status
                                    if observed.CommandLine<>null && observed.ProcessStartedUtcTicks<>before.processStarted then block "process-identity-changed"
                                    if owner.IsNone && not related && observed.Status="provider-command-unavailable" &&
                                       ProcessCommandLine.ConfirmsImageOnly(pid,before.processStarted,image.Image) then
                                        readState<-"kernel-image-only"
                                        [image.Image]
                                    else WorkspaceTargets.arguments observed.CommandLine
                            if WorkspaceRuntime.observe hwnd<>Some before || Bemo.Win32.WorkspaceProfilePath.ResolveFile image.LookupPath<>candidateExecutable then block "candidate-changed"
                            reason<-"invalid-profile-context"
                            let witnessedProfile =
                                match owner with
                                | Some claim when args.IsEmpty && readState="provider-command-unavailable" && claim.window=before ->
                                    match WorkspaceRuntime.registry.Profile claim with
                                    | Some witness when witness.imageId=candidateExecutable &&
                                                        witness.directory.IsSameExistingDirectory(Bemo.Win32.WorkspaceProfilePath.ObserveDirectory witness.path) ->
                                        Some (physical.SameAs witness.directory)
                                    | _ -> None
                                | _ -> None
                            let collision = witnessedProfile |> Option.map Ok |> Option.defaultWith(fun () ->
                                let evidence = WorkspaceTargets.profileEvidence related args
                                let evidence =
                                    if related && WorkspaceTargets.isChromeExecutable slot.processPath && chromePolicyConfigured() then
                                        Result.Error "chrome-profile-policy-unverifiable"
                                    else
                                        match evidence with
                                        | Result.Error "related-implicit-profile" when WorkspaceTargets.isVsCodeExecutable image.LookupPath ->
                                            let environment = readProcessEnvironment pid
                                            readState<-readState+"+"+environment.Status
                                            match WorkspaceTargets.implicitVsCodeProfile image.LookupPath environment with
                                            | Result.Ok path when environment.ProcessStartedUtcTicks<>before.processStarted -> Result.Error "process-identity-changed"
                                            | result -> result |> Result.map Some
                                        | Result.Error "related-implicit-profile" when WorkspaceTargets.isChromeExecutable image.LookupPath ->
                                            let environment = readProcessEnvironment pid
                                            readState<-readState+"+"+environment.Status
                                            match WorkspaceTargets.implicitChromeProfile false image.LookupPath environment with
                                            | Result.Ok path when environment.ProcessStartedUtcTicks<>before.processStarted -> Result.Error "process-identity-changed"
                                            | result -> result |> Result.map Some
                                        | other -> other
                                evidence |> Result.map (Option.exists same))
                            match collision with
                            | Result.Error why -> block why
                            | Result.Ok true -> block "shared-profile"
                            | Result.Ok _ -> ()
                        with _ ->
                            let diagnostic=sprintf "Profile preflight blocked: hwnd=0x%X pid=%d relation=%s read=%s reason=%s" (hwnd.ToInt64()) pid relation readState reason
                            DebugLog.write diagnostic
                            invalidOp diagnostic

        let mutable prepared = false
        let checkpoint phase =
            let root = Services.settings.root
            let checkpoints = match root.["workspaceRuntimeCheckpoints"] with
                              | null -> JObject()
                              | :? JObject as value -> value
                              | _ -> invalidOp "Invalid workspace checkpoint store"
            let value = JObject()
            value.setString("operation",operation)
            value.setString("phase",phase)
            value.["workspace"] <- ws.serialize()
            let (WorkspaceId id) = workspace
            checkpoints.[id.ToString("D")] <- value
            root.["workspaceRuntimeCheckpoints"] <- checkpoints
            Services.settings.root <- root
            match Services.settings with
            | :? IWorkspaceCatalogSettings as settings when settings.flushWorkspace() -> prepared <- phase="prepared"
            | _ -> invalidOp "Workspace checkpoint requires confirmed durable settings"
        let failureDetail message =
            try
                if prepared && stable() then checkpoint "incomplete"
                message
            with error -> message+"; "+error.Message
        let fail message = finish {latest with failed=latest.failed@[(ws.name,failureDetail message)]}
        let startOpen() =
            latest <- this.restoreWorkspace(ws,strict=true)
            let pending = latest.pending |> List.map snd
            let incomplete = pending |> List.filter(fun slot -> slot.launchTarget.IsNone)
            // Complete preflight before any singleton application can be contacted.
            if not incomplete.IsEmpty then
                checkpoint "incomplete"
                finish (incompleteResult incomplete)
            elif (pending |> List.filter(fun slot -> slot.launchTarget |> Option.bind WorkspaceTargets.codexThreadId |> Option.isSome)).Length>1 then
                invalidOp "More than one missing Codex thread cannot be opened without explicit window targeting"
            else
              pending |> List.iter validateTarget
              for slot in pending do
                try
                    if not(stable()) then invalidOp "Workspace changed before launch"
                    validateTarget slot
                    let before = candidates() |> List.map(fun hwnd -> hwnd,WorkspaceRuntime.observe hwnd)
                    let profile = slot.launchTarget |> Option.bind WorkspaceTargets.isolatedProfile |> Option.map(fun path ->
                        {path=path;directory=Bemo.Win32.WorkspaceProfilePath.ObserveDirectory path;imageId=Bemo.Win32.WorkspaceProfilePath.ResolveFile slot.processPath})
                    let rawReceipt = launchSlot slot
                    match rawReceipt with
                    | WindowLaunch observed when observed.hwnd=IntPtr.Zero || observed.pid<=0 || observed.processStarted<=0L || observed.generation<=0L -> invalidOp "Launch adapter returned an invalid window observation"
                    | WindowLaunch observed when before |> List.exists(fun (hwnd,_) -> hwnd=observed.hwnd) -> invalidOp "Launch adapter returned a pre-existing window"
                    | ProcessLaunch(pid,started) when before |> List.exists(fun (_,window) -> window |> Option.exists(fun window -> window.pid=pid && window.processStarted=started)) -> invalidOp "Launch reused a pre-existing process"
                    | ProcessLaunch(pid,started) when pid<=0 || started<=0L -> invalidOp "Invalid launch process observation"
                    | ProfileProcessLaunch _ -> invalidOp "Profile-family receipts are created only by the verified Chrome adapter"
                    | TerminalLaunch title when not(WorkspaceTargets.isTerminalLauncher slot.processPath) || String.IsNullOrWhiteSpace title -> invalidOp "Invalid Windows Terminal launch receipt"
                    | TerminalWindowLaunch _ -> invalidOp "Terminal window receipts are created only by the verified Windows Terminal adapter"
                    | CodexThreadRequest thread when WorkspaceTargets.codexThreadId slot.launchTarget.Value<>Some thread -> invalidOp "Invalid Codex thread launch receipt"
                    | CodexThreadLaunch _ -> invalidOp "Codex thread window receipts are created only by the verified deep-link adapter"
                    | ExplorerRequest folder when WorkspaceTargets.explorerFolder slot.processPath slot.launchTarget.Value<>Some folder -> invalidOp "Invalid Explorer folder launch receipt"
                    | ExplorerWindowLaunch _ -> invalidOp "Explorer window receipts are created only by the verified folder adapter"
                    | ShortcutRequest shortcut when WorkspaceTargets.shortcutPath slot.launchTarget.Value<>Some shortcut -> invalidOp "Invalid Windows shortcut launch receipt"
                    | ShortcutWindowLaunch _ -> invalidOp "Shortcut window receipts are created only by the verified Shell-link adapter"
                    | _ ->
                        let receipt =
                            match rawReceipt with
                            | ProcessLaunch(_,started) when WorkspaceTargets.isChromeExecutable slot.processPath ->
                                ProfileProcessLaunch(started,before |> List.choose snd)
                            | TerminalLaunch title -> TerminalWindowLaunch(before |> List.choose snd,title)
                            | CodexThreadRequest thread -> CodexThreadLaunch(before |> List.choose snd,thread)
                            | ExplorerRequest folder -> ExplorerWindowLaunch(before |> List.choose snd,folder)
                            | ShortcutRequest shortcut -> ShortcutWindowLaunch(before |> List.choose snd,shortcut)
                            | other -> other
                        let id = slot.slotId.Value
                        receipts.[id] <- receipt
                        operationReceipts.Add id |> ignore
                        profile |> Option.iter(fun witness -> launchProfiles.[id] <- witness)
                with error -> latest <- {latest with failed=latest.failed@[(slot.name,error.Message)]}
              let deadline = now().AddSeconds 15.0
              schedule(fun () ->
                  if finished then true else
                  try
                      if not(stable()) then fail "Workspace changed during open"; true
                      else
                          let next = this.retry latest
                          latest <- latest.Then(next,[])
                          if latest.pending.IsEmpty || now()>=deadline then
                              checkpoint (if latest.pending.IsEmpty && latest.failed.IsEmpty then "completed" else "incomplete")
                              finish latest
                              true
                          else false
                  with error -> fail error.Message; true)
        try
            if not(stable()) then invalidOp "Workspace changed; reload before operating"
            let liveSlots=WorkspaceRuntime.registry.Snapshot workspace |> List.map(fun claim -> claim.slot.slot) |> Set.ofList
            let incomplete =
                if operation="restart" then slots |> List.filter(fun slot -> slot.launchTarget.IsNone)
                elif operation="open" then slots |> List.filter(fun slot -> slot.launchTarget.IsNone && not(liveSlots.Contains slot.slotId.Value))
                else []
            if not incomplete.IsEmpty then finish (incompleteResult incomplete)
            else
              if operation="restart" then
                // Validate every desired slot before closing even one window.
                if (slots |> List.filter(fun slot -> slot.launchTarget |> Option.bind WorkspaceTargets.codexThreadId |> Option.isSome)).Length>1 then
                    invalidOp "More than one Codex thread cannot be restarted without explicit window targeting"
                slots |> List.iter(fun slot ->
                    validateTarget slot
                    if not(WorkspaceTargets.automaticTarget slot.processPath slot.launchTarget.Value) then invalidOp "Restart needs a verified per-window adapter; configure or bind the opened window explicitly")
              checkpoint "prepared"
              Services.program.suspendTabMonitoring()
              suspended <- true
              if operation="open" then startOpen()
              else
                let unresolved = ResizeArray<Dynamic>()
                let saved = ws.children.map(fun group -> group,(group?windows : List2<Dynamic>))
                this.resolveOwned(ws,saved,unresolved.Add) |> ignore
                let pending = saved.list |> List.collect(fun (group,windows) -> windows.list |> List.choose(fun item ->
                    if unresolved.Contains item then Some(group,item :?> WorkspaceWindow) else None))
                latest <- {latest with ownership=Some workspace;pending=pending;missing=pending |> List.map(fun (_,slot) -> WorkspaceRestore.describe slot)}
                let live = WorkspaceRuntime.registry.Snapshot workspace
                let closing = WorkspaceCloseCheckpoint(live,WorkspaceRuntime.observe,requestClose,now().AddSeconds 15.0)
                closing.Begin()
                schedule(fun () ->
                    if finished then true else
                    try
                        if not(stable()) then fail "Workspace changed during close"; true
                        else
                            match closing.Poll(now()) with
                            | None -> false
                            | Some false -> checkpoint "aborted"; fail ("Close cancelled, blocked or observation changed; no relaunch; "+closing.Detail); true
                            | Some true ->
                                for claim in live do WorkspaceRuntime.registry.Release claim |> ignore
                                if operation="close" && not latest.pending.IsEmpty &&
                                   (WorkspaceRuntime.registry.Snapshot workspace).IsEmpty &&
                                   not(recoveryInventory() |> List.exists WorkspaceRuntime.unresolved) then
                                    // Closed definitions are retained in the catalog; they require no close request.
                                    latest <- {latest with pending=[];missing=[]}
                                checkpoint (if latest.pending.IsEmpty then "closed" else "incomplete")
                                if operation="restart" then
                                    checkpoint "prepared"
                                    startOpen()
                                else finish latest
                                true
                    with error -> fail error.Message; true)
        with error ->
            if finished then reraise()
            let detail = failureDetail error.Message
            finished <- true
            cleanup()
            if detail=error.Message then reraise() else raise(InvalidOperationException(detail,error))

    /// The windows as they are now, kept on their own as the session: written as the groups
    /// change and brought back at the next start after a sign-in, when no window is left from
    /// the last run. Apart from the saved workspaces, which are the user's.
    member private this.writeSession(ws:Workspace) =
        ws.name <- "Session"
        let root = Services.settings.root
        let session = ws.serialize()
        // A save that finds the windows as they were leaves the settings file alone.
        if not (WorkspaceModel.sameJson root.["session"] session) then
            root.["session"] <- session
            Services.settings.root <- root

    /// Whether two pieces of JSON say the same, as written.
    static member sameJson (saved:JToken) (current:JToken) =
        not (isNull saved) && saved.ToString(Formatting.None)=current.ToString(Formatting.None)

    member this.saveSession() = this.createWorkspace(false,false,None,None,this.writeSession)

    /// Written at once from the layouts last read, for an exit that cannot wait on the groups.
    member this.saveSessionNow() = this.createWorkspace(true,false,None,None,this.writeSession)

    member this.loadSession() =
        match Services.settings.root.["session"] with
        | :? JObject as saved -> WorkspaceData.readOne saved |> Option.map Workspace.deserialize
        | _ -> None

    /// Brings the session back among the windows open, and, when `launch`, starts the apps of
    /// the windows not found and tries those again; `launching` is told how many.
    member this.restoreSession(launch:bool, launching:int -> unit, complete:WorkspaceRestoreResult -> unit) =
        match this.loadSession() with
        | None -> ()
        | Some ws ->
            let tried (stage:string) (result:WorkspaceRestoreResult) =
                DebugLog.writef "Session %s: %d restored, not found %A, failed %A, to start %A" stage result.restored
                    (result.pending |> List.map(fun (_,window) -> window.name+" · "+window.title)) result.failed result.launchable
            let first = this.restoreWorkspace ws
            tried "first try" first
            if launch && not first.launchable.IsEmpty then
                launching first.launchable.Length
                WorkspaceLaunch.start first.launchable (fun failures ->
                    let second = first.Then(this.retry first,failures)
                    let again = WorkspaceRestore.startAgain second.openApps second.launches (second.pending |> List.map(fun (_,window) -> window.processPath))
                    tried "after starting apps" second
                    if again.IsEmpty then complete second
                    else
                        launching again.Length
                        let second = { second with launchable=again }
                        WorkspaceLaunch.start again (fun failures ->
                            let third = second.Then(this.retry second,failures)
                            tried "after starting apps again" third
                            complete third))
            else complete first
    
    member this.remove() =
        if not readOnly && this.selected <> null then
            this.selected?remove()
            this.saveSettings()

    member this.canRestore =
        this.selected <> null && this.selected.GetType() = typeof<Workspace>

    member this.canRestoreChanged = canRestoreChangedEvt.Publish

    /// What was restored, or None when no workspace is selected.
    member this.restore() =
        if this.canRestore then
            let ws = this.selected :?> Workspace
            this.markUsed ws
            Some(this.restoreWorkspace ws)
        else None

    /// The selected node's edit fields, or None when it cannot be edited.
    member this.beginEdit() : IEditInfo option =
        if not readOnly && this.selected <> null then Some(this.selected?beginEdit()) else None

    /// Applies an edit and saves it; throws when a field is invalid.
    member this.commitEdit(editInfo:IEditInfo) =
        editInfo.ok()
        this.saveSettings()

    member this.init() =
        this.loadSettings()

    member this.loadSettings() =
        let root = Services.settings.root
        let mutable migrationError = None
        let prepared =
            try
                let value = (WorkspaceCatalogAccess.get Services.settings).Read()
                catalogRevision <- Some(WorkspaceDocument.fingerprint value)
                value
            with error -> migrationError <- Some error.Message; root
        let workspaces,warnings,unsupported = WorkspaceData.read prepared
        let warnings = warnings @ (migrationError |> Option.toList)
        readOnly <- unsupported || migrationError.IsSome
        recovery <- if warnings.IsEmpty || isNull root.["workspaces"] then None else Some(root.["workspaces"].DeepClone())
        loading <- true
        try
            _workspaces.Clear()
            workspaces |> List.iter(fun json -> this.addWorkspace(Workspace.deserialize(json)))
        finally loading <- false
        if not readOnly then this.synchronizeMembership()
        if not readOnly then
            let mutable enriched=false
            for ws in this.workspaces.list do
                for claim in WorkspaceRuntime.registry.Snapshot ws.workspaceId.Value do
                    let _,_,slot=this.slotContext claim.slot.slot
                    if slot.launchTarget.IsNone then
                        match captureTarget claim.window.hwnd with
                        | Some target -> slot.launchTarget<-Some target; enriched<-true
                        | None -> ()
                for groupItem in ws.groups.list do
                    for slotItem in (groupItem :?> WorkspaceGroup).windows.list do
                        let slot=slotItem :?> WorkspaceWindow
                        match slot.launchTarget with
                        | Some target ->
                            match WorkspaceTargets.preferredShortcut slot.processPath target with
                            | Some preferred when preferred<>target -> slot.launchTarget<-Some preferred; enriched<-true
                            | _ -> ()
                        | None ->
                            match WorkspaceTargets.standaloneExecutable slot.processPath with
                            | Some target -> slot.launchTarget<-Some target; enriched<-true
                            | None -> ()
            if enriched then this.saveSettings(); this.confirmCatalog()
        if not warnings.IsEmpty then
            Alert.show AlertKind.Warning (tr Strings.Workspaces.dataWarnings) (String.concat "\n" (warnings |> List.truncate 8))

    member this.saveSettings() =
        if not loading && not readOnly then
            let catalog = WorkspaceCatalogAccess.get Services.settings
            let expected = catalogRevision |> Option.defaultWith(fun () -> WorkspaceDocument.fingerprint(catalog.Read()))
            for ws in this.workspaces.list do ws.ensureIdentity()
            let ticket = catalog.Save(expected,this.workspaces.map(fun ws -> ws.serialize()).list)
            lastSave <- Some ticket
            catalogRevision <- Some ticket.Revision
            this.synchronizeMembership()
            savedEvt.Trigger this


    member this.onWorkspaceRemoved(ws) =
        _workspaces.Remove(ws).ignore
        this.saveSettings()
