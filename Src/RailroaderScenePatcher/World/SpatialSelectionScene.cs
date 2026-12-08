// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Session;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.World {
    internal sealed class SpatialCandidate {
        internal SelectionCandidate Choice { get; }
        internal SceneObservation Observation { get; }
        internal Vector3[] Points { get; }
        internal Vector3[] ControlPoints { get; }
        internal Vector3[] Path { get; }
        internal string Details { get; }
        internal Vector3 Position => Points[Points.Length / 2];
        internal IReadOnlyList<GameObject> Parts { get; }
        // Parts lying on track (e.g. crossing pads) whose boxes are not clipped at the ground.
        internal IReadOnlyList<GameObject> UncutParts { get; }

        // The same object under the same identity. Each repaint and click makes new candidates, so they don't compare by
        // reference.
        internal bool Is(SelectionCandidate choice) =>
            choice != null && ReferenceEquals(Choice.Handle, choice.Handle) && Choice.Identity.Equals(choice.Identity);

        internal SpatialCandidate(
            SelectionCandidate choice, Vector3[] points, string details, SceneObservation observation = null,
            Vector3[] controlPoints = null, Vector3[] path = null, IReadOnlyList<GameObject> parts = null,
            IReadOnlyList<GameObject> uncutParts = null) {
            Choice = choice;
            Points = points;
            Details = details;
            Observation = observation;
            ControlPoints = controlPoints;
            Path = path;
            Parts = parts;
            UncutParts = uncutParts;
        }
    }

    // The candidates of the loaded map: scene objects from the inventory, nodes and segments from the track graph.
    internal sealed class SpatialSelectionScene : ISelectionScene {
        readonly IInspectionScene inventory;
        // When entries are provided, choices offer the snapshot without re-discovering; confirming still reads the live object.
        readonly Func<IReadOnlyList<SceneObservation>> entries;
        internal SpatialSelectionScene(IInspectionScene inventory, Func<IReadOnlyList<SceneObservation>> entries = null) {
            this.inventory = inventory;
            this.entries = entries;
        }
        // Re-observes scene objects by path so duplicate paths are returned and destroyed/ineligible ones are dropped.
        public IEnumerable<SelectionCandidate> Find(SelectionIdentity identity) {
            if (identity.Kind != SelectionKind.SceneObject) return Discover(identity.Kind);
            var found = new List<SelectionCandidate>();
            foreach (var target in SceneHierarchy.LoadedAt(identity.Target.Scene, identity.Target.Path)) {
                var observation = inventory.Observe(target, identity.Target);
                if (observation != null && !TrackSpanListing.SpanWithoutRow(observation)) found.Add(Observe(observation).Choice);
            }
            return found;
        }
        public IEnumerable<string> MapIds => inventory.MapIds;
        public IEnumerable<SelectionCandidate> Discover(SelectionKind kind) => Scan(kind, inspectOnly: true).Select(c => c.Choice);

        internal static SpatialCandidate Observe(SceneObservation entry) {
            var position = entry.Position.Count == 3 ? new[] { WorldSpace.Vector(entry.Position) } : Array.Empty<Vector3>();
            var details = entry.ConnectionReferences.Select(reference => reference.Caption + ": " + reference.Display()).ToList();
            if (entry.MarkerId != null)
                details.Insert(0, ReferenceReadout.Id(ReferenceKind.Marker, entry.MarkerId, entry.MarkerIdStatus));
            if (entry.MarkerLocation != null) {
                var binding = String.IsNullOrWhiteSpace(entry.MarkerLocation.Segment)
                    ? "Detached"
                    : ReferenceReadout.Location(entry.MarkerLocation, entry.MarkerLocationStatus);
                details.Insert(0, "Track binding: " + binding);
            }
            var label = CommandBand.CandidateLabel(entry);
            var choice = new SelectionCandidate(entry.Handle, SelectionIdentity.SceneObject(entry.Identity), label);
            return new SpatialCandidate(choice, position, String.Join("\n", details), entry);
        }

        internal IEnumerable<SpatialCandidate> Scan(SelectionKind kind, bool inspectOnly = false) {
            if (kind == SelectionKind.SceneObject) {
                var snapshot = entries?.Invoke();
                // Track spans are never candidates, so they get no marker and no choice-list entry. Unprotected crossing objects
                // are only offered via their complex choice list, not picked standalone in the world.
                foreach (var observation in snapshot != null && snapshot.Count != 0 ? snapshot : inventory.Discover()) {
                    if (TrackSpanListing.SpanWithoutRow(observation)) continue;
                    if (inspectOnly || !NativeSceneObjects.OfferedOnlyByGroup(observation)) yield return Observe(observation);
                }
                yield break;
            }
            var graph = Graph.Shared;
            var members = graph == null ? null : kind == SelectionKind.TrackSegment ? graph.AllSegments : (IEnumerable<object>)graph.Nodes;
            if (members == null)
                throw new InvalidOperationException(
                    "The patcher can't read the track collection for the loaded map. " + PatcherLog.ReportToAuthor);
            foreach (var member in members) {
                var candidate = Of(kind, member);
                if (candidate != null) yield return candidate;
            }
        }

        internal static object Member(SelectionIdentity identity) {
            var graph = Graph.Shared;
            if (graph == null) return null;
            if (identity.Kind == SelectionKind.TrackSegment)
                return graph.AllSegments?.FirstOrDefault(segment => segment != null && segment.id == identity.Identifier);
            return graph.Nodes?.FirstOrDefault(node => node != null && node.id == identity.Identifier);
        }

        internal static SpatialCandidate Of(SelectionKind kind, object member) {
            if (kind == SelectionKind.TrackNode)
                return member is TrackNode node && !String.IsNullOrWhiteSpace(node.id) ? OfNode(kind, node) : null;
            return member is TrackSegment segment && !String.IsNullOrWhiteSpace(segment.id) ? OfSegment(kind, segment) : null;
        }

        static SpatialCandidate OfNode(SelectionKind kind, TrackNode node) {
            var identity = SelectionIdentity.Graph(kind, node.id);
            var point = node.Position;
            var label = ReferenceReadout.Selection(identity, ReferenceStatus.Observed);
            var details = $"Map position: x={ShownNumber.Text(point.x)}, y={ShownNumber.Text(point.y)}, z={ShownNumber.Text(point.z)}";
            return new SpatialCandidate(new SelectionCandidate(node, identity, label, Coordinates(point)),
                Finite(point) ? new[] { point } : Array.Empty<Vector3>(), details);
        }

        static SpatialCandidate OfSegment(SelectionKind kind, TrackSegment segment) {
            var identity = SelectionIdentity.Graph(kind, segment.id);
            var label = ReferenceReadout.Selection(identity, ReferenceStatus.Observed);
            if (segment.a == null || segment.b == null) {
                return new SpatialCandidate(new SelectionCandidate(segment, identity, label, "Missing endpoints"),
                    Array.Empty<Vector3>(), "The track segment's endpoints are unavailable");
            }
            var endA = segment.a.id;
            var endB = segment.b.id;
            var curve = segment.Curve;
            var control = new[] { curve.P0, curve.P1, curve.P2, curve.P3 };
            var points = Array.Empty<Vector3>();
            if (!String.IsNullOrWhiteSpace(endA) && !String.IsNullOrWhiteSpace(endB) && control.All(Finite)) {
                points = new Vector3[17];
                for (var i = 0; i < points.Length; i++) points[i] = CurvePoint(control, (float)i / (points.Length - 1));
            }
            var active = segment.Available && segment.GroupEnabled;
            var ends = "Endpoints: " + ReferenceReadout.Id(ReferenceKind.Node, endA, ReferenceStatus.Observed)
                + " / " + ReferenceReadout.Id(ReferenceKind.Node, endB, ReferenceStatus.Observed);
            var evidence = String.Join("|", new[] { active.ToString(), endA, endB }.Concat(control.Select(Coordinates)));
            var choice = new SelectionCandidate(segment, identity, label + (active ? "" : " [inactive]"), evidence);
            return new SpatialCandidate(choice, points, ends, controlPoints: control);
        }

        // The point at t, from 0 to 1, along the cubic Bézier curve of a segment's four control points.
        internal static Vector3 CurvePoint(Vector3[] control, float t) {
            var s = 1 - t;
            return s * s * s * control[0] + 3 * s * s * t * control[1] + 3 * s * t * t * control[2] + t * t * t * control[3];
        }

        static bool Finite(Vector3 point) => IsFinite(point.x) && IsFinite(point.y) && IsFinite(point.z);
        static bool IsFinite(float n) => !Single.IsNaN(n) && !Single.IsInfinity(n);
        static string Coordinates(Vector3 point) =>
            String.Format(CultureInfo.InvariantCulture, "{0:R}, {1:R}, {2:R}", point.x, point.y, point.z);
    }

    internal sealed class NativeSnapScene : ISnapScene {
        readonly SpatialSelectionScene selection;
        internal NativeSnapScene(IInspectionScene inventory) { selection = new SpatialSelectionScene(inventory); }
        public IEnumerable<string> MapIds => selection.MapIds;
        public IEnumerable<SelectionCandidate> Discover(SelectionKind kind) => selection.Discover(kind);
        public IEnumerable<SelectionCandidate> Find(SelectionIdentity identity) => selection.Find(identity);
        public IEnumerable<SnapGeometry> DiscoverSnapTargets(SelectionKind kind) {
            foreach (var item in selection.Scan(kind)) {
                var points = kind == SelectionKind.TrackSegment ? item.ControlPoints : item.Points;
                yield return new SnapGeometry(item.Choice, (points ?? new Vector3[0]).Select(p => new[] { (double)p.x, p.y, p.z }));
            }
        }
    }
}
