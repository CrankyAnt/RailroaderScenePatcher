// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Scene;

public enum ObjectMarkingBoxKind
{
    Mesh,
    Effect,
    ShadowsOnly,
    LowerLod,
}

public sealed class ObjectMarkingBox
{
    public ObjectMarkingBox(
        WorldPoint center,
        WorldPoint extents,
        IReadOnlyList<WorldPoint>? oriented = null,
        ObjectMarkingBoxKind kind = ObjectMarkingBoxKind.Mesh,
        Func<double, double, double?>? ground = null
    )
    {
        Center = center;
        Extents = extents;
        Oriented = oriented;
        Kind = kind;
        Ground = ground;
    }

    public Func<double, double, double?>? Ground { get; }
    public WorldPoint Center { get; }
    public WorldPoint Extents { get; }
    public IReadOnlyList<WorldPoint>? Oriented { get; }
    public ObjectMarkingBoxKind Kind { get; }
}

public readonly struct BoxDecision
{
    public BoxDecision(ObjectMarkingBox box, string text)
    {
        Box = box;
        Text = text;
    }

    public ObjectMarkingBox Box { get; }
    public string Text { get; }
}

public readonly struct MarkingLink
{
    public MarkingLink(bool activeSelf, bool offThroughCuller)
    {
        ActiveSelf = activeSelf;
        OffThroughCuller = offThroughCuller;
    }

    public bool ActiveSelf { get; }
    public bool OffThroughCuller { get; }
}

public readonly struct WorldBox
{
    public WorldBox(WorldPoint min, WorldPoint max)
    {
        Min = min;
        Max = max;
    }

    public WorldPoint Min { get; }
    public WorldPoint Max { get; }
}

public readonly struct WorldBasis
{
    public WorldBasis(WorldPoint x, WorldPoint y, WorldPoint z)
    {
        X = x;
        Y = y;
        Z = z;
    }

    public WorldPoint X { get; }
    public WorldPoint Y { get; }
    public WorldPoint Z { get; }
    public static readonly WorldBasis World = new WorldBasis(
        new WorldPoint(1, 0, 0),
        new WorldPoint(0, 1, 0),
        new WorldPoint(0, 0, 1)
    );
}

public sealed class GroupMarking
{
    internal GroupMarking(
        double distance,
        WorldPoint center,
        ScreenRect? frame,
        IReadOnlyList<ScreenPoint>? outline,
        WorldPoint? marker = null,
        bool spread = false
    )
    {
        Distance = distance;
        Center = center;
        Frame = frame;
        Outline = outline;
        Shows = Complexes.Shows(distance);
        Marker = marker ?? center;
        Spread = spread;
    }

    public bool Spread { get; }
    public WorldPoint Marker { get; }
    public double Distance { get; }
    public GroupShows Shows { get; }
    public WorldPoint Center { get; }
    public ScreenRect? Frame { get; }
    public IReadOnlyList<ScreenPoint>? Outline { get; }
}

public sealed class ObjectMarkingFrame
{
    internal ObjectMarkingFrame(
        ScreenRect? frame,
        double distance,
        IReadOnlyList<ScreenPoint>? outline = null,
        WorldBox? bounds = null,
        IReadOnlyList<ObjectMarkingBox>? piece = null,
        WorldPoint? marker = null,
        IReadOnlyList<WorldPoint>? box = null,
        int boxes = 0
    )
    {
        Frame = frame;
        Distance = distance;
        Outline = outline;
        Bounds = bounds;
        Lent = piece;
        Marker = marker;
        Box = box;
        Boxes = boxes;
    }

    public IReadOnlyList<WorldPoint>? Box { get; }
    public int Boxes { get; }
    public WorldPoint? Marker { get; }
    internal IReadOnlyList<ObjectMarkingBox>? Lent { get; }

    internal IEnumerable<IReadOnlyList<WorldPoint>> PieceBoxes() =>
        Lent?.Select(ObjectMarkingGeometry.CornersOf) ?? Enumerable.Empty<IReadOnlyList<WorldPoint>>();

    public WorldBox? Bounds { get; }
    public ScreenRect? Frame { get; }
    public IReadOnlyList<ScreenPoint>? Outline { get; }
    public double Distance { get; }
}

sealed class StandingPart(
    IReadOnlyList<ObjectMarkingBox> boxes,
    IReadOnlyList<WorldPoint>? enclosing,
    IReadOnlyList<WorldPoint>? corners,
    WorldPoint? marker,
    bool cutByGround,
    bool groundKnown
)
{
    internal IReadOnlyList<ObjectMarkingBox> Boxes { get; } = boxes;
    internal IReadOnlyList<WorldPoint>? Enclosing { get; } = enclosing;
    internal IReadOnlyList<WorldPoint>? Corners { get; } = corners;
    internal WorldPoint? Marker { get; } = marker;
    internal bool CutByGround { get; } = cutByGround;
    internal bool GroundKnown { get; } = groundKnown;
}

public sealed class ObjectMarkingPiece
{
    internal ObjectMarkingPiece(
        IReadOnlyList<KeyValuePair<ObjectMarkingBox, string>> kindNotes,
        IReadOnlyList<ObjectMarkingBox> counted,
        IReadOnlyList<KeyValuePair<ObjectMarkingBox, string>>? pieceNotes = null,
        IReadOnlyList<ObjectMarkingBox>? boxes = null,
        WorldBox? bounds = null,
        bool spread = false,
        WorldBasis axes = default,
        WorldBox? reach = null
    )
    {
        KindNotes = kindNotes;
        Counted = counted;
        PieceNotes = pieceNotes ?? Array.Empty<KeyValuePair<ObjectMarkingBox, string>>();
        Boxes = boxes;
        Bounds = bounds;
        Spread = spread;
        Axes = axes;
        Reach = reach;
    }

    internal IReadOnlyList<KeyValuePair<ObjectMarkingBox, string>> KindNotes { get; }
    internal IReadOnlyList<KeyValuePair<ObjectMarkingBox, string>> PieceNotes { get; }
    internal IReadOnlyList<ObjectMarkingBox> Counted { get; }
    internal IReadOnlyList<ObjectMarkingBox>? Boxes { get; }
    internal bool Spread { get; }
    internal WorldBasis Axes { get; }
    internal WorldBox? Reach { get; }
    public WorldBox? Bounds { get; }
    bool uncutKnown;
    WorldPoint? uncut;
    internal StandingPart? Standing { get; set; }

    internal WorldPoint? Uncut()
    {
        if (uncutKnown)
            return uncut;
        if (Boxes is { } boxes)
            uncut = ObjectMarkingGeometry.CenterOf(
                boxes.Count == 1
                    ? ObjectMarkingGeometry.CornersOf(boxes[0])
                    : ObjectMarkingGeometry.BoxAlongPieces(boxes.Select(ObjectMarkingGeometry.CornersOf), Axes)
            );
        uncutKnown = true;
        return uncut;
    }
}

public sealed class ObjectMarkingGroupPiece
{
    internal ObjectMarkingGroupPiece(
        WorldPoint[]? box,
        WorldPoint center,
        bool spread,
        object[]? sources,
        WorldBasis? orientation,
        bool[]? listed
    )
    {
        Box = box;
        Center = center;
        Spread = spread;
        this.sources = sources;
        this.orientation = orientation;
        this.listed = listed;
    }

