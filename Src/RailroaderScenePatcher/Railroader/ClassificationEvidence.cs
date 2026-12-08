// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Helpers;
using Model.Database;
using Model.Definition.Data;
using Model.Definition;
using Model.Ops;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Railroader {
    // Reads the game data the name-free classification rules need, in map coordinates. One instance belongs to one
    // load attempt (map manager and track graph). Boxes use each transform's pose from before its first Scene Patcher
    // write (UnpatchedPoses.Matrix), so the rules see where the map put the object.
    sealed class ClassificationEvidence : ISceneEvidence {
        const float TrackStep = 2f;
        readonly Func<IHierarchyNode, Transform> transformOf;
        readonly Dictionary<Transform, SceneBox> boxes = new Dictionary<Transform, SceneBox>();
        // Track segments read in one step of Reading.
        const int SegmentsPerStep = 250;
        readonly object manager = Map.Runtime.MapManager.Instance, graph = Graph.Shared;
        IReadOnlyList<SpanEvidence> spans = Array.Empty<SpanEvidence>();
        readonly List<TrackEvidence> track = new List<TrackEvidence>();
        IEnumerator<object> reading;
        // The spans and track; reading them first finishes the steps Reading has left.
        public IReadOnlyList<SpanEvidence> Spans {
            get {
                Finish();
                return spans;
            }
        }
        public IReadOnlyList<TrackEvidence> Track {
            get {
                Finish();
                return track;
            }
        }
        // Spans and segments the game couldn't give points for; each is skipped on its own.
        internal int Unread { get; private set; }
        internal bool Current => ReferenceEquals(manager, Map.Runtime.MapManager.Instance) && ReferenceEquals(graph, Graph.Shared);

        // inSteps leaves the spans and track to Steps, so a stepped scan can read them over several frames.
        public ClassificationEvidence(Func<IHierarchyNode, Transform> transformOf, bool inSteps = false) {
            this.transformOf = transformOf ?? throw new ArgumentNullException(nameof(transformOf));
            reading = Reading().GetEnumerator();
            if (!inSteps) Finish();
        }

        // Reads the spans, then the track a part at a time; each yield ends one step.
        internal IEnumerable<object> Steps() {
            while (reading != null && reading.MoveNext()) yield return null;
            reading = null;
        }
        void Finish() {
            while (reading != null && reading.MoveNext()) { }
            reading = null;
        }
        IEnumerable<object> Reading() {
            spans = ReadSpans();
            yield return null;
            var segments = TrackGraphAccess.SegmentsLookup()?.Values.OfType<TrackSegment>().ToArray() ?? Array.Empty<TrackSegment>();
            for (var i = 0; i < segments.Length; i++) {
                var segment = segments[i];
                Read(() => track.Add(new TrackEvidence(Sample(segment, TrackStep))));
                if ((i + 1) % SegmentsPerStep == 0 && i + 1 < segments.Length) yield return null;
            }
        }

        public SceneBox BoxOf(IHierarchyNode node) {
            var at = transformOf(node);
            if (at == null) return null;
            if (boxes.TryGetValue(at, out var known)) return known;
            SceneBox box = null;
            // Mesh bounds, not Renderer.bounds: culled or disabled renderers report empty bounds. A statically batched
            // renderer's mesh spans the whole batch, so it gives no box.
            var toMap = UnpatchedPoses.Matrix(at);
            var filter = at.GetComponent<MeshFilter>();
            var renderer = at.GetComponent<Renderer>();
            var batched = renderer != null && renderer.isPartOfStaticBatch;
            var mesh = filter != null ? filter.sharedMesh : null;
            if (mesh != null && !batched && !mesh.name.StartsWith("Combined Mesh", StringComparison.Ordinal)) box = Box(toMap, mesh.bounds);
            // Collider shapes, not Collider.bounds, which is empty while the object is inactive and follows patch moves.
            foreach (var collider in at.GetComponents<Collider>()) {
                if (collider is BoxCollider cube) box = Union(box, Box(toMap, new Bounds(cube.center, cube.size)));
                else if (collider is MeshCollider shape && shape.sharedMesh != null) box = Union(box, Box(toMap, shape.sharedMesh.bounds));
                else if (collider is SphereCollider sphere)
                    box = Union(box, Box(toMap, new Bounds(sphere.center, Vector3.one * 2 * sphere.radius)));
                else if (collider is CapsuleCollider capsule) {
                    var size = Vector3.one * 2 * capsule.radius;
                    size[capsule.direction] = Math.Max(capsule.height, 2 * capsule.radius);
                    box = Union(box, Box(toMap, new Bounds(capsule.center, size)));
                }
            }
            return boxes[at] = box;
        }

        public IReadOnlyList<string> PropTags(IHierarchyNode node) {
            var prop = transformOf(node)?.GetComponent<PropInstance>();
            if (prop == null || String.IsNullOrEmpty(prop.identifier)) return null;
            var library = AssetPackManager.Shared;
            if (library == null || !library.TryGetDefinitionInfo(prop.identifier, out TypedContainerItem<PropDefinition> info))
                return Array.Empty<string>();
            return (IReadOnlyList<string>)info.Metadata?.Tags ?? Array.Empty<string>();
        }

        IReadOnlyList<SpanEvidence> ReadSpans() {
            var ops = OpsController.Shared;
            if (ops == null) return Array.Empty<SpanEvidence>();
            var found = new List<SpanEvidence>();
            foreach (var industry in ops.AllIndustries ?? Array.Empty<Industry>())
                foreach (var component in industry?.Components ?? Enumerable.Empty<IndustryComponent>())
                    foreach (var span in component?.TrackSpans ?? Enumerable.Empty<TrackSpan>()) Add(found, component.GetType().Name, span);
            foreach (var stop in ops.AllPassengerStops ?? Array.Empty<PassengerStop>())
                foreach (var span in stop?.Spans ?? Enumerable.Empty<TrackSpan>()) Add(found, "PassengerStop", span);
            return found;
        }
        // The span's own extent, as the game computes it from its lower to its upper end (TrackSpan.GetPoints, map coordinates).
        void Add(List<SpanEvidence> found, string kind, TrackSpan span) {
            if (span == null) return;
            Read(() => found.Add(new SpanEvidence(kind, span.GetPoints().Select(p => new double[] { p.x, p.y, p.z }).ToArray())));
        }
        // One malformed span or segment (a map mod's, for example) skips only itself.
        void Read(Action read) {
            try { read(); }
            catch (Exception) { Unread++; }
        }

        static double[][] Sample(TrackSegment segment, float step) {
            var c = segment.Curve;
            var length = Vector3.Distance(c.P0, c.P1) + Vector3.Distance(c.P1, c.P2) + Vector3.Distance(c.P2, c.P3);
            var count = Math.Max(2, (int)(length / step) + 1);
            var points = new double[count + 1][];
            for (var i = 0; i <= count; i++) {
                float t = (float)i / count, u = 1 - t;
                var p = u * u * u * c.P0 + 3 * u * u * t * c.P1 + 3 * u * t * t * c.P2 + t * t * t * c.P3;
                points[i] = new double[] { p.x, p.y, p.z };
            }
            return points;
        }

        static SceneBox Box(Matrix4x4 toWorld, Bounds local) {
            SceneBox box = null;
            for (var i = 0; i < 8; i++) {
                var sign = new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1);
                var corner = toWorld.MultiplyPoint3x4(local.center + Vector3.Scale(local.extents, sign));
                var min = new double[] { corner.x, corner.y, corner.z };
                box = Union(box, new SceneBox(min, new double[] { corner.x, corner.y, corner.z }));
            }
            return box;
        }
        static SceneBox Union(SceneBox a, SceneBox b) => a == null ? b : b == null ? a
            : new SceneBox(a.Min.Zip(b.Min, Math.Min).ToArray(), a.Max.Zip(b.Max, Math.Max).ToArray());
    }
}
