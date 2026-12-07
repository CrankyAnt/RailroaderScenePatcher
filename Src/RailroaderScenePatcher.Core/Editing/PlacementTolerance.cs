// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing {
    // Tells whether an entered placement is the placement an object already has. The tolerances match the precision
    // of the numeric fields: 0.5 mm for a position and about 0.01 degrees (1e-8 in the cosine) for a rotation.
    public static class PlacementTolerance {
        const double Position = .0005;
        const double RotationCosine = 1e-8;

        public static bool SamePosition(IReadOnlyList<double> a, IReadOnlyList<double> b) => PlacementMath.Near(a, b, Position);

        public static bool SameRotation(IReadOnlyList<double> a, IReadOnlyList<double> b) {
            if (a == null || b == null || a.Count != 4 || b.Count != 4) return false;
            double dot = 0;
            double lengthA = 0;
            double lengthB = 0;
            for (var i = 0; i < 4; i++) {
                dot += a[i] * b[i];
                lengthA += a[i] * a[i];
                lengthB += b[i] * b[i];
            }
            if (lengthA <= 0 || lengthB <= 0) return false;
            return Math.Abs(dot) / Math.Sqrt(lengthA * lengthB) >= 1 - RotationCosine;
        }

        // Compares only what the entered placement sets; a placement that sets nothing is never the same.
        internal static bool SamePlacement(Placement entered, Placement current) {
            if (entered == null || current == null) return false;
            if (entered.Position == null && entered.Rotation == null) return false;
            var samePart = !entered.SeparatePart.HasValue || entered.SeparatePart == current.SeparatePart;
            var samePosition = entered.Position == null || SamePosition(entered.Position, current.Position);
            var sameRotation = entered.Rotation == null || SameRotation(entered.Rotation, current.Rotation);
            return samePart && samePosition && sameRotation;
        }
    }
}
