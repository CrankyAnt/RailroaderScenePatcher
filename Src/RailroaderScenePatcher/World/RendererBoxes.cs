// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using UnityEngine;
using static RailroaderScenePatcher.Session.SceneHierarchy;

namespace RailroaderScenePatcher.World;

enum OwnBoxSource
{
    None,
    MeshPoints,
    MeshBounds,
    BatchPoints,
    BatchNotReadable,
    BatchUnavailable,
}

sealed class RendererBoxes
{
    const int PartSize = 4096;
    const int KeptBatchPoints = 2000000;
    readonly ReadBudget budget;

    public RendererBoxes(ReadBudget budget)
    {
        this.budget = budget ?? throw new ArgumentNullException(nameof(budget));
    }

    sealed class FittedBox
    {
        public (int Points, Bounds Bounds) Stamp;
        public WorldPoint[]? LocalCorners;
        public OwnBoxSource Source;
        public PointsRead? Pending;
    }

    sealed class PointsRead
    {
        readonly Vector3[] points;
        readonly List<KeyValuePair<int, int>> ranges;
        readonly Matrix4x4 toSpace;
        int range,
            next;
        public readonly BoxAlongBuilder Builder;
        public Bounds? Reach;

        public PointsRead(
            Vector3[] points,
            List<KeyValuePair<int, int>> ranges,
            Matrix4x4 toSpace,
            BoxAlongBuilder builder
        )
        {
            this.points = points;
            this.ranges = ranges;
            this.toSpace = toSpace;
            Builder = builder;
        }

        public bool Done => range >= ranges.Count;

        public void Step(int count)
        {
            var part = new List<WorldPoint>(count);
            while (count > 0 && !Done)
            {
                var current = ranges[range];
                if (next < current.Key)
                    next = current.Key;
                var end = Math.Min(current.Value, next + count);
                for (; next < end; next++)
                {
                    var p = toSpace.MultiplyPoint3x4(points[next]);
                    part.Add(Point(p));
                    if (Reach.HasValue)
                    {
                        var b = Reach.Value;
                        b.Encapsulate(p);
                        Reach = b;
                    }
                    else
                        Reach = new Bounds(p, Vector3.zero);
                    count--;
                }
                if (next >= current.Value)
                {
                    range++;
                    next = 0;
                }
            }
            Builder.Add(part);
        }
    }

    readonly Dictionary<Mesh, FittedBox> meshes = new Dictionary<Mesh, FittedBox>();
    readonly Dictionary<Renderer, FittedBox> parts = new Dictionary<Renderer, FittedBox>();
    readonly Dictionary<Mesh, Vector3[]> batchPoints = new Dictionary<Mesh, Vector3[]>();
    readonly List<Mesh> batchOrder = new List<Mesh>();

    static bool unavailableSaid,
        notReadableSaid;

    static void Unavailable(Renderer renderer, string reason)
    {
        if (unavailableSaid)
            return;
        unavailableSaid = true;
        PatcherLog.Debug(
            "Combined scenery frame uses world-aligned bounds; part locations unavailable for "
                + SceneHierarchy.PathOf(renderer.transform)
                + ": "
                + reason
                + "."
        );
    }

    static void NotReadable(Renderer renderer, Mesh mesh)
    {
        if (notReadableSaid)
            return;
        notReadableSaid = true;
        PatcherLog.Debug(
            "Combined scenery frame uses world-aligned bounds; unreadable mesh "
                + mesh.name
                + " of "
                + SceneHierarchy.PathOf(renderer.transform)
                + "."
        );
    }

    static bool Expected(Exception e) =>
        e is UnityException || e is MissingReferenceException || e is ArgumentException || e is InvalidCastException;

