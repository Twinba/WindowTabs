module WorkspaceAcceptanceSupport
open System
open System.IO
open System.Security.Cryptography
open System.Runtime.InteropServices
open Microsoft.Win32.SafeHandles
open System.Text
open System.Net
open System.Net.Sockets
open Bemo
open Bemo.Json

type Target = { key:string; workspace:string; kind:string; executable:string; executableHash:string; resource:string; profile:string; title:string }
type Plan = { path:string; hash:string; runId:string; root:string; port:int; targets:Target list; blocked:string list }
let hash path = use sha = SHA256.Create() in use file = File.OpenRead path in sha.ComputeHash file |> Array.map(fun b -> b.ToString("x2")) |> String.concat ""
let inside root path =
    let root,path = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar)+string Path.DirectorySeparatorChar,Path.GetFullPath path
    if not(path.StartsWith(root,StringComparison.OrdinalIgnoreCase)) then invalidOp "Path escaped the acceptance root"
    path
[<DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)>]
extern SafeFileHandle private CreateFileW(string path,uint32 access,uint32 share,IntPtr security,uint32 disposition,uint32 flags,IntPtr template)
[<DllImport("kernel32.dll",SetLastError=true)>]
extern bool private GetFileInformationByHandle(SafeFileHandle handle,[<Out>] byte[] data)
[<DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)>]
extern uint32 private GetFinalPathNameByHandleW(SafeFileHandle handle,StringBuilder path,uint32 capacity,uint32 flags)
let proof path directory =
    Bemo.Win32.WorkspaceProfilePath.Normalize path |> ignore
    use handle=CreateFileW(path,0u,7u,IntPtr.Zero,3u,0x02200000u,IntPtr.Zero)
    if handle.IsInvalid then raise(ComponentModel.Win32Exception(Marshal.GetLastWin32Error()))
    let data=Array.zeroCreate<byte> 52
    if not(GetFileInformationByHandle(handle,data)) then raise(ComponentModel.Win32Exception(Marshal.GetLastWin32Error()))
    let attrs=BitConverter.ToUInt32(data,0)
    if attrs &&& 0x400u<>0u || (attrs &&& 0x10u<>0u)<>directory || (not directory && BitConverter.ToUInt32(data,40)<>1u) then invalidOp "Linked or unexpected acceptance object"
    let name=StringBuilder(32768)
    let count=GetFinalPathNameByHandleW(handle,name,uint32 name.Capacity,1u)
    if count=0u || count>=uint32 name.Capacity then invalidOp "Acceptance path identity unavailable"
    let id=(uint64(BitConverter.ToUInt32(data,44)) <<< 32) ||| uint64(BitConverter.ToUInt32(data,48))
    name.ToString().TrimEnd(Path.DirectorySeparatorChar).ToUpperInvariant()+":"+id.ToString("X16")
type DesktopObservation = { station:string; threadDesktop:string; inputDesktop:string; session:int; interactive:bool }
let requireInteractiveDesktop observed =
    if not observed.interactive || observed.session<=0 || observed.station<>"WinSta0" || observed.threadDesktop<>"Default" || observed.inputDesktop<>observed.threadDesktop then
        invalidOp(sprintf "DESKTOP_BLOCKED: station=%s thread=%s input=%s session=%d. Start from PowerShell on your normal Windows desktop; the plan was not consumed." observed.station observed.threadDesktop observed.inputDesktop observed.session)
