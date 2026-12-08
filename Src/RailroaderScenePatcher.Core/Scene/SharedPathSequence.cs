// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core.Scene {
    // Numbers shared-path objects west-to-east along MainLine, or AlarkaBranch when all points are closer to it.
    // Falls back to map X then Z when fewer than two places exist on a chain.
    public static class SharedPathSequence {
        public static readonly IReadOnlyList<string> MainLine = new[] {
            "Andrews", "Rhodo", "Topton", "Nantahala", "Hewitt", "Wesser", "Almond", "McClain", "Alarka Jct", "Hemingway", "Bryson",
            "Ela", "Whittier", "Wilmot", "Barker's Creek", "Dillsboro", "Sylva" };
        public static readonly IReadOnlyList<string> AlarkaBranch = new[] { "Alarka", "Cochran", "Alarka Jct" };

        public static IReadOnlyList<int> Numbers(IReadOnlyList<double[]> points, ScenePlaces places) {
            var along = Along(points, Chain(MainLine, places), Chain(AlarkaBranch, places));
            var order = Enumerable.Range(0, points.Count)
                .OrderBy(i => along == null ? points[i][0] : along(points[i]))
                .ThenBy(i => points[i][0])
                .ThenBy(i => points[i][1])
                .ToArray();
            var numbers = new int[points.Count];
            for (var rank = 0; rank < order.Length; rank++) numbers[order[rank]] = rank + 1;
            return numbers;
        }

        // The distance along the chain all points are closer to, or null without a main line.
        static Func<double[], double> Along(IReadOnlyList<double[]> points, List<double[]> main, List<double[]> branch) {
            if (main == null) return null;
            var nearBranch = branch != null && points.All(p => Project(branch, p).Distance < Project(main, p).Distance);
            var chain = nearBranch ? branch : main;
            return p => Project(chain, p).Along;
        }

        // The points of the chain's places that the world has, or null with fewer than two.
        static List<double[]> Chain(IReadOnlyList<string> names, ScenePlaces places) {
            if (places == null) return null;
            var chain = new List<double[]>();
            foreach (var name in names) {
                var place = places.All.FirstOrDefault(p => String.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase) && HasPoint(p));
                if (place != null) chain.Add(place.MapDataPoint ?? place.Points[0]);
            }
            return chain.Count < 2 ? null : chain;
        }

        static bool HasPoint(ScenePlace place) => place.MapDataPoint != null || place.Points.Count > 0;

        // The point's distance from the chain and its position along it.
        static (double Distance, double Along) Project(List<double[]> chain, double[] p) {
            var best = (Distance: Double.MaxValue, Along: 0.0);
            var start = 0.0;
            for (var i = 0; i + 1 < chain.Count; i++) {
                var a = chain[i];
                var b = chain[i + 1];
                var dx = b[0] - a[0];
                var dz = b[1] - a[1];
                var length = Math.Sqrt(dx * dx + dz * dz);
                if (length == 0) continue;
                var t = ((p[0] - a[0]) * dx + (p[1] - a[1]) * dz) / length;
                // Extend first and last segments infinitely past the chain's ends.
                var low = i == 0 ? Double.NegativeInfinity : 0;
                var high = i + 2 == chain.Count ? Double.PositiveInfinity : length;
                var clamped = Math.Max(low, Math.Min(high, t));
                var near = Math.Max(0, Math.Min(length, t));
                var nx = a[0] + dx / length * near - p[0];
                var nz = a[1] + dz / length * near - p[1];
                var distance = Math.Sqrt(nx * nx + nz * nz);
                if (distance < best.Distance) best = (distance, start + clamped);
                start += length;
            }
            return best;
        }
    }
}
