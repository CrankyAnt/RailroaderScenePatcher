// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core.Scene {
    // Square markers and object frame outlines on screen: their shapes, least sizes, hit test and stroke.
    public static class MarkerShapes {
        public const double MarkerSize = 24, MarkerMargin = 4;
        static readonly IReadOnlyList<ScreenRect> GroupSymbol = Array.AsReadOnly(new[] {
            new ScreenRect(-5, -5, 10, 2), new ScreenRect(-5, 3, 10, 2), new ScreenRect(-5, -5, 2, 10), new ScreenRect(3, -5, 2, 10)
        });
        static readonly IReadOnlyList<ScreenRect> PlusSymbol = Array.AsReadOnly(new[] {
            new ScreenRect(-5, -1, 10, 2), new ScreenRect(-1, -5, 2, 10)
        });

        // Hollow square distinguishes group markers from object "+" markers.
        public static IReadOnlyList<ScreenRect> MarkerSymbol(bool group) => group ? GroupSymbol : PlusSymbol;

        // Enforce minimum visible size so tiny or distant objects aren't hidden behind their own marker.
        public static IReadOnlyList<ScreenPoint> VisibleOutline(IReadOnlyList<ScreenPoint> outline) {
            if (outline == null || outline.Count == 0) return outline;
            var left = outline.Min(q => q.X);
            var right = outline.Max(q => q.X);
            var top = outline.Min(q => q.Y);
            var bottom = outline.Max(q => q.Y);
            var least = MarkerSize + 2 * MarkerMargin;
            var bigEnough = right - left >= least && bottom - top >= least && outline.Count >= 3;
            if (bigEnough) return outline;
            var all = new List<ScreenPoint>(outline);
            all.AddRange(Square((left + right) / 2, (top + bottom) / 2, least / 2));
            return ConvexHull.Hull(all);
        }

        // Enforce minimum visible size so tiny/distant objects aren't hidden behind their own marker.
        public static ScreenRect VisibleFrame(ScreenRect frame) {
            var least = MarkerSize + 2 * MarkerMargin;
            var width = Math.Max(frame.Width, least);
            var height = Math.Max(frame.Height, least);
            var x = frame.X + frame.Width / 2 - width / 2;
            var y = frame.Y + frame.Height / 2 - height / 2;
            return ScreenRect.FromEdges((float)x, (float)y, (float)(x + width), (float)(y + height));
        }

        // Project world anchor directly when in front of camera so large clipped frames don't drag the marker.
        public static ScreenPoint MarkerScreen(bool inFront, double x, double y, ScreenRect rect) =>
            inFront ? new ScreenPoint(x, y) : new ScreenPoint(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);

        // Boxless objects still show a padded marker frame within FrameDistance.
        public static bool FramesMarker(double distance) => distance <= ObjectMarkingGeometry.FrameDistance;

        public static IReadOnlyList<ScreenPoint> MarkerOutline(double x, double y) => Square(x, y, MarkerSize / 2 + MarkerMargin);

        // Convex winding test against screen-space outline.
        public static bool Contains(IReadOnlyList<ScreenPoint> outline, double x, double y) {
            if (outline == null || outline.Count < 3) return false;
            var sign = 0;
            for (int i = 0; i < outline.Count; i++) {
                var a = outline[i];
                var b = outline[(i + 1) % outline.Count];
                var cross = (b.X - a.X) * (y - a.Y) - (b.Y - a.Y) * (x - a.X);
                if (cross == 0) continue;
                var side = cross > 0 ? 1 : -1;
                if (sign == 0) sign = side;
                else if (side != sign) return false;
            }
            return true;
        }

        // Generates inward-facing edge strips of given pixel weight around the outline.
        public static IReadOnlyList<ScreenTriangle> OutlineStroke(IReadOnlyList<ScreenPoint> outline, double weight) {
            var triangles = new List<ScreenTriangle>();
            if (outline == null || outline.Count < 3) return triangles;
            double cx = outline.Average(q => q.X), cy = outline.Average(q => q.Y);
            for (int i = 0; i < outline.Count; i++) {
                var a = outline[i];
                var b = outline[(i + 1) % outline.Count];
                double ex = b.X - a.X, ey = b.Y - a.Y, length = Math.Sqrt(ex * ex + ey * ey);
                if (!(length > 0)) continue;
                double nx = -ey / length, ny = ex / length;
                var outward = nx * (cx - a.X) + ny * (cy - a.Y) < 0;
                if (outward) {
                    nx = -nx;
                    ny = -ny;
                }
                var c = new ScreenPoint(b.X + nx * weight, b.Y + ny * weight);
                var d = new ScreenPoint(a.X + nx * weight, a.Y + ny * weight);
                triangles.Add(new ScreenTriangle(a, b, c));
                triangles.Add(new ScreenTriangle(a, c, d));
            }
            return triangles;
        }

        // The corners of the square of the given half size around (x, y), clockwise from the top left.
        static ScreenPoint[] Square(double x, double y, double half) => new[] {
            new ScreenPoint(x - half, y - half), new ScreenPoint(x + half, y - half),
            new ScreenPoint(x + half, y + half), new ScreenPoint(x - half, y + half)
        };
    }
}
