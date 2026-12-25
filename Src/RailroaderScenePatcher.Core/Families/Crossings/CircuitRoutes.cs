// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Families.Crossings;

public interface ICircuitTrack : ICircuitRoutes
{
    string? SwitchStem(string? node);
}

public sealed class CircuitRoute
{
    sealed class Leg
    {
        internal Leg(RouteSegment segment, bool fromA, double start = 0)
        {
            Segment = segment;
            FromA = fromA;
            Start = start;
        }

        internal RouteSegment Segment { get; }
        internal bool FromA { get; }
        internal double Start { get; }
    }

    const double Tolerance = 0.01;
    readonly Leg[] legs;
    readonly double origin;

    CircuitRoute(Leg[] legs, double origin, double length)
    {
        this.legs = legs;
        this.origin = origin;
        Length = length;
    }

    public double Length { get; }
    public IReadOnlyList<string> Segments => legs.Select(leg => leg.Segment.Segment).ToArray();

    public const string Incomplete = "Pick the start and the end of the circuit route first.";
    const string Again = " Click Pick start or Pick end, click the track again, then click Confirm.";
    public const string NoRoute =
        "The game couldn't find a route between the start and the end. Both points must be on one line of track that a train can follow "
        + "without reversing. Don't pick points on different branches of the same switch or on separate tracks. "
        + "Make sure the points aren't too far apart."
        + Again;

    internal static CircuitRoute? Between(
        TrackLocation start,
        TrackLocation end,
        ICircuitTrack routes,
        out CircuitFault? fault
    )
    {
        fault = null;
        var found = (routes.Route(start, end) ?? Array.Empty<RouteSegment>()).ToList();
        if (found.Count == 0 || found.Any(segment => segment == null))
        {
            fault = new CircuitFault(CircuitFaultKind.NoRoute, NoRoute);
            return null;
        }
        if (found[0].Segment != start.Segment)
            found.Reverse();
        var route = Chain(found, start, end);
        var turn = route?.TurnBack(routes);
        if (route != null && turn == null)
            return route;
        if (turn != null)
        {
            fault = TurnsBack(turn.Value, "The circuit route between the start and the end", PickTrunk);
            return null;
        }
        var joinsEnds = found[0].Segment == start.Segment && found[found.Count - 1].Segment == end.Segment;
        fault = joinsEnds
            ? new CircuitFault(
                CircuitFaultKind.SamePoint,
                "The circuit route starts and ends at the same point." + Again
            )
            : new CircuitFault(CircuitFaultKind.NoRoute, NoRoute);
        return null;
    }

    public const string NotAlongOneRoute =
        "This circuit's spans don't share a circuit route. Pick a start and an end to rebuild them.";
    internal const string TrackUnavailable =
        "The patcher couldn't find the circuit route because it couldn't read the track. Close the circuit editor and reopen it.";
    const string PickTrunk =
        " Click Pick start or Pick end, then click the track that leads into that switch instead of one of its "
        + "branches. Click Confirm.";
    const string Rebuild = " Pick a start and an end to rebuild them.";

    internal static CircuitRoute? Current(
        IReadOnlyList<SpanRange>? stored,
        ICircuitTrack? routes,
        out IslandSpan? island,
        out CircuitFault? fault
    )
    {
        island = null;
        if (routes == null)
        {
            fault = new CircuitFault(CircuitFaultKind.TrackUnavailable, TrackUnavailable);
            return null;
        }
        fault = new CircuitFault(CircuitFaultKind.NotAlongOneRoute, NotAlongOneRoute);
        if (stored == null || stored.Count != 3 || stored.Any(range => range == null))
            return null;
        var found = stored.Select(range => routes.Route(range.From, range.To)).ToArray();
        var unconnected = Array.FindIndex(found, route =>
            route == null || route.Count == 0 || route.Any(segment => segment == null)
        );
        if (unconnected >= 0)
        {
            fault = CircuitSpans.NotConnected(CircuitCoverage.Roles[unconnected]);
            return null;
        }
        foreach (var middle in new[] { found[1], found[1].Reverse().ToArray() })
        {
            var chain = found[0].Reverse().ToList();
            Join(chain, middle);
            Join(chain, found[2]);
            if (chain.Select(s => s.Segment).Distinct(StringComparer.Ordinal).Count() != chain.Count)
                continue;
            var route = Chain(chain, stored[0].To, stored[2].To);
            if (route == null)
                continue;
            var from = route.Coordinate(stored[1].From);
            var to = route.Coordinate(stored[1].To);
            if (from == null || to == null)
                continue;
            var turn = route.TurnBack(routes);
            if (turn != null)
            {
                fault = TurnsBack(turn.Value, "The circuit route for these spans", Rebuild);
                continue;
            }
            island = new IslandSpan(
                Math.Min(from.Value, to.Value),
                Math.Max(from.Value, to.Value),
                IslandBasis.Current
            );
            fault = null;
            return route;
        }
        return null;
    }

