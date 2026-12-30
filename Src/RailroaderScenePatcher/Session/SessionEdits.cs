// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.UI.Panels;
using RailroaderScenePatcher.World;
using UI.Builder;
using UnityEngine;

namespace RailroaderScenePatcher.Session;

internal delegate void EditSubmit(
    FeedbackPlace place,
    string action,
    SessionEdit change,
    bool consumes = false,
    bool guarded = true,
    string[]? submitted = null,
    string? result = null,
    RequestKind kind = RequestKind.Other,
    Action<bool>? completed = null,
    PlacementEffect effect = PlacementEffect.None
);

internal enum PlacementEffect
{
    None,
    Fixes,
    Follows,
}

internal delegate void QueueRun(
    FeedbackPlace place,
    string action,
    Action<Func<SceneObservation, InspectedTarget>> run,
    Action? refused = null,
    RequestKind kind = RequestKind.Other
);

internal delegate void SelectionStart(
    SelectionKind kind,
    SceneObservation? origin,
    TrackPickPurpose trackPurpose = TrackPickPurpose.Other
);

internal sealed class EditDrafts(SceneObservation target, (string Label, string[] Fields, string[] Draft)[] groups)
{
    internal readonly SceneObservation Target = target;
    internal readonly (string Label, string[] Fields, string[] Draft)[] Groups = groups;
}

internal static class SessionEdits
{
    internal static SessionEdit Edit(TargetIdentity target, Placement? placement, bool? active) =>
        (session, inspection) => session.Edit(target, placement, active, inspection);

    internal static SessionEdit Bind(TargetIdentity target, MarkerBinding? binding) =>
        (session, inspection) => session.Bind(target, binding, inspection);

    internal static SessionEdit PlaceStarter(TargetIdentity target, TrackLocation location) =>
        (session, inspection) => session.PlaceStarter(target, location, inspection);

    internal static SessionEdit ClearStarterTrack(TargetIdentity target) =>
        (session, inspection) => session.ClearStarterTrack(target, inspection);

    internal static SessionEdit SetStarterWreck(TargetIdentity target, bool wreck) =>
        (session, inspection) => session.SetStarterWreck(target, wreck, inspection);

    internal static SessionEdit SetConstructionSegments(TargetIdentity target, IReadOnlyList<string>? ids) =>
        (session, inspection) => session.SetConstructionSegments(target, ids, inspection);

    internal static SessionEdit SetMilestoneLink(TargetIdentity target, MilestoneLink? link) =>
        (session, inspection) => session.SetMilestoneLink(target, link, inspection);

    internal static SessionEdit SetPadLength(TargetIdentity target, double? length) =>
        (session, inspection) => session.SetPadLength(target, length, inspection);

    internal static SessionEdit SetTeleportName(TargetIdentity target, string? name) =>
        (session, inspection) => session.SetTeleportName(target, name, inspection);

    internal static SessionEdit SetMarkerId(TargetIdentity target, string? id) =>
        (session, inspection) => session.SetMarkerId(target, id, inspection);

    internal static SessionEdit SetCrossingBell(TargetIdentity target, string identifier) =>
        (session, inspection) => session.SetCrossingBell(target, identifier, inspection);

    internal static SessionEdit Recheck(TargetIdentity target) =>
        (session, inspection) => session.Recheck(target, inspection);

    internal static SessionEdit Follow(TargetIdentity target, Func<FollowAnchor> anchor) =>
        (session, inspection) => session.Follow(target, anchor(), inspection);

    internal static SessionEdit StopFollowing(TargetIdentity target) =>
        (session, inspection) => session.StopFollowing(target, inspection);

    internal static SessionEdit TakeOver(TargetIdentity target) =>
        (session, inspection) => session.TakeOver(target, inspection);

    internal static SessionEdit RemoveModification(TargetIdentity target, EmptyFileChoice? choice) =>
        (session, inspection) => session.Remove(target, inspection, choice);

    internal static SessionEdit RemoveTogether(IReadOnlyList<TargetIdentity> targets, EmptyFileChoice? choice) =>
        (session, inspection) => session.RemoveTogether(targets, inspection, choice);

    internal static SessionEdit Around(SessionEdit edit, Action? before, Action<Outcome?> after) =>
        (session, inspection) =>
        {
            before?.Invoke();
            var outcome = edit(session, inspection);
            after(outcome);
            return outcome;
        };
}

