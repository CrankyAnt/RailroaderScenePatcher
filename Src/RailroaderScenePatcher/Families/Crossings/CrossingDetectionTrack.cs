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
        // Match TrackSpan's native 10f sampler step.
        const float SamplerStep = 10f;
        const string Caller = "Scene Patcher";

        // Cached per Graph instance and cleared on Graph.NodeDidChange or Invalidate.
        static Graph subscribed;
        static DetectionRouteCache cache;

        readonly Graph graph;

        CrossingDetectionTrack(Graph graph) {
            this.graph = graph;
        }

        internal static int Revision { get; private set; }

        internal static IDetectionTrack Current() {
            var shared = Graph.Shared ?? throw new InvalidOperationException("The track graph is unavailable");
            if (!ReferenceEquals(shared, subscribed) || cache == null) Subscribe(shared);
            return cache;
        }

        internal static void Invalidate() => cache?.Clear();

        internal static IReadOnlyList<Vector3> PreviewRoute(SpanRange range) {
            Current();
            var track = new CrossingDetectionTrack(subscribed);
            if (!track.HasRoute(range.From, range.To)) return Array.Empty<Vector3>();
            var points = new List<Vector3>();
            subscribed.FindPoints(track.Clamped(range.From), track.Clamped(range.To), SamplerStep, Caller, points);
            return points;
        }

        internal static ICircuitTrack Routes() {
            Current();
            return new CrossingDetectionTrack(subscribed);
        }

        // The segments TrackSpan routes through, from FindPoints as UpdateCachedPointsIfNeeded calls it.
        public IReadOnlyList<RouteSegment> Route(TrackLocation from, TrackLocation to) {
            var known = graph.GetSegment(from.Segment) != null && graph.GetSegment(to.Segment) != null;
            if (!known || !HasRoute(from, to)) return Array.Empty<RouteSegment>();
            var segments = new List<TrackSegment>();
            graph.FindPoints(Clamped(from), Clamped(to), SamplerStep, Caller, new List<Vector3>(), segments);
            return segments.Select(Of).ToArray();
        }

        public string SwitchStem(string node) {
            var found = String.IsNullOrWhiteSpace(node) ? null : graph.GetNode(node);
            return found != null && graph.DecodeSwitchAt(found, out var enter, out _, out _) ? enter?.id : null;
        }

        public double? SegmentLength(string segment) {
            var found = graph.GetSegment(segment);
            return found == null ? (double?)null : found.GetLength();
        }

        public bool HasRoute(TrackLocation lower, TrackLocation upper) {
            var route = graph.FindRoute(Clamped(lower), Clamped(upper), HeuristicCosts.TrackSpan, maxIterations: SpanIterations);
            return route.Count > 1;
        }

        static void Subscribe(Graph shared) {
            if (subscribed != null) subscribed.NodeDidChange -= NodeChanged;
            shared.NodeDidChange += NodeChanged;
            subscribed = shared;
            Revision++;
            cache = new DetectionRouteCache(new CrossingDetectionTrack(shared));
        }

        static void NodeChanged(TrackNode node) {
            Invalidate();
            Revision++;
        }

        static RouteSegment Of(TrackSegment segment) {
            return new RouteSegment(segment.id, segment.GetLength(), segment.a?.id, segment.b?.id, segment.speedLimit);
        }

        Location Clamped(TrackLocation at) {
            var segment = graph.GetSegment(at.Segment) ?? throw new InvalidOperationException($"Segment {at.Segment} is missing");
            var end = at.End == "a" ? TrackSegment.End.A : TrackSegment.End.B;
            return new Location(segment, (float)at.Distance, end).Clamped();
        }
    }
}
