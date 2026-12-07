// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT

namespace RailroaderScenePatcher.Core.Scene {
    // Three axis vectors in world space, such as an object's turned axes.
    public readonly struct WorldBasis {
        public static readonly WorldBasis World =
            new WorldBasis(new WorldPoint(1, 0, 0), new WorldPoint(0, 1, 0), new WorldPoint(0, 0, 1));

        public WorldBasis(WorldPoint x, WorldPoint y, WorldPoint z) {
            X = x;
            Y = y;
            Z = z;
        }

        public WorldPoint X { get; }
        public WorldPoint Y { get; }
        public WorldPoint Z { get; }
    }
}
