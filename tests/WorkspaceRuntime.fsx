#r "System.Drawing"
#r "System.Windows.Forms"
#r "Debug/Win32.dll"
#r "Debug/WindowTabs.exe"
open System
open System.IO
open System.Collections.Generic
open System.Windows.Forms
open Bemo
open Bemo.Json
open System.Runtime.InteropServices
open Microsoft.Win32.SafeHandles
open Bemo.Win32
let mutable assertions = 0
let check condition message =
    assertions <- assertions+1
    if not condition then failwith message
let rejects action message =
    let mutable rejected = false
    try action() with _ -> rejected <- true
    check rejected message
// Drive one modal fixture on its first idle event; no polling, retry or real input.
let withModal title (act:Form -> unit) show =
    let mutable executed = false
    let mutable failure : exn option = None
    let mutable handler : EventHandler = null
    handler <- EventHandler(fun _ _ ->
        Application.Idle.RemoveHandler handler
        executed <- true
        let mutable dialog : Form option = None
        try
            let form = Application.OpenForms |> Seq.cast<Form> |> Seq.find(fun form -> form.Modal && form.Text=title)
            dialog <- Some form
            act form
        with error ->
            failure <- Some error
            dialog |> Option.iter(fun form -> form.DialogResult <- DialogResult.Cancel))
    Application.Idle.AddHandler handler
    let result = try show() finally Application.Idle.RemoveHandler handler
    failure |> Option.iter raise
    check executed "Synthetic dialog was not exercised"
    result
let processContextContracts directory =
    let started=DateTime.UtcNow.Ticks
    let valid=ProcessCommandLine.ValidateProviderObservation(42,started,42,started-started%10L,"synthetic fixture")
    check (valid.CommandLine="synthetic fixture" && valid.ProcessStartedUtcTicks=started) "Provider creation precision lost the exact process binding"
    for pid,ticks,line in [43,started,"fixture";42,started+10L,"fixture";42,0L,"fixture";42,started,null] do
        check (isNull(ProcessCommandLine.ValidateProviderObservation(42,started,pid,ticks,line).CommandLine)) "Missing command or reused PID accepted a provider identity"
    let selected=ProcessCommandLine.ValidateEnvironmentObservation(42,started,42,started,"VSCODE_APPDATA=A\u0000vscode_appdata=A\u0000OTHER=secret", "VSCODE_APPDATA")
    check (selected.Status="native-environment" && selected.Get("VSCODE_APPDATA")="A" && isNull(selected.Get("OTHER")))
          "Allowlisted environment selection exposed another value or rejected an identical duplicate"
    let ambiguous=ProcessCommandLine.ValidateEnvironmentObservation(42,started,42,started,"VSCODE_APPDATA=A\u0000vscode_appdata=B", "VSCODE_APPDATA")
    check (ambiguous.Status="environment-ambiguous" && isNull(ambiguous.Get("VSCODE_APPDATA")))
          "Conflicting case-insensitive environment duplicates were accepted"
    check ((ProcessCommandLine.ValidateEnvironmentObservation(42,started,42,started+1L,"VSCODE_APPDATA=A", "VSCODE_APPDATA")).Status="environment-identity-mismatch")
          "Environment validation accepted a changed process identity"
    check (isNull(ProcessCommandLine.ReadObserved(-1).CommandLine)) "Invalid process identity was read"
    if Environment.Is64BitOperatingSystem then
        check (not Environment.Is64BitProcess) "Cross-architecture regression must keep the real x86 host"
        use parent=Diagnostics.Process.GetCurrentProcess()
        let token=Guid.NewGuid().ToString("N")
        let start=Diagnostics.ProcessStartInfo(Path.Combine(__SOURCE_DIRECTORY__,"Debug","ProcessContextProbe.exe"),sprintf "%d %d %s" parent.Id (parent.StartTime.ToUniversalTime().Ticks) token)
        start.UseShellExecute<-false;start.CreateNoWindow<-true
        start.RedirectStandardInput<-true;start.RedirectStandardOutput<-true;start.RedirectStandardError<-true
        start.WorkingDirectory<-directory
        start.EnvironmentVariables.["WT_PROFILE_PROBE"]<-token
        use child=Diagnostics.Process.Start start
        try
            let ready=child.StandardOutput.ReadLine()
            check (ready="READY64|native-query|True") ("x64 synthetic peer could not bind the x86 reader: "+string ready)
            let nativeFile=child.StandardOutput.ReadLine()
            let windows=Environment.GetFolderPath(Environment.SpecialFolder.Windows)
            let configured=Path.Combine(windows,"System32","kernel32.dll")
            let configuredIdentity=WorkspaceProfilePath.ResolveFile configured
            let lookup=ProcessImagePath.LookupForImage(configured,true,windows)
            check (nativeFile="NATIVE_FILE|"+WorkspaceProfilePath.ResolveFile lookup) "x86 process-image lookup resolved a redirected file instead of the x64 peer's native file"
            check (configuredIdentity=WorkspaceProfilePath.ResolveFile(Path.Combine(windows,"SysWOW64","kernel32.dll")) && configuredIdentity<>WorkspaceProfilePath.ResolveFile lookup) "Configured System32 path no longer retains the launcher's normal WOW64 semantics"
            check (WorkspaceProfilePath.ResolveFile configured=configuredIdentity) "Process-image lookup changed global filesystem redirection"
            let observed=ProcessCommandLine.ReadObserved child.Id
            check (observed.Status="native-query" && observed.ProcessStartedUtcTicks=child.StartTime.ToUniversalTime().Ticks && not(isNull observed.CommandLine) && observed.CommandLine.Contains token)
                  (sprintf "x86 reader did not bind/read the x64 synthetic peer: status=%s started=%d expected=%d command=%b" observed.Status observed.ProcessStartedUtcTicks (child.StartTime.ToUniversalTime().Ticks) (not(isNull observed.CommandLine)))
            let environment=ProcessCommandLine.ReadEnvironmentObserved(child.Id,"WT_PROFILE_PROBE")
            check (environment.Status="native-environment" && environment.ProcessStartedUtcTicks=child.StartTime.ToUniversalTime().Ticks && environment.Get("WT_PROFILE_PROBE")=token)
                  "x86 reader did not bind/read the allowlisted x64 environment"
            printfn "CROSS_ARCHITECTURE_CONTEXT_VERIFIED: x86-to-x64 and x64-to-x86; no real applications"
            child.StandardInput.WriteLine("LIMITED");child.StandardInput.Flush()
            check (child.StandardOutput.ReadLine()="LIMITED_READY") "Synthetic peer could not establish query-limited-only access"
            let peer=Pid(child.Id)
            check (not peer.canQueryProcess) "Synthetic peer still grants the old full query right"
            check (not(ProcessCommandLine.ConfirmsImageOnly(child.Id,child.StartTime.ToUniversalTime().Ticks,peer.processImage.Image))) "Extra arguments on a different-architecture peer were discarded"
            check (WorkspaceProfilePath.ResolveFile(peer.processImage.LookupPath)=WorkspaceProfilePath.ResolveFile(Path.Combine(__SOURCE_DIRECTORY__,"Debug","ProcessContextProbe.exe")) && peer.processImage.ProcessStartedUtcTicks=child.StartTime.ToUniversalTime().Ticks) "Production Pid wrapper could not verify an image available through query-limited rights"
            printfn "QUERY_LIMITED_IMAGE_VERIFIED: full query denied, image and creation identity read; synthetic peer only"
        finally
            child.StandardInput.Close()
            if not(child.WaitForExit(5000)) then failwith "Synthetic context peer did not exit normally"
        check (child.ExitCode=0 && child.StandardError.ReadToEnd()="") "Synthetic context peer failed"
        check (isNull(ProcessImagePath.Read(child.Id).Image)) "Exited synthetic peer supplied a live image identity"
    check (isNull(ProcessImagePath.Read(-1).Image)) "Invalid image process identity was accepted"
    let native = @"C:\Windows\System32\fixture.exe"
    check (ProcessImagePath.LookupForImage(native,true,@"C:\Windows") = @"C:\Windows\Sysnative\fixture.exe") "Native process lookup did not bypass WOW64 redirection"
    check (ProcessImagePath.LookupForImage(@"\\?\C:\Windows\System32\fixture.exe",true,@"C:\Windows") = @"C:\Windows\Sysnative\fixture.exe") "Extended observed image bypassed the physical lookup policy"
    for path,reader in [native,false;@"C:\Windows\System32-copy\fixture.exe",true;@"C:\Windows\SysWOW64\fixture.exe",true] do
        check (ProcessImagePath.LookupForImage(path,reader,@"C:\Windows")=path) "Process-image rewrite affected an unrelated or configured path"