    static void Join(List<RouteSegment> chain, IReadOnlyList<RouteSegment> next)
    {
        var shared = Math.Min(chain.Count, next.Count);
        while (
            shared > 0
            && !chain
                .Skip(chain.Count - shared)
                .Select(s => s.Segment)
                .SequenceEqual(next.Take(shared).Select(s => s.Segment))
        )
            shared--;
        chain.AddRange(next.Skip(shared));
    }

    (string Before, string Next)? TurnBack(ICircuitTrack track)
    {
        for (var i = 1; i < legs.Length; i++)
        {
            Leg before = legs[i - 1],
                next = legs[i];
            var joint = before.FromA ? before.Segment.NodeB : before.Segment.NodeA;
            var stem = track.SwitchStem(joint);
            var throughStem = stem == null || stem == before.Segment.Segment || stem == next.Segment.Segment;
            if (!throughStem)
                return (before.Segment.Segment, next.Segment.Segment);
        }
        return null;
    }

    static CircuitFault TurnsBack((string Before, string Next) turn, string subject, string action)
    {
        var text =
            $"{subject} turns back at the switch where segment {turn.Before} meets segment {turn.Next}. No train can run "
            + $"from one branch of a switch onto the other.{action}";
        return new CircuitFault(CircuitFaultKind.TurnsBack, text);
    }

    static string? Other(RouteSegment segment, string? node) => segment.NodeA == node ? segment.NodeB : segment.NodeA;

    static double FromA(TrackLocation at, RouteSegment segment) =>
        at.End == "b" ? segment.Length - at.Distance : at.Distance;

    static CircuitRoute? Chain(List<RouteSegment> chain, TrackLocation start, TrackLocation end)
    {
        if (chain.Count == 0 || chain[0].Segment != start.Segment || chain[chain.Count - 1].Segment != end.Segment)
            return null;
        var legs = new Leg[chain.Count];
        if (chain.Count == 1)
            legs[0] = new Leg(chain[0], FromA(end, chain[0]) >= FromA(start, chain[0]));
        else
        {
            string? open =
                chain[1].Contains(chain[0].NodeB) ? chain[0].NodeB
                : chain[1].Contains(chain[0].NodeA) ? chain[0].NodeA
                : null;
            if (open == null)
                return null;
            legs[0] = new Leg(chain[0], open == chain[0].NodeB);
            for (var i = 1; i < chain.Count; i++)
            {
                if (!chain[i].Contains(open))
                    return null;
                legs[i] = new Leg(chain[i], open == chain[i].NodeA, legs[i - 1].Start + chain[i - 1].Length);
                open = Other(chain[i], open);
            }
        }
        double Along(Leg leg, TrackLocation at) =>
            leg.Start + (leg.FromA ? FromA(at, leg.Segment) : leg.Segment.Length - FromA(at, leg.Segment));
        var origin = Along(legs[0], start);
        var length = Along(legs[legs.Length - 1], end) - origin;
        return length > Tolerance ? new CircuitRoute(legs, origin, length) : null;
    }

    public TrackLocation At(double along, bool towardStart = false)
    {
        var at = origin + Math.Max(0, Math.Min(Length, along));
        var leg = towardStart
            ? legs.LastOrDefault(l => l.Start < at - 1e-9) ?? legs[0]
            : legs.FirstOrDefault(l => l.Start + l.Segment.Length > at + 1e-9) ?? legs[legs.Length - 1];
        var inside = Math.Max(0, Math.Min(leg.Segment.Length, at - leg.Start));
        return new TrackLocation(
            leg.Segment.Segment,
            "a",
            Math.Round(leg.FromA ? inside : leg.Segment.Length - inside, 3)
        );
    }

    internal SpanRange OutwardEnds()
    {
        TrackLocation from = At(0),
            to = At(Length, towardStart: true);
        var between = legs.Select(leg => leg.Segment)
            .SkipWhile(segment => segment.Segment != from.Segment)
            .Reverse()
            .SkipWhile(segment => segment.Segment != to.Segment)
            .Reverse()
            .ToArray();
        return InwardSpans.Orient(new SpanRange(from, to), between);
    }

