// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;

namespace RailroaderScenePatcher.Core.Families.Crossings {
    // Derives the three detection spans of a circuit from its circuit route and island span.
    public static class CircuitSpans {
        // The length of track a span covers along the game's route search between its ends; null where the search finds no route.
        public static double? Length(SpanRange span, ICircuitRoutes routes) {
            if (span?.From == null || span.To == null || routes == null) return null;
            var found = routes.Route(span.From, span.To);
            if (found == null || found.Count == 0 || found.Any(s => s == null)) return null;
            if (found.Count == 1) return Math.Abs(found[0].FromA(span.To) - found[0].FromA(span.From));
            RouteSegment first = found[0], second = found[1], last = found[found.Count - 1], beforeLast = found[found.Count - 2];
            var leave = second.Contains(first.NodeB) ? first.NodeB : first.NodeA;
            var enter = beforeLast.Contains(last.NodeA) ? last.NodeA : last.NodeB;
            var length = (leave == first.NodeB ? first.Length - first.FromA(span.From) : first.FromA(span.From))
                + (enter == last.NodeA ? last.FromA(span.To) : last.Length - last.FromA(span.To));
            for (var i = 1; i < found.Count - 1; i++) length += found[i].Length;
            return length;
        }
        public const string IslandOffRoute = "The island span must lie on the circuit route, with track left for both approach spans. "
            + "Move or shorten the island span, or pick the start or the end farther from the crossing.";
        // Both approach spans start at the island span and end at the far ends of the route; InwardSpans writes them in the game's form.
        // The fault is set when the game's route search doesn't follow the circuit route.
        internal static CircuitCoverage Derive(CircuitRoute route, IslandSpan island, bool addition, IReadOnlyList<SpanRange> stored,
            ICircuitRoutes routes, out CircuitFault fault) {
            fault = null;
            if (route == null) {
                fault = new CircuitFault(CircuitFaultKind.Incomplete, CircuitRoute.Incomplete);
                return null;
            }
            if (island == null || !(island.From > 0.001) || !(island.To < route.Length - 0.001) || !(island.Length > 0.001)) {
                fault = new CircuitFault(CircuitFaultKind.IslandOffRoute, IslandOffRoute);
                return null;
            }
            var ends = new[] { new[] { island.From, 0 }, new[] { island.From, island.To }, new[] { island.To, route.Length } };
            var approachA = new SpanRange(route.At(island.From, towardStart: true), route.At(0));
            var middle = new SpanRange(route.At(island.From), route.At(island.To, towardStart: true));
            var approachB = new SpanRange(route.At(island.To), route.At(route.Length, towardStart: true));
            var picked = addition ? CircuitCoverage.Added(approachA, middle, approachB)
                : CircuitCoverage.Tracks(approachA, middle, approachB);
            var value = InwardSpans.Orient(picked, stored, routes);
            for (var role = 0; role < 3 && fault == null; role++)
                fault = SearchFault(route, value.Ranges[role], role, ends[role][0], ends[role][1], routes);
            return fault == null ? value : null;
        }
        // Null when the game's route search for the span runs over the segments of the circuit route between from and to.
        static CircuitFault SearchFault(CircuitRoute route, SpanRange range, int role, double from, double to, ICircuitRoutes routes) {
            var searched = (routes.Route(range.From, range.To) ?? Array.Empty<RouteSegment>())
                .Where(s => s != null)
                .Select(s => s.Segment)
                .ToList();
            var name = CircuitCoverage.RoleCaption(CircuitCoverage.Roles[role]);
            if (searched.Count == 0) {
                return new CircuitFault(CircuitFaultKind.NoSearchRoute, $"The game couldn't find connected track for {name}. "
                    + "Check that the track is connected, then pick the start and the end again.") { Role = CircuitCoverage.Roles[role] };
            }
            // The search runs from the span's From end, which is the island end for both approach spans.
            var expected = route.Between(from, to, out var touching);
            if (role == 1 && searched[0] != expected.FirstOrDefault()) searched.Reverse();
            // Segments the search only touches at the span's ends don't count.
            while (searched.Count > expected.Count && touching.Contains(searched[0])) searched.RemoveAt(0);
            while (searched.Count > expected.Count && touching.Contains(searched.Last())) searched.RemoveAt(searched.Count - 1);
            if (searched.SequenceEqual(expected, StringComparer.Ordinal)) return null;
            var text = $"The game takes a different path for {name}: it uses {String.Join(", ", searched)} instead of "
                + $"{String.Join(", ", expected)}. The game takes the shortest track between the two ends of a span. Pick the "
                + "start or the end again, on that track or before the other track joins.";
            return new CircuitFault(CircuitFaultKind.SearchDetour, text, searched.ToArray()) {
                Role = CircuitCoverage.Roles[role], Expected = expected.ToArray(),
            };
        }
    }
}
