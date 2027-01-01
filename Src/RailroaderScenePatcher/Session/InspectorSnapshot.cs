// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.ExceptionServices;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.UI.Panels;
using RailroaderScenePatcher.World;

namespace RailroaderScenePatcher.Session;

internal sealed class InspectorSnapshot(
    InspectorSnapshot.SaveState save,
    InspectorSnapshot.InspectedState inspected,
    WorldState world
)
{
    internal readonly SaveState Save = save;
    internal readonly InspectedState Inspected = inspected;
    internal readonly WorldState World = world;

    private struct Deferred<T>
    {
        bool done,
            reading;
        T value;
        ExceptionDispatchInfo? error;

        internal T Get<TOwner>(TOwner owner, Func<TOwner, T> read)
        {
            if (!done)
            {
                if (reading)
                    throw new InvalidOperationException("A deferred inspector read called itself.");
                reading = true;
                try
                {
                    value = read(owner);
                }
                catch (Exception e)
                {
                    error = ExceptionDispatchInfo.Capture(e);
                }
                finally
                {
                    reading = false;
                }
                done = true;
            }
            error?.Throw();
            return value;
        }
    }

    internal sealed class SaveState(
        MapEditorAttachment? attachment,
        string editingStatus,
        string? workingPlace,
        Func<string?> changeStamp,
        (string? Edit, string? Modification, string? Footer, WindowLock WindowLock) blocks
    )
    {
        readonly MapEditorAttachment? attachment = attachment;
        readonly Func<string?> changeStamp = changeStamp;
        Deferred<(string Stamp, int Modifications)> change;
        Deferred<string?> modId,
            lastSaveFailure;
        Deferred<string> diagnosis;
        Deferred<(bool Unsaved, string Text)> unsaved;
        internal readonly string EditingStatus = editingStatus;
        internal readonly string? WorkingPlace = workingPlace,
            EditBlock = blocks.Edit,
            ModificationBlock = blocks.Modification,
            FooterEditBlock = blocks.Footer,
            CopyIdRefusal = attachment?.Session.CopyIdRefusal,
            IncompleteOperation = attachment?.Session.IncompleteOperation,
            Fault = attachment?.Fault.Text,
            SettingsProblem = attachment?.SettingsProblem,
            FileBlock = attachment?.Session.BlockedState is { } blocked
                ? blocked + " " + WindowGuidance.OpenRecoveryOptions
                : null;
        internal readonly WindowLock WindowLock = blocks.WindowLock;
        internal readonly ModFeatureCatalogue? ModFeatures = attachment?.ModFeatures;
        internal readonly FeatureView? FeatureView = attachment?.FeatureView;
        internal readonly bool Attached = attachment != null,
            SaveAvailable =
                attachment != null && attachment.Session.SaveRefusal == null && attachment.Session.Blocked == null,
            Repair = attachment?.Session.VersionState == FileVersionState.Repair;
        internal readonly FileVersionSnapshot? FileVersion = attachment?.Session.FileVersionSnapshot;
        internal (string Stamp, int Modifications) Change =>
            change.Get(this, static s => (s.changeStamp() ?? "", s.attachment?.Session.ModificationCount ?? 0));
        internal string? ModId => modId.Get(this, static s =>
            {
                try
                {
                    return s.attachment?.Session.ModId;
                }
                catch
                {
                    return null;
                }
            });
        internal string Diagnosis =>
            diagnosis.Get(this, static s =>
                s.attachment == null
                    ? ""
                    : ScenePatchFileRecoveryPanel.Diagnosis(
                        s.attachment.Session.ScenePatchFileDiagnostics,
                        s.attachment.Session.VersionMessage,
                        includeTechnicalDetail: false
                    )
            );
        internal string? LastSaveFailure =>
            lastSaveFailure.Get(this, static s => SaveFailure(s.attachment?.Session.LastSave));
        internal (bool Unsaved, string Text) Unsaved => unsaved.Get(this, static s => s.ReadUnsaved());

        (bool Unsaved, string Text) ReadUnsaved()
        {
            if (attachment == null)
                return (false, String.IsNullOrEmpty(EditingStatus) ? "Editing is unavailable." : EditingStatus);
            try
            {
                var outstanding = attachment.Session.Outstanding(attachment.NativeDirty);
                return (
                    outstanding.Count != 0,
                    FileBlock != null
                        ? (outstanding.Count == 0 ? "" : SaveWrites(outstanding) + " ") + FileBlock
                        : SaveNotice(
                            outstanding,
                            attachment.Session.VersionState,
                            attachment.Session.VersionFileMissing,
                            attachment.Session.DependencyProblem
                        )
                );
            }
            catch (Exception e)
            {
                return (true, "Couldn't check for unsaved changes: " + PatcherLog.Reason(e, useBaseException: true));
            }
        }

        static string SaveNotice(
            IReadOnlyList<SaveItem> outstanding,
            FileVersionState version,
            bool fileMissing,
            DependencyProblem dependency
        )
        {
            var reason =
                dependency == DependencyProblem.Missing
                    ? "Click " + FilePanelState.RestoreDependency + " before saving."
                : dependency == DependencyProblem.Unreadable ? "Correct Info.json before saving."
                : version == FileVersionState.Changed ? "Choose a file version before saving."
                : version != FileVersionState.Repair ? null
                : fileMissing ? "Restore the scene patch file or click Keep editor version before saving."
                : "Resolve the scene patch file issue before saving.";
            if (outstanding.Count == 0)
                return reason ?? "No changes to save.";
            return reason == null
                ? SaveWrites(outstanding)
                : "Unsaved " + SaveItem.Sentence(outstanding) + ". " + reason;
        }

        static string SaveWrites(IReadOnlyList<SaveItem> outstanding) =>
            "Click Save to write " + SaveItem.Sentence(outstanding) + ".";

        static string? SaveFailure(SaveReport? save) =>
            save?.Error == null
                ? null
                : "The last Save failed: "
                    + ScenePatchFile.WithoutFinalPeriod(save.Error)
                    + ". "
                    + save.WriteStatus
                    + " "
                    + WindowGuidance.FixAndSaveAgain;
    }

    internal sealed class InspectedState(
        ObjectSelection selection,
        SceneInventory? inventory,
        MapEditorAttachment? attachment,
        (bool ScenePatchFilesStale, bool Editable, bool HoldsSegments) facts,
        string? severalModifications,
        (
            Func<string?> FocusUnavailable,
            Func<double[]?> TrackPoint,
            Func<SceneObservation?, ObjectMarkingGroupPiece?> GroupPiece,
            Func<SceneObservation, SupportedEdits.Live> EditFacts,
            Func<SceneObservation, bool> IsEditable,
            Func<SceneObservation, string?> EditBlock
        ) reads
    )
    {
        readonly MapEditorAttachment? attachment = attachment;
        readonly Func<string?> focusUnavailable = reads.FocusUnavailable;
        readonly Func<double[]?> trackPoint = reads.TrackPoint;
        readonly Func<SceneObservation?, ObjectMarkingGroupPiece?> groupPiece = reads.GroupPiece;
        Deferred<string?> focus,
            recordedBell,
            cleanupState;
        Deferred<Refusal?> clearBindingRefusal;
        Deferred<double[]?> point;
        Deferred<ObjectMarkingGroupPiece?> piece;
        Deferred<bool?> modObject;
        Deferred<ManagedObject?> managed;
        Deferred<IReadOnlyList<string>> underlyingMods;
        Deferred<IReadOnlyList<ModFeature>> modFeatures;
        Deferred<PatchSource?> creator,
            keptInactiveBy;
        Deferred<FollowingPlacement?> following;
        Deferred<(string? Sound, Refusal? Problem)> bell;
        Deferred<IReadOnlyList<CrossingBellOption>> bellOptions;
        Deferred<bool> hasPadLength,
            holdsInactive,
            hasStarterTrack,
            hasConstructionSegments,
            cleanupNeedsReload;
        internal readonly ObjectSelection Selection = selection;
        internal readonly SceneObservation? Selected = selection.Single;
        internal readonly SceneInventory? Inventory = inventory;
        internal readonly bool ScenePatchFilesStale = facts.ScenePatchFilesStale,
            Editable = facts.Editable,
            HoldsConstructionSegments = facts.HoldsSegments;
        internal readonly Func<SceneObservation, SupportedEdits.Live> EditFacts = reads.EditFacts;
        internal readonly Func<SceneObservation, bool> IsEditable = reads.IsEditable;
        internal readonly Func<SceneObservation, string?> EditBlock = reads.EditBlock;
        internal readonly string? SeveralModificationsText = severalModifications;
        internal ManagedObject? Managed =>
            managed.Get(this, static s => s.Selected == null ? null : s.attachment?.Session.Managed(s.Selected));
        internal string? FocusUnavailable => focus.Get(this, static s => s.focusUnavailable());
        internal double[]? TrackPoint => point.Get(this, static s => s.trackPoint());
        internal ObjectMarkingGroupPiece? GroupPiece => piece.Get(this, static s => s.groupPiece(s.Selected));
        internal bool? ModObject =>
            modObject.Get(this, static s =>
                s.attachment == null || s.Selected == null
                    ? null
                    : s.attachment.Session.IsModObject(s.Selected.Identity)
            );
        IEnumerable<TargetIdentity> RemovalTargets =>
            Selected == null
                ? Array.Empty<TargetIdentity>()
                : Inventory?.RemovalTargets(Selected) ?? new[] { Selected.Identity };
        internal IReadOnlyList<string> UnderlyingMods =>
            underlyingMods.Get(this, static s =>
                s.attachment?.Session is not { } session
                    ? Array.Empty<string>()
                    : s
                        .RemovalTargets.Select(session.RootCreatedBy)
                        .OfType<PatchSource>()
                        .Select(mod => (Mod: mod, Does: " adds this object."))
                        .Concat(
                            s.RemovalTargets.SelectMany(session.ChangedBy)
                                .Select(mod => (Mod: mod, Does: " changes this object."))
                        )
                        .GroupBy(line => line.Mod.Identifier, StringComparer.Ordinal)
                        .Select(lines => lines.First().Mod.DisplayName + lines.First().Does)
                        .ToList()
            );
        internal IReadOnlyList<ModFeature> ModFeatures =>
            modFeatures.Get(this, static s =>
                s.Selected == null
                    ? Array.Empty<ModFeature>()
                    : s.attachment?.Session.ModFeaturesOf(s.Selected.Identity) ?? Array.Empty<ModFeature>()
            );
        internal PatchSource? Creator =>
            creator.Get(this, static s =>
                s.attachment?.Session is { } session
                    ? s.RemovalTargets.Select(session.CreatedBy).FirstOrDefault(mod => mod != null)
                    : null
            );
        internal PatchSource? KeptInactiveBy =>
            keptInactiveBy.Get(this, static s =>
                s.Selected == null ? null : s.attachment?.Session.KeptInactiveBy(s.Selected.Identity)
            );
        internal FollowingPlacement? Following => following.Get(this, static s =>
            {
                try
                {
                    return s.Selected == null ? null : s.attachment?.Session.FollowingOf(s.Selected.Identity);
                }
                catch
                {
                    return null;
                }
            });
        internal (string? Sound, Refusal? Problem) Bell =>
            bell.Get(this, static s => BellOf(s.attachment, s.Selected?.Identity));

        internal Refusal? ActivityRefusal(SceneObservation entry) =>
            attachment?.Session.ActivityRefusal(entry.Identity);

        internal IReadOnlyList<CrossingBellOption> BellOptions =>
            bellOptions.Get(this, static s =>
                s.Selected == null || s.attachment == null
                    ? Array.Empty<CrossingBellOption>()
                    : s.attachment.Session.CrossingBellOptions(s.Selected.Identity)
            );
        internal string? RecordedBell =>
            recordedBell.Get(this, static s =>
                s.Selected == null ? null : s.attachment?.Session.RecordedCrossingBell(s.Selected.Identity)
            );
        internal bool HasPadLength =>
            hasPadLength.Get(this, static s => s.Has(static (current, id) => current.Session.HasPadLength(id)));
        internal bool HoldsInactive =>
            holdsInactive.Get(this, static s => s.Has(static (current, id) => current.Session.HoldsInactive(id)));
        internal bool HasStarterTrack =>
            hasStarterTrack.Get(this, static s => s.Has(static (current, id) => current.Session.HasStarterTrack(id)));
        internal bool HasConstructionSegments =>
            hasConstructionSegments.Get(this, static s =>
                s.Has(static (current, id) => current.Session.HasConstructionSegments(id))
            );
        internal Refusal? ClearBindingRefusal =>
            clearBindingRefusal.Get(this, static s =>
                s.Selected == null || s.attachment == null
                    ? new Refusal(RefusalCode.NoBindingToClear)
                    : s.attachment.Session.ClearBindingRefusal(s.Selected.Identity)
            );
        internal bool CleanupNeedsReload =>
            cleanupNeedsReload.Get(this, static s =>
                s.Selected != null && s.attachment?.Session.CleanupNeedsReload(s.Selected.Identity) == true
            );
        internal string? CleanupState => cleanupState.Get(this, static s => s.ReadCleanupState());

        string? ReadCleanupState()
        {
            if (attachment == null || Selected == null || !attachment.Session.CleanupUnverified(Selected.Identity))
                return null;
            var left = attachment.Session.RemainingState(Selected.Identity);
            var guidance = attachment.Session.CleanupNeedsReload(Selected.Identity)
                ? WindowGuidance.ReloadMapEditor
                : WindowGuidance.Recheck;
            return "Cleanup after a failed edit is incomplete. "
                + (left.Count == 0 ? "" : "What remains: " + String.Join("; ", left) + ". ")
                + guidance;
        }

        internal bool Changed(SceneObservation? entry)
        {
            try
            {
                return attachment != null
                    && InventoryPresentationState.IsChanged(attachment.Session, Inventory?.Entries, entry);
            }
            catch
            {
                return false;
            }
        }

        internal FailureKind? Failure(SceneObservation? entry)
        {
            try
            {
                if (attachment == null || entry == null)
                    return null;
                var session = attachment.Session;
                return InventoryPresentationState.ShownFailure(
                    InventoryPresentationState.IsChanged(session, Inventory?.Entries, entry),
                    InventoryPresentationState.NotApplied(session, Inventory?.Entries, entry)?.Kind
                );
            }
            catch
            {
                return null;
            }
        }

        internal string? ProblemStamp()
        {
            try
            {
                return attachment?.Session.ProblemStamp();
            }
            catch
            {
                return null;
            }
        }

        static readonly LogOnce problemFailures = new LogOnce();

        internal IReadOnlyList<InspectionProblem> Problems(SceneObservation entry)
        {
            try
            {
                return InventoryPresentationState.Problems(attachment?.Session, Inventory?.Entries, entry);
            }
            catch (Exception e)
            {
                var reason = PatcherLog.Reason(e, useBaseException: true);
                problemFailures.Warning(
                    reason,
                    "The patcher couldn't check an object for problems with its modifications: "
                        + reason.TrimEnd('.')
                        + ".",
                    ReportTo.PatcherAuthor
                );
                return entry.ProblemDetails;
            }
        }

        internal IReadOnlyList<string> ChangeLines(SceneObservation? row)
        {
            try
            {
                return attachment == null
                    ? Array.Empty<string>()
                    : InventoryPresentationState.ChangeLines(
                        attachment.Session,
                        Inventory?.Entries,
                        row,
                        groupPiece(row) != null
                    );
            }
            catch
            {
                return Array.Empty<string>();
            }
        }

        internal DependentOutput? Output(SceneObservation row, out string? problem, bool group = false)
        {
            problem = null;
            return attachment?.Session.InspectedOutput(row, out problem, group);
        }

        bool Has(Func<MapEditorAttachment, TargetIdentity, bool> has)
        {
            try
            {
                return Selected != null && attachment != null && has(attachment, Selected.Identity);
            }
            catch
            {
                return false;
            }
        }

        static (string?, Refusal?) BellOf(MapEditorAttachment? attachment, TargetIdentity? identity)
        {
            try
            {
                var sound = identity == null ? null : attachment?.Session.CrossingBell(identity);
                return (sound, sound == null ? new Refusal(RefusalCode.GameBuild) : null);
            }
            catch (Exception e)
            {
                var code = Refusal.CodeOf(e);
                return (
                    null,
                    new Refusal(
                        code != RefusalCode.None ? code : RefusalCode.State,
                        PatcherLog.Reason(e, useBaseException: true)
                    )
                );
            }
        }
    }
}

internal sealed class WorldState(
    SpatialSelection? selection,
    SceneObservation? selected,
    (bool Active, string? State) gizmo,
    SnapController? snap,
    bool followsTracks,
    (string Text, StatusTone Tone, bool FromMarkings)? problem,
    string? inputProblem
)
{
    internal const string GizmoDragging = GizmoController.DraggingState;
    internal readonly bool SelectionAvailable = selection != null,
        SnapAvailable = snap != null,
        Selecting = selection?.Selecting != null,
        GizmoActive = gizmo.Active,
        FollowsTracks = followsTracks;
    internal readonly PendingSelection? Pending = selection?.Pending,
        ReportedChoice = selection?.Selecting is { ListOpen: false, Problem: null }
        && selected != null
        && inputProblem == null
            ? null
            : selection?.Choice;
    internal readonly string? GizmoState = gizmo.State,
        InputProblem = inputProblem;
    internal readonly (string Text, StatusTone Tone, bool FromMarkings)? SelectionProblem = problem;
}