[<DllImport("kernel32.dll")>]
extern uint32 private GetCurrentThreadId()
[<DllImport("user32.dll",SetLastError=true)>]
extern IntPtr private GetThreadDesktop(uint32 thread)
[<DllImport("user32.dll",SetLastError=true)>]
extern IntPtr private GetProcessWindowStation()
[<DllImport("user32.dll",SetLastError=true)>]
extern IntPtr private OpenInputDesktop(uint32 flags,bool inheritHandle,uint32 access)
[<DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)>]
extern bool private GetUserObjectInformationW(IntPtr handle,int index,StringBuilder data,int size,uint32& needed)
[<DllImport("user32.dll")>]
extern bool private CloseDesktop(IntPtr handle)
let observeDesktop() =
    let name handle =
        if handle=IntPtr.Zero then raise(ComponentModel.Win32Exception(Marshal.GetLastWin32Error()))
        let value=StringBuilder(1024)
        let mutable needed=0u
        if not(GetUserObjectInformationW(handle,2,value,value.Capacity*2,&needed)) then raise(ComponentModel.Win32Exception(Marshal.GetLastWin32Error()))
        value.ToString()
    let input=OpenInputDesktop(0u,false,1u)
    try
        {station=name(GetProcessWindowStation());threadDesktop=name(GetThreadDesktop(GetCurrentThreadId()));inputDesktop=name input
         session=Diagnostics.Process.GetCurrentProcess().SessionId;interactive=Environment.UserInteractive}
    finally if input<>IntPtr.Zero then CloseDesktop input |> ignore
/// Synthetic callers supply their observation explicitly; the real helper uses acquire.
let private markAcquired plan =
    let path=Path.Combine(plan.root,"execution.started")
    use marker=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)
    let bytes=Encoding.UTF8.GetBytes(plan.hash)
    marker.Write(bytes,0,bytes.Length);marker.Flush(true)
let acquireWithDesktop probe plan =
    requireInteractiveDesktop(probe())
    markAcquired plan
let acquire plan = acquireWithDesktop observeDesktop plan

let private bindLoopback port =
    let listener=new TcpListener(IPAddress.Loopback,port)
    try listener.Start();listener
    with _ -> listener.Stop();reraise()

/// The loopback fixture must be available before the single-use plan is consumed.
let acquireWithLoopbackWithDesktop probe plan =
    requireInteractiveDesktop(probe())
    let listener=bindLoopback plan.port
    try markAcquired plan;listener
    with _ -> listener.Stop();reraise()
let acquireWithLoopback plan = acquireWithLoopbackWithDesktop observeDesktop plan

let seedConfirmations() =
    let scope=new System.Windows.Forms.CheckBox(Text="I checked the prepared test paths and will use only these test data",AutoSize=true)
    let contents=new System.Windows.Forms.CheckBox(Text="After launch, I verified the project, document and local page in the test applications",AutoSize=true,Enabled=false)
    scope,contents
let requireSeedContents scope launchAttempted contents =
    if not scope || not launchAttempted || not contents then invalidOp "Review the prepared paths before launch, then verify contents in the opened test applications"

// Inspect metadata only. Validate a directory before enumerating its children,
// and reject alias/hardlinked files in the shared-storage branch used by Code.
let private validateSharedStorage profile =
    let rec verify (entry:FileSystemInfo) =
        let directory=entry.Attributes.HasFlag FileAttributes.Directory
        proof entry.FullName directory |> ignore
        if directory then
            for child in DirectoryInfo(entry.FullName).EnumerateFileSystemInfos() do verify child
    for entry in DirectoryInfo(profile).EnumerateFileSystemInfos("sharedStorage") do verify entry

