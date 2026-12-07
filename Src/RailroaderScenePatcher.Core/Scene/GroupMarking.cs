// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;

namespace RailroaderScenePatcher.Core.Scene {
    // A group's marking for one camera: distance, marker anchor and, when shown, its frame.
    public sealed class GroupMarking {
        internal GroupMarking(double distance, WorldPoint center, ScreenRect? frame, IReadOnlyList<ScreenPoint> outline,
            WorldPoint? marker = null, bool spread = false) {
            Distance = distance;
            Center = center;
            Frame = frame;
            Outline = outline;
            Shows = ComplexDisplay.Shows(distance);
            Marker = marker ?? center;
            Spread = spread;
        }

        public bool Spread { get; }
        // Uncut box center so the group marker stays anchored as the camera zooms and turns.
        public WorldPoint Marker { get; }
        public double Distance { get; }
        public GroupShows Shows { get; }
        public WorldPoint Center { get; }
        // Null unless MarkerAndFrame and box is in view (falls back to least frame about marker).
        public ScreenRect? Frame { get; }
        public IReadOnlyList<ScreenPoint> Outline { get; }
    }
}