    public bool Own(Renderer renderer, out WorldPoint[]? corners, out OwnBoxSource source)
    {
        corners = null;
        source = OwnBoxSource.None;
        if (renderer is MeshRenderer meshRenderer)
        {
            var filter = renderer.GetComponent<MeshFilter>();
            var mesh = filter != null ? filter.sharedMesh : null;
            if (renderer.isPartOfStaticBatch)
            {
                if (mesh == null)
                    return true;
                if (!parts.TryGetValue(renderer, out var part))
                {
                    if (!renderer.enabled || !renderer.gameObject.activeInHierarchy)
                        return true;
                    var started = StartPart(meshRenderer, mesh);
                    if (started == null)
                        return false;
                    parts[renderer] = part = started;
                }
                if (!Finish(part, renderer))
                    return false;
                source = part.Source;
                if (part.LocalCorners == null)
                    return true;
                corners = ToWorld(part.LocalCorners, renderer.transform.localToWorldMatrix);
                return true;
            }
            if (mesh != null)
            {
                var stamp = (mesh.vertexCount, mesh.bounds);
                if (!meshes.TryGetValue(mesh, out var entry) || entry.Stamp != stamp)
                {
                    var started = StartMesh(mesh, stamp);
                    if (started == null)
                        return false;
                    meshes[mesh] = entry = started;
                }
                if (!Finish(entry, null))
                    return false;
                if (entry.LocalCorners != null)
                {
                    corners = ToWorld(entry.LocalCorners, renderer.localToWorldMatrix);
                    source = OwnBoxSource.MeshPoints;
                    return true;
                }
            }
        }
        if (LocalBox(renderer, out var local, out var matrix))
        {
            corners = ToWorld(WorldSelectionOverlay.BoxCorners(local), matrix);
            source = OwnBoxSource.MeshBounds;
        }
        return true;
    }

    FittedBox? StartMesh(Mesh mesh, (int Points, Bounds Bounds) stamp)
    {
        var entry = new FittedBox { Stamp = stamp };
        try
        {
            if (!mesh.isReadable || mesh.vertexCount == 0)
                return entry;
            if (budget.Spent > 0)
                return null;
            var points = budget.Read(() => mesh.vertices);
            entry.Pending = new PointsRead(
                points,
                new List<KeyValuePair<int, int>> { new KeyValuePair<int, int>(0, points.Length) },
                Matrix4x4.identity,
                new BoxAlongBuilder(WorldBasis.World)
            );
        }
        catch (Exception e) when (Expected(e))
        {
            entry.Pending = null;
        }
        return entry;
    }

    FittedBox? StartPart(MeshRenderer renderer, Mesh combined)
    {
        var part = new FittedBox();
        if (!RendererAccess.CanReadStaticBatchRoot(out var missing))
        {
            Unavailable(renderer, missing);
            part.Source = OwnBoxSource.BatchUnavailable;
            return part;
        }
        try
        {
            if (!combined.isReadable)
            {
                NotReadable(renderer, combined);
                part.Source = OwnBoxSource.BatchNotReadable;
                return part;
            }
            if (!batchPoints.TryGetValue(combined, out var points))
            {
                if (budget.Spent > 0)
                    return null;
                batchPoints[combined] = points = budget.Read(() => combined.vertices);
                batchOrder.Add(combined);
                LetGoOfOldBatches();
            }
            var first = renderer.subMeshStartIndex;
            if (!RendererAccess.TryStaticBatchRoot(renderer, out var root, out var failure))
            {
                Unavailable(renderer, failure);
                part.Source = OwnBoxSource.BatchUnavailable;
                return part;
            }
            var ranges = new List<KeyValuePair<int, int>>();
            for (int sub = first; sub < first + renderer.sharedMaterials.Length && sub < combined.subMeshCount; sub++)
            {
                var range = combined.GetSubMesh(sub);
                ranges.Add(
                    new KeyValuePair<int, int>(
                        range.firstVertex,
                        Math.Min(points.Length, range.firstVertex + range.vertexCount)
                    )
                );
            }
            part.Source = OwnBoxSource.BatchPoints;
            part.Pending = new PointsRead(
                points,
                ranges,
                root != null ? root.localToWorldMatrix : Matrix4x4.identity,
                new BoxAlongBuilder(WorldSelectionOverlay.Basis(renderer.transform))
            );
        }
        catch (Exception e) when (Expected(e))
        {
            part.Source = OwnBoxSource.BatchUnavailable;
            part.Pending = null;
        }
        return part;
    }

