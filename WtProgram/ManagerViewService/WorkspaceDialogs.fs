namespace Bemo
open System
open System.Drawing
open System.IO
open System.Windows.Forms

type IncompleteWorkspaceChoice = CompleteWorkspace | DeleteWorkspace | KeepWorkspace

type private SavedWorkspaceTreeNode = SavedGroupNode of int | SavedSlotNode of SlotId
type private SavedWorkspaceGroupDraft = { groupId:GroupId option; mutable name:string; slots:ResizeArray<SlotId> }

/// Edits the persisted workspace structure, not the live desktop. A closed slot is therefore
/// shown and movable exactly like an open one.
type WorkspaceGroupsDialog(workspace:Workspace,initial:WorkspaceGroupEdit list) as this =
    inherit Form()
    let drafts = ResizeArray<SavedWorkspaceGroupDraft>(initial |> List.map(fun (group:WorkspaceGroupEdit) ->
        {groupId=group.groupId;name=group.name;slots=ResizeArray<SlotId>(group.slots)}))
    let labels =
        workspace.groups.list |> List.collect(fun item ->
            (item :?> WorkspaceGroup).windows.list |> List.choose(fun item ->
                let slot=item :?> WorkspaceWindow
                slot.slotId |> Option.map(fun id -> id,(if String.IsNullOrWhiteSpace slot.title then slot.name else slot.title)))) |> Map.ofList
    let tree = new TreeView(Dock=DockStyle.Fill,HideSelection=false,LabelEdit=true,AllowDrop=true,ShowLines=true,ShowRootLines=true,Name="saved-workspace-groups")
    let mutable rebuilding=false
    let edits() : WorkspaceGroupEdit list = drafts |> Seq.map(fun group ->
        ({groupId=group.groupId;name=group.name;slots=List.ofSeq group.slots} : WorkspaceGroupEdit)) |> List.ofSeq
    let rebuild selected =
        rebuilding<-true
        try
            tree.BeginUpdate()
            tree.Nodes.Clear()
            for index,group in drafts |> Seq.indexed do
                let node=new TreeNode(group.name,Tag=SavedGroupNode index)
                for slot in group.slots do
                    node.Nodes.Add(new TreeNode(labels |> Map.tryFind slot |> Option.defaultValue (string slot),Tag=SavedSlotNode slot)) |> ignore
                node.Expand()
                tree.Nodes.Add node |> ignore
            let all = tree.Nodes |> Seq.cast<TreeNode> |> Seq.collect(fun group -> seq { yield group; yield! group.Nodes |> Seq.cast<TreeNode> })
            tree.SelectedNode <- selected |> Option.bind(fun tag -> all |> Seq.tryFind(fun node -> node.Tag=box tag)) |> Option.toObj
        finally
            tree.EndUpdate()
            rebuilding<-false
    let move slot destination index =
        let source = drafts |> Seq.tryFindIndex(fun group -> group.slots.Contains slot) |> Option.defaultWith(fun () -> invalidArg "slot" "Unknown saved window")
        if destination<0 || destination>=drafts.Count then invalidArg "destination" "Unknown saved group"
        if source=destination then
            let target=drafts.[source].slots
            target.Remove slot |> ignore
            target.Insert(max 0 (min index target.Count),slot)
        else
            drafts.[source].slots.Remove slot |> ignore
            let mutable destination=destination
            if drafts.[source].slots.Count=0 then
                drafts.RemoveAt source
                if source<destination then destination<-destination-1
            let target=drafts.[destination].slots
            target.Insert(max 0 (min index target.Count),slot)
        rebuild (Some(SavedSlotNode slot))
    do
        this.Text <- tr (Strings.Workspaces.editSavedGroupsTitle workspace.name)
        this.Font <- SettingsUi.bodyFont()
        this.StartPosition <- FormStartPosition.CenterParent
        this.MinimizeBox <- false
        this.MaximizeBox <- false
        this.ShowInTaskbar <- false
        this.ShowIcon <- false
        this.ClientSize <- Size(Dpi.scale 680,Dpi.scale 520)
        let table=new TableLayoutPanel(Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,Padding=Padding(Dpi.scale 16))
        table.RowStyles.Add(RowStyle(SizeType.AutoSize)) |> ignore
        table.RowStyles.Add(RowStyle(SizeType.Percent,100.0f)) |> ignore
        table.RowStyles.Add(RowStyle(SizeType.AutoSize)) |> ignore
        table.Controls.Add(new Label(Text=tr Strings.Workspaces.editSavedGroupsHint,AutoSize=true,UseMnemonic=false,MaximumSize=Size(Dpi.scale 640,0),Margin=Padding(0,0,0,Dpi.scale 10)),0,0)
        table.Controls.Add(tree,0,1)
        let buttons=new FlowLayoutPanel(AutoSize=true,FlowDirection=FlowDirection.RightToLeft,WrapContents=false,Dock=DockStyle.Fill,Margin=Padding(0,Dpi.scale 10,0,0))
        let save=SettingsUi.button(tr Strings.Common.save)
        let cancel=SettingsUi.button(tr Strings.Common.cancel)
        let newGroup=SettingsUi.button(tr Strings.Workspaces.newGroupFromWindow)
        save.Kind<-SettingsButtonKind.Primary
        cancel.DialogResult<-DialogResult.Cancel
        let update() = newGroup.Enabled <- not(isNull tree.SelectedNode) && tree.SelectedNode.Tag :? SavedWorkspaceTreeNode && match tree.SelectedNode.Tag :?> SavedWorkspaceTreeNode with SavedSlotNode _ -> true | _ -> false
        tree.AfterSelect.Add(fun _ -> update())
        tree.AfterLabelEdit.Add(fun e ->
            if not rebuilding && not(isNull e.Label) && not(String.IsNullOrWhiteSpace e.Label) then
                match e.Node.Tag :?> SavedWorkspaceTreeNode with
                | SavedGroupNode index -> drafts.[index].name<-e.Label.Trim()
                | _ -> e.CancelEdit<-true
            elif not(isNull e.Label) then e.CancelEdit<-true)
        tree.ItemDrag.Add(fun e ->
            match (e.Item :?> TreeNode).Tag :?> SavedWorkspaceTreeNode with
            | SavedSlotNode _ -> tree.DoDragDrop(e.Item,DragDropEffects.Move) |> ignore
            | _ -> ())
        tree.DragEnter.Add(fun e -> e.Effect <- if e.Data.GetDataPresent(typeof<TreeNode>) then DragDropEffects.Move else DragDropEffects.None)
        tree.DragOver.Add(fun e -> e.Effect <- if e.Data.GetDataPresent(typeof<TreeNode>) then DragDropEffects.Move else DragDropEffects.None)
        tree.DragDrop.Add(fun e ->
            match e.Data.GetData(typeof<TreeNode>) :?> TreeNode,tree.GetNodeAt(tree.PointToClient(Point(e.X,e.Y))) with
            | source,target when not(isNull source) && not(isNull target) ->
                match source.Tag :?> SavedWorkspaceTreeNode,target.Tag :?> SavedWorkspaceTreeNode with
                | SavedSlotNode slot,SavedGroupNode destination -> move slot destination drafts.[destination].slots.Count
                | SavedSlotNode slot,SavedSlotNode _ -> move slot target.Parent.Index target.Index
                | _ -> ()
            | _ -> ())
        newGroup.Click.Add(fun _ ->
            match tree.SelectedNode.Tag :?> SavedWorkspaceTreeNode with
            | SavedSlotNode slot ->
                let name=Localization.plain(Strings.AppRules.newGroup(drafts.Count+1))
                drafts.Add({groupId=None;name=name;slots=ResizeArray()})
                move slot (drafts.Count-1) 0
            | _ -> ())
        save.Click.Add(fun _ -> if drafts.Count>0 && drafts |> Seq.forall(fun group -> group.slots.Count>0 && not(String.IsNullOrWhiteSpace group.name)) then this.DialogResult<-DialogResult.OK)
        for button in [save;cancel;newGroup] do buttons.Controls.Add button
        table.Controls.Add(buttons,0,2)
        this.Controls.Add table
        this.AcceptButton<-save
        this.CancelButton<-cancel
        ThemeBinding.watch this (fun () -> SettingsUi.apply this)
        rebuild None
        update()
    member _.Edits=edits()
    member _.MoveSlot(slot,destination,index)=move slot destination index
    member _.Tree=tree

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
