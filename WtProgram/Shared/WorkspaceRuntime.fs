namespace Bemo
open System
open System.Collections.Generic
open System.Runtime.InteropServices

type WorkspaceMembership = { slot:WorkspaceSlotRef; group:GroupId; window:WorkspaceWindowInstance }
type internal WorkspaceProfileWitness = { path:string; directory:Bemo.Win32.WorkspaceProfilePath.DirectoryIdentity; imageId:string }

/// A verified resource or process argument captured for reopening one saved slot.
type WorkspaceLaunchTarget = { arguments:string list; workingDirectory:string; identityArgument:string; requiresConfirmation:bool }
type WorkspaceLaunchReceipt =
    | ProcessLaunch of pid:int * processStarted:int64
    | ProfileProcessLaunch of processStarted:int64 * previous:WorkspaceWindowInstance list
    | TerminalLaunch of title:string
    | TerminalWindowLaunch of previous:WorkspaceWindowInstance list * title:string
    | CodexThreadRequest of threadId:Guid
    | CodexThreadLaunch of previous:WorkspaceWindowInstance list * threadId:Guid
    | ExplorerRequest of folder:string
    | ExplorerWindowLaunch of previous:WorkspaceWindowInstance list * folder:string
    | ShortcutRequest of shortcut:string
    | ShortcutWindowLaunch of previous:WorkspaceWindowInstance list * shortcut:string
    | WindowLaunch of WorkspaceWindowInstance

