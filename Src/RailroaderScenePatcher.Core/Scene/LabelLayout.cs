// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core.Scene {
    // Places marker labels on screen: under their marker, clear of placed labels and of blockers such as native panels.
    public static class LabelLayout {
        public const double LabelGap = 4, LabelStack = 2;
        public const int LabelRounds = 4;

        // Stack labels centered below marker, flipping upward if clipped by screen bottom; blocked holds native panels and other markers.
        public static ScreenRect LabelUnder(ScreenRect marker, double width, double height, ScreenRect screen,
            IReadOnlyList<ScreenRect> placed, IReadOnlyList<ScreenRect> blocked = null) {
            var label = new LabelSpot(marker, width, height, screen, placed ?? Array.Empty<ScreenRect>());
            var centre = label.Clamp(marker.X + marker.Width / 2 - width / 2);
            var first = label.Stack(centre);
            if (blocked == null || blocked.Count == 0) return first;
            // Only generate candidate offsets beside blockers found in previous rounds to avoid O(N^2) checks across many markers.
            var near = new List<ScreenRect>();
            TakeBlockers(first, blocked, near);
            if (near.Count == 0) return first;
            TakeBlockers(label.Above(centre), blocked, near);
            for (var round = 0; round < LabelRounds; round++) {
                var known = near.Count;
                var best = NearestFree(label, centre, first, blocked, near);
                if (best.HasValue) return best.Value;
                // Stop early once a round discovers no new overlapping blockers.
                if (near.Count == known) break;
            }
            return first;
        }

        // The free place nearest the first one, tried centred and beside each near blocker; near takes in each blocker a try hits.
        static ScreenRect? NearestFree(LabelSpot label, double centre, ScreenRect first, IReadOnlyList<ScreenRect> blocked,
            List<ScreenRect> near) {
            var lefts = new List<double> { centre };
            foreach (var b in near) {
                lefts.Add(label.Clamp(b.Right + LabelGap));
                lefts.Add(label.Clamp(b.X - LabelGap - label.Width));
            }
            ScreenRect? best = null;
            var distance = Double.PositiveInfinity;
            foreach (var left in lefts) {
                foreach (var candidate in new[] { label.Stack(left), label.Above(left) }) {
                    var blockedHere = TakeBlockers(candidate, blocked, near);
                    if (blockedHere || label.HitsPlaced(candidate)) continue;
                    double dx = candidate.X - first.X, dy = candidate.Y - first.Y, d = dx * dx + dy * dy;
                    if (d < distance) {
                        distance = d;
                        best = candidate;
                    }
                }
            }
            return best;
        }

        // Adds each blocker the place overlaps to near, once; true when the place overlaps any blocker.
        static bool TakeBlockers(ScreenRect place, IReadOnlyList<ScreenRect> blocked, List<ScreenRect> near) {
            var hit = false;
            foreach (var b in blocked) {
                if (!LabelSpot.Overlaps(place, b)) continue;
                hit = true;
                if (!near.Contains(b)) near.Add(b);
            }
            return hit;
        }

        // One label's size, its marker, and the screen and placed labels it must fit among.
        sealed class LabelSpot {
            readonly ScreenRect marker;
            readonly ScreenRect screen;
            readonly IReadOnlyList<ScreenRect> placed;

            internal LabelSpot(ScreenRect marker, double width, double height, ScreenRect screen, IReadOnlyList<ScreenRect> placed) {
                this.marker = marker;
                Width = width;
                Height = height;
                this.screen = screen;
                this.placed = placed;
            }

            internal double Width { get; }
            internal double Height { get; }

            internal static bool Overlaps(ScreenRect a, ScreenRect b) => a.X < b.Right && b.X < a.Right && a.Y < b.Bottom && b.Y < a.Bottom;

            internal double Clamp(double left) => Math.Max(screen.X, Math.Min(left, screen.Right - Width));

            // Below the marker, pushed down past placed labels, or above the marker when that leaves the screen.
            internal ScreenRect Stack(double left) {
                var y = PushY(left, marker.Bottom + LabelGap, other => other.Bottom + LabelStack);
                return y + Height <= screen.Bottom ? Box(left, y) : Above(left);
            }

            // Above the marker, pushed up past placed labels and kept on the screen.
            internal ScreenRect Above(double left) {
                var y = PushY(left, marker.Y - LabelGap - Height, other => other.Y - LabelStack - Height);
                return Box(left, Math.Max(screen.Y, Math.Min(y, screen.Bottom - Height)));
            }

            internal bool HitsPlaced(ScreenRect candidate) => placed.Any(o => Overlaps(candidate, o));

            double PushY(double left, double y, Func<ScreenRect, double> nextY) {
                for (var moved = true; moved;) {
                    moved = false;
                    foreach (var other in placed) {
                        if (!Overlaps(Box(left, y), other)) continue;
                        y = nextY(other);
                        moved = true;
                    }
                }
                return y;
            }

            ScreenRect Box(double left, double top) =>
                ScreenRect.FromEdges((float)left, (float)top, (float)(left + Width), (float)(top + Height));
        }
    }
}
