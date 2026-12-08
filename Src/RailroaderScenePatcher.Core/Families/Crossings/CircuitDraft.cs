// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;

namespace RailroaderScenePatcher.Core.Families.Crossings {
    // The editor's state for one circuit: what it opened with, the two picked ends of its circuit route and the island span.
    internal sealed class CircuitDraft {
        internal static readonly string[] IslandLabels = { "Center", "Length" };
        internal const string PickStart = "Click Pick start, then click the track where the circuit starts: the far end of one approach, "
            + "away from the crossing.";
        internal const string PickEnd = "Click Pick end, then click the track where the circuit ends: past the crossing, at the far end "
            + "of the other approach.";
        internal const string PlaceIsland = "There's no crossing pad or road on this circuit route to center the island span on. "
            + "Click Place island, then click where the road crosses the route.";
        internal const string IslandNotNumbers = "Preview needs the island span's center and length in meters. "
            + "Enter numbers, such as 45 or 45.5.";
        internal const string OffRoute = "Select a track segment on the circuit route.";
        string[] shown = { "", "" };
        bool moved;
        // The island span of the last circuit route, with the track location of its center.
        (TrackLocation At, IslandSpan Span)? kept;
        internal IReadOnlyList<SpanRange> Stored { get; private set; }
        // The two ends the modder picks. An opened circuit starts with the ends of its current circuit route: the far ends of
        // approach A and approach B.
        internal TrackLocation Start { get; private set; }
        internal TrackLocation End { get; private set; }
        internal CircuitRoute Route { get; private set; }
        internal CircuitFault RouteFault { get; private set; }
        internal IslandSpan Island { get; private set; }
        internal readonly string[] IslandFields = { "", "" };
        int revision;
        // Counts picks and placements, not typing in the island fields.
        internal int Revision => revision;
        // Changes whenever Preview would give another result.
        internal string Stamp => revision + "|" + IslandFields[0] + "|" + IslandFields[1];
        // The island span as the fields give it now; null while they give none.
        internal IslandSpan EnteredIsland => Entered(out var island) == null ? island : null;
        // An opened circuit changes no span until the modder picks a new end or moves or resizes the island span.
        internal bool Changed => moved || IslandFields[0] != shown[0] || IslandFields[1] != shown[1];
        // Why there is no circuit route yet, with what to do; null when there is one.
        internal string RouteProblem {
            get {
                if (Route != null) return null;
                if (RouteFault != null) return RouteFault.Text;
                if (Start == null) return PickStart;
                return End == null ? PickEnd : CircuitRoute.Incomplete;
            }
        }

        internal void Open(CircuitCoverage value, ICircuitTrack routes) {
            moved = false;
            revision++;
            RouteFault = null;
            kept = null;
            var ranges = value?.CurrentRanges ?? (value?.Kind == CircuitKind.Detached ? value.SpanRanges : null);
            Stored = ranges?.ToArray();
            Route = CircuitRoute.Current(Stored, routes, out var island, out var fault);
            Start = Route == null ? null : Stored[0].To;
            End = Route == null ? null : Stored[2].To;
            if (Stored != null && Route == null) RouteFault = fault;
            Show(island);
        }
        void Show(IslandSpan island) {
            Island = island;
            shown = island == null
                ? new[] { "", "" }
                : new[] { CommandBand.Number(Math.Round(island.Center, 2)), CommandBand.Number(Math.Round(island.Length, 2)) };
            IslandFields[0] = shown[0];
            IslandFields[1] = shown[1];
        }
        // Sets one end and leaves the other as it is. With both ends the game's route search gives the circuit route between them;
        // the island span stays where it was when it lies on the new route, else it is proposed again.
        internal void Pick(bool start, TrackLocation at, ICircuitTrack routes, Func<CircuitRoute, IslandSpan> propose) {
            if (at == null) return;
            if (Route != null && Island != null) kept = (Route.At(Island.Center), Island);
            if (start) Start = at;
            else End = at;
            moved = true;
            revision++;
            Route = null;
            RouteFault = null;
            Show(null);
            if (Start == null || End == null) return;
            Route = CircuitRoute.Between(Start, End, routes, out var fault);
            RouteFault = fault;
            if (Route == null) return;
            var along = kept == null ? null : Route.Coordinate(kept.Value.At);
            var span = kept?.Span;
            Show(along == null ? propose?.Invoke(Route) : IslandProposal.Fit(Route, along.Value, span.Length, span.Basis));
        }
        internal string Place(TrackLocation click) {
            if (Route == null) return RouteProblem;
            var along = Route.Coordinate(click);
            if (along == null) return OffRoute;
            var length = Entered(out var entered) == null && entered != null ? entered.Length : IslandProposal.ClickLength;
            var placed = IslandProposal.Fit(Route, along.Value, length, IslandBasis.Click);
            if (placed == null) return CircuitSpans.IslandOffRoute;
            Show(placed);
            moved = true;
            revision++;
            return null;
        }
        // The island span as the fields give it.
        string Entered(out IslandSpan island) {
            island = Island;
            if (Island == null) return PlaceIsland;
            if (IslandFields[0] == shown[0] && IslandFields[1] == shown[1]) return null;
            if (!CommandBand.Entered(IslandFields[0], Island.Center, out var center, Math.Round(Island.Center, 2))
                || !CommandBand.Entered(IslandFields[1], Island.Length, out var length, Math.Round(Island.Length, 2))
                || Double.IsNaN(center + length) || Double.IsInfinity(center + length)) {
                island = null;
                return IslandNotNumbers;
            }
            island = new IslandSpan(center - length / 2, center + length / 2, IslandBasis.Entered);
            return null;
        }
        // What Preview checks and Apply writes; the problem says what to do when there is nothing to preview yet.
        internal CircuitCoverage Value(bool addition, ICircuitRoutes routes, out string problem) {
            problem = null;
            if (!Changed && Stored != null) {
                return addition ? CircuitCoverage.Added(Stored[0], Stored[1], Stored[2])
                    : CircuitCoverage.Tracks(Stored[0], Stored[1], Stored[2]);
            }
            IslandSpan island = null;
            problem = RouteProblem ?? Entered(out island);
            if (problem != null) return null;
            var value = CircuitSpans.Derive(Route, island, addition, Stored, routes, out var fault);
            problem = fault?.Text;
            return value;
        }
    }
}
