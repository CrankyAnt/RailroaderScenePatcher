// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Helpers;
using Model.Database;
using Model.Ops;
using RailroaderScenePatcher.Core.Scene;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Railroader;

sealed class ClassificationEvidence : ISceneEvidence
{
    const float TrackStep = 2f;
    const int SegmentsPerStep = 250;
    readonly Func<IHierarchyNode, Transform?> transformOf;
    readonly Func<Transform, Matrix4x4> unpatchedMapPose;
    readonly Dictionary<Transform, SceneBox?> boxes = new Dictionary<Transform, SceneBox?>();
    readonly object? manager = Map.Runtime.MapManager.Instance,
        graph = Graph.Shared;
    IReadOnlyList<SpanEvidence> spans = Array.Empty<SpanEvidence>();
    readonly List<TrackEvidence> track = new List<TrackEvidence>();
    IEnumerator<object?>? reading;
    public IReadOnlyList<SpanEvidence> Spans
    {
        get
        {
            Finish();
            return spans;
        }
    }
    public IReadOnlyList<TrackEvidence> Track
    {
        get
        {
            Finish();
            return track;
        }
    }
    internal bool Current =>
        ReferenceEquals(manager, Map.Runtime.MapManager.Instance) && ReferenceEquals(graph, Graph.Shared);

    public ClassificationEvidence(
        Func<IHierarchyNode, Transform?> transformOf,
        Func<Transform, Matrix4x4> unpatchedMapPose,
        bool inSteps = false
    )
    {
        this.transformOf = transformOf ?? throw new ArgumentNullException(nameof(transformOf));
        this.unpatchedMapPose = unpatchedMapPose ?? throw new ArgumentNullException(nameof(unpatchedMapPose));
        reading = Reading().GetEnumerator();
        if (!inSteps)
            Finish();
    }

    internal IEnumerable<object?> Steps()
    {
        while (reading != null && reading.MoveNext())
            yield return null;
        reading = null;
    }

    void Finish()
    {
        while (reading != null && reading.MoveNext()) { }
        reading = null;
    }

    IEnumerable<object?> Reading()
    {
        spans = ReadSpans();
        yield return null;
        var segments = TrackGraphAccess.SegmentsLookup()?.Values.OfType<TrackSegment>().ToArray()
            ?? Array.Empty<TrackSegment>();
        for (var i = 0; i < segments.Length; i++)
        {
            var segment = segments[i];
            Read(() => track.Add(new TrackEvidence(Sample(segment, TrackStep))));
            if ((i + 1) % SegmentsPerStep == 0 && i + 1 < segments.Length)
                yield return null;
        }
    }

    public SceneBox? BoxOf(IHierarchyNode node)
    {
        var at = transformOf(node);
        if (at == null)
            return null;
        if (boxes.TryGetValue(at, out var known))
            return known;
        SceneBox? box = null;
        var toMap = unpatchedMapPose(at);
        var filter = at.GetComponent<MeshFilter>();
        var renderer = at.GetComponent<Renderer>();
        if (
            filter != null
            && filter.sharedMesh != null
            && !(renderer != null && renderer.isPartOfStaticBatch)
            && !filter.sharedMesh.name.StartsWith("Combined Mesh", StringComparison.Ordinal)
        )
            box = Box(toMap, filter.sharedMesh.bounds);
        foreach (var collider in at.GetComponents<Collider>())
        {
            if (collider is BoxCollider cube)
                box = Union(box, Box(toMap, new Bounds(cube.center, cube.size)));
            else if (collider is MeshCollider mesh && mesh.sharedMesh != null)
                box = Union(box, Box(toMap, mesh.sharedMesh.bounds));
            else if (collider is SphereCollider sphere)
                box = Union(box, Box(toMap, new Bounds(sphere.center, Vector3.one * 2 * sphere.radius)));
            else if (collider is CapsuleCollider capsule)
            {
                var size = Vector3.one * 2 * capsule.radius;
                size[capsule.direction] = Math.Max(capsule.height, 2 * capsule.radius);
                box = Union(box, Box(toMap, new Bounds(capsule.center, size)));
            }
        }
        return boxes[at] = box;
    }

    public IReadOnlyList<string>? PropTags(IHierarchyNode node)
    {
        var at = transformOf(node);
        var prop = at == null ? null : at.GetComponent<PropInstance>();
        if (prop == null || String.IsNullOrEmpty(prop.identifier))
            return null;
        var library = AssetPackManager.Shared;
        return
            library != null
            && library.TryGetDefinitionInfo(
                prop.identifier,
                out Model.Definition.TypedContainerItem<Model.Definition.Data.PropDefinition> info
            )
            ? (IReadOnlyList<string>?)info.Metadata?.Tags ?? Array.Empty<string>()
            : Array.Empty<string>();
    }

    static IReadOnlyList<SpanEvidence> ReadSpans()
    {
        var ops = OpsController.Shared;
        if (ops == null)
            return Array.Empty<SpanEvidence>();
        var found = new List<SpanEvidence>();
        foreach (var industry in ops.AllIndustries ?? Array.Empty<Industry>())
        foreach (var component in industry?.Components ?? Enumerable.Empty<IndustryComponent>())
        {
            if (component == null)
                continue;
            foreach (var span in component.TrackSpans ?? Enumerable.Empty<TrackSpan>())
                Add(found, component.GetType().Name, span);
        }
        foreach (var stop in ops.AllPassengerStops ?? Array.Empty<PassengerStop>())
        foreach (var span in stop?.Spans ?? Enumerable.Empty<TrackSpan>())
            Add(found, "PassengerStop", span);
        return found;
    }

    static void Add(List<SpanEvidence> found, string kind, TrackSpan? span)
    {
        if (span != null)
            Read(() =>
                found.Add(
                    new SpanEvidence(kind, span.GetPoints().Select(p => new double[] { p.x, p.y, p.z }).ToArray())
                )
            );
    }

    static void Read(Action read)
    {
        try
        {
            read();
        }
        catch (Exception) { }
    }

    static double[][] Sample(TrackSegment segment, float step)
    {
        var c = segment.Curve;
        var length = Vector3.Distance(c.P0, c.P1) + Vector3.Distance(c.P1, c.P2) + Vector3.Distance(c.P2, c.P3);
        var count = Math.Max(2, (int)(length / step) + 1);
        var points = new double[count + 1][];
        for (var i = 0; i <= count; i++)
        {
            float t = (float)i / count,
                u = 1 - t;
            var p = u * u * u * c.P0 + 3 * u * u * t * c.P1 + 3 * u * t * t * c.P2 + t * t * t * c.P3;
            points[i] = new double[] { p.x, p.y, p.z };
        }
        return points;
    }

    static SceneBox? Box(Matrix4x4 toWorld, Bounds local)
    {
        SceneBox? box = null;
        for (var i = 0; i < 8; i++)
        {
            var corner = toWorld.MultiplyPoint3x4(
                local.center
                    + Vector3.Scale(
                        local.extents,
                        new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1)
                    )
            );
            box = Union(
                box,
                new SceneBox(
                    new double[] { corner.x, corner.y, corner.z },
                    new double[] { corner.x, corner.y, corner.z }
                )
            );
        }
        return box;
    }

    static SceneBox? Union(SceneBox? a, SceneBox? b) =>
        a == null ? b
        : b == null ? a
        : new SceneBox(a.Min.Zip(b.Min, Math.Min).ToArray(), a.Max.Zip(b.Max, Math.Max).ToArray());
}
