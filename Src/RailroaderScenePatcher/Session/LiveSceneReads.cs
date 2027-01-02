// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Families.Crossings;
using RailroaderScenePatcher.World;
using UnityEngine;

namespace RailroaderScenePatcher.Session;

internal static class LiveSceneReads
{
    internal static StarterSetups Starters => NativeSceneObjects.Starters;
    internal static int? NativeSpawnCount => SpawnPointFamily.NativeSpawnCount();

    internal static string? HoldWarning(SceneObservation? observation) =>
        GroupWorld.HoldWarning(observation?.Handle as GameObject);

    internal static bool SwitchedOffByGame(SceneObservation observation) =>
        observation.Handle is GameObject shown
        && shown != null
        && IsSwitchedOffByGame(shown, observation.FollowsTrackGroup);

    internal static bool IsKeptOffByGame(GameObject target)
    {
        for (var at = target.transform; at != null; at = at.parent)
            if (IsSwitchedOffByGame(at.gameObject, followsTrackGroup: true))
                return true;
        return false;
    }

    static bool IsSwitchedOffByGame(GameObject target, bool followsTrackGroup) =>
        GroupWorld.OffThroughGame(target)
        || followsTrackGroup && TrackMarkerFamily.FollowerEnabled(target) == true && !target.activeSelf;

    static bool? FollowerEnabled(SceneObservation observation, GameObject target) =>
        observation.FollowsTrackGroup ? TrackMarkerFamily.FollowerEnabled(target) : null;

    internal static Refusal? ActivityProblem(SceneObservation observation) =>
        GroupWorld.ActivityProblemRefusal(observation.Handle as GameObject);

    internal static Refusal? DisableProblem(SceneObservation observation) =>
        GroupWorld.DisableProblemRefusal(observation.Handle as GameObject);

    internal static bool OwnActivity(SceneObservation? observation) =>
        observation?.Handle is GameObject target
        && target != null
        && (
            SceneObjectRules.InFamilies(observation.FamilyId) || observation.FamilyId == FamilyId.CrossingMast
                ? observation.Enabled
                : FollowerEnabled(observation, target) ?? GroupWorld.ProgressionEnabled(target) ?? target.activeSelf
        );

    internal static bool BelongsTo(SceneObservation equipment, SceneObservation crossing) =>
        equipment.Handle is GameObject part
        && ReferenceEquals(CrossingEquipmentWorld.ControllerOf(part), crossing.Handle);

    internal static SceneObservation? CrossingAround(SceneObservation part, TargetIdentity identity, string name)
    {
        var member = part.Handle as GameObject;
        if (member == null || member.transform.parent == null)
            return null;
        var crossing = member.transform.parent.gameObject;
        var at = NativeInventory.MapPosition(crossing.transform);
        var turn = crossing.transform.rotation;
        return new SceneObservation(
            crossing,
            identity,
            FamilyId.CrossingObject,
            crossing.activeInHierarchy,
            new double[] { at.x, at.y, at.z },
            new double[] { turn.x, turn.y, turn.z, turn.w },
            Array.Empty<ObservedBinding>(),
            Array.Empty<string>(),
            Array.Empty<string>(),
            null,
            new SceneObservationDetails { DisplayName = name }
        );
    }

    internal static IReadOnlyList<SceneObservation> PartsOfCopy(
        SceneObservation source,
        bool crossing,
        IReadOnlyList<SceneObservation> entries
    )
    {
        var root = source.Handle as GameObject;
        if (root == null)
            return Array.Empty<SceneObservation>();
        var excluded = crossing ? ModObjectWorld.NotHeld(root) : new List<GameObject>();
        return entries
            .Where(entry =>
                entry.Handle is GameObject part
                && part != null
                && part != root
                && part.transform.IsChildOf(root.transform)
                && (!crossing || entry.FamilyId != FamilyId.TrackSpan)
                && !excluded.Any(left => left != null && part.transform.IsChildOf(left.transform))
            )
            .ToArray();
    }

    internal static Dictionary<CircuitKey, string> CircuitNames(
        IEnumerable<(CircuitKey Key, object? Island)> circuits
    ) =>
        ReferenceReadout.NativeCircuits(
            circuits
                .Select(circuit =>
                {
                    var island = circuit.Island as Component;
                    return (circuit.Key, island == null ? null : PathOf(island));
                })
                .ToArray()
        );

    static string PathOf(Component component) =>
        component.gameObject.scene.name + "/" + SceneHierarchy.PathOf(component.transform);

    internal static (SceneObservation? Entry, string? Name, string? Path, string? Id)[] CoverageSpans(
        IReadOnlyList<(object? Handle, string? Id)> spans,
        IReadOnlyList<SceneObservation> entries
    ) =>
        spans
            .Select<(object? Handle, string? Id), (SceneObservation? Entry, string? Name, string? Path, string? Id)>(
                span =>
                {
                    var component = span.Handle as Component;
                    if (component == null)
                        return (null, null, null, span.Id);
                    var entry = entries.FirstOrDefault(e =>
                        ReferenceEquals(e.Handle, component.gameObject) && e.FamilyId == FamilyId.TrackSpan
                    );
                    return (
                        entry,
                        entry == null ? component.name : InventoryPresentationState.Name(entry),
                        PathOf(component),
                        span.Id
                    );
                }
            )
            .ToArray();
}
