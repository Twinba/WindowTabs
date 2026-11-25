namespace Bemo
open System

[<Struct>]
type WorkspaceId = WorkspaceId of Guid
[<Struct>]
type GroupId = GroupId of Guid
[<Struct>]
type SlotId = SlotId of Guid

/// Handles are observations, never persisted identities. This registry performs no native calls.
type WorkspaceWindowInstance = { hwnd:IntPtr; pid:int; processStarted:int64; generation:int64 }
type WorkspaceSlotRef = { workspace:WorkspaceId; slot:SlotId }
[<RequireQualifiedAccess>]
type WorkspaceClaim = Claimed | AlreadyClaimed | Conflict | Invalid | Stale

type WorkspaceBindings(catalogRevision:string, definitions:WorkspaceSlotRef list) =
    let mutable slots : Map<WorkspaceSlotRef,WorkspaceWindowInstance> = Map.empty
    let known = definitions |> Set.ofList
    let validSlot slot =
        let (WorkspaceId workspace),(SlotId id) = slot.workspace,slot.slot
        workspace<>Guid.Empty && id<>Guid.Empty
    do
        if String.IsNullOrWhiteSpace catalogRevision || definitions |> List.exists(fun slot -> not(validSlot slot)) ||
           (definitions |> List.map(fun slot -> slot.slot) |> Set.ofList |> Set.count)<>definitions.Length then
            invalidArg "definitions" "Invalid workspace binding catalog"
    member _.TryClaim(expectedRevision,slot,window) =
        if expectedRevision<>catalogRevision then WorkspaceClaim.Stale
        elif not(known.Contains slot) || not(validSlot slot) || window.hwnd=IntPtr.Zero || window.pid<=0 || window.processStarted<=0L || window.generation<=0L then WorkspaceClaim.Invalid
        else
            match slots.TryFind slot with
            | Some existing when existing=window -> WorkspaceClaim.AlreadyClaimed
            | Some _ -> WorkspaceClaim.Conflict
            | None when slots |> Map.exists(fun other existing -> other.slot=slot.slot || existing.hwnd=window.hwnd) -> WorkspaceClaim.Conflict
            | None -> slots <- slots.Add(slot,window); WorkspaceClaim.Claimed
    member _.Release(slot,expected) =
        match slots.TryFind slot with
        | Some existing when existing=expected -> slots <- slots.Remove slot; true
        | _ -> false
    member _.Count = slots.Count
