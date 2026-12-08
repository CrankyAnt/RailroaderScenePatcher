// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core.Scene {
    // Group frames: one box around a group's members, a crossing's parts or a moving group's parts, and its frame for one camera.
    public static class GroupMarkingGeometry {
        public static GroupMarking GroupFrame(WorldPoint camera, IReadOnlyList<WorldPoint> anchors,
            IReadOnlyList<ObjectMarkingFrame> frames, WorldBasis? orientation, Func<double, double, double?> ground,
            Func<WorldPoint, ClipPoint> project, ScreenRect view, IReadOnlyList<bool> listed = null) {
            if (anchors == null) throw new ArgumentNullException(nameof(anchors));
            if (project == null) throw new ArgumentNullException(nameof(project));
            var kept = GroupPieceOf(anchors, frames, orientation, listed);
            return GroupFrame(kept, camera, ground, project, view);
        }

        public static ObjectMarkingGroupPiece GroupPieceOf(IReadOnlyList<WorldPoint> anchors, IReadOnlyList<ObjectMarkingFrame> frames,
            WorldBasis? orientation, IReadOnlyList<bool> listed = null) {
            if (anchors == null) throw new ArgumentNullException(nameof(anchors));
            var counted = Listed(anchors, listed);
            var countedFrames = frames == null ? null : Listed(frames, listed);
            // Use object anchor only when it has no boxes so an offset group pivot does not stretch the frame.
            var held = new List<IReadOnlyList<WorldPoint>>();
            for (int k = 0; k < counted.Count; k++) {
                var boxes = MemberBoxes(countedFrames, k);
                if (boxes != null && boxes.Count != 0) held.AddRange(boxes);
                else if (counted[k].IsFinite) held.Add(new[] { counted[k] });
            }
            return GroupPiece(held, orientation, Sources(anchors, frames), listed?.ToArray());
        }

        // Serialized bounds/positions are supplied in the group's own frame so the box rotates with it.
        public static ObjectMarkingGroupPiece MovingGroupPiece(
            IEnumerable<(WorldPoint Position, IReadOnlyList<WorldPoint> Bounds, bool Moves)> parts) {
            var held = parts
                .Where(part => part.Moves)
                .Select(part => part.Bounds?.Count > 0 ? part.Bounds : new[] { part.Position })
                .ToArray();
            IReadOnlyList<IReadOnlyList<WorldPoint>> pieces = held.Length == 0 ? new[] { new[] { default(WorldPoint) } } : held;
            return GroupPiece(pieces, null, null, null);
        }

        // A grade crossing's frame: one upright box that holds every part the outliner lists for the crossing.
        // along is the direction of a crossing pad, which lies along its track, so the box lies along the crossing
        // whatever way its controller or its holder is turned. Without a pad the box fits the parts.
        public static ObjectMarkingGroupPiece CrossingPiece(IEnumerable<IReadOnlyList<WorldPoint>> parts, WorldPoint? along) {
            var held = parts?.Where(part => part != null && part.Any(p => p.IsFinite)).ToList() ?? new List<IReadOnlyList<WorldPoint>>();
            var box = PadBox(held, along) ?? BoxFitting.BoxAlongPieces(held, WorldBasis.World);
            var spread = held.Count > 1 && BoxFitting.Spread(held);
            return new ObjectMarkingGroupPiece(box, MiddleOf(box), spread, null, null, null);
        }

        public static GroupMarking GroupFrame(ObjectMarkingGroupPiece kept, WorldPoint camera, Func<double, double, double?> ground,
            Func<WorldPoint, ClipPoint> project, ScreenRect view, bool showDetails = false) {
            if (kept == null) throw new ArgumentNullException(nameof(kept));
            if (project == null) throw new ArgumentNullException(nameof(project));
            var box = kept.Box;
            if (box == null || !camera.IsFinite) return new GroupMarking(Double.NaN, default, null, null);
            // Distance uses the uncut box so the mode switch and marker position agree.
            var distance = MarkingBoxes.DistanceTo(box, camera);
            var center = kept.Center;
            if (kept.Spread) return new GroupMarking(distance, center, null, null, null, true);
            var shows = ComplexDisplay.Shows(distance);
            if (!showDetails && shows == GroupShows.Objects) return new GroupMarking(distance, center, null, null);
            // Beyond FrameDistance, groups show only their marker at the uncut box center.
            var markerOnly = !showDetails && shows != GroupShows.MarkerAndFrame;
            if (markerOnly || OutsideCorners(box, project)) return new GroupMarking(distance, center, null, null, center);
            var drawn = GroundCut.Drawn(box, ground, stands: true);
            var marker = kept.HasFixedMiddle ? center : GroundCut.CenterOf(drawn);
            var points = BoxProjection.Project(drawn, project, view, out _);
            if (points == null || points.Count == 0) return new GroupMarking(distance, center, null, null, marker);
            var frame = BoxProjection.FrameRect(points);
            var outline = BoxProjection.FrameOutline(points);
            return new GroupMarking(distance, center, frame, outline, marker);
        }

        static List<IReadOnlyList<WorldPoint>> MemberBoxes(IReadOnlyList<ObjectMarkingFrame> frames, int k) {
            var frame = frames != null && k < frames.Count ? frames[k] : null;
            return frame?.PieceBoxes().ToList();
        }

        // Per anchor: the piece list its frame lends, else the anchor itself.
        static object[] Sources(IReadOnlyList<WorldPoint> anchors, IReadOnlyList<ObjectMarkingFrame> frames) {
            var sources = new object[anchors.Count];
            for (var k = 0; k < anchors.Count; k++) sources[k] = (object)ObjectMarkingFrame.LentAt(frames, k) ?? anchors[k];
            return sources;
        }

        static ObjectMarkingGroupPiece GroupPiece(IReadOnlyList<IReadOnlyList<WorldPoint>> held, WorldBasis? orientation, object[] sources,
            bool[] listed) {
            var box = BoxFitting.BoxAlongPieces(held, orientation ?? WorldBasis.World);
            var spread = sources != null && box != null && held.Count > 1 && BoxFitting.Spread(held);
            return new ObjectMarkingGroupPiece(box, MiddleOf(box), spread, sources, orientation, listed);
        }

        // The upright box along the crossing pad's direction, or null without a usable direction.
        static WorldPoint[] PadBox(List<IReadOnlyList<WorldPoint>> held, WorldPoint? along) {
            if (!along.HasValue || !along.Value.IsFinite) return null;
            double x = along.Value.X, z = along.Value.Z, length = Math.Sqrt(x * x + z * z);
            if (!(length > 1e-6)) return null;
            var forward = new WorldPoint(x / length, 0, z / length);
            var side = new WorldPoint(-z / length, 0, x / length);
            return MarkingBoxes.Enclose(held.SelectMany(part => part), new WorldBasis(forward, new WorldPoint(0, 1, 0), side));
        }

        static WorldPoint MiddleOf(WorldPoint[] box) => box == null ? default : MarkingBoxes.CenterOf(box) ?? default;

        // Whether the world box around the corners lies wholly outside the view; false when a corner is not finite.
        static bool OutsideCorners(IReadOnlyList<WorldPoint> corners, Func<WorldPoint, ClipPoint> project) {
            if (corners == null || corners.Count == 0) return false;
            double minX = Double.PositiveInfinity, minY = Double.PositiveInfinity, minZ = Double.PositiveInfinity;
            double maxX = Double.NegativeInfinity, maxY = Double.NegativeInfinity, maxZ = Double.NegativeInfinity;
            for (var i = 0; i < corners.Count; i++) {
                var c = corners[i];
                if (!c.IsFinite) return false;
                if (c.X < minX) minX = c.X;
                if (c.X > maxX) maxX = c.X;
                if (c.Y < minY) minY = c.Y;
                if (c.Y > maxY) maxY = c.Y;
                if (c.Z < minZ) minZ = c.Z;
                if (c.Z > maxZ) maxZ = c.Z;
            }
            return minX <= maxX && ClipSpace.OutsideBox(minX, minY, minZ, maxX, maxY, maxZ, project);
        }

        // Exclude invisible detection spans (listed == false) from group bounds and box.
        static IReadOnlyList<T> Listed<T>(IReadOnlyList<T> objects, IReadOnlyList<bool> listed) =>
            listed == null ? objects : objects.Where((item, k) => k < listed.Count && listed[k]).ToArray();
    }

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
