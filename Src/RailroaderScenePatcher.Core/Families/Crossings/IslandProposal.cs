// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;

namespace RailroaderScenePatcher.Core.Families.Crossings {
    public enum IslandBasis { Current, Pad, Road, Click, Entered }
    // An island span in route coordinates.
    public sealed class IslandSpan {
        public IslandSpan(double from, double to, IslandBasis basis) {
            From = from;
            To = to;
            Basis = basis;
        }
        public double From { get; }
        public double To { get; }
        public double Center => (From + To) / 2;
        public double Length => To - From;
        public IslandBasis Basis { get; }
    }
    // A crossing pad: its marker location, its width along the track and its distance from the crossing controller.
    public sealed class RoutePad {
        public RoutePad(TrackLocation at, double width, double away) {
            At = at;
            Width = width;
            Away = away;
        }
        public TrackLocation At { get; }
        public double Width { get; }
        public double Away { get; }
    }
    public sealed class RoadPoint {
        public RoadPoint(double x, double z, double width) {
            X = x;
            Z = z;
            Width = width;
        }
        public double X { get; }
        public double Z { get; }
        public double Width { get; }
    }
    // A point of the circuit route on the map: its route coordinate and its horizontal position.
    public sealed class RoutePoint {
        public RoutePoint(double along, double x, double z) {
            Along = along;
            X = x;
            Z = z;
        }
        public double Along { get; }
        public double X { get; }
        public double Z { get; }
    }
    // Where a road crosses the circuit route: its route coordinate, the length of track the road covers, and its distance from
    // the crossing controller.
    public sealed class RoadCrossing {
        public RoadCrossing(double along, double footprint, double away) {
            Along = along;
            Footprint = footprint;
            Away = away;
        }
        public double Along { get; }
        public double Footprint { get; }
        public double Away { get; }
    }
    // Proposes an island span that covers the road with a margin. The base-game islands are centred on their crossing pad within
    // 0.3 m and are 1.3 to 5.1 m longer than it, so the margins below are a convention, not a game rule.
    public static class IslandProposal {
        public const double PadMargin = 3, RoadMargin = 4, ClickLength = 11, ApproachRoom = 1, MinimumLength = 1;
        // A road crossed at less than this angle gets the footprint of this angle.
        const double SmallestSine = 0.17;

        // Centred on the crossing pad on the route, else on the road, else on a click; the candidate nearest the crossing controller wins.
        public static IslandSpan Propose(CircuitRoute route, IEnumerable<RoutePad> pads, IEnumerable<RoadCrossing> roads,
            TrackLocation click) {
            if (route == null) return null;
            var pad = NearestPad(route, pads);
            if (pad != null) return Fit(route, pad.Value.Along, pad.Value.Pad.Width + PadMargin, IslandBasis.Pad);
            var road = NearestRoad(route, roads);
            if (road != null) return Fit(route, road.Along, road.Footprint + RoadMargin, IslandBasis.Road);
            var clicked = click == null ? null : route.Coordinate(click);
            return clicked == null ? null : Fit(route, clicked.Value, ClickLength, IslandBasis.Click);
        }
        // The crossing pad and the road that count for a circuit route: those on it nearest the crossing controller.
        internal static (RoutePad Pad, double Along)? NearestPad(CircuitRoute route, IEnumerable<RoutePad> pads) {
            var nearest = (pads ?? Enumerable.Empty<RoutePad>())
                .Select(pad => (Pad: pad, Along: route.Coordinate(pad.At)))
                .Where(candidate => candidate.Along != null)
                .OrderBy(candidate => candidate.Pad.Away)
                .FirstOrDefault();
            return nearest.Pad == null ? ((RoutePad, double)?)null : (nearest.Pad, nearest.Along.Value);
        }
        internal static RoadCrossing NearestRoad(CircuitRoute route, IEnumerable<RoadCrossing> roads) =>
            (roads ?? Enumerable.Empty<RoadCrossing>())
            .Where(road => road.Along >= 0 && road.Along <= route.Length)
            .OrderBy(road => road.Away)
            .FirstOrDefault();
        // Keeps the island span on the route with room for both approach spans; null when the route is too short for one.
        public static IslandSpan Fit(CircuitRoute route, double center, double length, IslandBasis basis) {
            var room = route.Length - 2 * ApproachRoom;
            if (room < MinimumLength) return null;
            length = Math.Max(MinimumLength, Math.Min(room, length));
            var from = Math.Max(ApproachRoom, Math.Min(route.Length - ApproachRoom - length, center - length / 2));
            return new IslandSpan(from, from + length, basis);
        }
        // Road centre lines cross the route's line on the map; a skew road covers more track than its width.
        public static IReadOnlyList<RoadCrossing> Roads(IReadOnlyList<RoutePoint> line, IEnumerable<IReadOnlyList<RoadPoint>> roads,
            double crossingX, double crossingZ) {
            var found = new List<RoadCrossing>();
            if (line == null) return found;
            foreach (var road in roads ?? Enumerable.Empty<IReadOnlyList<RoadPoint>>()) {
                for (var j = 0; road != null && j + 1 < road.Count; j++) {
                    RoadPoint q = road[j], r = road[j + 1];
                    double ex = r.X - q.X, ez = r.Z - q.Z;
                    for (var i = 0; i + 1 < line.Count; i++) {
                        RoutePoint a = line[i], b = line[i + 1];
                        double dx = b.X - a.X, dz = b.Z - a.Z;
                        var cross = dx * ez - dz * ex;
                        var lengths = Math.Sqrt(dx * dx + dz * dz) * Math.Sqrt(ex * ex + ez * ez);
                        if (lengths <= 0 || Math.Abs(cross) < 1e-9 * lengths) continue;
                        var t = ((q.X - a.X) * ez - (q.Z - a.Z) * ex) / cross;
                        var u = ((q.X - a.X) * dz - (q.Z - a.Z) * dx) / cross;
                        if (t < 0 || t > 1 || u < 0 || u > 1) continue;
                        double x = a.X + t * dx, z = a.Z + t * dz;
                        var width = q.Width + u * (r.Width - q.Width);
                        var sine = Math.Max(SmallestSine, Math.Abs(cross) / lengths);
                        var away = Math.Sqrt((x - crossingX) * (x - crossingX) + (z - crossingZ) * (z - crossingZ));
                        found.Add(new RoadCrossing(a.Along + t * (b.Along - a.Along), width / sine, away));
                    }
                }
            }
            return found;
        }
    }
}
