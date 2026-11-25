#r "System.Drawing"
#r "System.Windows.Forms"
#r "Debug/Win32.dll"
#r "Debug/WindowTabs.exe"
open System
open System.Drawing
open System.Runtime.InteropServices
open System.Windows.Forms
open Bemo

module NativeProbe =
    [<DllImport("user32.dll",EntryPoint="GetWindowPlacement",SetLastError=true)>]
    extern bool placement(IntPtr hwnd, WINDOWPLACEMENT& value)
    [<DllImport("user32.dll",EntryPoint="MoveWindow",SetLastError=true)>]
    extern bool move(IntPtr hwnd,int x,int y,int width,int height,bool repaint)

type PlacementRead = { ok:bool; error:int; inputLength:int; value:WINDOWPLACEMENT }
let readPlacement initialized hwnd =
    let mutable value = if initialized then WINDOWPLACEMENT.NewWindowPlacement() else Unchecked.defaultof<WINDOWPLACEMENT>
    let length = value.length
    let ok = NativeProbe.placement(hwnd,&value)
    let error = if ok then 0 else Marshal.GetLastWin32Error()
    {ok=ok;error=error;inputLength=length;value=value}

type AnchorSnapshot = { bounds:Rect; zoomed:bool; iconic:bool; visible:bool; needs:bool; read:PlacementRead }
let mutable assertions = 0
let failures = ResizeArray<string>()
let check condition message =
    assertions <- assertions+1
    if not condition then failures.Add message

let capture label (window:Window) =
    let read = readPlacement true window.hwnd
    let zero = readPlacement false window.hwnd
    let wrapper = window.placement
    let screen = Screen.FromHandle(window.hwnd)
    let bounds = window.bounds
    let zoomed,iconic,visible = window.isMaximized,window.isMinimized,window.isVisible
    let needs = window.needsMinimizeAnchor
    printfn "ANCHOR %s hwnd=%d owner=%d monitor=%s screen=%A work=%A dpi=%d styleEx=%d bounds=%A visible=%b zoomed=%b iconic=%b needs=%b" label
        (window.hwnd.ToInt64()) (window.parent.hwnd.ToInt64()) screen.DeviceName screen.Bounds screen.WorkingArea (Dpi.forWindow window.hwnd)
        (window.styleEx.ToInt64()) bounds visible zoomed iconic needs
    for name,result in ["initialized",read;"zero-input-control",zero] do
        let wp = result.value
        printfn "PLACEMENT %s %s ok=%b errorOnFailure=%d lengthIn=%d lengthOut=%d flags=%d showCmd=%d normal=%A min=%A max=%A" label name
            result.ok result.error result.inputLength wp.length wp.flags wp.showCmd wp.rcNormalPosition wp.ptMinPosition wp.ptMaxPosition
    printfn "WRAPPER %s showCmd=%d flags=%d normal=%A min=%A max=%A" label wrapper.showCmd wrapper.flags wrapper.rcNormalPosition wrapper.ptMinPosition wrapper.ptMaxPosition
    check read.ok (label+": initialized GetWindowPlacement failed")
    if read.ok then
        check (wrapper.showCmd=read.value.showCmd && wrapper.rcNormalPosition=read.value.rcNormalPosition.Rect &&
               wrapper.ptMinPosition=read.value.ptMinPosition.Pt && wrapper.ptMaxPosition=read.value.ptMaxPosition.Pt && wrapper.flags=read.value.flags)
              (label+": production getter disagrees with initialized native read")
    // The out-of-contract zero-length control is diagnostic: Windows may tolerate it.
    {bounds=bounds;zoomed=zoomed;iconic=iconic;visible=visible;needs=needs;read=read}

type ProbeForm(frame:Rectangle) =
    inherit Form(ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Bounds=frame)
    override _.ShowWithoutActivation = true

let afterTurn (form:Form) window label =
    let mutable observed = None
    form.BeginInvoke(Action(fun () -> observed <- Some(capture label window))) |> ignore
    Application.DoEvents()
    check observed.IsSome (label+": posted observation did not execute")
    observed

