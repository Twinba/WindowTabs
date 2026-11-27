#r "System.Drawing"
#r "System.Windows.Forms"
#r "Debug/Win32.dll"
#r "Debug/WindowTabs.exe"
open System
open System.IO
open Bemo
open Bemo.Json

let mutable assertions = 0
let check condition message =
    assertions <- assertions+1
    if not condition then failwith message
let rejects action message =
    let mutable rejected = false
    try action() with _ -> rejected <- true
    check rejected message
let encode (token:JToken) = token.ToString(Formatting.None)
let fixture() = JObject.ParseStrict """{
  "workspaceSchemaVersion":3,"session":{"name":"Session","groups":[]},"theme":"old","vendor.root":{"x":1},
  "workspaces":[{"name":"W-C","vendor.workspace":true,"groups":[
    {"name":"empty","vendor.empty":42},
    {"name":"C","placement":{"x":100,"y":100,"width":800,"height":600,"vendor.frame":"keep"},
     "tabLayout":{"position":"Horizontal","vendor.layout":[1,2]},
     "windows":[{"title":"Same","vendor.slot":{"x":1}},{"title":"Same","vendor.slot":{"x":2}}],
     "split":{"frame":{"x":100,"y":100,"width":800,"height":600,"vendor.frame":true},"vendor.split":7,
              "panes":[{"window":0,"levels":["L"],"ratios":[0.5],"vendor.pane":"first"},
                       {"window":1,"levels":["R"],"ratios":[0.5],"vendor.pane":"second"}]}}
  ]}]}"""
let catalog root = WorkspaceDocument.objects root "workspaces"
let groups root = WorkspaceDocument.objects (catalog root).Head "groups"
let group root = (groups root).[1]
let slots root = WorkspaceDocument.objects (group root) "windows"
let prepare root = WorkspaceDocument.prepare Guid.NewGuid root

