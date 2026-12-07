// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Scene;
using Track.Search;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Families.Crossings {
    // Queries live Track.Graph directly instead of TrackSpan's cached points (which go stale after native Move Node).
    internal sealed class CrossingDetectionTrack : IDetectionTrack, ICircuitTrack {
        const int SpanIterations = 200;
        readonly Graph graph;
        CrossingDetectionTrack(Graph graph) { this.graph = graph; }
        // Cached per Graph instance and cleared on Graph.NodeDidChange or Invalidate.
        static Graph subscribed;
        static DetectionRouteCache cache;
        internal static IDetectionTrack Current() {
            var shared = Graph.Shared ?? throw new InvalidOperationException("The track graph is unavailable");
            if (!ReferenceEquals(shared, subscribed) || cache == null) {
                if (subscribed != null) subscribed.NodeDidChange -= NodeChanged;
                shared.NodeDidChange += NodeChanged;
                subscribed = shared;
                Revision++;
                cache = new DetectionRouteCache(new CrossingDetectionTrack(shared));
            }
            return cache;
        }
        internal static int Revision { get; private set; }
        internal static void Invalidate() => cache?.Clear();
        static void NodeChanged(TrackNode node) { Invalidate(); Revision++; }

        internal static IReadOnlyList<Vector3> PreviewRoute(SpanRange range) {
            Current();
            var track = new CrossingDetectionTrack(subscribed);
            if (!track.HasRoute(range.From, range.To)) return Array.Empty<Vector3>();
            var points = new List<Vector3>();
            // Match TrackSpan's native 10f sampler step.
            subscribed.FindPoints(track.Clamped(range.From), track.Clamped(range.To), 10f, "Scene Patcher", points);
            return points;
        }
        internal static ICircuitTrack Routes() {
            Current();
            return new CrossingDetectionTrack(subscribed);
        }
        // The segments TrackSpan routes through, from FindPoints as UpdateCachedPointsIfNeeded calls it.
        public IReadOnlyList<RouteSegment> Route(TrackLocation from, TrackLocation to) {
            if (graph.GetSegment(from.Segment) == null || graph.GetSegment(to.Segment) == null || !HasRoute(from, to)) return Array.Empty<RouteSegment>();
            var segments = new List<TrackSegment>();
            graph.FindPoints(Clamped(from), Clamped(to), 10f, "Scene Patcher", new List<Vector3>(), segments);
            return segments.Select(Of).ToArray();
        }
        static RouteSegment Of(TrackSegment segment) => new RouteSegment(segment.id, segment.GetLength(), segment.a?.id, segment.b?.id, segment.speedLimit);
        public RouteSegment Segment(string id) {
            var found = String.IsNullOrWhiteSpace(id) ? null : graph.GetSegment(id);
            return found == null ? null : Of(found);
        }
        // The route search enters a switch's branches only from this segment and leaves a branch only onto it.
        public string SwitchStem(string node) {
            var found = String.IsNullOrWhiteSpace(node) ? null : graph.GetNode(node);
            return found != null && graph.DecodeSwitchAt(found, out var enter, out _, out _) ? enter?.id : null;
        }
        public IReadOnlyList<string> SegmentsAt(string node) {
            var found = String.IsNullOrWhiteSpace(node) ? null : graph.GetNode(node);
            return found == null ? Array.Empty<string>() : graph.SegmentsConnectedTo(found).Where(segment => segment != null).Select(segment => segment.id).ToArray();
        }
        public double? SegmentLength(string segment) {
            var found = graph.GetSegment(segment);
            return found == null ? (double?)null : found.GetLength();
        }
        public bool HasRoute(TrackLocation lower, TrackLocation upper) =>
            graph.FindRoute(Clamped(lower), Clamped(upper), HeuristicCosts.TrackSpan, maxIterations: SpanIterations).Count > 1;
        Location Clamped(TrackLocation at) {
            var segment = graph.GetSegment(at.Segment) ?? throw new InvalidOperationException("Segment " + at.Segment + " is missing");
            return new Location(segment, (float)at.Distance, at.End == "a" ? TrackSegment.End.A : TrackSegment.End.B).Clamped();
        }
    }
}