let verifyPreparation label (form:Form) (window:Window) expectedMonitor expectedFrame expectMaximized expectActive =
    let before = capture (label+"/before-prepare") window
    let expectedCommand = if expectMaximized then ShowWindowCommands.SW_SHOWMAXIMIZED else ShowWindowCommands.SW_SHOWNORMAL
    let preconditions =
        ["native placement read",before.read.ok
         "visible",before.visible
         "not minimized",not before.iconic
         "maximized state",before.zoomed=expectMaximized
         "native show command",before.read.value.showCmd=expectedCommand
         "target monitor",Screen.FromHandle(window.hwnd).DeviceName=expectedMonitor
         "requested frame",expectedFrame |> Option.forall((=) before.bounds)
         "expected active branch",before.needs=expectActive]
    for name,condition in preconditions do check condition (label+": SETUP failed before prepare: "+name)
    let prepared = preconditions |> List.forall snd
    if prepared then
        printfn "PREPARE %s branchExpected=%b" label expectActive
        window.prepareMinimizeAnchor(fun () -> true)
        let after = capture (label+"/after-prepare") window
        let later = afterTurn form window (label+"/posted-observation")
        for phase,state in ("immediate",after)::(later |> Option.toList |> List.map(fun value -> "posted",value)) do
            check (state.bounds=before.bounds) (label+"/"+phase+": prepare changed the observed input frame")
            check (expectedFrame |> Option.forall((=) state.bounds)) (label+"/"+phase+": requested frame was not preserved")
            check (state.visible=before.visible && state.zoomed=before.zoomed && state.iconic=before.iconic) (label+"/"+phase+": prepare changed native show state")
            check (not state.needs) (label+"/"+phase+": minimize destination was not prepared")
    else printfn "PREPARE %s NOT CALLED: failed precondition, not a prepare failure" label

let main() =
    let pid = Diagnostics.Process.GetCurrentProcess().Id
    let screens = Screen.AllScreens
    check (screens.Length>0) "No monitor available for the synthetic fixture"
    printfn "MONITORS count=%d; every HWND below is owned by test process %d" screens.Length pid
    for index,screen in screens |> Array.indexed do
        let frame = Rectangle(screen.WorkingArea.Left+100,screen.WorkingArea.Top+100,640,480)
        for scenario in ["fresh-normal";"show-max-show";"maximized";"no-owner-control"] do
            let label = sprintf "%s/screen-%d" scenario index
            use owner = new Form(ShowInTaskbar=false)
            use form = new ProbeForm(frame)
            let window = OS().windowFromHwnd(form.Handle)
            check (Win32Helper.GetWindowProcessId(form.Handle)=pid && Win32Helper.GetWindowProcessId(owner.Handle)=pid) (label+": fixture is not owned by this process")
            window.setOwner(OS().windowFromHwnd(owner.Handle))
            capture (label+"/hidden") window |> ignore
            form.Show()
            if scenario="show-max-show" then
                // Same show-state sequence immediately preceding the original failing block.
                for command in [ShowWindowCommands.SW_SHOWNOACTIVATE;ShowWindowCommands.SW_SHOWMAXIMIZED;ShowWindowCommands.SW_SHOWNOACTIVATE] do
                    window.showWindow(command)
                    capture (label+"/show-"+string command) window |> ignore
            capture (label+"/before-move") window |> ignore
            if scenario="no-owner-control" then
                window.setOwner(OS().windowFromHwnd(IntPtr.Zero))
                check (window.parent.hwnd=IntPtr.Zero) (label+": no-owner control still has a native owner")
                capture (label+"/after-detach-before-move") window |> ignore
            let moved = NativeProbe.move(form.Handle,frame.X,frame.Y,frame.Width,frame.Height,true)
            let moveError = if moved then 0 else Marshal.GetLastWin32Error()
            printfn "MOVE %s ok=%b errorOnFailure=%d requested=%A" label moved moveError frame
            check moved (label+": setup MoveWindow failed")
            capture (label+"/after-move") window |> ignore
            if scenario="maximized" then window.showWindow(ShowWindowCommands.SW_SHOWMAXIMIZED)
            let normalFrame = if scenario="maximized" then None else Some(frame.Rect)
            verifyPreparation label form window screen.DeviceName normalFrame (scenario="maximized") (scenario<>"no-owner-control")
    if failures.Count>0 then failwith (String.concat "\n" failures)
    printfn "PASS: %d minimize-anchor assertions; exact setup and preservation checked without retries or geometry tolerances." assertions

TestInit.run main
