// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace SceneFactsDump
{
    // Runs on the writer thread after the main thread has supplied positions. One point per occupied cell
    // prevents dense yards from hiding spatially separate sites when choosing the next farthest point.
    internal sealed class CameraPlan
    {
        const double CellSize = 256;
        const int SiteLimit = 6;
        const double Radius = 750;
        readonly Dictionary<(int, int), Cell> cells = new Dictionary<(int, int), Cell>();

        internal void Add(JObject row)
        {
            if ((bool?)row["coverageCandidate"] != true || !(row["mapPosition"] is JArray position)) return;
            var x = (double)position[0];
            var y = (double)position[1];
            var z = (double)position[2];
            if (!Finite(x) || !Finite(y) || !Finite(z)) return;
            var key = ((int)Math.Floor(x / CellSize), (int)Math.Floor(z / CellSize));
            var centerX = (key.Item1 + 0.5) * CellSize;
            var centerZ = (key.Item2 + 0.5) * CellSize;
            var distance = Square(x - centerX) + Square(z - centerZ);
            if (!cells.TryGetValue(key, out var cell)) cells[key] = cell = new Cell();
            cell.Count++;
            if (distance >= cell.CenterDistance) return;
            cell.CenterDistance = distance;
            cell.X = x;
            cell.Y = y;
            cell.Z = z;
        }

        internal JObject Build()
        {
            var points = cells.OrderBy(pair => pair.Key.Item1).ThenBy(pair => pair.Key.Item2).Select(pair => pair.Value).ToList();
            var sites = new JArray();
            if (points.Count == 0) return new JObject { ["sites"] = sites, ["occupiedCells"] = 0 };
            var centerX = points.Average(point => point.X);
            var centerZ = points.Average(point => point.Z);
            var next = points.OrderBy(point => Distance(point, centerX, centerZ)).First();
            var nearest = new double[points.Count];
            for (var i = 0; i < nearest.Length; i++) nearest[i] = double.MaxValue;
            for (var site = 1; site <= SiteLimit; site++)
            {
                var label = "site-" + site.ToString("00");
                sites.Add(new JObject
                {
                    ["label"] = label,
                    ["mapTarget"] = new JArray(next.X, next.Y, next.Z),
                    ["view"] = string.Format(CultureInfo.InvariantCulture,
                        "camera x={0:F3} y={1:F3} z={2:F3} yaw=0 pitch=45 distance=40", next.X, next.Y, next.Z)
                });
                for (var i = 0; i < nearest.Length; i++)
                    nearest[i] = Math.Min(nearest[i], Distance(points[i], next.X, next.Z));
                var farthest = 0;
                for (var i = 1; i < nearest.Length; i++)
                    if (nearest[i] > nearest[farthest]) farthest = i;
                if (nearest[farthest] == 0) break;
                next = points[farthest];
            }

            var covered = 0;
            var total = 0;
            for (var i = 0; i < points.Count; i++)
            {
                total += points[i].Count;
                // An object can be a full cell diagonal from its representative point.
                if (Math.Sqrt(nearest[i]) + Math.Sqrt(2) * CellSize <= Radius) covered += points[i].Count;
            }
            return new JObject
            {
                ["sites"] = sites, ["occupiedCells"] = points.Count, ["candidateObjects"] = total,
                ["horizontalPlanningRadius"] = Radius, ["objectsConservativelyWithinRadiusOfTarget"] = covered,
                ["farthestCellRepresentativeFromTarget"] = Math.Sqrt(nearest.Max())
            };
        }

        static bool Finite(double a) => !double.IsNaN(a) && !double.IsInfinity(a);
        static double Square(double a) => a * a;
        static double Distance(Cell point, double x, double z) => Square(point.X - x) + Square(point.Z - z);

        sealed class Cell
        {
            internal double X, Y, Z;
            internal double CenterDistance = double.MaxValue;
            internal int Count;
        }
    }
}
