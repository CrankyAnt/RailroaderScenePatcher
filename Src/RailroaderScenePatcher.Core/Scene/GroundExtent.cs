// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;

namespace RailroaderScenePatcher.Core.Scene {
    // The ground rectangle that map points cover: X and Z only, height left out. Without points it is empty and not finite.
    internal readonly struct GroundExtent {
        internal GroundExtent(double x0, double x1, double z0, double z1) {
            X0 = x0;
            X1 = x1;
            Z0 = z0;
            Z1 = z1;
        }

        internal double X0 { get; }
        internal double X1 { get; }
        internal double Z0 { get; }
        internal double Z1 { get; }
        internal bool Finite => IsFinite(X0) && IsFinite(X1) && IsFinite(Z0) && IsFinite(Z1);

        internal static GroundExtent Of(IEnumerable<double[]> points) {
            var x0 = Double.PositiveInfinity;
            var x1 = Double.NegativeInfinity;
            var z0 = Double.PositiveInfinity;
            var z1 = Double.NegativeInfinity;
            foreach (var p in points) {
                x0 = Math.Min(x0, p[0]);
                x1 = Math.Max(x1, p[0]);
                z0 = Math.Min(z0, p[2]);
                z1 = Math.Max(z1, p[2]);
            }
            return new GroundExtent(x0, x1, z0, z1);
        }

        static bool IsFinite(double v) => !Double.IsNaN(v) && !Double.IsInfinity(v);
    }
}
