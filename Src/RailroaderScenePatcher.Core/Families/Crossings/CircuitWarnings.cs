// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Families.Crossings;

public enum CircuitWarningKind
{
    IslandMisses,
    ApproachShort,
    NotChecked,
}

public sealed class CircuitWarning
{
    internal CircuitWarning(CircuitWarningKind kind, string text)
    {
        Kind = kind;
        Text = text;
    }

    public CircuitWarningKind Kind { get; }
    internal string Text { get; }
    public (double From, double To)? MissedPad { get; internal set; }
    public (double From, double To)? MissedRoad { get; internal set; }
    public string? Role { get; internal set; }
    public double Length { get; internal set; }
    public double Needed { get; internal set; }
    public int LineSpeed { get; internal set; }
}

public static class CircuitWarnings
{
    public const int DefaultLineSpeed = 45;
    const double MetresPerSecondPerMph = 0.44704;
    const double Tolerance = 0.1;

    public static IReadOnlyList<CircuitWarning> Check(
        CircuitRoute route,
        IReadOnlyList<SpanRange> ranges,
        IEnumerable<RoutePad>? pads,
        IEnumerable<RoadCrossing>? roads,
        double? lightsWarningTime
    )
    {
        var found = new List<CircuitWarning>();
        var island = Stretch(route, ranges[1]);
        if (island == null)
            found.Add(
                Unchecked(
                    "The island span doesn't lie on the circuit route, so the patcher didn't check whether it covers the crossing pad and the road."
                )
            );
        else
        {
            if (pads == null || roads == null)
                found.Add(
                    Unchecked(
                        "The patcher couldn't read the "
                            + (
                                roads != null ? "crossing pads"
                                : pads != null ? "roads"
                                : "crossing pads and roads"
                            )
                            + ", so it didn't check whether the island span covers them."
                    )
                );
            var missed = new List<string>();
            (double From, double To)? missedPad = null,
                missedRoad = null;
            var pad = (pads ?? Enumerable.Empty<RoutePad>())
                .Select(p => new { Pad = p, Along = route.Coordinate(p.At) })
                .Where(p => p.Along != null)
                .OrderBy(p => p.Pad.Away)
                .FirstOrDefault();
            if (pad is { Along: double along } && !Covers(island.Value, along, pad.Pad.Width))
            {
                missedPad = Extent(along, pad.Pad.Width);
                missed.Add("the crossing pad (" + Range(missedPad.Value.From, missedPad.Value.To) + ")");
            }
            var road = (roads ?? Enumerable.Empty<RoadCrossing>())
                .Where(r => r.Along >= 0 && r.Along <= route.Length)
                .OrderBy(r => r.Away)
                .FirstOrDefault();
            if (road != null && !Covers(island.Value, road.Along, road.Footprint))
            {
                missedRoad = Extent(road.Along, road.Footprint);
                missed.Add("the road (" + Range(missedRoad.Value.From, missedRoad.Value.To) + ")");
            }
            if (missed.Count > 0)
                found.Add(
                    new CircuitWarning(
                        CircuitWarningKind.IslandMisses,
                        "The island span ("
                            + Range(island.Value.From, island.Value.To)
                            + " along the circuit route) doesn't cover "
                            + String.Join(" or ", missed)
                            + ". The gates can rise while a car stands on that part of the road. Move or resize the island span to cover it."
                    )
                    {
                        MissedPad = missedPad,
                        MissedRoad = missedRoad,
                    }
                );
        }
        if (lightsWarningTime is not double time)
            found.Add(
                Unchecked(
                    "The patcher couldn't read the crossing's lights warning time, so it didn't check whether the approach spans are long enough."
                )
            );
        else if (time > 0)
        {
            foreach (var role in new[] { 0, 2 })
            {
                var approach = Stretch(route, ranges[role]);
                if (approach == null)
                {
                    found.Add(
                        Unchecked(
                            CircuitCoverage.RoleCaption(CircuitCoverage.Roles[role])
                                + " doesn't lie on the circuit route, so the patcher didn't check whether it's long enough."
                        )
                    );
                    continue;
                }
                var length = approach.Value.To - approach.Value.From;
                var speed = route.LowestSpeedLimit(
                    approach.Value.From,
                    approach.Value.To,
                    DefaultLineSpeed,
                    out var ownLimit
                );
                var needed = speed * MetresPerSecondPerMph * time;
                if (length >= needed - Tolerance)
                    continue;
                found.Add(
                    new CircuitWarning(
                        CircuitWarningKind.ApproachShort,
                        CircuitCoverage.RoleCaption(CircuitCoverage.Roles[role])
                            + " is "
                            + Meters(length)
                            + " long. It needs another "
                            + Meters(needed - length)
                            + ". A train at line speed travels "
                            + Meters(needed)
                            + " during the lights warning time of "
                            + DisplayText.Number(Math.Round(time, 1))
                            + " s. The check uses "
                            + speed
                            + " mph "
                            + (
                                ownLimit
                                    ? "because it's the lowest speed limit on the span."
                                    : "as the default for track without a speed limit of its own."
                            )
                            + " At that speed, the crossing warns too late. To extend this approach span, click "
                            + (role == 0 ? "Pick start" : "Pick end")
                            + ", click the track farther from the crossing, then click Confirm."
                    )
                    {
                        Role = CircuitCoverage.Roles[role],
                        Length = length,
                        Needed = needed,
                        LineSpeed = speed,
                    }
                );
            }
        }
        return found;
    }

    internal static CircuitWarning CheckFailed(string reason) =>
        Unchecked("The patcher couldn't check this circuit for warnings: " + reason);

    static CircuitWarning Unchecked(string text) => new CircuitWarning(CircuitWarningKind.NotChecked, text);

    static (double From, double To)? Stretch(CircuitRoute route, SpanRange range)
    {
        var from = route.Coordinate(range.From);
        var to = route.Coordinate(range.To);
        if (from == null || to == null)
            return null;
        return (Math.Min(from.Value, to.Value), Math.Max(from.Value, to.Value));
    }

    static bool Covers((double From, double To) island, double center, double width) =>
        island.From <= center - width / 2 + Tolerance && island.To >= center + width / 2 - Tolerance;

    static (double From, double To) Extent(double center, double width) => (center - width / 2, center + width / 2);

    static string Range(double from, double to) => DisplayText.Number(Math.Round(from, 1)) + " to " + Meters(to);

    static string Meters(double value) => DisplayText.Number(Math.Round(value, 1)) + " m";
}
