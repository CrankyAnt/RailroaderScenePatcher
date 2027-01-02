// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using Core;
using Helpers;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.World;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Families.Crossings;

internal sealed class CrossingPadWorld : TrackMarkerFamily, ICrossingPadWorld
{
    sealed class Record
    {
        internal Record(PadShape shape, TrackLocation? source, double[] origin, double length)
        {
            Shape = shape;
            Source = source;
            Origin = origin;
            Length = length;
        }

        internal PadShape Shape { get; }
        internal TrackLocation? Source { get; }
        internal double[] Origin { get; }
        internal double Length { get; }
        internal string? Curves,
            CurveToken;
    }

    sealed class Seen
    {
        internal Seen(Renderer[] renderers, PadShape shape)
        {
            Renderers = renderers;
            Shape = shape;
        }

        internal Renderer[] Renderers { get; }
        internal PadShape Shape { get; }
    }

    readonly ConditionalWeakTable<TrackCurveMeshBuilder, Seen> shapes =
        new ConditionalWeakTable<TrackCurveMeshBuilder, Seen>();
    readonly ConditionalWeakTable<TrackCurveMeshBuilder, Record> records =
        new ConditionalWeakTable<TrackCurveMeshBuilder, Record>();
    readonly bool prepared;
    internal const string EditingUnavailable = "You can't edit crossing pads";

    public override FamilyId FamilyId => FamilyId.CrossingPad;
    public override bool RegisterEarly => false;
    public override bool MovesGroundMasks => true;
    public override bool IsCrossingPad => true;

    internal CrossingPadWorld()
        : this(checkPrerequisites: true) { }

    CrossingPadWorld(bool checkPrerequisites)
        : base(checkPrerequisites)
    {
        if (!checkPrerequisites)
            return;
        CrossingAccess.RequirePadBuilderMembers();
        CullingAccess.RequireManagerQueue();
        prepared = true;
    }

    internal static new CrossingPadWorld Descriptor() => new CrossingPadWorld(checkPrerequisites: false);

    public override SceneTargetHandler CreateHandler(FamilyRegistrationContext context)
    {
        var pads = new CrossingPadWorld { KnownReferrers = context.KnownReferrers };
        var modWorld =
            context.Capabilities.ModObjectWorld as ModObjectWorld
            ?? throw new InvalidOperationException(ModObjects.Unavailable);
        var handler = new CrossingPadScene(pads, Capability.Unchecked, context.GroundMasks);
        modWorld.PadWorld = pads;
        return handler;
    }

    public override void Observe(Component target, FamilyObservationContext context, FamilyObservationDetails details)
    {
        var go = target.gameObject;
        details.Dependencies.Add(HierarchyDependencies.GeneratedPad);
        details.OriginalPadMarkerId = TargetKeyCache.Known(go)?.MarkerId;
        ObserveMarkerRefusal(
            go,
            context,
            details,
            EditingUnavailable,
            ObjectOperations.PadOperations,
            (g, refs, setups) => PadRefusal(g, refs, setups)
        );
    }

    public override void ObserveAfterSharedPath(
        GameObject target,
        string structure,
        Action<Action> read,
        FamilyObservationDetails details
    )
    {
        if (structure != Structure)
            return;
        read(() =>
        {
            var builder = target.GetComponent<TrackCurveMeshBuilder>();
            if (
                builder != null
                && CrossingAccess.Width(builder) is float length
                && length > 0
                && !Single.IsInfinity(length)
            )
                details.PadLength = length;
        });
    }

    protected override bool Belongs(GameObject g) => g.GetComponent<TrackCurveMeshBuilder>() != null;

    public override string? PatternProblem(object target) =>
        PadProblem(target as GameObject, CurrentReferrers(), SetupHolders());

    public override string? PlacementProblem(object target) => PadProblem(target as GameObject, null, null, true);

    internal static bool IsPadType(TrackMarkerType type) => type is TrackMarkerType.Crossing or TrackMarkerType.Generic;