module ProfileFixtures =
    [<DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)>]
    extern SafeFileHandle private CreateFileW(string name,uint32 access,uint32 share,IntPtr security,uint32 disposition,uint32 flags,IntPtr template)
    [<DllImport("kernel32.dll",SetLastError=true)>]
    extern bool private DeviceIoControl(SafeFileHandle handle,uint32 code,byte[] input,int length,IntPtr output,int capacity,int& returned,IntPtr overlapped)
    [<DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)>]
    extern uint32 private GetShortPathNameW(string path,Text.StringBuilder result,uint32 capacity)
    [<DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)>]
    extern bool CreateHardLinkW(string path,string target,IntPtr security)
    let contained root path =
        let full = Path.GetFullPath path
        if not(full.StartsWith(Path.GetFullPath(root)+string Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)) then failwith "Fixture path escaped its directory"
        full
    let junction root link target =
        let link,target = contained root link,contained root target
        Directory.CreateDirectory link |> ignore
        let substitute = Text.Encoding.Unicode.GetBytes(@"\??\"+target)
        let printable = Text.Encoding.Unicode.GetBytes target
        let data = Array.zeroCreate<byte>(16+substitute.Length+2+printable.Length+2)
        let put offset (value:byte[]) = Array.Copy(value,0,data,offset,value.Length)
        put 0 (BitConverter.GetBytes 0xA0000003u)
        put 4 (BitConverter.GetBytes(uint16(data.Length-8)))
        put 10 (BitConverter.GetBytes(uint16 substitute.Length))
        put 12 (BitConverter.GetBytes(uint16(substitute.Length+2)))
        put 14 (BitConverter.GetBytes(uint16 printable.Length))
        put 16 substitute
        put (18+substitute.Length) printable
        use handle = CreateFileW(link,0x40000000u,7u,IntPtr.Zero,3u,0x02200000u,IntPtr.Zero)
        if handle.IsInvalid then raise(ComponentModel.Win32Exception(Marshal.GetLastWin32Error()))
        let mutable returned = 0
        if not(DeviceIoControl(handle,0x000900A4u,data,data.Length,IntPtr.Zero,0,&returned,IntPtr.Zero)) then
            raise(ComponentModel.Win32Exception(Marshal.GetLastWin32Error()))
    let shortPath path =
        let result = Text.StringBuilder(32768)
        let length = GetShortPathNameW(path,result,uint32 result.Capacity)
        if length=0u || length>=uint32 result.Capacity then None else Some(result.ToString())
    let physical root =
        let real,alias,sibling = Path.Combine(root,"physical real profile"),Path.Combine(root,"physical alias"),Path.Combine(root,"physical sibling")
        Directory.CreateDirectory real |> ignore
        Directory.CreateDirectory sibling |> ignore
        junction root alias real
        try
            printfn "PROFILE_PHASE direct"
            let direct = WorkspaceProfilePath.ObserveDirectory real
            printfn "PROFILE_PHASE junction"
            check (direct.SameAs(WorkspaceProfilePath.ObserveDirectory alias)) "Junction bypassed physical profile equality"
            check (not(direct.SameAs(WorkspaceProfilePath.ObserveDirectory sibling))) "Distinct profiles were conflated"
            check (direct.SameAs(WorkspaceProfilePath.ObserveDirectory(@"\\?\"+real))) "Extended drive alias bypassed profile equality"
            printfn "PROFILE_PHASE volume"
            check (direct.SameAs(WorkspaceProfilePath.ObserveDirectory direct.CanonicalPath)) "Volume GUID alias bypassed profile equality"
            printfn "PROFILE_PHASE images"
            let firstImages,secondImages,aliasImages = Path.Combine(root,"images one"),Path.Combine(root,"images two"),Path.Combine(root,"images alias")
            Directory.CreateDirectory firstImages |> ignore
            Directory.CreateDirectory secondImages |> ignore
            let firstExe,secondExe = Path.Combine(firstImages,"chrome.exe"),Path.Combine(secondImages,"chrome.exe")
            File.WriteAllText(firstExe,"synthetic fixture; never executed")
            File.Copy(firstExe,secondExe)
            let firstId,secondId = WorkspaceProfilePath.ResolveFile firstExe,WorkspaceProfilePath.ResolveFile secondExe
            check (firstId<>secondId && WorkspaceTargets.mayShareProfile firstExe secondExe (firstId=secondId)) "Copied installation bypassed implicit-profile ambiguity"
            junction root aliasImages firstImages
            try check (firstId=WorkspaceProfilePath.ResolveFile(Path.Combine(aliasImages,"chrome.exe"))) "Executable directory alias changed physical image identity"
            finally Directory.Delete(contained root aliasImages,false)
            printfn "PROFILE_PHASE missing"
            let missingReal,missingAlias = Path.Combine(real,"not-created","profile"),Path.Combine(alias,"not-created","profile")
            check ((WorkspaceProfilePath.ObserveDirectory missingReal).SameAs(WorkspaceProfilePath.ObserveDirectory missingAlias)) "Missing profile under a junction bypassed equality"
            check (not(Directory.Exists missingReal) && not(Directory.Exists missingAlias)) "Identity lookup created profile directories"
            printfn "PROFILE_PHASE rename"
            let future = WorkspaceProfilePath.ObserveDirectory missingReal
            let moved = contained root (Path.Combine(root,"physical renamed"))
            Directory.Move(contained root real,moved)
            try
                check (direct.SameAs(WorkspaceProfilePath.ObserveDirectory moved)) "Object identity was lost after fixture directory rename"
                check (future.SameAs(WorkspaceProfilePath.ObserveDirectory(Path.Combine(moved,"not-created","profile")))) "Missing profile lost its physical ancestor identity after rename"
            finally Directory.Move(moved,contained root real)
            printfn "PROFILE_PHASE shortname"
            match shortPath real with
            | Some short when not(String.Equals(short,real,StringComparison.OrdinalIgnoreCase)) ->
                check (direct.SameAs(WorkspaceProfilePath.ObserveDirectory short)) "Existing 8.3 alias bypassed physical identity"
                printfn "PROFILE_8DOT3_VERIFIED"
            | _ -> printfn "PROFILE_8DOT3_UNAVAILABLE: filesystem did not provide a distinct short name"
            let file = Path.Combine(root,"not-a-directory")
            File.WriteAllText(file,"fixture")
            rejects (fun () -> WorkspaceProfilePath.ObserveDirectory file |> ignore) "File was accepted as a profile directory"
            rejects (fun () -> WorkspaceProfilePath.ObserveDirectory(Path.Combine(file,"child")) |> ignore) "File parent was treated as missing"
            for leaf in ["future.";"future ";"file:stream";"NUL";"COM1.txt";"future~1"] do
                rejects (fun () -> WorkspaceProfilePath.ObserveDirectory(Path.Combine(real,leaf)) |> ignore) "Unverifiable missing suffix was accepted"
            rejects (fun () -> WorkspaceProfilePath.ObserveDirectory @"\\server.invalid\share\profile" |> ignore) "Network identity fell back to lexical comparison"
            rejects (fun () -> WorkspaceProfilePath.ObserveDirectory @"\\.\C:\profile" |> ignore) "Device namespace was accepted"
            rejects (fun () -> WorkspaceProfilePath.ObserveDirectory(@"\\?\"+real+ @"\..\physical sibling") |> ignore) "Noncanonical extended path was accepted"
            printfn "PROFILE_PHASE broken"
            let brokenTarget,brokenLink = Path.Combine(root,"removed target"),Path.Combine(root,"broken alias")
            Directory.CreateDirectory brokenTarget |> ignore
            junction root brokenLink brokenTarget
            Directory.Delete(contained root brokenTarget,false)
            try rejects (fun () -> WorkspaceProfilePath.ObserveDirectory(Path.Combine(brokenLink,"child")) |> ignore) "Dangling junction was treated as a missing profile"
            finally Directory.Delete(contained root brokenLink,false)
        finally Directory.Delete(contained root alias,false)
        real
let receiptContracts directory =
    let terminal=WorkspaceTargets.terminal @"C:\Projects\B" "PowerShell"
    let codexId=Guid.NewGuid().ToString("D")
    let codex=WorkspaceTargets.codexSession @"C:\Projects\C" @"C:\Tools\codex.exe" codexId
    check (not terminal.requiresConfirmation && not codex.requiresConfirmation &&
           WorkspaceTargets.automaticTarget @"C:\Apps\wt.exe" terminal && WorkspaceTargets.automaticTarget @"C:\Apps\WindowsTerminal.exe" codex)
          "Documented Terminal/Codex targets remained manual-only"
    let oldTerminal={terminal with requiresConfirmation=true}
    check (WorkspaceTargets.automaticTarget @"C:\Apps\wt.exe" oldTerminal)
          "A previously saved documented Terminal target was not upgraded at runtime"
    let receiptTitle="WindowTabs-"+Guid.NewGuid().ToString("N")
    let launched=WorkspaceTargets.withTerminalReceiptTitle receiptTitle terminal
    check (launched=["--window";"new";"new-tab";"--title";receiptTitle;"--suppressApplicationTitle";"--startingDirectory";@"C:\Projects\B";"--profile";"PowerShell"])
          "Terminal receipt title changed the requested profile or directory"
    check (WorkspaceTargets.terminalImageMetadata @"C:\Program Files\WindowsApps\Microsoft.WindowsTerminal\WindowsTerminal.exe" "WindowsTerminal.exe" "Windows Terminal" "Microsoft Corporation")
          "Official Windows Terminal image metadata was rejected"
    check (not(WorkspaceTargets.terminalImageMetadata @"C:\Apps\WindowsTerminal.exe" "WindowsTerminal.exe" "Other Terminal" "Microsoft Corporation"))
          "A lookalike Terminal image was accepted"
    let oldWindow={hwnd=IntPtr(41);pid=7;processStarted=10L;generation=1L}
    let newWindow={hwnd=IntPtr(42);pid=7;processStarted=10L;generation=1L}
    check (WorkspaceTargets.terminalWindowReceiptCurrent [oldWindow] receiptTitle receiptTitle newWindow)
          "A fresh exact-title Terminal window was rejected"
    check (not(WorkspaceTargets.terminalWindowReceiptCurrent [oldWindow] receiptTitle receiptTitle oldWindow) &&
           not(WorkspaceTargets.terminalWindowReceiptCurrent [] receiptTitle "another-title" newWindow))
          "A baseline or wrong-title Terminal window satisfied the launch receipt"
    let threadId=Guid.NewGuid()
    let threadTarget=WorkspaceTargets.codexThread (threadId.ToString("D"))
    check (threadTarget.arguments=["codex://threads/"+threadId.ToString("D")] &&
           threadTarget.identityArgument=threadTarget.arguments.Head && not threadTarget.requiresConfirmation &&
           WorkspaceTargets.codexThreadId threadTarget=Some threadId &&
           WorkspaceTargets.automaticTarget @"C:\Apps\ChatGPT.exe" threadTarget)
          "The official Codex thread deep link was not preserved as an automatic identity"
    check (WorkspaceTargets.automaticTarget @"C:\Apps\ChatGPT.exe" {threadTarget with requiresConfirmation=true})
          "A previously saved exact Codex deep link was not upgraded at runtime"
    let pasted=WorkspaceTargets.codexThread ("codex://threads/"+threadId.ToString("D").ToUpperInvariant())
    check (pasted=threadTarget && WorkspaceTargetEditor.values "ChatGPT.exe" (Some pasted)=(7,threadTarget.identityArgument,"",""))
          "A copied Codex thread deep link was not normalized or decoded by the editor"
    for invalid in ["";Guid.Empty.ToString("D");"https://chatgpt.com/c/"+threadId.ToString("D");
                    "codex://threads/new";"codex://threads/"+threadId.ToString("D")+"?window=new";
                    "codex://settings";"codex://threads/"+threadId.ToString("D")+"/extra";
                    "codex://threads/"+threadId.ToString("D")+"/";
                    "codex://user@threads/"+threadId.ToString("D");
                    "codex://threads:123/"+threadId.ToString("D")] do
        rejects (fun () -> WorkspaceTargets.codexThread invalid |> ignore) "An unsupported Codex deep link was accepted"
    check (WorkspaceTargets.codexDesktopMetadata @"C:\Program Files\WindowsApps\OpenAI.Codex\app\ChatGPT.exe" "chrome.exe" "Codex" "OpenAI OpCo, LLC")
          "Official Codex desktop image metadata was rejected"
    check (not(WorkspaceTargets.codexDesktopMetadata @"C:\Apps\ChatGPT.exe" "chrome.exe" "Google Chrome" "Google LLC") &&
           WorkspaceTargets.codexThreadReceiptCurrent [oldWindow] newWindow &&
           not(WorkspaceTargets.codexThreadReceiptCurrent [oldWindow] oldWindow))
          "A lookalike image or baseline window satisfied the Codex thread receipt"
    for tail in [["--title";"shared"];["--title=shared"];["--TITLE";"shared"];
                 ["--useApplicationTitle"];["--suppressApplicationTitle=false"];
                 ["cmd.exe";"/k";"title";"shared"];
                 ["--profile";"PowerShell";"--profile";"Command Prompt"];
                 ["new-tab";"--profile";"Command Prompt"];
                 [@"\tools\codex.exe";"resume";codexId];
                 [@"C:tools\codex.exe";"resume";codexId]] do
        let custom={terminal with arguments=terminal.arguments@tail;requiresConfirmation=true}
        check (not(WorkspaceTargets.automaticTarget @"C:\Apps\wt.exe" custom))
              "A custom Terminal tail was upgraded from manual binding"
        rejects (fun () -> WorkspaceTargets.withTerminalReceiptTitle receiptTitle custom |> ignore)
                "A caller-controlled Terminal tail bypassed the causal receipt"
    let document=Path.Combine(directory,"independent.txt")
    File.WriteAllText(document,"Synthetic independent document")
    use window=new Form(Text=document+" - Notepad++",ShowInTaskbar=false)
    use buffer=new TextBox(Text=File.ReadAllText document)
    window.Controls.Add buffer
    window.Show()
    let executable=Diagnostics.Process.GetCurrentProcess().MainModule.FileName
    let title="independent.txt - Notepad++"
    let target=WorkspaceTargets.notepadPlusPlus document false
    let slot=WorkspaceWindow(name="N-document",processPath=executable,title=title)
    let id=SlotId(Guid.NewGuid())
    slot.slotId<-Some id
    let group=WorkspaceGroup(name="N")
    let assignment() =
        WorkspaceAssignment.plan [id] [window.Handle] (fun _ hwnd ->
            let candidate=OS().windowFromHwnd hwnd
            WorkspaceTargets.matches executable title target executable candidate.text target.arguments)
    check (window.Visible && buffer.Text="Synthetic independent document" && assignment()=[id,None])
          "Visible fixture with a different caption was assigned despite the exact title contract"
    check (WorkspaceTargets.matchesWindowReceipt executable target executable target.arguments)
          "An exact window receipt still depended on the provisional caption"
    check (not(WorkspaceTargets.matchesProcessReceipt executable title target executable window.Text target.arguments))
          "A process receipt assigned an unrelated same-process window"
    let notepadExe = @"C:\Apps\notepad++.exe"
    check (WorkspaceTargets.matchesProcessReceipt notepadExe title target notepadExe (Path.GetFileName(document)+" - Notepad++") target.arguments)
          "Notepad++ basename title did not bind the launched document"
    check (WorkspaceTargets.matchesProcessReceipt notepadExe title target notepadExe (document+" - Notepad++") target.arguments)
          "Notepad++ full-path title did not bind the launched document"
    check (not(WorkspaceTargets.matchesProcessReceipt notepadExe title target notepadExe "Preferences - Notepad++" target.arguments))
          "Notepad++ process receipt assigned an unrelated same-process window"
    let sessionTarget=WorkspaceTargets.notepadPlusPlus (Path.Combine(directory,"session.xml")) true
    check (not(WorkspaceTargets.matchesProcessReceipt notepadExe title sessionTarget notepadExe "session.xml - Notepad++" sessionTarget.arguments))
          "A Notepad++ session file caption was treated as the restored document"
    window.Text<-title
    check (assignment()=[id,Some window.Handle]) "Exact caption control did not match"
    let observed=WorkspaceRuntime.stamp window.Handle |> Option.get
    let mutable plannedIdentity="expected"
    let receiptMatch()=plannedIdentity="expected"
    check (WorkspaceTargets.receiptStillCurrent receiptMatch (fun _ -> Some observed) observed)
          "An unchanged receipt was rejected before claim"
    plannedIdentity<-"changed"
    check (not(WorkspaceTargets.receiptStillCurrent receiptMatch (fun _ -> Some observed) observed))
          "A receipt changed after planning remained eligible for claim"
    plannedIdentity<-"expected"
    check (not(WorkspaceTargets.receiptStillCurrent receiptMatch (fun _ -> Some {observed with generation=observed.generation+1L}) observed))
          "A changed window observation remained eligible for claim"
    let clean=WorkspaceRestoreResult.Of("N",1,[],[])
    let pending={clean with restored=0;pending=[(group :> Dynamic),slot]}
    let membership={slot={workspace=WorkspaceId(Guid.NewGuid());slot=id};group=GroupId(Guid.NewGuid());window=observed}
    let verify result claims observe baseline =
        WorkspaceAcceptanceSupport.requireReceipts "N" [id] result claims observe baseline
    let message action =
        try action(); "" with :? InvalidOperationException as error -> error.Message
    let noClaim=message(fun () -> verify pending (fun () -> []) (fun _ -> failwith "unexpected observation") Set.empty)
    check (noClaim.Contains("pending=1 [N-document(") && noClaim.Contains("restoreErrors=0") &&
           noClaim.Contains("claims=0 expected=1 observations=[none to check]")) "Pending slot and zero memberships were conflated"
    let current()=[membership]
    let failed={clean with failed=["N-document","synthetic placement failure"]}
    let error=message(fun () -> verify failed current (fun _ -> Some observed) Set.empty)
    check (error.Contains("pending=0") && error.Contains("restoreErrors=1 [N-document => synthetic placement failure]") &&
           error.Contains("claims=1 expected=1") && error.Contains("=current]")) "Restore failure lost its slot or independent current observation"
    for status,observe in ["changed",(fun _ -> Some {observed with generation=observed.generation+1L});
                           "absent",(fun _ -> None); "unverifiable:InvalidOperationException",(fun _ -> invalidOp "synthetic denial")] do
        check ((message(fun () -> verify clean current observe Set.empty)).Contains("="+status+"]")) ("Lost observation status "+status)
    check ((message(fun () -> verify clean current (fun _ -> Some observed) (Set.singleton window.Handle))).Contains("=baseline]")) "Baseline fixture became eligible"
    check ((message(fun () -> verify pending (fun () -> invalidOp "synthetic registry failure") (fun _ -> None) Set.empty)).Contains("claims=unavailable")) "Registry failure appeared as zero memberships"
    verify clean current WorkspaceRuntime.observe Set.empty

let acceptanceContracts directory =
    receiptContracts directory
    let mutable busy=false
    let errors=ResizeArray<string*string*string>()
    use panelOutput=new TextBox()
    let mutable failed=false
    let blocked=WorkspaceAcceptanceSupport.reportOperationBlock (fun () -> failed<-true) panelOutput.AppendText
                    (fun stage status detail -> errors.Add(stage,status,detail))
    let run workspace = WorkspaceAcceptanceSupport.runOperation (fun value -> busy<-value)
                            blocked workspace "open"
    let mutable finishA=ignore
    let mutable completedC=0
    run "A" (fun complete -> finishA<-complete) (fun () ->
        run "C" (fun _ -> invalidOp "related-implicit-profile") (fun () -> completedC<-completedC+1))
    check (busy && errors.Count=0) "Seed reported a failure before the deferred A completion"
    finishA()
    check (not busy && failed && completedC=0 && Seq.toList errors=[("host","BLOCKED","C open: related-implicit-profile")] &&
           panelOutput.Text="BLOCKED C open: related-implicit-profile")
          "Deferred A-to-C preflight failure did not reach the host error reporter exactly once"
    let root=Path.Combine(directory,"acceptance-contract")
    for name in ["A";"C";"web"] do Directory.CreateDirectory(Path.Combine(root,name)) |> ignore
    let raw=JObject()
    raw.["schema"]<-JValue(1);raw.["approval"]<-JValue("REQUIRED");raw.["runId"]<-JValue(Guid.NewGuid().ToString("D"))
    raw.["runRoot"]<-JValue(root);raw.["port"]<-JValue(57001)
    let apps,targets=JArray(),JArray()
    for key,workspace,kind,exe in ["A-code","A","vscode","Code.exe";"C-document","C","notepad","notepad++.exe";"C-browser","C","chrome","chrome.exe";"N-document","N","notepad","notepad++.exe"] do
        let path=Path.Combine(root,exe)
        File.WriteAllText(path,"synthetic data, never executed")
        let app=JObject()
        app.["kind"]<-JValue(kind);app.["path"]<-JValue(path);app.["sha256"]<-JValue(WorkspaceAcceptanceSupport.hash path);app.["status"]<-JValue("PRESENT_NOT_EXECUTED")
        apps.Add app
        let target=JObject()
        target.["key"]<-JValue(key);target.["kind"]<-JValue(kind);target.["workspace"]<-JValue(workspace)
        let profile=Path.Combine(root,workspace,kind)
        Directory.CreateDirectory profile |> ignore
        target.["profile"]<-JValue(profile)
        target.["resource"]<-JValue(if kind="chrome" then "http://127.0.0.1:57001/c.html" else Path.Combine(root,workspace,"fixture.txt"))
        target.["title"]<-JValue("Synthetic")
        targets.Add target
    raw.["executables"]<-apps;raw.["targets"]<-targets
    raw.["rootIdentity"]<-JValue(WorkspaceAcceptanceSupport.proof root true)
    let assets=JArray()
    for relative in ["A/fixture.txt";"C/fixture.txt";"N/fixture.txt";"web/c.html";".acceptance-owner.txt"] do
        let file=Path.Combine(root,relative)
        File.WriteAllText(file,if relative=".acceptance-owner.txt" then raw.["runId"].Value<string>() else "owned synthetic acceptance data")
        let asset=JObject()
        asset.["path"]<-JValue(file);asset.["sha256"]<-JValue(WorkspaceAcceptanceSupport.hash file)
        asset.["identity"]<-JValue(WorkspaceAcceptanceSupport.proof file false);asset.["mutable"]<-JValue(false)
        assets.Add asset
    raw.["assets"]<-assets
    raw.["blocked"]<-JArray()
    let support=JArray()
    for file in WorkspaceAcceptanceSupport.supportPaths do
        let entry=JObject()
        entry.["path"]<-JValue(file);entry.["sha256"]<-JValue(WorkspaceAcceptanceSupport.hash file)
        support.Add entry
    raw.["supportFiles"]<-support
    let path=Path.Combine(root,"plan.json")
    File.WriteAllText(path,raw.ToString())
    let plan=WorkspaceAcceptanceSupport.read path
    let codeTarget=plan.targets |> List.find(fun target -> target.kind="vscode")
    let codeArgs=(WorkspaceAcceptanceSupport.targetData codeTarget).arguments
    for flag in ["--user-data-dir";"--shared-data-dir"] do
        check ((codeArgs |> List.pairwise |> List.filter(fun (name,_) -> name=flag))=[(flag,codeTarget.profile)])
              ("Companion VS Code storage escaped the prepared profile: "+flag)
    let sharedStore=Path.Combine(codeTarget.profile,"sharedStorage")
    ProfileFixtures.junction root sharedStore (Path.Combine(root,"C"))
    try rejects (fun () -> WorkspaceAcceptanceSupport.authorize plan plan.hash) "Companion admitted a redirected VS Code shared store"
    finally Directory.Delete(ProfileFixtures.contained root sharedStore,false)
    let catalog=WorkspaceAcceptanceSupport.initialCatalog plan.runId plan.targets
    check (catalog |> List.map(fun workspace -> workspace.name) = ["A";"B";"C";"N"]) "Initial acceptance catalog lost workspace order or empty B"
    let saved=catalog |> List.map(fun workspace -> workspace.serialize())
    let slots=saved |> List.collect(fun workspace -> WorkspaceDocument.objects workspace "groups") |> List.collect(fun group -> WorkspaceDocument.objects group "windows")
    check (slots.Length=4 && (slots |> List.map(fun slot -> slot.["zorder"].Value<int>()))=[0;0;1;0]) "Acceptance slot zorder is missing or is not indexed separately within each group"
    check (slots |> List.forall(fun slot -> slot.["vendor.acceptance"].Value<string>()=plan.runId)) "Acceptance serialization dropped the run marker"
    for workspace in catalog do
        let expected=plan.targets |> List.filter(fun target -> target.workspace=workspace.name)
        let actual=workspace.groups.list |> List.collect(fun group -> (group :?> WorkspaceGroup).windows.list |> List.map(fun slot -> slot :?> WorkspaceWindow))
        check ((actual |> List.map(fun slot -> slot.name,slot.processPath,slot.launchTarget)) = (expected |> List.map(fun target -> target.key,target.executable,Some(WorkspaceAcceptanceSupport.targetData target)))) "Shared acceptance builder changed the exact slot target"
    let browserTarget=plan.targets |> List.find(fun target -> target.key="C-browser")
    let browserCatalog=WorkspaceAcceptanceSupport.initialCatalog plan.runId [browserTarget]
    let browserSlots=browserCatalog |> List.collect(fun ws -> ws.groups.list |> List.collect(fun group -> (group :?> WorkspaceGroup).windows.list |> List.map(fun slot -> (slot :?> WorkspaceWindow).name)))
    let onlyBrowser=browserSlots=["C-browser"]
    let emptyA=browserCatalog |> List.exists(fun ws -> ws.name="A" && ws.groups.count=0)
    check (onlyBrowser && emptyA)
          "Browser-only catalog retained a Code/Notepad slot or lost the optional protected workspace"
    let app=Path.Combine(__SOURCE_DIRECTORY__,"Debug","WindowTabs.exe")
    for name,expected in ["N",["N-document"];"C",["C-document";"C-browser"]] do
        let workspace=catalog |> List.find(fun ws -> ws.name=name)
        let (WorkspaceId id)=workspace.workspaceId.Value
        let link=Path.Combine(directory,name+".lnk")
        WorkspaceShortcut.Save(link,app,directory,id)
        workspace.name<-name+" renamed"
        let parsed=WorkspaceAcceptanceSupport.shortcutId link app directory
        let resolved=catalog |> List.filter(fun ws -> ws.workspaceId=Some parsed) |> List.exactlyOne
        let keys=resolved.groups.list |> List.collect(fun group -> (group :?> WorkspaceGroup).windows.list |> List.map(fun item -> (item :?> WorkspaceWindow).name))
        check (keys=expected) "Shortcut did not retain the complete isolated workspace after rename"
        rejects (fun () -> WorkspaceAcceptanceSupport.shortcutId link app root |> ignore) "Shortcut reader accepted an unexpected catalog directory"
        workspace.name<-name
    let ids=slots |> List.map(fun slot -> slot.["slotId"].Value<string>())
    check ((ids |> Set.ofList |> Set.count)=4 && (ids |> List.forall(fun id -> Guid.Parse(id)<>Guid.Empty))) "Acceptance initial slots have missing or duplicate identities"
    let cGroup=WorkspaceDocument.objects saved.[2] "groups" |> List.exactlyOne
    let panes=WorkspaceDocument.objects (cGroup.["split"] :?> JObject) "panes"
    check ((panes |> List.map(fun pane -> pane.["slotId"].Value<string>()))=List.take 2 ids.Tail && cGroup.["split"].["vendor.split"].Value<int>()=7) "Acceptance split references or unknown split data changed during initialization"
    let mutable dispatched=0
    rejects (fun () -> WorkspaceAcceptanceSupport.dispatch plan "" (fun () -> dispatched<-dispatched+1)) "Acceptance dispatched without explicit approval"
    rejects (fun () -> WorkspaceAcceptanceSupport.dispatch plan (String.replicate 64 "0") (fun () -> dispatched<-dispatched+1)) "Acceptance accepted another plan hash"
    check (dispatched=0) "Rejected approval reached the backend"
    WorkspaceAcceptanceSupport.dispatch plan plan.hash (fun () -> dispatched<-dispatched+1)
    check (dispatched=1) "Explicit synthetic backend was not dispatched"
    let interactive:WorkspaceAcceptanceSupport.DesktopObservation={station="WinSta0";threadDesktop="Default";inputDesktop="Default";session=1;interactive=true}
    WorkspaceAcceptanceSupport.requireInteractiveDesktop interactive
    for invalid in [{interactive with threadDesktop="CodexSandboxDesktop-test"};{interactive with threadDesktop="Other";inputDesktop="Other"};{interactive with inputDesktop="Winlogon"};{interactive with station="OtherStation"};{interactive with session=0};{interactive with interactive=false}] do
        rejects (fun () -> WorkspaceAcceptanceSupport.acquireWithDesktop (fun () -> invalid) plan) "Noninteractive desktop consumed an acceptance plan"
    rejects (fun () -> WorkspaceAcceptanceSupport.acquireWithDesktop (fun () -> invalidOp "Desktop unobservable") plan) "An unobservable desktop consumed an acceptance plan"
    let reservation=new Net.Sockets.TcpListener(Net.IPAddress.Loopback,0)
    reservation.Start()
    try
        let busyPort=(reservation.LocalEndpoint :?> Net.IPEndPoint).Port
        let busyPlan={plan with port=busyPort}
        rejects (fun () -> WorkspaceAcceptanceSupport.acquireWithLoopbackWithDesktop (fun () -> interactive) busyPlan |> ignore) "A loopback bind failure did not block before consumption"
        check (not(File.Exists(Path.Combine(plan.root,"execution.started")))) "An unavailable loopback port consumed the single-use plan"
    finally reservation.Stop()
    let actualDesktop=WorkspaceAcceptanceSupport.observeDesktop()
    check (actualDesktop.threadDesktop<>actualDesktop.inputDesktop) "Acceptance guard regression must execute on the hidden test desktop"
    rejects (fun () -> WorkspaceAcceptanceSupport.acquire plan) "Real acquisition accepted the actual hidden regression desktop"
    check (not(File.Exists(Path.Combine(plan.root,"execution.started")))) "Desktop preflight created the single-use marker before rejecting"
    printfn "ACTUAL_HIDDEN_DESKTOP_REJECTED: station=%s thread=%s input=%s" actualDesktop.station actualDesktop.threadDesktop actualDesktop.inputDesktop
    let listener=WorkspaceAcceptanceSupport.acquireWithLoopbackWithDesktop (fun () -> interactive) {plan with port=0}
    listener.Stop()
    rejects (fun () -> WorkspaceAcceptanceSupport.acquireWithDesktop (fun () -> interactive) plan) "Acceptance run was replayed or acquired twice"
    let scope,contents=WorkspaceAcceptanceSupport.seedConfirmations()
    use scopeControl=scope
    use contentsControl=contents
    check (not scope.Checked && not contents.Checked && not contents.Enabled) "Application contents were confirmed or enabled before launch"
    scope.Checked<-true
    check (not contents.Checked && not contents.Enabled) "Prepared-path review falsely confirmed application contents"
    rejects (fun () -> WorkspaceAcceptanceSupport.requireSeedContents true false true) "Content confirmation passed before a launch attempt"
    rejects (fun () -> WorkspaceAcceptanceSupport.requireSeedContents true true false) "Prepared-path review replaced actual application-content confirmation"
    rejects (fun () -> WorkspaceAcceptanceSupport.requireSeedContents false true true) "Application-content confirmation replaced prepared-path review"
    WorkspaceAcceptanceSupport.requireSeedContents true true true
    let code=plan.targets |> List.find(fun target -> target.kind="vscode") |> WorkspaceAcceptanceSupport.targetData
    check (List.contains "--disable-extensions" code.arguments && List.contains "--extensions-dir" code.arguments) "Acceptance Code could activate installed user extensions"
    let npp=plan.targets |> List.find(fun target -> target.kind="notepad") |> WorkspaceAcceptanceSupport.targetData
    check (List.contains "-multiInst" npp.arguments && List.contains "-noPlugin" npp.arguments && (npp.arguments |> List.exists(fun arg -> arg.StartsWith("-settingsDir="+root)))) "Acceptance Notepad++ uses user settings/plugins"
    File.AppendAllText(path," ")
    rejects (fun () -> WorkspaceAcceptanceSupport.dispatch plan plan.hash (fun () -> dispatched<-dispatched+1)) "Plan modification retained old approval"
    File.WriteAllText(path,raw.ToString())
    File.AppendAllText(plan.targets.Head.executable,"changed")
    rejects (fun () -> WorkspaceAcceptanceSupport.dispatch plan plan.hash (fun () -> dispatched<-dispatched+1)) "Changed executable retained approval"
    check (dispatched=1) "A rejected plan or executable called the backend"
    rejects (fun () -> WorkspaceAcceptanceSupport.inside root (Path.Combine(root,"..","outside")) |> ignore) "Acceptance data escaped the run root"
    raw.["targets"].[2].["resource"]<-JValue("https://chatgpt.com/")
    File.WriteAllText(path,raw.ToString())
    rejects (fun () -> WorkspaceAcceptanceSupport.read path |> ignore) "Native/chat/network target was accepted as a loopback fixture"
    raw.["targets"].[2].["resource"]<-JValue("http://127.0.0.1:57001/c.html")
    File.WriteAllText(path,raw.ToString())
    let resource=Path.Combine(root,"A","fixture.txt")
    let saved=resource+".saved"
    let outside=Path.Combine(directory,"outside-fixture.txt")
    File.WriteAllText(outside,"outside the acceptance data root")
    File.Move(resource,saved)
    try
        if not(ProfileFixtures.CreateHardLinkW(resource,outside,IntPtr.Zero)) then raise(ComponentModel.Win32Exception(Marshal.GetLastWin32Error()))
        rejects (fun () -> WorkspaceAcceptanceSupport.read path |> ignore) "Linked resource outside run scope was accepted"
    finally
        if File.Exists resource then File.Delete resource
        File.Move(saved,resource)
    let oldRoot=ProfileFixtures.contained directory (root+"-original")
    let outsideRoot=Path.GetFullPath(Path.Combine(__SOURCE_DIRECTORY__,"..","..",".tools","acceptance-evidence","root-alias-"+Guid.NewGuid().ToString("N")))
    Directory.CreateDirectory outsideRoot |> ignore
    Directory.Move(ProfileFixtures.contained directory root,oldRoot)
    try
        File.Copy(Path.Combine(oldRoot,"plan.json"),Path.Combine(outsideRoot,"plan.json"))
        let workspaceRoot=Path.GetFullPath(Path.Combine(__SOURCE_DIRECTORY__,"..",".."))
        ProfileFixtures.junction workspaceRoot root outsideRoot
        rejects (fun () -> WorkspaceAcceptanceSupport.read path |> ignore) "Retargeted run root outside physical Debug was accepted"
    finally
        if Directory.Exists root then Directory.Delete(ProfileFixtures.contained directory root,false)
        Directory.Move(oldRoot,ProfileFixtures.contained directory root)
    let line=WorkspaceAcceptanceSupport.eventLine plan.hash "cancel" "UNVERIFIED" "line one\nline two"
    check (line.IndexOfAny([|char 13;char 10|])<0 && JObject.ParseStrict(line).["planHash"].Value<string>()=plan.hash) "Acceptance evidence is not parseable one-record-per-line JSON"
    let eol=String([|char 13;char 10|])
    use request=new MemoryStream(System.Text.Encoding.ASCII.GetBytes("GET /c.html HTTP/1.1"+eol+"Host: 127.0.0.1"+eol+eol))
    check (WorkspaceAcceptanceSupport.readRequest request) "Fragment-sized HTTP reads failed to parse the complete fixture request"
    use incomplete=new MemoryStream(System.Text.Encoding.ASCII.GetBytes("GET /c.html HTTP/1.1"))
    rejects (fun () -> WorkspaceAcceptanceSupport.readRequest incomplete |> ignore) "Truncated fixture HTTP request was accepted"
    check (not(WorkspaceAcceptanceSupport.completedExit plan.hash (WorkspaceAcceptanceSupport.eventLine plan.hash "exit" "INCOMPLETE" "pending"))) "Host process completion was confused with successful acceptance"
    check (WorkspaceAcceptanceSupport.completedExit plan.hash (WorkspaceAcceptanceSupport.eventLine plan.hash "exit" "COMPANION_CYCLE_COMPLETED_NATIVE_SCENARIO_BLOCKED" "subset only")) "Companion success classification lost its native-scenario limitation"
    let portable=Environment.GetEnvironmentVariable("VSCODE_PORTABLE")
    try
        Environment.SetEnvironmentVariable("VSCODE_PORTABLE",root)
        rejects WorkspaceAcceptanceSupport.isolationEnvironment "Portable environment override was not blocked"
    finally Environment.SetEnvironmentVariable("VSCODE_PORTABLE",portable)
    let observed={hwnd=IntPtr(123);pid=1;processStarted=1L;generation=1L}
    check (not(WorkspaceAcceptanceSupport.eligible (Set.singleton observed.hwnd) (Some observed) observed)) "Baseline window was selectable for acceptance binding"
    check (not(WorkspaceAcceptanceSupport.eligible Set.empty (Some {observed with generation=2L}) observed)) "Reused HWND was selectable with a stale observation"
    check (WorkspaceAcceptanceSupport.eligible Set.empty (Some observed) observed) "A current explicit synthetic selection was rejected"
    let launched={observed with hwnd=IntPtr(observed.hwnd.ToInt64()+1L);pid=observed.pid+1;processStarted=observed.processStarted+1L;generation=1L}
    check (WorkspaceTargets.profileProcessReceiptCurrent observed.processStarted [observed] launched)
          "A new Chrome family window was not accepted by its causal profile receipt"
    check (not(WorkspaceTargets.profileProcessReceiptCurrent observed.processStarted [observed] observed))
          "A pre-existing Chrome window satisfied a new profile receipt"
    check (not(WorkspaceTargets.profileProcessReceiptCurrent (launched.processStarted+1L) [observed] launched))
          "A Chrome window older than the launch satisfied its profile receipt"
    let mutable completed=0
    for step in WorkspaceAcceptanceSupport.cases do completed<-WorkspaceAcceptanceSupport.next completed step
    check (completed=8) "Acceptance cycle omitted a required case"
    rejects (fun () -> WorkspaceAcceptanceSupport.next 0 "cleanup" |> ignore) "Acceptance case order was bypassed"
    match Environment.GetEnvironmentVariable("WT_ACCEPTANCE_PREPARED_PATH") with
    | value when not(String.IsNullOrWhiteSpace value) ->
        let proposal=WorkspaceAcceptanceSupport.read value
        WorkspaceAcceptanceSupport.authorize proposal proposal.hash
        let prepared=WorkspaceAcceptanceSupport.initialCatalog proposal.runId proposal.targets
        check ((prepared |> List.map(fun workspace -> workspace.serialize()) |> List.collect(fun workspace -> WorkspaceDocument.objects workspace "groups") |> List.collect(fun group -> WorkspaceDocument.objects group "windows") |> List.length)=4) "Actual prepared targets failed the shared host initialization round trip"
        check (proposal.targets.Length=4 && not(File.Exists(Path.Combine(proposal.root,"execution.started")))) "Prepared plan is invalid or was already consumed"
        for target in proposal.targets do check (WorkspaceAcceptanceSupport.hash target.executable=target.executableHash) "Installed executable differs from proposal"
        printfn "PREPARED_PLAN_READ_ONLY_VALIDATED=%s" proposal.hash
    | _ -> ()
    printfn "ACCEPTANCE_CONTRACTS_SYNTHETIC_ONLY: approval, scope, binaries, manual selection, ordered cycle"
let main() =
    let reference = {workspace=WorkspaceId(Guid.NewGuid());slot=SlotId(Guid.NewGuid())}
    let groupId = GroupId(Guid.NewGuid())
    let observed = {hwnd=IntPtr(99);pid=1;processStarted=1L;generation=1L}
    let vanished=IntPtr(98)
    check (WorkspaceRuntime.currentCandidates (fun hwnd -> if hwnd=vanished then None else Some observed) [vanished;observed.hwnd]=[observed.hwnd,observed])
          "A vanished preflight HWND remained a profile candidate"
    rejects (fun () -> WorkspaceRuntime.currentCandidates (fun _ -> invalidOp "unreadable") [observed.hwnd] |> ignore)
            "An unreadable live preflight candidate was silently ignored"
    let mutable current = Some observed
    let mutable unavailable = false
    let observe _ = if unavailable then invalidOp "Access unavailable" else current
    let registry = WorkspaceRuntimeRegistry observe
    registry.Synchronize [reference,groupId]
    check (registry.Claim(reference,groupId,observed)) "Runtime claim failed"
    registry.Reserve(1,reference.workspace,groupId)
    unavailable <- true
    check ((registry.Owner observed.hwnd).IsSome && not(registry.CanJoin(1,IntPtr(100),[observed.hwnd]))) "Unavailable observation released ownership"
    check ((registry.Owners |> List.map fst)=[observed.hwnd]) "Validated owner snapshot lost a live claim"
    let closed = ResizeArray<IntPtr>()
    let checkpoint = WorkspaceCloseCheckpoint(registry.Snapshot reference.workspace,observe,closed.Add,DateTime.UtcNow)
    rejects (fun () -> checkpoint.Begin()) "Unverifiable target was closed"
    check (closed.Count=0) "Close preflight touched an unverifiable target"
    unavailable <- false
    let polling = WorkspaceCloseCheckpoint(registry.Snapshot reference.workspace,observe,closed.Add,DateTime.UtcNow.AddMinutes 1.0)
    polling.Begin()
    unavailable <- true
    rejects (fun () -> polling.Poll(DateTime.UtcNow) |> ignore) "Unverifiable live window was treated as closed"
    unavailable <- false
    current <- Some {observed with generation=2L}
    check (polling.Poll(DateTime.UtcNow).IsNone) "A same-process identity transition aborted before the close deadline"
    current <- None
    check (polling.Poll(DateTime.UtcNow)=Some true) "A transient identity transition hid the eventual close"
    check ((registry.Owner observed.hwnd).IsNone) "Reused HWND kept stale ownership"
    check (not(registry.Release {slot=reference;group=groupId;window=observed})) "Stale release removed a new observation"
    current <- Some observed
    check (registry.Claim(reference,groupId,observed)) "Runtime claim could not be recreated for HWND reuse checks"
    let reused = WorkspaceCloseCheckpoint(registry.Snapshot reference.workspace,observe,closed.Add,DateTime.UtcNow.AddMinutes 1.0)
    reused.Begin()
    current <- Some {observed with pid=observed.pid+1;processStarted=observed.processStarted+1L;generation=observed.generation+1L}
    check (reused.Poll(DateTime.UtcNow)=Some true && closed.Count=2) "A replaced HWND was touched or kept the closed target pending"
    current <- Some observed
    let ambiguous = WorkspaceCloseCheckpoint([ {slot=reference;group=groupId;window=observed} ],observe,closed.Add,DateTime.UtcNow)
    ambiguous.Begin()
    current <- Some {observed with generation=observed.generation+1L}
    check (ambiguous.Poll(DateTime.UtcNow)=Some false && ambiguous.Detail="closed=0 live=0 ambiguous=1")
          "A same-process identity change passed or lost its close diagnostic at the deadline"
    let project,profile = @"C:\Projects\C.code-workspace",@"C:\Profiles\C"
    let code = WorkspaceTargets.vsCode project profile
    check (WorkspaceTargetEditor.values "Code.exe" (Some code)=(0,project,profile,"")) "VS Code project/profile editor changed target"
    rejects (fun () -> WorkspaceTargets.vsCode "relative" profile |> ignore) "Relative project was accepted"
    rejects (fun () -> WorkspaceTargets.chrome "https://chatgpt.com/c/example" "relative" |> ignore) "Relative browser profile was accepted"
    let browser = WorkspaceTargets.chrome "https://chatgpt.com/c/example" profile
    check (browser.arguments.Head="--user-data-dir="+profile && not browser.requiresConfirmation) "Chrome isolated profile target was lost"
    rejects (fun () -> WorkspaceTargets.chrome "file:///C:/data" profile |> ignore) "Non-web chat address was accepted"
    let document = WorkspaceTargets.notepadPlusPlus @"C:\Docs\C.txt" false
    let session = WorkspaceTargets.notepadPlusPlus @"C:\Docs\C.session.xml" true
    check (WorkspaceTargetEditor.values "notepad++.exe" (Some session)=(4,@"C:\Docs\C.session.xml","","")) "Notepad++ session editor degraded into document mode"
    check (List.contains "-nosession" document.arguments && not(List.contains "-nosession" session.arguments)) "Document/session launch semantics were mixed"
    let terminal = WorkspaceTargets.terminal @"C:\Projects\B" "PowerShell"
    check (WorkspaceTargetEditor.values "wt.exe" (Some terminal)=(5,"","PowerShell",@"C:\Projects\B") && not terminal.requiresConfirmation) "Terminal profile/directory editor corrupted target"
    let chat = Guid.NewGuid().ToString("D")
    let codex = WorkspaceTargets.codexSession @"C:\Projects\C" @"C:\Tools\codex.exe" chat
    check (WorkspaceTargetEditor.values "wt.exe" (Some codex)=(6,chat,@"C:\Tools\codex.exe",@"C:\Projects\C") && not codex.requiresConfirmation) "Codex resume identity was lost"
    rejects (fun () -> WorkspaceTargets.codexSession @"C:\Projects\C" @"C:\Tools\codex.exe" "invented-chat" |> ignore) "Fabricated session identity was accepted"
    rejects (fun () -> WorkspaceTargets.vsCode @"C:relative" profile |> ignore) "Drive-relative profile/project was accepted"
    rejects (fun () -> WorkspaceTargets.chrome "https://chatgpt.com/c/example" @"\profile" |> ignore) "Root-relative profile was accepted"
    rejects (fun () -> WorkspaceTargets.isolatedProfileArguments ["--user-data-dir";profile;"--user-data-dir="+profile] |> ignore) "Duplicate profile flags were accepted"
    check (WorkspaceTargets.isolatedProfileArguments ["--user-data-dir="+profile+ @"\child\..\"] = Some profile) "Profile normalization depends on spelling"
    rejects (fun () -> WorkspaceTargets.validateProgram @"C:\Apps\ChatGPT.exe" code) "VS Code arguments were allowed for an unverified native chat executable"
    WorkspaceTargets.validateProgram @"C:\Apps\wt.exe" terminal
    WorkspaceTargets.validateProgram @"C:\Apps\wt.exe" {terminal with requiresConfirmation=true}
    let directExecutable=Diagnostics.Process.GetCurrentProcess().MainModule.FileName
    let directTarget=WorkspaceTargets.capture directExecutable (WorkspaceTargets.quote directExecutable) None |> Option.get
    check (directTarget.arguments.IsEmpty && directTarget.identityArgument=directExecutable &&
           directTarget.workingDirectory=Path.GetDirectoryName directExecutable && not directTarget.requiresConfirmation)
          "A verified argument-free executable was not captured as a direct launch target"
    WorkspaceTargets.validate directTarget
    WorkspaceTargets.validateProgram directExecutable directTarget
    check (WorkspaceTargets.directExecutable directExecutable directTarget &&
           WorkspaceTargets.matchesProcessReceipt directExecutable "Direct tool" directTarget directExecutable "Direct tool" [])
          "A causal receipt could not bind the newly launched direct executable"
    check (not(WorkspaceTargets.matchesProcessReceipt directExecutable "Direct tool" directTarget directExecutable "Other window" []) &&
           not(WorkspaceTargets.matchesProcessReceipt directExecutable "Direct tool" directTarget @"C:\Other\start.exe" "Direct tool" []))
          "A direct executable target accepted an unrelated title or image"
    rejects (fun () -> WorkspaceTargets.validateProgram @"C:\Other\start.exe" directTarget)
            "A direct launch target was accepted for a different executable"
    let targetDirectory=Path.Combine(__SOURCE_DIRECTORY__,"Debug","workspace-targets-"+Guid.NewGuid().ToString("N"))
    Directory.CreateDirectory targetDirectory |> ignore
    let sharedHost=Path.Combine(targetDirectory,"pythonw.exe")
    File.Copy(directExecutable,sharedHost,true)
    check ((WorkspaceTargets.standaloneExecutable sharedHost).IsNone &&
           (WorkspaceTargets.capture sharedHost (WorkspaceTargets.quote sharedHost) None).IsNone)
          "A shared interpreter was captured without its script identity"
    check ((WorkspaceTargets.capture directExecutable (WorkspaceTargets.quote directExecutable+" --unknown") None).IsNone)
          "An unverified argument was treated as an argument-free direct launch"
    let shortcutDirectory=Path.Combine(targetDirectory,"ShortcutTool")
    Directory.CreateDirectory shortcutDirectory |> ignore
    let shortcutResource=Path.Combine(shortcutDirectory,"app.pyw")
    let shortcutWrapper=Path.Combine(shortcutDirectory,"Start ShortcutTool.vbs")
    File.WriteAllText(shortcutResource,"# synthetic")
    File.WriteAllText(shortcutWrapper,"' synthetic")
    let shortcutFile=Path.Combine(targetDirectory,"ShortcutTool.lnk")
    let shellType=Type.GetTypeFromProgID("WScript.Shell",true)
    let shell=Activator.CreateInstance shellType
    try
        let link=shellType.InvokeMember("CreateShortcut",Reflection.BindingFlags.InvokeMethod,null,shell,[|box shortcutFile|])
        try
            let set name value=link.GetType().InvokeMember(name,Reflection.BindingFlags.SetProperty,null,link,[|box value|]) |> ignore
            set "TargetPath" (Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"wscript.exe"))
            set "Arguments" (WorkspaceTargets.quote shortcutWrapper)
            link.GetType().InvokeMember("Save",Reflection.BindingFlags.InvokeMethod,null,link,null) |> ignore
        finally Marshal.ReleaseComObject link |> ignore
    finally Marshal.ReleaseComObject shell |> ignore
    let scriptTarget={arguments=[shortcutResource];workingDirectory=shortcutDirectory;identityArgument=shortcutResource;requiresConfirmation=false}
    let preferred=WorkspaceTargets.preferredShortcut sharedHost scriptTarget |> Option.get
    check (WorkspaceTargets.shortcutPath preferred=Some shortcutFile && WorkspaceTargetEditor.values directExecutable (Some preferred)=(8,shortcutFile,shortcutResource,"") &&
           WorkspaceTargets.shortcutWindowReceiptCurrent [] sharedHost "Shortcut Tool" preferred sharedHost "Shortcut Tool" [shortcutResource] {hwnd=IntPtr 51;pid=9;processStarted=11L;generation=1L})
          "An exact adjacent Shell shortcut was not retained as the script launcher"
    let shortcutObservation={hwnd=IntPtr 51;pid=9;processStarted=11L;generation=1L}
    check (not(WorkspaceTargets.shortcutWindowReceiptCurrent [] sharedHost "Shortcut Tool" preferred @"C:\Other\node.exe" "Shortcut Tool" [shortcutResource] shortcutObservation) &&
           not(WorkspaceTargets.shortcutWindowReceiptCurrent [] sharedHost "Shortcut Tool" preferred sharedHost "Shortcut Tool" [@"C:\Other\app.pyw"] shortcutObservation) &&
           not(WorkspaceTargets.shortcutWindowReceiptCurrent [shortcutObservation] sharedHost "Shortcut Tool" preferred sharedHost "Shortcut Tool" [shortcutResource] shortcutObservation))
          "A wrong-image, wrong-script or pre-existing window satisfied the shortcut receipt"
    WorkspaceTargets.validateProgram directExecutable preferred
    check (WorkspaceTargets.arguments ""=[] && WorkspaceTargets.arguments null=[]) "Unverifiable command line was interpreted as this process"
    check (WorkspaceTargets.mayShareProfile @"C:\one\chrome.exe" @"D:\two\CHROME.EXE" false) "Another Chrome installation bypassed the implicit-profile gate"
    check (WorkspaceTargets.mayShareProfile @"C:\Code.exe" @"D:\Code-Insiders.exe" false) "Another VS Code installation bypassed the implicit-profile gate"
    check (WorkspaceTargets.mayShareProfile @"C:\Code.exe" @"D:\renamed.exe" true) "Executable hardlink/alias bypassed the implicit-profile gate"
    check (WorkspaceTargets.profileEvidence false ["unrelated-fixture.exe"]=Result.Ok None) "Verified readable unrelated context did not pass"
    check (WorkspaceTargets.profileEvidence false []=Result.Error "unknown-context-unavailable") "A different executable alone bypassed unreadable-context protection"
    check (WorkspaceTargets.profileEvidence true []=Result.Error "related-context-unavailable") "Unreadable related context passed"
    check (WorkspaceTargets.profileEvidence true ["code.exe"]=Result.Error "related-implicit-profile") "Implicit related profile passed"
    let isolatedProject=Path.Combine(__SOURCE_DIRECTORY__,"Debug","isolated-vscode-project.code-workspace")
    let isolatedCode=WorkspaceTargets.vsCode isolatedProject (Path.Combine(__SOURCE_DIRECTORY__,"Debug","isolated-vscode-profile"))
    let appDataOverride=Environment.GetEnvironmentVariable("VSCODE_APPDATA")
    try
        Environment.SetEnvironmentVariable("VSCODE_APPDATA",Path.Combine(__SOURCE_DIRECTORY__,"Debug","appdata-override"))
        rejects (fun () -> WorkspaceTargets.validateProgram @"C:\Apps\Code.exe" isolatedCode) "VSCODE_APPDATA override was accepted as an isolated profile"
    finally Environment.SetEnvironmentVariable("VSCODE_APPDATA",appDataOverride)
    check (WorkspaceTargets.profileEvidence false ["unrelated-fixture.exe";"--user-data-dir="+profile]=Result.Ok(Some profile)) "An explicit shared-profile candidate was ignored because its executable differed"
    for variant in ["--USER-DATA-DIR="+profile;"-user-data-dir="+profile;"/user-data-dir="+profile;"--User-Data-Dir"] do
        rejects (fun () -> WorkspaceTargets.isolatedProfileArguments ["--user-data-dir="+profile;variant] |> ignore) "A profile-switch variant bypassed duplicate/override validation"
        rejects (fun () -> WorkspaceTargets.isolatedProfileArguments [variant;profile] |> ignore) "A standalone unsupported profile-switch variant was ignored"
    let desk1 = Guid.NewGuid()
    Application.EnableVisualStyles()
    let directory = Path.Combine(__SOURCE_DIRECTORY__, "Debug", "workspace-runtime-" + Guid.NewGuid().ToString("N"))
    Directory.CreateDirectory(directory) |> ignore
    let previousDirectory = Environment.CurrentDirectory
    Environment.CurrentDirectory <- directory
    try
        let physicalProfile =
            try ProfileFixtures.physical directory
            with :? ComponentModel.Win32Exception as error ->
                printfn "PROFILE_NATIVE_FAILURE code=%d message=%s" error.NativeErrorCode error.Message
                reraise()
        let environmentNames=["VSCODE_DEV";"VSCODE_PORTABLE";"VSCODE_APPDATA";"APPDATA";"USERPROFILE";"LOCALAPPDATA"]
        let originalEnvironment=environmentNames |> List.map(fun name -> name,Environment.GetEnvironmentVariable name)
        let readEnvironment()=
            use current=Diagnostics.Process.GetCurrentProcess()
            let started=current.StartTime.ToUniversalTime().Ticks
            let block=environmentNames |> List.choose(fun name -> Environment.GetEnvironmentVariable(name) |> Option.ofObj |> Option.map(fun value -> name+"="+value)) |> String.concat "\u0000"
            ProcessCommandLine.ValidateEnvironmentObservation(current.Id,started,current.Id,started,block,environmentNames |> List.toArray)
        let targetProfile=Directory.CreateDirectory(Path.Combine(directory,"implicit target")).FullName
        let appDataRoot=Directory.CreateDirectory(Path.Combine(directory,"implicit appdata")).FullName
        let aliasRoot=Directory.CreateDirectory(Path.Combine(directory,"implicit alias root")).FullName
        let aliasProfile=Path.Combine(aliasRoot,"Code")
        ProfileFixtures.junction directory aliasProfile targetProfile
        try
            Environment.SetEnvironmentVariable("VSCODE_PORTABLE",null)
            Environment.SetEnvironmentVariable("VSCODE_APPDATA",appDataRoot)
            let distinct=WorkspaceTargets.implicitVsCodeProfile @"C:\Apps\Code.exe" (readEnvironment())
            check (distinct=Result.Ok(Path.Combine(appDataRoot,"Code"))) "VSCODE_APPDATA did not resolve the implicit Code profile"
            Directory.CreateDirectory(Path.Combine(appDataRoot,"Code")) |> ignore
            check (not((WorkspaceProfilePath.ObserveDirectory targetProfile).IsSameExistingDirectory(WorkspaceProfilePath.ObserveDirectory(Path.Combine(appDataRoot,"Code")))))
                  "Distinct implicit Code profile collided with the target"
            Environment.SetEnvironmentVariable("VSCODE_APPDATA",aliasRoot)
            let shared=WorkspaceTargets.implicitVsCodeProfile @"C:\Apps\Code.exe" (readEnvironment())
            check (shared=Result.Ok aliasProfile)
                  (sprintf "Implicit Code alias path changed: expected=%s actual=%A" aliasProfile shared)
            let targetIdentity=WorkspaceProfilePath.ObserveDirectory targetProfile
            let aliasIdentity=WorkspaceProfilePath.ObserveDirectory aliasProfile
            check (targetIdentity.IsSameExistingDirectory aliasIdentity)
                  (sprintf "A physical alias bypassed implicit Code profile collision: target=%s alias=%s" targetIdentity.CanonicalPath aliasIdentity.CanonicalPath)
            let portable=Directory.CreateDirectory(Path.Combine(directory,"portable root","user-data")).Parent.FullName
            Environment.SetEnvironmentVariable("VSCODE_PORTABLE",portable)
            check (WorkspaceTargets.implicitVsCodeProfile @"C:\Apps\Code.exe" (readEnvironment())=Result.Ok(Path.Combine(portable,"user-data")))
                  "VSCODE_PORTABLE did not take precedence over VSCODE_APPDATA"
            Environment.SetEnvironmentVariable("VSCODE_DEV","1")
            check (WorkspaceTargets.implicitVsCodeProfile @"C:\Apps\Code.exe" (readEnvironment())=Result.Error "implicit-profile-development-override")
                  "VSCODE_DEV was interpreted as a production Code profile"
            Environment.SetEnvironmentVariable("VSCODE_DEV"," ")
            check (WorkspaceTargets.implicitVsCodeProfile @"C:\Apps\Code.exe" (readEnvironment())=Result.Error "implicit-profile-development-override")
                  "Whitespace VSCODE_DEV was treated as absent"
            Environment.SetEnvironmentVariable("VSCODE_DEV",null)
            Environment.SetEnvironmentVariable("VSCODE_PORTABLE"," ")
            check (WorkspaceTargets.implicitVsCodeProfile @"C:\Apps\Code.exe" (readEnvironment())=Result.Error "implicit-profile-path-unverifiable")
                  "Whitespace VSCODE_PORTABLE fell through to another profile"
            Environment.SetEnvironmentVariable("VSCODE_PORTABLE",null)
            Environment.SetEnvironmentVariable("VSCODE_APPDATA"," ")
            check (WorkspaceTargets.implicitVsCodeProfile @"C:\Apps\Code.exe" (readEnvironment())=Result.Error "implicit-profile-path-unverifiable")
                  "Whitespace VSCODE_APPDATA fell through to the default profile"
            Environment.SetEnvironmentVariable("VSCODE_APPDATA",null)
            Environment.SetEnvironmentVariable("APPDATA"," ")
            check (WorkspaceTargets.implicitVsCodeProfile @"C:\Apps\Code.exe" (readEnvironment())=Result.Error "implicit-profile-path-unverifiable")
                  "Whitespace APPDATA fell through to USERPROFILE"
            Environment.SetEnvironmentVariable("APPDATA",originalEnvironment |> List.find(fun (name,_) -> name="APPDATA") |> snd)
            let localAppData = Directory.CreateDirectory(Path.Combine(directory,"local app data")).FullName
            Environment.SetEnvironmentVariable("LOCALAPPDATA",localAppData)
            let stableChrome = Path.Combine(directory,"Google","Chrome","Application","chrome.exe")
            Directory.CreateDirectory(Path.GetDirectoryName stableChrome) |> ignore
            File.Copy(Path.Combine(__SOURCE_DIRECTORY__,"Debug","ProcessContextProbe.exe"),stableChrome)
            let stableProfile = WorkspaceTargets.implicitChromeProfile false stableChrome (readEnvironment())
            check (stableProfile=Result.Ok(WorkspaceProfilePath.Normalize(Path.Combine(localAppData,@"Google\Chrome\User Data"))))
                  "Stable Chrome default user-data directory was not resolved"
            for executable,product,expected in
                [@"C:\Program Files\Google\Chrome Beta\Application\chrome.exe","Google Chrome",Ok @"Google\Chrome Beta\User Data"
                 @"C:\Program Files\Google\Chrome Dev\Application\chrome.exe","Google Chrome",Ok @"Google\Chrome Dev\User Data"
                 @"C:\Users\A\AppData\Local\Google\Chrome SxS\Application\chrome.exe","Google Chrome",Ok @"Google\Chrome SxS\User Data"
                 @"C:\Tools\Google\Chrome for Testing\Application\chrome.exe","Google Chrome",Ok @"Google\Chrome for Testing\User Data"
                 @"C:\Program Files\Google\Chrome\Application\chrome.exe","Codex",Result.Error "implicit-profile-branding-unverifiable"
                 @"C:\Program Files\Chromium\Application\chrome.exe","Chromium",Result.Error "implicit-profile-branding-unverifiable"
                 @"C:\Portable\chrome.exe","Google Chrome",Result.Error "implicit-profile-path-unverifiable"] do
                check (WorkspaceTargets.chromeDefaultRelative executable product=expected)
                      (sprintf "Chrome branding/channel proof changed for %s" executable)
            check (WorkspaceTargets.implicitChromeProfile true stableChrome (readEnvironment())=Result.Error "chrome-profile-policy-unverifiable")
                  "Chrome UserDataDir policy did not override the default proof"
            Environment.SetEnvironmentVariable("LOCALAPPDATA"," ")
            check (WorkspaceTargets.implicitChromeProfile false stableChrome (readEnvironment())=Result.Error "implicit-profile-path-unverifiable")
                  "Whitespace LOCALAPPDATA was accepted for Chrome"
            let unavailable=ProcessCommandLine.ReadEnvironmentObserved(-1,environmentNames |> List.toArray)
            check (WorkspaceTargets.implicitVsCodeProfile @"C:\Apps\Code.exe" unavailable=Result.Error "implicit-profile-environment-unavailable")
                  "An incomplete process environment permitted implicit Code isolation"
            check (WorkspaceTargets.implicitChromeProfile false stableChrome unavailable=Result.Error "implicit-profile-environment-unavailable")
                  "An incomplete process environment permitted implicit Chrome isolation"
        finally
            for name,value in originalEnvironment do Environment.SetEnvironmentVariable(name,value)
            Directory.Delete(ProfileFixtures.contained directory aliasProfile,false)
        acceptanceContracts directory
        printfn "RUNTIME_PHASE acceptance-complete"
        processContextContracts directory
        printfn "RUNTIME_PHASE process-context-complete"
        let renamedProbe=Path.Combine(directory,"renamed-image.exe")
        File.Copy(Path.Combine(__SOURCE_DIRECTORY__,"Debug","ProcessContextProbe.exe"),renamedProbe)
        check (WorkspaceTargets.mayShareProfile @"C:\Apps\chrome.exe" renamedProbe false) "Renamed application metadata bypassed family classification"
        check (WorkspaceTargets.productFamily "Codex"=None && WorkspaceTargets.productFamily "Google Chrome"=Some "chrome")
              "An unrelated Chromium product was classified as Chrome by its original filename"
        printfn "RUNTIME_PHASE image-family-complete"
        use settings = new Settings(true)
        let api = settings :> ISettings
        check (Path.GetFullPath(api.path)=Path.Combine(directory,"WindowTabsSettings.json")) "Acceptance settings escaped the CWD selected before construction"
        api.setValue("enableCtrlNumberHotKey", box false)
        api.setValue("autoHideMode", box "Never")
        let mouse = Event<int * IntPtr>()
        let autoGroupingOn = ref false
        let mutable workspaceWindows = List2<IntPtr>()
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
            member _.appWindows = workspaceWindows
            member _.getAutoGroupingEnabled _ = autoGroupingOn.Value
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
        let desktop = Desktop({new IDesktopNotification with
                                member _.dragDrop _ = ()
                                member _.dragEnd() = ()}, api, InvokerService.invoker :> IDispatcher,
                              taskbarPlugin=(fun () -> SuperBarPlugin((fun hwnd -> Services.get<WindowGroup>().canShareInput hwnd),
                                  desktopOf=(fun _ -> Some desk1),placeDesktop=(fun _ -> true)) :> IPlugin))
        let desktopApi = desktop :> IDesktop
        printfn "RUNTIME_PHASE desktop-created"
        let forms = ResizeArray<Form>()
        try
            let identities = Dictionary<IntPtr,string list>()
            let makeForm identity =
                let form = new Form(Text="Same",ShowInTaskbar=false)
                forms.Add form
                form.Show()
                identities.[form.Handle] <- [identity]
                form
            let executable = Diagnostics.Process.GetCurrentProcess().MainModule.FileName
            let workspaces = ["A";"B";"C"] |> List.map(fun name ->
                let windows = [makeForm(name+"-1");makeForm(name+"-2")]
                let ws = Workspace(name=name)
                let group = WorkspaceGroup(name=name,placement=(OS().windowFromHwnd windows.Head.Handle).placement)
                for index,form in windows |> List.indexed do
                    let slot = WorkspaceWindow(name="slot",title="Same",processPath=executable)
                    slot.matchType <- WorkspaceWindowTitleMatchType.ExactMatch
                    slot.zorder <- index
                    slot.launchTarget <- Some {arguments=[name+"-"+string(index+1)];identityArgument=name+"-"+string(index+1);workingDirectory="";requiresConfirmation=false}
                    group.addWindow slot
                ws.addGroup group
                ws.ensureIdentity()
                let raw = ws.serialize()
                raw.["groups"].[0].["windows"].[1].["vendor.closed"] <- JValue("keep")
                let split = JObject.ParseStrict """{"frame":{"x":100,"y":100,"width":800,"height":600},"vendor.split":7,"panes":[{"window":0,"levels":["L"],"ratios":[0.5]},{"window":1,"levels":["R"],"ratios":[0.5]}]}"""
                let panes = WorkspaceDocument.objects split "panes"
                for index,pane in panes |> List.indexed do pane.["slotId"] <- raw.["groups"].[0].["windows"].[index].["slotId"].DeepClone()
                raw.["groups"].[0].["split"] <- split
                Workspace.deserialize raw,windows)
            let context = ((fst workspaces.[2]).groups.head :?> WorkspaceGroup).windows.head :?> WorkspaceWindow
            let independent = makeForm context.launchTarget.Value.identityArgument
            let scheduled = Queue<unit -> bool>()
            let mutable instant = DateTime.UtcNow
            let launches = ResizeArray<SlotId>()
            let mutable externalWindows = []
            let autoCapture = ref false
            let makeModel readContext = WorkspaceModel(?readProfileContext=readContext,inventory=(fun () -> externalWindows @ (forms |> Seq.filter(fun form -> not form.IsDisposed) |> Seq.map(fun form -> form.Handle) |> Seq.toList)),
                                       identityArguments=(fun hwnd -> identities.[hwnd]),clock=(fun () -> instant),
                                       captureLaunchTarget=(fun hwnd -> if autoCapture.Value then identities.TryGetValue hwnd |> function | true,args -> Some {arguments=args;identityArgument=args.Head;workingDirectory="";requiresConfirmation=false} | _ -> None else None),
                                       schedule=(fun step -> scheduled.Enqueue step),launchSlot=(fun slot ->
                                           launches.Add slot.slotId.Value
                                           let form = makeForm slot.launchTarget.Value.identityArgument
                                           WindowLaunch(WorkspaceRuntime.stamp(form.Handle).Value)))
            printfn "RUNTIME_PHASE model-fixtures-created"
            let model = makeModel None
            model.loadSettings()
            for ws,windows in workspaces do
                model.addWorkspace ws
                let slots = (ws.groups.head :?> WorkspaceGroup).windows.list |> List.map(fun item -> item :?> WorkspaceWindow)
                for slot,form in List.zip slots windows do model.bindNamed(ws.name,slot.slotId.Value,form.Handle)
            let allHandles() = forms |> Seq.filter(fun form -> not form.IsDisposed) |> Seq.map(fun form -> form.Handle) |> Seq.toList
            // A fresh registry must recover native identity, even when captions/EXEs coincide.
            WorkspaceRuntime.registry.Synchronize []
            model.loadSettings()
            let workspaces = workspaces |> List.map(fun (original,windows) ->
                model.workspaces.list |> List.find(fun ws -> ws.workspaceId=original.workspaceId),windows)
            for ws,_ in workspaces do
                check (WorkspaceRuntime.registry.Snapshot(ws.workspaceId.Value).Length=2) "Native membership did not survive registry restart"
            let cHandle = (snd workspaces.[2]).Head.Handle
            let persisted = (WorkspaceRuntime.registry.Owner cHandle).Value
            let independentObservation = WorkspaceRuntime.stamp(independent.Handle).Value
            check (WorkspaceWindowStamp.write {persisted with window=independentObservation}) "Could not prepare duplicate-stamp fixture"
            WorkspaceRuntime.recoverAll(allHandles())
            check (not(WorkspaceRuntime.canJoin(0,cHandle,[])) && not(WorkspaceRuntime.canJoin(0,independent.Handle,[]))) "Duplicate stamps were resolved by enumeration order"
            rejects (fun () -> WorkspaceRuntime.observe cHandle |> ignore) "Duplicate persisted identity was usable for native operations"
            workspaceWindows <- List2(forms |> Seq.map(fun form -> form.Handle))
            let resolver = WindowResolver()
            check ((resolver.resolve(context,true)).IsNone) "Legacy resolver acquired a quarantined stamp without a runtime claim"
            WorkspaceWindowStamp.clear independent.Handle
            WorkspaceRuntime.recoverAll(allHandles())
            check ((WorkspaceRuntime.registry.Owner cHandle).IsSome && not(WorkspaceRuntime.unresolved cHandle)) "Resolved duplicate remained blocked"
            check (WorkspaceWindowStamp.write {persisted with window={persisted.window with processStarted=persisted.window.processStarted+1L}}) "Could not prepare stale-process stamp"
            WorkspaceRuntime.recoverAll(allHandles())
            check (WorkspaceRuntime.unresolved cHandle) "Stale persisted process identity was accepted"
            check (WorkspaceWindowStamp.write persisted) "Could not restore fixture stamp"
            WorkspaceRuntime.recoverAll(allHandles())
            workspaceWindows <- List2(forms |> Seq.map(fun form -> form.Handle))
            let groups = workspaces |> List.map(fun (ws,_) ->
                let result = model.restoreOwnedNamed(ws.name)
                check (result.restored=2 && result.pending.IsEmpty) ("Named restore failed: "+ws.name)
                result.groups.Head |> snd)
            let a = groups.[0] :?> GroupInfo
            let c = groups.[2] :?> GroupInfo
            let ownedLayout = model.restoreNamed("C").Value
            check (ownedLayout.restored=2 && ownedLayout.failed.IsEmpty) "Legacy layout restore could not restore its own claimed slots"
            let aWindow = (snd workspaces.[0]).Head.Handle
            let aMembers = (a :> IGroup).windows.list
            c.addAfterDetaching(a,aWindow)
            check ((a :> IGroup).windows.list=aMembers && not((c :> IGroup).windows.list |> List.contains aWindow)) "C detached a window from A"
            rejects (fun () -> (c :> IGroup).addWindow(independent.Handle,false)) "Codex4 joined a protected group"
            let untouched = (snd workspaces.[0])@(snd workspaces.[1])@[independent]
            let original = untouched |> List.map(fun form -> form,(OS().windowFromHwnd form.Handle).bounds)
            let cWorkspace,cForms = workspaces.[2]
            let cGroup = cWorkspace.groups.head :?> WorkspaceGroup
            let slots = cGroup.windows.list |> List.map(fun item -> item :?> WorkspaceWindow)
            let target = slots.Head.launchTarget
            model.setLaunchTarget(slots.Head.slotId.Value,executable,"Same",{target.Value with requiresConfirmation=true})
            rejects (fun () -> model.runNamed("C","restart",ignore)) "Manual-binding target allowed destructive restart"
            check (cForms |> List.forall(fun form -> not form.IsDisposed)) "Manual-binding restart preflight closed windows"
            slots.Head.launchTarget <- None
            model.saveSettings()
            check (model.incompleteWorkspaces |> List.exists(fun (ws,missing) -> ws.name="C" && missing |> List.exists(fun slot -> slot.slotId=slots.Head.slotId)))
                  "A workspace without reopening data was not marked incomplete"
            let mutable incomplete : WorkspaceRestoreResult option = None
            model.runNamed("C","restart",fun result -> incomplete<-Some result)
            let missingTarget=incomplete.Value.failed |> List.map snd |> String.concat "\n"
            check (missingTarget.Contains(slots.Head.name) && missingTarget.Contains(slots.Head.title) && missingTarget.Contains("could not capture a specific opening target") && missingTarget.Contains("save the workspace again") && missingTarget.Contains("Restore selected"))
                  "Restart without a captured target did not return the slot and automatic recapture path"
            check (cForms |> List.forall(fun form -> not form.IsDisposed)) "Failed restart preflight closed a window"
            let unopened=Workspace(name="Incomplete closed workspace")
            let unopenedGroup=WorkspaceGroup(name=unopened.name,placement=(OS().windowFromHwnd independent.Handle).placement)
            let unopenedSlot=WorkspaceWindow(name="missing",title="Missing",processPath=executable,zorder=0)
            unopenedSlot.matchType<-WorkspaceWindowTitleMatchType.ExactMatch
            unopenedGroup.addWindow unopenedSlot
            unopened.addGroup unopenedGroup
            model.addWorkspace unopened
            let launchesBefore=launches.Count
            let mutable unopenedResult : WorkspaceRestoreResult option=None
            model.runNamed(unopened.name,"open",fun result -> unopenedResult<-Some result)
            check (unopenedResult.Value.failed.Length=1 && launches.Count=launchesBefore && cForms |> List.forall(fun form -> not form.IsDisposed))
                  "An incomplete closed workspace launched or touched windows before asking for completion"
            model.deleteNamed(unopened.workspaceId.Value |> fun (WorkspaceId id) -> id.ToString("D"))
            slots.Head.launchTarget <- target
            model.saveSettings()
            let mutable cancelClose = true
            use cancelled = cForms.Head.FormClosing.Subscribe(fun args -> args.Cancel <- cancelClose)
            let mutable result : WorkspaceRestoreResult option = None
            model.runNamed("C","restart",fun value -> result <- Some value)
            Application.DoEvents()
            check (not cForms.Head.IsDisposed && cForms.[1].IsDisposed) "Synthetic close cancellation was not observed"
            instant <- instant.AddSeconds 16.0
            check ((scheduled.Dequeue())()) "Cancelled restart did not finish at deadline"
            check (result.Value.failed.Length>0 && launches.Count=0) "Cancelled restart launched replacements"
            let configuredLauncher=Path.Combine(__SOURCE_DIRECTORY__,"Debug","ProcessContextProbe.exe")
            model.setLaunchTarget(slots.Head.slotId.Value,configuredLauncher,slots.Head.title,slots.Head.launchTarget.Value)
            model.mergeNamed "C"
            let merged = cWorkspace.serialize()
            check (slots.Head.processPath=configuredLauncher && merged.["groups"].[0].["windows"].[0].["processPath"].Value<string>()=configuredLauncher)
                  "Merge replaced a configured launcher with its window owner's executable"
            model.setLaunchTarget(slots.Head.slotId.Value,executable,slots.Head.title,slots.Head.launchTarget.Value)
            check (WorkspaceDocument.objects (WorkspaceDocument.objects merged "groups").Head "windows" |> List.length=2) "Merge deleted a closed slot"
            check (merged.["groups"].[0].["windows"].[1].["vendor.closed"].Value<string>()="keep") "Merge deleted unknown closed-slot data"
            check (merged.["groups"].[0].["split"].["vendor.split"].Value<int>()=7 && merged.["groups"].[0].["split"].["panes"].[1].["slotId"].Value<string>()=(let (SlotId id)=slots.[1].slotId.Value in id.ToString("D"))) "Merge lost stable split references"
            cancelClose <- false
            result <- None
            model.runNamed("C","restart",fun value -> result <- Some value)
            Application.DoEvents()
            check ((scheduled.Dequeue())()) "Closed restart did not proceed to open"
            check (launches.Count=2 && (launches |> Seq.distinct |> Seq.length)=2) "Two missing slots of one EXE did not receive separate launches"
            check ((scheduled.Dequeue())()) "Opened workspace did not complete"
            check (result.Value.pending.IsEmpty && result.Value.failed.IsEmpty && result.Value.restored=2) "Specific full restart did not restore both slots"
            model.runNamed("C","open",fun value -> result <- Some value)
            check ((scheduled.Dequeue())() && launches.Count=2) "Repeated full open launched duplicate windows"
            model.runNamed("C","close",fun value -> result <- Some value)
            Application.DoEvents()
            check ((scheduled.Dequeue())()) "Workspace close did not complete"
            check (WorkspaceRuntime.registry.Snapshot(cWorkspace.workspaceId.Value).IsEmpty) "Closed workspace retained live claims"
            let (WorkspaceId cId)=cWorkspace.workspaceId.Value
            let phase()=api.root.["workspaceRuntimeCheckpoints"].[cId.ToString("D")].["phase"].Value<string>()
            model.runNamed("C","close",fun value -> result<-Some value)
            check ((scheduled.Dequeue())() && result.Value.pending.IsEmpty && result.Value.failed.IsEmpty && phase()="closed" && launches.Count=2)
                  "Repeated close reported already-closed slots as missing or launched replacements"
            let shortcutPath=Path.Combine(directory,"workspace C.lnk")
            WorkspaceShortcut.Save(shortcutPath,executable,directory,cId)
            check (WorkspaceAcceptanceSupport.shortcutId shortcutPath executable directory=WorkspaceId cId) "Companion shortcut resolved the wrong persistent ID"
            let shellType=Type.GetTypeFromProgID("WScript.Shell",true)
            let shell=Activator.CreateInstance shellType
            try
                let link=shellType.InvokeMember("CreateShortcut",Reflection.BindingFlags.InvokeMethod,null,shell,[|box shortcutPath|])
                try
                    let property name=link.GetType().InvokeMember(name,Reflection.BindingFlags.GetProperty,null,link,null) :?> string
                    check (String.Equals(property "TargetPath",executable,StringComparison.OrdinalIgnoreCase) &&
                           String.Equals(property "WorkingDirectory",directory,StringComparison.OrdinalIgnoreCase) &&
                           CommandLine.parse ((property "Arguments").Split(' '))=OpenWorkspaceId cId)
                          "Saved Windows shortcut did not address the full-open entry point by persistent ID"
                finally Marshal.ReleaseComObject link |> ignore
            finally Marshal.ReleaseComObject shell |> ignore
            let absentId=Guid.NewGuid()
            let misleading=Workspace(name=absentId.ToString("D"))
            model.addWorkspace misleading
            rejects (fun () -> model.openById(WorkspaceId absentId,ignore)) "Missing shortcut ID resolved to a different workspace by name"
            model.deleteNamed(misleading.workspaceId.Value |> fun (WorkspaceId id) -> id.ToString("D"))
            check (model.workspaces.list |> List.forall(fun ws -> not(obj.ReferenceEquals(ws,misleading))))
                  "The incomplete-workspace delete choice did not remove its exact definition"
            let cold = model.restoreOwnedNamed "C"
            check (cold.restored=0 && cold.pending.Length=2 && (WorkspaceRuntime.registry.Owner independent.Handle).IsNone) "Cold restore stole the sole matching pre-existing Codex4 window"
            let badAdapter = WorkspaceModel(inventory=(fun () -> [independent.Handle]),identityArguments=(fun hwnd -> identities.[hwnd]),
                                            clock=(fun () -> instant),schedule=(fun step -> scheduled.Enqueue step),
                                            launchSlot=(fun _ -> WindowLaunch(WorkspaceRuntime.stamp(independent.Handle).Value)))
            badAdapter.loadSettings()
            badAdapter.runNamed("C","open",fun value -> result <- Some value)
            instant <- instant.AddSeconds 16.0
            check ((scheduled.Dequeue())() && result.Value.failed.Length=2 && result.Value.restored=0) "An adapter receipt acquired a pre-existing window"
            for form,bounds in original do
                check (not form.IsDisposed && (OS().windowFromHwnd form.Handle).bounds=bounds) "C lifecycle touched A/B/Codex4"
            // Exact duplicate evidence cannot be resolved by slot order.
            check (WorkspaceAssignment.plan [1;2] [10;11] (fun _ _ -> true) |> List.forall(fun (_,window) -> window.IsNone)) "Ambiguous slots/windows were assigned"
            check (WorkspaceAssignment.plan [1] [10;11] (fun _ _ -> true) |> List.forall(fun (_,window) -> window.IsNone)) "Ambiguous windows were assigned"
            let escaped = ["";"C:\\project space\\";"a\"b";"plain"]
            check (WorkspaceTargets.arguments ("app.exe "+String.concat " " (escaped |> List.map WorkspaceTargets.quote)) |> List.tail=escaped) "Launch arguments did not round-trip"
            check (CommandLine.parse [|"--workspace-open";"C"|]=OperateWorkspace("open","C")) "Full-open shortcut parsed incorrectly"
            check (CommandLine.parse [|"--workspace";"C"|]=RestoreWorkspace "C") "Legacy shortcut changed"
            let stale = {result.Value with ownership=Some(WorkspaceId(Guid.NewGuid()))}
            rejects (fun () -> model.retry stale |> ignore) "Strict retry degraded to legacy after its workspace disappeared"
            let addedForm = makeForm "selected-new-slot"
            let addedObservation = WorkspaceRuntime.stamp addedForm.Handle |> Option.get
            let aWorkspace = fst workspaces.[0]
            let beforeCount = (aWorkspace.groups.head :?> WorkspaceGroup).windows.count
            model.addSlotsNamed("A",(aWorkspace.groups.head :?> WorkspaceGroup).groupId,[addedObservation]) |> ignore
            check ((aWorkspace.groups.head :?> WorkspaceGroup).windows.count=beforeCount+1 && (WorkspaceRuntime.registry.Owner addedForm.Handle).Value.slot.workspace=aWorkspace.workspaceId.Value) "Explicit window picker did not persist a new exclusive slot"
            let ordered=(aWorkspace.groups.head :?> WorkspaceGroup).windows.list |> List.map(fun item -> (item :?> WorkspaceWindow).zorder)
            check (List.last ordered > List.max (List.take beforeCount ordered)) "Added slot overlapped the saved window order"
            rejects (fun () -> model.addSlotsNamed("B",None,[addedObservation]) |> ignore) "Already selected window was imported into another workspace"
            let aSlot = (aWorkspace.groups.head :?> WorkspaceGroup).windows.head :?> WorkspaceWindow
            let aTarget,cTarget = aSlot.launchTarget.Value,slots.[1].launchTarget.Value
            let conflict = Path.Combine(directory,"Conflict")
            let conflictAlias = Path.Combine(conflict,"child","..").ToLowerInvariant()
            let sameProfile = WorkspaceTargets.chrome "https://chatgpt.com/c/selected" conflict
            model.setLaunchTarget(aSlot.slotId.Value,executable,"Same",sameProfile)
            model.setLaunchTarget(slots.[1].slotId.Value,executable,"Same",{sameProfile with identityArgument="--user-data-dir="+conflictAlias;arguments=["--user-data-dir="+conflictAlias;"--new-window";"https://chatgpt.com/c/selected"]})
            let launchCount = launches.Count
            rejects (fun () -> model.runNamed("C","open",ignore)) "Open accepted a profile shared by another workspace"
            check (phase()="incomplete") "A blocked open left a prepared checkpoint"
            check (launches.Count=launchCount && (original |> List.forall(fun (form,bounds) -> not form.IsDisposed && (OS().windowFromHwnd form.Handle).bounds=bounds))) "Profile preflight launched earlier slots or touched outside windows"
            let aliasProfile = Path.Combine(directory,"model alias")
            ProfileFixtures.junction directory aliasProfile physicalProfile
            try
                model.setLaunchTarget(aSlot.slotId.Value,executable,"Same",WorkspaceTargets.chrome "https://chatgpt.com/c/A" physicalProfile)
                model.setLaunchTarget(slots.[1].slotId.Value,executable,"Same",WorkspaceTargets.chrome "https://chatgpt.com/c/C" aliasProfile)
                rejects (fun () -> model.runNamed("C","open",ignore)) "Physical catalog alias allowed a cross-workspace launch"
                check (launches.Count=launchCount) "Alias preflight launched an earlier slot"
                // An unowned outside window also blocks the alias, independent of its caption.
                model.setLaunchTarget(aSlot.slotId.Value,executable,"Same",aTarget)
                let originalArgs = forms |> Seq.filter(fun form -> not form.IsDisposed) |> Seq.map(fun form -> form.Handle,identities.[form.Handle]) |> Seq.toList
                try
                    for index,(hwnd,_) in originalArgs |> List.indexed do
                        identities.[hwnd] <- ["--user-data-dir="+Path.Combine(directory,"outside profiles",string index)]
                    identities.[independent.Handle] <- ["--user-data-dir="+physicalProfile]
                    rejects (fun () -> model.runNamed("C","open",ignore)) "Outside window's physical profile alias was ignored"
                    check (launches.Count=launchCount && (WorkspaceRuntime.registry.Owner independent.Handle).IsNone) "Profile check touched or acquired Codex4"
                    let otherImage=Path.Combine(directory,"unrelated-image.exe")
                    File.Copy(executable,otherImage)
                    let explicitProfile=WorkspaceTargets.chrome "https://example.invalid/fixture" physicalProfile
                    identities.[independent.Handle]<-[]
                    for image,reason in [otherImage,"unknown-context-unavailable";executable,"related-context-unavailable"] do
                        model.setLaunchTarget(slots.[1].slotId.Value,image,"Same",explicitProfile)
                        let mutable diagnostic=""
                        try model.runNamed("C","open",ignore) with error -> diagnostic<-error.Message
                        check (diagnostic.Contains("reason="+reason) && diagnostic.Contains("pid=") && diagnostic.Contains("hwnd=0x") && not(diagnostic.Contains physicalProfile)) "Unreadable outsider diagnosis was missing, misleading, or leaked profile arguments"
                        check (launches.Count=launchCount && (WorkspaceRuntime.registry.Owner independent.Handle).IsNone) "Partial preflight launched an earlier slot or acquired an unknown outsider"
                finally for hwnd,args in originalArgs do identities.[hwnd] <- args

            finally Directory.Delete(ProfileFixtures.contained directory aliasProfile,false)
            model.setLaunchTarget(aSlot.slotId.Value,executable,"Same",aTarget)
            model.setLaunchTarget(slots.[1].slotId.Value,executable,"Same",cTarget)
            let workspaceCount=model.workspaces.count
            let mutable changedCaptureRejected=false
            model.create(groups=[a.group.groupToken],name="Changed capture",
                         validateGroup=(fun _ -> false),rejected=(fun () -> changedCaptureRejected<-true))
            check (changedCaptureRejected && model.workspaces.count=workspaceCount) "Changed group capture created a partial workspace after validation failed"
            model.create(groups=[],name="Empty")
            check (model.workspaces.list |> List.exists(fun ws -> ws.name="Empty" && ws.groups.isEmpty && ws.workspaceId.IsSome)) "Explicit empty workspace creation required an existing group"
            use pickerOwner = new Form(ShowInTaskbar=false)
            let savePicker (form:Form) =
                let buttons = form.Controls |> Seq.cast<Control> |> Seq.pick(fun control -> match control with :? FlowLayoutPanel as panel -> Some panel | _ -> None)
                (buttons.Controls.[0] :?> Button).PerformClick()
            let empty = withModal "Synthetic empty workspace" (fun form ->
                let input = form.Controls |> Seq.cast<Control> |> Seq.pick(fun control -> match control with :? TextBox as input -> Some input | _ -> None)
                input.Text <- "Picker empty"
                savePicker form) (fun () -> WorkspaceDialogs.pick pickerOwner "Synthetic empty workspace" ([]:(string*int)list) ignore (Some ""))
            check (empty=Some("Picker empty",[])) "Empty workspace picker could not save an explicit name"
            let mutable previewed = None
            let chosen = withModal "Synthetic window selection" (fun form ->
                let list = form.Controls |> Seq.cast<Control> |> Seq.pick(fun control -> match control with :? CheckedListBox as list -> Some list | _ -> None)
                list.SelectedIndex <- 1
                list.SetItemChecked(1,true)
                let buttons = form.Controls |> Seq.cast<Control> |> Seq.pick(fun control -> match control with :? FlowLayoutPanel as panel -> Some panel | _ -> None)
                (buttons.Controls.[1] :?> Button).PerformClick()
                savePicker form) (fun () -> WorkspaceDialogs.pick pickerOwner "Synthetic window selection" ["A",1;"C",3] (fun value -> previewed <- Some value) None)
            check (chosen=Some("",[3]) && previewed=Some 3) "Window picker selected or previewed an unchosen item"
            let desktopThread=WorkspaceTargets.codexThread(Guid.NewGuid().ToString("D"))
            for executable,target,expected in ["Code.exe",{code with arguments="--custom-switch"::code.arguments},0;"notepad++.exe",session,4;"wt.exe",terminal,5;"wt.exe",codex,6;"ChatGPT.exe",desktopThread,7;directExecutable,preferred,8] do
                let slot = WorkspaceWindow(processPath=executable,title="Old title")
                slot.launchTarget <- Some target
                let mutable edited = None
                let mutable shownKind = -1
                withModal (tr Strings.Workspaces.configureTarget) (fun form ->
                    let table = form.Controls.[0] :?> TableLayoutPanel
                    shownKind <- (table.GetControlFromPosition(1,0) :?> ComboBox).SelectedIndex
                    (table.GetControlFromPosition(1,5) :?> TextBox).Text <- "New title"
                    let buttons = table.GetControlFromPosition(0,7) :?> FlowLayoutPanel
                    (buttons.Controls.[0] :?> Button).PerformClick())
                    (fun () -> WorkspaceDialogs.configure pickerOwner slot (fun result -> edited <- Some result))
                check (shownKind=expected && edited=Some(executable,"New title",target)) "Target editor changed a custom/project/session/profile target when only its title changed"
            let missingShortcutSlot=WorkspaceWindow(processPath=sharedHost,title="Shortcut Tool")
            let mutable configuredShortcut=None
            withModal (tr Strings.Workspaces.configureTarget) (fun form ->
                let table=form.Controls.[0] :?> TableLayoutPanel
                let kinds=table.GetControlFromPosition(1,0) :?> ComboBox
                kinds.SelectedIndex<-8
                let launcherHost=table.GetControlFromPosition(1,2) :?> TableLayoutPanel
                let identityHost=table.GetControlFromPosition(1,3) :?> TableLayoutPanel
                (launcherHost.GetControlFromPosition(0,0) :?> TextBox).Text<-shortcutFile
                (identityHost.GetControlFromPosition(0,0) :?> TextBox).Text<-shortcutResource
                check (launcherHost.GetControlFromPosition(1,0).Visible && identityHost.GetControlFromPosition(1,0).Visible)
                      "Shortcut browse controls were hidden while configuring a missing target"
                let buttons=table.GetControlFromPosition(0,7) :?> FlowLayoutPanel
                (buttons.Controls.[0] :?> Button).PerformClick())
                (fun () -> WorkspaceDialogs.configure pickerOwner missingShortcutSlot (fun result -> configuredShortcut<-Some result))
            check (configuredShortcut=Some(sharedHost,"Shortcut Tool",preferred))
                  "A missing shortcut target could not be entered from the workspace editor"
            model.saveSessionNow()
            check (isNull api.root.["session"].["workspaceId"] && api.root.["workspaceSchemaVersion"].Value<int>()=4) "Session acquired named identities or changed the catalog schema"
            // Open B's synthetic peer through the launcher, then make its context unreadable.
            // Use the same A slot and outside inventory for both the blocked and admitted cases.
            let peerProfile = Directory.CreateDirectory(Path.Combine(directory,"peer profile")).FullName
            let openProfile = Directory.CreateDirectory(Path.Combine(directory,"A profile")).FullName
            let outside = Workspace(name="Profile peer")
            let peerGroup = WorkspaceGroup(name="Peer",placement=(OS().windowFromHwnd independent.Handle).placement)
            let peerSlot = WorkspaceWindow(name="peer",title="Same",processPath=executable)
            peerSlot.matchType <- WorkspaceWindowTitleMatchType.ExactMatch
            peerSlot.zorder <- 0
            peerSlot.launchTarget <- Some(WorkspaceTargets.chrome "https://example.invalid/peer" peerProfile)
            peerGroup.addWindow peerSlot
            outside.addGroup peerGroup
            model.addWorkspace outside
            for form in forms do
                if not form.IsDisposed then identities.[form.Handle] <- ["--user-data-dir="+Path.Combine(directory,"other",string form.Handle)]
            model.runNamed("Profile peer","open",fun value -> result <- Some value)
            check ((scheduled.Dequeue())() && result.Value.restored=1 && result.Value.failed.IsEmpty) "Could not establish the live peer launch receipt"
            let peer = forms.[forms.Count-1]
            let peerOwner = WorkspaceRuntime.registry.Owner peer.Handle
            check (peerOwner.IsSome && peerOwner.Value.slot.slot=peerSlot.slotId.Value) "Wrong peer owner"
            model.setLaunchTarget(aSlot.slotId.Value,executable,"Same",WorkspaceTargets.chrome "https://example.invalid/A" openProfile)
            (snd workspaces.[0]).Head.Dispose()
            identities.[peer.Handle] <- []
            identities.[independent.Handle] <- []
            let readContext hwnd =
                let observed = WorkspaceRuntime.observe hwnd |> Option.get
                let line = match identities.[hwnd] with [] -> null | args -> args |> List.map WorkspaceTargets.quote |> String.concat " "
                ProcessCommandLine.ValidateProviderObservation(observed.pid,observed.processStarted,observed.pid,observed.processStarted,line)
            let shortcut = makeModel (Some readContext)
            shortcut.loadSettings()
            let beforeOpen = launches.Count
            let blockedBy (hwnd:IntPtr) =
                let mutable reason=""
                try shortcut.runNamed("A","open",ignore) with error -> reason<-error.Message
                reason.Contains(sprintf "hwnd=0x%X " (hwnd.ToInt64())) && reason.Contains("read=provider-command-unavailable reason=related-context-unavailable")
            check (blockedBy independent.Handle) "Unreadable candidate without a proof permitted A to launch or reported the wrong reason"
            check (launches.Count=beforeOpen && (WorkspaceRuntime.registry.Owner independent.Handle).IsNone) "Blocked A issued a launch or acquired Codex4"
            identities.[independent.Handle] <- ["--user-data-dir="+Path.Combine(directory,"independent")]
            let moved = peerProfile+" moved"
            Directory.Move(peerProfile,moved)
            Directory.CreateDirectory peerProfile |> ignore
            check (blockedBy peer.Handle) "Replaced directory reused a historical profile witness or failed for an unrelated reason"
            check (launches.Count=beforeOpen) "Replaced profile permitted a partial launch"
            Directory.Delete(peerProfile)
            Directory.Move(moved,peerProfile)
            // Changing the saved B target does not change the profile of its live window.
            // A's alias collides with the launch witness, even though the catalog is disjoint.
            let peerAlias = Path.Combine(directory,"live peer alias")
            ProfileFixtures.junction directory peerAlias peerProfile
            try
                shortcut.setLaunchTarget(peerSlot.slotId.Value,executable,"Same",WorkspaceTargets.chrome "https://example.invalid/next" (Path.Combine(directory,"next profile")))
                shortcut.setLaunchTarget(aSlot.slotId.Value,executable,"Same",WorkspaceTargets.chrome "https://example.invalid/A" peerAlias)
                let mutable diagnostic=""
                try shortcut.runNamed("A","open",ignore) with error -> diagnostic<-error.Message
                check (diagnostic.Contains(sprintf "hwnd=0x%X " (peer.Handle.ToInt64())) &&
                       diagnostic.Contains("read=provider-command-unavailable reason=shared-profile") &&
                       launches.Count=beforeOpen) "An unreadable peer's live profile alias did not block A before dispatch"
                shortcut.setLaunchTarget(aSlot.slotId.Value,executable,"Same",WorkspaceTargets.chrome "https://example.invalid/A" openProfile)
            finally Directory.Delete(ProfileFixtures.contained directory peerAlias,false)
            let imageProbe = Path.Combine(__SOURCE_DIRECTORY__,"Debug","ProcessContextProbe.exe")
            let start = Diagnostics.ProcessStartInfo(imageProbe,UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true)
            use foreign = Diagnostics.Process.Start start
            use lifetime = foreign.StandardInput
            let foreignHwnd = IntPtr(Int64.Parse(foreign.StandardOutput.ReadLine()))
            let foreignStart = foreign.StartTime.ToUniversalTime().Ticks
            check (Win32Helper.GetWindowProcessId foreignHwnd=foreign.Id && (WorkspaceRuntime.registry.Owner foreignHwnd).IsNone) "Synthetic outside HWND must be unclaimed and owned by the peer"
            check (ProcessCommandLine.ConfirmsImageOnly(foreign.Id,foreignStart,imageProbe)) "x86 reader could not verify the x64 peer's image-only command"
            check (not(ProcessCommandLine.ConfirmsImageOnly(foreign.Id,foreignStart+1L,imageProbe)) &&
                   not(ProcessCommandLine.ConfirmsImageOnly(foreign.Id,foreignStart,executable))) "Image-only proof accepted a mismatched process birth or executable"
            identities.[foreignHwnd] <- []
            externalWindows <- [foreignHwnd]
            shortcut.openById(aWorkspace.workspaceId.Value,fun value -> result <- Some value)
            check ((scheduled.Dequeue())() && result.Value.failed.IsEmpty && result.Value.pending.IsEmpty &&
                   launches.Count=beforeOpen+1 && launches.[beforeOpen]=aSlot.slotId.Value) "Unreadable peer with verified distinct profile blocked A"
            check (WorkspaceRuntime.registry.Owner peer.Handle=peerOwner && (WorkspaceRuntime.registry.Owner independent.Handle).IsNone)
                  "Opening A changed an outside membership"
            check ((WorkspaceRuntime.registry.Owner foreignHwnd).IsNone && not foreign.HasExited) "Opening A acquired or closed the outside peer"
            lifetime.Close()
            check (foreign.WaitForExit(5000) && foreign.ExitCode=0) "Outside peer failed to exit normally on EOF"
            let causalWorkspace=Workspace(name="Causal exact window")
            let causalGroup=WorkspaceGroup(name="Causal title change",placement=(OS().windowFromHwnd independent.Handle).placement)
            let causalSlot=WorkspaceWindow(name="causal",title="Provisional title",processPath=executable)
            causalSlot.zorder<-0
            causalSlot.matchType<-WorkspaceWindowTitleMatchType.ExactMatch
            causalSlot.launchTarget<-Some {arguments=["causal-title-identity"];identityArgument="causal-title-identity";workingDirectory="";requiresConfirmation=false}
            causalGroup.addWindow causalSlot
            causalWorkspace.addGroup causalGroup
            // Earlier shortcut fixtures deliberately write through another model.
            model.loadSettings()
            model.addWorkspace causalWorkspace
            let mutable causalResult=None
            model.runNamed(causalWorkspace.name,"open",fun value -> causalResult<-Some value)
            check ((scheduled.Dequeue())() && causalResult.Value.restored=1 && causalResult.Value.pending.IsEmpty && causalResult.Value.failed.IsEmpty)
                  "An exact window receipt still required the provisional title"
            check ((WorkspaceRuntime.registry.Snapshot causalWorkspace.workspaceId.Value |> List.map(fun claim -> claim.slot.slot))=[causalSlot.slotId.Value])
                  "Causal title-change fixture claimed the wrong slot"
            let terminalQueue=Queue<unit -> bool>()
            let terminalTitle="WindowTabs-"+Guid.NewGuid().ToString("N")
            let mutable terminalHandle=IntPtr.Zero
            let terminalModel=WorkspaceModel(inventory=(fun () -> if terminalHandle=IntPtr.Zero then [] else [terminalHandle]),
                                             identityArguments=(fun _ -> []),schedule=(fun step -> terminalQueue.Enqueue step),
                                             terminalWindowImage=(fun path -> path=executable),
                                             launchSlot=(fun _ ->
                                                 let form=makeForm "terminal-unrelated-process-arguments"
                                                 form.Text<-terminalTitle
                                                 terminalHandle<-form.Handle
                                                 TerminalLaunch terminalTitle))
            terminalModel.loadSettings()
            let terminalWorkspace=Workspace(name="Terminal causal receipt")
            let terminalGroup=WorkspaceGroup(name=terminalWorkspace.name,placement=(OS().windowFromHwnd independent.Handle).placement)
            let terminalLauncher=Path.Combine(directory,"wt.exe")
            File.Copy(executable,terminalLauncher)
            let terminalDirectory=Directory.CreateDirectory(Path.Combine(directory,"terminal-project")).FullName
            let terminalSlot=WorkspaceWindow(name="terminal",title="Prior terminal title",processPath=terminalLauncher)
            terminalSlot.zorder<-0
            terminalSlot.matchType<-WorkspaceWindowTitleMatchType.ExactMatch
            terminalSlot.launchTarget<-Some(WorkspaceTargets.terminal terminalDirectory "PowerShell")
            terminalGroup.addWindow terminalSlot
            terminalWorkspace.addGroup terminalGroup
            terminalModel.addWorkspace terminalWorkspace
            let mutable terminalResult=None
            terminalModel.runNamed(terminalWorkspace.name,"open",fun value -> terminalResult<-Some value)
            check ((terminalQueue.Dequeue())() && terminalResult.Value.restored=1 && terminalResult.Value.pending.IsEmpty && terminalResult.Value.failed.IsEmpty)
                  "The verified new Terminal window was not assigned automatically"
            check ((WorkspaceRuntime.registry.Snapshot terminalWorkspace.workspaceId.Value |> List.map(fun claim -> claim.slot.slot))=[terminalSlot.slotId.Value])
                  "Terminal causal receipt claimed the wrong slot"
            let codexQueue=Queue<unit -> bool>()
            let mutable codexHandle=IntPtr.Zero
            let codexThread=Guid.NewGuid()
            let codexModel=WorkspaceModel(inventory=(fun () -> if codexHandle=IntPtr.Zero then [] else [codexHandle]),
                                          identityArguments=(fun _ -> []),schedule=(fun step -> codexQueue.Enqueue step),
                                          codexWindowImage=(fun _ -> true),
                                          launchSlot=(fun slot ->
                                              let expected=(WorkspaceTargets.codexThreadId slot.launchTarget.Value).Value
                                              check (expected=codexThread) "Codex launch adapter received another thread"
                                              let form=makeForm "Codex thread fixture"
                                              codexHandle<-form.Handle
                                              CodexThreadRequest expected))
            codexModel.loadSettings()
            let codexWorkspace=Workspace(name="Codex deep link receipt")
            let codexGroup=WorkspaceGroup(name=codexWorkspace.name,placement=(OS().windowFromHwnd independent.Handle).placement)
            let codexLauncher=Path.Combine(directory,"ChatGPT.exe")
            File.Copy(executable,codexLauncher)
            let codexSlot=WorkspaceWindow(name="codex-thread",title="Mutable thread title",processPath=codexLauncher,zorder=0)
            codexSlot.matchType<-WorkspaceWindowTitleMatchType.ExactMatch
            codexSlot.launchTarget<-Some(WorkspaceTargets.codexThread(codexThread.ToString("D")))
            codexGroup.addWindow codexSlot
            codexWorkspace.addGroup codexGroup
            codexModel.addWorkspace codexWorkspace
            let mutable codexResult=None
            codexModel.runNamed(codexWorkspace.name,"open",fun value -> codexResult<-Some value)
            check ((codexQueue.Dequeue())() && codexResult.Value.restored=1 && codexResult.Value.pending.IsEmpty && codexResult.Value.failed.IsEmpty)
                  "A sole fresh Codex window was not assigned to its deep-link slot"
            check ((WorkspaceRuntime.registry.Snapshot codexWorkspace.workspaceId.Value |> List.map(fun claim -> claim.slot.slot))=[codexSlot.slotId.Value])
                  "Codex deep-link receipt claimed the wrong slot"
            use existingCodex=makeForm "Existing protected Codex window"
            let mutable blockedLaunches=0
            let blockedModel=WorkspaceModel(inventory=(fun () -> [existingCodex.Handle]),identityArguments=(fun _ -> []),
                                            codexWindowImage=(fun _ -> true),launchSlot=(fun _ -> blockedLaunches<-blockedLaunches+1;CodexThreadRequest codexThread))
            blockedModel.loadSettings()
            let blockedWorkspace=Workspace(name="Blocked Codex reuse")
            let blockedGroup=WorkspaceGroup(name=blockedWorkspace.name,placement=(OS().windowFromHwnd independent.Handle).placement)
            let blockedSlot=WorkspaceWindow(name="blocked-thread",title="Never reuse",processPath=codexLauncher,zorder=0)
            blockedSlot.matchType<-WorkspaceWindowTitleMatchType.ExactMatch
            blockedSlot.launchTarget<-Some(WorkspaceTargets.codexThread(codexThread.ToString("D")))
            blockedGroup.addWindow blockedSlot
            blockedWorkspace.addGroup blockedGroup
            blockedModel.addWorkspace blockedWorkspace
            let mutable blockedError=""
            try blockedModel.runNamed(blockedWorkspace.name,"open",ignore) with error -> blockedError<-error.Message
            check (blockedLaunches=0 && blockedError.Contains("could be reused"))
                  "A Codex deep link contacted the singleton app while an existing window could be reused"
            check ((WorkspaceRuntime.registry.Owner existingCodex.Handle).IsNone) "Blocked Codex preflight acquired the existing window"
            let mutable multiLaunches=0
            let multiModel=WorkspaceModel(inventory=(fun () -> []),identityArguments=(fun _ -> []),codexWindowImage=(fun _ -> true),
                                          launchSlot=(fun _ -> multiLaunches<-multiLaunches+1;CodexThreadRequest codexThread))
            multiModel.loadSettings()
            let multiWorkspace=Workspace(name="Two missing Codex threads")
            let multiGroup=WorkspaceGroup(name=multiWorkspace.name,placement=(OS().windowFromHwnd independent.Handle).placement)
            for index in 1..2 do
                let slot=WorkspaceWindow(name="thread-"+string index,title="Thread",processPath=codexLauncher,zorder=index-1)
                slot.matchType<-WorkspaceWindowTitleMatchType.ExactMatch
                slot.launchTarget<-Some(WorkspaceTargets.codexThread(Guid.NewGuid().ToString("D")))
                multiGroup.addWindow slot
            multiWorkspace.addGroup multiGroup
            multiModel.addWorkspace multiWorkspace
            let mutable multiError=""
            try multiModel.runNamed(multiWorkspace.name,"open",ignore) with error -> multiError<-error.Message
            check (multiLaunches=0 && multiError.Contains("explicit window targeting"))
                  "An indivisible workspace partially launched multiple missing Codex threads"
            use restartCodex1=makeForm "Owned Codex restart one"
            use restartCodex2=makeForm "Owned Codex restart two"
            let mutable restartLaunches=0
            let mutable restartCloses=0
            let restartModel=WorkspaceModel(inventory=(fun () -> [restartCodex1.Handle;restartCodex2.Handle]),identityArguments=(fun _ -> []),
                                            codexWindowImage=(fun _ -> true),closeWindow=(fun _ -> restartCloses<-restartCloses+1),
                                            launchSlot=(fun _ -> restartLaunches<-restartLaunches+1;CodexThreadRequest codexThread))
            restartModel.loadSettings()
            let restartWorkspace=Workspace(name="Two owned Codex threads")
            let restartGroup=WorkspaceGroup(name=restartWorkspace.name,placement=(OS().windowFromHwnd independent.Handle).placement)
            for index in 1..2 do
                let slot=WorkspaceWindow(name="owned-thread-"+string index,title="Thread",processPath=codexLauncher,zorder=index-1)
                slot.matchType<-WorkspaceWindowTitleMatchType.ExactMatch
                slot.launchTarget<-Some(WorkspaceTargets.codexThread(Guid.NewGuid().ToString("D")))
                restartGroup.addWindow slot
            restartWorkspace.addGroup restartGroup
            restartModel.addWorkspace restartWorkspace
            for slot,form in List.zip (restartGroup.windows.list |> List.map(fun item -> item :?> WorkspaceWindow)) [restartCodex1;restartCodex2] do
                let observed=WorkspaceRuntime.stamp form.Handle |> Option.get
                check (WorkspaceRuntime.claim({workspace=restartWorkspace.workspaceId.Value;slot=slot.slotId.Value},restartGroup.groupId.Value,observed))
                      "Could not establish an owned Codex restart fixture"
            let mutable restartError=""
            try restartModel.runNamed(restartWorkspace.name,"restart",ignore) with error -> restartError<-error.Message
            check (restartCloses=0 && restartLaunches=0 && restartError.Contains("cannot be restarted"))
                  "Restart closed an owned Codex window before detecting that the workspace was not safely reopenable"
            let volatileQueue=Queue<unit -> bool>()
            let mutable volatileNow=DateTime.UtcNow
            let mutable volatileHandle=IntPtr.Zero
            let mutable volatileReads=0
            let volatileModel=WorkspaceModel(inventory=(fun () -> if volatileHandle=IntPtr.Zero then [] else [volatileHandle]),
                                             identityArguments=(fun hwnd ->
                                                 if hwnd<>volatileHandle then [] else
                                                 volatileReads<-volatileReads+1
                                                 if volatileReads=1 then ["volatile-identity"] else ["changed-identity"]),
                                             clock=(fun () -> volatileNow),schedule=(fun step -> volatileQueue.Enqueue step),
                                             launchSlot=(fun _ ->
                                                 let form=makeForm "volatile-identity"
                                                 volatileHandle<-form.Handle
                                                 WindowLaunch(WorkspaceRuntime.stamp form.Handle |> Option.get)))
            volatileModel.loadSettings()
            let volatileWorkspace=Workspace(name="Changed between plan and claim")
            let volatileGroup=WorkspaceGroup(name=volatileWorkspace.name,placement=(OS().windowFromHwnd independent.Handle).placement)
            let volatileSlot=WorkspaceWindow(name="volatile",title="Provisional",processPath=executable)
            volatileSlot.zorder<-0
            volatileSlot.matchType<-WorkspaceWindowTitleMatchType.ExactMatch
            volatileSlot.launchTarget<-Some {arguments=["volatile-identity"];identityArgument="volatile-identity";workingDirectory="";requiresConfirmation=false}
            volatileGroup.addWindow volatileSlot
            volatileWorkspace.addGroup volatileGroup
            volatileModel.addWorkspace volatileWorkspace
            let mutable volatileResult=None
            volatileModel.runNamed(volatileWorkspace.name,"open",fun value -> volatileResult<-Some value)
            volatileNow<-volatileNow.AddSeconds 16.0
            check ((volatileQueue.Dequeue())() && volatileResult.Value.pending.Length=1 && volatileResult.Value.restored=0)
                  "A candidate changed between planning and claim was assigned"
            check ((WorkspaceRuntime.registry.Owner volatileHandle).IsNone) "Changed candidate retained a workspace claim"
            let migrationHandles=(snd workspaces.[0]) |> List.filter(fun form -> not form.IsDisposed) |> List.map(fun form -> form.Handle)
            let migrationModel=WorkspaceModel(inventory=(fun () -> migrationHandles),identityArguments=(fun hwnd -> identities.[hwnd]),
                                              captureLaunchTarget=(fun hwnd -> if autoCapture.Value then identities.TryGetValue hwnd |> function | true,args -> Some {arguments=args;identityArgument=args.Head;workingDirectory="";requiresConfirmation=false} | _ -> None else None),
                                              clock=(fun () -> instant),schedule=(fun step -> scheduled.Enqueue step),
                                              launchSlot=(fun slot ->
                                                  launches.Add slot.slotId.Value
                                                  let form=makeForm slot.launchTarget.Value.identityArgument
                                                  WindowLaunch(WorkspaceRuntime.stamp(form.Handle).Value)))
            migrationModel.loadSettings()
            // Saved-group editing is independent of the live desktop: stable slot identities
            // reorder and move closed definitions while unknown JSON and valid split references stay.
            let editable=Workspace(name="Persisted editor fixture")
            let editGroupA=WorkspaceGroup(name="Saved A",placement=(OS().windowFromHwnd independent.Handle).placement)
            let editGroupB=WorkspaceGroup(name="Saved B",placement=(OS().windowFromHwnd independent.Handle).placement)
            let editSlot name =
                let slot=WorkspaceWindow(name=name,title=name,processPath=executable,zorder=0)
                slot.matchType<-WorkspaceWindowTitleMatchType.ExactMatch
                slot.ensureIdentity()
                slot
            let editA,editB,editC=editSlot "A",editSlot "B",editSlot "C"
            editGroupA.addWindow editA;editGroupA.addWindow editB;editGroupB.addWindow editC
            editGroupA.split<-Some {parked=false;frame=Rect(Pt(10,20),Sz(600,400));panes=[0,{levels=[SideBySide,First];ratios=[0.5];focused=true;parked=false};1,{levels=[SideBySide,Second];ratios=[0.5];focused=false;parked=false}]}
            editable.addGroup editGroupA;editable.addGroup editGroupB;editable.ensureIdentity()
            let editableRaw=editable.serialize()
            editableRaw.["vendor.workspace"]<-JValue("keep")
            editableRaw.["groups"].[0].["vendor.group"]<-JValue(7)
            editableRaw.["groups"].[0].["windows"].[0].["vendor.slot"]<-JValue("keep")
            let editable=Workspace.deserialize editableRaw
            migrationModel.addWorkspace editable
            let first=migrationModel.groupEdits editable
            migrationModel.rearrangeGroups(editable,[{first.[0] with slots=List.rev first.[0].slots};first.[1]])
            let reordered=editable.serialize()
            let reorderedPanes=WorkspaceDocument.objects (reordered.["groups"].[0].["split"] :?> JObject) "panes"
            let reorderedIds=reorderedPanes |> List.map(fun pane -> pane.["slotId"].Value<string>())
            let slotText (SlotId id)=id.ToString("D")
            let reorderedWindows=WorkspaceDocument.objects (reordered.["groups"].[0] :?> JObject) "windows" |> List.map(fun slot -> slot.["slotId"].Value<string>())
            check (reorderedWindows=[slotText editB.slotId.Value;slotText editA.slotId.Value] &&
                   reorderedIds=[slotText editA.slotId.Value;slotText editB.slotId.Value] && reordered.["vendor.workspace"].Value<string>()="keep" && reordered.["groups"].[0].["vendor.group"].Value<int>()=7)
                  "Saved-group reorder lost stable split references or unknown workspace/group JSON"
            let after=migrationModel.groupEdits editable
            migrationModel.rearrangeGroups(editable,[{after.[0] with slots=[editA.slotId.Value;editC.slotId.Value]};{groupId=None;name="Saved C";slots=[editB.slotId.Value]}])
            let moved=editable.serialize()
            let movedSlots=WorkspaceDocument.objects moved "groups" |> List.map(fun group ->
                WorkspaceDocument.objects group "windows" |> List.map(fun slot -> slot.["slotId"].Value<string>()))
            check (movedSlots=[[slotText editA.slotId.Value;slotText editC.slotId.Value];[slotText editB.slotId.Value]])
                  "Saved-group editor did not preserve the requested group and slot order"
            check (isNull moved.["groups"].[0].["split"] && moved.["groups"].[0].["windows"].[0].["vendor.slot"].Value<string>()="keep")
                  "Moving a split pane kept an invalid split or discarded unknown slot JSON"
            let migrationWorkspace=migrationModel.workspaces.list |> List.find(fun ws -> ws.name="A")
            let migrationSlot=(migrationWorkspace.groups.head :?> WorkspaceGroup).windows.head :?> WorkspaceWindow
            migrationSlot.launchTarget<-None
            migrationModel.saveSettings()
            check (migrationModel.incompleteWorkspaces |> List.exists(fun (ws,missing) -> ws.name="A" && missing |> List.exists(fun slot -> slot.slotId=migrationSlot.slotId)))
                  "A saved workspace without reopening data was not reported as incomplete"
            autoCapture.Value<-true
            migrationModel.loadSettings()
            check (migrationModel.incompleteWorkspaces |> List.forall(fun (ws,_) -> ws.name<>"A"))
                  "Startup migration did not persist a target from verified live membership"
            let directWorkspace=Workspace(name="Existing standalone launcher")
            let directGroup=WorkspaceGroup(name=directWorkspace.name,placement=(OS().windowFromHwnd independent.Handle).placement)
            let directSlot=WorkspaceWindow(name=Path.GetFileName executable,title="Standalone tool",processPath=executable,zorder=0)
            directSlot.matchType<-WorkspaceWindowTitleMatchType.ExactMatch
            directGroup.addWindow directSlot
            directWorkspace.addGroup directGroup
            migrationModel.addWorkspace directWorkspace
            migrationModel.loadSettings()
            let migratedDirect=migrationModel.workspaces.list |> List.find(fun ws -> ws.name=directWorkspace.name)
            let migratedDirectSlot=(migratedDirect.groups.head :?> WorkspaceGroup).windows.head :?> WorkspaceWindow
            check (migratedDirectSlot.launchTarget |> Option.exists(WorkspaceTargets.directExecutable executable))
                  "Startup did not repair an existing closed standalone executable slot"
        finally
            WorkspaceRuntime.registry.Synchronize []
            for info in desktopApi.groups.list |> List.map(fun group -> group :?> GroupInfo) do
                for hwnd in (info :> IGroup).windows.list do (info :> IGroup).removeWindow hwnd
                (info :> IGroup).destroy()
            for form in forms do form.Dispose()
        printfn "PASS: %d runtime ownership, named restore, lifecycle, merge and shortcut assertions." assertions
    finally
        if Directory.Exists targetDirectory then Directory.Delete(targetDirectory,true)
        Environment.CurrentDirectory <- previousDirectory
#if COMPANION_CONTRACTS
let companionOnly() =
    let directory=Path.Combine(__SOURCE_DIRECTORY__,"Debug","companion-contracts-"+Guid.NewGuid().ToString("N"))
    Directory.CreateDirectory directory |> ignore
    acceptanceContracts directory
    printfn "PASS: %d companion contract assertions (synthetic only)." assertions
TestInit.run companionOnly
#else
TestInit.run main
#endif