    public double? Coordinate(TrackLocation? at)
    {
        if (at == null)
            return null;
        var leg = legs.FirstOrDefault(l => l.Segment.Segment == at.Segment);
        if (leg == null || (at.End != "a" && at.End != "b"))
            return null;
        var fromA = FromA(at, leg.Segment);
        var along = leg.Start + (leg.FromA ? fromA : leg.Segment.Length - fromA) - origin;
        return along < -Tolerance || along > Length + Tolerance ? (double?)null : Math.Max(0, Math.Min(Length, along));
    }

    public IReadOnlyList<SpanRange> Stretches(double from, double to)
    {
        var found = new List<SpanRange>();
        foreach (var leg in legs)
        {
            double low = Math.Max(from, leg.Start - origin),
                high = Math.Min(to, leg.Start - origin + leg.Segment.Length);
            if (high - low > Tolerance)
                found.Add(new SpanRange(At(low), At(high, towardStart: true)));
        }
        return found;
    }

    internal IReadOnlyList<string> Between(double from, double to, out ISet<string> touching)
    {
        double low = Math.Min(from, to),
            high = Math.Max(from, to);
        var inside = new List<string>();
        touching = new HashSet<string>(StringComparer.Ordinal);
        foreach (var leg in legs)
        {
            double start = leg.Start - origin,
                end = start + leg.Segment.Length;
            if (Math.Min(high, end) - Math.Max(low, start) > Tolerance)
                inside.Add(leg.Segment.Segment);
            else if (end >= low - Tolerance && start <= high + Tolerance)
                touching.Add(leg.Segment.Segment);
        }
        if (from > to)
            inside.Reverse();
        return inside;
    }

    internal int LowestSpeedLimit(double from, double to, int defaultLimit, out bool ownLimit)
    {
        var inside = new HashSet<string>(Between(from, to, out _), StringComparer.Ordinal);
        var segments = legs.Where(leg => inside.Contains(leg.Segment.Segment))
            .Select(leg => leg.Segment.SpeedLimit)
            .ToArray();
        var lowest =
            segments.Length == 0 ? defaultLimit : segments.Select(limit => limit > 0 ? limit : defaultLimit).Min();
        ownLimit = segments.Any(limit => limit > 0 && limit == lowest);
        return lowest;
    }
}

public enum CircuitFaultKind
{
    Incomplete,
    NoRoute,
    TurnsBack,
    SamePoint,
    NotAlongOneRoute,
    IslandOffRoute,
    NoSearchRoute,
    SearchDetour,
    PickStart,
    PickEnd,
    PlaceIsland,
    IslandNotNumbers,
    OffRoute,
    MissingAdditionId,
    AdditionExists,
    PreviewFailed,
    TrackUnavailable,
    RouteTooShort,
    IslandNoLength,
}

public sealed class CircuitFault
{
    internal CircuitFault(CircuitFaultKind kind, string text)
    {
        Kind = kind;
        Text = text;
    }

    public CircuitFaultKind Kind { get; }
    internal string Text { get; }
    internal StatusTone Tone =>
        Kind switch
        {
            CircuitFaultKind.IslandNotNumbers
            or CircuitFaultKind.IslandNoLength
            or CircuitFaultKind.MissingAdditionId => StatusTone.Warning,
            CircuitFaultKind.PreviewFailed => StatusTone.Bad,
            _ => StatusTone.Plain,
        };
}

public enum IslandBasis
{
    Current,
    Pad,
    Road,
    Click,
    Entered,
    Kept,
}

[Flags]
public enum CrossingSurfaces
{
    None = 0,
    Pads = 1,
    Roads = 2,
}

public readonly struct ProposedIsland(IslandSpan? span, CrossingSurfaces unread = CrossingSurfaces.None)
{
    public IslandSpan? Span { get; } = span;
    public CrossingSurfaces Unread { get; } = unread;
}

[Flags]
internal enum IslandChange
{
    None = 0,
    Moved = 1,
    Shortened = 2,
}

public sealed class IslandSpan
{
    public IslandSpan(double from, double to, IslandBasis basis)
        : this(from, to, basis, IslandChange.None) { }

    internal IslandSpan(double from, double to, IslandBasis basis, IslandChange change)
    {
        From = from;
        To = to;
        Basis = basis;
        Change = change;
    }

    public double From { get; }
    public double To { get; }
    public double Center => (From + To) / 2;
    public double Length => To - From;
    public IslandBasis Basis { get; }
    internal IslandChange Change { get; }
}

public sealed class RoutePad
{
    public RoutePad(TrackLocation at, double width, double away)
    {
        At = at;
        Width = width;
        Away = away;
    }

    public TrackLocation At { get; }
    public double Width { get; }
    public double Away { get; }
}