let migration() =
    let source = fixture()
    let original = encode source
    let migrated = prepare source
    check (encode source=original) "Migration changed input"
    check (WorkspaceDocument.schema migrated=4) "Migration did not produce v4"
    check ((groups migrated).Length=2 && (slots migrated).Length=2) "Migration lost empty group or closed slots"
    check (WorkspaceDocument.id (groups migrated).Head "groupId"<>Guid.Empty) "Empty group has no identity"
    check (isNull (groups migrated).Head.["windows"] && isNull (slots migrated).Head.["processPath"]) "Migration materialized legacy defaults"
    check (encode migrated.["session"]=encode source.["session"]) "Migration changed session"
    check (encode(prepare migrated)=encode migrated) "Repeated migration changed data"
    let panes = WorkspaceDocument.objects ((group migrated).["split"] :?> JObject) "panes"
    check (WorkspaceDocument.id panes.Head "slotId"=WorkspaceDocument.id (slots migrated).Head "slotId") "Pane references wrong slot"
    for key in ["workspaceId";"groupId";"slotId"] do
        let damaged = WorkspaceDocument.clone migrated
        let targets = if key="workspaceId" then catalog damaged elif key="groupId" then groups damaged else slots damaged
        targets.Head.[key] <- JValue(Guid.Empty.ToString())
        rejects (fun () -> prepare damaged |> ignore) ("Empty "+key+" accepted")
        targets.Head.Remove(key) |> ignore
        rejects (fun () -> prepare damaged |> ignore) ("Missing v4 "+key+" repaired silently")
    for key in ["groupId";"slotId"] do
        let duplicate = WorkspaceDocument.clone migrated
        let nodes = if key="groupId" then groups duplicate else slots duplicate
        nodes.[1].[key] <- nodes.Head.[key].DeepClone()
        rejects (fun () -> prepare duplicate |> ignore) ("Duplicate "+key+" accepted")
    let duplicate = WorkspaceDocument.clone migrated
    (duplicate.["workspaces"] :?> JArray).Add((catalog duplicate).Head.DeepClone())
    rejects (fun () -> prepare duplicate |> ignore) "Duplicate WorkspaceIds accepted"
    for index in [-1;2] do
        let damaged = fixture()
        damaged.["workspaces"].[0].["groups"].[1].["split"].["panes"].[0].["window"] <- JValue(index)
        rejects (fun () -> prepare damaged |> ignore) "Out-of-range split index migrated"
    let duplicatePane = fixture()
    duplicatePane.["workspaces"].[0].["groups"].[1].["split"].["panes"].[1].["window"] <- JValue(0)
    rejects (fun () -> prepare duplicatePane |> ignore) "Duplicate split index migrated"
    let mismatch = WorkspaceDocument.clone migrated
    mismatch.["workspaces"].[0].["groups"].[1].["split"].["panes"].[0].["slotId"] <- (slots mismatch).[1].["slotId"].DeepClone()
    rejects (fun () -> prepare mismatch |> ignore) "Inconsistent v4 split repaired silently"
    rejects (fun () -> WorkspaceDocument.validateImport(encode mismatch) |> ignore) "Import replaced settings with an inconsistent split"
    rejects (fun () -> WorkspaceDocument.validateImport(encode duplicate) |> ignore) "Import replaced settings with colliding IDs"
    check (encode(WorkspaceDocument.validateImport original)=original) "Import validation modified the legacy document"
    let copied = WorkspaceDocument.copy (catalog migrated).Head
    check (WorkspaceDocument.id copied "workspaceId"<>WorkspaceDocument.id (catalog migrated).Head "workspaceId") "Copy retained identity"
    let copySlots = WorkspaceDocument.objects (WorkspaceDocument.objects copied "groups").[1] "windows"
    check (WorkspaceDocument.id copySlots.Head "slotId"<>WorkspaceDocument.id (slots migrated).Head "slotId") "Copy retained SlotId"
    for text in ["{\"workspaces\":[],\"workspaces\":[]}";"{\"workspaceSchemaVersion\":3,\"workspaceSchemaVersion\":4}";
                 "{\"x\":{\"slotId\":\"a\",\"slotId\":\"b\"}}";"{\"x\":1,\"\\u0078\":2}"] do
        rejects (fun () -> WorkspaceDocument.parse text |> ignore) "Strict parse accepted duplicate JSON keys"
    check (JObject.Parse("{\"x\":1,\"x\":2}").["x"].Value<int>()=2) "Legacy parser changed"
    for version in [0;5;999] do
        let future = fixture()
        future.["workspaceSchemaVersion"] <- JValue(version)
        rejects (fun () -> prepare future |> ignore) "Unsupported schema migrated"
    for field in ["name";"processPath";"zorder"] do
        let damaged = fixture()
        (slots damaged).Head.[field] <- JObject()
        rejects (fun () -> prepare damaged |> ignore) ("Malformed slot "+field+" exposed to the model")
    let damagedGroup = fixture()
    (group damagedGroup).["name"] <- JValue(123)
    rejects (fun () -> prepare damagedGroup |> ignore) "Malformed group name migrated"
    let badLayout = fixture()
    (group badLayout).["tabLayout"].["iconsOnly"] <- JValue("yes")
    rejects (fun () -> prepare badLayout |> ignore) "Malformed layout flag migrated"

let roundTrip() =
    let migrated = prepare(fixture())
    let raw = (catalog migrated).Head
    let model = Workspace.deserialize raw
    check (encode(model.serialize())=encode raw) "Round trip lost metadata, absent defaults or empty groups"
    model.name <- "Renamed C"
    let renamed = model.serialize()
    check (WorkspaceDocument.id renamed "workspaceId"=WorkspaceDocument.id raw "workspaceId") "Rename changed identity"
    check (renamed.["vendor.workspace"].Value<bool>()) "Rename lost metadata"
    let group = model.groups.head :?> WorkspaceGroup
    let first,second = group.windows.list.[0],group.windows.list.[1]
    group.removeWindow first
    group.addWindow first
    let reordered = model.serialize()
    let active = (WorkspaceDocument.objects reordered "groups").[1]
    let panes = WorkspaceDocument.objects (active.["split"] :?> JObject) "panes"
    check (panes.Head.["window"].Value<int>()=1 && panes.[1].["window"].Value<int>()=0) "Split indices did not follow SlotIds"
    check (panes.Head.["vendor.pane"].Value<string>()="first" && panes.[1].["vendor.pane"].Value<string>()="second") "Pane metadata moved to another slot"
    check (active.["placement"].["vendor.frame"].Value<string>()="keep" && active.["tabLayout"].["vendor.layout"].[1].Value<int>()=2) "Nested metadata lost"
    prepare (JObject(JProperty("workspaceSchemaVersion",4),JProperty("workspaces",JArray(reordered)))) |> ignore
    check (group.windows.count=2) "Document save removed unbound slots"
    group.removeWindow second
    check (isNull (group.serialize()).["split"]) "Deleting pane left one-pane split"
    let session = Workspace(name="Session")
    let sessionGroup = WorkspaceGroup(name="session",placement=group.placement)
    let window = WorkspaceWindow()
    window.name <- "App"
    window.title <- "Title"
    window.matchType <- WorkspaceWindowTitleMatchType.ExactMatch
    window.zorder <- 0
    sessionGroup.addWindow window
    session.addGroup sessionGroup
    let savedSession = session.serialize()
    check (isNull savedSession.["workspaceId"] && isNull savedSession.["groups"].[0].["groupId"] && isNull savedSession.["groups"].[0].["windows"].[0].["slotId"]) "Session generated named IDs"
    check ((WorkspaceData.readOne savedSession).IsSome) "Session v3 no longer reads"

