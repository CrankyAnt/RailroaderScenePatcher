// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Scene {
    // Only Mesh outlines; Effect, ShadowsOnly, and LowerLod are excluded.
    public enum ObjectMarkingBoxKind { Mesh, Effect, ShadowsOnly, LowerLod }

    public sealed class ObjectMarkingBox {
        public ObjectMarkingBox(string name, WorldPoint center, WorldPoint extents, IReadOnlyList<WorldPoint> oriented = null,
            ObjectMarkingBoxKind kind = ObjectMarkingBoxKind.Mesh, Func<double, double, double?> ground = null) {
            Name = name ?? ""; Center = center; Extents = extents; Oriented = oriented; Kind = kind; Ground = ground;
        }
        // World ground/ballast height at (x, z), or null where unknown.
        public Func<double, double, double?> Ground { get; }
        public string Name { get; }
        public WorldPoint Center { get; }
        public WorldPoint Extents { get; }
        public IReadOnlyList<WorldPoint> Oriented { get; }
        public ObjectMarkingBoxKind Kind { get; }
    }

    public readonly struct MarkingLink {
        public MarkingLink(bool activeSelf, bool offThroughCuller) { ActiveSelf = activeSelf; OffThroughCuller = offThroughCuller; }
        public bool ActiveSelf { get; }
        public bool OffThroughCuller { get; }
    }
    public readonly struct WorldBox {
        public WorldBox(WorldPoint min, WorldPoint max) { Min = min; Max = max; }
        public WorldPoint Min { get; }
        public WorldPoint Max { get; }
    }

    public readonly struct WorldBasis {
        public WorldBasis(WorldPoint x, WorldPoint y, WorldPoint z) { X = x; Y = y; Z = z; }
        public WorldPoint X { get; }
        public WorldPoint Y { get; }
        public WorldPoint Z { get; }
        public static readonly WorldBasis World = new WorldBasis(new WorldPoint(1, 0, 0), new WorldPoint(0, 1, 0), new WorldPoint(0, 0, 1));
    }

    public sealed class GroupMarking {
        internal GroupMarking(double distance, WorldPoint center, ScreenRect? frame, IReadOnlyList<ScreenPoint> outline, WorldPoint? marker = null, bool spread = false) {
            Distance = distance; Center = center; Frame = frame; Outline = outline; Shows = Complexes.Shows(distance); Marker = marker ?? center; Spread = spread;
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

    public sealed class ObjectMarkingFrame {
        internal ObjectMarkingFrame(ScreenRect? frame, double distance, IReadOnlyList<ScreenPoint> outline = null, WorldBox? bounds = null, IReadOnlyList<ObjectMarkingBox> piece = null, WorldPoint? marker = null,
            IReadOnlyList<WorldPoint> box = null, int boxes = 0) {
            Frame = frame; Distance = distance; Outline = outline; Bounds = bounds; this.piece = piece; Marker = marker; Box = box; Boxes = boxes;
        }
        // Uncut box and source count for debug output.
        public IReadOnlyList<WorldPoint> Box { get; }
        public int Boxes { get; }
        // Anchor on the object's 3D box (uncut beyond FrameDistance) so the marker never wanders with screen clipping.
        public WorldPoint? Marker { get; }
        readonly IReadOnlyList<ObjectMarkingBox> piece;
        internal IEnumerable<IReadOnlyList<WorldPoint>> PieceBoxes() => piece == null ? Enumerable.Empty<IReadOnlyList<WorldPoint>>() : piece.Select(ObjectMarkingGeometry.CornersOf);
        // Kept piece list shared across cameras while cached.
        internal IReadOnlyList<ObjectMarkingBox> Lent => piece;
        public WorldBox? Bounds { get; }
        public ScreenRect? Frame { get; }
        public IReadOnlyList<ScreenPoint> Outline { get; }
        public double Distance { get; }
    }

    public sealed class ObjectMarkingPiece {
        internal ObjectMarkingPiece(IReadOnlyList<KeyValuePair<ObjectMarkingBox, string>> kindNotes, IReadOnlyList<ObjectMarkingBox> counted,
            IReadOnlyList<KeyValuePair<ObjectMarkingBox, string>> pieceNotes = null, IReadOnlyList<ObjectMarkingBox> boxes = null, WorldBox? bounds = null,
            bool spread = false, WorldBasis axes = default, WorldBox? reach = null) {
            KindNotes = kindNotes; Counted = counted; PieceNotes = pieceNotes ?? Array.Empty<KeyValuePair<ObjectMarkingBox, string>>(); Boxes = boxes; Bounds = bounds;
            Spread = spread; Axes = axes; Reach = reach;
        }
        internal IReadOnlyList<KeyValuePair<ObjectMarkingBox, string>> KindNotes { get; }
        internal IReadOnlyList<KeyValuePair<ObjectMarkingBox, string>> PieceNotes { get; }
        internal IReadOnlyList<ObjectMarkingBox> Counted { get; }
        internal IReadOnlyList<ObjectMarkingBox> Boxes { get; }
        internal bool Spread { get; }
        internal WorldBasis Axes { get; }
        // Conservative world AABB for fast frustum rejection before ground sampling.
        internal WorldBox? Reach { get; }
        public WorldBox? Bounds { get; }
        bool uncutKnown; WorldPoint? uncut;
        // Cached center of the uncut box for unframed marker placement.
        internal WorldPoint? Uncut() {
            if (uncutKnown) return uncut;
            var box = Boxes.Count == 1 ? ObjectMarkingGeometry.CornersOf(Boxes[0]) : ObjectMarkingGeometry.BoxAlongPieces(Boxes.Select(ObjectMarkingGeometry.CornersOf), Axes);
            uncut = box == null ? null : ObjectMarkingGeometry.CenterOfBox(box);
            uncutKnown = true;
            return uncut;
        }
    }

    public sealed class ObjectMarkingGroupPiece {
        internal ObjectMarkingGroupPiece(WorldPoint[] box, WorldPoint center, bool spread, object[] sources, WorldBasis? orientation, bool[] listed) {
            Box = box; Center = center; Spread = spread; this.sources = sources; this.orientation = orientation; this.listed = listed;
        }
        internal WorldPoint[] Box { get; }
        public WorldPoint Center { get; }
        internal bool Spread { get; }
        internal bool HasFixedMiddle => sources == null;
        public ObjectMarkingGroupPiece InWorld(Func<WorldPoint, WorldPoint> toWorld) =>
            new ObjectMarkingGroupPiece(Box?.Select(toWorld).ToArray(), toWorld(Center), Spread, sources, orientation, listed);
        readonly object[] sources; readonly WorldBasis? orientation; readonly bool[] listed;
        // Validates that kept member boxes, boxless anchors, anchor orientation, and listed flags still match.
        public bool Holds(IReadOnlyList<WorldPoint> anchors, IReadOnlyList<ObjectMarkingFrame> frames, WorldBasis? currentOrientation, IReadOnlyList<bool> currentListed) {
            if (sources == null || anchors == null || anchors.Count != sources.Length || !SameBasis(orientation, currentOrientation)) return false;
            if ((listed == null) != (currentListed == null)) return false;
            if (listed != null) {
                if (listed.Length != currentListed.Count) return false;
                for (var i = 0; i < listed.Length; i++) if (listed[i] != currentListed[i]) return false;
            }
            for (var k = 0; k < sources.Length; k++) {
                var lent = frames != null && k < frames.Count ? frames[k]?.Lent : null;
                if (lent != null && lent.Count != 0) { if (!ReferenceEquals(lent, sources[k])) return false; }
                else if (!(sources[k] is WorldPoint q) || !Same(anchors[k], q)) return false;
            }
            return true;
        }
        static bool Same(WorldPoint a, WorldPoint b) => a.X.Equals(b.X) && a.Y.Equals(b.Y) && a.Z.Equals(b.Z);
        static bool SameBasis(WorldBasis? a, WorldBasis? b) =>
            a.HasValue == b.HasValue && (!a.HasValue || (Same(a.Value.X, b.Value.X) && Same(a.Value.Y, b.Value.Y) && Same(a.Value.Z, b.Value.Z)));
    }

    public static class ObjectMarkingGeometry {
        // 500 m matches the native map editor's default gizmo distance (550 m limit minus one 50 m step).
        public const double FrameDistance = 500;
        // Excludes oversized proxy/culling volumes relative to the marker's box.
        public const double ExtentFactor = 4, ExtentMargin = 10;
        // Join boxes within JoinFraction of the seed's size (at least 1 m) into the growing piece.
        public const double JoinFraction = .25, MinimumJoin = 1;
        public const double Margin = 4;
        // Subdivide boxes along local axes (<= GroundPieces of GroundPiece m) to sample sloped ground per piece.
        public const double GroundPiece = 10;
        public const int GroundPieces = 5;
        // Track within 1 m of terrain is ballast; higher track is carried (e.g., bridges) and not ground.
        public const double BallastDepth = 1;
        // Ignore colliders of inventory objects on the terrain layer (e.g., coal heaps), which would raise the frame floor to the object's top.
        public enum SurfaceHit { None, Terrain, Ballast }
        public static SurfaceHit HitKind(bool terrainLayer, bool inventoryObject) => inventoryObject ? SurfaceHit.None : terrainLayer ? SurfaceHit.Terrain : SurfaceHit.Ballast;
        // Bridges carry track above terrain (> BallastDepth), so carried track and terrain-less track do not cut frames.
        public static double? Surface(double? terrain, IEnumerable<double> track) {
            if (!terrain.HasValue || !Finite(terrain.Value)) return null;
            var surface = terrain.Value;
            if (track != null) foreach (var height in track)
                if (Finite(height) && height > surface && height - terrain.Value <= BallastDepth) surface = height;
            return surface;
        }

        // Outlines follow serialized visibility, ignoring runtime distance culling; static-batched renderers lose their mesh when culled, so transform last-shown local bounds to current world space.
        public static IReadOnlyList<WorldPoint> RendererBox(bool shows, IReadOnlyList<WorldPoint> visible, IReadOnlyList<WorldPoint> own, IReadOnlyList<WorldPoint> kept, Func<WorldPoint, WorldPoint> toWorld) {
            if (shows) return visible;
            if (own != null) return own;
            if (kept == null || toWorld == null) return null;
            return kept.Select(toWorld).ToArray();
        }
        // chain runs from the renderer's object up to the scene root.
        public static bool Outlines(bool rendererEnabled, bool heldByCuller, IEnumerable<MarkingLink> chain) =>
            (rendererEnabled || heldByCuller) && (chain == null || chain.All(link => link.ActiveSelf || link.OffThroughCuller));
        // Effects (particles, VFX, lines, trails, billboards, volumetric light beams) extend past the object and are excluded.
        public static ObjectMarkingBoxKind KindOf(string rendererType, IReadOnlyList<string> componentTypes, bool shadowsOnly, int lodLevel) {
            var type = rendererType ?? "";
            if (Array.IndexOf(EffectRenderers, type) >= 0) return ObjectMarkingBoxKind.Effect;
            if (componentTypes != null)
                foreach (var component in componentTypes)
                    if (component != null && component.StartsWith("VLB.BeamGeometry", StringComparison.Ordinal)) return ObjectMarkingBoxKind.Effect;
            if (shadowsOnly) return ObjectMarkingBoxKind.ShadowsOnly;
            return lodLevel > 0 ? ObjectMarkingBoxKind.LowerLod : ObjectMarkingBoxKind.Mesh;
        }
        static readonly string[] EffectRenderers = {
            "UnityEngine.ParticleSystemRenderer", "UnityEngine.VFX.VFXRenderer", "UnityEngine.LineRenderer", "UnityEngine.TrailRenderer", "UnityEngine.BillboardRenderer"
        };

        public static ObjectMarkingFrame Frame(WorldPoint anchor, WorldPoint camera, IReadOnlyList<ObjectMarkingBox> boxes,
            Func<WorldPoint, ClipPoint> project, ScreenRect view, List<string> decisions) =>
            Frame(anchor, camera, boxes, project, view, decisions, FrameDistance, null);
        // Groups pass infinite frameDistance when within group distance; whole=true includes all boxes (e.g., root with child lamps).
        public static ObjectMarkingFrame Frame(WorldPoint anchor, WorldPoint camera, IReadOnlyList<ObjectMarkingBox> boxes,
            Func<WorldPoint, ClipPoint> project, ScreenRect view, List<string> decisions, double frameDistance, WorldBasis? orientation = null, bool whole = false) {
            if (boxes == null) throw new ArgumentNullException(nameof(boxes));
            if (project == null) throw new ArgumentNullException(nameof(project));
            return Frame(PieceOf(anchor, boxes, orientation, whole), camera, project, view, decisions, frameDistance);
        }
        const string LargerReason = "its box is much larger than the box at the marker", ApartReason = "its box is too far from the boxes at the marker";
        // Computes the camera-independent framed piece around the anchor box.
        public static ObjectMarkingPiece PieceOf(WorldPoint anchor, IReadOnlyList<ObjectMarkingBox> boxes, WorldBasis? orientation = null, bool whole = false) {
            if (boxes == null) throw new ArgumentNullException(nameof(boxes));
            var kindNotes = new List<KeyValuePair<ObjectMarkingBox, string>>();
            var open = new List<ObjectMarkingBox>();
            foreach (var box in boxes) {
                var reason = box.Kind == ObjectMarkingBoxKind.Effect ? "it is an effect"
                    : box.Kind == ObjectMarkingBoxKind.ShadowsOnly ? "it draws only shadows"
                    : box.Kind == ObjectMarkingBoxKind.LowerLod ? "it is a lower level of detail"
                    : !Valid(box.Center) || !Valid(box.Extents) || box.Extents.X < 0 || box.Extents.Y < 0 || box.Extents.Z < 0 ? "its box has invalid coordinates or size"
                    : null;
                if (reason == null) open.Add(box); else kindNotes.Add(new KeyValuePair<ObjectMarkingBox, string>(box, reason));
            }
            var counted = open.ToArray();
            if (open.Count == 0 || !Valid(anchor)) return new ObjectMarkingPiece(kindNotes, counted);
            // Seed box under anchor, else nearest surface, nearest center, smallest size.
            var seed = open[0];
            foreach (var box in open) {
                double d = Distance(box, anchor), best = Distance(seed, anchor);
                if (d < best || (d == best && (Square(box.Center, anchor) < Square(seed.Center, anchor) ||
                    (Square(box.Center, anchor) == Square(seed.Center, anchor) && Size(box) < Size(seed))))) seed = box;
            }
            double limit = whole ? Double.PositiveInfinity : Math.Max(Size(seed) * ExtentFactor, Size(seed) + ExtentMargin);
            double join = whole ? Double.PositiveInfinity : Math.Max(MinimumJoin, Size(seed) * JoinFraction);
            var piece = new List<ObjectMarkingBox> { seed };
            var pieceNotes = new List<KeyValuePair<ObjectMarkingBox, string>>();
            open.Remove(seed);
            for (int i = open.Count - 1; i >= 0; i--)
                if (Size(open[i]) > limit) { pieceNotes.Add(new KeyValuePair<ObjectMarkingBox, string>(open[i], LargerReason)); open.RemoveAt(i); }
            double minX = seed.Center.X - seed.Extents.X, maxX = seed.Center.X + seed.Extents.X, minY = seed.Center.Y - seed.Extents.Y,
                maxY = seed.Center.Y + seed.Extents.Y, minZ = seed.Center.Z - seed.Extents.Z, maxZ = seed.Center.Z + seed.Extents.Z;
            for (bool joined = true; joined;) {
                joined = false;
                for (int i = open.Count - 1; i >= 0; i--) {
                    var p = open[i];
                    double gap = Math.Max(Gap(minX, maxX, p.Center.X, p.Extents.X), Math.Max(Gap(minY, maxY, p.Center.Y, p.Extents.Y), Gap(minZ, maxZ, p.Center.Z, p.Extents.Z)));
                    if (gap > join) continue;
                    minX = Math.Min(minX, p.Center.X - p.Extents.X); maxX = Math.Max(maxX, p.Center.X + p.Extents.X);
                    minY = Math.Min(minY, p.Center.Y - p.Extents.Y); maxY = Math.Max(maxY, p.Center.Y + p.Extents.Y);
                    minZ = Math.Min(minZ, p.Center.Z - p.Extents.Z); maxZ = Math.Max(maxZ, p.Center.Z + p.Extents.Z);
                    piece.Add(p); open.RemoveAt(i); joined = true;
                }
            }
            foreach (var box in open) pieceNotes.Add(new KeyValuePair<ObjectMarkingBox, string>(box, ApartReason));
            var bounds = new WorldBox(new WorldPoint(minX, minY, minZ), new WorldPoint(maxX, maxY, maxZ));
            // Whole objects with >SpreadGap between clusters get no single frame so clicks don't hit empty terrain between them.
            var spread = whole && piece.Count > 1 && Spread(piece.Select(CornersOf));
            return new ObjectMarkingPiece(kindNotes, counted, pieceNotes, piece, bounds, spread, orientation ?? BasisOf(seed), Reach(piece));
        }
        // Conservative world AABB enclosing rotated/oriented bounds (radius * ReachSlack) for fast frustum rejection.
        static WorldBox? Reach(List<ObjectMarkingBox> piece) {
            double[] min = { Double.PositiveInfinity, Double.PositiveInfinity, Double.PositiveInfinity }, max = { Double.NegativeInfinity, Double.NegativeInfinity, Double.NegativeInfinity };
            void Add(IReadOnlyList<WorldPoint> corners) {
                foreach (var c in corners) {
                    if (!Valid(c)) continue;
                    min[0] = Math.Min(min[0], c.X); min[1] = Math.Min(min[1], c.Y); min[2] = Math.Min(min[2], c.Z);
                    max[0] = Math.Max(max[0], c.X); max[1] = Math.Max(max[1], c.Y); max[2] = Math.Max(max[2], c.Z);
                }
            }
            foreach (var box in piece) {
                Add(BoxCorners(box));
                if (box.Oriented != null) Add(box.Oriented);
            }
            if (!(min[0] <= max[0]) || !(min[1] <= max[1]) || !(min[2] <= max[2])) return null;
            if (piece.Count > 1) {
                double cx = (min[0] + max[0]) / 2, cy = (min[1] + max[1]) / 2, cz = (min[2] + max[2]) / 2;
                double hx = (max[0] - min[0]) / 2, hy = (max[1] - min[1]) / 2, hz = (max[2] - min[2]) / 2;
                var half = Math.Sqrt(hx * hx + hy * hy + hz * hz) * ReachSlack + 1;
                return new WorldBox(new WorldPoint(cx - half, cy - half, cz - half), new WorldPoint(cx + half, cy + half, cz + half));
            }
            return new WorldBox(new WorldPoint(min[0] - .01, min[1] - .01, min[2] - .01), new WorldPoint(max[0] + .01, max[1] + .01, max[2] + .01));
        }
        // > sqrt(3) so the AABB bounds any rotated box inside the circumsphere.
        const double ReachSlack = 1.75;
        static bool OutsideView(WorldBox box, Func<WorldPoint, ClipPoint> project) =>
            WorldRibbonGeometry.OutsideBox(box.Min.X, box.Min.Y, box.Min.Z, box.Max.X, box.Max.Y, box.Max.Z, project);
        static bool OutsideCorners(IReadOnlyList<WorldPoint> corners, Func<WorldPoint, ClipPoint> project) {
            if (corners == null || corners.Count == 0) return false;
            double minX = Double.PositiveInfinity, minY = Double.PositiveInfinity, minZ = Double.PositiveInfinity;
            double maxX = Double.NegativeInfinity, maxY = Double.NegativeInfinity, maxZ = Double.NegativeInfinity;
            for (var i = 0; i < corners.Count; i++) {
                var c = corners[i];
                if (!Valid(c)) return false;
                if (c.X < minX) minX = c.X; if (c.X > maxX) maxX = c.X;
                if (c.Y < minY) minY = c.Y; if (c.Y > maxY) maxY = c.Y;
                if (c.Z < minZ) minZ = c.Z; if (c.Z > maxZ) maxZ = c.Z;
            }
            return minX <= maxX && WorldRibbonGeometry.OutsideBox(minX, minY, minZ, maxX, maxY, maxZ, project);
        }
        // Skips ground rays and projection when outside view unless diagnostic decisions are requested.
        public static ObjectMarkingFrame Frame(ObjectMarkingPiece kept, WorldPoint camera, Func<WorldPoint, ClipPoint> project, ScreenRect view, List<string> decisions,
            double frameDistance = FrameDistance) {
            if (kept == null) throw new ArgumentNullException(nameof(kept));
            if (project == null) throw new ArgumentNullException(nameof(project));
            if (decisions != null) foreach (var note in kept.KindNotes) decisions.Add(note.Key.Name + ": Not used for the frame because " + note.Value + ".");
            if (kept.Boxes == null || !Valid(camera)) {
                foreach (var box in kept.Counted) decisions?.Add(box.Name + ": Not used for the frame because the object or camera position is invalid.");
                return new ObjectMarkingFrame(null, Double.NaN);
            }
            if (decisions != null) foreach (var note in kept.PieceNotes) decisions.Add(note.Key.Name + ": Not used for the frame because " + note.Value + ".");
            var piece = kept.Boxes;
            var bounds = kept.Bounds.Value;
            double dx = Gap(bounds.Min.X, bounds.Max.X, camera.X, 0), dy = Gap(bounds.Min.Y, bounds.Max.Y, camera.Y, 0), dz = Gap(bounds.Min.Z, bounds.Max.Z, camera.Z, 0);
            var distance = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            if (kept.Spread) {
                foreach (var box in piece) decisions?.Add(box.Name + ": Not used for the frame because the object's boxes form separate sets with gaps over " + ShownNumber.Text(SpreadGap) + " m between them.");
                return new ObjectMarkingFrame(null, distance, null, bounds);
            }
            if (!(distance <= frameDistance)) {
                foreach (var box in piece) decisions?.Add(box.Name + ": Used for the marker, but too far away for a frame at " + ShownNumber.Text(distance) + " m.");
                // Skip ground reads beyond frameDistance; unframed marker uses the uncut box center.
                return new ObjectMarkingFrame(null, distance, null, bounds, piece, kept.Uncut());
            }
            // Clip to view only at projection so near-plane boxes still outline without spreading across the screen.
            if (decisions == null && kept.Reach.HasValue && OutsideView(kept.Reach.Value, project)) return new ObjectMarkingFrame(null, distance, null, bounds, piece);
            // Ground burial is decided per-object: objects wholly below a surface from above (e.g., in tunnels) stay uncut; otherwise buried boxes are dropped.
            var cut = new List<KeyValuePair<ObjectMarkingBox, List<Piece>>>();
            var stands = false;
            foreach (var box in piece) {
                var pieces = Pieces(CornersOf(box), box.Ground);
                if (pieces.Any(q => q.Above)) stands = true;
                cut.Add(new KeyValuePair<ObjectMarkingBox, List<Piece>>(box, pieces));
            }
            var standing = new List<KeyValuePair<ObjectMarkingBox, List<Piece>>>();
            foreach (var entry in cut) {
                if (stands && !entry.Value.Any(q => q.Above)) decisions?.Add(entry.Key.Name + ": Selected as part of the object, but below the surface and not used for the frame.");
                else standing.Add(entry);
            }
            List<ScreenPoint> points = null;
            IReadOnlyList<WorldPoint> enclosing = null;
            WorldPoint? marker = null;
            if (standing.Count == 1) {
                // Prefer oriented bounds for a single box; fall back to world-aligned bounds if invalid or clipped out.
                var sourceBox = standing[0].Key;
                enclosing = CornersOf(sourceBox);
                var box = stands ? Standing(standing[0].Value) : Whole(standing[0].Value);
                points = Project(box, false, project, view, out var finite);
                marker = CenterOf(box);
                // Fall back to world-aligned box if the oriented box fails projection or clips out.
                if (points == null && sourceBox.Oriented != null && sourceBox.Oriented.Count == 8) {
                    var aligned = Pieces(BoxCorners(sourceBox), sourceBox.Ground);
                    box = stands ? Standing(aligned) : Whole(aligned);
                    points = Project(box, false, project, view, out finite);
                    marker = CenterOf(box);
                }
                decisions?.Add(FrameDecision(sourceBox.Name, points != null, finite));
            } else if (standing.Count > 1) {
                var box = BoxAlongPieces(standing.Select(entry => CornersOf(entry.Key)), kept.Axes);
                enclosing = box;
                var ground = standing.Select(entry => entry.Key.Ground).FirstOrDefault(g => g != null);
                var drawn = Drawn(box, ground, stands);
                points = Project(drawn, false, project, view, out var finite);
                marker = CenterOf(drawn);
                foreach (var entry in standing) decisions?.Add(FrameDecision(entry.Key.Name, points != null, finite));
            }
            if (points == null || points.Count == 0) return new ObjectMarkingFrame(null, distance, null, bounds, piece, null, enclosing, standing.Count);
            return new ObjectMarkingFrame(MarginRect(points), distance, Grown(points, Margin), bounds, piece, marker, enclosing, standing.Count);
        }
        static string FrameDecision(string name, bool hasPoints, bool finite) =>
            name + (hasPoints ? ": used" : finite ? ": outside view" : ": invalid screen position");
        static List<Piece> Drawn(IReadOnlyList<WorldPoint> box, Func<double, double, double?> ground, bool stands) {
            var pieces = Pieces(box, ground);
            return stands && pieces.Any(q => q.Above && !q.Whole) ? Standing(pieces) : Whole(pieces);
        }
        static ScreenRect MarginRect(List<ScreenPoint> points) =>
            Rect(points.Min(q => q.X) - Margin, points.Min(q => q.Y) - Margin, points.Max(q => q.X) + Margin, points.Max(q => q.Y) + Margin);
        internal static WorldPoint? CenterOfBox(IReadOnlyList<WorldPoint> corners) => CenterOf(corners);
        static WorldPoint? CenterOf(List<Piece> box) => CenterOf(box?.FirstOrDefault()?.Corners);
        static WorldPoint? CenterOf(IReadOnlyList<WorldPoint> corners) {
            if (corners == null || corners.Count == 0) return null;
            var center = new WorldPoint(corners.Average(c => c.X), corners.Average(c => c.Y), corners.Average(c => c.Z));
            return Valid(center) ? center : (WorldPoint?)null;
        }
        internal static IReadOnlyList<WorldPoint> CornersOf(ObjectMarkingBox box) =>
            box.Oriented != null && box.Oriented.Count == 8 && box.Oriented.All(Valid) ? box.Oriented : BoxCorners(box);
        static WorldBasis BasisOf(ObjectMarkingBox box) {
            if (box.Oriented == null || box.Oriented.Count != 8 || !box.Oriented.All(Valid)) return WorldBasis.World;
            WorldPoint x = EdgeOf(box.Oriented, 1), y = EdgeOf(box.Oriented, 2), z = EdgeOf(box.Oriented, 4);
            return Length(x) > 0 && Length(y) > 0 && Length(z) > 0 ? new WorldBasis(x, y, z) : WorldBasis.World;
        }
        static double Length(WorldPoint v) => Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);
        // Corner index bits 0/1/2 map to basis X/Y/Z (order expected by Pieces and Project).
        public static WorldPoint[] Enclose(IEnumerable<WorldPoint> points, WorldBasis basis) {
            var axes = Unit(basis);
            var min = new[] { Double.PositiveInfinity, Double.PositiveInfinity, Double.PositiveInfinity };
            var max = new[] { Double.NegativeInfinity, Double.NegativeInfinity, Double.NegativeInfinity };
            foreach (var p in points) if (Valid(p)) Extend(axes, p, min, max);
            return min[0] > max[0] ? null : Corners(axes, min, max);
        }
        // WorldBasis.World fallback when any basis vector is zero or non-finite.
        internal static WorldPoint[] Unit(WorldBasis basis) {
            var axes = new[] { basis.X, basis.Y, basis.Z };
            if (axes.Any(a => !Valid(a) || !(Length(a) > 0))) axes = new[] { WorldBasis.World.X, WorldBasis.World.Y, WorldBasis.World.Z };
            return axes.Select(a => { var l = Length(a); return new WorldPoint(a.X / l, a.Y / l, a.Z / l); }).ToArray();
        }
        internal static void Extend(WorldPoint[] axes, WorldPoint p, double[] min, double[] max) {
            for (int i = 0; i < 3; i++) {
                var along = p.X * axes[i].X + p.Y * axes[i].Y + p.Z * axes[i].Z;
                min[i] = Math.Min(min[i], along); max[i] = Math.Max(max[i], along);
            }
        }
        internal static WorldPoint[] Corners(WorldPoint[] axes, double[] min, double[] max) => Corners(default, axes, min, max);
        static WorldPoint[] Corners(WorldPoint origin, WorldPoint[] axes, double[] min, double[] max) {
            var corners = new WorldPoint[8];
            for (int c = 0; c < 8; c++) {
                double a = (c & 1) == 0 ? min[0] : max[0], b = (c & 2) == 0 ? min[1] : max[1], d = (c & 4) == 0 ? min[2] : max[2];
                corners[c] = new WorldPoint(origin.X + axes[0].X * a + axes[1].X * b + axes[2].X * d,
                    origin.Y + axes[0].Y * a + axes[1].Y * b + axes[2].Y * d, origin.Z + axes[0].Z * a + axes[1].Z * b + axes[2].Z * d);
            }
            return corners;
        }
        // Keeps object axes for tilted objects (Stands == false); upright objects rotate to minimize ground area.
        public static WorldPoint[] BoxAlong(IEnumerable<WorldPoint> points, WorldBasis axes) {
            var builder = new BoxAlongBuilder(axes);
            if (points != null) builder.Add(points);
            return builder.Box;
        }
        // Reject rotated box for scattered parts (e.g., clocks/signs on an unmeshed building) unless <= ScatterShare or footprint >= CoherentShare.
        public static WorldPoint[] BoxAlongPieces(IEnumerable<IReadOnlyList<WorldPoint>> pieces, WorldBasis axes) {
            var list = pieces?.Where(p => p != null).ToList() ?? new List<IReadOnlyList<WorldPoint>>();
            var builder = new BoxAlongBuilder(axes);
            foreach (var piece in list) builder.Add(piece);
            WorldPoint[] alongBox = builder.Box, axisBox = builder.AxisBox;
            if (alongBox == null || axisBox == null || Same(alongBox, axisBox)) return axisBox;
            if (Measure(alongBox) <= ScatterShare * Measure(axisBox)) return alongBox;
            var ground = Footprint(alongBox);
            var covered = list.Sum(piece => piece.Count == 8 ? Footprint(piece) : 0);
            return ground > 0 && covered >= CoherentShare * ground ? alongBox : axisBox;
        }
        // Connected-components check across >100 m (SpreadGap) gaps; disjoint clusters (e.g., scattered signs) get no single frame.
        public static bool Spread(IEnumerable<IReadOnlyList<WorldPoint>> pieces) {
            var boxes = new List<double[]>();
            foreach (var piece in pieces ?? Enumerable.Empty<IReadOnlyList<WorldPoint>>()) {
                var valid = piece?.Where(Valid).ToList();
                if (valid == null || valid.Count == 0) continue;
                boxes.Add(new[] { valid.Min(p => p.X), valid.Max(p => p.X), valid.Min(p => p.Y), valid.Max(p => p.Y), valid.Min(p => p.Z), valid.Max(p => p.Z) });
            }
            if (boxes.Count < 2) return false;
            var joined = new bool[boxes.Count]; joined[0] = true;
            var reach = new Queue<int>(); reach.Enqueue(0);
            var count = 1;
            while (reach.Count != 0) {
                var a = boxes[reach.Dequeue()];
                for (int k = 0; k < boxes.Count; k++) {
                    if (joined[k]) continue;
                    var b = boxes[k];
                    double gx = Math.Max(0, Math.Max(a[0] - b[1], b[0] - a[1])), gy = Math.Max(0, Math.Max(a[2] - b[3], b[2] - a[3])), gz = Math.Max(0, Math.Max(a[4] - b[5], b[4] - a[5]));
                    if (Math.Sqrt(gx * gx + gy * gy + gz * gz) > SpreadGap) continue;
                    joined[k] = true; count++; reach.Enqueue(k);
                }
            }
            return count < boxes.Count;
        }
        public const double SpreadGap = 100;
        public const double ScatterShare = .8, CoherentShare = .25;
        static double Footprint(IReadOnlyList<WorldPoint> box) {
            var outline = WorldRibbonGeometry.Hull(box.Where(Valid).Select(p => new ScreenPoint(p.X, p.Z)).ToList());
            double sum = 0;
            for (int i = 0; i < outline.Count; i++) { var a = outline[i]; var b = outline[(i + 1) % outline.Count]; sum += a.X * b.Y - b.X * a.Y; }
            return Math.Abs(sum) / 2;
        }
        static bool Same(IReadOnlyList<WorldPoint> a, IReadOnlyList<WorldPoint> b) {
            for (int i = 0; i < 8; i++) if (a[i].X != b[i].X || a[i].Y != b[i].Y || a[i].Z != b[i].Z) return false;
            return true;
        }
        public static bool Stands(WorldBasis axes) {
            var up = Unit(axes)[1];
            return up.Y >= Math.Cos(StandsAngle * Math.PI / 180);
        }
        public const double StandsAngle = 1;
        public static string Yaw(WorldPoint first, WorldPoint second) {
            var d = Math.Abs(first.X) + Math.Abs(first.Z) > 1e-6 * (Length(first) + 1e-12) ? first : second;
            var yaw = Math.Atan2(-d.Z, d.X) * 180 / Math.PI;
            yaw = ((yaw % 180) + 180) % 180;
            return ShownNumber.Text(yaw) + " degrees";
        }
        public static string Yaw(IReadOnlyList<WorldPoint> box) => box == null || box.Count != 8 ? "none" : Yaw(EdgeOf(box, 1), EdgeOf(box, 4));
        internal static WorldPoint EdgeOf(IReadOnlyList<WorldPoint> box, int bit) => new WorldPoint(box[bit].X - box[0].X, box[bit].Y - box[0].Y, box[bit].Z - box[0].Z);
        // 0.95 lets a 1.4-deg off-axis pad rotate while keeping 1-deg or ~round tanks axis-aligned; 0.1 m slack handles thin boxes.
        public const double FitShare = .95, FitSlack = .1;
        internal static double Measure(IReadOnlyList<WorldPoint> box) =>
            (Length(EdgeOf(box, 1)) + FitSlack) * (Length(EdgeOf(box, 2)) + FitSlack) * (Length(EdgeOf(box, 4)) + FitSlack);
        internal static double DistanceTo(IReadOnlyList<WorldPoint> box, WorldPoint p) {
            double rx = p.X - box[0].X, ry = p.Y - box[0].Y, rz = p.Z - box[0].Z;
            foreach (var bit in new[] { 1, 2, 4 }) {
                var edge = EdgeOf(box, bit); var length = Length(edge);
                if (!(length > 0)) continue;
                double ux = edge.X / length, uy = edge.Y / length, uz = edge.Z / length;
                var along = Math.Max(0, Math.Min(length, rx * ux + ry * uy + rz * uz));
                rx -= ux * along; ry -= uy * along; rz -= uz * along;
            }
            return Math.Sqrt(rx * rx + ry * ry + rz * rz);
        }
        public static GroupMarking GroupFrame(WorldPoint camera, IReadOnlyList<WorldPoint> anchors, IReadOnlyList<ObjectMarkingFrame> frames,
            WorldBasis? orientation, Func<double, double, double?> ground, Func<WorldPoint, ClipPoint> project, ScreenRect view, IReadOnlyList<bool> listed = null) {
            if (anchors == null) throw new ArgumentNullException(nameof(anchors));
            if (project == null) throw new ArgumentNullException(nameof(project));
            return GroupFrame(GroupPieceOf(anchors, frames, orientation, listed), camera, ground, project, view);
        }
        public static ObjectMarkingGroupPiece GroupPieceOf(IReadOnlyList<WorldPoint> anchors, IReadOnlyList<ObjectMarkingFrame> frames, WorldBasis? orientation, IReadOnlyList<bool> listed = null) {
            if (anchors == null) throw new ArgumentNullException(nameof(anchors));
            var counted = Listed(anchors, listed); var countedFrames = frames == null ? null : Listed(frames, listed);
            // Use object anchor only when it has no boxes so an offset group pivot does not stretch the frame.
            var held = new List<IReadOnlyList<WorldPoint>>();
            for (int k = 0; k < counted.Count; k++) {
                var boxes = countedFrames != null && k < countedFrames.Count && countedFrames[k] != null ? countedFrames[k].PieceBoxes().ToList() : null;
                if (boxes != null && boxes.Count != 0) held.AddRange(boxes);
                else if (Valid(counted[k])) held.Add(new[] { counted[k] });
            }
            return GroupPiece(held, orientation, Sources(anchors, frames), listed?.ToArray());
        }
        // Serialized bounds/positions are supplied in the group's own frame so the box rotates with it.
        public static ObjectMarkingGroupPiece MovingGroupPiece(IEnumerable<(WorldPoint Position, IReadOnlyList<WorldPoint> Bounds, bool Moves)> parts) {
            var held = parts.Where(part => part.Moves).Select(part => part.Bounds?.Count > 0 ? part.Bounds : new[] { part.Position }).ToArray();
            return GroupPiece(held.Length == 0 ? new[] { new[] { default(WorldPoint) } } : held, null, null, null);
        }
        static ObjectMarkingGroupPiece GroupPiece(IReadOnlyList<IReadOnlyList<WorldPoint>> held, WorldBasis? orientation, object[] sources, bool[] listed) {
            var box = BoxAlongPieces(held, orientation ?? WorldBasis.World);
            var center = box == null ? default : CenterOf(box) ?? default;
            var spread = sources != null && box != null && held.Count > 1 && Spread(held);
            return new ObjectMarkingGroupPiece(box, center, spread, sources, orientation, listed);
        }
        // A grade crossing's frame: one upright box that holds every part the outliner lists for the crossing.
        // along is the direction of a crossing pad, which lies along its track, so the box lies along the crossing
        // whatever way its controller or its holder is turned. Without a pad the box fits the parts.
        public static ObjectMarkingGroupPiece CrossingPiece(IEnumerable<IReadOnlyList<WorldPoint>> parts, WorldPoint? along) {
            var held = parts?.Where(part => part != null && part.Any(Valid)).ToList() ?? new List<IReadOnlyList<WorldPoint>>();
            WorldPoint[] box = null;
            if (along.HasValue && Valid(along.Value)) {
                double x = along.Value.X, z = along.Value.Z, length = Math.Sqrt(x * x + z * z);
                if (length > 1e-6)
                    box = Enclose(held.SelectMany(part => part), new WorldBasis(new WorldPoint(x / length, 0, z / length), new WorldPoint(0, 1, 0), new WorldPoint(-z / length, 0, x / length)));
            }
            if (box == null) box = BoxAlongPieces(held, WorldBasis.World);
            var center = box == null ? default : CenterOf(box) ?? default;
            return new ObjectMarkingGroupPiece(box, center, held.Count > 1 && Spread(held), null, null, null);
        }
        internal static object[] Sources(IReadOnlyList<WorldPoint> anchors, IReadOnlyList<ObjectMarkingFrame> frames) {
            var sources = new object[anchors.Count];
            for (var k = 0; k < anchors.Count; k++) {
                var lent = frames != null && k < frames.Count ? frames[k]?.Lent : null;
                sources[k] = lent != null && lent.Count != 0 ? (object)lent : anchors[k];
            }
            return sources;
        }
        public static GroupMarking GroupFrame(ObjectMarkingGroupPiece kept, WorldPoint camera, Func<double, double, double?> ground, Func<WorldPoint, ClipPoint> project, ScreenRect view, bool showDetails = false) {
            if (kept == null) throw new ArgumentNullException(nameof(kept));
            if (project == null) throw new ArgumentNullException(nameof(project));
            var box = kept.Box;
            if (box == null || !Valid(camera)) return new GroupMarking(Double.NaN, default, null, null);
            // Distance uses the uncut box so the mode switch and marker position agree.
            var distance = DistanceTo(box, camera);
            var center = kept.Center;
            if (kept.Spread) return new GroupMarking(distance, center, null, null, null, true);
            var shows = Complexes.Shows(distance);
            if (!showDetails && shows == GroupShows.Objects) return new GroupMarking(distance, center, null, null);
            // Beyond FrameDistance, groups show only their marker at the uncut box center.
            if (!showDetails && shows != GroupShows.MarkerAndFrame) return new GroupMarking(distance, center, null, null, center);
            if (OutsideCorners(box, project)) return new GroupMarking(distance, center, null, null, center);
            var drawn = Drawn(box, ground, stands: true);
            var marker = kept.HasFixedMiddle ? center : CenterOf(drawn);
            var points = Project(drawn, false, project, view, out _);
            if (points == null || points.Count == 0) return new GroupMarking(distance, center, null, null, marker);
            return new GroupMarking(distance, center, MarginRect(points), Grown(points, Margin), marker);
        }
        // Exclude invisible detection spans (listed == false) from group bounds and box.
        static IReadOnlyList<T> Listed<T>(IReadOnlyList<T> objects, IReadOnlyList<bool> listed) =>
            listed == null ? objects : objects.Where((item, k) => k < listed.Count && listed[k]).ToArray();
        // Convex hull after expanding each projected point by margin on all sides.
        static IReadOnlyList<ScreenPoint> Grown(IEnumerable<ScreenPoint> points, double margin) {
            var grown = new List<ScreenPoint>();
            foreach (var q in points) {
                grown.Add(new ScreenPoint(q.X - margin, q.Y - margin)); grown.Add(new ScreenPoint(q.X + margin, q.Y - margin));
                grown.Add(new ScreenPoint(q.X + margin, q.Y + margin)); grown.Add(new ScreenPoint(q.X - margin, q.Y + margin));
            }
            return WorldRibbonGeometry.Hull(grown);
        }
        // Enforce minimum visible size so tiny or distant objects aren't hidden behind their own marker.
        public static IReadOnlyList<ScreenPoint> VisibleOutline(IReadOnlyList<ScreenPoint> outline) {
            if (outline == null || outline.Count == 0) return outline;
            double left = outline.Min(q => q.X), right = outline.Max(q => q.X), top = outline.Min(q => q.Y), bottom = outline.Max(q => q.Y);
            var least = MarkerSize + 2 * MarkerMargin;
            if (right - left >= least && bottom - top >= least && outline.Count >= 3) return outline;
            double x = (left + right) / 2, y = (top + bottom) / 2, half = least / 2;
            var all = new List<ScreenPoint>(outline) { new ScreenPoint(x - half, y - half), new ScreenPoint(x + half, y - half), new ScreenPoint(x + half, y + half), new ScreenPoint(x - half, y + half) };
            return WorldRibbonGeometry.Hull(all);
        }
        public const string ControllerFamily = "Grade crossing controller";
        // Whole-framed roots (scene-object groups, crossing controllers, controllerless crossings) aggregate descendant renderers.
        public static bool FramesWhole(string family) => FamilyDescriptors.ByName(family)?.FramesWhole == true;
        // Crossing controllers and crossing objects exclude TrackMarker (whistle signs) and TrackSpan (invisible spans) from whole framing.
        public static bool WholeCounts(string family, IEnumerable<string> families) {
            var id = SceneFamilies.Parse(family);
            return (id != FamilyId.CrossingController && id != FamilyId.CrossingObject) || families == null
                || !families.Any(f => { var member = SceneFamilies.Parse(f); return member == FamilyId.TrackMarker || member == FamilyId.TrackSpan; });
        }
        // Project world anchor directly when in front of camera so large clipped frames don't drag the marker.
        public static ScreenPoint MarkerScreen(bool inFront, double x, double y, ScreenRect rect) =>
            inFront ? new ScreenPoint(x, y) : new ScreenPoint(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
        // Boxless objects still show a padded marker frame within FrameDistance.
        public static bool FramesMarker(double distance) => distance <= FrameDistance;
        public static IReadOnlyList<ScreenPoint> MarkerOutline(double x, double y) {
            var half = MarkerSize / 2 + MarkerMargin;
            return new[] { new ScreenPoint(x - half, y - half), new ScreenPoint(x + half, y - half), new ScreenPoint(x + half, y + half), new ScreenPoint(x - half, y + half) };
        }
        // Convex winding test against screen-space outline.
        public static bool Contains(IReadOnlyList<ScreenPoint> outline, double x, double y) {
            if (outline == null || outline.Count < 3) return false;
            var sign = 0;
            for (int i = 0; i < outline.Count; i++) {
                ScreenPoint a = outline[i], b = outline[(i + 1) % outline.Count];
                var cross = (b.X - a.X) * (y - a.Y) - (b.Y - a.Y) * (x - a.X);
                if (cross == 0) continue;
                var side = cross > 0 ? 1 : -1;
                if (sign == 0) sign = side; else if (side != sign) return false;
            }
            return true;
        }
        // Generates inward-facing edge strips of given pixel weight around the outline.
        public static IReadOnlyList<ScreenTriangle> OutlineStroke(IReadOnlyList<ScreenPoint> outline, double weight) {
            var triangles = new List<ScreenTriangle>();
            if (outline == null || outline.Count < 3) return triangles;
            double cx = outline.Average(q => q.X), cy = outline.Average(q => q.Y);
            for (int i = 0; i < outline.Count; i++) {
                ScreenPoint a = outline[i], b = outline[(i + 1) % outline.Count];
                double ex = b.X - a.X, ey = b.Y - a.Y, length = Math.Sqrt(ex * ex + ey * ey);
                if (!(length > 0)) continue;
                double nx = -ey / length, ny = ex / length;
                if (nx * (cx - a.X) + ny * (cy - a.Y) < 0) { nx = -nx; ny = -ny; }
                ScreenPoint c = new ScreenPoint(b.X + nx * weight, b.Y + ny * weight), d = new ScreenPoint(a.X + nx * weight, a.Y + ny * weight);
                triangles.Add(new ScreenTriangle(a, b, c)); triangles.Add(new ScreenTriangle(a, c, d));
            }
            return triangles;
        }

        sealed class Piece { internal WorldPoint[] Corners; internal double? Height; internal bool Above; internal bool Whole; internal double[] Range; }
        // First entry is the undivided box for unburied whole-object framing; remaining entries subdivide along local axes.
        static List<Piece> Pieces(IReadOnlyList<WorldPoint> corners, Func<double, double, double?> ground) {
            var pieces = new List<Piece> { new Piece { Corners = corners.ToArray(), Whole = true, Above = ground == null } };
            if (ground == null) return pieces;
            WorldPoint o = corners[0];
            var axes = new[] { EdgeOf(corners, 1), EdgeOf(corners, 2), EdgeOf(corners, 4) };
            var counts = axes.Select(a => Math.Max(1, Math.Min(GroundPieces, (int)Math.Ceiling(Math.Sqrt(a.X * a.X + a.Z * a.Z) / GroundPiece)))).ToArray();
            for (int i = 0; i < counts[0]; i++) for (int j = 0; j < counts[1]; j++) for (int k = 0; k < counts[2]; k++) {
                var piece = new WorldPoint[8];
                double cx = 0, cz = 0, top = Double.NegativeInfinity;
                for (int c = 0; c < 8; c++) {
                    double a = (i + (c & 1)) / (double)counts[0], b = (j + ((c >> 1) & 1)) / (double)counts[1], d = (k + ((c >> 2) & 1)) / (double)counts[2];
                    piece[c] = new WorldPoint(o.X + axes[0].X * a + axes[1].X * b + axes[2].X * d, o.Y + axes[0].Y * a + axes[1].Y * b + axes[2].Y * d, o.Z + axes[0].Z * a + axes[1].Z * b + axes[2].Z * d);
                    cx += piece[c].X / 8; cz += piece[c].Z / 8; top = Math.Max(top, piece[c].Y);
                }
                var height = ground(cx, cz);
                if (height.HasValue && !Finite(height.Value)) height = null;
                pieces.Add(new Piece { Corners = piece, Height = height, Above = !height.HasValue || top > height.Value,
                    Range = new[] { i / (double)counts[0], (i + 1) / (double)counts[0], j / (double)counts[1], (j + 1) / (double)counts[1], k / (double)counts[2], (k + 1) / (double)counts[2] } });
            }
            return pieces;
        }
        static List<Piece> Whole(List<Piece> pieces) => pieces.Where(q => q.Whole).ToList();
        // Project ground-above piece fractions back onto local axes; clamp upright lower bound to keep a sliver.
        static List<Piece> Standing(List<Piece> pieces) {
            var whole = pieces.First(q => q.Whole);
            var above = pieces.Where(q => !q.Whole && q.Above && q.Range != null).ToList();
            if (above.Count == 0) return new List<Piece> { whole };
            var corners = whole.Corners;
            WorldPoint o = corners[0];
            var axes = new[] { EdgeOf(corners, 1), EdgeOf(corners, 2), EdgeOf(corners, 4) };
            var lower = new double[3]; var upper = new double[3];
            for (int a = 0; a < 3; a++) { lower[a] = above.Min(q => q.Range[2 * a]); upper[a] = above.Max(q => q.Range[2 * a + 1]); }
            var heights = above.Where(q => q.Height.HasValue).Select(q => q.Height.Value).ToList();
            int upright = -1; double best = 0;
            for (int a = 0; a < 3; a++) {
                var length = Length(axes[a]);
                var share = length > 0 ? Math.Abs(axes[a].Y) / length : 0;
                if (share > best) { best = share; upright = a; }
            }
            if (heights.Count != 0 && upright >= 0 && best >= UprightAxis) {
                var ground = heights.Min();
                var rest = o.Y;
                for (int a = 0; a < 3; a++) if (a != upright) rest += axes[a].Y * (lower[a] + upper[a]) / 2;
                var at = (ground - rest) / axes[upright].Y;
                var span = upper[upright] - lower[upright];
                if (axes[upright].Y > 0) lower[upright] = Math.Max(lower[upright], Math.Min(at, upper[upright] - span * (1 - MaxRaise)));
                else upper[upright] = Math.Min(upper[upright], Math.Max(at, lower[upright] + span * (1 - MaxRaise)));
            }
            return new List<Piece> { new Piece { Corners = Corners(o, axes, lower, upper), Whole = true, Above = true } };
        }
        // 60 deg upright threshold; MaxRaise keeps a sliver when ground reaches the box top.
        const double UprightAxis = 0.866, MaxRaise = 0.98;
        static readonly int[][] Edges = {
            new[] { 0, 1 }, new[] { 2, 3 }, new[] { 4, 5 }, new[] { 6, 7 }, new[] { 0, 2 }, new[] { 1, 3 }, new[] { 4, 6 }, new[] { 5, 7 }, new[] { 0, 4 }, new[] { 1, 5 }, new[] { 2, 6 }, new[] { 3, 7 }
        };
        // Project corners directly when wholly inside frustum; clip faces against all 6 planes only when crossing a view boundary.
        static List<ScreenPoint> Project(List<Piece> pieces, bool cut, Func<WorldPoint, ClipPoint> project, ScreenRect view, out bool finite) {
            finite = true;
            var points = new List<ScreenPoint>();
            foreach (var piece in pieces) {
                if (piece.Whole && pieces.Count > 1) continue;
                var height = cut && !piece.Whole ? piece.Height : null;
                var solid = new List<WorldPoint>();
                if (!height.HasValue) solid.AddRange(piece.Corners);
                else {
                    foreach (var corner in piece.Corners) if (corner.Y >= height.Value) solid.Add(corner);
                    foreach (var edge in Edges) {
                        WorldPoint a = piece.Corners[edge[0]], b = piece.Corners[edge[1]];
                        double da = a.Y - height.Value, db = b.Y - height.Value;
                        if ((da >= 0) == (db >= 0)) continue;
                        var t = da / (da - db);
                        solid.Add(new WorldPoint(a.X + (b.X - a.X) * t, height.Value, a.Z + (b.Z - a.Z) * t));
                    }
                }
                if (solid.Count == 0) continue;
                var clips = new ClipPoint[solid.Count];
                var inside = true;
                for (int i = 0; i < solid.Count; i++) {
                    clips[i] = project(solid[i]);
                    if (!Valid(clips[i])) { finite = false; return null; }
                    var q = clips[i];
                    if (!(q.W > 0) || Math.Abs(q.X) > q.W || Math.Abs(q.Y) > q.W || Math.Abs(q.Z) > q.W) inside = false;
                }
                if (inside) {
                    foreach (var q in clips) if (!Add(points, q, view)) { finite = false; return null; }
                    continue;
                }
                foreach (var face in Faces) {
                    var world = new List<WorldPoint> { piece.Corners[face[0]], piece.Corners[face[1]], piece.Corners[face[2]], piece.Corners[face[3]] };
                    if (height.HasValue) world = AboveGround(world, height.Value);
                    if (world.Count == 0) continue;
                    var polygon = new List<ClipPoint>();
                    foreach (var corner in world) polygon.Add(project(corner));
                    for (int plane = 0; plane < 6 && polygon.Count != 0; plane++) polygon = WorldRibbonGeometry.ClipPolygon(polygon, plane);
                    foreach (var q in polygon) if (q.W > 0 && !Add(points, q, view)) { finite = false; return null; }
                }
            }
            return points.Count == 0 ? null : points;
        }
        static bool Add(List<ScreenPoint> points, ClipPoint p, ScreenRect view) {
            var screen = WorldRibbonGeometry.Screen(p, view);
            if (!Finite(screen.X) || !Finite(screen.Y)) return false;
            points.Add(screen);
            return true;
        }
        // Clips a box face polygon to y >= ground.
        static List<WorldPoint> AboveGround(List<WorldPoint> polygon, double ground) {
            var output = new List<WorldPoint>();
            var previous = polygon[polygon.Count - 1];
            foreach (var current in polygon) {
                double pd = previous.Y - ground, cd = current.Y - ground;
                if ((pd >= 0) != (cd >= 0)) {
                    var t = pd / (pd - cd);
                    output.Add(new WorldPoint(previous.X + (current.X - previous.X) * t, ground, previous.Z + (current.Z - previous.Z) * t));
                }
                if (cd >= 0) output.Add(current);
                previous = current;
            }
            return output;
        }
        static readonly int[][] Faces = {
            new[] { 0, 2, 6, 4 }, new[] { 1, 3, 7, 5 }, new[] { 0, 1, 5, 4 }, new[] { 2, 3, 7, 6 }, new[] { 0, 1, 3, 2 }, new[] { 4, 5, 7, 6 }
        };
        static WorldPoint[] BoxCorners(ObjectMarkingBox box) {
            var corners = new WorldPoint[8];
            for (int i = 0; i < 8; i++)
                corners[i] = new WorldPoint(box.Center.X + ((i & 1) == 0 ? -1 : 1) * box.Extents.X,
                    box.Center.Y + ((i & 2) == 0 ? -1 : 1) * box.Extents.Y, box.Center.Z + ((i & 4) == 0 ? -1 : 1) * box.Extents.Z);
            return corners;
        }
        static double Gap(double min, double max, double center, double extent) =>
            Math.Max(0, Math.Max(min - (center + extent), (center - extent) - max));
        static double Distance(ObjectMarkingBox box, WorldPoint p) {
            double dx = Math.Max(0, Math.Abs(p.X - box.Center.X) - box.Extents.X), dy = Math.Max(0, Math.Abs(p.Y - box.Center.Y) - box.Extents.Y),
                dz = Math.Max(0, Math.Abs(p.Z - box.Center.Z) - box.Extents.Z);
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }
        static double Square(WorldPoint a, WorldPoint b) => (a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y) + (a.Z - b.Z) * (a.Z - b.Z);
        static double Size(ObjectMarkingBox box) => 2 * Math.Max(box.Extents.X, Math.Max(box.Extents.Y, box.Extents.Z));
        static ScreenRect Rect(double left, double top, double right, double bottom) =>
            ScreenRect.FromEdges((float)left, (float)top, (float)right, (float)bottom);
        public const double MarkerSize = 24, MarkerMargin = 4;
        // Hollow square distinguishes group markers from object "+" markers.
        public static IReadOnlyList<ScreenRect> MarkerSymbol(bool group) => group ? GroupSymbol : PlusSymbol;
        static readonly IReadOnlyList<ScreenRect> GroupSymbol = Array.AsReadOnly(new[] { new ScreenRect(-5, -5, 10, 2), new ScreenRect(-5, 3, 10, 2), new ScreenRect(-5, -5, 2, 10), new ScreenRect(3, -5, 2, 10) }),
            PlusSymbol = Array.AsReadOnly(new[] { new ScreenRect(-5, -1, 10, 2), new ScreenRect(-1, -5, 2, 10) });
        // Enforce minimum visible size so tiny/distant objects aren't hidden behind their own marker.
        public static ScreenRect VisibleFrame(ScreenRect frame) {
            var least = MarkerSize + 2 * MarkerMargin;
            double width = Math.Max(frame.Width, least), height = Math.Max(frame.Height, least);
            double x = frame.X + frame.Width / 2 - width / 2, y = frame.Y + frame.Height / 2 - height / 2;
            return ScreenRect.FromEdges((float)x, (float)y, (float)(x + width), (float)(y + height));
        }
        public const double LabelGap = 4, LabelStack = 2;
        public static ScreenRect LabelUnder(ScreenRect marker, double width, double height, ScreenRect screen, IReadOnlyList<ScreenRect> placed) =>
            LabelUnder(marker, width, height, screen, placed, null);
        // Stack labels centered below marker, flipping upward if clipped by screen bottom; blocked holds native panels and other markers.
        public static ScreenRect LabelUnder(ScreenRect marker, double width, double height, ScreenRect screen, IReadOnlyList<ScreenRect> placed, IReadOnlyList<ScreenRect> blocked) {
            bool Overlaps(ScreenRect a, ScreenRect b) => a.X < b.Right && b.X < a.Right && a.Y < b.Bottom && b.Y < a.Bottom;
            ScreenRect Box(double left, double top) => ScreenRect.FromEdges((float)left, (float)top, (float)(left + width), (float)(top + height));
            double Clamp(double left) => Math.Max(screen.X, Math.Min(left, screen.Right - width));
            var others = placed ?? Array.Empty<ScreenRect>();
            double PushY(double left, double y, Func<ScreenRect, double> nextY) {
                for (var moved = true; moved;) {
                    moved = false;
                    foreach (var other in others)
                        if (Overlaps(Box(left, y), other)) { y = nextY(other); moved = true; }
                }
                return y;
            }
            ScreenRect Stack(double left) {
                var y = PushY(left, marker.Bottom + LabelGap, other => other.Bottom + LabelStack);
                return y + height <= screen.Bottom ? Box(left, y) : Above(left);
            }
            ScreenRect Above(double left) {
                var y = PushY(left, marker.Y - LabelGap - height, other => other.Y - LabelStack - height);
                return Box(left, Math.Max(screen.Y, Math.Min(y, screen.Bottom - height)));
            }
            var centre = Clamp(marker.X + marker.Width / 2 - width / 2);
            var first = Stack(centre);
            if (blocked == null || blocked.Count == 0) return first;
            // Only generate candidate offsets beside blockers found in previous rounds to avoid O(N^2) checks across many markers.
            var near = new List<ScreenRect>();
            void Blocking(ScreenRect place) { foreach (var b in blocked) if (Overlaps(place, b) && !near.Contains(b)) near.Add(b); }
            Blocking(first);
            if (near.Count == 0) return first;
            Blocking(Above(centre));
            for (var round = 0; round < LabelRounds; round++) {
                var lefts = new List<double> { centre };
                foreach (var b in near) { lefts.Add(Clamp(b.Right + LabelGap)); lefts.Add(Clamp(b.X - LabelGap - width)); }
                ScreenRect? best = null; var distance = Double.PositiveInfinity;
                var known = near.Count;
                foreach (var left in lefts)
                    foreach (var candidate in new[] { Stack(left), Above(left) }) {
                        var free = true;
                        foreach (var b in blocked) if (Overlaps(candidate, b)) { free = false; if (!near.Contains(b)) near.Add(b); }
                        if (!free || others.Any(o => Overlaps(candidate, o))) continue;
                        double dx = candidate.X - first.X, dy = candidate.Y - first.Y, d = dx * dx + dy * dy;
                        if (d < distance) { distance = d; best = candidate; }
                    }
                if (best.HasValue) return best.Value;
                // Stop early once a round discovers no new overlapping blockers.
                if (near.Count == known) break;
            }
            return first;
        }
        public const int LabelRounds = 4;
        static bool Finite(double value) => PlacementMath.IsFinite(value);
        static bool Valid(WorldPoint p) => WorldRibbonGeometry.Valid(p);
        static bool Valid(ClipPoint p) => WorldRibbonGeometry.Valid(p);
    }
}