module WorkspaceTargets =
    [<DllImport("shell32.dll",CharSet=CharSet.Unicode,SetLastError=true)>]
    extern IntPtr private CommandLineToArgvW(string line,int& count)
    [<DllImport("kernel32.dll")>]
    extern IntPtr private LocalFree(IntPtr memory)
    let arguments line =
        let mutable count = 0
        let memory = if String.IsNullOrWhiteSpace line then IntPtr.Zero else CommandLineToArgvW(line,&count)
        if memory=IntPtr.Zero then [] else
        try [for index in 0..count-1 -> Marshal.PtrToStringUni(Marshal.ReadIntPtr(memory,index*IntPtr.Size))]
        finally LocalFree memory |> ignore
    let quote (value:string) =
        let result = Text.StringBuilder("\"")
        let mutable slashes = 0
        for character in value do
            if character='\\' then slashes <- slashes+1
            else
                result.Append('\\',if character='"' then slashes*2+1 else slashes) |> ignore
                result.Append character |> ignore
                slashes <- 0
        result.Append('\\',slashes*2).Append('"').ToString()
    let directExecutable executable (target:WorkspaceLaunchTarget) =
        target.arguments.IsEmpty && IO.Path.IsPathRooted target.identityArgument &&
        String.Equals(Bemo.Win32.WorkspaceProfilePath.ResolveFile executable,
                      Bemo.Win32.WorkspaceProfilePath.ResolveFile target.identityArgument,
                      StringComparison.OrdinalIgnoreCase)
    let shortcutPath (target:WorkspaceLaunchTarget) =
        match target.arguments with
        | [shortcut;identity] when target.identityArgument=identity && target.workingDirectory=IO.Path.GetDirectoryName shortcut &&
                          IO.Path.IsPathRooted shortcut && IO.Path.GetExtension(shortcut).Equals(".lnk",StringComparison.OrdinalIgnoreCase) -> Some shortcut
        | _ -> None
    let validate (target:WorkspaceLaunchTarget) =
        let direct =
            target.arguments.IsEmpty && IO.Path.IsPathRooted target.identityArgument &&
            IO.File.Exists target.identityArgument
        if String.IsNullOrWhiteSpace target.identityArgument || (not direct && not(List.contains target.identityArgument target.arguments)) ||
           target.arguments |> List.exists(fun value -> isNull value || value.Contains("\u0000")) then
            invalidArg "target" "A launch target needs an explicit identity argument present in its arguments"
    let matches path title target candidatePath candidateTitle candidateArguments =
        String.Equals(path,candidatePath,StringComparison.OrdinalIgnoreCase) && title=candidateTitle &&
        List.contains target.identityArgument candidateArguments
    let matchesWindowReceipt path target candidatePath candidateArguments =
        String.Equals(path,candidatePath,StringComparison.OrdinalIgnoreCase) &&
        (directExecutable path target || List.contains target.identityArgument candidateArguments)
    let matchesProcessReceipt path title target candidatePath candidateTitle candidateArguments =
        let documentTitles =
            if IO.Path.GetFileName(path).Equals("notepad++.exe",StringComparison.OrdinalIgnoreCase) &&
               List.contains "-nosession" target.arguments && not(List.contains "-openSession" target.arguments) &&
               IO.Path.IsPathRooted target.identityArgument then
                [IO.Path.GetFileName(target.identityArgument)+" - Notepad++";target.identityArgument+" - Notepad++"]
            else []
        matchesWindowReceipt path target candidatePath candidateArguments &&
        (candidateTitle=title || List.contains candidateTitle documentTitles)
    let receiptStillCurrent (matches:unit -> bool) (observe:IntPtr -> WorkspaceWindowInstance option) (expected:WorkspaceWindowInstance) =
        matches() && observe expected.hwnd=Some expected
    let profileProcessReceiptCurrent started previous observed =
        started>0L && observed.processStarted>=started && not(List.contains observed previous)
    let terminalWindowReceiptCurrent previous title candidateTitle observed =
        not(String.IsNullOrWhiteSpace title) && candidateTitle=title && not(List.contains observed previous)
    let explorerWindowReceiptCurrent previous expectedFolder actualFolder observed =
        not(List.contains observed previous) && not(String.IsNullOrWhiteSpace actualFolder) &&
        (Bemo.Win32.WorkspaceProfilePath.ObserveDirectory expectedFolder).SameAs(Bemo.Win32.WorkspaceProfilePath.ObserveDirectory actualFolder)
    let shortcutWindowReceiptCurrent previous expectedPath expectedTitle target candidatePath candidateTitle candidateArguments observed =
        candidateTitle=expectedTitle && not(List.contains observed previous) &&
        String.Equals(IO.Path.GetFileName expectedPath,IO.Path.GetFileName candidatePath,StringComparison.OrdinalIgnoreCase) &&
        List.contains target.identityArgument candidateArguments
    let absolutePath (path:string) =
        let drive = not(String.IsNullOrWhiteSpace path) && path.Length>=3 && Char.IsLetter(path.[0]) && path.[1]=':' && (path.[2]='\\' || path.[2]='/')
        let unc = not(String.IsNullOrWhiteSpace path) && path.StartsWith(@"\\") && (path.Substring(2).Split([|'\\';'/'|],StringSplitOptions.RemoveEmptyEntries).Length>=2)
        if not(drive || unc) then invalidArg "path" "A fully qualified Windows path is required"
        IO.Path.GetFullPath(path).TrimEnd([|'\\';'/'|])
    let isolatedProfileArguments args =
        let profileSwitch (value:string) =
            let separator = value.IndexOf('=')
            let name = if separator<0 then value else value.Substring(0,separator)
            let bare = name.TrimStart([|'-';'/'|])
            name<>bare && String.Equals(bare,"user-data-dir",StringComparison.OrdinalIgnoreCase)
        let rec read remaining found =
            match remaining with
            | [] -> found
            | "--user-data-dir"::value::tail when not(value.StartsWith("--")) -> read tail (Bemo.Win32.WorkspaceProfilePath.Normalize(value)::found)
            | "--user-data-dir"::_ -> invalidArg "arguments" "Missing isolated profile path"
            | value::tail when value.StartsWith("--user-data-dir=") -> read tail (Bemo.Win32.WorkspaceProfilePath.Normalize(value.Substring("--user-data-dir=".Length))::found)
            | value::_ when profileSwitch value -> invalidArg "arguments" "Use the documented isolated-profile switch syntax"
            | _::tail -> read tail found
        match read args [] with
        | [] -> None
        | [profile] -> Some profile
        | _ -> invalidArg "arguments" "Ambiguous duplicate profile flags"
    let isolatedProfile target = isolatedProfileArguments target.arguments
    let productFamily product =
        match product with
        | "Visual Studio Code" | "Visual Studio Code - Insiders" -> Some "vscode"
        | "Google Chrome" -> Some "chrome"
        | _ -> None
    let mayShareProfile executable otherExecutable sameFile =
        let namedFamily path =
            match IO.Path.GetFileName(path).ToLowerInvariant() with
            | "code.exe" | "code-insiders.exe" -> Some "vscode"
            | "chrome.exe" -> Some "chrome"
            | _ -> None
        let family path =
            namedFamily path |> Option.orElseWith(fun () ->
                // Metadata can make a renamed copy relevant; it never grants permission to skip it.
                try
                    let version=Diagnostics.FileVersionInfo.GetVersionInfo path
                    productFamily version.ProductName
                with _ -> None)
        sameFile || (family executable |> Option.exists(fun value -> family otherExecutable=Some value))

    let profileEvidence related args : Result<string option,string> =
        if List.isEmpty args then Error(if related then "related-context-unavailable" else "unknown-context-unavailable")
        else
            match isolatedProfileArguments args with
            | Some profile -> Ok(Some profile)
            | None when related -> Error "related-implicit-profile"
            | None -> Ok None

    let isVsCodeExecutable executable =
        match IO.Path.GetFileName(executable).ToLowerInvariant() with "code.exe" | "code-insiders.exe" -> true | _ -> false
    let isChromeExecutable executable =
        IO.Path.GetFileName(executable).Equals("chrome.exe",StringComparison.OrdinalIgnoreCase)
    let isTerminalLauncher executable =
        match IO.Path.GetFileName(executable).ToLowerInvariant() with "wt.exe" | "windowsterminal.exe" -> true | _ -> false
    let isExplorerExecutable executable =
        IO.Path.GetFileName(executable).Equals("explorer.exe",StringComparison.OrdinalIgnoreCase)
    let isScriptHost executable =
        ["python.exe";"pythonw.exe";"py.exe";"node.exe";"dotnet.exe";"java.exe";"javaw.exe"
         "cmd.exe";"powershell.exe";"pwsh.exe";"wscript.exe";"cscript.exe";"rundll32.exe"]
        |> List.contains (IO.Path.GetFileName(executable).ToLowerInvariant())
    let terminalImageMetadata executable original product company =
        IO.Path.GetFileName(executable).Equals("WindowsTerminal.exe",StringComparison.OrdinalIgnoreCase) &&
        String.Equals(original,"WindowsTerminal.exe",StringComparison.OrdinalIgnoreCase) &&
        String.Equals(product,"Windows Terminal",StringComparison.Ordinal) &&
        String.Equals(company,"Microsoft Corporation",StringComparison.Ordinal)
    let isWindowsTerminalWindow executable =
        try
            let version=Diagnostics.FileVersionInfo.GetVersionInfo executable
            terminalImageMetadata executable version.OriginalFilename version.ProductName version.CompanyName
        with _ -> false
    let codexDesktopMetadata executable original product company =
        IO.Path.GetFileName(executable).Equals("ChatGPT.exe",StringComparison.OrdinalIgnoreCase) &&
        String.Equals(original,"chrome.exe",StringComparison.OrdinalIgnoreCase) &&
        String.Equals(product,"Codex",StringComparison.Ordinal) &&
        String.Equals(company,"OpenAI OpCo, LLC",StringComparison.Ordinal)
    let isCodexDesktopWindow executable =
        try
            let version=Diagnostics.FileVersionInfo.GetVersionInfo executable
            codexDesktopMetadata executable version.OriginalFilename version.ProductName version.CompanyName
        with _ -> false
    let codexThreadReceiptCurrent previous observed = not(List.contains observed previous)

    let chromePolicyConfigured() =
        try
            let views=if Environment.Is64BitOperatingSystem then [Microsoft.Win32.RegistryView.Registry64;Microsoft.Win32.RegistryView.Registry32] else [Microsoft.Win32.RegistryView.Default]
            [Microsoft.Win32.RegistryHive.CurrentUser;Microsoft.Win32.RegistryHive.LocalMachine]
            |> List.exists(fun hive -> views |> List.exists(fun view ->
                use root=Microsoft.Win32.RegistryKey.OpenBaseKey(hive,view)
                use policy=root.OpenSubKey(@"Software\Policies\Google\Chrome")
                not(isNull policy) && not(isNull(policy.GetValue("UserDataDir")))))
        with _ -> true

    let chromeDefaultRelative executable product =
        if product<>"Google Chrome" then Error "implicit-profile-branding-unverifiable" else
        let image = IO.Path.GetFullPath(executable).Replace('/','\\').ToLowerInvariant()
        [@"\google\chrome\application\chrome.exe",@"Google\Chrome\User Data"
         @"\google\chrome beta\application\chrome.exe",@"Google\Chrome Beta\User Data"
         @"\google\chrome dev\application\chrome.exe",@"Google\Chrome Dev\User Data"
         @"\google\chrome sxs\application\chrome.exe",@"Google\Chrome SxS\User Data"
         @"\google\chrome for testing\application\chrome.exe",@"Google\Chrome for Testing\User Data"]
        |> List.tryPick(fun (ending,profile) -> if image.EndsWith(ending,StringComparison.OrdinalIgnoreCase) then Some profile else None)
        |> Option.map Ok |> Option.defaultValue(Error "implicit-profile-path-unverifiable")

    /// Google Chrome Windows defaults published by Chromium. Unknown branding/channel stays blocked.
    let implicitChromeProfile policyConfigured executable (environment:Bemo.ProcessCommandLine.EnvironmentObservation) =
        if policyConfigured then Error "chrome-profile-policy-unverifiable"
        elif not(isChromeExecutable executable) || environment.Status<>"native-environment" then Error "implicit-profile-environment-unavailable" else
        let local = environment.Get "LOCALAPPDATA" |> Option.ofObj |> Option.filter(String.IsNullOrEmpty >> not)
        let relative =
            try chromeDefaultRelative executable (Diagnostics.FileVersionInfo.GetVersionInfo(executable).ProductName)
            with _ -> Error "implicit-profile-branding-unverifiable"
        match local,relative with
        | Some root,Ok profile when IO.Path.IsPathRooted root ->
            try Ok(Bemo.Win32.WorkspaceProfilePath.Normalize(IO.Path.Combine(root,profile)))
            with _ -> Error "implicit-profile-path-unverifiable"
        | _,Error why -> Error why
        | _ -> Error "implicit-profile-path-unverifiable"

    let implicitVsCodeProfile executable (environment:Bemo.ProcessCommandLine.EnvironmentObservation) =
        let app = IO.Path.GetFileName(executable).ToLowerInvariant()
        let dataFolder = if app="code-insiders.exe" then "Code - Insiders" elif app="code.exe" then "Code" else ""
        if dataFolder="" || environment.Status<>"native-environment" then Error "implicit-profile-environment-unavailable" else
        // Node treats whitespace-only environment values as present; only null/empty is absent.
        let value name = environment.Get name |> Option.ofObj |> Option.filter(String.IsNullOrEmpty >> not)
        if (value "VSCODE_DEV").IsSome then Error "implicit-profile-development-override" else
        let candidate =
            match value "VSCODE_PORTABLE",value "VSCODE_APPDATA" with
            | Some portable,_ -> Some(IO.Path.Combine(portable,"user-data"))
            | _,Some appData -> Some(IO.Path.Combine(appData,dataFolder))
            | _ ->
                match value "APPDATA",value "USERPROFILE" with
                | Some appData,_ -> Some(IO.Path.Combine(appData,dataFolder))
                | _,Some user -> Some(IO.Path.Combine(user,"AppData","Roaming",dataFolder))
                | _ -> None
        match candidate with
        | Some path when IO.Path.IsPathRooted path ->
            try Ok(Bemo.Win32.WorkspaceProfilePath.Normalize path)
            with _ -> Error "implicit-profile-path-unverifiable"
        | _ -> Error "implicit-profile-path-unverifiable"

    let vsCode project userDataDirectory =
        absolutePath project |> ignore
        Bemo.Win32.WorkspaceProfilePath.Normalize userDataDirectory |> ignore
        {arguments=["--new-window";"--user-data-dir";userDataDirectory;project];workingDirectory="";identityArgument=userDataDirectory;requiresConfirmation=false}
    let chrome url userDataDirectory =
        Bemo.Win32.WorkspaceProfilePath.Normalize userDataDirectory |> ignore
        let address = Uri(url,UriKind.Absolute)
        if address.Scheme<>"https" && address.Scheme<>"http" then invalidArg "url" "Expected an HTTP(S) address"
        let profile = "--user-data-dir="+userDataDirectory
        {arguments=[profile;"--new-window";address.AbsoluteUri];workingDirectory="";identityArgument=profile;requiresConfirmation=false}
    let notepadPlusPlus resource session =
        absolutePath resource |> ignore
        {arguments=(if session then ["-multiInst";"-openSession";resource] else ["-multiInst";"-nosession";resource])
         workingDirectory="";identityArgument=resource;requiresConfirmation=false}
    let explorer folder =
        let folder=absolutePath folder
        if not(IO.Directory.Exists folder) then invalidArg "folder" "Explorer folder is unavailable"
        {arguments=["/n";folder];workingDirectory="";identityArgument=folder;requiresConfirmation=false}
    let shortcut path identity =
        let path=absolutePath path
        let identity=absolutePath identity
        if not(IO.File.Exists path) || not(IO.Path.GetExtension(path).Equals(".lnk",StringComparison.OrdinalIgnoreCase)) then
            invalidArg "path" "An existing Windows shortcut is required"
        if not(IO.File.Exists identity) then invalidArg "identity" "The shortcut needs an existing script identity"
        {arguments=[path;identity];workingDirectory=IO.Path.GetDirectoryName path;identityArgument=identity;requiresConfirmation=false}
    let preferredShortcut executable target =
        if isScriptHost executable && IO.Path.IsPathRooted target.identityArgument && IO.File.Exists target.identityArgument then
            Bemo.Win32.WorkspaceShortcut.FindLauncherForResource(target.identityArgument) |> Option.ofObj |> Option.map(fun link -> shortcut link target.identityArgument)
        else None
    let explorerFolder executable target =
        match target.arguments with
        | ["/n";folder] when isExplorerExecutable executable && target.identityArgument=folder && target.workingDirectory="" -> Some folder
        | _ -> None
    let terminal directory profile =
        absolutePath directory |> ignore
        {arguments=["--window";"new";"new-tab";"--startingDirectory";directory]@(if String.IsNullOrWhiteSpace profile then [] else ["--profile";profile])
         workingDirectory=directory;identityArgument=directory;requiresConfirmation=false}
    let codexSession directory codexExecutable session =
        let mutable parsed = Guid.Empty
        if not(Guid.TryParse(session,&parsed)) || parsed=Guid.Empty || not(IO.Path.IsPathRooted codexExecutable) then invalidArg "session" "Expected a session UUID and absolute Codex executable path"
        absolutePath codexExecutable |> ignore
        let target = terminal directory ""
        {target with arguments=target.arguments@[codexExecutable;"resume";parsed.ToString("D")]}

    let private parseCodexThread value =
        let mutable id=Guid.Empty
        if Guid.TryParse(value,&id) && id<>Guid.Empty then Some id else
        let mutable address=Unchecked.defaultof<Uri>
        if Uri.TryCreate(value,UriKind.Absolute,&address) &&
           address.Scheme="codex" && address.Host="threads" &&
           String.IsNullOrEmpty address.UserInfo && address.IsDefaultPort &&
           String.IsNullOrEmpty address.Query && String.IsNullOrEmpty address.Fragment &&
           address.Segments.Length=2 && address.Segments.[0]="/" &&
           Guid.TryParse(address.Segments.[1],&id) && id<>Guid.Empty &&
           String.Equals(address.AbsolutePath,"/"+id.ToString("D"),StringComparison.OrdinalIgnoreCase) then Some id
        else None
    let codexThread value =
        let id=parseCodexThread value |> Option.defaultWith(fun () -> invalidArg "thread" "Expected a Codex thread UUID or codex://threads/<thread-id> deep link")
        let address="codex://threads/"+id.ToString("D")
        {arguments=[address];workingDirectory="";identityArgument=address;requiresConfirmation=false}
    let codexThreadId (target:WorkspaceLaunchTarget) =
        match target.arguments with
        | [address] when target.identityArgument=address && target.workingDirectory="" -> parseCodexThread address
        | _ -> None

    /// A verified standalone GUI image can be reopened without inventing a document or
    /// project identity. Shared hosts and applications with dedicated adapters stay explicit.
    let standaloneExecutable executable =
        let app=IO.Path.GetFileName(executable).ToLowerInvariant()
        if isScriptHost executable || isVsCodeExecutable executable || isChromeExecutable executable ||
           isTerminalLauncher executable || isExplorerExecutable executable || app="chatgpt.exe" || app="notepad++.exe" then None
        elif IO.Path.IsPathRooted executable && IO.File.Exists executable then
            Some {arguments=[];identityArgument=executable;workingDirectory=IO.Path.GetDirectoryName executable;requiresConfirmation=false}
        else None

    let terminalArguments target =
        let args=target.arguments
        let documentedTail tail =
            match tail with
            | [] -> true
            | ["--profile";profile] -> not(String.IsNullOrWhiteSpace profile)
            | [executable;"resume";session] ->
                let mutable parsed=Guid.Empty
                let qualified = try absolutePath executable |> ignore; true with _ -> false
                qualified && Guid.TryParse(session,&parsed) && parsed<>Guid.Empty
            | _ -> false
        match args with
        | "--window"::"new"::"new-tab"::"--startingDirectory"::directory::tail when target.identityArgument=directory &&
                                                                                not(String.IsNullOrWhiteSpace directory) &&
                                                                                documentedTail tail -> Some tail
        | _ -> None
    let automaticTarget executable target =
        not target.requiresConfirmation || (codexThreadId target).IsSome ||
        (isTerminalLauncher executable && (terminalArguments target).IsSome)

    /// Persist only a concrete filesystem resource observed in the process arguments. Shared-host
    /// apps without such an identity remain blocked instead of being guessed from title or EXE.
    let capture executable commandLine explorerPath =
        if isExplorerExecutable executable then explorerPath |> Option.bind(fun folder -> try Some(explorer folder) with _ -> None)
        else
            let parsed=arguments commandLine
            let tail =
                match parsed with
                | image::rest when String.Equals(IO.Path.GetFileName image,IO.Path.GetFileName executable,StringComparison.OrdinalIgnoreCase) -> rest
                | _ -> []
            let resource = tail |> List.tryFind(fun value ->
                try IO.Path.IsPathRooted value && (IO.File.Exists value || IO.Directory.Exists value)
                with _ -> false)
            let app = IO.Path.GetFileName(executable).ToLowerInvariant()
            let verifiedBare =
                match parsed with
                | [image] when String.Equals(IO.Path.GetFileName image,IO.Path.GetFileName executable,StringComparison.OrdinalIgnoreCase) -> true
                | _ -> false
            match app,resource with
            | ("code.exe" | "code-insiders.exe"),Some project ->
                try isolatedProfileArguments tail |> Option.map(fun profile -> vsCode project profile)
                with _ -> None
            | "notepad++.exe",Some document -> Some(notepadPlusPlus document false)
            | name,_ when isChromeExecutable executable || isTerminalLauncher executable || name="chatgpt.exe" -> None
            | _,Some identity ->
                Some {arguments=tail;identityArgument=identity
                      workingDirectory=(if IO.File.Exists identity then IO.Path.GetDirectoryName identity else "")
                      requiresConfirmation=false}
            | _,None when verifiedBare -> standaloneExecutable executable
            | _ -> None
    let withTerminalReceiptTitle title target =
        match terminalArguments target with
        | Some tail -> ["--window";"new";"new-tab";"--title";title;"--suppressApplicationTitle";"--startingDirectory";target.identityArgument]@tail
        | None -> invalidArg "target" "Expected the documented Windows Terminal new-window contract"

    /// Default launches are limited to documented new-instance builders. Other adapters
    /// must be supplied explicitly; receipt rejection cannot undo singleton side effects.
    let validateProgram executable target =
        let app = IO.Path.GetFileName(executable).ToLowerInvariant()
        let args = target.arguments
        let require condition = if not condition then invalidArg "target" "The executable does not support this verified launch contract"
        match app with
        | "code.exe" | "code-insiders.exe" ->
            require ((isolatedProfile target).IsSome && List.contains "--new-window" args && not(List.contains "--reuse-window" args || List.contains "-r" args))
            if not(String.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("VSCODE_PORTABLE"))) ||
               not(String.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("VSCODE_APPDATA"))) ||
               IO.Directory.Exists(IO.Path.Combine(IO.Path.GetDirectoryName executable,"data")) then
                invalidOp "A VS Code environment override replaces the isolated profile; explicit binding is required"
        | "chrome.exe" -> require ((isolatedProfile target).IsSome && List.contains "--new-window" args)
        | "notepad++.exe" -> require (List.contains "-multiInst" args && (List.contains "-openSession" args <> List.contains "-nosession" args))
        | "explorer.exe" -> require ((explorerFolder executable target).IsSome)
        | "wt.exe" | "windowsterminal.exe" ->
            require ((terminalArguments target).IsSome)
            require ((args |> List.filter(fun arg -> arg="--window" || arg="-w" || arg.StartsWith("--window=") || (arg.StartsWith("-w") && not(arg.StartsWith("--"))))).Length=1)
        | "chatgpt.exe" ->
            require (isCodexDesktopWindow executable && (codexThreadId target).IsSome && args.Length=1)
        | _ when shortcutPath target |> Option.exists IO.File.Exists -> ()
        | _ ->
            require (directExecutable executable target ||
                     (IO.Path.IsPathRooted target.identityArgument &&
                      (IO.File.Exists target.identityArgument || IO.Directory.Exists target.identityArgument) &&
                      not args.IsEmpty))

