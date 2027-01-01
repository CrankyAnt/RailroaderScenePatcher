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
    EditOptions options = default
);

internal record struct EditOptions
{
    internal ObjectSelection? Targets { get; set; }
    internal string[]? Submitted { get; set; }
    internal bool DropsDrafts { get; set; }
    internal PlacementEffect Effect { get; set; }
    internal bool Unguarded { get; set; }
    internal bool KeepsSelecting { get; set; }
    internal string? Result { get; set; }
    internal Action<bool>? Completed { get; set; }
}

internal sealed class InspectedObjects(IReadOnlyList<(SceneObservation Entry, InspectedTarget Inspected)> all)
{
    internal IReadOnlyList<(SceneObservation Entry, InspectedTarget Inspected)> All => all;
    internal InspectedTarget One => all.Single().Inspected;
    internal IReadOnlyList<(TargetIdentity Target, InspectedTarget? Inspected)> Targets =>
        all.Select(item => (item.Entry.Identity, (InspectedTarget?)item.Inspected)).ToArray();
}

internal enum PlacementEffect
{
    None,
    Fixes,
    Follows,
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
    internal static SessionEdit Place(Func<SceneObservation, Placement> placement) =>
        (session, objects) =>
            session.EditPlacements(
                objects.All.Select(item => (item.Entry.Identity, placement(item.Entry), item.Inspected)).ToArray()
            );

    internal static SessionEdit SetActivity(bool active) =>
        (session, objects) =>
            session.SetActivity(
                objects
                    .All.Where(item => LiveSceneReads.OwnActivity(item.Entry) != active)
                    .Select(item => (item.Entry.Identity, (InspectedTarget?)item.Inspected))
                    .ToArray(),
                active
            );

    internal static SessionEdit Bind(TargetIdentity target, MarkerBinding? binding) =>
        (session, objects) => session.Bind(target, binding, objects.One);

    internal static SessionEdit PlaceStarter(TargetIdentity target, TrackLocation location) =>
        (session, objects) => session.PlaceStarter(target, location, objects.One);

    internal static SessionEdit ClearStarterTrack(TargetIdentity target) =>
        (session, objects) => session.ClearStarterTrack(target, objects.One);

    internal static SessionEdit SetStarterWreck(TargetIdentity target, bool wreck) =>
        (session, objects) => session.SetStarterWreck(target, wreck, objects.One);

    internal static SessionEdit SetConstructionSegments(TargetIdentity target, IReadOnlyList<string>? ids) =>
        (session, objects) => session.SetConstructionSegments(target, ids, objects.One);

    internal static SessionEdit SetMilestoneLink(MilestoneLink? link) =>
        (session, objects) => session.SetMilestoneLink(objects.Targets, link);

    internal static SessionEdit AddModFeature(ModFeature feature) =>
        (session, objects) => session.AddModFeature(objects.Targets, feature);

    internal static SessionEdit RemoveModFeatures(IReadOnlyList<ModFeature> features) =>
        (session, objects) => session.RemoveModFeatures(objects.Targets, features);

    internal static SessionEdit RepairModFeature(ModFeature missing, ModFeature? by) =>
        (session, objects) => session.RepairModFeature(objects.Targets, missing, by);

    internal static SessionEdit ChooseModFeatures(IReadOnlyList<ModFeature> features) =>
        (session, objects) => session.ChooseModFeatures(objects.Targets, features);

    internal static SessionEdit SetPadLength(TargetIdentity target, double? length) =>
        (session, objects) => session.SetPadLength(target, length, objects.One);

    internal static SessionEdit SetTeleportName(TargetIdentity target, string? name) =>
        (session, objects) => session.SetTeleportName(target, name, objects.One);

    internal static SessionEdit SetMarkerId(TargetIdentity target, string? id) =>
        (session, objects) => session.SetMarkerId(target, id, objects.One);

    internal static SessionEdit SetCrossingBell(TargetIdentity target, string identifier) =>
        (session, objects) => session.SetCrossingBell(target, identifier, objects.One);

    internal static SessionEdit Recheck(TargetIdentity target) =>
        (session, objects) => session.Recheck(target, objects.One);

    internal static SessionEdit Follow(TargetIdentity target, Func<FollowAnchor> anchor) =>
        (session, objects) => session.Follow(target, anchor(), objects.One);

    internal static SessionEdit StopFollowing(TargetIdentity target) =>
        (session, objects) => session.StopFollowing(target, objects.One);

    internal static SessionEdit TakeOver(TargetIdentity target) =>
        (session, objects) => session.TakeOver(target, objects.One);

    internal static SessionEdit RemoveModification(TargetIdentity target, EmptyFileChoice? choice) =>
        (session, objects) => session.Remove(target, objects.One, choice);

    internal static SessionEdit RemoveTogether(IReadOnlyList<TargetIdentity> targets, EmptyFileChoice? choice) =>
        (session, objects) => session.RemoveTogether(targets, objects.One, choice);

    internal static SessionEdit Around(SessionEdit edit, Action? before, Action<Outcome?> after) =>
        (session, objects) =>
        {
            before?.Invoke();
            var outcome = edit(session, objects);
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

    internal ShownFeatures? ToggleFeature(ModFeature feature) => ChangeView(view => view.Toggle(feature));

    internal ShownFeatures? ShowEveryFeature() => ChangeView(view => view.ShowEverything());

    ShownFeatures? ChangeView(Action<FeatureView> change)
    {
        if (attachment()?.FeatureView is not { } view)
            return null;
        change(view);
        return view.Shown;
    }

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
            (_, objects) => controller.Snap(target, objects.One, picked),
            new() { Effect = PlacementEffect.Fixes }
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