let coalescedWrites() =
    let mutable text = encode(fixture())
    let mutable backups = []
    let store = WorkspaceCatalogStore((fun () -> text),(fun root -> text <- encode root),(fun raw -> backups <- raw::backups))
    let first,second = store.Read(),store.Read()
    check (WorkspaceDocument.fingerprint first=WorkspaceDocument.fingerprint second) "Readers generated different tentative IDs"
    check (WorkspaceDocument.schema(WorkspaceDocument.parse text)=3 && backups.IsEmpty) "Read persisted migration"
    let current = WorkspaceDocument.parse text
    current.["theme"] <- JValue("new")
    text <- encode current
    let ticket = store.Save(WorkspaceDocument.fingerprint first,catalog first)
    check (ticket.State=WorkspaceSaveState.Pending && backups.Length=1) "Save marked durable before acknowledgement or failed backup"
    check ((WorkspaceDocument.parse text).["theme"].Value<string>()="new") "Commit overwrote unrelated setting"
    store.WriteFailed "locked"
    check (match ticket.State with WorkspaceSaveState.Failed _ -> true | _ -> false) "Write failure invisible"
    check (WorkspaceDocument.fingerprint(store.Read())=ticket.Revision) "Retry changed tentative IDs"
    let unrelated = WorkspaceDocument.parse text
    unrelated.["theme"] <- JValue("latest")
    text <- encode unrelated
    store.Scheduled text
    store.Saved text
    check (ticket.State=WorkspaceSaveState.Committed) "Unrelated coalesced save did not acknowledge catalog"
    let before = store.Read()
    let oldTicket = store.Save(WorkspaceDocument.fingerprint before,catalog before)
    let edited = store.Read()
    (catalog edited).Head.["name"] <- JValue("Later")
    let newTicket = store.Save(WorkspaceDocument.fingerprint before,catalog edited)
    store.Scheduled text
    store.Saved text
    check (oldTicket.State=WorkspaceSaveState.Superseded && newTicket.State=WorkspaceSaveState.Committed) "Superseded request marked committed"
    rejects (fun () -> store.Save(WorkspaceDocument.fingerprint before,catalog before) |> ignore) "Stale model overwrote newer catalog"
    check (backups.Length=1) "Later save replaced original backup"
    let previousId = WorkspaceDocument.id (catalog(store.Read())).Head "workspaceId"
    text <- encode(fixture())
    store.Scheduled text
    check (WorkspaceDocument.id (catalog(store.Read())).Head "workspaceId"<>previousId) "Reimport of original v3 resurrected the old candidate"
    let reimported = store.Read()
    let waiting = store.Save(WorkspaceDocument.fingerprint reimported,catalog reimported)
    text <- encode(fixture())
    store.Scheduled text
    check (waiting.State=WorkspaceSaveState.Superseded) "Import did not supersede pending save"
    check (WorkspaceDocument.fingerprint(store.Read())<>waiting.Revision) "Import before acknowledgement reused pending catalog"
    let mutable refused = false
    let worker = Threading.Thread(fun () -> try store.Read() |> ignore with _ -> refused <- true)
    worker.Start()
    worker.Join()
    check refused "Catalog allowed access outside its owner thread"