    internal static Refusal? PadRefusal(
        GameObject? go,
        ReferenceScan? references,
        HolderIndex? setups,
        bool placementOnly = false
    )
    {
        if (!Loaded(go))
            return new Refusal(RefusalCode.Scene, "The crossing pad's scene isn't loaded");
        var markers = go.GetComponents<TrackMarker>();
        if (markers.Length != 1)
            return new Refusal(
                RefusalCode.Structure,
                markers.Length == 0 ? "The object has no track marker" : "The object has several track markers"
            );
        if (SceneHierarchy.MissingScript(go))
            return new Refusal(RefusalCode.Structure, "The pad object is missing a script");
        var builders = go.GetComponents<TrackCurveMeshBuilder>();
        if (builders.Length != 1)
            return new Refusal(
                RefusalCode.Structure,
                builders.Length == 0
                    ? "The object has no crossing-pad builder"
                    : "The object has several crossing-pad builders"
            );
        if (go.GetComponent<MilePost>() != null)
            return new Refusal(RefusalCode.OnMilepost, "Edit this object as a milepost");
        var m = markers[0];
        if (!IsPadType(m.type))
            return new Refusal(
                RefusalCode.Structure,
                "The patcher can edit pad markers of type Crossing or Generic. This marker is " + m.type
            );
        if (CrossingAccess.MeshContainer(builders[0]) == null || CrossingAccess.MeshProfile(builders[0]) == null)
            return new Refusal(
                RefusalCode.Structure,
                "The game can't build the crossing pad without its mesh container and mesh profile"
            );
        return ConsumersRefusal(
            go,
            m,
            references,
            setups,
            (owner, field) =>
                owner is Component c
                && c.gameObject == go
                && (
                    (c is TrackRelativePosition && field == "_marker")
                    || (c is TrackCurveMeshBuilder && field == "_marker")
                ),
            placementOnly,
            groupActivityRefusal: "The track group switches this crossing pad on and off. The patcher can't edit this pad"
        );
    }

    internal static string? PadProblem(
        GameObject? go,
        ReferenceScan? references,
        HolderIndex? setups,
        bool placementOnly = false
    ) => PadRefusal(go, references, setups, placementOnly)?.Detail;

    static TrackCurveMeshBuilder Builder(object target)
    {
        var builder = ((GameObject)target).GetComponent<TrackCurveMeshBuilder>();
        if (builder == null)
            throw new InvalidOperationException("The object no longer has a crossing-pad builder");
        return builder;
    }

    internal IPadBindingPreview Preview(object target)
    {
        if (!prepared)
            throw new InvalidOperationException(EditingUnavailable);
        return new DragPreview(Builder(target));
    }

    static bool BeyondSegment(ArgumentException failure) => failure.Message.Contains("is greater than length");

    sealed class DragPreview : IPadBindingPreview
    {
        readonly TrackCurveMeshBuilder builder;
        readonly Transform container;
        readonly GameObject temporary;
        readonly Renderer[]? originalRenderers;
        readonly (Renderer Renderer, bool ForceOff)[] visibility;
        readonly Vector3 center;
        readonly float radius;
        Mesh? previewMesh;

        internal DragPreview(TrackCurveMeshBuilder builder)
        {
            this.builder = builder;
            CrossingAccess.RequirePadPreviewMembers();
            var meshContainer = CrossingAccess.MeshContainer(builder);
            if (meshContainer == null)
                throw new InvalidOperationException("The pad builder has no mesh container.");
            container = meshContainer;
            originalRenderers = CrossingAccess.Renderers(builder);
            visibility = container
                .GetComponentsInChildren<Renderer>(true)
                .Select(r => (r, r.forceRenderingOff))
                .ToArray();
            center = CrossingAccess.BoundsCenterLocal(builder);
            radius = CrossingAccess.BoundsRadius(builder);
            temporary = new GameObject("CrankyAnt Scene Patcher pad preview") { hideFlags = HideFlags.HideAndDontSave };
            temporary.transform.SetParent(container, false);
        }

        public void Rebuild(TrackLocation location)
        {
            var graph = Track.Graph.Shared ?? throw new InvalidOperationException("The track graph is unavailable");
            var segment = graph.GetSegment(location.Segment);
            if (segment == null)
                throw new InvalidOperationException("The pad's track segment is unavailable");
            var trackPoint = new Location(segment, (float)location.Distance, TrackSegment.End.A).Clamped();
            var length = CrossingAccess.Width(builder);
            var previousMesh = previewMesh;
            previewMesh = null;
            try
            {
                var curves = CrossingAccess.GetCurvesFromLocation(trackPoint, length / 2);
                CrossingAccess.SetMeshContainer(builder, temporary.transform);
                CrossingAccess.GenerateCurves(builder, curves);
                var renderer = CrossingAccess.Renderers(builder)?.SingleOrDefault();
                previewMesh = MeshOf(renderer);
                if (previewMesh == null)
                    throw new InvalidOperationException("The game didn't generate the pad's geometry.");
                foreach (var item in visibility)
                    if (item.Renderer != null)
                        item.Renderer.forceRenderingOff = true;
                QueueCulling(builder);
            }
            catch (ArgumentException inner) when (BeyondSegment(inner))
            {
                throw new InvalidOperationException(PadDistance.CannotBuild(location, length), inner);
            }
            finally
            {
                if (previousMesh != null)
                    UnityEngine.Object.Destroy(previousMesh);
            }
        }