/// Decode only documented target builders; custom targets remain unchanged until edited.
module WorkspaceTargetEditor =
    let values executable (target:WorkspaceLaunchTarget option) =
        let executable = IO.Path.GetFileName(executable).ToLowerInvariant()
        match target with
        | None -> (if executable="chatgpt.exe" then 7 elif executable.Contains("chrome") then 1 elif executable.Contains("notepad++") then 3 elif executable.Contains("terminal") || executable="wt.exe" then 5 else 0),"","",""
        | Some target when (WorkspaceTargets.shortcutPath target).IsSome -> 8,(WorkspaceTargets.shortcutPath target).Value,target.identityArgument,""
        | Some target ->
            let args = target.arguments
            let after flag = args |> List.tryFindIndex((=) flag) |> Option.bind(fun index -> args |> List.tryItem(index+1)) |> Option.defaultValue ""
            let last = args |> List.tryLast |> Option.defaultValue ""
            match WorkspaceTargets.codexThreadId target with
            | Some id -> 7,"codex://threads/"+id.ToString("D"),"",""
            | None when List.contains "resume" args && List.contains "--startingDirectory" args ->
                let resume = args |> List.findIndex((=) "resume")
                6,last,(if resume>0 then args.[resume-1] else ""),target.workingDirectory
            | None when List.contains "--startingDirectory" args -> 5,"",after "--profile",after "--startingDirectory"
            | None when List.contains "-openSession" args -> 4,after "-openSession","",target.workingDirectory
            | None when List.contains "-nosession" args -> 3,last,"",target.workingDirectory
            | None when args |> List.exists(fun value -> value.StartsWith("--user-data-dir=")) ->
                let profile = args |> List.find(fun value -> value.StartsWith("--user-data-dir="))
                1,last,profile.Substring("--user-data-dir=".Length),target.workingDirectory
            | None when List.contains "--user-data-dir" args -> 0,last,after "--user-data-dir",target.workingDirectory
            | None -> 0,last,target.identityArgument,target.workingDirectory