    bool Finish(FittedBox entry, Renderer? part)
    {
        var read = entry.Pending;
        if (read == null)
            return true;
        try
        {
            while (!read.Done)
            {
                if (budget.Exhausted)
                    return false;
                budget.Read(() =>
                {
                    read.Step(PartSize);
                    return true;
                });
            }
            var box = read.Builder.Box;
            entry.Pending = null;
            if (box == null)
            {
                entry.LocalCorners = null;
                return true;
            }
            if (part == null)
            {
                entry.LocalCorners = box;
                return true;
            }
            var shift = read.Reach.HasValue ? part.bounds.center - read.Reach.Value.center : Vector3.zero;
            entry.LocalCorners = ToWorld(
                box.Select(p => new WorldPoint(p.X + shift.x, p.Y + shift.y, p.Z + shift.z)).ToArray(),
                part.transform.worldToLocalMatrix
            );
        }
        catch (Exception e) when (Expected(e))
        {
            entry.Pending = null;
            entry.LocalCorners = null;
            if (part != null)
                entry.Source = OwnBoxSource.BatchUnavailable;
        }
        return true;
    }

    void LetGoOfOldBatches()
    {
        var total = batchPoints.Values.Sum(p => (long)p.Length);
        while (total > KeptBatchPoints && batchOrder.Count > 1)
        {
            var oldest = batchOrder[0];
            batchOrder.RemoveAt(0);
            if (batchPoints.TryGetValue(oldest, out var points))
            {
                total -= points.Length;
                batchPoints.Remove(oldest);
            }
        }
    }

    static WorldPoint[] ToWorld(WorldPoint[] corners, Matrix4x4 matrix)
    {
        var world = new WorldPoint[corners.Length];
        for (var i = 0; i < world.Length; i++)
        {
            var p = corners[i];
            var q = matrix.MultiplyPoint3x4(Vector(p));
            world[i] = Point(q);
        }
        return world;
    }

    static bool LocalBox(Renderer renderer, out Bounds local, out Matrix4x4 matrix)
    {
        local = default;
        matrix = renderer.localToWorldMatrix;
        if (renderer is SkinnedMeshRenderer skinned)
        {
            local = skinned.localBounds;
            matrix = (skinned.rootBone != null ? skinned.rootBone : skinned.transform).localToWorldMatrix;
            return true;
        }
        if (renderer.isPartOfStaticBatch)
            return false;
        var filter = renderer.GetComponent<MeshFilter>();
        if (filter != null && filter.sharedMesh != null)
        {
            local = filter.sharedMesh.bounds;
            return true;
        }
        if (renderer.enabled && renderer.gameObject.activeInHierarchy)
        {
            local = renderer.localBounds;
            return true;
        }
        return false;
    }

    public static string Describe(OwnBoxSource source)
    {
        switch (source)
        {
            case OwnBoxSource.MeshPoints:
                return "fitted to the points that define this part's shape";
            case OwnBoxSource.MeshBounds:
                return "taken from this part's shape bounds";
            case OwnBoxSource.BatchPoints:
                return "fitted to this part's points in the combined drawing data";
            case OwnBoxSource.BatchNotReadable:
                return "taken from the game's world-aligned box because the combined drawing data can't be read";
            case OwnBoxSource.BatchUnavailable:
                return "taken from the game's world-aligned box because this part's location in the combined drawing data is unavailable";
            default:
                return "not available";
        }
    }

    public void Prune()
    {
        foreach (var gone in meshes.Keys.Where(key => key == null).ToArray())
            meshes.Remove(gone);
        foreach (var gone in parts.Keys.Where(key => key == null).ToArray())
            parts.Remove(gone);
        foreach (var gone in batchPoints.Keys.Where(key => key == null).ToArray())
        {
            batchPoints.Remove(gone);
            batchOrder.Remove(gone);
        }
    }

    public void Clear()
    {
        meshes.Clear();
        parts.Clear();
        batchPoints.Clear();
        batchOrder.Clear();
    }
}