let read path =
    proof path false |> ignore
    let raw = JObject.ParseStrict(File.ReadAllText path)
    if raw.["schema"].Value<int>()<>1 || raw.["approval"].Value<string>()<>"REQUIRED" then invalidOp "Invalid acceptance plan"
    let root = raw.["runRoot"].Value<string>() |> Path.GetFullPath
    let runId = raw.["runId"].Value<string>()
    if Guid.Parse(runId)=Guid.Empty || not(Directory.Exists root) then invalidOp "Invalid acceptance root"
    inside (Path.Combine(__SOURCE_DIRECTORY__,"Debug")) root |> ignore
    inside root path |> ignore
    let physicalRoot = Bemo.Win32.WorkspaceProfilePath.ResolveDirectory root
    let physicalDebug = Bemo.Win32.WorkspaceProfilePath.ResolveDirectory(Path.Combine(__SOURCE_DIRECTORY__,"Debug"))
    let physicalWorkspace = Bemo.Win32.WorkspaceProfilePath.ResolveDirectory(Path.GetFullPath(Path.Combine(__SOURCE_DIRECTORY__,"..","..")))
    if not(physicalDebug.StartsWith(physicalWorkspace+string Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)) then invalidOp "Debug escaped the physical project"
    if not(physicalRoot.StartsWith(physicalDebug+string Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)) || proof root true<>raw.["rootIdentity"].Value<string>() then invalidOp "Acceptance root identity changed or escaped Debug"
    for asset in WorkspaceDocument.objects raw "assets" do
        let file=inside root (asset.["path"].Value<string>())
        let identity=proof file false
        let canonical=identity.Substring(0,identity.LastIndexOf(':'))
        if not(canonical.StartsWith(physicalRoot+string Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)) then invalidOp "Acceptance data escaped physical root"
        let mutableData=asset.["mutable"].Value<bool>()
        if not mutableData || not(File.Exists(Path.Combine(root,"execution.started"))) then
            if identity<>asset.["identity"].Value<string>() || hash file<>asset.["sha256"].Value<string>() then invalidOp "Staged acceptance data changed"

    let scope path =
        let path = inside root path
        let physical = Bemo.Win32.WorkspaceProfilePath.ResolveDirectory path
        if not(physical.StartsWith(physicalRoot+string Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)) then invalidOp "Physical path escaped acceptance root"
        path
    let executables = WorkspaceDocument.objects raw "executables"
    let targets = WorkspaceDocument.objects raw "targets" |> List.choose(fun value ->
        let kind = value.["kind"].Value<string>()
        let app = executables |> List.find(fun app -> app.["kind"].Value<string>()=kind)
        if app.["status"].Value<string>()<>"PRESENT_NOT_EXECUTED" then None else
        let resource = value.["resource"].Value<string>()
        let profile = scope(value.["profile"].Value<string>())
        if kind="vscode" then validateSharedStorage profile
        if kind<>"chrome" then scope(Path.GetDirectoryName resource) |> ignore
        Some {key=value.["key"].Value<string>();workspace=value.["workspace"].Value<string>();kind=kind
              executable=app.["path"].Value<string>();executableHash=app.["sha256"].Value<string>()
              resource=resource;profile=profile;title=value.["title"].Value<string>()})
    let profiles=targets |> List.map(fun target -> Bemo.Win32.WorkspaceProfilePath.ObserveDirectory target.profile)
    for i in 0..profiles.Length-1 do
        for j in i+1..profiles.Length-1 do
            if profiles.[i].SameAs profiles.[j] then invalidOp "Acceptance profiles must be physically distinct"
    let assetPaths=WorkspaceDocument.objects raw "assets" |> List.map(fun asset -> Path.GetFullPath(asset.["path"].Value<string>()))
    let required=[Path.Combine(root,".acceptance-owner.txt");Path.Combine(root,"web","c.html")] @
                 (WorkspaceDocument.objects raw "targets" |> List.filter(fun target -> target.["kind"].Value<string>()<>"chrome") |> List.map(fun target -> Path.GetFullPath(target.["resource"].Value<string>())))
    if assetPaths.Length<>5 || Set.ofList assetPaths<>Set.ofList required then invalidOp "Acceptance resources must all be pinned"
    if File.ReadAllText(Path.Combine(root,".acceptance-owner.txt"))<>runId then invalidOp "Acceptance ownership marker changed"
    let port=raw.["port"].Value<int>()
    if port<49152 || port>=65536 then invalidOp "Invalid loopback port"
    for target in targets do
        if not(List.contains (target.key,target.workspace,target.kind) [("A-code","A","vscode");("C-document","C","notepad");("C-browser","C","chrome");("N-document","N","notepad")]) then invalidOp "Unsupported acceptance target"
        if target.kind="chrome" && target.resource<>sprintf "http://127.0.0.1:%d/c.html" port then invalidOp "Only the local fixture URL is allowed"
    {path=path;hash=hash path;runId=runId;root=root;port=port;targets=targets
     blocked=raw.["blocked"].Children() |> Seq.map(fun token -> token.Value<string>()) |> Seq.toList}