    internal WorldPoint[]? Box { get; }
    public WorldPoint Center { get; }
    internal bool Spread { get; }
    internal bool HasFixedMiddle => sources == null;

    public ObjectMarkingGroupPiece InWorld(Func<WorldPoint, WorldPoint> toWorld) =>
        new ObjectMarkingGroupPiece(
            Box?.Select(toWorld).ToArray(),
            toWorld(Center),
            Spread,
            sources,
            orientation,
            listed
        );

    readonly object[]? sources;
    readonly WorldBasis? orientation;
    readonly bool[]? listed;

    public bool Holds(
        IReadOnlyList<WorldPoint> anchors,
        IReadOnlyList<ObjectMarkingFrame?>? frames,
        WorldBasis? currentOrientation,
        IReadOnlyList<bool>? currentListed
    )
    {
        if (
            sources == null
            || anchors == null
            || anchors.Count != sources.Length
            || !SameBasis(orientation, currentOrientation)
        )
            return false;
        if (listed == null ? currentListed != null : currentListed == null || !listed.SequenceEqual(currentListed))
            return false;
        for (var k = 0; k < sources.Length; k++)
        {
            var lent = frames != null && k < frames.Count ? frames[k]?.Lent : null;
            if (lent != null && lent.Count != 0)
            {
                if (!ReferenceEquals(lent, sources[k]))
                    return false;
            }
            else if (!(sources[k] is WorldPoint q) || !Same(anchors[k], q))
                return false;
        }
        return true;
    }

    static bool Same(WorldPoint a, WorldPoint b) => a.X.Equals(b.X) && a.Y.Equals(b.Y) && a.Z.Equals(b.Z);

    static bool SameBasis(WorldBasis? a, WorldBasis? b) =>
        a is { } x ? b is { } y && Same(x.X, y.X) && Same(x.Y, y.Y) && Same(x.Z, y.Z) : !b.HasValue;
}

public static class ObjectMarkingGeometry
{
    public const double FrameDistance = 500;
    public const double ExtentFactor = 4,
        ExtentMargin = 10;
    public const double JoinFraction = .25,
        MinimumJoin = 1;
    public const double Margin = 4;
    public const double GroundPiece = 10;
    public const int GroundPieces = 5;
    public const double BallastDepth = 1;

    public enum SurfaceHit
    {
        None,
        Terrain,
        Ballast,
    }

    public static SurfaceHit HitKind(bool terrainLayer, bool inventoryObject) =>
        inventoryObject ? SurfaceHit.None
        : terrainLayer ? SurfaceHit.Terrain
        : SurfaceHit.Ballast;

    public static double? Surface(double? terrain, IEnumerable<double>? track)
    {
        if (!terrain.HasValue || !Finite(terrain.Value))
            return null;
        var surface = terrain.Value;
        if (track != null)
            foreach (var height in track)
                if (Finite(height) && height > surface && height - terrain.Value <= BallastDepth)
                    surface = height;
        return surface;
    }

    public static IReadOnlyList<WorldPoint>? RendererBox(
        bool shows,
        IReadOnlyList<WorldPoint>? visible,
        IReadOnlyList<WorldPoint>? own,
        IReadOnlyList<WorldPoint>? kept,
        Func<WorldPoint, WorldPoint>? toWorld
    )
    {
        if (shows)
            return visible;
        if (own != null)
            return own;
        if (kept == null || toWorld == null)
            return null;
        return kept.Select(toWorld).ToArray();
    }

    public static bool Outlines(bool rendererEnabled, bool heldByCuller, IEnumerable<MarkingLink>? chain) =>
        (rendererEnabled || heldByCuller)
        && (chain == null || chain.All(link => link.ActiveSelf || link.OffThroughCuller));

    public static ObjectMarkingBoxKind KindOf(bool effect, bool shadowsOnly, int lodLevel) =>
        effect ? ObjectMarkingBoxKind.Effect
        : shadowsOnly ? ObjectMarkingBoxKind.ShadowsOnly
        : lodLevel > 0 ? ObjectMarkingBoxKind.LowerLod
        : ObjectMarkingBoxKind.Mesh;

    public static ObjectMarkingFrame Frame(
        WorldPoint anchor,
        WorldPoint camera,
        IReadOnlyList<ObjectMarkingBox> boxes,
        Func<WorldPoint, ClipPoint> project,
        ScreenRect view,
        List<BoxDecision>? decisions
    ) => Frame(anchor, camera, boxes, project, view, decisions, FrameDistance, null);

    public static ObjectMarkingFrame Frame(
        WorldPoint anchor,
        WorldPoint camera,
        IReadOnlyList<ObjectMarkingBox> boxes,
        Func<WorldPoint, ClipPoint> project,
        ScreenRect view,
        List<BoxDecision>? decisions,
        double frameDistance,
        WorldBasis? orientation = null,
        bool whole = false
    )
    {
        if (boxes == null)
            throw new ArgumentNullException(nameof(boxes));
        if (project == null)
            throw new ArgumentNullException(nameof(project));
        return Frame(PieceOf(anchor, boxes, orientation, whole), camera, project, view, decisions, frameDistance);
    }

    const string LargerReason = "its box is much larger than the marker's box",
        ApartReason = "its box is too far from the marker";

    public static ObjectMarkingPiece PieceOf(
        WorldPoint anchor,
        IReadOnlyList<ObjectMarkingBox> boxes,
        WorldBasis? orientation = null,
        bool whole = false
    )
    {
        if (boxes == null)
            throw new ArgumentNullException(nameof(boxes));
        var kindNotes = new List<KeyValuePair<ObjectMarkingBox, string>>();
        var open = new List<ObjectMarkingBox>();
        foreach (var box in boxes)
        {
            if (Frames(box))
                open.Add(box);
            else
                kindNotes.Add(new KeyValuePair<ObjectMarkingBox, string>(box, LeftOutBecause(box)));
        }
        var counted = open.ToArray();
        if (open.Count == 0 || !Valid(anchor))
            return new ObjectMarkingPiece(kindNotes, counted);
        var seed = open[0];
        foreach (var box in open)
        {
            double d = Distance(box, anchor),
                best = Distance(seed, anchor);
            if (
                d < best
                || (
                    d == best
                    && (
                        Square(box.Center, anchor) < Square(seed.Center, anchor)
                        || (Square(box.Center, anchor) == Square(seed.Center, anchor) && Size(box) < Size(seed))
                    )
                )
            )
                seed = box;
        }
        double limit = whole ? Double.PositiveInfinity : Math.Max(Size(seed) * ExtentFactor, Size(seed) + ExtentMargin);
        double join = whole ? Double.PositiveInfinity : Math.Max(MinimumJoin, Size(seed) * JoinFraction);
        var piece = new List<ObjectMarkingBox> { seed };
        var pieceNotes = new List<KeyValuePair<ObjectMarkingBox, string>>();
        open.Remove(seed);
        for (int i = open.Count - 1; i >= 0; i--)
            if (Size(open[i]) > limit)
            {
                pieceNotes.Add(new KeyValuePair<ObjectMarkingBox, string>(open[i], LargerReason));
                open.RemoveAt(i);
            }
        var bounds = Aligned(seed);
        for (bool joined = true; joined; )
        {
            joined = false;
            for (int i = open.Count - 1; i >= 0; i--)
            {
                var near = Aligned(open[i]);
                var gaps = Gaps(bounds, near);
                if (Math.Max(gaps.X, Math.Max(gaps.Y, gaps.Z)) > join)
                    continue;
                bounds = Union(bounds, near);
                piece.Add(open[i]);
                open.RemoveAt(i);
                joined = true;
            }
        }
        foreach (var box in open)
            pieceNotes.Add(new KeyValuePair<ObjectMarkingBox, string>(box, ApartReason));
        var spread = whole && piece.Count > 1 && Spread(piece.Select(CornersOf));
        return new ObjectMarkingPiece(
            kindNotes,
            counted,
            pieceNotes,
            piece,
            bounds,
            spread,
            orientation ?? BasisOf(seed),
            Reach(piece)
        );
    }