let realStorage() =
    let previous = Environment.CurrentDirectory
    let directory = Path.Combine(__SOURCE_DIRECTORY__,"Debug","identity-"+Guid.NewGuid().ToString("N"))
    Directory.CreateDirectory directory |> ignore
    try
        Environment.CurrentDirectory <- directory
        let path = Path.Combine(directory,"WindowTabsSettings.json")
        let raw = (fixture()).ToString()
        File.WriteAllText(path,raw)
        // Settings registers one process-wide service, as in production. Use one instance.
        use settings = new Settings(true,saveDelay=10000)
        let root = settings.settingsJson
        root.["theme"] <- JValue("new")
        settings.settingsJson <- root
        let catalogStore = (settings :> IWorkspaceCatalogSettings).workspaceCatalog.Value
        let snapshot = catalogStore.Read()
        let ticket = catalogStore.Save(WorkspaceDocument.fingerprint snapshot,catalog snapshot)
        check (ticket.State=WorkspaceSaveState.Pending) "Real storage acknowledged before writing"
        let next = settings.settingsJson
        next.["theme"] <- JValue("coalesced")
        settings.settingsJson <- next
        check (settings.Flush() && ticket.State=WorkspaceSaveState.Committed) "Real coalesced write did not confirm catalog"
        let backups = Directory.GetFiles(directory,"*.pre-workspace-v4-*.json")
        check (backups.Length=1 && File.ReadAllText(backups.[0])=raw) "Backup did not preserve exact original text"
        check ((JObject.ParseStrict(File.ReadAllText(path))).["theme"].Value<string>()="coalesced") "Coalesced setting was overwritten"
        let edited = catalogStore.Read()
        (catalog edited).Head.["name"] <- JValue("Retry")
        let retry =
            use locked = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.None)
            let ticket = catalogStore.Save(WorkspaceDocument.fingerprint(catalogStore.Read()),catalog edited)
            check (not(settings.Flush()) && (match ticket.State with WorkspaceSaveState.Failed _ -> true | _ -> false)) "Failed real write declared durable"
            settings.clearCaches()
            check ((match ticket.State with WorkspaceSaveState.Failed _ -> true | _ -> false) && WorkspaceDocument.fingerprint(catalogStore.Read())=ticket.Revision)
                  "Reload after failed flush discarded the pending catalog or its ticket"
            ticket
        check (settings.Flush() && retry.State=WorkspaceSaveState.Committed) "Real retry did not confirm same IDs"
        let ambiguous = "{\"workspaces\":[],\"workspaces\":[],\"theme\":\"old\"}"
        File.WriteAllText(path,ambiguous)
        settings.clearCaches()
        let duplicateRoot = settings.settingsJson
        duplicateRoot.["theme"] <- JValue("new")
        rejects (fun () -> settings.settingsJson <- duplicateRoot) "Unrelated edit erased duplicate JSON keys"
        rejects (fun () -> catalogStore.Read() |> ignore) "Migration accepted normalized duplicate keys"
        check (File.ReadAllText(path)=ambiguous) "Ambiguous original was overwritten"
        // Exercise synchronous acknowledgement with the real file writer, without registering
        // another Settings service or manually completing its ticket.
        let syncPath = Path.Combine(directory,"synchronous.json")
        use fileStore = new SettingsFileStore(syncPath,0,raise)
        let synchronous = WorkspaceCatalogStore((fun () -> defaultArg (fileStore.Read()) raw),
                                               (fun root -> fileStore.Schedule(root.ToString())),fileStore.BackupWorkspace)
        fileStore.Written.Add synchronous.Saved
        fileStore.WriteFailed.Add synchronous.WriteFailed
        let pending = synchronous.Read()
        let synchronousTicket = synchronous.Save(WorkspaceDocument.fingerprint pending,catalog pending)
        check (synchronousTicket.State=WorkspaceSaveState.Committed && File.Exists(syncPath)) "Synchronous writer lost reentrant acknowledgement"
    finally Environment.CurrentDirectory <- previous

