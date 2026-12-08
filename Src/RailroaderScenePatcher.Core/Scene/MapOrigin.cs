// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core.Scene {
    // Non-registered objects do not shift with the floating origin, so subtracting originOffset would drift their map position.
    public static class MapOrigin {
        public static double ConvertCoordinate(double coordinate, double offset, bool toScene) =>
            toScene ? coordinate + offset : coordinate - offset;

        public static double[] Position(
            IReadOnlyList<double> scenePosition, IReadOnlyList<double> originOffset, bool movesWithOrigin) {
            if (scenePosition == null) throw new ArgumentNullException(nameof(scenePosition));
            return Shift(scenePosition, originOffset, movesWithOrigin, toScene: false);
        }

        public static double[] ScenePosition(
            IReadOnlyList<double> mapPosition, IReadOnlyList<double> originOffset, bool movesWithOrigin) {
            if (mapPosition == null) throw new ArgumentNullException(nameof(mapPosition));
            return Shift(mapPosition, originOffset, movesWithOrigin, toScene: true);
        }

        // Gizmos and world markings always use the origin-shifted map position, even for objects that do not move with the origin.
        public static double[] MarkPosition(IReadOnlyList<double> mapPosition, IReadOnlyList<double> originOffset) =>
            ScenePosition(mapPosition, originOffset, true);

        static double[] Shift(
            IReadOnlyList<double> position, IReadOnlyList<double> originOffset, bool movesWithOrigin, bool toScene) {
            if (!movesWithOrigin) return position.ToArray();
            var offsetFits = originOffset != null && originOffset.Count == position.Count;
            if (!offsetFits) throw new ArgumentException("The origin offset does not fit the position", nameof(originOffset));
            return position
                .Select((value, index) => ConvertCoordinate(value, originOffset[index], toScene))
                .ToArray();
        }
    }
}
