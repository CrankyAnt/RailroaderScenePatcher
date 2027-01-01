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
    FeedbackText action,
    SessionEdit change,
    bool guarded = true,
    string[]? submitted = null,
    string? result = null,
    Action<bool>? completed = null,
    PlacementEffect effect = PlacementEffect.None
);

internal delegate void EditTogether(FeedbackPlace place, FeedbackText action, SelectionEdit change);

internal enum PlacementEffect
{
    None,
    Fixes,
    Follows,
    Replaces,
}

internal delegate void QueueRun(
    FeedbackPlace place,
    FeedbackText action,
    Action<Func<SceneObservation, InspectedTarget>> run,
    Action? refused = null,
    RequestKind kind = RequestKind.Other
);

internal delegate void PickStart(SelectionKind kind, TrackPickPurpose purpose, Action<PickedTrack> use);

internal sealed class EditDrafts(SceneObservation target, (string Label, string[] Fields, string[] Draft)[] groups)
{
    internal readonly SceneObservation Target = target;
    internal readonly (string Label, string[] Fields, string[] Draft)[] Groups = groups;
}

internal static class SessionEdits
{
    internal static SessionEdit Edit(TargetIdentity target, Placement? placement, bool? active) =>
        (session, inspection) => session.Edit(target, placement, active, inspection);

    internal static SelectionEdit SetActivity(bool active) =>
        (session, objects) =>
            session.SetActivity(
                objects
                    .Where(item => LiveSceneReads.OwnActivity(item.Entry) != active)
                    .Select(item => (item.Entry.Identity, (InspectedTarget?)item.Inspected))
                    .ToArray(),
                active
            );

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

    internal static SessionEdit AddModFeature(TargetIdentity target, ModFeature feature) =>
        (session, inspection) => session.AddModFeature(target, feature, inspection);

    internal static SessionEdit RemoveModFeatures(TargetIdentity target, IReadOnlyList<ModFeature> features) =>
        (session, inspection) => session.RemoveModFeatures(target, features, inspection);

    internal static SessionEdit ChooseModFeatures(TargetIdentity target, IReadOnlyList<ModFeature> features) =>
        (session, inspection) => session.ChooseModFeatures(target, features, inspection);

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
    Func<bool?> wreck,
    EditSubmit edit,
    EditTogether editTogether,
    PickStart beginPick,
    Func<PickedTrack, TrackLocation?> locationOf,
    (
        Action Refresh,
        Action RefreshSeveralModifications,
        Action Inspect,
        Action CancelSelection,
        Action ToggleSelecting,
        Action ClearInspection
    ) commands,
    (Action<SceneObservation> Entry, Action<double[]> Point) focus,
    Action<SceneObservation?> select,
    Action<Action> chooseInWorld,
    Action<ObjectMode> changeObjectMode
)
{
    internal readonly Func<SceneObservation?> Selected = selected;
    internal readonly Func<SceneInventory?> Inventory = inventory;
    internal readonly Func<bool?> Wreck = wreck;
    internal readonly EditSubmit Edit = edit;
    internal readonly EditTogether EditTogether = editTogether;
    internal readonly PickStart BeginPick = beginPick;
    internal readonly Func<PickedTrack, TrackLocation?> LocationOf = locationOf;
    internal readonly Action Refresh = commands.Refresh,
        RefreshSeveralModifications = commands.RefreshSeveralModifications,
        Inspect = commands.Inspect,
        CancelSelection = commands.CancelSelection,
        ToggleSelecting = commands.ToggleSelecting,
        ClearInspection = commands.ClearInspection;
    internal readonly Action<SceneObservation> Focus = focus.Entry;
    internal readonly Action<double[]> FocusPoint = focus.Point;
    internal readonly Action<SceneObservation?> Select = select;
    internal readonly Action<Action> ChooseInWorld = chooseInWorld;
    internal readonly Action<ObjectMode> ChangeObjectMode = changeObjectMode;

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

    internal void Snap(TargetIdentity target, PickedTrack picked)
    {
        if (worldInteraction.Snap is not { } controller)
            return;
        Edit(
            PatcherBehaviour.SnapPlace,
            "Physical snap",
            (_, inspection) => controller.Snap(target, inspection, picked),
            effect: PlacementEffect.Fixes
        );
    }

    internal bool TryGizmoPlacement(out Vector3 map, out Quaternion rotation) =>
        worldInteraction.TryGizmoPlacement(out map, out rotation);

    internal FollowAnchor AnchorFor(PickedTrack picked, SceneObservation inspected)
    {
        if (capabilities() is not { } current || !picked.MapIds.SequenceEqual(current.MapIds))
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
