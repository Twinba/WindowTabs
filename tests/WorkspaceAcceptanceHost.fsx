#r "System.Drawing"
#r "System.Windows.Forms"
#r "Debug/Win32.dll"
#r "Debug/WindowTabs.exe"
open System
open System.IO
open System.Net
open System.Net.Sockets
open System.Text
open System.Windows.Forms
open System.Collections.Generic
open Bemo
open Bemo.Json
open WorkspaceAcceptanceSupport
let main() =
    if Environment.GetEnvironmentVariable("WT_ACCEPTANCE_MODE")<>"REAL_APPROVED" then failwith "Real acceptance is not authorized"
    let plan = read(Environment.GetEnvironmentVariable("WT_ACCEPTANCE_PLAN"))
    let approved = Environment.GetEnvironmentVariable("WT_ACCEPTANCE_APPROVED_SHA")
    authorize plan approved
    let listener = acquireWithLoopback plan
    let previous = Environment.CurrentDirectory
    Environment.CurrentDirectory <- plan.root
    use settings = new Settings(true)
    let api = settings :> ISettings
    if Path.GetFullPath(api.path)<>Path.Combine(plan.root,"WindowTabsSettings.json") then failwith "Settings isolation failed"
    api.setValue("enableCtrlNumberHotKey",box false)
    api.setValue("autoHideMode",box "Never")
    let os = OS()
    let ownProcess = Diagnostics.Process.GetCurrentProcess().Id
    let sentinels = ResizeArray<Form>()
    let allWindows() = os.windowsInZorder.list |> List.filter(fun window ->
        window.isVisible && (window.pid.pid<>ownProcess || (sentinels |> Seq.exists(fun form -> not form.IsDisposed && form.Handle=window.hwnd)))) |> List.map(fun window -> window.hwnd)
    let initial = Set.ofList(allWindows())
    let mutable inventory = allWindows
    let mouse = Event<int * IntPtr>()
    Services.register<IProgram>({new IProgram with
        member _.version = "test"
        member _.isFirstRun = false
        member _.refresh() = ()
        member _.regroupApplications _ = ()
        member _.shutdown() = ()
        member _.setWindowNameOverride _ = ()
        member _.getWindowNameOverride _ = None
        member _.getTabColorOverride _ = None
        member _.setTabColorOverride _ = ()
        member _.getTabColor(_,_) = None
        member _.getTabColors(hwnds,_) = hwnds |> List.map(fun _ -> None)
        member _.getGroupColor _ = None
        member _.setGroupColor _ = ()
        member _.canKeepGroupColor _ = false
        member _.handMadeGroups() = []
        member _.ungroupHandMade _ = ()
        member _.groupIcon _ = None
        member _.setGroupIcon(_,_) = ()
        member _.appWindows = List2(inventory())
        member _.getAutoGroupingEnabled _ = false
        member _.setAutoGroupingEnabled _ _ = ()
        member _.tabAppearanceInfo = ThemeService.currentAppearance()
        member _.setHotKey _ _ = true
        member _.getHotKey _ = 0
        member _.newTab _ = ()
        member _.activateWindow _ = ()
        member _.suspendTabMonitoring() = ()
        member _.resumeTabMonitoring() = ()
        member _.llMouse = mouse.Publish
        member _.windowCandidates _ = []
        member _.toggleSearch _ = ()
        member _.saveWorkspace() = ()
        member _.restoreWorkspace() = ()
        member _.restoreWorkspaceNamed _ = ()
        member _.detachTab _ = ()
        member _.editGroups _ = ()
        member _.windowShortcuts() = []
        member _.setWindowShortcut _ = true})

    let desk = Desktop({new IDesktopNotification with
                            member _.dragDrop _ = ()
                            member _.dragEnd() = ()},api,InvokerService.invoker :> IDispatcher)
    let desktop = desk :> IDesktop
    let model = WorkspaceModel(inventory=(fun () -> inventory()))
    model.loadSettings()
    let rows = ResizeArray<Target * Workspace * WorkspaceWindow>()
    let browserOnlyMode=true
    let browserTarget=plan.targets |> List.find(fun target -> target.key="C-browser")
    for ws in initialCatalog plan.runId [browserTarget] do
        model.addWorkspace ws
        for savedGroup in ws.groups.list do
            for item in (savedGroup :?> WorkspaceGroup).windows.list do
                let slot=item :?> WorkspaceWindow
                let target=plan.targets |> List.find(fun target -> target.key=slot.name)
                rows.Add(target,ws,slot)
    model.saveSettings()
    let mutable failedRun = false
    let mutable busy = false
    let mutable caseIndex = 0
    let mutable nReady = false
    let mutable nPassed = false
    let attempted = HashSet<string>()
    let mutable codePassed = false
    let mutable browserPassed = false
    let logPath = Path.Combine(plan.root,"results","events.jsonl")
    let record (stage:string) (status:string) (detail:string) =
        try appendEvidence plan (eventLine plan.hash stage status detail)
        with error -> failedRun<-true;Console.Error.WriteLine("EVIDENCE_BLOCKED: "+error.Message)
    record "approval" "STARTED_COMPANION_SUBSET" "Native ChatGPT/Codex desktop is blocked; Terminal/Codex CLI installed acceptance is outside this package"
    let page=pinnedPage plan
    use serving = new Threading.CancellationTokenSource()
    let thread = Threading.Thread((fun () ->
        while not serving.IsCancellationRequested do
            try
                use client=listener.AcceptTcpClient()
                client.ReceiveTimeout<-2000; client.SendTimeout<-2000
                use stream=client.GetStream()
                let ok=readRequest stream
                let bytes=if ok then page else [||]
                let header=Encoding.ASCII.GetBytes(sprintf "HTTP/1.1 %s\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: %d\r\nConnection: close\r\n\r\n" (if ok then "200 OK" else "404 Not Found") bytes.Length)
                stream.Write(header,0,header.Length);stream.Write(bytes,0,bytes.Length)
            with _ -> ()),IsBackground=true)
    thread.Start()
    use form=new Form(Text="WindowTabs acceptance "+plan.runId,Width=900,Height=650,ShowInTaskbar=true)
    let panel=new FlowLayoutPanel(Dock=DockStyle.Top,AutoSize=true,WrapContents=true)
    let output=new TextBox(Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical)
    let append text = output.AppendText(text+Environment.NewLine)
    let confirm=new CheckBox(Text="I will cancel the test document save prompt, then confirm its unsaved buffer is retained",AutoSize=true)
    let scoped,contents=seedConfirmations()
    let mutable seedLaunched=false
    let targetList=new ComboBox(DropDownStyle=ComboBoxStyle.DropDownList,Width=220)
    for target,_,_ in rows do targetList.Items.Add(target.key) |> ignore
    if rows.Count>0 then targetList.SelectedIndex<-0
    for name in ["A protected sentinel";"B protected sentinel";"Codex4 SYNTHETIC sentinel"] do
        let sentinel=new Form(Text=name,Width=220,Height=120,ShowInTaskbar=false)
        sentinel.Show();sentinels.Add sentinel
    let protectedSnapshot() =
        let claims=model.workspaces.list |> List.tryFind(fun ws -> ws.name="A") |> Option.map(fun a -> WorkspaceRuntime.registry.Snapshot a.workspaceId.Value |> List.map(fun claim -> claim.window.hwnd)) |> Option.defaultValue []
        let handles=claims @ (sentinels |> Seq.map(fun form -> form.Handle) |> Seq.toList)
        handles |> List.map(fun hwnd -> hwnd,WorkspaceRuntime.observe hwnd,(os.windowFromHwnd hwnd).bounds)
    let mutable frozenProtected = None
    let untouched snapshot = snapshot |> List.forall(fun (hwnd,observed,bounds) ->
        try WorkspaceRuntime.observe hwnd=observed && (os.windowFromHwnd hwnd).bounds=bounds with _ -> false)
    let button text action =
        let control=new Button(Text=text,AutoSize=true)
        if browserOnlyMode && text<>"Verify Chrome C only" then control.Visible<-false
        control.Click.Add(fun _ ->
            if not busy then
                try dispatch plan approved action
                with error ->
                    failedRun<-true
                    record "host" "BLOCKED" error.Message
                    append error.Message)
        panel.Controls.Add control
    let lookup name=model.workspaces.list |> List.find(fun ws -> ws.name=name)
    let isChromeWorkspace name=name="C"
    let phase (ws:Workspace) =
        let (WorkspaceId id)=ws.workspaceId.Value
        let persisted=JObject.ParseStrict(File.ReadAllText(api.path))
        persisted.["workspaceRuntimeCheckpoints"].[id.ToString("D")].["phase"].Value<string>()
    let shortcut=Path.Combine(plan.root,"Independent document.lnk")
    let app=Path.Combine(__SOURCE_DIRECTORY__,"Debug","WindowTabs.exe")
    let cShortcut=Path.Combine(plan.root,"Complete workspace C.lnk")
    let saveShortcut path (ws:Workspace) =
        if File.Exists path || Directory.Exists path then invalidOp "Shortcut output already exists"
        let (WorkspaceId id)=ws.workspaceId.Value
        Bemo.Win32.WorkspaceShortcut.Save(path,app,plan.root,id)
    let run name operation doneAction =
        let start complete =
            let ws=model.workspaces.list |> List.find(fun ws -> ws.name=name)
            for claim in WorkspaceRuntime.registry.Snapshot ws.workspaceId.Value do
                if not(eligible initial (WorkspaceRuntime.observe claim.window.hwnd) claim.window) then invalidOp "A workspace claim is outside this run or changed"
            if operation="shortcut" then
                let id=shortcutId shortcut app plan.root
                if Some id<>ws.workspaceId then invalidOp "Shortcut changed workspace"
                model.openById(id,complete)
            else
                if isChromeWorkspace name && (operation="open" || operation="restart") then requireChromeEnvironment()
                let finished (result:WorkspaceRestoreResult) =
                    if isChromeWorkspace name && (operation="open" || operation="restart") && (not result.failed.IsEmpty || not result.pending.IsEmpty) then
                        let persisted=phase ws
                        record "C-operation-checkpoint" "OBSERVED" (operation+" "+persisted)
                    complete result
                if name="C" && operation="open" && not browserOnlyMode then
                    let id=shortcutId cShortcut app plan.root
                    if Some id<>ws.workspaceId then invalidOp "Full C shortcut changed identity"
                    model.openById(id,finished)
                else model.runNamed(name,operation,finished)
        let blocked workspace action reason =
            reportOperationBlock (fun () -> failedRun<-true) append record workspace action reason
            if isChromeWorkspace workspace && (action="open" || action="restart") then
                let persisted=try phase (lookup workspace) with _ -> "unavailable"
                record "checkpoint-after-block" "OBSERVED" persisted
                frozenProtected |> Option.iter(fun before ->
                    record "isolation-after-block" (if untouched before then "PASS" else "UNVERIFIED") "A and sentinel observations compared with the pre-C snapshot")
        runOperation (fun value -> busy<-value) blocked name operation start doneAction
    let finishCase name status detail =
        if status<>"PASS" && status<>"SETUP_MANUAL" then failedRun<-true
        record name status detail;append(name+": "+status+" "+detail)
        if status="PASS" || status="SETUP_MANUAL" then caseIndex<-next caseIndex name
    let resultOk (result:WorkspaceRestoreResult) = result.pending.IsEmpty && result.failed.IsEmpty
    let beginOnce key =
        if not scoped.Checked || caseIndex<>0 then invalidOp "Review the prepared paths first"
        if not(attempted.Add key) then invalidOp "This step was already attempted"
    let assertReceipt name opened result =
        let ws=lookup name
        let expected=
            if not opened then [] else
            rows |> Seq.choose(fun (_,original,slot) -> if original.workspaceId=ws.workspaceId then slot.slotId else None) |> Seq.toList
        if opened && expected.IsEmpty then invalidOp "No approved slot for this test workspace"
        requireReceipts name expected result (fun () -> WorkspaceRuntime.registry.Snapshot ws.workspaceId.Value) WorkspaceRuntime.observe initial
    let inspect message =
        if MessageBox.Show(form,message,"Inspect only the test window",MessageBoxButtons.YesNo)<>DialogResult.Yes then
            invalidOp "Operator could not verify the prepared test content"
    button "Verify Chrome C only" (fun () ->
        if not scoped.Checked then invalidOp "Check the prepared test paths first"
        if not(attempted.Add "Chrome-only") then invalidOp "The Chrome-only check was already attempted"
        let ws=lookup "C"
        let slot=(ws.groups.list.Head :?> WorkspaceGroup).windows.list.Head :?> WorkspaceWindow
        let outside=protectedSnapshot()
        run ws.name "open" (fun result ->
            requireReceipts ws.name [slot.slotId.Value] result (fun () -> WorkspaceRuntime.registry.Snapshot ws.workspaceId.Value) WorkspaceRuntime.observe initial
            if not(untouched outside) then invalidOp "Protected observations changed"
            inspect "Is the new Chrome test window showing the local WindowTabs fixture page?"
            browserPassed<-true
            record "chrome-only" "PASS" "New Chrome C window received; pre-existing Chrome and protected observations remained untouched"
            append "Chrome-only verification passed. Close this panel; no application will be closed."))
    button "1. Verify Code A" (fun () ->
        beginOnce "A"
        let outside=protectedSnapshot()
        run "A" "open" (fun first ->
            assertReceipt "A" true first
            run "A" "close" (fun closed ->
                assertReceipt "A" false closed
                run "A" "open" (fun reopened ->
                    assertReceipt "A" true reopened
                    if not(untouched outside) then invalidOp "Protected observations changed"
                    inspect "Is the reopened test window showing the prepared Acceptance.code-workspace?"
                    codePassed<-true
                    record "A-missing-slot" "PASS" "Cold restore confirmed before C"
                    append "A verified. Continue with the independent document."))))
    button "2. Open independent document by shortcut ID" (fun () ->
        beginOnce "N"
        let ws=lookup "N"
        let outside=protectedSnapshot()
        saveShortcut shortcut ws
        ws.name<-"Independent renamed"
        model.saveSettings()
        run ws.name "shortcut" (fun result ->
            assertReceipt ws.name true result
            if not(untouched outside) then invalidOp "A or a sentinel changed"
            inspect "Is independent.txt open in the new Notepad++ test window?"
            nReady<-true
            record "renamed-shortcut" "PASS" "Shell link read back, full-open by original ID in companion"
            append "Edit independent.txt without saving. Tick the cancellation checkbox and use step 3."))
    let mutable cancelled=false
    button "3. Cancel independent restart" (fun () ->
        if not nReady || not confirm.Checked then invalidOp "Prepare the unsaved independent document and confirm the cancellation step"
        beginOnce "N-cancel"
        let ws=lookup "Independent renamed"
        let outside=protectedSnapshot()
        let original=WorkspaceRuntime.registry.Snapshot ws.workspaceId.Value |> List.exactlyOne
        run ws.name "restart" (fun result ->
            if result.failed.IsEmpty || result.restored<>0 || phase ws<>"aborted" ||
               WorkspaceRuntime.registry.Snapshot ws.workspaceId.Value<>[original] ||
               not(eligible initial (WorkspaceRuntime.observe original.window.hwnd) original.window && untouched outside) then
                invalidOp "Cancelled restart did not retain the observed window and aborted checkpoint"
            inspect "Did you cancel the save prompt and verify the unsaved independent.txt edit is still present?"
            cancelled<-true
            record "independent-cancel" "PASS" "Original window and buffer retained"
            append "Save only independent.txt. Now use step 4."))
    button "4. Close independent document twice" (fun () ->
        if not cancelled then invalidOp "Complete independent cancellation first"
        beginOnce "N-close"
        let ws=lookup "Independent renamed"
        let outside=protectedSnapshot()
        let id=shortcutId shortcut app plan.root
        run ws.name "close" (fun closed ->
            assertReceipt ws.name false closed
            run ws.name "close" (fun repeated ->
                assertReceipt ws.name false repeated
                if phase ws<>"closed" || not(untouched outside) then invalidOp "Repeated close or isolation unverified"
                (ws :> IWorkspaceNode).remove()
                let replacement=Workspace(name=ws.name)
                replacement.ensureIdentity()
                model.addWorkspace replacement
                let missing=
                    try model.openById(id,ignore);false
                    with :? InvalidOperationException as e when e.Message="Shortcut workspace identity is missing or ambiguous" -> true
                if not missing then invalidOp "Deleted workspace ID was accepted"
                nPassed<-true
                record "repeat-close/deleted-shortcut" "PASS" "Confirmed closed twice; same-name replacement excluded"
                append "Independent document verified. Continue with full C.")))
    button "5. Open complete workspace C" (fun () ->
        if not(codePassed && nPassed) then invalidOp "Complete both independent checks first"
        beginOnce "C"
        frozenProtected<-Some(protectedSnapshot())
        saveShortcut cShortcut (lookup "C")
        contents.Checked<-false;contents.Enabled<-false;confirm.Checked<-false
        seedLaunched<-true
        run "C" "open" (fun c ->
            record "seed-C" (if resultOk c then "AUTO_RECEIPT" else "INCOMPLETE") (sprintf "restored=%d pending=%d" c.restored c.pending.Length)
            if not(resultOk c) then failedRun<-true
            contents.Enabled<-true
            append "Inspect the test project, C document and local page before confirming seed contents."))
    button "Bind selected test slot explicitly" (fun () ->
        if not seedLaunched || not contents.Enabled || caseIndex<>0 || targetList.SelectedIndex<0 then invalidOp "Explicit binding is seed-only"
        let target,ws,slot=rows.[targetList.SelectedIndex]
        if target.workspace<>"C" then invalidOp "Only incomplete C seed slots can be explicitly bound"
        let expected=targetData target
        let candidates=allWindows() |> List.choose(fun hwnd ->
            if initial.Contains hwnd || (sentinels |> Seq.exists(fun form -> form.Handle=hwnd)) then None else
            try
                let window=os.windowFromHwnd hwnd
                let image=window.pid.processImage
                if isNull image.Image || Bemo.Win32.WorkspaceProfilePath.ResolveFile image.LookupPath<>Bemo.Win32.WorkspaceProfilePath.ResolveFile target.executable then None else
                let args=WorkspaceTargets.arguments window.pid.commandLine
                let context=
                    if target.kind="notepad" then List.contains target.resource args && List.contains ("-settingsDir="+target.profile) args
                    else WorkspaceTargets.isolatedProfileArguments args |> Option.exists(fun path -> (Bemo.Win32.WorkspaceProfilePath.ObserveDirectory path).SameAs(Bemo.Win32.WorkspaceProfilePath.ObserveDirectory target.profile))
                if not context then None else WorkspaceRuntime.stamp hwnd |> Option.filter(fun observed -> observed.processStarted=image.ProcessStartedUtcTicks) |> Option.map(fun observed -> window.text,observed)
            with _ -> None)
        WorkspaceDialogs.pick form "Explicit seed binding: only verified run context" candidates ignore None
        |> Option.iter(fun (_,chosen) ->
            if chosen.Length<>1 then invalidOp "Select one test window"
            let observed=chosen.Head
            if not(eligible initial (WorkspaceRuntime.observe observed.hwnd) observed) then invalidOp "Window changed or belongs to baseline"
            contents.Checked<-false
            model.setLaunchTarget(slot.slotId.Value,target.executable,(os.windowFromHwnd observed.hwnd).text,expected)
            model.bindNamed(ws.name,slot.slotId.Value,observed.hwnd,expected=observed)
            record "seed-binding" "MANUAL_NOT_AUTO_RESTORE" target.key))
    button "Confirm seed ready" (fun () ->
        if not scoped.Checked || caseIndex<>0 || rows.Count<>4 then invalidOp "All three companion targets must be present"
        requireSeedContents scoped.Checked seedLaunched contents.Checked
        for _,ws,slot in rows |> Seq.filter(fun (target,_,_) -> target.workspace<>"N") do
            if not(WorkspaceRuntime.registry.Snapshot ws.workspaceId.Value |> List.exists(fun claim -> Some claim.slot.slot=slot.slotId)) then invalidOp "A test slot is not bound"
        if not(untouched frozenProtected.Value) then invalidOp "Protected windows changed during C seed"
        finishCase "seed" "SETUP_MANUAL" "Native ChatGPT/Codex desktop and installed Terminal/Codex CLI remain outside this companion subset")

    button "Next acceptance case" (fun () ->
        if caseIndex=0 || caseIndex>=cases.Length then invalidOp "Seed first or cycle already complete"
        let name=cases.[caseIndex]
        if name="cancel-close" && not confirm.Checked then invalidOp "Prepare the unsaved test document and confirm first"
        if not(attempted.Add ("case-"+name)) then invalidOp "This case was already attempted"
        let protectedBefore=frozenProtected |> Option.defaultWith(fun () -> invalidOp "Protected seed snapshot is missing")
        if not(untouched protectedBefore) then
            failedRun<-true
            record name "UNVERIFIED_OUTSIDE_CHANGED" "Protected seed observation is no longer verifiable"
            invalidOp "Protected A/B/Codex4 baseline changed; stop the case"
        let complete status detail =
            let compared=if name="cleanup" then protectedBefore |> List.filter(fun (hwnd,_,_) -> sentinels |> Seq.exists(fun sentinel -> sentinel.Handle=hwnd)) else protectedBefore
            if not(untouched compared) then finishCase name "UNVERIFIED_OUTSIDE_CHANGED" "A/B/Codex4 sentinel changed; no causal success is inferred"
            else finishCase name status detail
        match name with
        | "missing-slots" -> run "C" "close" (fun closed ->
            if not(resultOk closed) then complete "BLOCKED" "Close did not finish normally"
            else run "C" "open" (fun opened -> complete (if resultOk opened then "PASS" else "INCOMPLETE") "Only production per-slot launch receipts count; no manual recovery here"))
        | "registry-recovery" ->
            let before=model.workspaces.list |> List.collect(fun ws -> WorkspaceRuntime.registry.Snapshot ws.workspaceId.Value)
            WorkspaceRuntime.registry.Synchronize [];model.loadSettings()
            let after=model.workspaces.list |> List.collect(fun ws -> WorkspaceRuntime.registry.Snapshot ws.workspaceId.Value)
            complete (if Set.ofList before=Set.ofList after then "PASS" else "FAILED") "Registry reset, not real WindowTabs restart"
        | "cancel-close" ->
            if not confirm.Checked then invalidOp "Prepare an unsaved change in the test Notepad++ document and select the confirmation"
            let _,nppWorkspace,nppSlot=rows |> Seq.find(fun (target,_,_) -> target.key="C-document")
            let beforeNpp=WorkspaceRuntime.registry.Snapshot nppWorkspace.workspaceId.Value |> List.find(fun claim -> Some claim.slot.slot=nppSlot.slotId)
            run "C" "restart" (fun result ->
                let live=WorkspaceRuntime.registry.Snapshot ((model.workspaces.list |> List.find(fun ws -> ws.name="C")).workspaceId.Value)
                let retained=try WorkspaceRuntime.observe beforeNpp.window.hwnd=Some beforeNpp.window with _ -> false
                if result.failed.IsEmpty || result.restored<>0 || phase nppWorkspace<>"aborted" || not retained || not(List.contains beforeNpp live) then complete "UNVERIFIED" "Cancellation did not retain a currently verified original Notepad++ window"
                else
                    let answer=MessageBox.Show(form,"Did you cancel the save request and verify the test buffer is retained?","Operator evidence",MessageBoxButtons.YesNo)
                    complete (if answer=DialogResult.Yes then "PASS" else "UNVERIFIED") "Operator-confirmed real dialog; no forced close")
        | "merge-closed" ->
            let ws=model.workspaces.list |> List.find(fun ws -> ws.name="C")
            let signature() =
                WorkspaceDocument.objects (ws.serialize()) "groups" |> List.map(fun group ->
                    let slots=WorkspaceDocument.objects group "windows" |> List.map(fun slot -> slot.["slotId"].Value<string>(),slot.["vendor.acceptance"].Value<string>(),slot.["zorder"].Value<int>(),slot.["processPath"].ToString(),slot.["launchTarget"].ToString())
                    let split=group.["split"]
                    let panes=if isNull split then [] else WorkspaceDocument.objects (split :?> JObject) "panes" |> List.map(fun pane -> pane.["slotId"].Value<string>())
                    let vendor=if isNull split then "" else split.["vendor.split"].ToString()
                    slots,panes,vendor)
            let before=signature()
            model.mergeNamed "C"
            if signature()<>before then invalidOp "Merge changed a live or closed slot definition"
            run "C" "close" (fun closed ->
                assertReceipt "C" false closed
                model.mergeNamed "C"
                if before<>signature() then invalidOp "Closed-slot merge changed catalog data"
                run "C" "open" (fun opened ->
                    assertReceipt "C" true opened
                    complete "PASS" "Live and closed merge retained slot order, launchers, unknown JSON and split SlotIds"))
        | "restart" -> run "C" "restart" (fun result -> complete (if resultOk result then "PASS" else "INCOMPLETE") "Save or discard only the test changes through the normal application prompt")
        | "legacy" ->
            inventory<-(fun () -> model.workspaces.list |> List.collect(fun ws -> WorkspaceRuntime.registry.Snapshot ws.workspaceId.Value |> List.map(fun claim -> claim.window.hwnd)))
            try
                let result=model.restoreNamed("C").Value
                model.saveSessionNow()
                let session=api.root.["session"]
                complete (if resultOk result && model.loadSession().IsSome && api.root.["workspaceSchemaVersion"].Value<int>()=4 && isNull session.["workspaceId"] then "PASS" else "FAILED") "Legacy restore restricted to leased windows; standalone session v3 only"
            finally inventory<-allWindows
        | "cleanup" -> run "C" "close" (fun c -> run "A" "close" (fun a -> complete (if resultOk c && resultOk a then "PASS" else "INCOMPLETE") "Normal close of current workspace claims only; cancelled windows remain open"))
        | _ -> invalidOp "Unknown acceptance case")
    button "Abort / normal cleanup" (fun () ->
        failedRun<-true
        let cleanupAC()=run "C" "close" (fun c -> run "A" "close" (fun a ->
            record "abort-cleanup" "INCOMPLETE" (sprintf "C failures=%d A failures=%d; no force" c.failed.Length a.failed.Length)
            append "Cycle aborted. Inspect remaining windows; no application was killed."))
        match rows |> Seq.tryFind(fun (target,_,_) -> target.key="N-document") with
        | Some(_,ws,_) when (model.workspaces.list |> List.contains ws) && not((WorkspaceRuntime.registry.Snapshot ws.workspaceId.Value).IsEmpty) ->
            run ws.name "close" (fun result ->
                record "independent-cleanup" (if resultOk result then "CLOSED" else "INCOMPLETE") "Normal close of current independent test claim"
                cleanupAC())
        | _ -> cleanupAC())
    panel.Controls.Add targetList;panel.Controls.Add confirm;panel.Controls.Add scoped;panel.Controls.Add contents
    form.Controls.Add output;form.Controls.Add panel
    append("Plan "+plan.hash+"; this cycle cannot accept native ChatGPT/Codex desktop or installed Terminal/Codex CLI. Close this host to stop; no application is killed.")
    for target in plan.targets do
        append(sprintf "%s    %s" target.key target.resource)
        append(sprintf "    Profile/settings: %s" target.profile)
    let mutable detaching=false
    let mutable canExit=false
    desktop.groupExited.Add(fun _ ->
        if detaching && desktop.groups.isEmpty then
            canExit<-true;busy<-false;form.Close())
    form.FormClosing.Add(fun args ->
        if busy then args.Cancel<-true
        elif not canExit && not desktop.groups.isEmpty then
            args.Cancel<-true
            let groups=desktop.groups.list
            let safe = groups |> List.forall(fun group -> group.windows.list |> List.forall(fun hwnd ->
                try
                    if not(WinUserApi.IsWindow hwnd) then true else
                    WorkspaceRuntime.registry.Owner hwnd |> Option.exists(fun claim ->
                        (model.workspaces.list |> List.exists(fun ws -> ws.workspaceId=Some claim.slot.workspace)) && eligible initial (WorkspaceRuntime.observe hwnd) claim.window)
                with _ -> false))
            if not safe then record "detach" "BLOCKED" "A group member is no longer verifiable; no native action was issued"
            else
                record "detach" "NORMAL_DETACH_ONLY" "Leaving verified application windows open; no WM_CLOSE is issued by host exit"
                detaching<-true;busy<-true
                let mainDispatcher=InvokerService.invoker :> IDispatcher
                let knownWorkspaces=model.workspaces.list |> List.choose(fun ws -> ws.workspaceId) |> Set.ofList
                for group in groups do
                    let members=group.windows.list |> List.map(fun hwnd -> hwnd,WorkspaceRuntime.registry.Owner hwnd)
                    let info=group :?> GroupInfo
                    info.invokeGroup(fun () ->
                        let verified (hwnd:IntPtr,expected:WorkspaceMembership option) =
                            try
                                match expected with
                                | Some claim -> knownWorkspaces.Contains claim.slot.workspace && WorkspaceRuntime.registry.Owner hwnd=expected && eligible initial (WorkspaceRuntime.observe hwnd) claim.window
                                | None -> not(WinUserApi.IsWindow hwnd)
                            with _ -> false
                        let expectedSet=members |> List.map fst |> Set.ofList
                        let actualSet=info.group.windows.items.list |> Set.ofList
                        let mutable valid=expectedSet=actualSet && (members |> List.forall verified)
                        for memberInfo in members do
                            if valid then
                                if verified memberInfo then info.group.removeWindow(fst memberInfo) else valid<-false
                        if valid && info.group.windows.count=0 then info.group.destroy()
                        else mainDispatcher.Post(fun () ->
                            detaching<-false;busy<-false;failedRun<-true
                            record "detach" "BLOCKED" "Queued member changed or another member arrived; no unverified remove/destroy"
                            append "Detach blocked by a changed observation; no force was used.")))
    try form.ShowDialog() |> ignore
    finally
        serving.Cancel();listener.Stop()
        for sentinel in sentinels do sentinel.Dispose()
        let remaining=model.workspaces.list |> List.collect(fun ws -> WorkspaceRuntime.registry.Snapshot ws.workspaceId.Value)
        record "exit" (if browserPassed && not failedRun then "COMPANION_CYCLE_COMPLETED_NATIVE_SCENARIO_BLOCKED" elif caseIndex=cases.Length && codePassed && not failedRun then "COMPANION_CYCLE_COMPLETED_NATIVE_SCENARIO_BLOCKED" else "INCOMPLETE") (sprintf "remaining verified observations=%A; no forced cleanup" remaining)
        settings.Flush() |> ignore
        Environment.CurrentDirectory<-previous
TestInit.run main