/// Mutual uniqueness across the whole request, rather than consuming windows in list order.
module WorkspaceAssignment =
    let plan (slots:'slot list) (candidates:'window list) matches =
        slots |> List.map(fun slot ->
            let found = candidates |> List.filter(matches slot)
            match found with
            | [window] when slots |> List.filter(fun other -> matches other window) |> List.length=1 -> slot,Some window
            | _ -> slot,None)

/// Shared by models and group STAs. A claim is usable only while its native observation is current.
type WorkspaceRuntimeRegistry(observe:IntPtr -> WorkspaceWindowInstance option) =
    let gate = obj()
    let claims = Dictionary<WorkspaceSlotRef,WorkspaceMembership>()
    let profiles = Dictionary<WorkspaceSlotRef,WorkspaceProfileWitness>()
    let remove slot =
        profiles.Remove slot |> ignore
        claims.Remove slot
    let groups = Dictionary<int,WorkspaceId * GroupId>()
    let mutable definitions = Set.empty<WorkspaceSlotRef * GroupId>
    let prune() =
        for KeyValue(slot,claim) in claims |> Seq.toArray do
            // A failed observation is not proof of closure or of a different window.
            let changed = try observe claim.window.hwnd<>Some claim.window with _ -> false
            if not(definitions.Contains(slot,claim.group)) || changed then remove slot |> ignore
    member _.Synchronize(slots:(WorkspaceSlotRef * GroupId) list) = lock gate (fun () ->
        let invalid = slots |> List.exists(fun (slot,GroupId group) ->
            let (WorkspaceId workspace),(SlotId id) = slot.workspace,slot.slot
            workspace=Guid.Empty || id=Guid.Empty || group=Guid.Empty)
        let conflictingGroups = slots |> List.groupBy snd |> List.exists(fun (_,members) -> members |> List.map(fun (slot,_) -> slot.workspace) |> List.distinct |> List.length>1)
        if invalid || conflictingGroups || (slots |> List.map(fun (slot,_) -> slot.slot) |> List.distinct).Length<>slots.Length then invalidArg "slots" "Invalid or duplicate workspace identity"
        definitions <- Set.ofList slots
        prune()
        for KeyValue(token,owner) in groups |> Seq.toArray do
            if not(slots |> List.exists(fun (slot,group) -> (slot.workspace,group)=owner)) then groups.Remove token |> ignore)
    member _.Owner(hwnd) = lock gate (fun () -> prune(); claims.Values |> Seq.tryFind(fun claim -> claim.window.hwnd=hwnd))
    member _.Owners = lock gate (fun () ->
        prune()
        claims.Values |> Seq.map(fun claim -> claim.window.hwnd,claim) |> Seq.toList)
    member internal _.RememberProfile(claim,profile) = lock gate (fun () ->
        if claims.TryGetValue claim.slot=(true,claim) && observe claim.window.hwnd=Some claim.window then
            profiles.[claim.slot] <- profile)
    member internal _.Profile(claim) = lock gate (fun () ->
        match claims.TryGetValue claim.slot,profiles.TryGetValue claim.slot with
        | (true,current),(true,profile) when current=claim && observe claim.window.hwnd=Some claim.window -> Some profile
        | _ -> None)
    member _.Snapshot(workspace) = lock gate (fun () -> prune(); claims.Values |> Seq.filter(fun claim -> claim.slot.workspace=workspace) |> Seq.toList)
    member _.Claim(slot,group,window) = lock gate (fun () ->
        prune()
        if window.hwnd=IntPtr.Zero || window.pid<=0 || window.processStarted<=0L || window.generation<=0L ||
           not(definitions.Contains(slot,group)) || observe window.hwnd<>Some window then false
        else
            match claims.TryGetValue slot with
            | true,existing -> existing.group=group && existing.window=window
            | _ when claims.Values |> Seq.exists(fun claim -> claim.window.hwnd=window.hwnd) -> false
            | _ -> claims.[slot] <- {slot=slot;group=group;window=window}; true)
    member _.Reserve(token,workspace,group) = lock gate (fun () ->
        if not(definitions |> Set.exists(fun (slot,g) -> slot.workspace=workspace && g=group)) then invalidOp "Unknown workspace group"
        match groups.TryGetValue token with
        | true,other when other<>(workspace,group) -> invalidOp "Group already belongs to another workspace"
        | _ -> groups.[token] <- (workspace,group))
    member _.CanJoin(token,hwnd,members:IntPtr list) = lock gate (fun () ->
        prune()
        let owner hwnd = claims.Values |> Seq.tryFind(fun claim -> claim.window.hwnd=hwnd) |> Option.map(fun claim -> claim.slot.workspace,claim.group)
        let verified hwnd =
            match claims.Values |> Seq.tryFind(fun claim -> claim.window.hwnd=hwnd) with
            | Some claim -> try observe hwnd=Some claim.window with _ -> false
            | _ -> true
        let target = match groups.TryGetValue token with true,value -> Some value | _ -> members |> List.tryPick owner
        if not(verified hwnd) || not(members |> List.forall verified) then false else
        match owner hwnd,target with
        | None,None -> members |> List.forall(fun memberHwnd -> (owner memberHwnd).IsNone)
        | Some incoming,Some destination -> incoming=destination && members |> List.forall(fun memberHwnd -> owner memberHwnd=Some destination)
        | _ -> false)
    member _.Release(expected:WorkspaceMembership) = lock gate (fun () ->
        match claims.TryGetValue expected.slot with
        | true,current when current=expected -> remove expected.slot
        | _ -> false)
    member _.Known(slot,group) = lock gate (fun () -> definitions.Contains(slot,group))
    member _.All = lock gate (fun () -> claims.Values |> Seq.toList)

