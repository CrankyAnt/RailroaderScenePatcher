// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core.Scene {
    // The surface a frame stands on: terrain, raised to ballasted track that lies on it.
    public static class FrameGround {
        // Track within 1 m of terrain is ballast; higher track is carried (e.g., bridges) and not ground.
        public const double BallastDepth = 1;

        // Ignore colliders of inventory objects on the terrain layer (e.g., coal heaps),
        // which would raise the frame floor to the object's top.
        public enum SurfaceHit { None, Terrain, Ballast }

        public static SurfaceHit HitKind(bool terrainLayer, bool inventoryObject) {
            if (inventoryObject) return SurfaceHit.None;
            return terrainLayer ? SurfaceHit.Terrain : SurfaceHit.Ballast;
        }

        // Bridges carry track above terrain (> BallastDepth), so carried track and terrain-less track do not cut frames.
        public static double? Surface(double? terrain, IEnumerable<double> track) {
            if (!terrain.HasValue || !PlacementMath.IsFinite(terrain.Value)) return null;
            var surface = terrain.Value;
            if (track == null) return surface;
            foreach (var height in track) {
                var ballast = PlacementMath.IsFinite(height) && height > surface && height - terrain.Value <= BallastDepth;
                if (ballast) surface = height;
            }
            return surface;
        }
    }

    // Cuts a box at the ground: slices it to sample sloped ground and keeps the part that stands above it.
    internal static class GroundCut {
        // Subdivide boxes along local axes (<= GroundPieces of GroundPiece m) to sample sloped ground per piece.
        const double GroundPiece = 10;
        const int GroundPieces = 5;
        // 60 deg upright threshold; MaxRaise keeps a sliver when ground reaches the box top.
        const double UprightAxis = 0.866, MaxRaise = 0.98;

        // The box as drawn: cut at the ground when it stands and some slice reaches above the ground, else whole.
        internal static List<CutPiece> Drawn(IReadOnlyList<WorldPoint> box, Func<double, double, double?> ground, bool stands) {
            var pieces = Pieces(box, ground);
            var cuts = stands && pieces.Any(q => q.Above && !q.Whole);
            return cuts ? Standing(pieces) : Whole(pieces);
        }

        // The box as kept: cut at the ground when its object stands, else whole.
        internal static List<CutPiece> Kept(List<CutPiece> pieces, bool stands) => stands ? Standing(pieces) : Whole(pieces);

        internal static WorldPoint? CenterOf(List<CutPiece> box) => MarkingBoxes.CenterOf(box?.FirstOrDefault()?.Corners);

        // First entry is the undivided box for unburied whole-object framing; remaining entries subdivide along local axes.
        internal static List<CutPiece> Pieces(IReadOnlyList<WorldPoint> corners, Func<double, double, double?> ground) {
            var whole = new CutPiece { Corners = corners.ToArray(), Whole = true, Above = ground == null };
            var pieces = new List<CutPiece> { whole };
            if (ground == null) return pieces;
            var origin = corners[0];
            var axes = MarkingBoxes.EdgesOf(corners);
            var counts = axes.Select(SliceCount).ToArray();
            for (int i = 0; i < counts[0]; i++) {
                for (int j = 0; j < counts[1]; j++) {
                    for (int k = 0; k < counts[2]; k++) pieces.Add(Slice(origin, axes, counts, new[] { i, j, k }, ground));
                }
            }
            return pieces;
        }

        // Project ground-above piece fractions back onto local axes; clamp upright lower bound to keep a sliver.
        internal static List<CutPiece> Standing(List<CutPiece> pieces) {
            var whole = pieces.First(q => q.Whole);
            var above = pieces
                .Where(q => !q.Whole && q.Above && q.Range != null)
                .ToList();
            if (above.Count == 0) return new List<CutPiece> { whole };
            var corners = whole.Corners;
            var origin = corners[0];
            var axes = MarkingBoxes.EdgesOf(corners);
            var lower = new double[3];
            var upper = new double[3];
            for (int a = 0; a < 3; a++) {
                lower[a] = above.Min(q => q.Range[2 * a]);
                upper[a] = above.Max(q => q.Range[2 * a + 1]);
            }
            RaiseToGround(above, origin, axes, lower, upper);
            var box = MarkingBoxes.Corners(origin, axes, lower, upper);
            return new List<CutPiece> { new CutPiece { Corners = box, Whole = true, Above = true } };
        }

        static List<CutPiece> Whole(List<CutPiece> pieces) => pieces.Where(q => q.Whole).ToList();

        // Slices per box axis: one per GroundPiece metres of its ground length, at least one and at most GroundPieces.
        static int SliceCount(WorldPoint axis) {
            var groundLength = Math.Sqrt(axis.X * axis.X + axis.Z * axis.Z);
            return Math.Max(1, Math.Min(GroundPieces, (int)Math.Ceiling(groundLength / GroundPiece)));
        }

        // One slice of the box, with the ground height under its middle; at holds the slice's index per axis.
        static CutPiece Slice(WorldPoint origin, WorldPoint[] axes, int[] counts, int[] at, Func<double, double, double?> ground) {
            var corners = new WorldPoint[8];
            double cx = 0, cz = 0, top = Double.NegativeInfinity;
            for (int c = 0; c < 8; c++) {
                var a = (at[0] + (c & 1)) / (double)counts[0];
                var b = (at[1] + ((c >> 1) & 1)) / (double)counts[1];
                var d = (at[2] + ((c >> 2) & 1)) / (double)counts[2];
                var corner = MarkingBoxes.Along(origin, axes, a, b, d);
                corners[c] = corner;
                cx += corner.X / 8;
                cz += corner.Z / 8;
                top = Math.Max(top, corner.Y);
            }
            var height = ground(cx, cz);
            if (height.HasValue && !PlacementMath.IsFinite(height.Value)) height = null;
            var above = !height.HasValue || top > height.Value;
            return new CutPiece { Corners = corners, Height = height, Above = above, Range = RangeOf(counts, at) };
        }

        static double[] RangeOf(int[] counts, int[] at) {
            var range = new double[6];
            for (int a = 0; a < 3; a++) {
                range[2 * a] = at[a] / (double)counts[a];
                range[2 * a + 1] = (at[a] + 1) / (double)counts[a];
            }
            return range;
        }

        // Lifts the low end of the upright axis to the lowest ground under the kept slices, keeping a sliver.
        static void RaiseToGround(List<CutPiece> above, WorldPoint origin, WorldPoint[] axes, double[] lower, double[] upper) {
            var heights = above
                .Where(q => q.Height.HasValue)
                .Select(q => q.Height.Value)
                .ToList();
            var upright = UprightAxisOf(axes, out var share);
            if (heights.Count == 0 || upright < 0 || share < UprightAxis) return;
            var ground = heights.Min();
            var rest = origin.Y;
            for (int a = 0; a < 3; a++) {
                if (a != upright) rest += axes[a].Y * (lower[a] + upper[a]) / 2;
            }
            var rise = axes[upright].Y;
            var at = (ground - rest) / rise;
            var span = upper[upright] - lower[upright];
            if (rise > 0) lower[upright] = Math.Max(lower[upright], Math.Min(at, upper[upright] - span * (1 - MaxRaise)));
            else upper[upright] = Math.Min(upper[upright], Math.Max(at, lower[upright] + span * (1 - MaxRaise)));
        }

        // The axis closest to vertical and its share of up (|cos| of its angle to up); -1 when no axis leans up at all.
        static int UprightAxisOf(WorldPoint[] axes, out double best) {
            var upright = -1;
            best = 0;
            for (int a = 0; a < 3; a++) {
                var length = MarkingBoxes.Length(axes[a]);
                var share = length > 0 ? Math.Abs(axes[a].Y) / length : 0;
                if (share > best) {
                    best = share;
                    upright = a;
                }
            }
            return upright;
        }
    }

    // One box, or one ground-sampled slice of it, as the frame cutter sees it.
    internal sealed class CutPiece {
        internal WorldPoint[] Corners;
        // Ground height under the slice, or null where unknown.
        internal double? Height;
        // Whether the slice reaches above the ground.
        internal bool Above;
        // Whether this is the undivided box rather than a slice.
        internal bool Whole;
        // The slice's fractions along the box axes: low and high per axis.
        internal double[] Range;
    }
}