let supportPaths =
    ["Prepare-WorkspaceAcceptance.ps1";"Start-WorkspaceAcceptance.ps1";"WorkspaceAcceptanceSupport.fs";"WorkspaceAcceptanceHost.fsx";"TestHost.fsproj";"Debug/WorkspaceAcceptanceHost.exe";"Debug/WindowTabs.exe";"Debug/Win32.dll";"Debug/FSharp.Core.dll"]
    |> List.map(fun relative -> Path.GetFullPath(Path.Combine(__SOURCE_DIRECTORY__,relative)))
let isolationEnvironment() =
    if not(String.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("VSCODE_PORTABLE"))) then invalidOp "Portable VS Code environment can override isolation"
let requireChromeEnvironment() =
    let views=if Environment.Is64BitOperatingSystem then [Microsoft.Win32.RegistryView.Registry64;Microsoft.Win32.RegistryView.Registry32] else [Microsoft.Win32.RegistryView.Default]
    for hive in [Microsoft.Win32.RegistryHive.CurrentUser;Microsoft.Win32.RegistryHive.LocalMachine] do
        for view in views do
            use baseKey=Microsoft.Win32.RegistryKey.OpenBaseKey(hive,view)
            use policy=baseKey.OpenSubKey("Software"+string Path.DirectorySeparatorChar+"Policies"+string Path.DirectorySeparatorChar+"Google"+string Path.DirectorySeparatorChar+"Chrome")
            if not(isNull policy) && not(isNull(policy.GetValue("UserDataDir"))) then invalidOp "Chrome profile policy requires an independently verified environment"
let authorize plan approvedHash =
    isolationEnvironment()
    if String.IsNullOrWhiteSpace approvedHash || plan.hash<>approvedHash || hash plan.path<>approvedHash then invalidOp "Explicit approval for this exact plan hash is required"
    if plan.targets.Length<>4 || (plan.targets |> List.distinctBy(fun target -> target.key)).Length<>4 then invalidOp "All four scoped targets must be verified before execution"
    for target in plan.targets do
        if hash target.executable<>target.executableHash then invalidOp "Installed executable changed; prepare and approve a new plan"
    let raw=JObject.ParseStrict(File.ReadAllText plan.path)
    let pinned=WorkspaceDocument.objects raw "supportFiles"
    if Set.ofList(pinned |> List.map(fun file -> file.["path"].Value<string>()))<>Set.ofList supportPaths || pinned.Length<>supportPaths.Length then invalidOp "Acceptance support is not completely pinned"
    for file in pinned do if hash (file.["path"].Value<string>())<>file.["sha256"].Value<string>() then invalidOp "Acceptance support changed; reprepare and reapprove"
    read plan.path |> ignore
let targetData target =
    match target.kind with
    | "vscode" ->
        let data=WorkspaceTargets.vsCode target.resource target.profile
        {data with arguments=["--disable-extensions";"--extensions-dir";Path.Combine(target.profile,"extensions");"--shared-data-dir";target.profile]@data.arguments}
    | "chrome" -> WorkspaceTargets.chrome target.resource target.profile
    | "notepad" ->
        let data = WorkspaceTargets.notepadPlusPlus target.resource false
        {data with arguments=["-multiInst";"-nosession";"-noPlugin";"-settingsDir="+target.profile;target.resource]}
    | _ -> invalidOp "No verified adapter"