    static bool Frames(ObjectMarkingBox box) =>
        box.Kind == ObjectMarkingBoxKind.Mesh
        && Valid(box.Center)
        && Valid(box.Extents)
        && box.Extents.X >= 0
        && box.Extents.Y >= 0
        && box.Extents.Z >= 0;

    static string LeftOutBecause(ObjectMarkingBox box) =>
        box.Kind switch
        {
            ObjectMarkingBoxKind.Effect => "it is an effect",
            ObjectMarkingBoxKind.ShadowsOnly => "it draws only shadows",
            ObjectMarkingBoxKind.LowerLod => "it is a lower level of detail",
            _ => "its box has invalid coordinates or size",
        };

    static WorldBox? Reach(List<ObjectMarkingBox> piece)
    {
        if (
            BoundsOf(piece.SelectMany(box => BoxCorners(box).Concat(box.Oriented ?? Array.Empty<WorldPoint>())))
            is not { } bounds
        )
            return null;
        WorldPoint min = bounds.Min,
            max = bounds.Max;
        if (piece.Count == 1)
            return new WorldBox(
                new WorldPoint(min.X - .01, min.Y - .01, min.Z - .01),
                new WorldPoint(max.X + .01, max.Y + .01, max.Z + .01)
            );
        double cx = (min.X + max.X) / 2,
            cy = (min.Y + max.Y) / 2,
            cz = (min.Z + max.Z) / 2;
        var half =
            Length(new WorldPoint((max.X - min.X) / 2, (max.Y - min.Y) / 2, (max.Z - min.Z) / 2)) * CircumsphereSlack
            + 1;
        return new WorldBox(
            new WorldPoint(cx - half, cy - half, cz - half),
            new WorldPoint(cx + half, cy + half, cz + half)
        );
    }

    const double CircumsphereSlack = 1.75;

    static bool OutsideView(WorldBox box, Func<WorldPoint, ClipPoint> project) =>
        WorldRibbonGeometry.OutsideBox(box.Min.X, box.Min.Y, box.Min.Z, box.Max.X, box.Max.Y, box.Max.Z, project);

    static bool OutsideCorners(IReadOnlyList<WorldPoint> corners, Func<WorldPoint, ClipPoint> project) =>
        corners.All(Valid) && BoundsOf(corners) is { } bounds && OutsideView(bounds, project);

    public static ObjectMarkingFrame Frame(
        ObjectMarkingPiece kept,
        WorldPoint camera,
        Func<WorldPoint, ClipPoint> project,
        ScreenRect view,
        List<BoxDecision>? decisions,
        double frameDistance = FrameDistance
    )
    {
        if (kept == null)
            throw new ArgumentNullException(nameof(kept));
        if (project == null)
            throw new ArgumentNullException(nameof(project));
        Note(decisions, kept.KindNotes);
        if (kept.Boxes is not { } piece || kept.Bounds is not { } bounds || !Valid(camera))
        {
            foreach (var box in kept.Counted)
                decisions?.Add(
                    new BoxDecision(box, "Can't draw a frame because the object or camera position is invalid.")
                );
            return new ObjectMarkingFrame(null, Double.NaN);
        }
        Note(decisions, kept.PieceNotes);
        var distance = Length(Gaps(bounds, new WorldBox(camera, camera)));
        if (kept.Spread)
        {
            foreach (var box in piece)
                decisions?.Add(
                    new BoxDecision(
                        box,
                        "Can't draw a frame because the gaps between sets of boxes exceed "
                            + DisplayText.InvariantNumber(SpreadGap)
                            + " m."
                    )
                );
            return new ObjectMarkingFrame(null, distance, null, bounds);
        }
        if (!(distance <= frameDistance))
        {
            foreach (var box in piece)
                decisions?.Add(
                    new BoxDecision(
                        box,
                        "Used for the marker, but too far away for a frame at "
                            + DisplayText.InvariantNumber(distance)
                            + " m."
                    )
                );
            return new ObjectMarkingFrame(null, distance, null, bounds, piece, kept.Uncut());
        }
        if (decisions == null && kept.Reach is { } reach && OutsideView(reach, project))
            return new ObjectMarkingFrame(null, distance, null, bounds, piece);
        var part = decisions == null ? kept.Standing : null;
        if (part == null)
        {
            part = Stand(piece, kept.Axes, decisions);
            if (part.GroundKnown)
                kept.Standing = part;
        }
        var finite = true;
        var points = part.Corners == null ? null : Project(part.Corners, project, view, out finite);
        var marker = part.Marker;
        if (points == null && part.Boxes.Count == 1 && part.Boxes[0] is { Oriented.Count: 8 } turned)
        {
            var drawn = Drawn(BoxCorners(turned), turned.Ground, part.CutByGround);
            points = Project(drawn, project, view, out finite);
            marker = CenterOf(drawn);
        }
        if (decisions != null && part.Corners != null)
            foreach (var box in part.Boxes)
                decisions.Add(FrameDecision(box, points != null, finite));
        if (points == null)
            return new ObjectMarkingFrame(null, distance, null, bounds, piece, null, part.Enclosing, part.Boxes.Count);
        return new ObjectMarkingFrame(
            MarginRect(points),
            distance,
            Grown(points, Margin),
            bounds,
            piece,
            marker,
            part.Enclosing,
            part.Boxes.Count
        );
    }

