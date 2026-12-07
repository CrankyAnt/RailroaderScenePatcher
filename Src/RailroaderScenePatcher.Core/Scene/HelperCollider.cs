// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;

namespace RailroaderScenePatcher.Core.Scene {
    // One collider of an invisible object, as helper framing sees it.
    public readonly struct HelperCollider {
        public HelperCollider(bool enabled, bool trigger, bool terrain, IReadOnlyList<MarkingLink> chain) {
            Enabled = enabled;
            Trigger = trigger;
            Terrain = terrain;
            Chain = chain;
        }

        public bool Enabled { get; }
        public bool Trigger { get; }
        public bool Terrain { get; }
        public IReadOnlyList<MarkingLink> Chain { get; }
    }
}