        public void Dispose()
        {
            try
            {
                if (builder != null)
                {
                    CrossingAccess.SetMeshContainer(builder, container);
                    CrossingAccess.SetRenderers(builder, originalRenderers);
                    CrossingAccess.SetBoundsCenterLocal(builder, center);
                    CrossingAccess.SetBoundsRadius(builder, radius);
                    var culling = CrossingAccess.CullingToken(builder);
                    if (culling != null && !culling.IsRemoved)
                        culling.UpdatePosition(builder.transform.position + center, radius);
                    QueueCulling(builder);
                }
            }
            finally
            {
                if (temporary != null)
                {
                    temporary.SetActive(false);
                    UnityEngine.Object.Destroy(temporary);
                }
                foreach (var item in visibility)
                    if (item.Renderer != null)
                        item.Renderer.forceRenderingOff = item.ForceOff;
                if (previewMesh != null)
                    UnityEngine.Object.Destroy(previewMesh);
            }
        }
    }

    public double PadLength(object target) => CrossingAccess.Width(Builder(target));

    public void SetPadLength(object target, double length) => CrossingAccess.SetWidth(Builder(target), (float)length);

    public void CheckPadLength(TrackLocation at, double length)
    {
        var graph = Track.Graph.Shared ?? throw new InvalidOperationException("The track graph is unavailable");
        var segment = graph.GetSegment(at.Segment);
        var end = at.End == "a" ? TrackSegment.End.A : TrackSegment.End.B;
        var location = new Location(segment, (float)at.Distance, end).Clamped();
        const float endTolerance = 0.001f;
        var half = Math.Max(0, (float)length / 2 - endTolerance);
        try
        {
            graph.Current.LocationByMoving(location, -half);
            graph.Current.LocationByMoving(location, half);
        }
        catch (EndOfTrack)
        {
            throw new InvalidPatchDefinitionException(
                "The pad would extend past the end of the track. Enter a shorter length."
            );
        }
    }

    public PadGeometry Geometry(object target)
    {
        var builder = Builder(target);
        var shape = Shape(builder);
        Record? record = null;
        if (shape != null && records.TryGetValue(builder, out var known) && known.Shape.Matches(shape))
            record = known;
        return new PadGeometry(
            shape,
            record?.Source,
            record?.Origin,
            CullingAligned(builder),
            record?.Curves,
            record?.CurveToken,
            record?.Length,
            CrossingAccess.Renderers(builder) == null
        );
    }

    PadShape? Shape(TrackCurveMeshBuilder builder)
    {
        var generated = CrossingAccess.Renderers(builder);
        if (generated == null || generated.Length == 0)
            return null;
        if (
            shapes.TryGetValue(builder, out var seen)
            && ReferenceEquals(seen.Renderers, generated)
            && generated.All(r => r != null)
        )
            return seen.Shape;
        var shape = Read(generated);
        shapes.Remove(builder);
        shapes.Add(builder, new Seen(generated, shape));
        return shape;
    }

    PadShape Read(Renderer[] generated) =>
        new PadShape(
            generated.Select(renderer =>
            {
                if (renderer == null)
                    throw new InvalidOperationException("A generated pad renderer is missing");
                var mesh = MeshOf(renderer);
                if (mesh == null)
                    throw new InvalidOperationException("A generated pad renderer has no mesh");
                if (!mesh.isReadable)
                    throw new InvalidOperationException(
                        "The patcher can't verify the pad's geometry because it can't read the generated mesh"
                    );
                return (
                    (IReadOnlyList<double>)Position(renderer.gameObject),
                    (IReadOnlyList<float>)mesh.vertices.SelectMany(v => new[] { v.x, v.y, v.z }).ToArray()
                );
            })
        );

    static Mesh? MeshOf(Renderer? renderer)
    {
        var filter = renderer != null ? renderer.GetComponent<MeshFilter>() : null;
        return filter != null ? filter.sharedMesh : null;
    }

    static string Millimetres(Vector3 v) =>
        String.Join(
            ",",
            new[] { v.x, v.y, v.z }.Select(x => Math.Round(x, 3).ToString("0.000", CultureInfo.InvariantCulture))
        );

    static void AppendCurve(StringBuilder text, BezierCurve curve)
    {
        text.Append(Millimetres(curve.P0))
            .Append(' ')
            .Append(Millimetres(curve.P1))
            .Append(' ')
            .Append(Millimetres(curve.P2))
            .Append(' ')
            .Append(Millimetres(curve.P3))
            .Append(' ')
            .Append(Millimetres(curve._up0))
            .Append(' ')
            .Append(Millimetres(curve._up3))
            .Append(' ');
    }

