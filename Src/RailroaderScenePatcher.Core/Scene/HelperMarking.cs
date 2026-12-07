// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;

namespace RailroaderScenePatcher.Core.Scene {
    // Presentation-only marker at pivot plus collider frame for invisible objects (never serialized to scene/patch).
    public sealed class HelperMarking {
        internal HelperMarking(WorldPoint pivot, ScreenPoint? marker, ScreenRect? frame, IReadOnlyList<ScreenPoint> outline,
            double distance, bool colliderFrame) {
            Pivot = pivot;
            Marker = marker;
            Frame = frame;
            Outline = outline;
            Distance = distance;
            ColliderFrame = colliderFrame;
        }

        public WorldPoint Pivot { get; }
        // Top-left pixel center; null when behind camera or non-finite.
        public ScreenPoint? Marker { get; }
        // Null beyond frame distance or when neither colliders nor marker are in view.
        public ScreenRect? Frame { get; }
        public IReadOnlyList<ScreenPoint> Outline { get; }
        public bool ColliderFrame { get; }
        public double Distance { get; }
    }
}
