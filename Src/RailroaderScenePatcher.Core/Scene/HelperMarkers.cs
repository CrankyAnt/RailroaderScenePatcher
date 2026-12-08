// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core.Scene {
    // Helper markers for invisible objects: whether one shows, which colliders frame it, and its marking for one camera.
    public static class HelperMarkers {
        // Show helper marker only once renderer kinds finish reading and no unseen static-batched renderer could appear.
        public static bool Shows(ObjectMarkingFrame renderers, bool waits, int unseen) =>
            !waits && unseen == 0 && (renderers == null || !renderers.Bounds.HasValue);

        // Exclude terrain colliders; include triggers only when no solid collider exists because trigger zones extend past the object.
        public static IReadOnlyList<int> Framing(IReadOnlyList<HelperCollider> colliders) {
            var counted = new List<int>();
            if (colliders == null) return counted;
            for (var i = 0; i < colliders.Count; i++) {
                if (Frames(colliders[i])) counted.Add(i);
            }
            var solid = counted.Where(i => !colliders[i].Trigger).ToList();
            return solid.Count != 0 ? solid : counted;
        }

        // Skip individual colliders whose corners fail to read instead of failing the whole object.
        public static IReadOnlyList<ObjectMarkingBox> ColliderBoxes(IReadOnlyList<int> framing,
            Func<int, IReadOnlyList<WorldPoint>> corners) {
            if (corners == null) throw new ArgumentNullException(nameof(corners));
            var boxes = new List<ObjectMarkingBox>();
            foreach (var index in framing ?? Array.Empty<int>()) {
                var box = TryCorners(corners, index);
                if (box == null || box.Count != 8) continue;
                boxes.Add(ColliderBox(index, box));
            }
            return boxes;
        }

        // Uncut by ground (null ground callback) so the helper frame shows exact collider bounds.
        public static HelperMarking Mark(WorldPoint pivot, WorldPoint camera, IReadOnlyList<ObjectMarkingBox> colliders,
            Func<WorldPoint, ClipPoint> project, ScreenRect view, double frameDistance = ObjectMarkingGeometry.FrameDistance,
            WorldBasis? orientation = null) {
            if (project == null) throw new ArgumentNullException(nameof(project));
            var marker = OnScreen(project(pivot), view);
            var bounds = (colliders ?? Array.Empty<ObjectMarkingBox>())
                .Select(Groundless)
                .ToArray();
            var distance = Distance(pivot, camera);
            if (bounds.Length != 0) {
                var framed = ObjectMarkingGeometry.Frame(pivot, camera, bounds, project, view, null, frameDistance, orientation);
                if (framed.Bounds.HasValue) distance = framed.Distance;
                if (framed.Frame.HasValue) {
                    var outline = MarkerShapes.VisibleOutline(framed.Outline);
                    return new HelperMarking(pivot, marker, framed.Frame, outline, distance, true);
                }
            }
            if (marker.HasValue && distance <= frameDistance) return MarkerFrame(pivot, marker.Value, distance);
            return new HelperMarking(pivot, marker, null, null, distance, false);
        }

        static bool Frames(HelperCollider collider) =>
            !collider.Terrain && RendererOutlines.Outlines(collider.Enabled, false, collider.Chain);

        static IReadOnlyList<WorldPoint> TryCorners(Func<int, IReadOnlyList<WorldPoint>> corners, int index) {
            try {
                return corners(index);
            } catch {
                return null;
            }
        }

        // The collider's world-aligned box around its corners, which keeps the corners for its turn.
        static ObjectMarkingBox ColliderBox(int index, IReadOnlyList<WorldPoint> box) {
            var minX = box.Min(c => c.X);
            var maxX = box.Max(c => c.X);
            var minY = box.Min(c => c.Y);
            var maxY = box.Max(c => c.Y);
            var minZ = box.Min(c => c.Z);
            var maxZ = box.Max(c => c.Z);
            var center = new WorldPoint((minX + maxX) / 2, (minY + maxY) / 2, (minZ + maxZ) / 2);
            var extents = new WorldPoint((maxX - minX) / 2, (maxY - minY) / 2, (maxZ - minZ) / 2);
            return new ObjectMarkingBox($"collider #{index}", center, extents, box.ToArray());
        }

        static ObjectMarkingBox Groundless(ObjectMarkingBox collider) =>
            new ObjectMarkingBox(collider.Name, collider.Center, collider.Extents, collider.Oriented, ObjectMarkingBoxKind.Mesh, null);

        // The padded square marker frame, for objects without a collider frame in view.
        static HelperMarking MarkerFrame(WorldPoint pivot, ScreenPoint marker, double distance) {
            var outline = MarkerShapes.MarkerOutline(marker.X, marker.Y);
            var half = MarkerShapes.MarkerSize / 2 + MarkerShapes.MarkerMargin;
            var left = (float)(marker.X - half);
            var top = (float)(marker.Y - half);
            var frame = ScreenRect.FromEdges(left, top, (float)(marker.X + half), (float)(marker.Y + half));
            return new HelperMarking(pivot, marker, frame, outline, distance, false);
        }

        static double Distance(WorldPoint a, WorldPoint b) {
            double dx = a.X - b.X, dy = a.Y - b.Y, dz = a.Z - b.Z;
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        // The pivot's screen position, or null when it lies behind the camera or has no finite position.
        static ScreenPoint? OnScreen(ClipPoint p, ScreenRect view) {
            var usable = p.W > 0 && PlacementMath.IsFinite(p.X) && PlacementMath.IsFinite(p.Y) && PlacementMath.IsFinite(p.W);
            if (!usable) return null;
            var screen = ClipSpace.Screen(p, view);
            return PlacementMath.IsFinite(screen.X) && PlacementMath.IsFinite(screen.Y) ? screen : (ScreenPoint?)null;
        }
    }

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