public sealed class RoadPoint
{
    public RoadPoint(double x, double z, double width)
    {
        X = x;
        Z = z;
        Width = width;
    }

    public double X { get; }
    public double Z { get; }
    public double Width { get; }
}

public sealed class RoutePoint
{
    public RoutePoint(double along, double x, double z)
    {
        Along = along;
        X = x;
        Z = z;
    }

    public double Along { get; }
    public double X { get; }
    public double Z { get; }
}

public sealed class RoadCrossing
{
    public RoadCrossing(double along, double footprint, double away)
    {
        Along = along;
        Footprint = footprint;
        Away = away;
    }

    public double Along { get; }
    public double Footprint { get; }
    public double Away { get; }
}

public static class IslandProposal
{
    public const double PadMargin = 3,
        RoadMargin = 4,
        ClickLength = 11,
        ApproachRoom = 1,
        MinimumLength = 1;
    internal const double ShortestRoute = 2 * ApproachRoom + MinimumLength;
    const double SmallestSine = 0.17;

    internal static (RoutePad Pad, double Along)? NearestPad(CircuitRoute route, IEnumerable<RoutePad>? pads)
    {
        var nearest = (pads ?? Enumerable.Empty<RoutePad>())
            .Select(p => (Pad: p, Along: route.Coordinate(p.At)))
            .Where(p => p.Along != null)
            .OrderBy(p => p.Pad.Away)
            .FirstOrDefault();
        return nearest.Along is double along ? (nearest.Pad, along) : null;
    }

    internal static RoadCrossing? NearestRoad(CircuitRoute route, IEnumerable<RoadCrossing>? roads) =>
        (roads ?? Enumerable.Empty<RoadCrossing>())
            .Where(r => r.Along >= 0 && r.Along <= route.Length)
            .OrderBy(r => r.Away)
            .FirstOrDefault();

    public static IslandSpan? Propose(
        CircuitRoute? route,
        IEnumerable<RoutePad>? pads,
        IEnumerable<RoadCrossing>? roads
    )
    {
        if (route == null)
            return null;
        if (NearestPad(route, pads) is { } pad)
            return Fit(route, pad.Along, pad.Pad.Width + PadMargin, IslandBasis.Pad);
        var road = NearestRoad(route, roads);
        return road == null ? null : Fit(route, road.Along, road.Footprint + RoadMargin, IslandBasis.Road);
    }

    public static IslandSpan? Fit(
        CircuitRoute route,
        double center,
        double length,
        IslandBasis basis,
        double minimum = MinimumLength
    )
    {
        if (route.Length < ShortestRoute)
            return null;
        var room = route.Length - 2 * ApproachRoom;
        length = Math.Max(minimum, Math.Min(room, length));
        var from = Math.Max(ApproachRoom, Math.Min(route.Length - ApproachRoom - length, center - length / 2));
        return new IslandSpan(from, from + length, basis);
    }

    public static IReadOnlyList<RoadCrossing> Roads(
        IReadOnlyList<RoutePoint>? line,
        IEnumerable<IReadOnlyList<RoadPoint>>? roads,
        double crossingX,
        double crossingZ
    )
    {
        var found = new List<RoadCrossing>();
        if (line == null)
            return found;
        foreach (var road in roads ?? Enumerable.Empty<IReadOnlyList<RoadPoint>>())
        {
            for (var j = 0; road != null && j + 1 < road.Count; j++)
            {
                RoadPoint q = road[j],
                    r = road[j + 1];
                double ex = r.X - q.X,
                    ez = r.Z - q.Z;
                for (var i = 0; i + 1 < line.Count; i++)
                {
                    RoutePoint a = line[i],
                        b = line[i + 1];
                    double dx = b.X - a.X,
                        dz = b.Z - a.Z;
                    var cross = dx * ez - dz * ex;
                    var lengths = Math.Sqrt(dx * dx + dz * dz) * Math.Sqrt(ex * ex + ez * ez);
                    if (lengths <= 0 || Math.Abs(cross) < 1e-9 * lengths)
                        continue;
                    var t = ((q.X - a.X) * ez - (q.Z - a.Z) * ex) / cross;
                    var u = ((q.X - a.X) * dz - (q.Z - a.Z) * dx) / cross;
                    if (t < 0 || t > 1 || u < 0 || u > 1)
                        continue;
                    double x = a.X + t * dx,
                        z = a.Z + t * dz;
                    var width = q.Width + u * (r.Width - q.Width);
                    var sine = Math.Max(SmallestSine, Math.Abs(cross) / lengths);
                    found.Add(
                        new RoadCrossing(
                            a.Along + t * (b.Along - a.Along),
                            width / sine,
                            Math.Sqrt((x - crossingX) * (x - crossingX) + (z - crossingZ) * (z - crossingZ))
                        )
                    );
                }
            }
        }
        return found;
    }
}