    static StandingPart Stand(IReadOnlyList<ObjectMarkingBox> piece, WorldBasis axes, List<BoxDecision>? decisions)
    {
        var groundKnown = true;
        Func<double, double, double?>? Noted(Func<double, double, double?>? ground) =>
            ground == null
                ? null
                : (x, z) =>
                {
                    var height = ground(x, z);
                    groundKnown &= height.HasValue;
                    return height;
                };
        var sampled = piece.Select(box => (Box: box, Sampled: Sample(CornersOf(box), Noted(box.Ground)))).ToList();
        var stands = sampled.Any(entry => entry.Sampled.Stands);
        var standing = sampled.Where(entry => !stands || entry.Sampled.Stands).ToList();
        if (decisions != null)
            foreach (var entry in sampled)
                if (stands && !entry.Sampled.Stands)
                    decisions.Add(
                        new BoxDecision(entry.Box, "Part of the object, but below the surface and outside the frame.")
                    );
        IReadOnlyList<WorldPoint>? enclosing = null,
            corners = null;
        if (standing.Count == 1)
        {
            enclosing = CornersOf(standing[0].Box);
            corners = Shape(standing[0].Sampled, stands);
        }
        else if (
            standing.Count > 1
            && BoxAlongPieces(standing.Select(entry => CornersOf(entry.Box)), axes) is { } joinedBox
        )
        {
            enclosing = joinedBox;
            corners = Drawn(
                joinedBox,
                Noted(standing.Select(entry => entry.Box.Ground).FirstOrDefault(ground => ground != null)),
                stands
            );
        }
        return new StandingPart(
            standing.Select(entry => entry.Box).ToArray(),
            enclosing,
            corners,
            CenterOf(corners),
            stands,
            groundKnown
        );
    }

    static void Note(List<BoxDecision>? decisions, IEnumerable<KeyValuePair<ObjectMarkingBox, string>> notes)
    {
        if (decisions != null)
            foreach (var note in notes)
                decisions.Add(new BoxDecision(note.Key, "Not used for the frame because " + note.Value + "."));
    }

    static BoxDecision FrameDecision(ObjectMarkingBox box, bool hasPoints, bool finite) =>
        new BoxDecision(
            box,
            hasPoints ? "used"
                : finite ? "outside view"
                : "invalid screen position"
        );

    static IReadOnlyList<WorldPoint> Drawn(
        IReadOnlyList<WorldPoint> box,
        Func<double, double, double?>? ground,
        bool stands
    ) => Shape(Sample(box, ground), stands);

    static IReadOnlyList<WorldPoint> Shape(SampledBox sampled, bool stands) =>
        stands ? Standing(sampled) : sampled.Corners;

    static ScreenRect MarginRect(List<ScreenPoint> points) =>
        ScreenRect.FromEdges(
            (float)(points.Min(q => q.X) - Margin),
            (float)(points.Min(q => q.Y) - Margin),
            (float)(points.Max(q => q.X) + Margin),
            (float)(points.Max(q => q.Y) + Margin)
        );

    internal static WorldPoint? CenterOf(IReadOnlyList<WorldPoint>? corners)
    {
        if (corners == null || corners.Count == 0)
            return null;
        var center = new WorldPoint(corners.Average(c => c.X), corners.Average(c => c.Y), corners.Average(c => c.Z));
        return Valid(center) ? center : null;
    }

    internal static IReadOnlyList<WorldPoint> CornersOf(ObjectMarkingBox box) => ValidOriented(box) ?? BoxCorners(box);

    static IReadOnlyList<WorldPoint>? ValidOriented(ObjectMarkingBox box) =>
        box.Oriented is { Count: 8 } oriented && oriented.All(Valid) ? oriented : null;

    static WorldBasis BasisOf(ObjectMarkingBox box)
    {
        if (ValidOriented(box) is not { } oriented)
            return WorldBasis.World;
        var axes = AxesOf(oriented);
        return axes.All(axis => Length(axis) > 0) ? new WorldBasis(axes[0], axes[1], axes[2]) : WorldBasis.World;
    }

    static WorldPoint[] AxesOf(IReadOnlyList<WorldPoint> corners) =>
        new[] { EdgeOf(corners, 1), EdgeOf(corners, 2), EdgeOf(corners, 4) };

