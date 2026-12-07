// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;

namespace RailroaderScenePatcher.Core.Scene {
    // One ops span as the game's own span points, typed by the industry component or passenger stop that lists it.
    public sealed class SpanEvidence {
        const double Step = 1;

        // Points along the span's own extent, filled in to at most 1 m apart so a box between two points still measures.
        public SpanEvidence(string kind, IReadOnlyList<double[]> points) {
            Kind = kind;
            Points = Filled(points);
            Extent = GroundExtent.Of(points);
        }

        public string Kind { get; }
        public IReadOnlyList<double[]> Points { get; }
        internal GroundExtent Extent { get; }
        internal bool Empty => Points.Count == 0;

        internal double Distance(SceneBox box, double reach) {
            if (Points.Count == 0 || box.Distance(Extent) > reach) return Double.PositiveInfinity;
            return Points.Min(box.Distance);
        }

        static List<double[]> Filled(IReadOnlyList<double[]> points) {
            var filled = new List<double[]>();
            for (var i = 0; i < points.Count; i++) {
                if (i > 0) AddBetween(points[i - 1], points[i], filled);
                filled.Add(points[i]);
            }
            return filled;
        }

        // The points strictly between q and p, evenly spaced at most one step apart on the ground.
        static void AddBetween(double[] q, double[] p, List<double[]> filled) {
            var ground = Math.Sqrt(Math.Pow(p[0] - q[0], 2) + Math.Pow(p[2] - q[2], 2));
            var count = (int)Math.Ceiling(ground / Step);
            for (var k = 1; k < count; k++) {
                filled.Add(new[] { Between(q[0], p[0], k, count), Between(q[1], p[1], k, count), Between(q[2], p[2], k, count) });
            }
        }

        static double Between(double from, double to, int k, int count) => from + (to - from) * k / count;
    }
}
