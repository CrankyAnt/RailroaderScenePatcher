// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Families;

namespace RailroaderScenePatcher.Core.Scene {
    // Starter placements focus on their resolved track location because their transforms can sit at origin.
    public static class FocusTarget {
        public static double[] Point(
            string family, IReadOnlyList<double> mapPosition, IReadOnlyList<double[]> trackPositions, out string refusal) {
            refusal = null;
            if (family != StarterPlacements.Family) return mapPosition?.ToArray();
            var found = (trackPositions ?? new double[0][])
                .Where(IsFinitePoint)
                .ToArray();
            if (found.Length == 0) {
                refusal = StarterPlacements.NoTrackPoint;
                return null;
            }
            return Enumerable.Range(0, 3)
                .Select(axis => found.Sum(point => point[axis]) / found.Length)
                .ToArray();
        }

        static bool IsFinitePoint(double[] point) =>
            point != null && point.Length == 3 && point.All(value => !Double.IsNaN(value) && !Double.IsInfinity(value));
    }
}
