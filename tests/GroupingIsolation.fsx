#r "System.Drawing"
#r "System.Windows.Forms"
#r "Debug/Win32.dll"
#r "Debug/WindowTabs.exe"
open System
open Bemo

// PR-00 characterizes a89c2b9, including the current isolation gaps. Passing these checks
// does not mean named workspaces are isolated. Future ownership/protection changes must
// deliberately replace the gap assertions. All handles and paths below are synthetic;
// only pure grouping/matching helpers are called, never discovery or native restore.
type FixtureGroup = { name:string; manual:bool; windows:List2<IntPtr> }

let mutable assertions = 0
let check condition message =
    assertions <- assertions+1
    if not condition then failwith message

let codex1,codex2,codex3,codex4,automaticCodex = IntPtr(101),IntPtr(102),IntPtr(103),IntPtr(104),IntPtr(105)
let code,terminal,notepad,chrome = IntPtr(201),IntPtr(202),IntPtr(203),IntPtr(204)
let codexPath = @"C:\PR00\Codex.exe"
let commonTitle = "Identical Codex title"
let desktop = Guid("11111111-1111-1111-1111-111111111111")
let otherDesktop = Guid("22222222-2222-2222-2222-222222222222")
let paths =
    [codex1,codexPath;codex2,codexPath;codex3,codexPath;codex4,codexPath;automaticCodex,codexPath
     code,@"C:\PR00\Code.exe";terminal,@"C:\PR00\WindowsTerminal.exe"
     notepad,@"C:\PR00\notepad++.exe";chrome,@"C:\PR00\chrome.exe"] |> Map.ofList
let pathOf hwnd = paths.[hwnd]
let workspaceA = {name="W-A";manual=true;windows=List2([codex1;code])}
let workspaceB = {name="W-B";manual=true;windows=List2([codex2;terminal])}
let workspaceC = {name="W-C";manual=true;windows=List2([codex3;notepad;chrome])}
let permutations =
    [[workspaceA;workspaceB;workspaceC];[workspaceA;workspaceC;workspaceB]
     [workspaceB;workspaceA;workspaceC];[workspaceB;workspaceC;workspaceA]
     [workspaceC;workspaceA;workspaceB];[workspaceC;workspaceB;workspaceA]]

let pick desktopOf groups =
    AutoGroup.pick (fun group -> group.windows) (fun group -> group.manual) pathOf desktopOf (List2(groups)) codex4
    |> Option.map(fun group -> group.name)

let groupingPriority() =
    let automatic = {name="Automatic Codex";manual=false;windows=List2([automaticCodex])}
    for groups in permutations do
        check (pick (fun _ -> Some desktop) (groups@[automatic])=Some automatic.name)
              "An automatic app group lost priority to a manual workspace listed before it"
        check (pick (fun _ -> Some desktop) (automatic::groups)=Some automatic.name)
              "Automatic grouping depended on the automatic group's list position"
        // CURRENT GAP: manual does not mean protected. The caller supplies z-order sorting;
        // without an automatic group, the first compatible manual workspace accepts Codex4.
        check (pick (fun _ -> Some desktop) groups=Some groups.Head.name)
              "Current manual fallback no longer picks the first compatible workspace; review the isolation contract"
    let separate hwnd = if hwnd=codex4 then Some otherDesktop else Some desktop
    check (pick separate [workspaceA;workspaceB;workspaceC]=None)
          "Automatic grouping crossed a known virtual desktop boundary"
    let unresolved hwnd = if hwnd=codex4 then None else Some desktop
    check (pick unresolved [workspaceA;workspaceB;workspaceC]=None)
          "An unknown new-window desktop became a wildcard"
    check (pick (fun _ -> None) [workspaceA;workspaceB;workspaceC]=None)
          "Two unknown desktops were assumed to be equal"
    let automaticElsewhere hwnd = if hwnd=automaticCodex then Some otherDesktop else Some desktop
    check (pick automaticElsewhere [automatic;workspaceA]=Some workspaceA.name)
          "An incompatible automatic group prevented the current manual fallback"
    check (workspaceA.windows.list=[codex1;code] && workspaceB.windows.list=[codex2;terminal]
           && workspaceC.windows.list=[codex3;notepad;chrome])
          "Pure group selection changed the fixture memberships"

let groupingRules() =
    let broad : AppGroupingRule =
        {id="all";enabled=true;processPath=codexPath;title="";matchType= -1;field=AppOnly
         groupId="General";groupName="General"}
    let conditioned target =
        {broad with id=target;field=WindowTitle;title="project";matchType=3;groupId=target;groupName=target}
    let ruleA,ruleC = conditioned "W-A",conditioned "W-C"
    let window : RuleWindow =
        {path=codexPath;title="Project - ambiguous title";className="SyntheticClass"
         commandLine=(fun () -> failwith "A title/app rule queried the process command line")}
    check (AppGroupingRules.resolve [broad;ruleC] window=GroupingTarget "W-C")
          "A broad app rule took priority over a matching title condition"
    check (AppGroupingRules.resolve [ruleC;broad] window=GroupingTarget "W-C")
          "Condition priority depended on the broad rule's list position"
    // CURRENT GAP: two matching conditions have no ambiguity result or workspace ownership input.
    check (AppGroupingRules.resolve [ruleA;ruleC;broad] window=GroupingTarget "W-A")
          "Overlapping conditions no longer use first-match priority; review the contract"
    check (AppGroupingRules.resolve [ruleC;ruleA;broad] window=GroupingTarget "W-C")
          "Reordering overlapping conditions no longer changes the selected target"
    check (AppGroupingRules.resolve [{ruleA with enabled=false};ruleC;broad] window=GroupingTarget "W-C")
          "A disabled condition claimed a window"
    check (AppGroupingRules.resolve [ruleC;broad] {window with title="No matching condition"}=GroupingTarget "General")
          "An unmatched condition prevented the broad app fallback"
    check (AppGroupingRules.resolve [ruleC] {window with title="No matching condition"}=NoGroupingRule)
          "An unmatched sole condition claimed a window"
    let target title = {window with title=title}
    let tokens=AppGroupingRules.workspaceGroupTokens [ruleC;broad] "W-C"
                    [11,[target "Project one";target "Project two"]
                     12,[target "Project three";target "Unrelated"]
                     13,[target "Unrelated"]
                     14,[]]
    check (tokens=[11]) "Workspace conversion captured an empty, mixed or unrelated live group"

