// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core.Scene {
    public enum GroupShows { Objects, MarkerAndFrame, MarkerOnly }

    // How a complex shows at a camera distance: its objects up close, one marker and frame farther out, one marker beyond.
    public static class ComplexDisplay {
        // Metres from camera to group bounds; beyond this, show one marker/frame instead of individual objects.
        public const double GroupDistance = 125;

        public static GroupShows Shows(double distance) {
            if (!(distance > GroupDistance)) return GroupShows.Objects;
            return distance <= ObjectMarkingGeometry.FrameDistance ? GroupShows.MarkerAndFrame : GroupShows.MarkerOnly;
        }

        // Group root shows only as a candidate or inspected object so parts take over within GroupDistance.
        public static bool ShowsOwn(GroupShows group, bool candidate, bool inspected, bool root = false) =>
            (!root && group == GroupShows.Objects) || candidate || inspected;

        // Root stands for the group only when the choice also offers at least one part.
        public static bool RootStands(int root, IReadOnlyList<int> members) =>
            root >= 0 && members != null && members.Contains(root) && members.Any(member => member != root);

        // Group members use group-bounds distance while the group frame shows, so member frames still render inside it.
        public static double OwnFrameDistance(GroupShows group) =>
            group == GroupShows.MarkerAndFrame ? Double.PositiveInfinity : ObjectMarkingGeometry.FrameDistance;
    }
}