    static double Length(WorldPoint v) => Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);

    public static WorldPoint[]? Enclose(IEnumerable<WorldPoint> points, WorldBasis basis)
    {
        var axes = Unit(basis);
        var min = new[] { Double.PositiveInfinity, Double.PositiveInfinity, Double.PositiveInfinity };
        var max = new[] { Double.NegativeInfinity, Double.NegativeInfinity, Double.NegativeInfinity };
        foreach (var p in points)
            if (Valid(p))
                Extend(axes, p, min, max);
        return min[0] > max[0] ? null : Corners(axes, min, max);
    }

    internal static WorldPoint[] Unit(WorldBasis basis)
    {
        var axes = new[] { basis.X, basis.Y, basis.Z };
        if (axes.Any(a => !Valid(a) || !(Length(a) > 0)))
            axes = new[] { WorldBasis.World.X, WorldBasis.World.Y, WorldBasis.World.Z };
        return axes.Select(a =>
            {
                var l = Length(a);
                return new WorldPoint(a.X / l, a.Y / l, a.Z / l);
            })
            .ToArray();
    }

    internal static void Extend(WorldPoint[] axes, WorldPoint p, double[] min, double[] max)
    {
        for (int i = 0; i < 3; i++)
        {
            var along = p.X * axes[i].X + p.Y * axes[i].Y + p.Z * axes[i].Z;
            min[i] = Math.Min(min[i], along);
            max[i] = Math.Max(max[i], along);
        }
    }

    internal static WorldPoint[] Corners(WorldPoint[] axes, double[] min, double[] max) =>
        Corners(default, axes, min, max);

    static WorldPoint[] Corners(WorldPoint origin, WorldPoint[] axes, double[] min, double[] max)
    {
        var corners = new WorldPoint[8];
        for (int c = 0; c < 8; c++)
        {
            double a = (c & 1) == 0 ? min[0] : max[0],
                b = (c & 2) == 0 ? min[1] : max[1],
                d = (c & 4) == 0 ? min[2] : max[2];
            corners[c] = new WorldPoint(
                origin.X + axes[0].X * a + axes[1].X * b + axes[2].X * d,
                origin.Y + axes[0].Y * a + axes[1].Y * b + axes[2].Y * d,
                origin.Z + axes[0].Z * a + axes[1].Z * b + axes[2].Z * d
            );
        }
        return corners;
    }

    public static WorldPoint[]? BoxAlongPieces(IEnumerable<IReadOnlyList<WorldPoint>?>? pieces, WorldBasis axes)
    {
        var list = pieces?.OfType<IReadOnlyList<WorldPoint>>().ToList() ?? new List<IReadOnlyList<WorldPoint>>();
        var builder = new BoxAlongBuilder(axes);
        foreach (var piece in list)
            builder.Add(piece);
        WorldPoint[]? alongBox = builder.Box,
            axisBox = builder.AxisBox;
        if (alongBox == null || axisBox == null || Same(alongBox, axisBox))
            return axisBox;
        if (Measure(alongBox) <= ScatterShare * Measure(axisBox))
            return alongBox;
        var ground = Footprint(alongBox);
        var covered = list.Sum(piece => piece.Count == 8 ? Footprint(piece) : 0);
        return ground > 0 && covered >= CoherentShare * ground ? alongBox : axisBox;
    }

    public static bool Spread(IEnumerable<IReadOnlyList<WorldPoint>?>? pieces)
    {
        var boxes = new List<WorldBox>();
        foreach (var piece in pieces ?? Enumerable.Empty<IReadOnlyList<WorldPoint>?>())
            if (piece != null && BoundsOf(piece) is { } box)
                boxes.Add(box);
        if (boxes.Count < 2)
            return false;
        var joined = new bool[boxes.Count];
        joined[0] = true;
        var reach = new Queue<int>();
        reach.Enqueue(0);
        var count = 1;
        while (reach.Count != 0)
        {
            var a = boxes[reach.Dequeue()];
            for (int k = 0; k < boxes.Count; k++)
            {
                if (joined[k] || Length(Gaps(a, boxes[k])) > SpreadGap)
                    continue;
                joined[k] = true;
                count++;
                reach.Enqueue(k);
            }
        }
        return count < boxes.Count;
    }

    public const double SpreadGap = 100;
    public const double ScatterShare = .8,
        CoherentShare = .25;

    static double Footprint(IReadOnlyList<WorldPoint> box)
    {
        var outline = WorldRibbonGeometry.Hull(box.Where(Valid).Select(p => new ScreenPoint(p.X, p.Z)).ToList());
        double sum = 0;
        for (int i = 0; i < outline.Count; i++)
        {
            var a = outline[i];
            var b = outline[(i + 1) % outline.Count];
            sum += a.X * b.Y - b.X * a.Y;
        }
        return Math.Abs(sum) / 2;
    }

    static bool Same(WorldPoint[] a, WorldPoint[] b)
    {
        for (int i = 0; i < 8; i++)
            if (a[i].X != b[i].X || a[i].Y != b[i].Y || a[i].Z != b[i].Z)
                return false;
        return true;
    }

    public static bool Stands(WorldBasis axes)
    {
        var up = Unit(axes)[1];
        return up.Y >= Math.Cos(StandsAngle * Math.PI / 180);
    }

    public const double StandsAngle = 1;

    public static string Yaw(WorldPoint first, WorldPoint second)
    {
        var d = Math.Abs(first.X) + Math.Abs(first.Z) > 1e-6 * (Length(first) + 1e-12) ? first : second;
        var yaw = Math.Atan2(-d.Z, d.X) * 180 / Math.PI;
        yaw = ((yaw % 180) + 180) % 180;
        return DisplayText.InvariantNumber(yaw) + " degrees";
    }

    public static string Yaw(IReadOnlyList<WorldPoint>? box) =>
        box == null || box.Count != 8 ? "none" : Yaw(EdgeOf(box, 1), EdgeOf(box, 4));

    internal static WorldPoint EdgeOf(IReadOnlyList<WorldPoint> box, int bit) =>
        new WorldPoint(box[bit].X - box[0].X, box[bit].Y - box[0].Y, box[bit].Z - box[0].Z);

    public const double FitShare = .95,
        FitSlack = .1;

    internal static double Measure(IReadOnlyList<WorldPoint> box) =>
        (Length(EdgeOf(box, 1)) + FitSlack) * (Length(EdgeOf(box, 2)) + FitSlack) * (Length(EdgeOf(box, 4)) + FitSlack);

    internal static double DistanceTo(IReadOnlyList<WorldPoint> box, WorldPoint p)
    {
        double rx = p.X - box[0].X,
            ry = p.Y - box[0].Y,
            rz = p.Z - box[0].Z;
        foreach (var bit in new[] { 1, 2, 4 })
        {
            var edge = EdgeOf(box, bit);
            var length = Length(edge);
            if (!(length > 0))
                continue;
            double ux = edge.X / length,
                uy = edge.Y / length,
                uz = edge.Z / length;
            var along = Math.Max(0, Math.Min(length, rx * ux + ry * uy + rz * uz));
            rx -= ux * along;
            ry -= uy * along;
            rz -= uz * along;
        }
        return Math.Sqrt(rx * rx + ry * ry + rz * rz);
    }

    public static GroupMarking GroupFrame(
        WorldPoint camera,
        IReadOnlyList<WorldPoint> anchors,
        IReadOnlyList<ObjectMarkingFrame?>? frames,
        WorldBasis? orientation,
        Func<double, double, double?>? ground,
        Func<WorldPoint, ClipPoint> project,
        ScreenRect view,
        IReadOnlyList<bool>? listed = null
    )
    {
        if (anchors == null)
            throw new ArgumentNullException(nameof(anchors));
        if (project == null)
            throw new ArgumentNullException(nameof(project));
        return GroupFrame(GroupPieceOf(anchors, frames, orientation, listed), camera, ground, project, view);
    }

    public static ObjectMarkingGroupPiece GroupPieceOf(
        IReadOnlyList<WorldPoint> anchors,
        IReadOnlyList<ObjectMarkingFrame?>? frames,
        WorldBasis? orientation,
        IReadOnlyList<bool>? listed = null
    )
    {
        if (anchors == null)
            throw new ArgumentNullException(nameof(anchors));
        var counted = Listed(anchors, listed);
        var countedFrames = frames == null ? null : Listed(frames, listed);
        var held = new List<IReadOnlyList<WorldPoint>>();
        for (int k = 0; k < counted.Count; k++)
        {
            var boxes =
                countedFrames != null && k < countedFrames.Count && countedFrames[k] is { } frame
                    ? frame.PieceBoxes().ToList()
                    : null;
            if (boxes != null && boxes.Count != 0)
                held.AddRange(boxes);
            else if (Valid(counted[k]))
                held.Add(new[] { counted[k] });
        }
        return GroupPiece(held, orientation, Sources(anchors, frames), listed?.ToArray());
    }

    public static ObjectMarkingGroupPiece MovingGroupPiece(
        IEnumerable<(WorldPoint Position, IReadOnlyList<WorldPoint>? Bounds, bool Moves)> parts
    )
    {
        var held = parts
            .Where(part => part.Moves)
            .Select(part => part.Bounds is { Count: > 0 } bounds ? bounds : new[] { part.Position })
            .ToArray();
        return GroupPiece(held.Length == 0 ? new[] { new[] { default(WorldPoint) } } : held, null, null, null);
    }

    static ObjectMarkingGroupPiece GroupPiece(
        IReadOnlyList<IReadOnlyList<WorldPoint>> held,
        WorldBasis? orientation,
        object[]? sources,
        bool[]? listed
    )
    {
        var box = BoxAlongPieces(held, orientation ?? WorldBasis.World);
        var spread = sources != null && box != null && held.Count > 1 && Spread(held);
        return new ObjectMarkingGroupPiece(box, CenterOf(box) ?? default, spread, sources, orientation, listed);
    }

    public static ObjectMarkingGroupPiece CrossingPiece(
        IEnumerable<IReadOnlyList<WorldPoint>?>? parts,
        WorldPoint? along
    )
    {
        var held = parts?.OfType<IReadOnlyList<WorldPoint>>().Where(part => part.Any(Valid)).ToList()
            ?? new List<IReadOnlyList<WorldPoint>>();
        WorldPoint[]? box = null;
        if (along is { } pad && Valid(pad))
        {
            double x = pad.X,
                z = pad.Z,
                length = Math.Sqrt(x * x + z * z);
            if (length > 1e-6)
                box = Enclose(
                    held.SelectMany(part => part),
                    new WorldBasis(
                        new WorldPoint(x / length, 0, z / length),
                        new WorldPoint(0, 1, 0),
                        new WorldPoint(-z / length, 0, x / length)
                    )
                );
        }
        box ??= BoxAlongPieces(held, WorldBasis.World);
        return new ObjectMarkingGroupPiece(
            box,
            CenterOf(box) ?? default,
            held.Count > 1 && Spread(held),
            null,
            null,
            null
        );
    }

    internal static object[] Sources(IReadOnlyList<WorldPoint> anchors, IReadOnlyList<ObjectMarkingFrame?>? frames)
    {
        var sources = new object[anchors.Count];
        for (var k = 0; k < anchors.Count; k++)
        {
            var lent = frames != null && k < frames.Count ? frames[k]?.Lent : null;
            sources[k] = lent != null && lent.Count != 0 ? lent : anchors[k];
        }
        return sources;
    }

    public static GroupMarking GroupFrame(
        ObjectMarkingGroupPiece kept,
        WorldPoint camera,
        Func<double, double, double?>? ground,
        Func<WorldPoint, ClipPoint> project,
        ScreenRect view,
        bool showDetails = false
    )
    {
        if (kept == null)
            throw new ArgumentNullException(nameof(kept));
        if (project == null)
            throw new ArgumentNullException(nameof(project));
        if (kept.Box is not { } box || !Valid(camera))
            return new GroupMarking(Double.NaN, default, null, null);
        var distance = DistanceTo(box, camera);
        var center = kept.Center;
        if (kept.Spread)
            return new GroupMarking(distance, center, null, null, null, true);
        var shows = Complexes.Shows(distance);
        if (!showDetails && shows == GroupShows.Objects)
            return new GroupMarking(distance, center, null, null);
        if (!showDetails && shows != GroupShows.MarkerAndFrame)
            return new GroupMarking(distance, center, null, null, center);
        if (OutsideCorners(box, project))
            return new GroupMarking(distance, center, null, null, center);
        var drawn = Drawn(box, ground, stands: true);
        var marker = kept.HasFixedMiddle ? center : CenterOf(drawn);
        var points = Project(drawn, project, view, out _);
        if (points == null)
            return new GroupMarking(distance, center, null, null, marker);
        return new GroupMarking(distance, center, MarginRect(points), Grown(points, Margin), marker);
    }

    static IReadOnlyList<T> Listed<T>(IReadOnlyList<T> objects, IReadOnlyList<bool>? listed) =>
        listed == null ? objects : objects.Where((item, k) => k < listed.Count && listed[k]).ToArray();

    static List<ScreenPoint> Grown(IEnumerable<ScreenPoint> points, double margin)
    {
        var grown = new List<ScreenPoint>();
        foreach (var q in points)
        {
            grown.Add(new ScreenPoint(q.X - margin, q.Y - margin));
            grown.Add(new ScreenPoint(q.X + margin, q.Y - margin));
            grown.Add(new ScreenPoint(q.X + margin, q.Y + margin));
            grown.Add(new ScreenPoint(q.X - margin, q.Y + margin));
        }
        return WorldRibbonGeometry.Hull(grown);
    }

    public static IReadOnlyList<ScreenPoint> VisibleOutline(IReadOnlyList<ScreenPoint> outline)
    {
        if (outline.Count == 0)
            return outline;
        double left = outline.Min(q => q.X),
            right = outline.Max(q => q.X),
            top = outline.Min(q => q.Y),
            bottom = outline.Max(q => q.Y);
        var least = MarkerSize + 2 * MarkerMargin;
        if (right - left >= least && bottom - top >= least && outline.Count >= 3)
            return outline;
        double x = (left + right) / 2,
            y = (top + bottom) / 2,
            half = least / 2;
        var all = new List<ScreenPoint>(outline)
        {
            new ScreenPoint(x - half, y - half),
            new ScreenPoint(x + half, y - half),
            new ScreenPoint(x + half, y + half),
            new ScreenPoint(x - half, y + half),
        };
        return WorldRibbonGeometry.Hull(all);
    }

    public static bool FramesWhole(FamilyId family) => FamilyDescriptors.ById(family)?.FramesWhole == true;

    public static bool BelongsInWholeFrame(FamilyId family, IEnumerable<FamilyId>? families) =>
        family is not (FamilyId.CrossingController or FamilyId.CrossingObject)
        || families == null
        || !families.Any(member => member is FamilyId.TrackMarker or FamilyId.TrackSpan);

    public static ScreenPoint MarkerScreen(bool inFront, double x, double y, ScreenRect rect) =>
        inFront ? new ScreenPoint(x, y) : new ScreenPoint(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);

    public static bool FramesMarker(double distance) => distance <= FrameDistance;

    public static IReadOnlyList<ScreenPoint> MarkerOutline(double x, double y)
    {
        var half = MarkerSize / 2 + MarkerMargin;
        return new[]
        {
            new ScreenPoint(x - half, y - half),
            new ScreenPoint(x + half, y - half),
            new ScreenPoint(x + half, y + half),
            new ScreenPoint(x - half, y + half),
        };
    }

    public static IReadOnlyList<ScreenPoint> HoverFrame(IReadOnlyList<ScreenPoint>? outline, ScreenRect clear)
    {
        var corners = new[]
        {
            new ScreenPoint(clear.X, clear.Y),
            new ScreenPoint(clear.Right, clear.Y),
            new ScreenPoint(clear.Right, clear.Bottom),
            new ScreenPoint(clear.X, clear.Bottom),
        };
        if (outline is { Count: >= 3 } && corners.All(corner => Contains(outline, corner.X, corner.Y)))
            return outline;
        return WorldRibbonGeometry.Hull((outline ?? Array.Empty<ScreenPoint>()).Concat(corners).ToList());
    }

    public static bool Contains(IReadOnlyList<ScreenPoint>? outline, double x, double y)
    {
        if (outline == null || outline.Count < 3)
            return false;
        var sign = 0;
        for (int i = 0; i < outline.Count; i++)
        {
            ScreenPoint a = outline[i],
                b = outline[(i + 1) % outline.Count];
            var cross = (b.X - a.X) * (y - a.Y) - (b.Y - a.Y) * (x - a.X);
            if (cross == 0)
                continue;
            var side = cross > 0 ? 1 : -1;
            if (sign == 0)
                sign = side;
            else if (side != sign)
                return false;
        }
        return true;
    }

    public static IReadOnlyList<ScreenTriangle> OutlineStroke(IReadOnlyList<ScreenPoint>? outline, double weight)
    {
        var triangles = new List<ScreenTriangle>();
        if (outline == null || outline.Count < 3)
            return triangles;
        double cx = outline.Average(q => q.X),
            cy = outline.Average(q => q.Y);
        for (int i = 0; i < outline.Count; i++)
        {
            ScreenPoint a = outline[i],
                b = outline[(i + 1) % outline.Count];
            double ex = b.X - a.X,
                ey = b.Y - a.Y,
                length = Math.Sqrt(ex * ex + ey * ey);
            if (!(length > 0))
                continue;
            double nx = -ey / length,
                ny = ex / length;
            if (nx * (cx - a.X) + ny * (cy - a.Y) < 0)
            {
                nx = -nx;
                ny = -ny;
            }
            ScreenPoint c = new ScreenPoint(b.X + nx * weight, b.Y + ny * weight),
                d = new ScreenPoint(a.X + nx * weight, a.Y + ny * weight);
            triangles.Add(new ScreenTriangle(a, b, c));
            triangles.Add(new ScreenTriangle(a, c, d));
        }
        return triangles;
    }

    sealed class SampledBox
    {
        internal SampledBox(IReadOnlyList<WorldPoint> corners, List<GroundCell> cells)
        {
            Corners = corners;
            Cells = cells;
        }

        internal IReadOnlyList<WorldPoint> Corners { get; }
        internal List<GroundCell> Cells { get; }
        internal bool Stands => Cells.Count == 0 || Cells.Exists(cell => cell.Above);
    }

    readonly struct GroundCell
    {
        internal GroundCell(double[] lower, double[] upper, double? height, bool above)
        {
            Lower = lower;
            Upper = upper;
            Height = height;
            Above = above;
        }

        internal double[] Lower { get; }
        internal double[] Upper { get; }
        internal double? Height { get; }
        internal bool Above { get; }
    }

    static SampledBox Sample(IReadOnlyList<WorldPoint> corners, Func<double, double, double?>? ground)
    {
        var cells = new List<GroundCell>();
        if (ground == null)
            return new SampledBox(corners, cells);
        var origin = corners[0];
        var axes = AxesOf(corners);
        var counts = axes.Select(a =>
                Math.Max(1, Math.Min(GroundPieces, (int)Math.Ceiling(Math.Sqrt(a.X * a.X + a.Z * a.Z) / GroundPiece)))
            )
            .ToArray();
        for (int i = 0; i < counts[0]; i++)
        for (int j = 0; j < counts[1]; j++)
        for (int k = 0; k < counts[2]; k++)
        {
            double[] lower = { i / (double)counts[0], j / (double)counts[1], k / (double)counts[2] };
            double[] upper = { (i + 1) / (double)counts[0], (j + 1) / (double)counts[1], (k + 1) / (double)counts[2] };
            double cx = 0,
                cz = 0,
                top = Double.NegativeInfinity;
            foreach (var corner in Corners(origin, axes, lower, upper))
            {
                cx += corner.X / 8;
                cz += corner.Z / 8;
                top = Math.Max(top, corner.Y);
            }
            var height = ground(cx, cz);
            if (height.HasValue && !Finite(height.Value))
                height = null;
            cells.Add(new GroundCell(lower, upper, height, !height.HasValue || top > height.Value));
        }
        return new SampledBox(corners, cells);
    }

    static IReadOnlyList<WorldPoint> Standing(SampledBox sampled)
    {
        var above = sampled.Cells.Where(cell => cell.Above).ToList();
        if (above.Count == 0)
            return sampled.Corners;
        var origin = sampled.Corners[0];
        var axes = AxesOf(sampled.Corners);
        var lower = new double[3];
        var upper = new double[3];
        for (int a = 0; a < 3; a++)
        {
            lower[a] = above.Min(cell => cell.Lower[a]);
            upper[a] = above.Max(cell => cell.Upper[a]);
        }
        var heights = above.Select(cell => cell.Height).OfType<double>().ToList();
        int upright = -1;
        double best = 0;
        for (int a = 0; a < 3; a++)
        {
            var length = Length(axes[a]);
            var share = length > 0 ? Math.Abs(axes[a].Y) / length : 0;
            if (share > best)
            {
                best = share;
                upright = a;
            }
        }
        if (heights.Count != 0 && upright >= 0 && best >= UprightAxis)
        {
            var ground = heights.Min();
            var rest = origin.Y;
            for (int a = 0; a < 3; a++)
                if (a != upright)
                    rest += axes[a].Y * (lower[a] + upper[a]) / 2;
            var at = (ground - rest) / axes[upright].Y;
            var span = upper[upright] - lower[upright];
            if (axes[upright].Y > 0)
                lower[upright] = Math.Max(lower[upright], Math.Min(at, upper[upright] - span * (1 - MaxRaise)));
            else
                upper[upright] = Math.Min(upper[upright], Math.Max(at, lower[upright] + span * (1 - MaxRaise)));
        }
        return Corners(origin, axes, lower, upper);
    }

    const double UprightAxis = 0.866,
        MaxRaise = 0.98;

    static List<ScreenPoint>? Project(
        IReadOnlyList<WorldPoint> corners,
        Func<WorldPoint, ClipPoint> project,
        ScreenRect view,
        out bool finite
    )
    {
        finite = true;
        var points = new List<ScreenPoint>();
        var clips = new ClipPoint[corners.Count];
        var inside = true;
        for (int i = 0; i < corners.Count; i++)
        {
            var q = clips[i] = project(corners[i]);
            if (!Valid(q))
            {
                finite = false;
                return null;
            }
            if (!(q.W > 0) || Math.Abs(q.X) > q.W || Math.Abs(q.Y) > q.W || Math.Abs(q.Z) > q.W)
                inside = false;
        }
        if (inside)
        {
            foreach (var q in clips)
                if (!Add(points, q, view))
                {
                    finite = false;
                    return null;
                }
        }
        else
            foreach (var face in Faces)
            {
                var polygon = face.Select(index => project(corners[index])).ToList();
                for (int plane = 0; plane < WorldRibbonGeometry.Planes && polygon.Count != 0; plane++)
                    polygon = WorldRibbonGeometry.ClipPolygon(polygon, plane);
                foreach (var q in polygon)
                    if (q.W > 0 && !Add(points, q, view))
                    {
                        finite = false;
                        return null;
                    }
            }
        return points.Count == 0 ? null : points;
    }

    static bool Add(List<ScreenPoint> points, ClipPoint p, ScreenRect view)
    {
        var screen = WorldRibbonGeometry.Screen(p, view);
        if (!Finite(screen.X) || !Finite(screen.Y))
            return false;
        points.Add(screen);
        return true;
    }

    static readonly int[][] Faces =
    {
        new[] { 0, 2, 6, 4 },
        new[] { 1, 3, 7, 5 },
        new[] { 0, 1, 5, 4 },
        new[] { 2, 3, 7, 6 },
        new[] { 0, 1, 3, 2 },
        new[] { 4, 5, 7, 6 },
    };

    static WorldPoint[] BoxCorners(ObjectMarkingBox box)
    {
        var corners = new WorldPoint[8];
        for (int i = 0; i < 8; i++)
            corners[i] = new WorldPoint(
                box.Center.X + ((i & 1) == 0 ? -1 : 1) * box.Extents.X,
                box.Center.Y + ((i & 2) == 0 ? -1 : 1) * box.Extents.Y,
                box.Center.Z + ((i & 4) == 0 ? -1 : 1) * box.Extents.Z
            );
        return corners;
    }

    static WorldBox Aligned(ObjectMarkingBox box) =>
        new WorldBox(
            new WorldPoint(box.Center.X - box.Extents.X, box.Center.Y - box.Extents.Y, box.Center.Z - box.Extents.Z),
            new WorldPoint(box.Center.X + box.Extents.X, box.Center.Y + box.Extents.Y, box.Center.Z + box.Extents.Z)
        );

    static WorldBox Union(WorldBox a, WorldBox b) =>
        new WorldBox(
            new WorldPoint(Math.Min(a.Min.X, b.Min.X), Math.Min(a.Min.Y, b.Min.Y), Math.Min(a.Min.Z, b.Min.Z)),
            new WorldPoint(Math.Max(a.Max.X, b.Max.X), Math.Max(a.Max.Y, b.Max.Y), Math.Max(a.Max.Z, b.Max.Z))
        );

    static WorldBox? BoundsOf(IEnumerable<WorldPoint> points)
    {
        double minX = Double.PositiveInfinity,
            minY = Double.PositiveInfinity,
            minZ = Double.PositiveInfinity;
        double maxX = Double.NegativeInfinity,
            maxY = Double.NegativeInfinity,
            maxZ = Double.NegativeInfinity;
        foreach (var p in points)
        {
            if (!Valid(p))
                continue;
            minX = Math.Min(minX, p.X);
            minY = Math.Min(minY, p.Y);
            minZ = Math.Min(minZ, p.Z);
            maxX = Math.Max(maxX, p.X);
            maxY = Math.Max(maxY, p.Y);
            maxZ = Math.Max(maxZ, p.Z);
        }
        return minX <= maxX ? new WorldBox(new WorldPoint(minX, minY, minZ), new WorldPoint(maxX, maxY, maxZ)) : null;
    }

    static WorldPoint Gaps(WorldBox a, WorldBox b) =>
        new WorldPoint(
            Gap(a.Min.X, a.Max.X, b.Min.X, b.Max.X),
            Gap(a.Min.Y, a.Max.Y, b.Min.Y, b.Max.Y),
            Gap(a.Min.Z, a.Max.Z, b.Min.Z, b.Max.Z)
        );

    static double Gap(double minA, double maxA, double minB, double maxB) =>
        Math.Max(0, Math.Max(minA - maxB, minB - maxA));

    static double Distance(ObjectMarkingBox box, WorldPoint p)
    {
        double dx = Math.Max(0, Math.Abs(p.X - box.Center.X) - box.Extents.X),
            dy = Math.Max(0, Math.Abs(p.Y - box.Center.Y) - box.Extents.Y),
            dz = Math.Max(0, Math.Abs(p.Z - box.Center.Z) - box.Extents.Z);
        return Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }

    static double Square(WorldPoint a, WorldPoint b) =>
        (a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y) + (a.Z - b.Z) * (a.Z - b.Z);

    static double Size(ObjectMarkingBox box) => 2 * Math.Max(box.Extents.X, Math.Max(box.Extents.Y, box.Extents.Z));

    public const double MarkerSize = 24,
        MarkerMargin = 4;

    public static IReadOnlyList<ScreenRect> MarkerSymbol(bool group) => group ? GroupSymbol : PlusSymbol;

    static readonly IReadOnlyList<ScreenRect> GroupSymbol = Array.AsReadOnly(
            new[]
            {
                new ScreenRect(-5, -5, 10, 2),
                new ScreenRect(-5, 3, 10, 2),
                new ScreenRect(-5, -5, 2, 10),
                new ScreenRect(3, -5, 2, 10),
            }
        ),
        PlusSymbol = Array.AsReadOnly(new[] { new ScreenRect(-5, -1, 10, 2), new ScreenRect(-1, -5, 2, 10) });

    public static ScreenRect VisibleFrame(ScreenRect frame)
    {
        var least = MarkerSize + 2 * MarkerMargin;
        double width = Math.Max(frame.Width, least),
            height = Math.Max(frame.Height, least);
        double x = frame.X + frame.Width / 2 - width / 2,
            y = frame.Y + frame.Height / 2 - height / 2;
        return ScreenRect.FromEdges((float)x, (float)y, (float)(x + width), (float)(y + height));
    }

    public const double LabelGap = 4,
        LabelStack = 2;

    public static ScreenRect LabelUnder(
        ScreenRect marker,
        double width,
        double height,
        ScreenRect screen,
        IReadOnlyList<ScreenRect>? placed
    ) => LabelUnder(marker, width, height, screen, placed, null);

    public static ScreenRect LabelUnder(
        ScreenRect marker,
        double width,
        double height,
        ScreenRect screen,
        IReadOnlyList<ScreenRect>? placed,
        IReadOnlyList<ScreenRect>? blocked
    )
    {
        bool Overlaps(ScreenRect a, ScreenRect b) => a.X < b.Right && b.X < a.Right && a.Y < b.Bottom && b.Y < a.Bottom;
        ScreenRect Box(double left, double top) =>
            ScreenRect.FromEdges((float)left, (float)top, (float)(left + width), (float)(top + height));
        double Clamp(double left) => Math.Max(screen.X, Math.Min(left, screen.Right - width));
        var others = placed ?? Array.Empty<ScreenRect>();
        double PushY(double left, double y, Func<ScreenRect, double> nextY)
        {
            for (var moved = true; moved; )
            {
                moved = false;
                foreach (var other in others)
                    if (Overlaps(Box(left, y), other))
                    {
                        y = nextY(other);
                        moved = true;
                    }
            }
            return y;
        }
        ScreenRect Stack(double left)
        {
            var y = PushY(left, marker.Bottom + LabelGap, other => other.Bottom + LabelStack);
            return y + height <= screen.Bottom ? Box(left, y) : Above(left);
        }
        ScreenRect Above(double left)
        {
            var y = PushY(left, marker.Y - LabelGap - height, other => other.Y - LabelStack - height);
            return Box(left, Math.Max(screen.Y, Math.Min(y, screen.Bottom - height)));
        }
        var centre = Clamp(marker.X + marker.Width / 2 - width / 2);
        var first = Stack(centre);
        if (blocked == null || blocked.Count == 0)
            return first;
        var near = new List<ScreenRect>();
        void Blocking(ScreenRect place)
        {
            foreach (var b in blocked)
                if (Overlaps(place, b) && !near.Contains(b))
                    near.Add(b);
        }
        Blocking(first);
        if (near.Count == 0)
            return first;
        Blocking(Above(centre));
        for (var round = 0; round < LabelRounds; round++)
        {
            var lefts = new List<double> { centre };
            foreach (var b in near)
            {
                lefts.Add(Clamp(b.Right + LabelGap));
                lefts.Add(Clamp(b.X - LabelGap - width));
            }
            ScreenRect? best = null;
            var distance = Double.PositiveInfinity;
            var known = near.Count;
            foreach (var left in lefts)
            foreach (var candidate in new[] { Stack(left), Above(left) })
            {
                var free = true;
                foreach (var b in blocked)
                    if (Overlaps(candidate, b))
                    {
                        free = false;
                        if (!near.Contains(b))
                            near.Add(b);
                    }
                if (!free || others.Any(o => Overlaps(candidate, o)))
                    continue;
                double dx = candidate.X - first.X,
                    dy = candidate.Y - first.Y,
                    d = dx * dx + dy * dy;
                if (d < distance)
                {
                    distance = d;
                    best = candidate;
                }
            }
            if (best.HasValue)
                return best.Value;
            if (near.Count == known)
                break;
        }
        return first;
    }

    public const int LabelRounds = 4;

    static bool Finite(double value) => PlacementMath.IsFinite(value);

    static bool Valid(WorldPoint p) => WorldRibbonGeometry.Valid(p);

    static bool Valid(ClipPoint p) => WorldRibbonGeometry.Valid(p);
}