let bindings() =
    let a = {workspace=WorkspaceId(Guid.NewGuid());slot=SlotId(Guid.NewGuid())}
    let c = {workspace=WorkspaceId(Guid.NewGuid());slot=SlotId(Guid.NewGuid())}
    let registry = WorkspaceBindings("revision-1",[a;c])
    let window = {hwnd=IntPtr(101);pid=123;processStarted=10L;generation=1L}
    check (registry.TryClaim("old-revision",a,window)=WorkspaceClaim.Stale) "An obsolete plan claimed a window"
    check (registry.TryClaim("revision-1",{a with slot=SlotId(Guid.NewGuid())},window)=WorkspaceClaim.Invalid) "An unknown slot claimed a window"
    check (registry.TryClaim("revision-1",a,window)=WorkspaceClaim.Claimed && registry.TryClaim("revision-1",a,window)=WorkspaceClaim.AlreadyClaimed) "Claim not idempotent"
    check (registry.TryClaim("revision-1",c,window)=WorkspaceClaim.Conflict) "C claimed A's window"
    check (registry.TryClaim("revision-1",a,{window with hwnd=IntPtr(102)})=WorkspaceClaim.Conflict) "Slot claimed two windows"
    check (not(registry.Release(a,{window with generation=2L}))) "Stale release removed claim"
    check (registry.TryClaim("revision-1",c,{window with generation=2L})=WorkspaceClaim.Conflict) "Reused HWND bypassed claim"
    check (registry.Release(a,window) && registry.TryClaim("revision-1",c,{window with generation=2L})=WorkspaceClaim.Claimed) "Released HWND could not be claimed"
    check (registry.TryClaim("revision-1",a,{window with hwnd=IntPtr.Zero})=WorkspaceClaim.Invalid) "Incomplete identity accepted"

let targetCapture() =
    let directory=Path.Combine(__SOURCE_DIRECTORY__,"Debug","capture-"+Guid.NewGuid().ToString("N"))
    Directory.CreateDirectory directory |> ignore
    try
        let executable=Path.Combine(directory,"pythonw.exe")
        let script=Path.Combine(directory,"Mirakl Manager.pyw")
        File.WriteAllText(executable,"")
        File.WriteAllText(script,"# fixture")
        let line=String.concat " " [WorkspaceTargets.quote executable;WorkspaceTargets.quote script;"--workspace";"C"]
        let captured=WorkspaceTargets.capture executable line None
        check (captured |> Option.exists(fun target ->
            target.arguments=[script;"--workspace";"C"] && target.identityArgument=script && target.workingDirectory=directory))
            "A concrete Python resource was not captured as its reopening target"
        WorkspaceTargets.validateProgram executable captured.Value
        check ((WorkspaceTargets.capture executable (WorkspaceTargets.quote executable) None).IsNone)
            "An executable without a concrete resource became an automatic target"
        let chrome=Path.Combine(directory,"chrome.exe")
        File.WriteAllText(chrome,"")
        check ((WorkspaceTargets.capture chrome (String.concat " " [WorkspaceTargets.quote chrome;"--user-data-dir";WorkspaceTargets.quote directory]) None).IsNone)
            "A shared-profile application bypassed its verified launch adapter"
        let folder=Directory.CreateDirectory(Path.Combine(directory,"BenuFarma")).FullName
        let explorer=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe")
        let explorerTarget=WorkspaceTargets.capture explorer "" (Some folder)
        check (explorerTarget |> Option.bind(WorkspaceTargets.explorerFolder explorer)=Some folder)
            "An observed Explorer folder was not captured"
        check (explorerTarget |> Option.exists(fun target -> target.arguments=["/n";folder]))
            "Explorer capture did not require a separate new window"
        WorkspaceTargets.validateProgram explorer explorerTarget.Value
        let location=Uri(folder).AbsoluteUri
        check (Bemo.Win32.ExplorerWindowPath.PathFromLocationUrl(location)=folder)
            "Explorer's file URL did not round-trip to its filesystem folder"
        let observed={hwnd=IntPtr 90;pid=9;processStarted=8L;generation=7L}
        check (WorkspaceTargets.explorerWindowReceiptCurrent [] folder folder observed)
            "A fresh Explorer window with the requested folder was not accepted"
        check (not(WorkspaceTargets.explorerWindowReceiptCurrent [observed] folder folder observed))
            "A pre-existing Explorer window was accepted as a launch receipt"
    finally Directory.Delete(directory,true)

let main() =
    migration()
    roundTrip()
    coalescedWrites()
    realStorage()
    bindings()
    targetCapture()
    printfn "PASS: %d workspace identity/persistence assertions; registry is pure, not runtime isolation." assertions

TestInit.run main
