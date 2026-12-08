// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Scene {
    // Shared placement coordinate validation and tolerance comparisons across scene target handlers.
    public static class PlacementMath {
        public const double PositionTolerance = 0.01;
        public const double AngleToleranceDegrees = 0.01;
        public const double UnitQuaternionTolerance = 0.001;

        public static bool IsFinite(double value) => !Double.IsNaN(value) && !Double.IsInfinity(value);

        public static bool IsFinitePosition(Placement placement) =>
            placement?.Position != null && placement.Position.Length == 3 && placement.Position.All(IsFinite);

        public static bool IsFinite(Placement placement) {
            if (!IsFinitePosition(placement)) return false;
            return placement.Rotation != null && placement.Rotation.Length == 4 && placement.Rotation.All(IsFinite);
        }

        public static void Check(Placement placement) {
            if (!HasShape(placement)) throw new InvalidOperationException("Invalid placement coordinates.");
            var coordinates = placement.Position.Concat(placement.Rotation);
            if (coordinates.Any(v => !IsFinite(v) || Math.Abs(v) > Single.MaxValue)) {
                throw new InvalidOperationException("A coordinate is too large for the game.");
            }
            var notUnit = Math.Abs(placement.Rotation.Sum(x => x * x) - 1) > UnitQuaternionTolerance;
            if (notUnit) throw new InvalidOperationException("Rotation must be a unit quaternion.");
        }

        public static bool Near(IReadOnlyList<double> a, IReadOnlyList<double> b, double tolerance = PositionTolerance) {
            if (a == null || b == null || a.Count != b.Count) return false;
            for (var i = 0; i < a.Count; i++) {
                if (Math.Abs(a[i] - b[i]) > tolerance) return false;
            }
            return true;
        }

        public static bool SameRotation(IReadOnlyList<double> a, IReadOnlyList<double> b, double toleranceDegrees = AngleToleranceDegrees) {
            if (a == null || b == null || a.Count != 4 || b.Count != 4) return false;
            double dot = 0, la = 0, lb = 0;
            for (var i = 0; i < 4; i++) {
                dot += a[i] * b[i];
                la += a[i] * a[i];
                lb += b[i] * b[i];
            }
            if (la <= 0 || lb <= 0) return false;
            var degrees = 2 * Math.Acos(Math.Min(1, Math.Abs(dot) / Math.Sqrt(la * lb))) * 180 / Math.PI;
            return degrees <= toleranceDegrees;
        }

        public static bool SamePlacement(Placement a, Placement b, double positionTolerance = PositionTolerance,
            double angleToleranceDegrees = AngleToleranceDegrees) {
            if (!HasShape(a) || !HasShape(b)) return false;
            return Near(a.Position, b.Position, positionTolerance) && SameRotation(a.Rotation, b.Rotation, angleToleranceDegrees);
        }

        public static bool SamePlacement(ObjectState a, ObjectState b) =>
            a != null && b != null && SamePlacement(a.Placement, b.Placement);

        // A position of three and a rotation of four coordinates.
        static bool HasShape(Placement placement) =>
            placement?.Position != null && placement.Rotation != null && placement.Position.Length == 3 && placement.Rotation.Length == 4;
    }
}