/// Build and round-trip the same initial catalog in the real helper and synthetic checks.
let initialCatalog runId (targets:Target list) =
    ["A";"B";"C";"N"] |> List.map(fun name ->
        let original = Workspace(name=name)
        let group = WorkspaceGroup(name=name,placement={flags=0;showCmd=1;ptMinPosition=Pt(-1,-1);ptMaxPosition=Pt(-1,-1);rcNormalPosition=Rect(Pt(100,100),Sz(1000,700))})
        for index,target in targets |> List.filter(fun target -> target.workspace=name) |> List.indexed do
            let slot = WorkspaceWindow(name=target.key,title=target.title,processPath=target.executable)
            slot.zorder <- index
            slot.matchType <- WorkspaceWindowTitleMatchType.ExactMatch
            slot.launchTarget <- Some(targetData target)
            group.addWindow slot
        if group.windows.count>0 then original.addGroup group
        original.ensureIdentity()
        let raw=original.serialize()
        for savedGroup in WorkspaceDocument.objects raw "groups" do
            let windows=WorkspaceDocument.objects savedGroup "windows"
            for slot in windows do slot.["vendor.acceptance"]<-JValue(runId:string)
            if name="C" && windows.Length=2 then
                let split=JObject.ParseStrict """{"frame":{"x":100,"y":100,"width":1000,"height":700},"vendor.split":7,"panes":[{"window":0,"levels":["L"],"ratios":[0.5]},{"window":1,"levels":["R"],"ratios":[0.5]}]}"""
                for index,pane in WorkspaceDocument.objects split "panes" |> List.indexed do pane.["slotId"]<-windows.[index].["slotId"].DeepClone()
                savedGroup.["split"]<-split
        Workspace.deserialize raw)

/// No default launcher exists here. A caller must supply an explicit backend.
let shortcutId path executable directory =
    let shellType=Type.GetTypeFromProgID("WScript.Shell",true)
    let shell=Activator.CreateInstance shellType
    try
        let link=shellType.InvokeMember("CreateShortcut",Reflection.BindingFlags.InvokeMethod,null,shell,[|box path|])
        try
            let property name=link.GetType().InvokeMember(name,Reflection.BindingFlags.GetProperty,null,link,null) :?> string
            if not(String.Equals(property "TargetPath",executable,StringComparison.OrdinalIgnoreCase) &&
                   String.Equals(property "WorkingDirectory",directory,StringComparison.OrdinalIgnoreCase)) then invalidOp "Shortcut target or working directory changed"
            match CommandLine.parse ((property "Arguments").Split(' ')) with
            | OpenWorkspaceId id -> WorkspaceId id
            | _ -> invalidOp "Shortcut did not request full open by ID"
        finally Marshal.ReleaseComObject link |> ignore
    finally Marshal.ReleaseComObject shell |> ignore

let dispatch plan approvedHash action = authorize plan approvedHash; action()

let reportOperationBlock markFailed append record workspace operation reason =
    markFailed()
    let detail=sprintf "%s %s: %s" workspace operation reason
    append ("BLOCKED "+detail)
    record "host" "BLOCKED" detail

// A model completion can arrive after the button click has returned. Handle errors
// at the operation boundary, including when that completion starts another workspace.
let runOperation setBusy blocked workspace operation start complete =
    let report (error:exn) =
        setBusy false
        blocked workspace operation error.Message
    setBusy true
    try
        start (fun result ->
            setBusy false
            try complete result with error -> report error)
    with error -> report error
let eligible (baseline:Set<IntPtr>) (current:WorkspaceWindowInstance option) (selected:WorkspaceWindowInstance) =
    not(baseline.Contains selected.hwnd) && selected.generation>0L && current=Some selected

/// Report the restore result independently of the registry's current evidence.
let requireReceipts name expected (result:WorkspaceRestoreResult) snapshot observe (baseline:Set<IntPtr>) =
    let slotText (SlotId id) = id.ToString("D")
    let pending=result.pending |> List.map(fun (_,slot) ->
        sprintf "%s(%s)" slot.name (slot.slotId |> Option.map slotText |> Option.defaultValue "missing-id"))
    let failures=result.failed |> List.map(fun (item,reason) -> item+" => "+reason)
    let snapshotResult=try Result.Ok(snapshot()) with error -> Result.Error(error.GetType().Name)
    let describe count observations =
        sprintf "%s: restored=%d pending=%d [%s] restoreErrors=%d [%s] claims=%s expected=%d observations=[%s]"
            name result.restored pending.Length (String.concat "; " pending) failures.Length
            (String.concat "; " failures) count (List.length expected) observations
    match snapshotResult with
    | Result.Error reason -> invalidOp(describe "unavailable" ("not checked: registry "+reason))
    | Result.Ok (claims:WorkspaceMembership list) ->
        let statuses=claims |> List.map(fun claim ->
            let w=claim.window
            let status=
                try
                    let current=observe w.hwnd
                    if eligible baseline current w then "current"
                    elif baseline.Contains w.hwnd then "baseline"
                    elif w.generation<=0L then "unstamped"
                    elif current.IsNone then "absent"
                    else "changed"
                with error -> "unverifiable:"+error.GetType().Name
            claim.slot.slot,status)
        if not pending.IsEmpty || not failures.IsEmpty || List.length expected<>claims.Length ||
           Set.ofList expected<>Set.ofList(List.map fst statuses) || statuses |> List.exists(fun (_,s) -> s<>"current") then
            let observations=statuses |> List.map(fun (id,s) -> slotText id+"="+s) |> String.concat "; "
            invalidOp(describe (string claims.Length) (if claims.IsEmpty then "none to check" else observations))
