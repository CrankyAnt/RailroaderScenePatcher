// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Scene;
using Track.Search;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Families.Crossings {
    // Queries live Track.Graph directly instead of TrackSpan's cached points (which go stale after native Move Node).
    internal sealed class CrossingDetectionTrack : IDetectionTrack {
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
        public double? SegmentLength(string segment) {
            var found = graph.GetSegment(segment);
            return found == null ? (double?)null : found.GetLength();
        }
        public bool HasRoute(TrackLocation lower, TrackLocation upper) =>
            graph.FindRoute(Clamped(lower), Clamped(upper), HeuristicCosts.TrackSpan, maxIterations: SpanIterations).Count > 1;
        Location Clamped(TrackLocation at) {
            var segment = graph.GetSegment(at.Segment) ?? throw new ReferenceCheckException("Segment " + at.Segment + " is missing",
                ReferenceReadout.Location(at, ReferenceStatus.Missing));
            return new Location(segment, (float)at.Distance, at.End == "a" ? TrackSegment.End.A : TrackSegment.End.B).Clamped();
        }
    }
}
