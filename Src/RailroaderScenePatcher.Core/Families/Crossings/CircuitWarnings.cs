// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Families.Crossings {
    // The circuit faults that Preview names as warnings: the game runs such a circuit, so none of them blocks Apply.
    // The controller holds the gates down only while a car overlaps the island span, and an approach span warns from the
    // moment its nearest car is within the lights warning time of the crossing (GradeCrossingController.UpdateCircuit).
    internal enum CircuitWarningKind { IslandMisses, ApproachShort }
    // One warning: what it is about, its numbers and the sentence Preview shows.
    internal sealed class CircuitWarning {
        internal CircuitWarning(CircuitWarningKind kind, string text) { Kind = kind; Text = text; }
        public CircuitWarningKind Kind { get; }
        public string Text { get; }
        // For IslandMisses: the stretch of the crossing pad and of the road, in route coordinates, that the island span misses.
        public (double From, double To)? MissedPad { get; internal set; }
        public (double From, double To)? MissedRoad { get; internal set; }
        // For ApproachShort: the approach's role as CircuitCoverage.Roles names it, its length, the length needed and the line speed used.
        public string Role { get; internal set; }
        public double Length { get; internal set; }
        public double Needed { get; internal set; }
        public double Shortfall => Needed - Length;
        public int LineSpeed { get; internal set; }
        public override string ToString() => Text;
    }
    public static class CircuitWarnings {
        // TrackSegment.DefaultRailroadSpeedLimitMph: the speed limit of a track that sets none of its own.
        public const int DefaultLineSpeed = 45;
        const double MetresPerSecondPerMph = 0.44704;
        // Less than this is rounding in the road and pad geometry, not a fault.
        const double Tolerance = 0.1;

        // Ranges are approach A, the island span and approach B. The crossing pad and the road nearest the crossing controller
        // count, as for the island span proposal. A span that doesn't lie on the route and a missing lights warning time
        // skip the checks that need them.
        internal static IReadOnlyList<CircuitWarning> Check(CircuitRoute route, IReadOnlyList<SpanRange> ranges, IEnumerable<RoutePad> pads, IEnumerable<RoadCrossing> roads, double? lightsWarningTime) {
            var found = new List<CircuitWarning>();
            if (route == null || ranges == null || ranges.Count != 3 || ranges.Any(range => range == null)) return found;
            var island = Stretch(route, ranges[1]);
            if (island != null) {
                var missed = new List<string>();
                (double From, double To)? missedPad = null, missedRoad = null;
                var pad = (pads ?? Enumerable.Empty<RoutePad>()).Select(p => new { Pad = p, Along = route.Coordinate(p.At) }).Where(p => p.Along != null).OrderBy(p => p.Pad.Away).FirstOrDefault();
                if (pad != null && !Covers(island.Value, pad.Along.Value, pad.Pad.Width)) {
                    missedPad = Extent(pad.Along.Value, pad.Pad.Width);
                    missed.Add("the crossing pad (" + Range(missedPad.Value.From, missedPad.Value.To) + ")");
                }
                var road = (roads ?? Enumerable.Empty<RoadCrossing>()).Where(r => r.Along >= 0 && r.Along <= route.Length).OrderBy(r => r.Away).FirstOrDefault();
                if (road != null && !Covers(island.Value, road.Along, road.Footprint)) {
                    missedRoad = Extent(road.Along, road.Footprint);
                    missed.Add("the road (" + Range(missedRoad.Value.From, missedRoad.Value.To) + ")");
                }
                if (missed.Count > 0)
                    found.Add(new CircuitWarning(CircuitWarningKind.IslandMisses, "The island span (" + Range(island.Value.From, island.Value.To) + " along the circuit route) doesn't cover " + String.Join(" or ", missed)
                        + ". The gates can rise while a car stands on that part of the road. Move or resize the island span to cover it.") {
                        MissedPad = missedPad, MissedRoad = missedRoad,
                    });
            }
            if (lightsWarningTime is double time && time > 0) {
                foreach (var role in new[] { 0, 2 }) {
                    var approach = Stretch(route, ranges[role]);
                    if (approach == null) continue;
                    var length = approach.Value.To - approach.Value.From;
                    var speed = route.LowestSpeedLimit(approach.Value.From, approach.Value.To, DefaultLineSpeed, out var ownLimit);
                    var needed = speed * MetresPerSecondPerMph * time;
                    if (length >= needed - Tolerance) continue;
                    found.Add(new CircuitWarning(CircuitWarningKind.ApproachShort, CircuitCoverage.RoleCaption(CircuitCoverage.Roles[role]) + " is " + Meters(length) + " long, " + Meters(needed - length) + " shorter than the " + Meters(needed)
                        + " a train covers in the lights warning time of " + ShownNumber.Text(Math.Round(time, 1)) + " s at a line speed of " + speed + " mph ("
                        + (ownLimit ? "the lowest speed limit on the span" : "a track on the span has no speed limit")
                        + "). The crossing warns late for a train at line speed. To extend this approach span, click "
                        + (role == 0 ? "Pick start" : "Pick end") + " and click the track farther from the crossing.") {
                        Role = CircuitCoverage.Roles[role], Length = length, Needed = needed, LineSpeed = speed,
                    });
                }
            }
            return found;
        }
        static (double From, double To)? Stretch(CircuitRoute route, SpanRange range) {
            var from = route.Coordinate(range.From); var to = route.Coordinate(range.To);
            if (from == null || to == null) return null;
            return (Math.Min(from.Value, to.Value), Math.Max(from.Value, to.Value));
        }
        static bool Covers((double From, double To) island, double center, double width) =>
            island.From <= center - width / 2 + Tolerance && island.To >= center + width / 2 - Tolerance;
        static (double From, double To) Extent(double center, double width) => (center - width / 2, center + width / 2);
        static string Range(double from, double to) => ShownNumber.Text(Math.Round(from, 1)) + " to " + Meters(to);
        static string Meters(double value) => ShownNumber.Text(Math.Round(value, 1)) + " m";
    }
}