public static class CircuitSpans
{
    internal const double ShortestSpan = 0.001;

    public static double? Length(SpanRange? span, ICircuitRoutes? routes)
    {
        if (span?.From == null || span.To == null || routes == null)
            return null;
        var found = routes.Route(span.From, span.To);
        if (found == null || found.Count == 0 || found.Any(s => s == null))
            return null;
        double FromA(TrackLocation at, RouteSegment s) => at.End == "b" ? s.Length - at.Distance : at.Distance;
        if (found.Count == 1)
            return Math.Abs(FromA(span.To, found[0]) - FromA(span.From, found[0]));
        RouteSegment first = found[0],
            second = found[1],
            last = found[found.Count - 1],
            beforeLast = found[found.Count - 2];
        var leave = second.Contains(first.NodeB) ? first.NodeB : first.NodeA;
        var enter = beforeLast.Contains(last.NodeA) ? last.NodeA : last.NodeB;
        var length =
            (leave == first.NodeB ? first.Length - FromA(span.From, first) : FromA(span.From, first))
            + (enter == last.NodeA ? FromA(span.To, last) : last.Length - FromA(span.To, last));
        for (var i = 1; i < found.Count - 1; i++)
            length += found[i].Length;
        return length;
    }

    public const string IslandOffRoute =
        "The island span must lie on the circuit route, with track left for both approach spans. "
        + "Move or shorten the island span, or pick the start or the end farther from the crossing.";
    internal const string IslandNoLength =
        "The island span needs a length greater than 0 m. In Length, enter how much track the island span covers.";

    internal static CircuitFault NotConnected(string role) =>
        new(
            CircuitFaultKind.NoSearchRoute,
            "The game couldn't find connected track for "
                + CircuitCoverage.RoleCaption(role)
                + ". Check that the track is connected, then pick the start and the end again."
        );

    internal static bool TryDerive(
        CircuitRoute? route,
        IslandSpan? island,
        bool addition,
        IReadOnlyList<SpanRange>? stored,
        ICircuitRoutes routes,
        [NotNullWhen(true)] out CircuitCoverage? coverage,
        [NotNullWhen(false)] out CircuitFault? fault
    )
    {
        coverage = null;
        fault = null;
        if (route == null)
        {
            fault = new CircuitFault(CircuitFaultKind.Incomplete, CircuitRoute.Incomplete);
            return false;
        }
        if (island?.Length <= ShortestSpan)
        {
            fault = new CircuitFault(CircuitFaultKind.IslandNoLength, IslandNoLength);
            return false;
        }
        if (island == null || !(island.From > ShortestSpan) || !(island.To < route.Length - ShortestSpan))
        {
            fault = new CircuitFault(CircuitFaultKind.IslandOffRoute, IslandOffRoute);
            return false;
        }
        var ends = new[]
        {
            new[] { island.From, 0 },
            new[] { island.From, island.To },
            new[] { island.To, route.Length },
        };
        var picked = new[]
        {
            new SpanRange(route.At(island.From, towardStart: true), route.At(0)),
            new SpanRange(route.At(island.From), route.At(island.To, towardStart: true)),
            new SpanRange(route.At(island.To), route.At(route.Length, towardStart: true)),
        };
        var value = addition
            ? CircuitCoverage.Added(picked[0], picked[1], picked[2])
            : CircuitCoverage.Tracks(picked[0], picked[1], picked[2]);
        value = InwardSpans.Orient(value, stored, routes);
        var oriented = value.Ranges ?? picked;
        for (var role = 0; role < 3 && fault == null; role++)
        {
            var range = oriented[role];
            var searched = (routes.Route(range.From, range.To) ?? Array.Empty<RouteSegment>())
                .Where(s => s != null)
                .Select(s => s.Segment)
                .ToList();
            var name = CircuitCoverage.RoleCaption(CircuitCoverage.Roles[role]);
            if (searched.Count == 0)
            {
                fault = NotConnected(CircuitCoverage.Roles[role]);
                break;
            }
            var expected = route.Between(ends[role][0], ends[role][1], out var touching);
            if (role == 1 && searched[0] != (expected.Count == 0 ? null : expected[0]))
                searched.Reverse();
            while (searched.Count > expected.Count && touching.Contains(searched[0]))
                searched.RemoveAt(0);
            while (searched.Count > expected.Count && touching.Contains(searched[searched.Count - 1]))
                searched.RemoveAt(searched.Count - 1);
            if (!searched.SequenceEqual(expected, StringComparer.Ordinal))
                fault = new CircuitFault(
                    CircuitFaultKind.SearchDetour,
                    "The game takes a different path for "
                        + name
                        + ". It uses "
                        + String.Join(", ", searched)
                        + " instead of "
                        + String.Join(", ", expected)
                        + ". The game chooses the shortest path between the ends of a span. Pick the "
                        + "start or end again. Choose a point on the path the game uses or before the other track joins it."
                );
        }
        if (fault != null)
            return false;
        coverage = value;
        return true;
    }
}