let savedWindow title path =
    let window = WorkspaceWindow()
    window.name <- "Synthetic slot"
    window.title <- title
    window.processPath <- path
    window.matchType <- WorkspaceWindowTitleMatchType.ExactMatch
    window.zorder <- 0
    window

let resolve (windows:(IntPtr * string * string) list) (groups:(string * WorkspaceWindow list) list) =
    // Supplying the inventory avoids WindowResolver's default native discovery path.
    let resolver = WindowResolver(List2(windows))
    let saved = groups |> List.map(fun (name,slots) -> name,List2<Dynamic>(slots |> List.map(fun slot -> slot :> Dynamic)))
    let mutable missing = 0
    let matched = WorkspaceRestore.resolve resolver (List2(saved)) (fun _ -> missing <- missing+1) raise
    matched.list |> List.map(fun (name,slots) -> name,slots.list |> List.map snd),missing

let handles name matched = matched |> List.find(fun (group,_) -> group=name) |> snd

let workspaceAssignment() =
    let slotC = savedWindow commonTitle codexPath
    let slotA = savedWindow commonTitle codexPath
    let live = [codex1,commonTitle,codexPath;codex2,commonTitle,codexPath;codex3,commonTitle,codexPath]
    // CURRENT GAP: a named C restore can select A's identical window. Order, not ownership,
    // decides; these checks stop at resolution and never detach or reposition any HWND.
    let first,missing = resolve live ["W-C",[slotC]]
    check (missing=0 && handles "W-C" first=[codex1])
          "Duplicate-title matching no longer selects the first candidate; review ambiguity handling"
    let reversed,_ = resolve (List.rev live) ["W-C",[slotC]]
    check (handles "W-C" reversed=[codex3])
          "Reversing indistinguishable candidates no longer changes the selected window"
    let consumed,_ = resolve live ["W-C",[slotC];"W-A",[slotA]]
    check (handles "W-C" consumed=[codex1] && handles "W-A" consumed=[codex2])
          "One resolver reused a window across two saved groups"
    let exhausted,left = resolve [codex1,commonTitle,codexPath] ["W-C",[slotC];"W-A",[slotA]]
    check (handles "W-C" exhausted=[codex1] && handles "W-A" exhausted=[] && left=1)
          "A single live window filled two slots or lost the missing-slot result"
    let independentA,_ = resolve live ["W-A",[slotA]]
    let independentC,_ = resolve live ["W-C",[slotC]]
    check (handles "W-A" independentA=handles "W-C" independentC)
          "Separate resolver calls unexpectedly shared assignment ownership"
    // Scoped-input controls describe the boundary a future planner must enforce. Production
    // does not apply this C-only filter; this is not an end-to-end isolation assertion.
    let scoped,_ = resolve (live |> List.filter(fun (hwnd,_,_) -> hwnd=codex3)) ["W-C",[slotC]]
    check (handles "W-C" scoped=[codex3]) "C-only inventory did not resolve C's live window"
    let absent,absentCount = resolve [] ["W-C",[slotC]]
    check (handles "W-C" absent=[] && absentCount=1)
          "An empty scoped inventory did not leave C's slot missing"
    let changed = savedWindow "Missing C project" codexPath
    let unrelated = [codex1,"A project",codexPath;codex2,"B project",codexPath]
    let fallback,_ = resolve unrelated ["W-C",[changed]]
    check (handles "W-C" fallback=[codex1])
          "The current app-only fallback no longer selects an unrelated same-app window"
    let otherPath = @"C:\PR00\Other.exe"
    let titleOnly,_ = resolve [code,commonTitle,otherPath] ["W-C",[slotC]]
    check (handles "W-C" titleOnly=[code])
          "The legacy title-only pass no longer accepts another executable; review compatibility"
    // A running EXE suppresses the initial missing-app launch even when C needs another window.
    check (WorkspaceRestore.launchable [codexPath] (fun _ -> true) [codexPath]=[])
          "The current missing-app launch gate no longer suppresses an already-open executable"
    check (WorkspaceRestore.launchable [] (fun _ -> true) [codexPath]=[codexPath])
          "A closed, available synthetic application was not offered for launch"

let main() =
    groupingPriority()
    groupingRules()
    workspaceAssignment()
    printfn "PASS: %d pure characterization assertions; no live windows inspected or changed." assertions
    printfn "LEGACY BEHAVIOR CHARACTERIZED: manual fallback, overlapping rules, unscoped/ambiguous assignment and EXE-level launch suppression."
    printfn "This suite characterizes legacy algorithms. Named runtime isolation, causal launch and restart are tested separately by WorkspaceRuntime."

TestInit.run main
