// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT

namespace RailroaderScenePatcher.Core.Scene {
    // One object on the chain from a renderer or collider up to the scene root, as outlining sees it.
    public readonly struct MarkingLink {
        public MarkingLink(bool activeSelf, bool offThroughCuller) {
            ActiveSelf = activeSelf;
            OffThroughCuller = offThroughCuller;
        }

        public bool ActiveSelf { get; }
        public bool OffThroughCuller { get; }
    }
}