public sealed class CircuitDraft
{
    internal static readonly ValueColumn[] IslandColumns = EnteredEditValues.Columns("Center", "Length");
    internal const string ClearCircuit = "Clear circuit",
        CloseEditor = "Close editor";
    internal const string PickStart =
        "Click Pick start, then click the track where the circuit starts. "
        + "That's the far end of one approach, away from the crossing. Click Confirm.";
    internal const string PickEnd =
        "Click Pick end, then click the track where the circuit ends. "
        + "That's the far end of the other approach, past the crossing. Click Confirm.";
    internal const string EnteredOffRoute =
        "The island span you entered doesn't lie on this circuit route, so the patcher didn't use it. ";
    const string PlaceByHand = " Click Place island, then click where the road crosses the route. Click Confirm.";
    internal const string PlaceIsland =
        "There's no crossing pad or road on this circuit route to use as the center of the island span." + PlaceByHand;
    const string PadsUnread =
        "There's no road on this circuit route, and the patcher couldn't read the crossing pads." + PlaceByHand;
    const string RoadsUnread =
        "There's no crossing pad on this circuit route, and the patcher couldn't read the roads." + PlaceByHand;
    const string SurfacesUnread =
        "The patcher couldn't read the crossing pads and roads, so it can't propose an island span." + PlaceByHand;
    static string RouteTooShort =>
        "This circuit route is too short. The island span and both approach spans need at least "
        + DisplayText.Number(IslandProposal.ShortestRoute)
        + " m in total. Click Pick start or Pick end, click the track farther from the crossing, then click Confirm.";
    static string IslandNotNumbers =>
        "Enter numbers such as 45 or "
        + DisplayText.Number(45.5)
        + " in Center and Length before you click Preview. Both values are in meters.";
    internal const string OffRoute = "Select a track segment on the circuit route.";
    static readonly CircuitFault StartMissing = new(CircuitFaultKind.PickStart, PickStart),
        EndMissing = new(CircuitFaultKind.PickEnd, PickEnd),
        RouteMissing = new(CircuitFaultKind.Incomplete, CircuitRoute.Incomplete),
        ClickOffRoute = new(CircuitFaultKind.OffRoute, OffRoute);
    static CircuitFault NoRoomForIsland => new(CircuitFaultKind.RouteTooShort, RouteTooShort);
    static CircuitFault IslandNotEntered => new(CircuitFaultKind.IslandNotNumbers, IslandNotNumbers);
    internal static readonly CircuitFault MissingAdditionId =
            new(CircuitFaultKind.MissingAdditionId, "Enter a detection addition ID before you click Preview."),
        AdditionExists =
            new(
                CircuitFaultKind.AdditionExists,
                "This detection addition already exists. Click Open existing addition."
            );

    internal static CircuitFault PreviewFailed(string reason) => new(CircuitFaultKind.PreviewFailed, reason);

    string[] shown = { "", "" };
    bool moved,
        entered;
    (TrackLocation At, IslandSpan Span, string? Center, string? Length)? kept;
    public IReadOnlyList<SpanRange>? Stored { get; private set; }
    public TrackLocation? Start { get; private set; }
    public TrackLocation? End { get; private set; }
    internal TrackLocation? ShownStart => moved && Route != null ? Route.OutwardEnds().From : Start;
    internal TrackLocation? ShownEnd => moved && Route != null ? Route.OutwardEnds().To : End;
    public CircuitRoute? Route { get; private set; }
    public CircuitFault? RouteFault { get; private set; }
    public IslandSpan? Island { get; private set; }
    public string[] IslandFields { get; } = { "", "" };
    int revision;
    internal int Revision => revision;
    internal string Stamp => revision + "|" + IslandFields[0] + "|" + IslandFields[1];
    internal IslandSpan? EnteredIsland => Entered(out var island) == null ? island : null;
    bool IslandEdited => IslandFields[0] != shown[0] || IslandFields[1] != shown[1];
    public bool Changed => moved || IslandEdited;
    internal CrossingSurfaces Unread { get; private set; }
    internal bool EnteredUnused { get; private set; }
    internal IslandBasis? FieldsBasis => Island != null && IslandEdited ? IslandBasis.Entered : Island?.Basis;
    internal CircuitFault? IslandProblem =>
        Island != null ? null
        : Route?.Length < IslandProposal.ShortestRoute ? NoRoomForIsland
        : new CircuitFault(
            CircuitFaultKind.PlaceIsland,
            (EnteredUnused ? EnteredOffRoute : "")
                + Unread switch
                {
                    CrossingSurfaces.None => PlaceIsland,
                    CrossingSurfaces.Pads => PadsUnread,
                    CrossingSurfaces.Roads => RoadsUnread,
                    _ => SurfacesUnread,
                }
        );
    internal CircuitFault? RouteProblem
    {
        get
        {
            if (Route != null)
                return null;
            if (RouteFault != null)
                return RouteFault;
            if (Start == null)
                return StartMissing;
            return End == null ? EndMissing : RouteMissing;
        }
    }