/// Fixed-size values on the HWND survive WindowTabs, but disappear with the window.
/// No HWND is saved in the catalog and no process-owned pointer is stored cross-process.
module WorkspaceWindowStamp =
    let private gate = obj()
    let private prefix = "WindowTabs.WorkspaceMembership.v1."
    let private marker = prefix+"commit"
    let present hwnd = WinUserApi.GetProp(hwnd,marker)<>IntPtr.Zero
    let private guid (parts:int array) offset =
        let bytes = parts.[offset..offset+3] |> Array.collect BitConverter.GetBytes
        Guid(bytes)
    let read hwnd = lock gate (fun () ->
        let version = WinUserApi.GetProp(hwnd,marker).ToInt32()
        if version=0 then None
        elif version<>1 then invalidOp "Unsupported window membership stamp"
        else
            let values = Array.init 15 (fun index -> WinUserApi.GetProp(hwnd,prefix+string index).ToInt32())
            let workspace,group,slot = guid values 0,guid values 4,guid values 8
            let started = BitConverter.ToInt64(Array.append (BitConverter.GetBytes values.[13]) (BitConverter.GetBytes values.[14]),0)
            if workspace=Guid.Empty || group=Guid.Empty || slot=Guid.Empty || values.[12]<=0 || started<=0L then invalidOp "Invalid window membership stamp"
            Some {slot={workspace=WorkspaceId workspace;slot=SlotId slot};group=GroupId group
                  window={hwnd=hwnd;pid=values.[12];processStarted=started;generation=0L}})
    let write (membership:WorkspaceMembership) = lock gate (fun () ->
        let (WorkspaceId workspace),(GroupId group),(SlotId slot) = membership.slot.workspace,membership.group,membership.slot.slot
        let parts (value:Guid) = let bytes=value.ToByteArray() in Array.init 4 (fun index -> BitConverter.ToInt32(bytes,index*4))
        let started = BitConverter.GetBytes membership.window.processStarted
        let values = Array.concat [parts workspace;parts group;parts slot;[|membership.window.pid;BitConverter.ToInt32(started,0);BitConverter.ToInt32(started,4)|]]
        WinUserApi.RemoveProp(membership.window.hwnd,marker) |> ignore
        let stored = values |> Array.mapi(fun index value -> WinUserApi.SetProp(membership.window.hwnd,prefix+string index,IntPtr value)) |> Array.forall id
        stored && WinUserApi.SetProp(membership.window.hwnd,marker,IntPtr 1))
    let clear hwnd = lock gate (fun () ->
        WinUserApi.RemoveProp(hwnd,marker) |> ignore
        for index in 0..14 do WinUserApi.RemoveProp(hwnd,prefix+string index) |> ignore)