let cases = ["seed";"missing-slots";"registry-recovery";"cancel-close";"merge-closed";"restart";"legacy";"cleanup"]
let next completed requested =
    if completed<0 || completed>=cases.Length || cases.[completed]<>requested then invalidOp "Acceptance case is out of order"
    completed+1

let eventLine planHash stage status detail =
    let row=JObject()
    for key,value in ["utc",DateTime.UtcNow.ToString("o");"planHash",planHash;"case",stage;"status",status;"detail",detail] do row.[key]<-JValue(value:string)
    row.ToString(Formatting.None)
let pinnedPage plan =
    let file=Path.Combine(plan.root,"web","c.html")
    let raw=JObject.ParseStrict(File.ReadAllText plan.path)
    let expected=WorkspaceDocument.objects raw "assets" |> List.find(fun asset -> Path.GetFullPath(asset.["path"].Value<string>())=file)
    proof file false |> ignore
    let bytes=File.ReadAllBytes file
    use sha=SHA256.Create()
    let actual=sha.ComputeHash bytes |> Array.map(fun b -> b.ToString("x2")) |> String.concat ""
    if actual<>expected.["sha256"].Value<string>() then invalidOp "Loopback content changed"
    bytes

let readRequest (stream:Stream) =
    let bytes=ResizeArray<byte>()
    let single=Array.zeroCreate<byte> 1
    let mutable tail=0u
    while tail<>0x0D0A0D0Au && bytes.Count<8192 do
        if stream.Read(single,0,1)<>1 then invalidOp "Incomplete HTTP request headers"
        bytes.Add(single.[0]);tail<-(tail <<< 8) ||| uint32 single.[0]
    if tail<>0x0D0A0D0Au then invalidOp "HTTP request headers exceed fixture limit"
    let text=Encoding.ASCII.GetString(bytes.ToArray())
    let crlf=String([|char 13;char 10|])
    let first=text.Substring(0,text.IndexOf(crlf,StringComparison.Ordinal))
    match first.Split([|' '|],StringSplitOptions.RemoveEmptyEntries) with
    | [|"GET";"/c.html";version|] when version="HTTP/1.1" || version="HTTP/1.0" -> true
    | _ -> false
let completedExit expectedHash line =
    try
        let row=JObject.ParseStrict line
        row.["case"].Value<string>()="exit" && row.["planHash"].Value<string>()=expectedHash && row.["status"].Value<string>()="COMPANION_CYCLE_COMPLETED_NATIVE_SCENARIO_BLOCKED"
    with _ -> false
let appendEvidence plan line =
    read plan.path |> ignore
    let directory=inside plan.root (Path.Combine(plan.root,"results"))
    let rootPhysical=Bemo.Win32.WorkspaceProfilePath.ResolveDirectory plan.root
    let physical=Bemo.Win32.WorkspaceProfilePath.ResolveDirectory directory
    if not(physical.StartsWith(rootPhysical+string Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)) then invalidOp "Evidence directory escaped run scope"
    let path=Path.Combine(directory,"events.jsonl")
    if File.Exists path then proof path false |> ignore
    File.AppendAllText(path,line+Environment.NewLine)
