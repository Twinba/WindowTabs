namespace Bemo
open System
open System.Drawing
open System.IO
open System.Windows.Forms

type IncompleteWorkspaceChoice = CompleteWorkspace | DeleteWorkspace | KeepWorkspace

/// User selections carry observations, not inferred caption identities.
module WorkspaceDialogs =
    let incomplete (owner:IWin32Window option) name count =
        use form = new Form(Text=tr Strings.Workspaces.incompleteTitle,Font=SettingsUi.bodyFont(),
                            StartPosition=FormStartPosition.CenterScreen,MinimizeBox=false,MaximizeBox=false,
                            ShowInTaskbar=false,ShowIcon=false,FormBorderStyle=FormBorderStyle.FixedDialog,
                            AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink)
        let table = new TableLayoutPanel(AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,ColumnCount=1,
                                         Padding=Padding(Dpi.scale 22),MaximumSize=Size(Dpi.scale 620,0))
        let message = new Label(Text=tr (Strings.Workspaces.incompleteMessage name count),AutoSize=true,UseMnemonic=false,
                                MaximumSize=Size(Dpi.scale 560,0),Margin=Padding(0,0,0,Dpi.scale 18))
        let buttons = new FlowLayoutPanel(AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
                                          FlowDirection=FlowDirection.RightToLeft,WrapContents=false,Anchor=AnchorStyles.Right)
        let complete = SettingsUi.button(tr Strings.Workspaces.completeWorkspace)
        let delete = SettingsUi.button(tr Strings.Workspaces.deleteIncomplete)
        let later = SettingsUi.button(tr Strings.Workspaces.keepForLater)
        complete.Kind <- SettingsButtonKind.Primary
        let mutable result=KeepWorkspace
        complete.Click.Add(fun _ -> result<-CompleteWorkspace;form.DialogResult<-DialogResult.OK)
        delete.Click.Add(fun _ -> result<-DeleteWorkspace;form.DialogResult<-DialogResult.OK)
        later.Click.Add(fun _ -> form.DialogResult<-DialogResult.Cancel)
        for button in [later;delete;complete] do buttons.Controls.Add button
        table.Controls.Add message
        table.Controls.Add buttons
        form.Controls.Add table
        form.AcceptButton <- complete
        form.CancelButton <- later
        ThemeBinding.watch form (fun () -> SettingsUi.apply form)
        match owner with Some value -> form.ShowDialog(value) |> ignore | None -> form.ShowDialog() |> ignore
        result

    let pick (owner:IWin32Window) title (items:(string * 'a) list) preview name =
        use form = new Form(Text=title,Font=SettingsUi.bodyFont(),StartPosition=FormStartPosition.CenterParent,
                            MinimizeBox=false,MaximizeBox=false,ShowInTaskbar=false,ShowIcon=false)
        form.ClientSize <- Size(Dpi.scale 640,Dpi.scale 430)
        let list = new CheckedListBox(Dock=DockStyle.Fill,CheckOnClick=true,IntegralHeight=false)
        for caption,_ in items do list.Items.Add caption |> ignore
        let input = new TextBox(Dock=DockStyle.Top)
        let heading = new Label(Text=tr Strings.Common.name,Dock=DockStyle.Top,AutoSize=true)
        input.Text <- defaultArg name ""
        input.Visible <- name.IsSome
        heading.Visible <- name.IsSome
        let buttons = new FlowLayoutPanel(Dock=DockStyle.Bottom,AutoSize=true)
        let save = SettingsUi.button (tr Strings.Common.save)
        let cancel = SettingsUi.button (tr Strings.Common.cancel)
        let show = SettingsUi.button (tr Strings.Workspaces.previewWindow)
        let mutable result = None
        save.Enabled <- name.IsSome || not items.IsEmpty
        save.Click.Add(fun _ ->
            let chosen = list.CheckedIndices |> Seq.cast<int> |> Seq.map(fun index -> snd items.[index]) |> Seq.toList
            if (not chosen.IsEmpty || name.IsSome) && (name.IsNone || not(String.IsNullOrWhiteSpace input.Text)) then
                result <- Some(input.Text.Trim(),chosen)
                form.DialogResult <- DialogResult.OK)
        show.Click.Add(fun _ -> if list.SelectedIndex>=0 then preview (snd items.[list.SelectedIndex]))
        show.Visible <- name.IsNone
        cancel.DialogResult <- DialogResult.Cancel
        for control in [save;show;cancel] do buttons.Controls.Add control
        form.Controls.Add list
        form.Controls.Add input
        form.Controls.Add heading
        form.Controls.Add buttons
        form.CancelButton <- cancel
        ThemeBinding.watch form (fun () -> SettingsUi.apply form)
        form.ShowDialog(owner) |> ignore
        result

    let configure (owner:IWin32Window) (slot:WorkspaceWindow) saveTarget =
        use form = new Form(Text=tr Strings.Workspaces.configureTarget,Font=SettingsUi.bodyFont(),
                            StartPosition=FormStartPosition.CenterParent,MinimizeBox=false,MaximizeBox=false,
                            ShowInTaskbar=false,ShowIcon=false)
        form.ClientSize <- Size(Dpi.scale 720,Dpi.scale 450)
        let table = new TableLayoutPanel(Dock=DockStyle.Fill,ColumnCount=2,RowCount=8,Padding=Padding(Dpi.scale 16))
        table.ColumnStyles.Add(ColumnStyle(SizeType.Percent,35.0f)) |> ignore
        table.ColumnStyles.Add(ColumnStyle(SizeType.Percent,65.0f)) |> ignore
        let kinds = new ComboBox(DropDownStyle=ComboBoxStyle.DropDownList,Dock=DockStyle.Fill)
        // Brand/format names, independent of the interface language.
        kinds.Items.AddRange([|"VS Code";"Chrome";"ChatGPT (Chrome)";"Notepad++";tr Strings.Workspaces.notepadSession;"Windows Terminal";"Codex CLI (Windows Terminal)";"Codex desktop thread";tr Strings.Workspaces.windowsShortcut|] |> Array.map box)
        let fields = Array.init 5 (fun _ -> new TextBox(Dock=DockStyle.Fill))
        let labels = [|Strings.Workspaces.executable;Strings.Workspaces.resource;Strings.Workspaces.profile;Strings.Workspaces.startFolder;Strings.Common.title|]
                     |> Array.map(fun text -> new Label(Text=tr text,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false))
        fields.[0].Text <- slot.processPath
        fields.[4].Text <- slot.title
        let initialKind,resource,profile,directory = WorkspaceTargetEditor.values slot.processPath slot.launchTarget
        fields.[1].Text <- resource
        fields.[2].Text <- profile
        fields.[3].Text <- directory
        let browseButtons = [|1;2|] |> Array.map(fun index ->
            let button=SettingsUi.button (tr Strings.Workspaces.browseFile)
            button.AutoSize<-true
            button.Click.Add(fun _ ->
                let filter=if index=1 then Strings.Workspaces.shortcutFiles else Strings.Workspaces.scriptFiles
                use dialog=new OpenFileDialog(Filter=Localization.plain filter,CheckFileExists=true)
                let current=fields.[index].Text.Trim()
                if Path.IsPathRooted current then dialog.InitialDirectory<-Path.GetDirectoryName current
                if dialog.ShowDialog(form)=DialogResult.OK then fields.[index].Text<-dialog.FileName)
            button)
        let fileHost index =
            let host=new TableLayoutPanel(Dock=DockStyle.Fill,ColumnCount=2,Margin=Padding(0))
            host.ColumnStyles.Add(ColumnStyle(SizeType.Percent,100.0f)) |> ignore
            host.ColumnStyles.Add(ColumnStyle(SizeType.AutoSize)) |> ignore
            host.Controls.Add(fields.[index],0,0)
            host.Controls.Add(browseButtons.[index-1],1,0)
            host :> Control
        table.Controls.Add(new Label(Text=tr Strings.Workspaces.application,AutoSize=true),0,0)
        table.Controls.Add(kinds,1,0)
        for index in 0..4 do
            table.RowStyles.Add(RowStyle(SizeType.Absolute,float32(Dpi.scale 45))) |> ignore
            table.Controls.Add(labels.[index],0,index+1)
            table.Controls.Add((if index=1 || index=2 then fileHost index else fields.[index] :> Control),1,index+1)
        let hint = new Label(AutoSize=true,Dock=DockStyle.Fill,UseMnemonic=false)
        table.Controls.Add(hint,0,6)
        table.SetColumnSpan(hint,2)
        let buttons = new FlowLayoutPanel(AutoSize=true,Dock=DockStyle.Fill)
        let save = SettingsUi.button (tr Strings.Common.save)
        let cancel = SettingsUi.button (tr Strings.Common.cancel)
        cancel.DialogResult <- DialogResult.Cancel
        kinds.SelectedIndexChanged.Add(fun _ ->
            let kind = kinds.SelectedIndex
            fields.[1].Enabled <- kind<>5
            fields.[2].Enabled <- kind<3 || kind=5 || kind=6 || kind=8
            fields.[3].Enabled <- kind=5 || kind=6
            browseButtons.[0].Visible <- (kind=8)
            browseButtons.[1].Visible <- (kind=8)
            labels.[2].Text <- tr (if kind=8 then Strings.Workspaces.scriptIdentity elif kind=6 then Strings.Workspaces.codexExecutable elif kind=5 then Strings.Workspaces.terminalProfile else Strings.Workspaces.profile)
            hint.Text <- if kind=7 then tr Strings.Workspaces.codexThreadHint else "")
        kinds.SelectedIndex <- initialKind
        let launchFields() = fields.[1..3] |> Array.map(fun field -> field.Text.Trim())
        let initialFields = launchFields()
        save.Click.Add(fun _ ->
            try
                let resource,profile,directory = fields.[1].Text.Trim(),fields.[2].Text.Trim(),fields.[3].Text.Trim()
                let target =
                    match slot.launchTarget with
                    | Some target when kinds.SelectedIndex=initialKind && initialFields=launchFields() -> target
                    | _ ->
                      match kinds.SelectedIndex with
                      | 0 -> WorkspaceTargets.vsCode resource profile
                      | 1 -> WorkspaceTargets.chrome resource profile
                      | 2 ->
                          let address = Uri(resource,UriKind.Absolute)
                          if address.Host<>"chatgpt.com" && address.Host<>"chat.openai.com" then invalidArg "resource" "Select a ChatGPT conversation address"
                          WorkspaceTargets.chrome resource profile
                      | 3 -> WorkspaceTargets.notepadPlusPlus resource false
                      | 4 -> WorkspaceTargets.notepadPlusPlus resource true
                      | 5 -> WorkspaceTargets.terminal directory profile
                      | 6 -> WorkspaceTargets.codexSession directory profile resource
                      | 7 -> WorkspaceTargets.codexThread resource
                      | _ -> WorkspaceTargets.shortcut resource profile
                saveTarget(fields.[0].Text.Trim(),fields.[4].Text,target)
                form.DialogResult <- DialogResult.OK
            with error -> Alert.show AlertKind.Warning (tr Strings.Workspaces.invalidSetting) error.Message)
        buttons.Controls.Add save
        buttons.Controls.Add cancel
        table.Controls.Add(buttons,0,7)
        table.SetColumnSpan(buttons,2)
        form.Controls.Add table
        form.AcceptButton <- save
        form.CancelButton <- cancel
        ThemeBinding.watch form (fun () -> SettingsUi.apply form)
        form.ShowDialog(owner) |> ignore
