// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core.Scene {
    // Projects kept boxes to screen points, and turns those points into a frame and its outline.
    internal static class BoxProjection {
        // Screen pixels a frame and its outline stand off the projected points.
        internal const double Margin = 4;
        // Corner indices of each box face, as corner index bits 0/1/2 map to the box axes.
        static readonly int[][] Faces = {
            new[] { 0, 2, 6, 4 }, new[] { 1, 3, 7, 5 }, new[] { 0, 1, 5, 4 },
            new[] { 2, 3, 7, 6 }, new[] { 0, 1, 3, 2 }, new[] { 4, 5, 7, 6 }
        };

        // Project corners directly when wholly inside frustum; clip faces against all 6 planes only when crossing a view boundary.
        // Null when nothing projects; finite turns false, with a null result, when a point has no finite screen position.
        internal static List<ScreenPoint> Project(List<CutPiece> pieces, Func<WorldPoint, ClipPoint> project, ScreenRect view,
            out bool finite) {
            finite = true;
            var points = new List<ScreenPoint>();
            foreach (var piece in pieces) {
                if (piece.Whole && pieces.Count > 1) continue;
                if (piece.Corners.Length == 0) continue;
                if (!AddBox(piece.Corners, project, view, points)) {
                    finite = false;
                    return null;
                }
            }
            return points.Count == 0 ? null : points;
        }

        // The screen rectangle around the points, grown by the frame margin.
        internal static ScreenRect FrameRect(List<ScreenPoint> points) {
            var margin = Margin;
            var left = points.Min(q => q.X) - margin;
            var top = points.Min(q => q.Y) - margin;
            var right = points.Max(q => q.X) + margin;
            var bottom = points.Max(q => q.Y) + margin;
            return ScreenRect.FromEdges((float)left, (float)top, (float)right, (float)bottom);
        }

        // Convex hull after expanding each projected point by the frame margin on all sides.
        internal static IReadOnlyList<ScreenPoint> FrameOutline(IEnumerable<ScreenPoint> points) {
            var margin = Margin;
            var grown = new List<ScreenPoint>();
            foreach (var q in points) {
                grown.Add(new ScreenPoint(q.X - margin, q.Y - margin));
                grown.Add(new ScreenPoint(q.X + margin, q.Y - margin));
                grown.Add(new ScreenPoint(q.X + margin, q.Y + margin));
                grown.Add(new ScreenPoint(q.X - margin, q.Y + margin));
            }
            return ConvexHull.Hull(grown);
        }

        // Adds the screen points of one box; false when one of them has no finite position.
        static bool AddBox(WorldPoint[] corners, Func<WorldPoint, ClipPoint> project, ScreenRect view, List<ScreenPoint> points) {
            var clips = new ClipPoint[corners.Length];
            var inside = true;
            for (int i = 0; i < corners.Length; i++) {
                var clip = project(corners[i]);
                if (!clip.IsFinite) return false;
                clips[i] = clip;
                if (OutsideFrustum(clip)) inside = false;
            }
            if (inside) return AddAll(clips, view, points);
            foreach (var face in Faces) {
                if (!AddFace(corners, face, project, view, points)) return false;
            }
            return true;
        }

        static bool OutsideFrustum(ClipPoint q) => !(q.W > 0) || Math.Abs(q.X) > q.W || Math.Abs(q.Y) > q.W || Math.Abs(q.Z) > q.W;

        static bool AddAll(ClipPoint[] clips, ScreenRect view, List<ScreenPoint> points) {
            foreach (var q in clips) {
                if (!Add(points, q, view)) return false;
            }
            return true;
        }

        // Adds the part of one box face that lies inside the view frustum.
        static bool AddFace(WorldPoint[] corners, int[] face, Func<WorldPoint, ClipPoint> project, ScreenRect view,
            List<ScreenPoint> points) {
            var polygon = new List<ClipPoint>();
            foreach (var index in face) polygon.Add(project(corners[index]));
            for (int plane = 0; plane < 6 && polygon.Count != 0; plane++) polygon = ClipSpace.ClipPolygon(polygon, plane);
            foreach (var q in polygon) {
                if (q.W > 0 && !Add(points, q, view)) return false;
            }
            return true;
        }

        static bool Add(List<ScreenPoint> points, ClipPoint p, ScreenRect view) {
            var screen = ClipSpace.Screen(p, view);
            if (!PlacementMath.IsFinite(screen.X) || !PlacementMath.IsFinite(screen.Y)) return false;
            points.Add(screen);
            return true;
        }
    }
}