/// No PID-wide close and no relaunch until every exact observation has disappeared.
type WorkspaceCloseCheckpoint(claims:WorkspaceMembership list, current:IntPtr -> WorkspaceWindowInstance option,
                              requestClose:IntPtr -> unit, deadline:DateTime) =
    let mutable started = false
    let mutable finished = false
    let mutable detail = "not-polled"
    member _.Detail = detail
    member _.Begin() =
        if started then invalidOp "Close checkpoint already started"
        if claims |> List.exists(fun claim -> current claim.window.hwnd<>Some claim.window) then invalidOp "Workspace changed before close"
        started <- true
        for claim in claims do
            if current claim.window.hwnd=Some claim.window then requestClose claim.window.hwnd
    member _.Poll(now:DateTime) =
        if not started || finished then invalidOp "Inactive close checkpoint"
        let state claim =
            match current claim.window.hwnd with
            | None -> 0 // The requested window is gone.
            | Some value when value=claim.window -> 1 // The requested window is still live.
            | Some value when value.pid<>claim.window.pid || value.processStarted<>claim.window.processStarted ->
                0 // Windows reused the numeric HWND; never touch the replacement.
            | Some _ -> 2 // Same process, changed window identity: wait, then fail closed.
        let states = claims |> List.map state
        detail <- sprintf "closed=%d live=%d ambiguous=%d" (states |> List.filter((=) 0) |> List.length)
                      (states |> List.filter((=) 1) |> List.length) (states |> List.filter((=) 2) |> List.length)
        if states |> List.forall((=) 0) then
            finished <- true; Some true
        elif now>=deadline then finished <- true; Some false
        else None

