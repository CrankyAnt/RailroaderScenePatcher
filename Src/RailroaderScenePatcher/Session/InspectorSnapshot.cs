// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.UI.Panels;
using RailroaderScenePatcher.World;

namespace RailroaderScenePatcher.Session;

internal sealed class InspectorSnapshot(SaveState save, InspectedState inspected, WorldState world) {
    internal readonly SaveState Save = save;
    internal readonly InspectedState Inspected = inspected;
    internal readonly WorldState World = world;
}

internal sealed class SaveState(MapEditorAttachment? attachment, string editingStatus, string? workingPlace, Func<string?> changeStamp,
    (string? Edit, string? Modification, string? Footer, string? WindowLock) blocks) {
    internal readonly string EditingStatus = editingStatus;
    internal readonly string? WorkingPlace = workingPlace, EditBlock = blocks.Edit, ModificationBlock = blocks.Modification,
        FooterEditBlock = blocks.Footer, WindowLockReason = blocks.WindowLock, CopyIdRefusal = attachment?.Session.CopyIdRefusal,
        IncompleteOperation = attachment?.Session.IncompleteOperation, Fault = attachment?.Fault.Text;
    internal readonly bool Attached = attachment != null, SaveAvailable = attachment != null && attachment.Session.SaveRefusal == null,
        Repair = attachment?.Session.VersionState == FileVersionState.Repair;
    internal readonly Lazy<(string Stamp, int Modifications)> Change = new(() => (changeStamp() ?? "", attachment?.Session.ModificationCount ?? 0));
    internal readonly FileVersionSnapshot? FileVersion = attachment?.Session.FileVersionSnapshot;
    internal readonly Lazy<string?> ModId = new(() => { try { return attachment?.Session.ModId; } catch { return null; } });
    internal readonly Lazy<string> Diagnosis = new(() => attachment == null ? "" : ScenePatchFileRecoveryPanel.FullDiagnosis(attachment.Session.ScenePatchFileDiagnostics, attachment.Session.VersionMessage));
    internal readonly Lazy<string?> LastSaveFailure = new(() => SaveFailure(attachment?.Session.LastSave));
    internal readonly Lazy<(bool Unsaved, string Text)> Unsaved = new(() => {
        if (attachment == null) return (false, String.IsNullOrEmpty(editingStatus) ? "Editing is unavailable." : editingStatus);
        try {
            var outstanding = attachment.Session.Outstanding(attachment.NativeDirty);
            return (outstanding.Count != 0, SaveNotice(outstanding, attachment.Session.VersionState, attachment.Session.VersionFileMissing));
        } catch (Exception e) { return (true, "Couldn't check for outstanding work: " + PatcherLog.Reason(e, useBaseException: true)); }
    });

    static string SaveNotice(IReadOnlyList<string> outstanding, FileVersionState version, bool fileMissing) {
        var reason = version == FileVersionState.Changed ? "Choose a file version before saving."
            : version != FileVersionState.Repair ? null
            : fileMissing ? "Restore the scene patch file or click Keep editor version before saving."
            : "Resolve the scene patch file issue before saving.";
        if (outstanding.Count == 0) return reason ?? "No changes to save.";
        var writes = PatchEditingSession.OutstandingWriteList(outstanding);
        return reason == null ? "Click Save to write " + writes + "." : "Unsaved " + writes + ". " + reason;
    }

    static string? SaveFailure(SaveReport? save) {
        if (save?.Error == null) return null;
        var completed = save.Completed.Count == 0 ? "none" : String.Join(", ", save.Completed.Select(PatchEditingSession.DisplayItem));
        var outstanding = String.Join(", ", save.Outstanding.Select(PatchEditingSession.DisplayItem));
        return "Last Save failed: " + save.Error + " Completed: " + completed + ". Outstanding: " + outstanding
            + ". Your edits are still in the editor. Correct the cause and click Save again.";
    }
}

