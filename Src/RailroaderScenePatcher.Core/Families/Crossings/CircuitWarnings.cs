// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Families.Crossings;

/// <summary>
/// The circuit faults that Preview names as warnings: the game runs such a circuit, so none of them blocks Apply.
/// The controller holds the gates down only while a car overlaps the island span, and an approach span warns from the
/// moment its nearest car is within the lights warning time of the crossing (GradeCrossingController.UpdateCircuit).
/// </summary>
public enum CircuitWarningKind { IslandMisses, ApproachShort }
/// <summary>One warning: what it is about, its numbers and the sentence Preview shows.</summary>
public sealed class CircuitWarning {
    internal CircuitWarning(CircuitWarningKind kind, string text) { Kind = kind; Text = text; }
    public CircuitWarningKind Kind { get; }
    internal string Text { get; }
    /// <summary>For IslandMisses: the stretch of the crossing pad, in route coordinates, that the island span misses.</summary>
    public (double From, double To)? MissedPad { get; internal set; }
    /// <summary>For IslandMisses: the stretch of the road, in route coordinates, that the island span misses.</summary>
    public (double From, double To)? MissedRoad { get; internal set; }
    /// <summary>For ApproachShort: the approach's role as <see cref="CircuitCoverage.Roles"/> names it.</summary>
    public string? Role { get; internal set; }
    public double Length { get; internal set; }
    public double Needed { get; internal set; }
    public int LineSpeed { get; internal set; }
}
/// <summary>One approach span's line speed check: the numbers that decide whether Preview warns that it is short.</summary>
public sealed class ApproachCheck {
    internal ApproachCheck(int role, double length, IReadOnlyList<(string Segment, int SpeedLimit)> speedLimits, int lineSpeed,
        bool ownLimit, double needed, double warningTime, bool warns) {
        Role = role; Length = length; SpeedLimits = speedLimits; LineSpeed = lineSpeed; OwnLimit = ownLimit;
        Needed = needed; WarningTime = warningTime; Warns = warns;
    }
    /// <summary>The approach's index in the circuit's ranges: 0 for approach A, 2 for approach B.</summary>
    public int Role { get; }
    public double Length { get; }
    /// <summary>The segments on the approach in route order, with their own speed limit in mph, 0 when they set none.</summary>
    public IReadOnlyList<(string Segment, int SpeedLimit)> SpeedLimits { get; }
    public int LineSpeed { get; }
    /// <summary>True when the line speed is a segment's own speed limit, false when it is the default for a track without one.</summary>
    public bool OwnLimit { get; }
    public double Needed { get; }
    public double WarningTime { get; }
    public bool Warns { get; }
}
public static class CircuitWarnings {
    /// <summary>The game's TrackSegment.DefaultRailroadSpeedLimitMph: the speed limit of a track that sets none of its own.</summary>
    public const int DefaultLineSpeed = 45;
    const double MetresPerSecondPerMph = 0.44704;
    const double Tolerance = 0.1;

    /// <summary>
    /// Checks the ranges of approach A, the island span and approach B. The crossing pad and the road nearest the crossing
    /// controller count, as for the island span proposal. A span that doesn't lie on the route and a missing lights warning
    /// time skip the checks that need them. A preview without all three spans gets the checks of its approaches but no warnings.
    /// </summary>
    public static IReadOnlyList<CircuitWarning> Check(CircuitRoute route, IReadOnlyList<SpanRange> ranges, IEnumerable<RoutePad>? pads,
        IEnumerable<RoadCrossing>? roads, double? lightsWarningTime) => Check(route, ranges, pads, roads, lightsWarningTime, out _);

    /// <summary>The same check, which also gives the approach checks behind its approach warnings.</summary>
    /// <param name="approaches">The approach checks that the approach warnings come from, for a caller that also reports them.</param>
    public static IReadOnlyList<CircuitWarning> Check(CircuitRoute route, IReadOnlyList<SpanRange> ranges, IEnumerable<RoutePad>? pads,
        IEnumerable<RoadCrossing>? roads, double? lightsWarningTime, out IReadOnlyList<ApproachCheck> approaches) {
        var found = new List<CircuitWarning>();
        if (route == null || ranges == null || ranges.Count != 3) {
            approaches = Array.Empty<ApproachCheck>();
            return found;
        }
        var checks = Approaches(route, ranges, lightsWarningTime);
        approaches = checks;
        if (ranges.Any(range => range == null)) return found;
        var island = Stretch(route, ranges[1]);
        if (island != null) {
            var missed = new List<string>();
            (double From, double To)? missedPad = null, missedRoad = null;
            var pad = (pads ?? Enumerable.Empty<RoutePad>()).Select(p => new { Pad = p, Along = route.Coordinate(p.At) }).Where(p => p.Along != null).OrderBy(p => p.Pad.Away).FirstOrDefault();
            if (pad is { Along: double along } && !Covers(island.Value, along, pad.Pad.Width)) {
                missedPad = Extent(along, pad.Pad.Width);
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
        foreach (var check in checks) {
            if (!check.Warns) continue;
            var role = check.Role;
            double length = check.Length, needed = check.Needed;
            found.Add(new CircuitWarning(CircuitWarningKind.ApproachShort, CircuitCoverage.RoleCaption(CircuitCoverage.Roles[role]) + " is "
                + Meters(length) + " long, " + Meters(needed - length) + " shorter than the " + Meters(needed)
                + " a train covers in the lights warning time of " + ShownNumber.Text(Math.Round(check.WarningTime, 1))
                + " s at a line speed of " + check.LineSpeed + " mph ("
                + (check.OwnLimit ? "the lowest speed limit on the span" : "a track on the span has no speed limit")
                + "). The crossing warns late for a train at line speed. To extend this approach span, click "
                + (role == 0 ? "Pick start" : "Pick end") + " and click the track farther from the crossing.") {
                Role = CircuitCoverage.Roles[role], Length = length, Needed = needed, LineSpeed = check.LineSpeed,
            });
        }
        return found;
    }

    static List<ApproachCheck> Approaches(CircuitRoute route, IReadOnlyList<SpanRange> ranges, double? lightsWarningTime) {
        var checks = new List<ApproachCheck>();
        if (!(lightsWarningTime is double time && time > 0)) return checks;
        foreach (var role in new[] { 0, 2 }) {
            if (ranges[role] == null || !(Stretch(route, ranges[role]) is { } approach)) continue;
            var length = approach.To - approach.From;
            var limits = route.SpeedLimits(approach.From, approach.To);
            var speed = limits.Count == 0 ? DefaultLineSpeed
                : limits.Min(limit => limit.SpeedLimit > 0 ? limit.SpeedLimit : DefaultLineSpeed);
            var ownLimit = limits.Any(limit => limit.SpeedLimit > 0 && limit.SpeedLimit == speed);
            var needed = speed * MetresPerSecondPerMph * time;
            checks.Add(new ApproachCheck(role, length, limits, speed, ownLimit, needed, time, length < needed - Tolerance));
        }
        return checks;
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
