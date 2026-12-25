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

public enum UncheckedCircuitPart
{
    None,
    IslandOffRoute,
    ApproachOffRoute,
    Pads,
    Roads,
    PadsAndRoads,
    LightsWarningTime,
    Circuit,
}

public sealed class CircuitWarning
{
    internal CircuitWarning(CircuitWarningKind kind)
    {
        Kind = kind;
    }

    public CircuitWarningKind Kind { get; }
    public UncheckedCircuitPart Unchecked { get; internal set; }
    internal string? Reason { get; set; }
    internal (double From, double To) Island { get; set; }
    public (double From, double To)? MissedPad { get; internal set; }
    public (double From, double To)? MissedRoad { get; internal set; }
    public CircuitRole Role { get; internal set; }
    public double Length { get; internal set; }
    public double Needed { get; internal set; }
    internal double WarningTime { get; set; }
    public int LineSpeed { get; internal set; }
    internal bool TrackSetsSpeed { get; set; }

    internal string Text =>
        Kind switch
        {
            CircuitWarningKind.IslandMisses => MissesText,
            CircuitWarningKind.ApproachShort => ShortText,
            _ => UncheckedText,
        };

    string RoleCaption => CircuitCoverage.RoleCaption(CircuitCoverage.Key(Role));

    string MissesText =>
        "The island span ("
        + Range(Island)
        + " along the circuit route) doesn't cover "
        + String.Join(
            " or ",
            new[]
            {
                MissedPad is { } pad ? "the crossing pad (" + Range(pad) + ")" : null,
                MissedRoad is { } road ? "the road (" + Range(road) + ")" : null,
            }.Where(part => part != null)
        )
        + ". The gates can rise while a car stands on that part of the road. Move or resize the island span to cover it.";

    string ShortText =>
        RoleCaption
        + " is "
        + Meters(Length)
        + " long. It needs another "
        + Meters(Needed - Length)
        + ". A train at line speed travels "
        + Meters(Needed)
        + " during the lights warning time of "
        + DisplayText.Number(Math.Round(WarningTime, 1))
        + " s. The check uses "
        + LineSpeed
        + " mph "
        + (
            TrackSetsSpeed
                ? "because it's the lowest speed limit on the span."
                : "as the default for track without a speed limit of its own."
        )
        + " At that speed, the crossing warns too late. To extend this approach span, click "
        + (Role == CircuitRole.ApproachA ? "Pick start" : "Pick end")
        + ", click the track farther from the crossing, then click Confirm.";

    string UncheckedText =>
        Unchecked switch
        {
            UncheckedCircuitPart.IslandOffRoute =>
                "The island span doesn't lie on the circuit route, so the patcher didn't check whether it covers the crossing pad and the road.",
            UncheckedCircuitPart.ApproachOffRoute => RoleCaption
                + " doesn't lie on the circuit route, so the patcher didn't check whether it's long enough.",
            UncheckedCircuitPart.Pads => Unread("crossing pads"),
            UncheckedCircuitPart.Roads => Unread("roads"),
            UncheckedCircuitPart.PadsAndRoads => Unread("crossing pads and roads"),
            UncheckedCircuitPart.LightsWarningTime =>
                "The patcher couldn't read the crossing's lights warning time, so it didn't check whether the approach spans are long enough.",
            _ => "The patcher couldn't check this circuit for warnings: " + Reason,
        };

    static string Unread(string what) =>
        "The patcher couldn't read the " + what + ", so it didn't check whether the island span covers them.";

    static string Range((double From, double To) at) =>
        DisplayText.Number(Math.Round(at.From, 1)) + " to " + Meters(at.To);

    static string Meters(double value) => DisplayText.Number(Math.Round(value, 1)) + " m";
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
            found.Add(Unchecked(UncheckedCircuitPart.IslandOffRoute));
        else
        {
            if (pads == null || roads == null)
                found.Add(
                    Unchecked(
                        roads != null ? UncheckedCircuitPart.Pads
                        : pads != null ? UncheckedCircuitPart.Roads
                        : UncheckedCircuitPart.PadsAndRoads
                    )
                );
            var missed = new CircuitWarning(CircuitWarningKind.IslandMisses) { Island = island.Value };
            if (IslandProposal.NearestPad(route, pads) is { } pad && !Covers(island.Value, pad.Along, pad.Pad.Width))
                missed.MissedPad = Extent(pad.Along, pad.Pad.Width);
            var road = IslandProposal.NearestRoad(route, roads);
            if (road != null && !Covers(island.Value, road.Along, road.Footprint))
                missed.MissedRoad = Extent(road.Along, road.Footprint);
            if (missed.MissedPad != null || missed.MissedRoad != null)
                found.Add(missed);
        }
        if (lightsWarningTime is not double time)
            found.Add(Unchecked(UncheckedCircuitPart.LightsWarningTime));
        else if (time > 0)
        {
            foreach (var role in new[] { CircuitRole.ApproachA, CircuitRole.ApproachB })
            {
                var approach = Stretch(route, ranges[(int)role]);
                if (approach == null)
                {
                    found.Add(Unchecked(UncheckedCircuitPart.ApproachOffRoute, role));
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
                    new CircuitWarning(CircuitWarningKind.ApproachShort)
                    {
                        Role = role,
                        Length = length,
                        Needed = needed,
                        WarningTime = time,
                        LineSpeed = speed,
                        TrackSetsSpeed = ownLimit,
                    }
                );
            }
        }
        return found;
    }

    internal static CircuitWarning CheckFailed(string reason) =>
        new CircuitWarning(CircuitWarningKind.NotChecked) { Unchecked = UncheckedCircuitPart.Circuit, Reason = reason };

    static CircuitWarning Unchecked(UncheckedCircuitPart part, CircuitRole role = CircuitRole.Island) =>
        new CircuitWarning(CircuitWarningKind.NotChecked) { Unchecked = part, Role = role };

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
}
