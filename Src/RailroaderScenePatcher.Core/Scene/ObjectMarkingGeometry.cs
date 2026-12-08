// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Scene {
    // An object frame: the piece of an object's boxes that frames it, and that piece's frame for one camera.
    public static class ObjectMarkingGeometry {
        // 500 m matches the native map editor's default gizmo distance (550 m limit minus one 50 m step).
        public const double FrameDistance = 500;
        // Excludes oversized proxy/culling volumes relative to the marker's box.
        public const double ExtentFactor = 4, ExtentMargin = 10;
        // Join boxes within JoinFraction of the seed's size (at least 1 m) into the growing piece.
        public const double JoinFraction = .25, MinimumJoin = 1;
        const string LargerReason = "its box is much larger than the marker's box";
        const string ApartReason = "its box is too far from the marker";
        // > sqrt(3) so the AABB bounds any rotated box inside the circumsphere.
        const double ReachSlack = 1.75;

        // Groups pass infinite frameDistance when within group distance; whole=true includes all boxes (e.g., root with child lamps).
        public static ObjectMarkingFrame Frame(WorldPoint anchor, WorldPoint camera, IReadOnlyList<ObjectMarkingBox> boxes,
            Func<WorldPoint, ClipPoint> project, ScreenRect view, List<string> decisions, double frameDistance = FrameDistance,
            WorldBasis? orientation = null, bool whole = false) {
            if (boxes == null) throw new ArgumentNullException(nameof(boxes));
            if (project == null) throw new ArgumentNullException(nameof(project));
            var kept = PieceOf(anchor, boxes, orientation, whole);
            return Frame(kept, camera, project, view, decisions, frameDistance);
        }

        // Computes the camera-independent framed piece around the anchor box.
        public static ObjectMarkingPiece PieceOf(WorldPoint anchor, IReadOnlyList<ObjectMarkingBox> boxes, WorldBasis? orientation = null,
            bool whole = false) {
            if (boxes == null) throw new ArgumentNullException(nameof(boxes));
            var kindNotes = new List<BoxNote>();
            var open = new List<ObjectMarkingBox>();
            foreach (var box in boxes) {
                var reason = KindReason(box);
                if (reason == null) open.Add(box);
                else kindNotes.Add(new BoxNote(box, reason));
            }
            var counted = open.ToArray();
            if (open.Count == 0 || !anchor.IsFinite) return new ObjectMarkingPiece(kindNotes, counted);
            var seed = SeedOf(open, anchor);
            open.Remove(seed);
            var pieceNotes = new List<BoxNote>();
            DropLarger(open, seed, whole, pieceNotes);
            var piece = new List<ObjectMarkingBox> { seed };
            var bounds = JoinNear(seed, open, piece, whole);
            foreach (var box in open) pieceNotes.Add(new BoxNote(box, ApartReason));
            // Whole objects with >SpreadGap between clusters get no single frame so clicks don't hit empty terrain between them.
            var spread = whole && piece.Count > 1 && BoxFitting.Spread(piece.Select(MarkingBoxes.CornersOf));
            var axes = orientation ?? MarkingBoxes.BasisOf(seed);
            return new ObjectMarkingPiece(kindNotes, counted, pieceNotes, piece, bounds, spread, axes, Reach(piece));
        }

        // Skips ground rays and projection when outside view unless diagnostic decisions are requested.
        public static ObjectMarkingFrame Frame(ObjectMarkingPiece kept, WorldPoint camera, Func<WorldPoint, ClipPoint> project,
            ScreenRect view, List<string> decisions, double frameDistance = FrameDistance) {
            if (kept == null) throw new ArgumentNullException(nameof(kept));
            if (project == null) throw new ArgumentNullException(nameof(project));
            AddNotes(decisions, kept.KindNotes);
            if (kept.Boxes == null || !camera.IsFinite) {
                foreach (var box in kept.Counted) decisions?.Add(FrameDecisions.Invalid(box.Name));
                return new ObjectMarkingFrame(null, Double.NaN);
            }
            AddNotes(decisions, kept.PieceNotes);
            var piece = kept.Boxes;
            var bounds = kept.Bounds.Value;
            var distance = DistanceOutside(bounds, camera);
            if (kept.Spread) {
                foreach (var box in piece) decisions?.Add(FrameDecisions.Spread(box.Name));
                return new ObjectMarkingFrame(null, distance, null, bounds);
            }
            if (!(distance <= frameDistance)) {
                foreach (var box in piece) decisions?.Add(FrameDecisions.TooFar(box.Name, distance));
                // Skip ground reads beyond frameDistance; unframed marker uses the uncut box center.
                return new ObjectMarkingFrame(null, distance, null, bounds, piece, kept.Uncut());
            }
            // Clip to view only at projection so near-plane boxes still outline without spreading across the screen.
            var hidden = decisions == null && kept.Reach.HasValue && OutsideView(kept.Reach.Value, project);
            if (hidden) return new ObjectMarkingFrame(null, distance, null, bounds, piece);
            var standing = Standing(piece, decisions, out var stands);
            var drawn = standing.Count switch {
                0 => default,
                1 => DrawOne(standing[0], stands, project, view, decisions),
                _ => DrawMany(standing, stands, kept.Axes, project, view, decisions),
            };
            var points = drawn.Points;
            if (points == null || points.Count == 0) {
                return new ObjectMarkingFrame(null, distance, null, bounds, piece, null, drawn.Enclosing, standing.Count);
            }
            var frame = BoxProjection.FrameRect(points);
            var outline = BoxProjection.FrameOutline(points);
            return new ObjectMarkingFrame(frame, distance, outline, bounds, piece, drawn.Marker, drawn.Enclosing, standing.Count);
        }

        // Why a box cannot frame its object at all, or null when it can.
        static string KindReason(ObjectMarkingBox box) => box.Kind switch {
            ObjectMarkingBoxKind.Effect => "it is an effect",
            ObjectMarkingBoxKind.ShadowsOnly => "it draws only shadows",
            ObjectMarkingBoxKind.LowerLod => "it is a lower level of detail",
            _ => HasValidBox(box) ? null : "its box has invalid coordinates or size",
        };

        static bool HasValidBox(ObjectMarkingBox box) {
            var extents = box.Extents;
            return box.Center.IsFinite && extents.IsFinite && extents.X >= 0 && extents.Y >= 0 && extents.Z >= 0;
        }

        // Seed box under anchor, else nearest surface, nearest center, smallest size.
        static ObjectMarkingBox SeedOf(List<ObjectMarkingBox> open, WorldPoint anchor) {
            var seed = open[0];
            foreach (var box in open) {
                if (Precedes(box, seed, anchor)) seed = box;
            }
            return seed;
        }

        static bool Precedes(ObjectMarkingBox box, ObjectMarkingBox seed, WorldPoint anchor) {
            var distance = Distance(box, anchor);
            var seedDistance = Distance(seed, anchor);
            if (distance != seedDistance) return distance < seedDistance;
            var square = Square(box.Center, anchor);
            var seedSquare = Square(seed.Center, anchor);
            if (square != seedSquare) return square < seedSquare;
            return Size(box) < Size(seed);
        }

        static void DropLarger(List<ObjectMarkingBox> open, ObjectMarkingBox seed, bool whole, List<BoxNote> notes) {
            var limit = whole ? Double.PositiveInfinity : Math.Max(Size(seed) * ExtentFactor, Size(seed) + ExtentMargin);
            for (int i = open.Count - 1; i >= 0; i--) {
                if (Size(open[i]) > limit) {
                    notes.Add(new BoxNote(open[i], LargerReason));
                    open.RemoveAt(i);
                }
            }
        }

        // Moves every open box within the join distance of the growing piece into it until none joins; returns the piece's bounds.
        static WorldBox JoinNear(ObjectMarkingBox seed, List<ObjectMarkingBox> open, List<ObjectMarkingBox> piece, bool whole) {
            var join = whole ? Double.PositiveInfinity : Math.Max(MinimumJoin, Size(seed) * JoinFraction);
            var bounds = new GrowingBox();
            bounds.Take(seed);
            for (var joined = true; joined;) {
                joined = false;
                for (int i = open.Count - 1; i >= 0; i--) {
                    var box = open[i];
                    if (bounds.GapTo(box) > join) continue;
                    bounds.Take(box);
                    piece.Add(box);
                    open.RemoveAt(i);
                    joined = true;
                }
            }
            return bounds.ToBox();
        }

        // Conservative world AABB enclosing rotated/oriented bounds (radius * ReachSlack) for fast frustum rejection.
        static WorldBox? Reach(List<ObjectMarkingBox> piece) {
            var reach = new GrowingBox();
            foreach (var box in piece) {
                reach.TakeFinite(MarkingBoxes.BoxCorners(box));
                if (box.Oriented != null) reach.TakeFinite(box.Oriented);
            }
            if (reach.IsEmpty) return null;
            if (piece.Count > 1) return SphereReach(reach);
            var min = new WorldPoint(reach.MinX - .01, reach.MinY - .01, reach.MinZ - .01);
            var max = new WorldPoint(reach.MaxX + .01, reach.MaxY + .01, reach.MaxZ + .01);
            return new WorldBox(min, max);
        }

        // The cube around the sphere that holds every turn of the reached box.
        static WorldBox SphereReach(GrowingBox reach) {
            var cx = (reach.MinX + reach.MaxX) / 2;
            var cy = (reach.MinY + reach.MaxY) / 2;
            var cz = (reach.MinZ + reach.MaxZ) / 2;
            var hx = (reach.MaxX - reach.MinX) / 2;
            var hy = (reach.MaxY - reach.MinY) / 2;
            var hz = (reach.MaxZ - reach.MinZ) / 2;
            var half = Math.Sqrt(hx * hx + hy * hy + hz * hz) * ReachSlack + 1;
            return new WorldBox(new WorldPoint(cx - half, cy - half, cz - half), new WorldPoint(cx + half, cy + half, cz + half));
        }

        static bool OutsideView(WorldBox box, Func<WorldPoint, ClipPoint> project) =>
            ClipSpace.OutsideBox(box.Min.X, box.Min.Y, box.Min.Z, box.Max.X, box.Max.Y, box.Max.Z, project);

        static void AddNotes(List<string> decisions, IReadOnlyList<BoxNote> notes) {
            if (decisions == null) return;
            foreach (var note in notes) decisions.Add(FrameDecisions.NotUsed(note));
        }

        // Ground burial is decided per-object: objects wholly below a surface from above (e.g., in tunnels) stay uncut;
        // otherwise buried boxes are dropped.
        static List<CutBox> Standing(IReadOnlyList<ObjectMarkingBox> piece, List<string> decisions, out bool stands) {
            var cut = piece
                .Select(box => new CutBox(box, GroundCut.Pieces(MarkingBoxes.CornersOf(box), box.Ground)))
                .ToList();
            stands = cut.Any(entry => entry.Above);
            var standing = new List<CutBox>();
            foreach (var entry in cut) {
                if (stands && !entry.Above) decisions?.Add(FrameDecisions.Buried(entry.Box.Name));
                else standing.Add(entry);
            }
            return standing;
        }

        // Prefer oriented bounds for a single box; fall back to world-aligned bounds if invalid or clipped out.
        static DrawnFrame DrawOne(CutBox entry, bool stands, Func<WorldPoint, ClipPoint> project, ScreenRect view,
            List<string> decisions) {
            var source = entry.Box;
            var box = GroundCut.Kept(entry.Pieces, stands);
            var points = BoxProjection.Project(box, project, view, out var finite);
            var marker = GroundCut.CenterOf(box);
            var oriented = source.Oriented != null && source.Oriented.Count == 8;
            if (points == null && oriented) {
                var aligned = GroundCut.Pieces(MarkingBoxes.BoxCorners(source), source.Ground);
                box = GroundCut.Kept(aligned, stands);
                points = BoxProjection.Project(box, project, view, out finite);
                marker = GroundCut.CenterOf(box);
            }
            decisions?.Add(FrameDecisions.Projected(source.Name, points != null, finite));
            return new DrawnFrame(points, MarkingBoxes.CornersOf(source), marker);
        }

        static DrawnFrame DrawMany(List<CutBox> standing, bool stands, WorldBasis axes, Func<WorldPoint, ClipPoint> project,
            ScreenRect view, List<string> decisions) {
            var box = BoxFitting.BoxAlongPieces(standing.Select(entry => MarkingBoxes.CornersOf(entry.Box)), axes);
            var ground = standing
                .Select(entry => entry.Box.Ground)
                .FirstOrDefault(g => g != null);
            var drawn = GroundCut.Drawn(box, ground, stands);
            var points = BoxProjection.Project(drawn, project, view, out var finite);
            var marker = GroundCut.CenterOf(drawn);
            foreach (var entry in standing) decisions?.Add(FrameDecisions.Projected(entry.Box.Name, points != null, finite));
            return new DrawnFrame(points, box, marker);
        }

        static double DistanceOutside(WorldBox bounds, WorldPoint p) {
            var dx = GrowingBox.Gap(bounds.Min.X, bounds.Max.X, p.X, 0);
            var dy = GrowingBox.Gap(bounds.Min.Y, bounds.Max.Y, p.Y, 0);
            var dz = GrowingBox.Gap(bounds.Min.Z, bounds.Max.Z, p.Z, 0);
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        static double Distance(ObjectMarkingBox box, WorldPoint p) {
            var dx = Math.Max(0, Math.Abs(p.X - box.Center.X) - box.Extents.X);
            var dy = Math.Max(0, Math.Abs(p.Y - box.Center.Y) - box.Extents.Y);
            var dz = Math.Max(0, Math.Abs(p.Z - box.Center.Z) - box.Extents.Z);
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        // Squared distance between two points.
        static double Square(WorldPoint a, WorldPoint b) =>
            (a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y) + (a.Z - b.Z) * (a.Z - b.Z);

        static double Size(ObjectMarkingBox box) => 2 * Math.Max(box.Extents.X, Math.Max(box.Extents.Y, box.Extents.Z));

        // One box of the piece with its ground-cut slices.
        readonly struct CutBox {
            internal CutBox(ObjectMarkingBox box, List<CutPiece> pieces) {
                Box = box;
                Pieces = pieces;
            }

            internal ObjectMarkingBox Box { get; }
            internal List<CutPiece> Pieces { get; }
            internal bool Above => Pieces.Any(q => q.Above);
        }

        // What projecting the standing boxes gave: screen points (null when none), the uncut box and the marker.
        readonly struct DrawnFrame {
            internal DrawnFrame(List<ScreenPoint> points, IReadOnlyList<WorldPoint> enclosing, WorldPoint? marker) {
                Points = points;
                Enclosing = enclosing;
                Marker = marker;
            }

            internal List<ScreenPoint> Points { get; }
            internal IReadOnlyList<WorldPoint> Enclosing { get; }
            internal WorldPoint? Marker { get; }
        }
    }

    // The frame decisions an object frame reports per box, for the diagnostic output.
    internal static class FrameDecisions {
        internal static string NotUsed(BoxNote note) => $"{note.Box.Name}: Not used for the frame because {note.Reason}.";

        internal static string Invalid(string name) => $"{name}: Can't draw a frame because the object or camera position is invalid.";

        internal static string Spread(string name) =>
            $"{name}: Can't draw a frame because the gaps between sets of boxes exceed {ShownNumber.Text(BoxFitting.SpreadGap)} m.";

        internal static string TooFar(string name, double distance) =>
            $"{name}: Used for the marker, but too far away for a frame at {ShownNumber.Text(distance)} m.";

        internal static string Buried(string name) => $"{name}: Part of the object, but below the surface and outside the frame.";

        internal static string Projected(string name, bool hasPoints, bool finite) => $"{name}: {Outcome(hasPoints, finite)}";

        static string Outcome(bool hasPoints, bool finite) {
            if (hasPoints) return "used";
            return finite ? "outside view" : "invalid screen position";
        }
    }

    // A world-aligned box that grows to take in boxes and points; empty until it takes the first.
    internal sealed class GrowingBox {
        internal double MinX { get; private set; } = Double.PositiveInfinity;
        internal double MinY { get; private set; } = Double.PositiveInfinity;
        internal double MinZ { get; private set; } = Double.PositiveInfinity;
        internal double MaxX { get; private set; } = Double.NegativeInfinity;
        internal double MaxY { get; private set; } = Double.NegativeInfinity;
        internal double MaxZ { get; private set; } = Double.NegativeInfinity;

        internal bool IsEmpty => !(MinX <= MaxX) || !(MinY <= MaxY) || !(MinZ <= MaxZ);

        // Distance along one axis from the span [min, max] to the span center +- extent; 0 when they overlap.
        internal static double Gap(double min, double max, double center, double extent) =>
            Math.Max(0, Math.Max(min - (center + extent), (center - extent) - max));

        internal void Take(ObjectMarkingBox box) {
            var center = box.Center;
            var extents = box.Extents;
            MinX = Math.Min(MinX, center.X - extents.X);
            MaxX = Math.Max(MaxX, center.X + extents.X);
            MinY = Math.Min(MinY, center.Y - extents.Y);
            MaxY = Math.Max(MaxY, center.Y + extents.Y);
            MinZ = Math.Min(MinZ, center.Z - extents.Z);
            MaxZ = Math.Max(MaxZ, center.Z + extents.Z);
        }

        // Takes the finite points and skips the others.
        internal void TakeFinite(IReadOnlyList<WorldPoint> points) {
            foreach (var p in points) {
                if (!p.IsFinite) continue;
                MinX = Math.Min(MinX, p.X);
                MinY = Math.Min(MinY, p.Y);
                MinZ = Math.Min(MinZ, p.Z);
                MaxX = Math.Max(MaxX, p.X);
                MaxY = Math.Max(MaxY, p.Y);
                MaxZ = Math.Max(MaxZ, p.Z);
            }
        }

        // The largest per-axis gap between this box and the given box.
        internal double GapTo(ObjectMarkingBox box) {
            var center = box.Center;
            var extents = box.Extents;
            var x = Gap(MinX, MaxX, center.X, extents.X);
            var y = Gap(MinY, MaxY, center.Y, extents.Y);
            var z = Gap(MinZ, MaxZ, center.Z, extents.Z);
            return Math.Max(x, Math.Max(y, z));
        }

        internal WorldBox ToBox() => new WorldBox(new WorldPoint(MinX, MinY, MinZ), new WorldPoint(MaxX, MaxY, MaxZ));
    }
}