    public void Open(CircuitCoverage? value, ICircuitTrack? routes)
    {
        moved = entered = false;
        revision++;
        RouteFault = null;
        Unread = CrossingSurfaces.None;
        EnteredUnused = false;
        kept = null;
        var ranges = value?.CurrentRanges ?? (value?.Kind == CircuitKind.Detached ? value.SpanRanges : null);
        Stored = ranges?.ToArray();
        Route = CircuitRoute.Current(Stored, routes, out var island, out var fault);
        Start = Route == null || Stored == null ? null : Stored[0].To;
        End = Route == null || Stored == null ? null : Stored[2].To;
        if (Stored != null && Route == null)
            RouteFault = fault;
        Show(island);
    }

    void Show(IslandSpan? island)
    {
        Island = island;
        shown =
            island == null
                ? new[] { "", "" }
                : new[]
                {
                    DisplayText.Number(Math.Round(island.Center, 2)),
                    DisplayText.Number(Math.Round(island.Length, 2)),
                };
        IslandFields[0] = shown[0];
        IslandFields[1] = shown[1];
    }

    public void Pick(bool start, TrackLocation? at, ICircuitTrack routes, Func<CircuitRoute, ProposedIsland>? propose)
    {
        if (at == null)
            return;
        entered |= IslandEdited;
        if (Route != null && Island != null)
            kept = Held(Route, Island);
        EnteredUnused = false;
        if (start)
            Start = at;
        else
            End = at;
        moved = true;
        revision++;
        Route = null;
        RouteFault = null;
        Show(null);
        if (Start == null || End == null)
            return;
        Route = CircuitRoute.Between(Start, End, routes, out var fault);
        RouteFault = fault;
        if (Route == null)
            return;
        if (kept is { } held && Route.Coordinate(held.At) is double along)
        {
            Show(Keep(Route, along, held.Span));
            if (Island == null)
                return;
            IslandFields[0] = held.Center ?? IslandFields[0];
            IslandFields[1] = held.Length ?? IslandFields[1];
            return;
        }
        var proposed = propose?.Invoke(Route) ?? default;
        Unread = proposed.Unread;
        EnteredUnused = entered;
        Show(proposed.Span);
        if (Island != null)
            entered = false;
    }

    (TrackLocation At, IslandSpan Span, string? Center, string? Length) Held(CircuitRoute route, IslandSpan island)
    {
        if (!IslandEdited)
            return (route.At(island.Center), island, null, null);
        double center = Typed(IslandFields[0], island.Center),
            length = Typed(IslandFields[1], island.Length);
        var onRoute = center >= 0 && center <= route.Length;
        var usable = length > CircuitSpans.ShortestSpan && !Double.IsInfinity(length);
        if (!onRoute)
            center = island.Center;
        var half = (usable ? length : IslandProposal.MinimumLength) / 2;
        return (
            route.At(center),
            new IslandSpan(center - half, center + half, IslandBasis.Entered),
            onRoute ? null : IslandFields[0],
            usable ? null : IslandFields[1]
        );
    }

    static double Typed(string text, double own) =>
        EnteredEditValues.Entered(text, own, out var value, Math.Round(own, 2)) ? value : Double.NaN;

    static IslandChange ChangeOf(IslandSpan fitted, double center, double length)
    {
        const double placeTolerance = 0.005;
        return (Math.Abs(fitted.Center - center) < placeTolerance ? IslandChange.None : IslandChange.Moved)
            | (length - fitted.Length < placeTolerance ? IslandChange.None : IslandChange.Shortened);
    }

