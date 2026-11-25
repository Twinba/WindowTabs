namespace Bemo
open System
open System.IO
open Bemo.Json

[<RequireQualifiedAccess>]
type WorkspaceSaveState = Pending | Committed | Superseded | Failed of string
type WorkspaceSaveTicket(revision:string) =
    member _.Revision = revision
    member val State = WorkspaceSaveState.Pending with get,internal set

/// One owner per Settings instance. Readers share tentative IDs until the catalog is replaced.
type WorkspaceCatalogStore(read:unit -> string, write:JObject -> unit, backup:string -> unit) =
    let mutable sourceRevision = ""
    let mutable candidate : JObject option = None
    let mutable original = ""
    let mutable backedUp = false
    let mutable tickets : WorkspaceSaveTicket list = []
    let mutable initialText : string option = None
    let ownerThread = Threading.Thread.CurrentThread.ManagedThreadId
    let checkOwner() =
        if Threading.Thread.CurrentThread.ManagedThreadId<>ownerThread then invalidOp "Workspace catalog must be accessed on its settings owner thread."
    member _.RememberOriginal(text:string) =
        checkOwner()
        if initialText.IsNone then initialText <- Some text
    member _.Reload() =
        checkOwner()
        for ticket in tickets do if ticket.State<>WorkspaceSaveState.Committed then ticket.State <- WorkspaceSaveState.Superseded
        candidate <- None
        initialText <- None
        sourceRevision <- ""
    member _.Read() =
        checkOwner()
        let raw = read()
        let root = WorkspaceDocument.parse raw
        let revision = WorkspaceDocument.fingerprint root
        match candidate with
        | Some prepared when revision=sourceRevision || revision=WorkspaceDocument.fingerprint prepared ->
            let latest = WorkspaceDocument.clone root
            if not(isNull prepared.["workspaces"]) then latest.["workspaces"] <- prepared.["workspaces"].DeepClone()
            latest.["workspaceSchemaVersion"] <- JValue(4)
            latest
        | _ ->
            let prepared = WorkspaceDocument.prepare Guid.NewGuid root
            sourceRevision <- revision
            original <- defaultArg initialText raw
            backedUp <- WorkspaceDocument.schema root=4
            candidate <- Some prepared
            WorkspaceDocument.clone prepared
    member this.Save(expectedRevision,workspaces:JObject list) =
        checkOwner()
        let current = this.Read()
        if WorkspaceDocument.fingerprint current<>expectedRevision then invalidOp "Workspace catalog changed; reload before saving."
        current.["workspaces"] <- JArray(workspaces |> List.map(fun value -> value :> obj))
        let validated = WorkspaceDocument.prepare Guid.NewGuid current
        if not backedUp then backup original; backedUp <- true
        let revision = WorkspaceDocument.fingerprint validated
        let ticket = WorkspaceSaveTicket(revision)
        tickets <- ticket::(tickets |> List.filter(fun prior -> match prior.State with WorkspaceSaveState.Pending | WorkspaceSaveState.Failed _ -> true | _ -> false))
        candidate <- Some(WorkspaceDocument.clone validated)
        try
            write validated
            this.Scheduled(validated.ToString())
        with error -> ticket.State <- WorkspaceSaveState.Failed error.Message; reraise()
        ticket
    member _.Scheduled(text:string) =
        checkOwner()
        try
            let revision = WorkspaceDocument.fingerprint(WorkspaceDocument.parse text)
            for ticket in tickets do
                if ticket.Revision<>revision && ticket.State<>WorkspaceSaveState.Committed then ticket.State <- WorkspaceSaveState.Superseded
            match candidate with
            | Some prepared when revision=WorkspaceDocument.fingerprint prepared -> sourceRevision <- revision
            | Some _ when revision<>sourceRevision ->
                candidate <- None
                initialText <- Some text
                sourceRevision <- revision
            | None ->
                match initialText with
                | Some before when WorkspaceDocument.fingerprint(WorkspaceDocument.parse before)=revision -> ()
                | _ -> initialText <- Some text
            | _ -> ()
        with _ -> ()
    member _.Saved(text:string) =
        checkOwner()
        let revision = WorkspaceDocument.fingerprint(WorkspaceDocument.parse text)
        for ticket in tickets do
            if ticket.Revision=revision && ticket.State<>WorkspaceSaveState.Superseded then ticket.State <- WorkspaceSaveState.Committed
    member _.WriteFailed(message:string) =
        checkOwner()
        for ticket in tickets do if ticket.State=WorkspaceSaveState.Pending then ticket.State <- WorkspaceSaveState.Failed message

type IWorkspaceCatalogSettings =
    abstract workspaceCatalog : WorkspaceCatalogStore option
    abstract flushWorkspace : unit -> bool
