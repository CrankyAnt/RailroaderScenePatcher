// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Railroader {
    // The loaded track graph's poses for track-following placement, in map coordinates. A segment location uses the
    // graph's position and rotation at that distance from the named end; its forward axis points away from that end
    // along the segment. An endpoint uses the node's own position and rotation. Segment and node IDs are keys of the
    // graph's lookups, so an anchor is unique or missing.
    internal sealed class NativeTrackPoses : ITrackPoseScene, ISegmentGeometry {
        internal static ReferenceStatus AnchorStatus(TrackAnchor anchor) {
            if (anchor == null) return ReferenceStatus.Unverified;
            try {
                var graph = Graph.Shared;
                if (graph == null) return ReferenceStatus.Unverified;
                object member = anchor.Node != null ? (object)graph.GetNode(anchor.Node) : graph.GetSegment(anchor.Location.Segment);
                return member == null ? ReferenceStatus.Missing : ReferenceStatus.Observed;
            } catch (Exception) { return ReferenceStatus.Unverified; }
        }
        internal NativeTrackPoses() {
            TrackMarkerAccess.RequireSpanBounds();
            if (!TrackMarkerAccess.HasMarkerLocation) throw new MissingFieldException(typeof(TrackMarker).FullName, "_location");
        }
        // The map positions of a track span's lower and upper locations that resolve on the loaded graph; a location
        // that does not resolve is left out.
        internal double[][] SpanPositions(GameObject go) {
            var span = go == null ? null : go.GetComponent<TrackSpan>();
            var found = new List<double[]>();
            if (span == null) return found.ToArray();
            foreach (var at in new[] { TrackMarkerAccess.SpanLower(span), TrackMarkerAccess.SpanUpper(span) }) {
                try {
                    var segment = at.segmentId;
                    if (String.IsNullOrEmpty(segment)) continue;
                    var end = at.end == TrackSegment.End.A ? "a" : "b";
                    found.Add(TrackPose(TrackAnchor.At(new TrackLocation(segment, end, at.distance))).Position);
                } catch (InvalidOperationException) { }
            }
            return found.ToArray();
        }
        // The map position of a marker's serialized track location on the loaded graph: where a new-game car placement
        // puts the front of its cut. Null for an empty location or one that does not resolve. The marker's object
        // position plays no part.
        internal double[] MarkerPoint(GameObject go) {
            var marker = go == null ? null : go.GetComponent<TrackMarker>();
            if (marker == null) return null;
            try {
                var at = TrackMarkerAccess.SerializedLocation(marker);
                var segment = at.segmentId;
                if (String.IsNullOrEmpty(segment)) return null;
                var end = at.end == TrackSegment.End.A ? "a" : "b";
                return TrackPose(TrackAnchor.At(new TrackLocation(segment, end, at.distance))).Position;
            } catch (Exception) {
                // An unreadable location, a missing segment or a distance beyond the segment: no track point.
                return null;
            }
        }
        public TrackPose TrackPose(TrackAnchor anchor) {
            var shared = Graph.Shared ?? throw new InvalidOperationException("The track graph is unavailable");
            if (anchor.Node != null) {
                var node = shared.GetNode(anchor.Node) ?? throw new ReferenceCheckException("Track anchor " + anchor + " does not resolve: the node is missing",
                    ReferenceReadout.Anchor(anchor, ReferenceStatus.Missing));
                return Pose(node.Position, node.Rotation, anchor);
            }
            var at = anchor.Location;
            var segment = shared.GetSegment(at.Segment) ?? throw new ReferenceCheckException("Track anchor " + anchor + " does not resolve: the segment is missing",
                ReferenceReadout.Anchor(anchor, ReferenceStatus.Missing));
            var length = segment.GetLength();
            if (at.Distance > length + 0.001) throw new ReferenceCheckException("Track anchor " + anchor + " does not resolve: distance " + ShownNumber.Text(at.Distance) + " lies outside the segment",
                ReferenceReadout.Anchor(anchor, ReferenceStatus.Observed) + " is outside the segment's " + ReferenceReadout.Metres(length) + " length");
            var native = new Location(segment, (float)at.Distance, at.End == "a" ? TrackSegment.End.A : TrackSegment.End.B);
            var result = shared.GetPositionRotation(native);
            return Pose(result.Position, result.Rotation, anchor);
        }
        // The radius within which the native map editor reprojects a track-anchored object onto the track after a move
        // (Game.MapEditor.ObjectsEditor.ReprojectTrackAnchor).
        internal const float LookupRadius = BindingProposal.LookupRadius;
        // The game's own lookup from a map position to the track: Graph.TryGetLocationFromGamePoint takes, over every
        // segment whose group is enabled, the nearest point within the radius, the earlier segment on a tie. Map
        // coordinates are game coordinates. Null when no track lies within the radius.
        public TrackLocation TrackAt(double[] position) {
            var shared = Graph.Shared ?? throw new InvalidOperationException("The track graph is unavailable");
            if (!shared.TryGetLocationFromGamePoint(new Vector3((float)position[0], (float)position[1], (float)position[2]), LookupRadius, out var found)) return null;
            var segment = found.segment?.id;
            if (String.IsNullOrEmpty(segment)) return null;
            var end = found.end == TrackSegment.End.A ? "a" : "b";
            return new TrackLocation(segment, end, Math.Round(found.distance, 3));
        }
        // The length of the loaded segment with this ID; segment IDs are keys of the graph's lookup, so there is one or none.
        public IReadOnlyList<double> SegmentLengths(string segmentId) {
            var shared = Graph.Shared ?? throw new InvalidOperationException("The track graph is unavailable");
            var segment = String.IsNullOrWhiteSpace(segmentId) ? null : shared.GetSegment(segmentId);
            return segment == null ? new double[0] : new double[] { segment.GetLength() };
        }
        // The distance from end a of the point on the segment nearest to a map position, by the game's own projection
        // onto one segment (Graph.TryGetLocationFromPoint), with a radius that takes in any point of the map.
        const float AnyPoint = 100000f;
        public double DistanceFromA(string segmentId, double[] position) {
            var shared = Graph.Shared ?? throw new InvalidOperationException("The track graph is unavailable");
            var segment = shared.GetSegment(segmentId) ?? throw MissingSegment(segmentId);
            if (!shared.TryGetLocationFromPoint(segment, new Vector3((float)position[0], (float)position[1], (float)position[2]), AnyPoint, out var found))
                throw new ReferenceCheckException("The game found no point of segment " + segmentId + " near the gizmo",
                    "The game found no point near the gizmo on " + ReferenceReadout.Id(ReferenceKind.Segment, segmentId, ReferenceStatus.Observed));
            double distance = found.distance;
            return found.end == TrackSegment.End.A ? distance : segment.GetLength() - distance;
        }
        // The location on the segment nearest to a world position, measured from end a, sampled every half metre.
        internal TrackLocation Nearest(string segmentId, Vector3 world) {
            var shared = Graph.Shared ?? throw new InvalidOperationException("The track graph is unavailable");
            var segment = shared.GetSegment(segmentId) ?? throw MissingSegment(segmentId);
            var length = segment.GetLength();
            var target = SceneCoordinates.ToMap(world);
            double best = 0, distance = Double.PositiveInfinity;
            var steps = Math.Max(1, Math.Min(4000, (int)Math.Ceiling(length / 0.5f)));
            for (var i = 0; i <= steps; i++) {
                var d = length * i / steps;
                var p = TrackPose(TrackAnchor.At(new TrackLocation(segmentId, "a", d))).Position;
                var squared = (p[0] - target.x) * (p[0] - target.x) + (p[1] - target.y) * (p[1] - target.y) + (p[2] - target.z) * (p[2] - target.z);
                if (squared < distance) { distance = squared; best = d; }
            }
            return new TrackLocation(segmentId, "a", Math.Round(best, 3));
        }
        static ReferenceCheckException MissingSegment(string segmentId) => new ReferenceCheckException("Segment " + segmentId + " is missing",
            ReferenceReadout.Id(ReferenceKind.Segment, segmentId, ReferenceStatus.Missing));
        static TrackPose Pose(Vector3 p, Quaternion q, TrackAnchor anchor) {
            if (Single.IsNaN(p.x + p.y + p.z + q.x + q.y + q.z + q.w) || Single.IsInfinity(p.x + p.y + p.z))
                throw new ReferenceCheckException("Track anchor " + anchor + " has no finite native pose",
                    ReferenceReadout.Anchor(anchor, ReferenceStatus.Observed) + " has an invalid position or rotation");
            return new TrackPose(new double[] { p.x, p.y, p.z }, new double[] { q.x, q.y, q.z, q.w });
        }
    }
}