    static IslandSpan? Keep(CircuitRoute route, double along, IslandSpan held)
    {
        var fitted = IslandProposal.Fit(
            route,
            along,
            held.Length,
            held.Basis,
            Math.Min(held.Length, IslandProposal.MinimumLength)
        );
        if (fitted == null)
            return null;
        var change = ChangeOf(fitted, along, held.Length);
        return change == IslandChange.None && held.Basis is IslandBasis.Pad or IslandBasis.Road or IslandBasis.Click
            ? fitted
            : new IslandSpan(fitted.From, fitted.To, IslandBasis.Kept, change);
    }

    public CircuitFault? Place(TrackLocation? click)
    {
        if (Route == null)
            return RouteProblem;
        var along = Route.Coordinate(click);
        if (along == null)
            return ClickOffRoute;
        var length = Entered(out var typed) == null && typed != null ? typed.Length : IslandProposal.ClickLength;
        var placed = IslandProposal.Fit(Route, along.Value, length, IslandBasis.Click);
        if (placed == null)
            return NoRoomForIsland;
        Show(new IslandSpan(placed.From, placed.To, placed.Basis, ChangeOf(placed, along.Value, length)));
        entered = EnteredUnused = false;
        moved = true;
        revision++;
        return null;
    }

    internal static string? ApplyBlock(bool previewed, bool unchanged) =>
        !previewed ? "Click Preview first."
        : unchanged ? EditFeedback.UnchangedResult
        : null;

    internal static (string Text, StatusTone Tone) PreviewMessage(
        string name,
        bool unchanged,
        string? addition,
        CircuitKind? kind,
        bool hasRoutes,
        bool retainsOtherCircuits = false,
        int warnings = 0,
        string? lostTrack = null
    )
    {
        if (unchanged)
            return addition == null && kind == null ? ("Nothing to clear for " + name + ".", StatusTone.Plain)
                : warnings > 0
                    ? (
                        "No coverage change. Read the "
                            + (warnings == 1 ? "warning" : warnings + " warnings")
                            + " under Detection spans.",
                        StatusTone.Warning
                    )
                : ("No coverage change.", StatusTone.Plain);
        var (message, tone) =
            kind == null
                ? (
                    addition == null
                        ? "Preview ready. Click Apply to clear this mod's circuit setting."
                        : "Preview ready. Click Apply to delete the detection addition.",
                    StatusTone.Good
                )
            : kind == CircuitKind.Detached ? ("Preview ready. Click Apply to detach " + name + ".", StatusTone.Plain)
            : warnings > 0
                ? (
                    "Preview ready with "
                        + (warnings == 1 ? "1 warning" : warnings + " warnings")
                        + ". Read "
                        + (warnings == 1 ? "it" : "them")
                        + " under Detection spans. You can still click Apply.",
                    StatusTone.Warning
                )
            : (
                hasRoutes
                    ? "Preview ready. Check the blue approach spans and the gold island span, then click Apply."
                    : "Preview ready. Click Apply.",
                StatusTone.Good
            );
        if (retainsOtherCircuits)
            message += "\nOther circuits keep their coverage.";
        return lostTrack == null ? (message, tone) : (message + "\n" + lostTrack, StatusTone.Warning);
    }

    CircuitFault? Entered(out IslandSpan? island)
    {
        island = Island;
        if (Island == null)
            return IslandProblem;
        if (!IslandEdited)
            return null;
        if (
            !EnteredEditValues.Entered(IslandFields[0], Island.Center, out var center, Math.Round(Island.Center, 2))
            || !EnteredEditValues.Entered(IslandFields[1], Island.Length, out var length, Math.Round(Island.Length, 2))
            || Double.IsNaN(center + length)
            || Double.IsInfinity(center + length)
        )
        {
            island = null;
            return IslandNotEntered;
        }
        island = new IslandSpan(center - length / 2, center + length / 2, IslandBasis.Entered);
        return null;
    }

    public bool TryValue(
        bool addition,
        ICircuitRoutes routes,
        [NotNullWhen(true)] out CircuitCoverage? value,
        [NotNullWhen(false)] out CircuitFault? problem
    )
    {
        value = null;
        problem = null;
        if (!Changed && Stored != null)
        {
            value = addition
                ? CircuitCoverage.Added(Stored[0], Stored[1], Stored[2])
                : CircuitCoverage.Tracks(Stored[0], Stored[1], Stored[2]);
            return true;
        }
        IslandSpan? island = null;
        problem = RouteProblem ?? Entered(out island);
        if (problem != null)
            return false;
        return CircuitSpans.TryDerive(Route, island, addition, Stored, routes, out value, out problem);
    }
}