    static bool CullingAligned(TrackCurveMeshBuilder builder)
    {
        var current = CrossingAccess.CullingToken(builder);
        if (current == null || current.IsRemoved)
            return true;
        var index = current.Index;
        var all = CullingAccess.Spheres(current.Manager);
        if (all == null || index < 0 || index >= all.Length)
            return false;
        var expected = builder.transform.position + CrossingAccess.BoundsCenterLocal(builder);
        return (all[index].position - expected).magnitude <= 0.01f
            && Math.Abs(all[index].radius - CrossingAccess.BoundsRadius(builder)) <= 0.01f;
    }

    public string? SourceCurves(object target)
    {
        var location = ResolvedLocation(target);
        if (!location.HasValue || location.Value.segment == null)
            return null;
        var text = new StringBuilder();
        var builder = Builder(target);
        foreach (var curve in CrossingAccess.GetCurves(builder))
        {
            AppendCurve(text, curve);
            text.Append(';');
        }
        var result = text.ToString();
        if (records.TryGetValue(builder, out var record) && record.Curves == result)
            record.CurveToken = CurveToken(target);
        return result;
    }

    public string? CurveToken(object target)
    {
        var location = ResolvedLocation(target);
        if (!location.HasValue)
            return null;
        var start = location.Value.segment;
        if (start == null)
            return null;
        var builder = Builder(target);
        var reach = CrossingAccess.Width(builder) / 2 + 1f;
        var length = start.GetLength();
        var distance = location.Value.distance;
        var fromA = location.Value.end == TrackSegment.End.A ? distance : length - distance;
        var graph = Track.Graph.Shared ?? throw new InvalidOperationException("The track graph is unavailable");
        var text = new StringBuilder();
        var visited = new HashSet<TrackSegment>();
        Segment(start, text, visited);
        Reach(graph, start.a, reach - fromA, start, text, visited);
        Reach(graph, start.b, reach - (length - fromA), start, text, visited);
        return text.ToString();
    }

    static void Segment(TrackSegment segment, StringBuilder text, HashSet<TrackSegment> visited)
    {
        visited.Add(segment);
        text.Append(segment.id).Append('=');
        AppendCurve(text, segment.Curve);
        text.Append(';');
    }

    static void Reach(
        Graph graph,
        TrackNode? node,
        float remaining,
        TrackSegment from,
        StringBuilder text,
        HashSet<TrackSegment> visited
    )
    {
        if (node == null || remaining <= 0)
            return;
        var segments = graph.SegmentsConnectedTo(node).ToList();
        text.Append('[')
            .Append(node.id)
            .Append(':')
            .Append(String.Join(",", segments.Select(s => s == null ? "missing" : s.id)))
            .Append(']');
        foreach (var next in segments)
        {
            if (next == null || ReferenceEquals(next, from) || visited.Contains(next))
                continue;
            Segment(next, text, visited);
            Reach(graph, next.GetOtherNode(node), remaining - next.GetLength(), next, text, visited);
        }
    }

    public void Generate(object target)
    {
        var builder = Builder(target);
        try
        {
            builder.Generate();
        }
        catch (ArgumentException inner) when (BeyondSegment(inner))
        {
            var location = Location(target);
            if (location == null)
                throw new InvalidOperationException(
                    "The game can't build the pad at this track location. Move it along the track",
                    inner
                );
            var length = PadLength(target);
            throw new InvalidOperationException(PadDistance.CannotBuild(location, length), inner);
        }
        var current = CrossingAccess.Renderers(builder) ?? Array.Empty<Renderer>();
        DestroyMeshes(builder, mesh => !current.Any(renderer => renderer.transform == mesh));
        var shape = Shape(builder);
        records.Remove(builder);
        if (shape != null)
            records.Add(
                builder,
                new Record(shape, Location(target), Position(target), PadLength(target))
                {
                    Curves = SourceCurves(target),
                    CurveToken = CurveToken(target),
                }
            );
        QueueCulling(builder);
    }

    public void ClearGeometry(object target) => ClearMesh(Builder(target));

    internal static void ClearMesh(TrackCurveMeshBuilder builder)
    {
        DestroyMeshes(builder, _ => true);
        CrossingAccess.KeepWithoutMesh(builder);
    }

    static void DestroyMeshes(TrackCurveMeshBuilder builder, Func<Transform, bool> isOld)
    {
        var container = CrossingAccess.MeshContainer(builder);
        if (container == null)
            return;
        for (var index = container.childCount - 1; index >= 0; index--)
            if (container.GetChild(index) is var child && isOld(child))
                UnityEngine.Object.DestroyImmediate(child.gameObject);
    }

    static void QueueCulling(TrackCurveMeshBuilder builder) =>
        CullingAccess.QueueUpdate(CrossingAccess.CullingToken(builder));
}
