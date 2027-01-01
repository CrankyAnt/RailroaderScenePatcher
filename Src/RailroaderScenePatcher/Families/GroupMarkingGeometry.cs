// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Helpers;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families.Crossings;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.World;
using Scenery;
using Track;
using UnityEngine;
using static RailroaderScenePatcher.Session.SceneHierarchy;

namespace RailroaderScenePatcher.Families;

internal static class GroupMarkingGeometry
{
    internal static IReadOnlyList<GameObject> StaysBelowCrossing(
        GameObject crossing,
        bool includeSpans,
        TrackPlacedObjects? trackPlaced
    )
    {
        var found = new List<GameObject>();
        foreach (var marker in crossing.GetComponentsInChildren<TrackMarker>(true))
            if (marker != null && marker.gameObject != crossing)
                found.Add(marker.gameObject);
        if (includeSpans)
            foreach (var span in crossing.GetComponentsInChildren<TrackSpan>(true))
                if (span != null && span.gameObject != crossing)
                    found.Add(span.gameObject);
        return found.Distinct().Except(WhistleSignsMovingAlong(crossing, trackPlaced)).ToArray();
    }

    static IEnumerable<GameObject> WhistleSignsMovingAlong(GameObject crossing, TrackPlacedObjects? trackPlaced) =>
        ModObjectWorld.IsModObject(crossing)
            ? crossing
                .GetComponentsInChildren<TrackMarker>(true)
                .Select(marker => marker.gameObject)
                .Where(marker => trackPlaced?.Contains(marker) != true && ModObjectWorld.CrossingOfSign(marker) != null)
            : Array.Empty<GameObject>();

    static IEnumerable<GameObject> OutsideCrossingFrame(
        GameObject crossing,
        bool includeSpans,
        TrackPlacedObjects trackPlaced
    ) => StaysBelowCrossing(crossing, includeSpans, trackPlaced).Concat(WhistleSignsMovingAlong(crossing, trackPlaced));

    internal static bool Supports(TargetIdentity identity) =>
        identity != null
        && (
            identity.Structure == SceneObjects.Structure
            || identity.Structure == CrossingCoverageScene.Structure
            || identity.Structure == CrossingObjectScene.Structure
        );

    internal static ObjectMarkingGroupPiece? Read(
        GameObject? root,
        TargetIdentity identity,
        TrackPlacedObjects trackPlaced
    )
    {
        if (root == null || !Supports(identity))
            return null;
        var ordinary = identity.Structure == SceneObjects.Structure;
        var crossing = identity.Structure == CrossingCoverageScene.Structure;
        var members = NativeSceneObjects.RangeParts(root);
        if (
            ordinary
            && !members.Any(part =>
                part != null
                && !NativeSceneObjects.SeparateFrom(root.transform, part.transform)
                && !trackPlaced.Contains(part)
            )
        )
            return null;

        var frame = root.transform;
        var outside = ordinary ? null : new HashSet<GameObject>(OutsideCrossingFrame(root, crossing, trackPlaced));
        bool InFrame(Transform part)
        {
            if (Transient(part, frame) || NativeSceneObjects.SeparateFrom(frame, part))
                return false;
            for (var t = part; t != null && t != frame; t = t.parent)
                if (
                    outside?.Contains(t.gameObject) == true
                    || trackPlaced.Contains(t.gameObject)
                    || t.GetComponent<TrackCurveMeshBuilder>() != null
                    || t.GetComponent<TrackSpan>() != null
                )
                    return false;
            return true;
        }
        var toLocal = Quaternion.Inverse(frame.rotation);
        var origin = frame.position;
        WorldPoint Local(Vector3 point) => Point(toLocal * (point - origin));
        bool Animated(Transform part) =>
            NativeSceneObjects.Animated(part, frame) || crossing && CrossingEquipmentWorld.AnimatedPart(part, frame);

        var parts = new List<(WorldPoint Position, IReadOnlyList<WorldPoint>? Bounds, bool Moves)>();
        var hasBounds = new HashSet<Transform>();
        void Add(Transform part, IReadOnlyList<WorldPoint>? bounds)
        {
            parts.Add((Local(part.position), bounds, true));
            for (var t = part; t != null && hasBounds.Add(t) && t != frame; t = t.parent) { }
        }
        foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
        {
            if (
                renderer == null
                || !SceneHierarchy.GivesPresence(renderer)
                || !InFrame(renderer.transform)
                || Animated(renderer.transform)
            )
                continue;
            Add(renderer.transform, MeshBounds(renderer, Local));
        }
        foreach (var component in root.GetComponentsInChildren<BulkScenery>(true))
        {
            if (
                component == null
                || (!(component is Pile) && !(component is LogPond))
                || !InFrame(component.transform)
                || Animated(component.transform)
            )
                continue;
            Add(
                component.transform,
                WorldSelectionOverlay.PileBox(component)?.Select(point => Local(Vector(point))).ToArray()
            );
        }
        foreach (var member in members)
            if (member != null && !hasBounds.Contains(member.transform) && InFrame(member.transform))
                parts.Add((Local(member.transform.position), null, true));

        return ObjectMarkingGeometry.MovingGroupPiece(parts);
    }

    static bool Transient(Transform part, Transform frame)
    {
        var transient = false;
        for (var t = part; t != null && t != frame; t = t.parent)
        {
            if (SceneryAccess.IsPropModel(t))
            {
                transient = false;
                continue;
            }
            if ((t.gameObject.hideFlags & HideFlags.DontSave) != 0)
                transient = true;
        }
        return transient;
    }

    internal sealed class KeptPiece
    {
        readonly PropInstance[] props;
        readonly int models;

        internal KeptPiece(GameObject? root, Func<ObjectMarkingGroupPiece?> read)
        {
            props = root == null ? Array.Empty<PropInstance>() : root.GetComponentsInChildren<PropInstance>(true);
            Piece = read();
            models = SceneryAccess.LoadedPropModels(props);
        }

        internal ObjectMarkingGroupPiece? Piece { get; }
        internal bool Current => models == SceneryAccess.LoadedPropModels(props);
    }

    static WorldPoint[]? MeshBounds(Renderer renderer, Func<Vector3, WorldPoint> local)
    {
        if (renderer.isPartOfStaticBatch)
            return null;
        Mesh? mesh;
        if (renderer is SkinnedMeshRenderer skinned)
            mesh = skinned.sharedMesh;
        else
        {
            var filter = renderer.GetComponent<MeshFilter>();
            mesh = filter != null ? filter.sharedMesh : null;
        }
        if (mesh == null)
            return null;
        var matrix = renderer.transform.localToWorldMatrix;
        return WorldSelectionOverlay
            .BoxCorners(mesh.bounds)
            .Select(point => local(matrix.MultiplyPoint3x4(Vector(point))))
            .ToArray();
    }

    internal static ObjectMarkingGroupPiece InScene(ObjectMarkingGroupPiece piece, Transform root, Vector3 origin)
    {
        var rotation = root.rotation;
        var position = SceneCoordinates.ToScene(SceneCoordinates.MapPosition(root), origin);
        return piece.InWorld(point => Point(position + rotation * Vector(point)));
    }
}