module WorkspaceRuntime =
    let private propertyName = "WindowTabs.WorkspaceObservation."+Guid.NewGuid().ToString("N")
    let private stampGate = obj()
    let mutable private serial = 0
    let mutable private quarantined = Set.empty<IntPtr>
    let private observeCore hwnd =
        try
            if not(WinUserApi.IsWindow hwnd) then None else
            let pid = Win32Helper.GetWindowProcessId hwnd
            if pid<=0 then None else
                use appProcess = Diagnostics.Process.GetProcessById pid
                let generation = WinUserApi.GetProp(hwnd,propertyName).ToInt64()
                Some {hwnd=hwnd;pid=pid;processStarted=appProcess.StartTime.ToUniversalTime().Ticks;generation=generation}
        with error ->
            if not(WinUserApi.IsWindow hwnd) then None
            else raise(InvalidOperationException("Cannot verify the live workspace window",error))
    let observe hwnd =
        if (Threading.Volatile.Read(&quarantined)).Contains hwnd then invalidOp "Ambiguous or stale persisted window membership"
        observeCore hwnd
    /// A handle that vanished before preflight is not a candidate. A live but unreadable
    /// handle still raises, so profile isolation cannot silently bypass unknown windows.
    let currentCandidates observe handles =
        handles |> List.choose(fun hwnd -> observe hwnd |> Option.map(fun value -> hwnd,value))
    let registry = WorkspaceRuntimeRegistry(observe)
    let private operations = HashSet<WorkspaceId>()
    let beginOperation workspace = lock operations (fun () -> operations.Add workspace)
    let operationActive workspace = lock operations (fun () -> operations.Contains workspace)
    let endOperation workspace = lock operations (fun () -> operations.Remove workspace |> ignore)
    let stamp hwnd = lock stampGate (fun () ->
        match observe hwnd with
        | Some window when window.generation>0L -> Some window
        | Some _ ->
            let generation = Threading.Interlocked.Increment(&serial)
            if WinUserApi.SetProp(hwnd,propertyName,IntPtr generation) then observe hwnd else None
        | _ -> None)

    let unresolved hwnd =
        (Threading.Volatile.Read(&quarantined)).Contains hwnd || (WorkspaceWindowStamp.present hwnd && (registry.Owner hwnd).IsNone)
    let canJoin(token,hwnd,members:IntPtr list) =
        not(unresolved hwnd) && not(members |> List.exists unresolved) && registry.CanJoin(token,hwnd,members)
    let claim(slot,group,window) = lock stampGate (fun () ->
        if unresolved window.hwnd then false
        else
            let prior = registry.Owner window.hwnd
            if not(registry.Claim(slot,group,window)) then false
            elif WorkspaceWindowStamp.write {slot=slot;group=group;window=window} then true
            else
                if prior.IsNone then registry.Release {slot=slot;group=group;window=window} |> ignore
                false)

    /// The inventory is authoritative for this pass. Duplicates are quarantined together,
    /// never resolved by enumeration order. Failed observations remain protected.
    let recoverAll (hwnds:IntPtr list) = lock stampGate (fun () ->
        let rejected = Collections.Generic.HashSet<IntPtr>()
        let entries = hwnds |> List.distinct |> List.choose(fun hwnd ->
            try WorkspaceWindowStamp.read hwnd
            with _ -> rejected.Add hwnd |> ignore; None)
        let duplicates = entries |> List.groupBy(fun entry -> entry.slot.slot) |> List.filter(fun (_,entries) -> entries.Length>1)
        for _,entries in duplicates do for entry in entries do rejected.Add entry.window.hwnd |> ignore
        for entry in entries do
            try
                let current = observeCore entry.window.hwnd
                if not(registry.Known(entry.slot,entry.group)) || not(current |> Option.exists(fun value -> value.pid=entry.window.pid && value.processStarted=entry.window.processStarted)) then
                    rejected.Add entry.window.hwnd |> ignore
            with _ -> rejected.Add entry.window.hwnd |> ignore
        Threading.Volatile.Write(&quarantined,Set.ofSeq rejected)
        for entry in entries do
            if not(rejected.Contains entry.window.hwnd) then
                match stamp entry.window.hwnd with
                | Some window when registry.Claim(entry.slot,entry.group,window) -> ()
                | _ -> rejected.Add entry.window.hwnd |> ignore
        Threading.Volatile.Write(&quarantined,Set.ofSeq rejected))

    let synchronize definitions inventory =
        let previous = registry.All
        registry.Synchronize definitions
        for entry in previous do
            if not(registry.Known(entry.slot,entry.group)) then
                try
                    if observeCore entry.window.hwnd=Some entry.window then WorkspaceWindowStamp.clear entry.window.hwnd
                with _ -> ()
        recoverAll inventory
