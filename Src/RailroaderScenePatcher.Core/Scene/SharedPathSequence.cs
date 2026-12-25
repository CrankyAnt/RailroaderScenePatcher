// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core.Scene;

public static class SharedPathSequence
{
    public static readonly IReadOnlyList<string> MainLine = new[]
    {
        "Andrews",
        "Rhodo",
        "Topton",
        "Nantahala",
        "Hewitt",
        "Wesser",
        "Almond",
        "McClain",
        "Alarka Jct",
        "Hemingway",
        "Bryson",
        "Ela",
        "Whittier",
        "Wilmot",
        "Barker's Creek",
        "Dillsboro",
        "Sylva",
    };
    public static readonly IReadOnlyList<string> AlarkaBranch = new[] { "Alarka", "Cochran", "Alarka Jct" };

    public static IReadOnlyList<int> Numbers(IReadOnlyList<double[]> points, ScenePlaces? places)
    {
        var main = Chain(MainLine, places);
        var branch = Chain(AlarkaBranch, places);
        Func<double[], double>? along;
        if (main == null)
            along = null;
        else if (branch != null && points.All(p => Project(branch, p).Distance < Project(main, p).Distance))
            along = p => Project(branch, p).Along;
        else
            along = p => Project(main, p).Along;
        var order = Enumerable
            .Range(0, points.Count)
            .OrderBy(i => along == null ? points[i][0] : along(points[i]))
            .ThenBy(i => points[i][0])
            .ThenBy(i => points[i][1])
            .ToArray();
        var numbers = new int[points.Count];
        for (var rank = 0; rank < order.Length; rank++)
            numbers[order[rank]] = rank + 1;
        return numbers;
    }

    static List<double[]>? Chain(IReadOnlyList<string> names, ScenePlaces? places)
    {
        if (places == null)
            return null;
        var chain = new List<double[]>();
        foreach (var name in names)
        {
            var place = places.All.FirstOrDefault(p =>
                String.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)
                && (p.MapDataPoint != null || p.Points.Count > 0)
            );
            if (place != null)
                chain.Add(place.MapDataPoint ?? place.Points[0]);
        }
        return chain.Count < 2 ? null : chain;
    }

    static (double Distance, double Along) Project(List<double[]> chain, double[] p)
    {
        var best = (Distance: Double.MaxValue, Along: 0.0);
        var start = 0.0;
        for (var i = 0; i + 1 < chain.Count; i++)
        {
            var a = chain[i];
            var b = chain[i + 1];
            double dx = b[0] - a[0],
                dz = b[1] - a[1];
            var length = Math.Sqrt(dx * dx + dz * dz);
            if (length == 0)
                continue;
            var t = ((p[0] - a[0]) * dx + (p[1] - a[1]) * dz) / length;
            var clamped = Math.Max(
                i == 0 ? Double.NegativeInfinity : 0,
                Math.Min(i + 2 == chain.Count ? Double.PositiveInfinity : length, t)
            );
            var near = Math.Max(0, Math.Min(length, t));
            double nx = a[0] + dx / length * near - p[0],
                nz = a[1] + dz / length * near - p[1];
            var distance = Math.Sqrt(nx * nx + nz * nz);
            if (distance < best.Distance)
                best = (distance, start + clamped);
            start += length;
        }
        return best;
    }
}