internal sealed class InspectedState(SceneObservation? selected, SceneInventory? inventory, MapEditorAttachment? attachment, SceneCapabilities? capabilities,
    (bool DefinitionsStale, bool Editable, bool HoldsSegments, bool MovesCrossingSetup, bool MovesCrossing) facts, string? severalModifications,
    (Func<string?> FocusUnavailable, Func<double[]?> TrackPoint, Func<IReadOnlyList<string>> Segments, Func<SceneObservation?, ObjectMarkingGroupPiece?> GroupPiece) reads) {
    readonly MapEditorAttachment? attachment = attachment;
    readonly Func<SceneObservation?, ObjectMarkingGroupPiece?> groupPiece = reads.GroupPiece;
    internal readonly SceneObservation? Selected = selected;
    internal readonly SceneInventory? Inventory = inventory;
    internal readonly bool DefinitionsStale = facts.DefinitionsStale, Editable = facts.Editable, HoldsConstructionSegments = facts.HoldsSegments,
        MovesCrossingSetup = facts.MovesCrossingSetup, MovesCrossing = facts.MovesCrossing;
    internal readonly string? SeveralModificationsText = severalModifications;
    internal readonly Lazy<string?> FocusUnavailable = new(reads.FocusUnavailable);
    internal readonly Lazy<double[]?> TrackPoint = new(reads.TrackPoint);
    internal readonly Lazy<IReadOnlyList<string>> CurrentSegments = new(reads.Segments);
    internal readonly Lazy<ObjectMarkingGroupPiece?> GroupPiece = new(() => reads.GroupPiece(selected));
    internal readonly Lazy<int> Matching = new(() => selected == null ? 1 : capabilities?.Matching(selected.Identity).Count ?? 1);
    internal readonly Lazy<bool?> ModObject = new(() => attachment == null || selected == null ? null : attachment.Session.IsModObject(selected.Identity));
    internal readonly Lazy<FollowingPlacement?> Following = new(() => { try { return selected == null ? null : attachment?.Session.FollowingOf(selected.Identity); } catch { return null; } });
    internal readonly Lazy<(string? Sound, Refusal? Problem)> Bell = new(() => BellOf(attachment, selected?.Identity));
    internal readonly Lazy<IReadOnlyList<CrossingBellOption>> BellOptions = new(() => selected == null || attachment == null ? Array.Empty<CrossingBellOption>() : attachment.Session.CrossingBellOptions(selected.Identity));
    internal readonly Lazy<string?> RecordedBell = new(() => selected == null ? null : attachment?.Session.RecordedCrossingBell(selected.Identity));
    internal readonly Lazy<bool> HasPadLength = Has(selected, id => attachment?.Session.HasPadLength(id)), HasActivityValue = Has(selected, id => attachment?.Session.HasActivityValue(id)),
        HasStarterTrack = Has(selected, id => attachment?.Session.HasStarterTrack(id)), HasConstructionSegments = Has(selected, id => attachment?.Session.HasConstructionSegments(id)),
        HasTrackBinding = Has(selected, id => attachment?.Session.HasTrackBinding(id));
    internal readonly Lazy<bool> CleanupNeedsReload = new(() => selected != null && attachment?.Session.CleanupNeedsReload(selected.Identity) == true);
    internal readonly Lazy<string?> CleanupState = new(() => {
        if (attachment == null || selected == null || !attachment.Session.CleanupUnverified(selected.Identity)) return null;
        var left = attachment.Session.RemainingState(selected.Identity);
        var guidance = attachment.Session.CleanupNeedsReload(selected.Identity) ? WindowGuidance.ReloadMapEditor : WindowGuidance.Recheck;
        return "Cleanup after a failed edit is incomplete. " + (left.Count == 0 ? "" : "What remains: " + String.Join("; ", left) + ". ") + guidance;
    });

    internal bool Changed(SceneObservation? entry) { try { return attachment != null && InventoryPresentationState.IsChanged(attachment.Session, Inventory?.Entries, entry); } catch { return false; } }

    internal FailureKind? Failure(SceneObservation? entry) {
        try {
            if (attachment == null || entry == null) return null;
            var session = attachment.Session;
            return ObjectLabels.ShownFailure(InventoryPresentationState.IsChanged(session, Inventory?.Entries, entry), InventoryPresentationState.NotApplied(session, Inventory?.Entries, entry)?.Kind);
        } catch { return null; }
    }

    internal IReadOnlyList<string> ChangeLines(SceneObservation? row) {
        try { return attachment == null ? Array.Empty<string>() : InventoryPresentationState.ChangeLines(attachment.Session, Inventory?.Entries, row, groupPiece(row) != null); }
        catch { return Array.Empty<string>(); }
    }

    internal DependentOutput? Output(SceneObservation row, out string? problem, bool group = false) {
        problem = null;
        return attachment?.Session.InspectedOutput(row, out problem, group);
    }

    static Lazy<bool> Has(SceneObservation? selected, Func<TargetIdentity, bool?> has) =>
        new(() => { try { return selected != null && has(selected.Identity) == true; } catch { return false; } });

    static (string?, Refusal?) BellOf(MapEditorAttachment? attachment, TargetIdentity? identity) {
        try {
            var sound = identity == null ? null : attachment?.Session.CrossingBell(identity);
            return (sound, sound == null ? new Refusal(RefusalCode.GameBuild) : null);
        } catch (Exception e) {
            var code = Refusal.CodeOf(e);
            return (null, new Refusal(code != RefusalCode.None ? code : RefusalCode.State, PatcherLog.Reason(e, useBaseException: true)));
        }
    }
}

internal sealed class WorldState(SpatialSelection? selection, SceneObservation? selected, GizmoController? gizmo, SnapController? snap, SnapRequest? prepared,
    (bool ChoosingSnap, bool PickedBinding, bool FollowsTracks) flags, (string Text, StatusTone Tone, bool FromMarkings)? problem, string? inputProblem) {
    internal const string GizmoDragging = GizmoController.DraggingState;
    internal readonly bool SelectionAvailable = selection != null, SnapAvailable = snap != null, GizmoActive = gizmo?.Active == true,
        ChoosingSnap = flags.ChoosingSnap, HasPickedBinding = flags.PickedBinding, FollowsTracks = flags.FollowsTracks;
    internal readonly PendingSelection? Pending = selection?.Pending;
    internal readonly ConfirmedSelection? Confirmed = selection?.Confirmed,
        ConfirmedForInspected = selected != null && selection?.ConfirmedFor(selected) == true ? selection.Confirmed : null;
    internal readonly string? GizmoState = gizmo?.Shown == true ? gizmo.State : null, InputProblem = inputProblem;
    internal readonly SnapRequest? PreparedSnap = prepared;
    internal readonly (string Text, StatusTone Tone, bool FromMarkings)? SelectionProblem = problem;
}
