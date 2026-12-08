// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core.Scene {
    // Flattens overlapping ribbon triangles into 1px spans so translucent draws keep uniform tint.
    public static class TriangleCoverage {
        // Triangles taller than this many pixels are skipped as implausible.
        const double MaxHeight = 100000;

        public static IReadOnlyList<ScreenRect> Coverage(IEnumerable<ScreenTriangle> triangles) {
            var rows = new SortedDictionary<int, List<Span>>();
            foreach (var t in triangles ?? Enumerable.Empty<ScreenTriangle>()) AddRows(t, rows);
            var result = new List<ScreenRect>();
            foreach (var row in rows) AddMerged(row.Key, row.Value, result);
            return result;
        }

        // Adds the triangle's span on each pixel row whose middle it crosses; skips non-finite or implausibly tall triangles.
        static void AddRows(ScreenTriangle t, SortedDictionary<int, List<Span>> rows) {
            var minY = Math.Min(t.A.Y, Math.Min(t.B.Y, t.C.Y));
            var maxY = Math.Max(t.A.Y, Math.Max(t.B.Y, t.C.Y));
            if (!PlacementMath.IsFinite(minY) || !PlacementMath.IsFinite(maxY) || maxY - minY > MaxHeight) return;
            var edges = new[] { new[] { t.A, t.B }, new[] { t.B, t.C }, new[] { t.C, t.A } };
            for (int row = (int)Math.Floor(minY); row <= (int)Math.Floor(maxY); row++) {
                var y = row + 0.5;
                if (y < minY || y > maxY) continue;
                var span = SpanAt(edges, y);
                if (!span.HasValue) continue;
                if (!rows.TryGetValue(row, out var spans)) {
                    spans = new List<Span>();
                    rows.Add(row, spans);
                }
                spans.Add(span.Value);
            }
        }

        // The triangle's span across the line at height y, or null when it has no width there.
        static Span? SpanAt(ScreenPoint[][] edges, double y) {
            double left = Double.PositiveInfinity, right = Double.NegativeInfinity;
            foreach (var edge in edges) {
                double y0 = edge[0].Y, y1 = edge[1].Y;
                var misses = (y < y0 && y < y1) || (y > y0 && y > y1) || y0 == y1;
                if (misses) continue;
                var x = edge[0].X + (edge[1].X - edge[0].X) * (y - y0) / (y1 - y0);
                if (x < left) left = x;
                if (x > right) right = x;
            }
            return right > left ? new Span(left, right) : (Span?)null;
        }

        // Merges one row's overlapping spans and adds a rectangle per merged span.
        static void AddMerged(int row, List<Span> spans, List<ScreenRect> result) {
            spans.Sort((a, b) => a.Left.CompareTo(b.Left));
            double start = spans[0].Left, end = spans[0].Right;
            foreach (var span in spans) {
                if (span.Left <= end) {
                    if (span.Right > end) end = span.Right;
                    continue;
                }
                result.Add(RowRect(row, start, end));
                start = span.Left;
                end = span.Right;
            }
            result.Add(RowRect(row, start, end));
        }

        static ScreenRect RowRect(int row, double start, double end) => ScreenRect.FromEdges((float)start, row, (float)end, row + 1);

        readonly struct Span {
            internal Span(double left, double right) {
                Left = left;
                Right = right;
            }

            internal double Left { get; }
            internal double Right { get; }
        }
    }
}
