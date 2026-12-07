// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT

namespace RailroaderScenePatcher.Core.Scene {
    // A world-aligned box between two corners.
    public readonly struct WorldBox {
        public WorldBox(WorldPoint min, WorldPoint max) {
            Min = min;
            Max = max;
        }

        public WorldPoint Min { get; }
        public WorldPoint Max { get; }
    }
}
