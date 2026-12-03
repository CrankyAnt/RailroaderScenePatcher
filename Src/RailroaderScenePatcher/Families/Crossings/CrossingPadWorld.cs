// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System;
using Core;
using Helpers;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.World;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Families.Crossings {
    // The crossing-pad pattern: a track marker whose colocated Track.TrackCurveMeshBuilder generates the pad mesh from
    // the marker location. The builder generates once, when its culling sphere first becomes visible or near, and
    // never again on its own: a rebinding leaves the old mesh in place until Generate runs. Generate reads the marker's
    // graph curves, replaces the mesh container's children, offsets the mesh by the pad's map position and moves the
    // culling sphere to the new bounds. The new renderer starts enabled; queuing the culling token lets the native
    // culling recompute its visibility on the next update.
    internal sealed class CrossingPadWorld : TrackMarkerWorld, ICrossingPadWorld {
        // What the adapter generated each builder from, valid while the builder still holds that geometry.
        sealed class Record { internal string Signature, Curves, CurveToken; internal TrackLocation Source; internal double[] Origin; internal double Length; }
        // The signature of the renderer array a builder last held. Generation always assigns a new array, so the same array
        // holds the same meshes and the signature is not computed again.
        sealed class Seen { internal Renderer[] Renderers; internal string Signature; }
        readonly ConditionalWeakTable<TrackCurveMeshBuilder, Seen> signatures = new ConditionalWeakTable<TrackCurveMeshBuilder, Seen>();
        readonly ConditionalWeakTable<TrackCurveMeshBuilder, Record> records = new ConditionalWeakTable<TrackCurveMeshBuilder, Record>();

        public override FamilyId FamilyId => FamilyId.CrossingPad;
        public override string Structure => CrossingPadScene.Structure;
        public override string UnavailableLogPrefix => "The patcher couldn't prepare to change crossing pads: ";
        public override bool RegisterEarly => false;
        public override bool MovesGroundMasks => true;
        public override bool IsCrossingPad => true;
        internal CrossingPadWorld() : this(checkPrerequisites: true) { }
        CrossingPadWorld(bool checkPrerequisites) : base(checkPrerequisites) {
            if (!checkPrerequisites) return;
            CrossingAccess.RequirePadBuilderMembers();
            CullingAccess.RequireManagerQueue();
        }
        internal new static CrossingPadWorld Descriptor() => new CrossingPadWorld(checkPrerequisites: false);
        public override SceneTargetHandler CreateHandler(FamilyRegistrationContext context) {
            var pads = new CrossingPadWorld { KnownReferrers = context.KnownReferrers };
            ((ModObjectWorld)context.Capabilities.ModObjectWorld).PadWorld = pads;
            return new CrossingPadScene(pads, Capability.Unchecked, context.GroundMasks);
        }
        public override void Observe(Component target, FamilyObservationContext context, FamilyObservationDetails details) {
            var go = target.gameObject;
            details.Dependencies.Add(HierarchyDependencies.GeneratedPad);
            details.OriginalPadMarkerId = TargetKeyCache.Known(go)?.MarkerId;
            ObserveMarkerRefusal(go, context, details, "Crossing pad editing is unavailable", CommandBand.PadOperations, (g, refs, setups) => PadRefusal(g, refs, setups));
        }
        public override void ObserveAfterSharedPath(GameObject target, string structure, Action<Action> read, FamilyObservationDetails details) {
            if (structure != Structure) return;
            read(() => {
                var builder = target.GetComponent<TrackCurveMeshBuilder>();
                if (builder != null && CrossingAccess.Width(builder) is float length && length > 0 && !Single.IsInfinity(length)) details.PadLength = length;
            });
        }

        protected override bool Belongs(GameObject g) => g.GetComponent<TrackCurveMeshBuilder>() != null;
        public override string PatternProblem(object target) => PadProblem(target as GameObject, CurrentReferrers(), SetupHolders());
        public override string PlacementProblem(object target) => PadProblem(target as GameObject, null, null, true);
        // Why the object does not conform to the supported crossing-pad pattern, or null. Shared with the inventory.
        internal static Refusal PadRefusal(GameObject go, ReferenceScan references, HolderIndex setups, bool placementOnly = false) {
            if (!Loaded(go)) return new Refusal(RefusalCode.Scene, "The crossing pad's scene isn't loaded");
            var markers = go.GetComponents<TrackMarker>();
            if (markers.Length != 1) return new Refusal(RefusalCode.Structure, markers.Length == 0 ? "The object has no track marker" : "The object has several track markers");
            if (go.GetComponents<Component>().Any(c => c == null)) return new Refusal(RefusalCode.Structure, "Missing script on the pad object");
            var builders = go.GetComponents<TrackCurveMeshBuilder>();
            if (builders.Length != 1) return new Refusal(RefusalCode.Structure, builders.Length == 0 ? "The object has no crossing-pad builder" : "The object has several crossing-pad builders");
            if (go.GetComponent<MilePost>() != null) return new Refusal(RefusalCode.OnMilepost, "Use the milepost's own settings to edit it");
            var m = markers[0];
            var type = m.type.ToString();
            if (type != "Crossing" && type != "Generic") return new Refusal(RefusalCode.Structure, "Only Crossing and Generic pad markers are supported; this marker is " + type);
            if (CrossingAccess.MeshContainer(builders[0]) == null || CrossingAccess.MeshProfile(builders[0]) == null)
                return new Refusal(RefusalCode.Structure, "The pad builder has no mesh container or mesh profile; native generation cannot produce its geometry");
            // Group-driven activity is supported for Generic markers only; a pad has no observed group-driven activity case.
            var relative = go.GetComponent<TrackRelativePosition>();
            if (relative != null && TrackMarkerAccess.FollowsTrackGroup(relative))
                return new Refusal(RefusalCode.TrackGroupActivity, "The pad's activity follows a track group; the crossing-pad operation does not support group-driven activity");
            // The colocated relative position and the pad builder hold their marker; any other holder may cache what it read.
            return ConsumersRefusal(go, m, references, setups, (owner, field) => owner is Component c && c.gameObject == go &&
                ((c is TrackRelativePosition && field == "_marker") || (c is TrackCurveMeshBuilder && field == "_marker")), placementOnly);
        }
        internal static string PadProblem(GameObject go, ReferenceScan references, HolderIndex setups, bool placementOnly = false) =>
            PadRefusal(go, references, setups, placementOnly)?.Detail;
        TrackCurveMeshBuilder Builder(object target) => ((GameObject)target).GetComponent<TrackCurveMeshBuilder>() ?? throw new InvalidOperationException("The object no longer has a crossing-pad builder");
        internal IPadBindingPreview Preview(object target) => new DragPreview(this, Builder(target));

        // Generate on the pad's native builder with explicit curves and a temporary mesh container. The builder can
        // cull the preview normally while the original mesh and graph registration remain available for Cancel.
        sealed class DragPreview : IPadBindingPreview {
            readonly CrossingPadWorld world;
            readonly TrackCurveMeshBuilder builder;
            readonly Transform container;
            readonly GameObject temporary;
            readonly Renderer[] originalRenderers;
            readonly (Renderer Renderer, bool ForceOff)[] visibility;
            readonly Vector3 center;
            readonly float radius;
            Mesh previewMesh;

            internal DragPreview(CrossingPadWorld world, TrackCurveMeshBuilder builder) {
                this.world = world;
                this.builder = builder;
                CrossingAccess.RequirePadPreviewMembers();
                container = CrossingAccess.MeshContainer(builder);
                if (container == null) throw new InvalidOperationException("The pad builder has no mesh container.");
                originalRenderers = CrossingAccess.Renderers(builder);
                visibility = container.GetComponentsInChildren<Renderer>(true).Select(r => (r, r.forceRenderingOff)).ToArray();
                center = CrossingAccess.BoundsCenterLocal(builder);
                radius = CrossingAccess.BoundsRadius(builder);
                temporary = new GameObject("CrankyAnt Scene Patcher pad preview") { hideFlags = HideFlags.HideAndDontSave };
                temporary.transform.SetParent(container, false);
            }

            public void Rebuild(TrackLocation location) {
                var graph = Track.Graph.Shared ?? throw new InvalidOperationException("The track graph is unavailable");
                var segment = graph.GetSegment(location.Segment);
                if (segment == null) throw new InvalidOperationException("The pad's track segment is unavailable");
                var trackPoint = new Location(segment, (float)location.Distance, TrackSegment.End.A).Clamped();
                var length = CrossingAccess.Width(builder);
                var previousMesh = previewMesh;
                previewMesh = null;
                try {
                    var curves = CrossingAccess.GetCurvesFromLocation(trackPoint, length / 2);
                    CrossingAccess.SetMeshContainer(builder, temporary.transform);
                    CrossingAccess.GenerateCurves(builder, curves);
                    var renderer = CrossingAccess.Renderers(builder)?.SingleOrDefault();
                    previewMesh = renderer?.GetComponent<MeshFilter>()?.sharedMesh;
                    if (previewMesh == null) throw new InvalidOperationException("The game didn't generate the pad's geometry.");
                    foreach (var item in visibility) if (item.Renderer != null) item.Renderer.forceRenderingOff = true;
                    world.QueueCulling(builder);
                } catch (ArgumentException inner) when (inner.Message.Contains("is greater than length")) {
                    throw new ReferenceCheckException(PadDistance.CannotBuild(location, length),
                        PadDistance.CannotBuild(location, length, ReferenceStatus.Observed), inner);
                } finally {
                    if (previousMesh != null) UnityEngine.Object.Destroy(previousMesh);
                }
            }

            public void Dispose() {
                try {
                    if (builder != null) {
                        CrossingAccess.SetMeshContainer(builder, container);
                        CrossingAccess.SetRenderers(builder, originalRenderers);
                        CrossingAccess.SetBoundsCenterLocal(builder, center);
                        CrossingAccess.SetBoundsRadius(builder, radius);
                        var culling = CrossingAccess.CullingToken(builder);
                        if (culling != null && !culling.IsRemoved)
                            culling.UpdatePosition(builder.transform.position + center, radius);
                        world.QueueCulling(builder);
                    }
                } finally {
                    if (temporary != null) {
                        temporary.SetActive(false);
                        UnityEngine.Object.Destroy(temporary);
                    }
                    foreach (var item in visibility) if (item.Renderer != null) item.Renderer.forceRenderingOff = item.ForceOff;
                    if (previewMesh != null) UnityEngine.Object.Destroy(previewMesh);
                }
            }
        }

        // The pad's length along the track: the builder walks width / 2 to either side of the marker location.
        public double PadLength(object target) => CrossingAccess.Width(Builder(target));
        public void SetPadLength(object target, double length) => CrossingAccess.SetWidth(Builder(target), (float)length);
        public void CheckPadLength(TrackLocation at, double length) {
            var graph = Track.Graph.Shared ?? throw new InvalidOperationException("The track graph is unavailable");
            var segment = graph.GetSegment(at.Segment);
            var end = at.End == "a" ? TrackSegment.End.A : TrackSegment.End.B;
            var location = new Location(segment, (float)at.Distance, end).Clamped();
            // The native traversal treats landing exactly at a dead end as crossing it.
            const float endTolerance = 0.001f;
            var half = Math.Max(0, (float)length / 2 - endTolerance);
            try {
                // Use the game's bounded traversal. A clamped start can move the pad away from its marker.
                graph.Current.LocationByMoving(location, -half);
                graph.Current.LocationByMoving(location, half);
            } catch (EndOfTrack) {
                throw new InvalidPatchDefinitionException("The pad would extend past the end of the track. Enter a shorter length.");
            }
        }
        public PadGeometry Geometry(object target) {
            var builder = Builder(target);
            var signature = Signature(builder);
            Record record = null;
            if (signature != null && records.TryGetValue(builder, out var known) && known.Signature == signature) record = known;
            return new PadGeometry(signature, record?.Source, record?.Origin, CullingAligned(builder), record?.Curves, record?.CurveToken, record?.Length);
        }
        // A content signature of the generated renderers: vertex count, an FNV-1a hash of the local vertex positions,
        // local bounds and the mesh's map position. Null when the builder holds no generated renderer.
        string Signature(TrackCurveMeshBuilder builder) {
            var generated = CrossingAccess.Renderers(builder);
            if (generated == null || generated.Length == 0) return null;
            if (signatures.TryGetValue(builder, out var seen) && ReferenceEquals(seen.Renderers, generated) && generated.All(r => r != null)) return seen.Signature;
            var signature = Compute(generated);
            signatures.Remove(builder);
            signatures.Add(builder, new Seen { Renderers = generated, Signature = signature });
            return signature;
        }
        string Compute(Renderer[] generated) {
            var text = new StringBuilder();
            foreach (var renderer in generated) {
                if (renderer == null) throw new InvalidOperationException("A generated pad renderer was destroyed outside generation");
                var mesh = renderer.GetComponent<MeshFilter>()?.sharedMesh;
                if (mesh == null) throw new InvalidOperationException("A generated pad renderer has no mesh");
                if (!mesh.isReadable) throw new InvalidOperationException("The generated pad mesh is not readable; its geometry cannot be verified");
                ulong hash = 14695981039346656037UL;
                foreach (var v in mesh.vertices)
                    foreach (var f in new[] { v.x, v.y, v.z })
                        foreach (var b in BitConverter.GetBytes(f)) { hash ^= b; hash *= 1099511628211UL; }
                var at = Position(renderer.gameObject);
                var bounds = mesh.bounds;
                text.Append(mesh.vertexCount.ToString(CultureInfo.InvariantCulture)).Append(':').Append(hash.ToString("X16", CultureInfo.InvariantCulture))
                    .Append(':').Append(Round(bounds.center)).Append(':').Append(Round(bounds.extents)).Append('@').Append(Round(new Vector3((float)at[0], (float)at[1], (float)at[2]))).Append(';');
            }
            return text.ToString();
        }
        static string Round(Vector3 v) => String.Join(",", new[] { v.x, v.y, v.z }.Select(x => Math.Round(x, 2).ToString("0.00", CultureInfo.InvariantCulture)));
        static string Millimetres(Vector3 v) => String.Join(",", new[] { v.x, v.y, v.z }.Select(x => Math.Round(x, 3).ToString("0.000", CultureInfo.InvariantCulture)));
        static void AppendCurve(StringBuilder text, BezierCurve curve) {
            text.Append(Millimetres(curve.P0)).Append(' ')
                .Append(Millimetres(curve.P1)).Append(' ')
                .Append(Millimetres(curve.P2)).Append(' ')
                .Append(Millimetres(curve.P3)).Append(' ')
                .Append(Millimetres(curve._up0)).Append(' ')
                .Append(Millimetres(curve._up3)).Append(' ');
        }
        // Native generation sets the sphere to the pad position plus the local bounds center, with the bounds radius.
        // A pad without a live culling registration, such as a disabled pad, has nothing to align.
        bool CullingAligned(TrackCurveMeshBuilder builder) {
            var current = CrossingAccess.CullingToken(builder);
            if (current == null || current.IsRemoved) return true;
            var index = current.Index;
            var all = CullingAccess.Spheres(current.Manager);
            if (all == null || index < 0 || index >= all.Length) return false;
            var expected = builder.transform.position + CrossingAccess.BoundsCenterLocal(builder);
            return (all[index].position - expected).magnitude <= 0.01f && Math.Abs(all[index].radius - CrossingAccess.BoundsRadius(builder)) <= 0.01f;
        }
        // The control points and end up-vectors of every curve the builder reads, rounded to millimetres. GetCurves logs an
        // error for a location that does not resolve, so it is read only for a resolvable one.
        public string SourceCurves(object target) {
            var location = ResolvedLocation(target);
            if (!location.HasValue || location.Value.segment == null) return null;
            var text = new StringBuilder();
            var builder = Builder(target);
            foreach (var curve in CrossingAccess.GetCurves(builder)) {
                AppendCurve(text, curve);
                text.Append(';');
            }
            var result = text.ToString();
            // Unchanged curves under a changed token: the token confirms them from now on, so they are not built again.
            if (records.TryGetValue(builder, out var record) && record.Curves == result) record.CurveToken = CurveToken(target);
            return result;
        }
        // The raw curves of every segment the builder can reach within half the pad length plus one metre of the marker
        // location, and the segments connected at each node it reaches, which decide the builder's next segment. This
        // reads the cached segment curves and the graph's connection lists; it builds no curve and searches no scene.
        public string CurveToken(object target) {
            var location = ResolvedLocation(target);
            if (!location.HasValue) return null;
            // Track segments and nodes are plain graph objects, not Unity objects.
            var start = location.Value.segment;
            if (start == null) return null;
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
        static void Segment(TrackSegment segment, StringBuilder text, HashSet<TrackSegment> visited) {
            visited.Add(segment);
            text.Append(segment.id).Append('=');
            AppendCurve(text, segment.Curve);
            text.Append(';');
        }
        static void Reach(Graph graph, TrackNode node, float remaining, TrackSegment from, StringBuilder text, HashSet<TrackSegment> visited) {
            if (node == null || remaining <= 0) return;
            var segments = graph.SegmentsConnectedTo(node).ToList();
            text.Append('[').Append(node.id).Append(':').Append(String.Join(",", segments.Select(s => s == null ? "missing" : s.id))).Append(']');
            foreach (var next in segments) {
                if (next == null || ReferenceEquals(next, from) || visited.Contains(next)) continue;
                Segment(next, text, visited);
                Reach(graph, next.GetOtherNode(node), remaining - next.GetLength(), next, text, visited);
            }
        }
        public void Generate(object target) {
            var builder = Builder(target);
            try { builder.Generate(); }
            catch (ArgumentException inner) when (inner.Message.Contains("is greater than length")) {
                // The game's pad builder fails on a short piece of track that no check foresaw: the window gets the reason,
                // not the game's own text.
                var location = Location(target);
                if (location == null) throw new InvalidOperationException("The game's pad builder fails at this track location. Move the pad along the track", inner);
                var length = PadLength(target);
                throw new ReferenceCheckException(PadDistance.CannotBuild(location, length),
                    PadDistance.CannotBuild(location, length, ReferenceStatus.Observed), inner);
            }
            var signature = Signature(builder);
            records.Remove(builder);
            if (signature != null) records.Add(builder, new Record { Signature = signature, Source = Location(target), Origin = Position(target), Curves = SourceCurves(target), CurveToken = CurveToken(target), Length = PadLength(target) });
            QueueCulling(builder);
        }
        void QueueCulling(TrackCurveMeshBuilder builder) => CullingAccess.QueueUpdate(CrossingAccess.CullingToken(builder));
    }
}