internal sealed class InspectorActions(
    Func<MapEditorAttachment?> attachment,
    WorldInteraction worldInteraction,
    Func<SceneCapabilities?> capabilities,
    Func<NativeTrackPoses?> poses,
    Func<Func<Outcome>, Outcome> trackTerrain,
    Func<SceneObservation?> selected,
    Func<SceneInventory?> inventory,
    Func<string[]?> currentPlacement,
    Func<string[]> currentBinding,
    Func<double[]?> placementValues,
    Func<bool?> wreck,
    Func<SceneObservation?, ObjectMarkingGroupPiece?> groupPiece,
    EditSubmit edit,
    SelectionStart beginSelection,
    (
        Action Refresh,
        Action RefreshSeveralModifications,
        Action Inspect,
        Action ConfirmSelection,
        Action CancelSelection,
        Action ToggleSelecting,
        Action SelectFromWorld,
        Action ClearInspection,
        Action ConsumeChoice,
        Action CancelPickedBinding,
        Action DiscardSnap,
        Action ReadNumericPlacement
    ) commands,
    Action<SceneObservation> inspectCandidate,
    (Action<SceneObservation> Entry, Action<double[]> Point) focus,
    Action<SceneObservation?> select,
    Action<SelectionKind> beginSnap,
    Action<int> changePlacementMode,
    Action<string> reportSelectionProblem,
    Func<global::UI.Gizmos.TransformGizmoMode, bool> setGizmoTool
)
{
    internal readonly Func<SceneObservation?> Selected = selected;
    internal readonly Func<SceneInventory?> Inventory = inventory;
    internal readonly Func<string[]?> CurrentPlacement = currentPlacement;
    internal readonly Func<string[]> CurrentBinding = currentBinding;
    internal readonly Func<double[]?> PlacementValues = placementValues;
    internal readonly Func<bool?> Wreck = wreck;
    internal readonly Func<SceneObservation?, ObjectMarkingGroupPiece?> GroupPiece = groupPiece;
    internal readonly EditSubmit Edit = edit;
    internal readonly SelectionStart BeginSelection = beginSelection;
    internal readonly Action Refresh = commands.Refresh,
        RefreshSeveralModifications = commands.RefreshSeveralModifications,
        Inspect = commands.Inspect,
        ConfirmSelection = commands.ConfirmSelection,
        CancelSelection = commands.CancelSelection,
        ToggleSelecting = commands.ToggleSelecting,
        SelectFromWorld = commands.SelectFromWorld,
        ClearInspection = commands.ClearInspection,
        ConsumeChoice = commands.ConsumeChoice,
        CancelPickedBinding = commands.CancelPickedBinding,
        DiscardSnap = commands.DiscardSnap,
        ReadNumericPlacement = commands.ReadNumericPlacement;
    internal readonly Action<SceneObservation> InspectCandidate = inspectCandidate,
        Focus = focus.Entry;
    internal readonly Action<double[]> FocusPoint = focus.Point;
    internal readonly Action<SceneObservation?> Select = select;
    internal readonly Action<SelectionKind> BeginSnap = beginSnap;
    internal readonly Action<int> ChangePlacementMode = changePlacementMode;
    internal readonly Action<string> ReportSelectionProblem = reportSelectionProblem;
    internal readonly Func<global::UI.Gizmos.TransformGizmoMode, bool> SetGizmoTool = setGizmoTool;

    internal string CopyIdText(SceneObservation entry) =>
        attachment() is { } current
            ? current.Session.CopyId(entry)
            : PatchEditingSession.CopyId(ModScenePatchFiles.MapIds(), entry);

    internal bool Removable(TargetIdentity target) =>
        attachment() is { } current && current.Session.IsChanged(target) && !current.Session.IsManaged(target);

    internal SpatialCandidate? Find(SelectionCandidate? candidate) => worldInteraction.Selection?.Find(candidate);

    internal Outcome? RetryTerrain(TargetIdentity target) =>
        attachment() is { } current ? trackTerrain(() => current.Session.RetryOutput(target)) : null;

    internal void CopyDiagnosis()
    {
        if (attachment() is { } current)
            GUIUtility.systemCopyBuffer = ScenePatchFileRecoveryPanel.Diagnosis(
                current.Session.ScenePatchFileDiagnostics,
                current.Session.VersionMessage,
                includeTechnicalDetail: true
            );
    }

    internal void ReloadMapEditor()
    {
        if (attachment() is { } current)
            MapEditorReload.Request(current, MapEditorReload.ActiveMapId);
    }

    internal void CancelGizmoDrag() => worldInteraction.CancelGizmoDrag();

    internal static ReferenceStatus FollowStatus(FollowAnchor anchor) => NativeTrackPoses.FollowAnchorStatus(anchor);

    internal void ApplySnap()
    {
        if (worldInteraction.Snap is not { } controller || worldInteraction.PreparedSnap is not { } request)
            return;
        Edit(
            PatcherBehaviour.SnapPlace,
            "Physical snap",
            (session, inspection) => controller.Apply(request),
            true,
            kind: RequestKind.Snap,
            effect: PlacementEffect.Fixes
        );
    }

    internal bool TryGizmoPlacement(out Vector3 map, out Quaternion rotation) =>
        worldInteraction.TryGizmoPlacement(out map, out rotation);

    internal FollowAnchor AnchorFor(ConfirmedSelection picked, string[] maps, SceneObservation inspected)
    {
        if (capabilities() is not { } current || !maps.SequenceEqual(current.MapIds))
            throw new InvalidOperationException(
                "The map context changed after the track was selected. Select the track again."
            );
        if (picked.Identity.Kind == SelectionKind.TrackNode)
            return FollowAnchor.Endpoint(picked.Identity.Identifier ?? "");
        var tracks = poses() ?? throw new InvalidOperationException("Follow is unavailable in this game build.");
        return FollowAnchor.At(
            tracks.Nearest(picked.Identity.Identifier ?? "", ((GameObject)inspected.Handle).transform.position)
        );
    }
}
