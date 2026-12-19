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
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Families.Crossings;

internal sealed class CrossingObjectWorld : ModFamily, ICrossingObjectWorld
{
    public override FamilyId FamilyId => FamilyId.CrossingObject;
    public override bool MovesGroundMasks => false;

    public override SceneTargetHandler CreateHandler(FamilyRegistrationContext context)
    {
        var whole =
            context.GroupWorld == null || context.GroupHolds == null
                ? null
                : new WholeMove(
                    new CrossingObjectGroupWorld(context.GroupWorld),
                    context.GroupHolds,
                    context.GroundMasks
                );
        var handler = new CrossingObjectScene(new CrossingObjectWorld(), Capability.Unchecked, whole);
        context.CrossingObjectScene = handler;
        return handler;
    }

    public override void Observe(Component target, FamilyObservationContext context, FamilyObservationDetails details)
    {
        var go = target.gameObject;
        details.Structure = Structure;
        details.Operations = ObjectOperations.CrossingObjectOperations;
        details.Category = SceneObjectCategories.GradeCrossing;
        details.SkipStandardSharedPathCheck = true;
        context.Read(() =>
        {
            if (SharesPath(go))
                details.PadMarkerId = PadMarkerId(go);
        });
    }

    public IEnumerable<string> MapIds => ModScenePatchFiles.MapIds();

    internal static IEnumerable<TrackMarker> PadMarkers(GameObject crossing)
    {
        for (var i = 0; i < crossing.transform.childCount; i++)
        {
            var child = crossing.transform.GetChild(i).gameObject;
            var held = child.GetComponent<TrackMarker>();
            if (held != null && child.GetComponent<TrackCurveMeshBuilder>() != null)
                yield return held;
        }
    }

    public IReadOnlyList<object> Find(string scene, string path) =>
        SceneHierarchy.LoadedAt(scene, path).Where(NativeSceneObjects.IsCrossingObject).Cast<object>().ToArray();

    internal static bool SharesPath(GameObject go) =>
        SceneHierarchy
            .LoadedAt(go.scene.name, SceneHierarchy.PathOf(go.transform))
            .Count(NativeSceneObjects.IsCrossingObject) > 1;

    internal static string? OriginalMarkerId(Component marker)
    {
        var key = TargetKeyCache.Of(marker);
        if (key != null)
            return key.MarkerId;
        return marker is TrackMarker held && held != null ? held.id : null;
    }

    internal static string? PadMarkerId(GameObject go) =>
        PadMarkers(go).Select(OriginalMarkerId).FirstOrDefault(id => !String.IsNullOrEmpty(id));

    internal static string[] CurrentPadMarkerIds(GameObject go) =>
        PadMarkers(go).Select(m => m.id).Where(id => !String.IsNullOrEmpty(id)).ToArray();

    internal static bool HasSeveralPads(GameObject go) => PadMarkers(go).Skip(1).Any();

    public IReadOnlyList<string> PadMarkerIds(object crossing) =>
        crossing is GameObject go && go != null
            ? PadMarkers(go).Select(OriginalMarkerId).OfType<string>().Where(id => id.Length != 0).ToArray()
            : Array.Empty<string>();

    public double[] Position(object crossing)
    {
        var go = (GameObject)crossing;
        return SceneHierarchy.Coordinates(
            SceneCoordinates.ToMap(go.transform.position, SceneCoordinates.MovesWithOrigin(go.transform))
        );
    }

    public double[] Rotation(object crossing) => SceneHierarchy.Coordinates(((GameObject)crossing).transform.rotation);

    public bool Active(object crossing) => ((GameObject)crossing).activeSelf;
}

internal sealed class CrossingObjectGroupWorld : GroupWorldAdapter
{
    internal CrossingObjectGroupWorld(GroupWorld groups)
        : base(groups) { }

    protected override GameObject RequireGroup(object group)
    {
        if (!(group is GameObject root) || root == null)
            throw new InvalidOperationException("The crossing object no longer exists");
        return root;
    }

    public override GroupObservation Observe(object group)
    {
        var root = RequireGroup(group);
        return GroupWorld.Observe(root, root, null);
    }

    public override void SetActive(object group, bool active) =>
        throw new InvalidOperationException(CrossingObjectScene.NoActivity);

    public override IReadOnlyList<object> Stays(object group) =>
        GroupMarkingGeometry.StayingTrackObjects(RequireGroup(group), includeSpans: false);
}
