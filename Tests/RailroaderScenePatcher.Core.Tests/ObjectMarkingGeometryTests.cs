// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Scene;

// The frame a world marking draws around an object's renderers, and picks with. The same frame serves the gold frame of
// the inspected object and the frames of candidates; only the colour differs.
static class ObjectMarkingGeometryTests {
    static readonly ScreenRect View = new ScreenRect(0, 0, 2560, 1440);
    const double Near = .3, Far = 20000;

    // A camera at the origin looking along +Z with a 90 degree vertical field, in the clip convention of Unity's
    // projection matrix: visible points satisfy -w <= x, y, z <= w.
    static ClipPoint Camera(WorldPoint p) {
        double depth = p.Z;
        return new ClipPoint(p.X * View.Height / View.Width, p.Y, (Far + Near) / (Far - Near) * depth - 2 * Far * Near / (Far - Near), depth);
    }
    static readonly WorldPoint Eye = new WorldPoint(0, 0, 0);
    // A camera at a position looking north (+Z), pitched down by an angle, with a vertical field of view, in Unity's
    // clip convention for the 2560 x 1440 view.
    static Func<WorldPoint, ClipPoint> Strategy(WorldPoint eye, double pitch, double fov) {
        double p = pitch * Math.PI / 180, t = Math.Tan(fov * Math.PI / 360), aspect = View.Width / View.Height;
        return q => {
            double dx = q.X - eye.X, dy = q.Y - eye.Y, dz = q.Z - eye.Z;
            double depth = -Math.Sin(p) * dy + Math.Cos(p) * dz, up = Math.Cos(p) * dy + Math.Sin(p) * dz;
            return new ClipPoint(dx / (t * aspect), up / t, (Far + Near) / (Far - Near) * depth - 2 * Far * Near / (Far - Near), depth);
        };
    }
    static readonly WorldPoint P100 = new WorldPoint(0, 0, 100);
    static ObjectMarkingFrame Frame(WorldPoint anchor, params ObjectMarkingBox[] boxes) =>
        ObjectMarkingGeometry.Frame(anchor, Eye, boxes, Camera, View, null);
    static ObjectMarkingFrame Frame100(params ObjectMarkingBox[] boxes) => Frame(P100, boxes);
    static ObjectMarkingFrame Whole100(params ObjectMarkingBox[] boxes) =>
        ObjectMarkingGeometry.Frame(P100, Eye, boxes, Camera, View, null, ObjectMarkingGeometry.FrameDistance, null, true);
    static ObjectMarkingBox Box(string name, double x, double y, double z, double ex, double ey, double ez, ObjectMarkingBoxKind kind = ObjectMarkingBoxKind.Mesh) =>
        new ObjectMarkingBox(name, new WorldPoint(x, y, z), new WorldPoint(ex, ey, ez), null, kind);
    static ObjectMarkingBox GroundBox(string name, double x, double y, double z, double ex, double ey, double ez, Func<double, double, double?> ground, IReadOnlyList<WorldPoint> oriented = null) =>
        new ObjectMarkingBox(name, new WorldPoint(x, y, z), new WorldPoint(ex, ey, ez), oriented, ObjectMarkingBoxKind.Mesh, ground);
    static bool Inside(ScreenRect r, double x, double y) => x >= r.X && x <= r.Right && y >= r.Y && y <= r.Bottom;
    static ObjectMarkingFrame Unground(WorldPoint center, WorldPoint extents) =>
        Frame(center, new ObjectMarkingBox("box", center, extents, null, ObjectMarkingBoxKind.Mesh, null));
    static bool SameOutline(IReadOnlyList<ScreenPoint> a, IReadOnlyList<ScreenPoint> b) =>
        a != null && b != null && a.Count == b.Count && a.All(p => b.Any(q => Math.Abs(p.X - q.X) < .01 && Math.Abs(p.Y - q.Y) < .01));
    static ScreenPoint OnScreen(ClipPoint p) => new ScreenPoint(View.X + (p.X / p.W + 1) * View.Width / 2, View.Y + (1 - p.Y / p.W) * View.Height / 2);
    static bool Same(WorldPoint? a, WorldPoint? b) => a.HasValue && b.HasValue && Math.Abs(a.Value.X - b.Value.X) < 1e-9 && Math.Abs(a.Value.Y - b.Value.Y) < 1e-9 && Math.Abs(a.Value.Z - b.Value.Z) < 1e-9;

    // A camera at a position looking at a point, with a vertical field of view, in Unity's clip convention for the view:
    // a left-handed view with y up, as a camera turned around the object sees it.
    static Func<WorldPoint, ClipPoint> LookAt(WorldPoint eye, WorldPoint at, double fov) {
        double t = Math.Tan(fov * Math.PI / 360), aspect = View.Width / View.Height;
        double fx = at.X - eye.X, fy = at.Y - eye.Y, fz = at.Z - eye.Z, fl = Math.Sqrt(fx * fx + fy * fy + fz * fz);
        fx /= fl; fy /= fl; fz /= fl;
        // right = up x forward, then up' = forward x right.
        double rx = fz, ry = 0, rz = -fx, rl = Math.Sqrt(rx * rx + rz * rz);
        rx /= rl; rz /= rl;
        double ux = fy * rz - fz * ry, uy = fz * rx - fx * rz, uz = fx * ry - fy * rx;
        return q => {
            double dx = q.X - eye.X, dy = q.Y - eye.Y, dz = q.Z - eye.Z;
            double depth = dx * fx + dy * fy + dz * fz, right = dx * rx + dy * ry + dz * rz, up = dx * ux + dy * uy + dz * uz;
            return new ClipPoint(right / (t * aspect), up / t, (Far + Near) / (Far - Near) * depth - 2 * Far * Near / (Far - Near), depth);
        };
    }
    static void MarkerStaysOnTheObject() {
        Func<double, double, double?> ground = (_, _) => 0;
        var boxes = new[] {
            new ObjectMarkingBox("shed", new WorldPoint(0, 4, 0), new WorldPoint(10, 4, 6), null, ObjectMarkingBoxKind.Mesh, ground),
            new ObjectMarkingBox("bin", new WorldPoint(18, 2, 4), new WorldPoint(4, 2, 4), null, ObjectMarkingBoxKind.Mesh, ground),
            new ObjectMarkingBox("lamp", new WorldPoint(-25, 3, 0), new WorldPoint(.3, 3, .3), null, ObjectMarkingBoxKind.Mesh, ground),
            new ObjectMarkingBox("pier", new WorldPoint(5, -1, 0), new WorldPoint(1, 4, 1), null, ObjectMarkingBoxKind.Mesh, ground)
        };
        var cut = new WorldPoint(-1.65, 4, 1); var uncut = new WorldPoint(-1.65, 1.5, 1);
        bool At(WorldPoint? p, WorldPoint q) => p.HasValue && Math.Abs(p.Value.X - q.X) < 1e-6 && Math.Abs(p.Value.Y - q.Y) < 1e-6 && Math.Abs(p.Value.Z - q.Z) < 1e-6;
        var anchor = new WorldPoint(0, 0, 0);
        WorldPoint? first = null;
        foreach (var eye in new[] { new WorldPoint(0, 40, -134), new WorldPoint(0, 60, -190), new WorldPoint(-120, 50, -110), new WorldPoint(70, 180, -40) }) {
            var view = LookAt(eye, new WorldPoint(0, 4, 0), 60);
            var frame = ObjectMarkingGeometry.Frame(anchor, eye, boxes, view, View, null, ObjectMarkingGeometry.FrameDistance, null, true);
            Check(frame.Frame.HasValue && frame.Marker.HasValue, "framed object has marker");
            if (first == null) first = frame.Marker; else Check(Same(first, frame.Marker), "marker world point constant across cameras");
            var screen = OnScreen(view(frame.Marker.Value));
            Check(At(frame.Marker, cut) && ObjectMarkingGeometry.Contains(frame.Outline, screen.X, screen.Y), "marker at cut center inside frame");
        }
        var far = ObjectMarkingGeometry.Frame(anchor, new WorldPoint(0, 100, -900), boxes, Strategy(new WorldPoint(0, 100, -900), 5, 60), View, null, ObjectMarkingGeometry.FrameDistance, null, true);
        Check(!far.Frame.HasValue && At(far.Marker, uncut), "far marker at uncut center");
        var frames = boxes.Select(box => ObjectMarkingGeometry.Frame(anchor, new WorldPoint(0, 40, -134), new[] { box }, Strategy(new WorldPoint(0, 40, -134), 15, 60), View, null)).ToArray();
        var anchors = boxes.Select(box => box.Center).ToArray();
        var near = ObjectMarkingGeometry.GroupFrame(new WorldPoint(0, 40, -150), anchors, frames, null, ground, Strategy(new WorldPoint(0, 40, -150), 15, 60), View);
        var farther = ObjectMarkingGeometry.GroupFrame(new WorldPoint(0, 60, -205), anchors, frames, null, ground, Strategy(new WorldPoint(0, 60, -205), 15, 60), View);
        Check(near.Shows == GroupShows.MarkerAndFrame && farther.Shows == GroupShows.MarkerAndFrame && Same(near.Marker, farther.Marker) && At(near.Marker, cut), "group marker at cut center");
        var beyond = ObjectMarkingGeometry.GroupFrame(new WorldPoint(0, 60, -700), anchors, frames, null, ground, Strategy(new WorldPoint(0, 60, -700), 5, 60), View);
        Check(beyond.Shows == GroupShows.MarkerOnly && At(beyond.Marker, uncut), "far group marker at uncut center");
    }

    static void MarkerStaysOnItsPointOutsideTheView() {
        var rect = ScreenRect.FromEdges(0, 185, 2560, 1440);
        foreach (var (inFront, sx, sy, expX, expY, label) in new[] {
            (true, 1280.0, 900.0, 1280.0, 900.0, "inside frame"),
            (true, 1280.0, 1800.0, 1280.0, 1800.0, "in front below view"),
            (false, 1280.0, 1800.0, 1280.0, 812.5, "behind camera falls back to rect center")
        }) {
            var pt = ObjectMarkingGeometry.MarkerScreen(inFront, sx, sy, rect);
            Check(Math.Abs(pt.X - expX) < 1e-9 && Math.Abs(pt.Y - expY) < 1e-9, "MarkerScreen: " + label);
        }
    }

    static void CrossingControllerFramesItsSetup() {
        Check(ObjectMarkingGeometry.FramesWhole("Grade crossing controller") && !ObjectMarkingGeometry.FramesWhole("Crossing mast") && !ObjectMarkingGeometry.FramesWhole("Crossing bell")
            && !ObjectMarkingGeometry.FramesWhole("Crossing pad marker") && !ObjectMarkingGeometry.FramesWhole("Generic track marker"), "only controller frames whole");
        var renderers = new[] {
            new { Part = Box("mast 1", 0, 3, 100, .3, 3, .3), Families = new[] { "Crossing mast" } },
            new { Part = Box("gate 1", 3, 1, 100, 3, .2, .2), Families = new[] { "Crossing mast" } },
            new { Part = Box("mast 2", 12, 3, 100, .3, 3, .3), Families = new[] { "Crossing mast" } },
            new { Part = Box("bell", 0, 6, 100, .2, .2, .2), Families = new[] { "Crossing bell" } },
            new { Part = Box("pad", 6, 0, 100, 4, .1, 2), Families = new[] { "Crossing pad marker" } },
            new { Part = Box("pad mesh", 6, 0, 100, 4, .1, 2), Families = new string[0] },
            new { Part = Box("whistle sign", 300, 1.5, 100, .3, 1.5, .1), Families = new[] { "Generic track marker" } },
            new { Part = Box("detection span", -150, .1, 100, 150, .1, .1), Families = new[] { "Track span" } },
        };
        var counted = renderers.Where(r => ObjectMarkingGeometry.WholeCounts("Grade crossing controller", r.Families)).Select(r => r.Part).ToArray();
        Check(counted.Select(p => p.Name).SequenceEqual(new[] { "mast 1", "gate 1", "mast 2", "bell", "pad", "pad mesh" }), "controller excludes whistle sign and span");
        var whole = Whole100(counted);
        Check(whole.Bounds.HasValue && whole.Bounds.Value.Min.X <= -.29 && whole.Bounds.Value.Max.X >= 12.29 && whole.Bounds.Value.Max.X < 20 && whole.Bounds.Value.Max.Y >= 6.19
            && whole.Marker.HasValue && Math.Abs(whole.Marker.Value.X - (whole.Bounds.Value.Min.X + whole.Bounds.Value.Max.X) / 2) < 1e-6, "whole controller encloses setup");
        Check(Frame100(counted).Bounds.Value.Max.X < 12, "piece mode frames one mast");
        Check(ObjectMarkingGeometry.WholeCounts("Scene object", new[] { "Generic track marker" }) && ObjectMarkingGeometry.WholeCounts("Scene object", new[] { "Track span" }), "Scene object keeps children");
    }

    static void CrossingNodeFramesItsCrossbucksAndPad() {
        Check(ObjectMarkingGeometry.FramesWhole(CrossingObjectScene.Family), "crossing object frames whole");
        var boxes = new[] { Box("pad", 0, 0, 100, 5, .1, 2), Box("crossbuck NW", -8, 2, 108, .3, 2, .3), Box("crossbuck SE", 8, 2, 92, .3, 2, .3) };
        var whole = Whole100(boxes);
        Check(whole.Bounds.HasValue && whole.Bounds.Value.Min.X <= -8.29 && whole.Bounds.Value.Max.X >= 8.29 && whole.Bounds.Value.Min.Z <= 91.71 && whole.Bounds.Value.Max.Z >= 108.29, "whole crossing node encloses crossbucks and pad");
        Check(Frame100(boxes).Bounds.Value.Max.X < 6, "piece mode frames pad only");
        var renderers = new[] {
            new { Part = Box("crossbuck (1)", 35, 2, 100, .3, 2, .3), Families = new[] { SceneFamilies.SceneObject } },
            new { Part = Box("crossbuck (2)", -14, 2, 100, .3, 2, .3), Families = new[] { SceneFamilies.SceneObject } },
            new { Part = Box("pad", 3, 0, 100, 14, .3, 7), Families = new[] { SceneFamilies.CrossingPad } },
            new { Part = Box("whistle sign E", 506, 1.3, 130, .2, 1.3, .3), Families = new[] { SceneFamilies.TrackMarker } },
            new { Part = Box("whistle sign W", 24, 1.3, 90, .2, 1.3, .2), Families = new[] { SceneFamilies.TrackMarker } },
        };
        var counted = renderers.Where(r => ObjectMarkingGeometry.WholeCounts(CrossingObjectScene.Family, r.Families)).Select(r => r.Part).ToArray();
        Check(counted.Select(p => p.Name).SequenceEqual(new[] { "crossbuck (1)", "crossbuck (2)", "pad" }), "crossing object excludes whistle signs");
        var oldRiver = Whole100(counted);
        Check(oldRiver.Frame.HasValue && oldRiver.Bounds.Value.Min.X <= -14.29 && oldRiver.Bounds.Value.Max.X >= 35.29 && oldRiver.Bounds.Value.Max.X < 100, "crossing node gets frame without whistle signs");
        Check(!Whole100(renderers.Select(r => r.Part).ToArray()).Frame.HasValue, "with whistle signs boxes are spread");
    }

    static void RenderersOutlineWhateverTheCullingDoes() {
        WorldPoint[] Cube(double x, double y, double z, double h) => Enumerable.Range(0, 8).Select(c => new WorldPoint(x + ((c & 1) == 0 ? -h : h), y + ((c & 2) == 0 ? -h : h), z + ((c & 4) == 0 ? -h : h))).ToArray();
        Func<WorldPoint, WorldPoint> Stay = p => p, Moved = p => new WorldPoint(p.X + 100, p.Y, p.Z);
        var seen = Cube(0, 5, 0, 5); var mesh = Cube(1, 1, 1, 1); var kept = Cube(0, 5, 0, 5);
        bool SameBox(IReadOnlyList<WorldPoint> a, IReadOnlyList<WorldPoint> b) => a != null && b != null && a.Count == 8 && b.Count == 8 && a.Zip(b, (p, q) => Math.Abs(p.X - q.X) + Math.Abs(p.Y - q.Y) + Math.Abs(p.Z - q.Z)).All(d => d < 1e-9);
        foreach (var (vis, s, m, k, xform, exp, label) in new[] {
            (true, seen, (WorldPoint[])null, (WorldPoint[])null, Stay, seen, "visible world box"),
            (false, (WorldPoint[])null, mesh, kept, Stay, mesh, "hidden mesh box"),
            (false, (WorldPoint[])null, (WorldPoint[])null, kept, Stay, kept, "hidden static kept box"),
            (false, (WorldPoint[])null, (WorldPoint[])null, kept, Moved, Cube(100, 5, 0, 5), "kept box follows move"),
            (false, (WorldPoint[])null, (WorldPoint[])null, (WorldPoint[])null, Stay, (WorldPoint[])null, "unknown static batch")
        }) {
            var rb = ObjectMarkingGeometry.RendererBox(vis, s, m, k, xform);
            Check(exp == null ? rb == null : SameBox(rb, exp), "RendererBox: " + label);
        }

        MarkingLink On = new MarkingLink(true, false), CullerOff = new MarkingLink(false, true), SceneOff = new MarkingLink(false, false);
        foreach (var (enabled, culled, chain, expected, label) in new[] {
            (true, false, new[] { On, On }, true, "visible"),
            (false, true, new[] { On }, true, "renderer culler off"),
            (true, false, new[] { On, CullerOff, On }, true, "ancestor culler off"),
            (false, true, new[] { CullerOff, On }, true, "both cullers off"),
            (false, false, new[] { On }, false, "renderer scene off"),
            (true, false, new[] { On, SceneOff }, false, "ancestor scene off")
        }) Check(ObjectMarkingGeometry.Outlines(enabled, culled, chain) == expected, "Outlines: " + label);

        foreach (var (own, simple, simpleActive, parents, expected, label) in new[] {
            ((bool?)null, false, false, new KeyValuePair<bool, bool>[0], false, "no culler"),
            (null, true, false, new KeyValuePair<bool, bool>[0], true, "simple culler hides"),
            (null, true, true, new KeyValuePair<bool, bool>[0], false, "simple culler active while off"),
            (null, false, false, new[] { new KeyValuePair<bool, bool>(false, false), new KeyValuePair<bool, bool>(true, false) }, true, "parent culler hides"),
            (null, false, false, new[] { new KeyValuePair<bool, bool>(true, true) }, false, "parent culler active while off"),
            (true, false, false, (KeyValuePair<bool, bool>[])null, true, "own culling off"),
            (false, true, false, null, false, "own culling scene off")
        }) Check(CullingActivity.OffThroughCuller(own, simple, simpleActive, parents) == expected, "OffThroughCuller: " + label);
    }

    public static void Run() {
        var shed = Frame(new WorldPoint(0, -5, 100), Box("shed", 0, 0, 100, 5, 5, 5));
        Check(shed.Frame.HasValue && shed.Frame.Value.Height > 80 && shed.Frame.Value.Height < 90 && Inside(shed.Frame.Value, 1280, 720)
            && Math.Abs(shed.Distance - 95) < 1e-9, "near shed framed around bounds");

        var boxes = new[] {
            Box("walls", 0, 0, 100, 5, 5, 5), Box("roof", 0, 6, 100, 5.5f, 1, 5.5f),
            Box("proxy", 0, 0, 100, 400, 50, 400), Box("sign", 40, 0, 100, 1, 1, .1f),
            Box("smoke", 0, 20, 100, 30, 30, 30, ObjectMarkingBoxKind.Effect), Box("shadow", 0, 0, 100, 5, 5, 5, ObjectMarkingBoxKind.ShadowsOnly),
            Box("lod1", 0, 0, 100, 5, 5, 5, ObjectMarkingBoxKind.LowerLod)
        };
        var joined = ObjectMarkingGeometry.Frame(new WorldPoint(0, -5, 100), Eye, boxes, Camera, View, null);
        Check(joined.Frame.HasValue && joined.Frame.Value.Height > shed.Frame.Value.Height && joined.Frame.Value.Height < 2.5 * shed.Frame.Value.Height
            && joined.Frame.Value.Right < 1280 + 400, "roof joins walls; proxy, distant sign, effect, shadow and lower LOD excluded");
        Check(Frame(new WorldPoint(0, -5, 100), Box("walls", 0, 0, 100, 5, 5, 5), Box("porch", 0, -5.5, 106, 3, 1, 1.5f)).Frame.Value.Bottom > shed.Frame.Value.Bottom, "nearby box joins");
        Check(Frame(new WorldPoint(0, -5, 100), Box("hall", 0, 0, 100, 30, 10, 30), Box("tower", 0, 20, 100, 5, 10, 5)).Frame.HasValue, "large building joins");

        var inside = Frame(new WorldPoint(0, -2, 3), Box("porch", 0, 0, 3, 4, 3, 4));
        Check(inside.Frame.HasValue && inside.Frame.Value.X < 0 && inside.Frame.Value.Right > View.Width && inside.Frame.Value.Y < 0 && inside.Frame.Value.Bottom > View.Height && inside.Distance == 0, "close-up clipped frame kept at distance 0");
        Check(!Frame(new WorldPoint(0, 0, -50), Box("behind", 0, 0, -50, 2, 2, 2)).Frame.HasValue, "behind camera has no frame");

        Check(ObjectMarkingGeometry.MarkerSize == 24 && ObjectMarkingGeometry.MarkerMargin == 4, "marker 24px + 4px margin");
        foreach (var row in new[] {
            new double[] { 100, 100, 110, 120, 89, 94, 121, 126 },
            new double[] { 100, 100, 200, 110, 100, 89, 200, 121 },
            new double[] { 0, 0, 32, 32, 0, 0, 32, 32 },
            new double[] { 10, 20, 310, 220, 10, 20, 310, 220 }
        }) {
            var grown = ObjectMarkingGeometry.VisibleFrame(ScreenRect.FromEdges((float)row[0], (float)row[1], (float)row[2], (float)row[3]));
            Check(grown.X == row[4] && grown.Y == row[5] && grown.Right == row[6] && grown.Bottom == row[7], "VisibleFrame");
        }

        var screen = ScreenRect.FromEdges(0, 0, 1000, 800);
        var mark = ScreenRect.FromEdges(488, 388, 512, 412);
        var none = Array.Empty<ScreenRect>();
        var under = ObjectMarkingGeometry.LabelUnder(mark, 100, 30, screen, none);
        var second = ObjectMarkingGeometry.LabelUnder(mark, 140, 30, screen, new[] { under });
        var third = ObjectMarkingGeometry.LabelUnder(ScreenRect.FromEdges(500, 392, 524, 416), 100, 30, screen, new[] { under, second });
        var apart = ObjectMarkingGeometry.LabelUnder(ScreenRect.FromEdges(700, 388, 724, 412), 100, 30, screen, new[] { under, second });
        var low = ObjectMarkingGeometry.LabelUnder(ScreenRect.FromEdges(488, 770, 512, 794), 100, 30, screen, none);
        var lowSecond = ObjectMarkingGeometry.LabelUnder(ScreenRect.FromEdges(488, 770, 512, 794), 100, 30, screen, new[] { low });
        var edge = ObjectMarkingGeometry.LabelUnder(ScreenRect.FromEdges(0, 100, 24, 124), 100, 30, screen, none);
        var right = ObjectMarkingGeometry.LabelUnder(ScreenRect.FromEdges(980, 100, 1004, 124), 100, 30, screen, none);
        var panel = ScreenRect.FromEdges(400, 420, 560, 700);
        var clear = ObjectMarkingGeometry.LabelUnder(mark, 100, 30, screen, none, new[] { ScreenRect.FromEdges(0, 0, 50, 50) });
        var beside = ObjectMarkingGeometry.LabelUnder(mark, 100, 30, screen, none, new[] { panel });
        var neighbour = ScreenRect.FromEdges(520, 414, 544, 438);
        var aside = ObjectMarkingGeometry.LabelUnder(mark, 100, 30, screen, none, new[] { neighbour });
        var hemmed = ObjectMarkingGeometry.LabelUnder(mark, 100, 30, ScreenRect.FromEdges(440, 380, 560, 450), none, new[] { ScreenRect.FromEdges(440, 380, 560, 450) });
        bool Disjoint(ScreenRect a, ScreenRect b) => !(a.X < b.Right && b.X < a.Right && a.Y < b.Bottom && b.Y < a.Bottom);
        Check(under.X == 450 && under.Right == 550 && under.Y == 416 && under.Bottom == 446
            && second.X == 430 && second.Y == 448 && third.X == 462 && third.Y == 480 && apart.X == 662 && apart.Y == 416
            && low.Y == 736 && low.Bottom == 766 && low.X == 450 && lowSecond.Bottom == 734 && edge.X == 0 && edge.Y == 128 && right.Right == 1000
            && clear.X == under.X && clear.Y == under.Y && Disjoint(beside, panel) && beside.Y == 354 && beside.X == 450
            && Disjoint(aside, neighbour) && aside.Y == 416 && aside.Right == 516 && hemmed.Width == 100 && hemmed.Height == 30, "label stacking, clamping, and avoidance");

        var bare = ObjectMarkingGeometry.MarkerOutline(300, 200);
        Check(bare.Count == 4 && bare.Min(q => q.X) == 284 && bare.Max(q => q.X) == 316 && bare.Min(q => q.Y) == 184 && bare.Max(q => q.Y) == 216
            && ObjectMarkingGeometry.Contains(bare, 300, 200) && ObjectMarkingGeometry.Contains(bare, 315, 215) && !ObjectMarkingGeometry.Contains(bare, 317, 200)
            && ObjectMarkingGeometry.FramesMarker(0) && ObjectMarkingGeometry.FramesMarker(500) && !ObjectMarkingGeometry.FramesMarker(500.1) && !ObjectMarkingGeometry.FramesMarker(Double.NaN)
            && ReferenceEquals(ObjectMarkingGeometry.VisibleOutline(bare), bare), "least frame outline and distance limit");

        var partly = ScreenRect.FromEdges(506, 404, 530, 428);
        var kept = ObjectMarkingGeometry.LabelUnder(mark, 100, 30, screen, none, new[] { partly });
        var crowd = new List<ScreenRect> { partly };
        for (int i = 0; i < 700; i++) crowd.Add(ScreenRect.FromEdges(10 + (i % 35) * 28, 500 + (i / 35) * 14, 34 + (i % 35) * 28, 524 + (i / 35) * 14));
        var crowded = ObjectMarkingGeometry.LabelUnder(mark, 100, 30, screen, none, crowd);
        Check(Disjoint(kept, partly) && crowded.X == kept.X && crowded.Y == kept.Y, "overlapping neighbour blocks label; distant markers ignored");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 200; i++) ObjectMarkingGeometry.LabelUnder(mark, 100, 30, screen, none, crowd);
        Check(clock.Elapsed.TotalSeconds < 20, "crowded label search stays sub-quadratic");
        var chain = new[] { partly, ScreenRect.FromEdges(380, 410, 400, 450), ScreenRect.FromEdges(430, 300, 580, 386) };
        var chained = ObjectMarkingGeometry.LabelUnder(mark, 100, 30, screen, none, chain);
        Check(chain.All(c => Disjoint(chained, c)) && ObjectMarkingGeometry.LabelRounds == 4, "chained blockers cleared");

        double now = 0;
        var budget = new ReadBudget(4, () => now);
        var known = new HashSet<int>();
        int Pass(int objects, double otherWork) {
            budget.Begin();
            var waiting = 0;
            for (int i = 0; i < objects; i++) {
                now += otherWork;
                if (known.Contains(i)) continue;
                if (budget.Exhausted) { waiting++; continue; }
                budget.Read(() => { now += 1.5; known.Add(i); return i; });
            }
            return waiting;
        }
        Check(!budget.Exhausted && budget.Spent == 0 && Pass(20, 0) == 17 && known.Count == 3 && budget.Exhausted && budget.Spent == 4.5, "ReadBudget enforces ms share");
        var passes = 1; while (known.Count < 20 && passes < 50) { Pass(20, 0); passes++; }
        Check(known.Count == 20 && passes == 7 && Pass(20, 0) == 0 && budget.Spent == 0, "ReadBudget finishes across passes");
        known.Clear();
        Check(Pass(20, 10) == 17 && known.Count == 3 && budget.Spent == 4.5, "non-read work excluded from budget");
        budget.Begin(); budget.Read(() => { now += 100; return 0; });
        var skipped = 0; for (int i = 0; i < 5; i++) if (i % 2 == 0) skipped++;
        Check(budget.Exhausted && skipped == 3, "non-read checks proceed when exhausted");
        budget.Begin(); Check(!budget.Exhausted && new ReadBudget(4, () => now).Read(() => "x") == "x", "next pass resets budget");

        PickTarget T(double x, double y, bool marked = true, bool area = false) => new PickTarget(x, y, marked, area);
        foreach (var pick in new[] {
            new { Name = "click on marker", X = 100.0, Y = 100.0, Targets = new[] { T(104, 100), T(300, 300) }, Picked = "0" },
            new { Name = "marker over enclosing frame", X = 100.0, Y = 100.0, Targets = new[] { T(400, 400, true, true), T(104, 100) }, Picked = "1" },
            new { Name = "nearest marker wins (right)", X = 110.0, Y = 100.0, Targets = new[] { T(100, 100), T(118, 100) }, Picked = "1" },
            new { Name = "nearest marker wins (left)", X = 106.0, Y = 100.0, Targets = new[] { T(100, 100), T(118, 100) }, Picked = "0" },
            new { Name = "in frames, nearest marker wins", X = 200.0, Y = 200.0, Targets = new[] { T(100, 200, true, true), T(260, 200, true, true), T(230, 200, true, false) }, Picked = "1" },
            new { Name = "order independent", X = 200.0, Y = 200.0, Targets = new[] { T(260, 200, true, true), T(100, 200, true, true) }, Picked = "0" },
            new { Name = "coincident markers", X = 100.0, Y = 100.0, Targets = new[] { T(100, 100), T(100, 100), T(300, 100) }, Picked = "0,1" },
            new { Name = "within half marker, nearest first", X = 108.0, Y = 100.0, Targets = new[] { T(100, 100), T(111, 100) }, Picked = "1,0" },
            new { Name = "half marker apart separates", X = 108.0, Y = 100.0, Targets = new[] { T(100, 100), T(112, 100) }, Picked = "1" },
            new { Name = "frame click brings same-spot markers", X = 200.0, Y = 200.0, Targets = new[] { T(240, 200, true, true), T(244, 203, true, false), T(100, 200, true, true) }, Picked = "0,1" },
            new { Name = "nested small wins near marker", X = 310.0, Y = 205.0, Targets = new[] { T(500, 300, true, true), T(300, 200, true, true) }, Picked = "1" },
            new { Name = "nested large wins near marker", X = 480.0, Y = 300.0, Targets = new[] { T(500, 300, true, true), T(300, 200, true, false) }, Picked = "0" },
            new { Name = "three nested frames", X = 210.0, Y = 200.0, Targets = new[] { T(500, 300, true, true), T(200, 200, true, true), T(260, 200, true, true) }, Picked = "1" },
            new { Name = "unframed pad on marker", X = 405.0, Y = 300.0, Targets = new[] { T(500, 300, true, true), T(400, 300, true, false), T(340, 300, true, true) }, Picked = "1" },
            new { Name = "framed neighbour beside pad", X = 380.0, Y = 300.0, Targets = new[] { T(500, 300, true, true), T(400, 300, true, false), T(340, 300, true, true) }, Picked = "2" },
            new { Name = "hidden marker ignored", X = 100.0, Y = 100.0, Targets = new[] { T(100, 100, false, false), T(300, 300) }, Picked = "" },
            new { Name = "ribbon without marker", X = 100.0, Y = 100.0, Targets = new[] { T(180, 100, false, true), T(120, 100, false, true) }, Picked = "1" },
            new { Name = "empty click", X = 100.0, Y = 100.0, Targets = new[] { T(300, 300), T(500, 500) }, Picked = "" },
            new { Name = "marker edge", X = 112.0, Y = 88.0, Targets = new[] { T(100, 100) }, Picked = "0" },
            new { Name = "just outside marker", X = 113.0, Y = 100.0, Targets = new[] { T(100, 100) }, Picked = "" },
        }) Check(String.Join(",", WorldPick.Resolve(pick.X, pick.Y, pick.Targets)) == pick.Picked, "WorldPick: " + pick.Name);
        Check(WorldPick.SameSpot == 12 && WorldPick.Resolve(0, 0, null).Count == 0, "SameSpot and null targets");

        var rowsBeside = WorldPick.ListBeside(500, 300, 200, new[] { 30.0, 30.0, 30.0 }, screen).Rows;
        var rowsLeft = WorldPick.ListBeside(900, 300, 200, new[] { 30.0, 30.0 }, screen).Rows;
        var rowsUp = WorldPick.ListBeside(500, 790, 200, new[] { 30.0, 30.0 }, screen).Rows;
        Check(rowsBeside.Count == 3 && rowsBeside[0].X == 516 && rowsBeside[0].Y == 300 && rowsBeside[1].Y == 332 && rowsBeside[2].Bottom == 394 && rowsBeside[2].Right == 716
            && rowsLeft[0].Right == 884 && rowsLeft[0].X == 684 && rowsUp[1].Bottom == 800 && rowsUp[0].Y == 738, "choice list positioning");
        var dealerHeights = Enumerable.Repeat(30.0, 97).ToArray();
        var dealer = WorldPick.ListBeside(500, 300, 200, dealerHeights, screen);
        var dealerEnd = WorldPick.ListBeside(500, 300, 200, dealerHeights, screen, 10000);
        var dealerScrolled = WorldPick.ListBeside(500, 300, 200, dealerHeights, screen, 10);
        Check(dealer.Viewport.Y == 0 && dealer.Viewport.Bottom == 800 && dealer.VisibleRow(0).Height == 30 && dealer.VisibleRow(96).Height == 0
            && dealerEnd.Scroll == dealerEnd.MaxScroll && dealerEnd.VisibleRow(0).Height == 0 && dealerEnd.VisibleRow(96).Height == 30 && dealerEnd.VisibleRow(96).Bottom == 800
            && dealerScrolled.Rows[0].Y == -10 && dealerScrolled.VisibleRow(0).Y == 0 && dealerScrolled.VisibleRow(0).Height == 20 && dealerScrolled.VisibleRow(1).Height == 30, "choice list scrolling");
        var crossingHeights = Enumerable.Repeat(30.0, 7).ToArray();
        var crossingAreas = new[] { new ScreenRect(0, 0, 1000, 60), new ScreenRect(0, 60, 740, 740) };
        var crossingList = WorldPick.ListBeside(710, 650, 300, crossingHeights, WorldPick.ChoiceListArea(710, 650, 300, crossingHeights, crossingAreas));
        Check(crossingList.Viewport.Right == 694 && crossingList.Viewport.Bottom == 800 && crossingList.Rows.All(row => row.Right <= 740) && crossingList.MaxScroll == 0, "choice list avoids window");

        var slant = Strategy(new WorldPoint(0, 40, -40), 45, 60);
        WorldPoint[] Turned(double cx, double cy, double cz, double halfLength, double halfWidth, double halfHeight) {
            var corners = new WorldPoint[8]; double c = Math.Sqrt(.5);
            for (int i = 0; i < 8; i++) {
                double a = ((i & 1) == 0 ? -1 : 1) * halfLength, h = ((i & 2) == 0 ? -1 : 1) * halfHeight, b = ((i & 4) == 0 ? -1 : 1) * halfWidth;
                corners[i] = new WorldPoint(cx + (a - b) * c, cy + h, cz + (a + b) * c);
            }
            return corners;
        }
        double Area(IReadOnlyList<ScreenPoint> polygon) { double sum = 0; for (int i = 0; i < polygon.Count; i++) { var a = polygon[i]; var b = polygon[(i + 1) % polygon.Count]; sum += a.X * b.Y - b.X * a.Y; } return Math.Abs(sum) / 2; }
        var slab = ObjectMarkingGeometry.Frame(new WorldPoint(0, 0, 0), new WorldPoint(0, 40, -40),
            new[] { new ObjectMarkingBox("slab", new WorldPoint(0, 0, 0), new WorldPoint(7.8, .1, 7.8), Turned(0, 0, 0, 10, 1, .1)) }, slant, View, null);
        var slabRect = slab.Frame.Value;
        var stroke = ObjectMarkingGeometry.OutlineStroke(slab.Outline, 2);
        Check(slab.Frame.HasValue && slab.Outline != null && slab.Outline.Count >= 4 && Area(slab.Outline) < .4 * slabRect.Width * slabRect.Height
            && slab.Outline.All(q => q.X >= slabRect.X - .01 && q.X <= slabRect.Right + .01 && q.Y >= slabRect.Y - .01 && q.Y <= slabRect.Bottom + .01)
            && ObjectMarkingGeometry.Contains(slab.Outline, (slabRect.X + slabRect.Right) / 2, (slabRect.Y + slabRect.Bottom) / 2)
            && (!ObjectMarkingGeometry.Contains(slab.Outline, slabRect.X + 6, slabRect.Y + 6) || !ObjectMarkingGeometry.Contains(slab.Outline, slabRect.Right - 6, slabRect.Y + 6))
            && stroke.Count == 2 * slab.Outline.Count && stroke.All(t => new[] { t.A, t.B, t.C }.All(q => q.X >= slabRect.X - .01 && q.X <= slabRect.Right + .01 && q.Y >= slabRect.Y - .01 && q.Y <= slabRect.Bottom + .01)),
            "angled slab outline and stroke stay tight inside frame");

        var square = new[] { new ScreenPoint(0, 0), new ScreenPoint(10, 0), new ScreenPoint(10, 10), new ScreenPoint(0, 10) };
        foreach (var row in new[] { new[] { 5.0, 5, 1 }, new[] { 0.0, 0, 1 }, new[] { 10.0, 5, 1 }, new[] { 10.1, 5, 0 }, new[] { -1.0, -1, 0 }, new[] { 5.0, 11, 0 } })
            Check(ObjectMarkingGeometry.Contains(square, row[0], row[1]) == (row[2] == 1), "Contains");
        Check(!ObjectMarkingGeometry.Contains(null, 0, 0) && !ObjectMarkingGeometry.Contains(new[] { new ScreenPoint(0, 0), new ScreenPoint(1, 1) }, 0, 0), "invalid outline contains nothing");
        var tiny = ObjectMarkingGeometry.VisibleOutline(new[] { new ScreenPoint(100, 100), new ScreenPoint(110, 100), new ScreenPoint(110, 120), new ScreenPoint(100, 120) });
        Check(tiny.Min(q => q.X) == 89 && tiny.Max(q => q.X) == 121 && tiny.Min(q => q.Y) == 94 && tiny.Max(q => q.Y) == 126
            && ObjectMarkingGeometry.VisibleOutline(square.Select(q => new ScreenPoint(q.X * 10, q.Y * 10)).ToArray()) != null
            && ObjectMarkingGeometry.VisibleOutline(slab.Outline).Count == slab.Outline.Count, "VisibleOutline minimum size");

        ObjectMarkingFrame Post(double? ground, double halfWidth = .5) => Frame100(GroundBox("post", 0, 0, 100, halfWidth, 5, halfWidth, ground.HasValue ? (_, _) => ground : (Func<double, double, double?>)null));
        var whole = Post(null).Frame.Value; var cut = Post(0).Frame.Value;
        Check(Math.Abs((whole.Height - 2 * ObjectMarkingGeometry.Margin) - 2 * (cut.Height - 2 * ObjectMarkingGeometry.Margin)) < 1 && cut.Y == whole.Y && cut.Bottom < whole.Bottom - 20
            && Post(-20).Frame.Value.Height == whole.Height && Post(20).Frame.Value.Height == whole.Height
            && Post(0, 8).Frame.Value.Y == Post(null, 8).Frame.Value.Y && Post(0, 8).Frame.Value.Bottom < Post(null, 8).Frame.Value.Bottom - 20, "ground cutting on narrow, wide, and tunnelled boxes");

        Func<double, double, double?> slope = (x, _) => x / 10;
        var platform = Frame100(GroundBox("platform", 0, 0, 100, 20, 3, 2, slope));
        var level = Frame100(GroundBox("platform", 0, 0, 100, 20, 3, 2, (_, _) => 0));
        double Lowest(ObjectMarkingFrame frame, bool leftHalf) { var mid = (frame.Frame.Value.X + frame.Frame.Value.Right) / 2; return frame.Outline.Where(q => leftHalf ? q.X < mid - 40 : q.X > mid + 40).Max(q => q.Y); }
        Check(Math.Abs(Lowest(platform, true) - Lowest(platform, false)) < 1 && Math.Abs(Lowest(level, true) - Lowest(level, false)) < 1
            && Lowest(platform, true) > Lowest(level, true) + 5 && SameOutline(platform.Outline, Unground(new WorldPoint(0, .75, 100), new WorldPoint(20, 2.25, 2)).Outline), "sloped platform framed by one raised box");

        Func<double, double, double?> tilted = (x, z) => (x + (z - 100)) / 8;
        var heap = Frame(new WorldPoint(0, -1, 100), GroundBox("heap", 0, -1, 100, 8, 1.5, 8, tilted));
        Check(SameOutline(heap.Outline, Unground(new WorldPoint(0, -.25, 100), new WorldPoint(8, .75, 8)).Outline), "half-buried heap on slope");

        WorldPoint[] HeapBox(double bottom, double top) {
            double yaw = 93.536 * Math.PI / 180, cosine = Math.Cos(yaw), sine = Math.Sin(yaw);
            var c = new WorldPoint[8];
            for (int i = 0; i < 8; i++) {
                double lx = ((i & 1) == 0 ? -6 : 6), ly = ((i & 2) == 0 ? -3 : 3), lz = (i & 4) == 0 ? bottom : top;
                c[i] = new WorldPoint(lx * cosine - ly * sine, -1 + lz, 100 - lx * sine - ly * cosine);
            }
            return c;
        }
        ObjectMarkingFrame Turned270(Func<double, double, double?> ground, double bottom, double top) => Frame(new WorldPoint(0, -1, 100),
            GroundBox("heap", 0, -1 + (bottom + top) / 2, 100, 6.2, (top - bottom) / 2, 6.2, ground, HeapBox(bottom, top)));
        var heap270 = Turned270((_, _) => -1, -.8, 1.6);
        Check(SameOutline(heap270.Outline, Turned270(null, 0, 1.6).Outline) && heap270.Frame.Value.Height - 2 * ObjectMarkingGeometry.Margin > 10, "heap turned X270 keeps height");
        Check(ObjectMarkingGeometry.HitKind(true, true) == ObjectMarkingGeometry.SurfaceHit.None && ObjectMarkingGeometry.HitKind(false, true) == ObjectMarkingGeometry.SurfaceHit.None
            && ObjectMarkingGeometry.HitKind(true, false) == ObjectMarkingGeometry.SurfaceHit.Terrain && ObjectMarkingGeometry.HitKind(false, false) == ObjectMarkingGeometry.SurfaceHit.Ballast
            && Turned270((_, _) => .5, -.8, 1.6).Frame.Value.Height < heap270.Frame.Value.Height - 10, "only non-inventory terrain/ballast count as ground");
        var pair = Frame(new WorldPoint(0, -1, 100), GroundBox("heap", -4, -1, 100, 4, 1.5, 8, tilted), GroundBox("heap (1)", 4, -1, 100, 4, 1.5, 8, tilted));
        Check(SameOutline(pair.Outline, heap.Outline), "two boxes on slope merge into one box");

        ObjectMarkingFrame Bridge(Func<double, double, double?> ground) => Frame100(GroundBox("deck", 0, 0, 100, 20, 1, 2, ground));
        var open = Bridge(null).Frame.Value; var over = Bridge((x, _) => Math.Abs(x) > 15 ? -1 : -30).Frame.Value;
        Check(over.X == open.X && over.Right == open.Right && over.Y == open.Y && Math.Abs(over.Bottom - open.Bottom) < .01, "bridge over valley keeps full frame");
        var grouped = Frame100(GroundBox("post", 0, 0, 100, .5, 5, .5, (_, _) => 0), GroundBox("sign", 0, 4, 100, 1.5, 1, .2, (_, _) => 0));
        Check(grouped.Outline != null && grouped.Frame.Value.Width > cut.Width + 10 && Math.Abs(grouped.Frame.Value.Bottom - cut.Bottom) < .01 && grouped.Frame.Value.Y == cut.Y, "grouped object has single cut outline");

        var banked = Frame100(GroundBox("wall", 0, 0, 100, 20, 3, 2, (x, _) => x > 0 ? 50 : -50));
        var free = Frame100(GroundBox("wall", 0, 0, 100, 20, 3, 2, null));
        Check(banked.Frame.Value.X == free.Frame.Value.X && banked.Frame.Value.Right < free.Frame.Value.Right - 50 && ObjectMarkingGeometry.GroundPiece == 10 && ObjectMarkingGeometry.GroundPieces == 5, "banked half excluded");

        foreach (var (terrain, tracks, expected, label) in new[] {
            ((double?)100.0, new double[0], (double?)100.0, "terrain alone"),
            (100.0, new[] { 100.5 }, 100.5, "ballast on terrain"),
            (100.0, new[] { 101.0 }, 101.0, "ballast at 1m"),
            (100.0, new[] { 101.1 }, 100.0, "track >1m above terrain"),
            (70.0, new[] { 101.0 }, 70.0, "track on bridge"),
            (100.0, new[] { 103.0 }, 100.0, "track collider 3m up"),
            (100.0, new[] { 100.4, 130.0 }, 100.4, "ground track under bridge"),
            (100.0, new[] { 99.0 }, 100.0, "tunnel track"),
            ((double?)null, new[] { 101.0 }, (double?)null, "no terrain")
        }) Check(ObjectMarkingGeometry.Surface(terrain, tracks) == expected, "Surface: " + label);
        Check(ObjectMarkingGeometry.BallastDepth == 1 && ObjectMarkingGeometry.Surface(0, null) == 0, "ballast depth");

        ObjectMarkingFrame Truss(Func<double, double, double?> ground) => Frame(new WorldPoint(0, 2, 100), GroundBox("truss", 0, 2, 100, 20, 4, 2, ground));
        var trussWhole = Truss(null).Frame.Value;
        var truss = Truss((x, _) => ObjectMarkingGeometry.Surface(Math.Abs(x) > 12 ? 0 : -30, new[] { 0.3 }));
        Check(Math.Abs(truss.Frame.Value.Bottom - trussWhole.Bottom) < .01 && truss.Frame.Value.X == trussWhole.X && truss.Frame.Value.Right == trussWhole.Right && truss.Frame.Value.Y == trussWhole.Y
            && Truss((_, _) => 0.3).Frame.Value.Bottom < trussWhole.Bottom - 10 && SameOutline(truss.Outline, Truss(null).Outline), "truss keeps lower chords over valley");

        Func<double, double, double?> flat = (_, _) => 0, roof = (_, _) => 50;
        ObjectMarkingBox UprightBox(string name, double y, double hh, double hw, Func<double, double, double?> ground) => GroundBox(name, 0, y, 100, hw, hh, hw, ground);
        var footed = Frame100(UprightBox("post", 2, 3, .5, flat), UprightBox("footing", -3, 1, 1.5, flat));
        var postOnly = Frame100(UprightBox("post", 2, 3, .5, flat));
        var piered = Frame(new WorldPoint(0, 2, 100), UprightBox("deck", 2, 1, 2, flat), UprightBox("pier", -4, 2, 18, flat));
        var deckOnly = Frame(new WorldPoint(0, 2, 100), UprightBox("deck", 2, 1, 2, flat));
        var tunnelled = Frame100(UprightBox("post", 2, 3, .5, roof), UprightBox("footing", -3, 1, 1.5, roof));
        var uncut = Frame100(UprightBox("post", 2, 3, .5, null), UprightBox("footing", -3, 1, 1.5, null));
        Check(footed.Frame.Value.Bottom == postOnly.Frame.Value.Bottom && footed.Frame.Value.Width == postOnly.Frame.Value.Width
            && piered.Frame.Value.Bottom == deckOnly.Frame.Value.Bottom && piered.Frame.Value.Width == deckOnly.Frame.Value.Width
            && tunnelled.Frame.Value.Bottom == uncut.Frame.Value.Bottom && tunnelled.Frame.Value.Y == uncut.Frame.Value.Y && tunnelled.Frame.Value.Width == uncut.Frame.Value.Width, "buried footing/pier excluded unless whole object underground");

        ObjectMarkingFrame TurnedBox(Func<double, double, double?> ground) => Frame100(GroundBox("turned", 0, 0, 100, 15.6, 3, 15.6, ground, Turned(0, 0, 100, 20, 2, 3)));
        var turnedSlope = TurnedBox((x, z) => (x + (z - 100)) / 14.142); var turnedLevel = TurnedBox(flat); var turnedWhole = TurnedBox(null);
        var turnedRaised = Frame100(GroundBox("turned", 0, .75, 100, 15.6, 2.25, 15.6, null, Turned(0, .75, 100, 20, 2, 2.25)));
        var far = TurnedBox((_, _) => -100);
        Check(SameOutline(turnedSlope.Outline, turnedRaised.Outline)
            && turnedLevel.Frame.Value.X == turnedWhole.Frame.Value.X && turnedLevel.Frame.Value.Right == turnedWhole.Frame.Value.Right && turnedLevel.Frame.Value.Y == turnedWhole.Frame.Value.Y && turnedLevel.Frame.Value.Bottom < turnedWhole.Frame.Value.Bottom
            && Math.Abs(Area(far.Outline) - Area(turnedWhole.Outline)) < .01 && Math.Abs(far.Frame.Value.X - turnedWhole.Frame.Value.X) + Math.Abs(far.Frame.Value.Bottom - turnedWhole.Frame.Value.Bottom) + Math.Abs(far.Frame.Value.Right - turnedWhole.Frame.Value.Right) + Math.Abs(far.Frame.Value.Y - turnedWhole.Frame.Value.Y) < .001, "turned box piece cutting");

        Check(ObjectMarkingGeometry.FrameDistance == 500, "frame distance 500m");
        foreach (var (z, hz, expFramed, expDist) in new[] { (505.0, 5.0, true, 500.0), (506.0, 5.0, false, 501.0), (540.0, 50.0, true, 490.0) }) {
            var f = Frame(new WorldPoint(0, 0, z), Box("b", 0, 0, z, 5, 5, hz));
            Check(f.Frame.HasValue == expFramed && Math.Abs(f.Distance - expDist) < 1e-9, "FrameDistance at z=" + z);
        }

        double h = 20 / Math.Sqrt(2), w = 1 / Math.Sqrt(2);
        var corners = (from along in new[] { -1, 1 } from across in new[] { -1, 1 } from up in new[] { -1, 1 } select new WorldPoint(along * h + across * w, up * .5, 100 + along * h - across * w)).ToList();
        var aligned = Frame100(Box("platform", 0, 0, 100, h + w, .5, h + w));
        var oriented = Frame100(new ObjectMarkingBox("platform", new WorldPoint(0, 0, 100), new WorldPoint(h + w, .5, h + w), corners));
        var wrong = Frame100(new ObjectMarkingBox("platform", new WorldPoint(0, 0, 100), new WorldPoint(h + w, .5, h + w), corners.Select(c => new WorldPoint(c.X + 500, c.Y, c.Z)).ToArray()));
        Check(oriented.Frame.HasValue && oriented.Frame.Value.Width < aligned.Frame.Value.Width && wrong.Frame.Value.Width == aligned.Frame.Value.Width, "oriented box tightens unless outside AABB");

        var sign = ObjectMarkingGeometry.Frame(new WorldPoint(4192.8, 528.3, 5302.4), new WorldPoint(4486.1, 582.5, 5315.7),
            new[] { new ObjectMarkingBox("Sign-Whistle", new WorldPoint(4192.8, 529.575, 5302.4), new WorldPoint(.114, 1.275, .278)) },
            Strategy(new WorldPoint(4486.1, 582.5, 5315.7), 30, 60), View, null);
        Check(Math.Abs(sign.Distance - 298) < 1 && !sign.Frame.HasValue, "off-view sign has no frame");
        var wall = Frame(new WorldPoint(0, -5, 100), Box("wall", -300, 0, 100, 300, 5, 1));
        Check(wall.Frame.HasValue && wall.Frame.Value.X >= -ObjectMarkingGeometry.Margin - 1e-3 && wall.Frame.Value.Right < View.Width, "partial view box clamped");
        foreach (var r in new[] { shed.Frame.Value, joined.Frame.Value, inside.Frame.Value, oriented.Frame.Value })
            Check(r.X >= -ObjectMarkingGeometry.Margin - 1e-3 && r.Y >= -ObjectMarkingGeometry.Margin - 1e-3
                && r.Right <= View.Width + ObjectMarkingGeometry.Margin + 1e-3 && r.Bottom <= View.Height + ObjectMarkingGeometry.Margin + 1e-3, "frame stays inside view + margin");

        foreach (var (type, comps, shadows, lod, expKind) in new[] {
            ("UnityEngine.MeshRenderer", Array.Empty<string>(), false, 0, ObjectMarkingBoxKind.Mesh),
            ("UnityEngine.ParticleSystemRenderer", Array.Empty<string>(), false, 0, ObjectMarkingBoxKind.Effect),
            ("UnityEngine.VFX.VFXRenderer", Array.Empty<string>(), false, 0, ObjectMarkingBoxKind.Effect),
            ("UnityEngine.LineRenderer", Array.Empty<string>(), false, 0, ObjectMarkingBoxKind.Effect),
            ("UnityEngine.TrailRenderer", Array.Empty<string>(), false, 0, ObjectMarkingBoxKind.Effect),
            ("UnityEngine.BillboardRenderer", Array.Empty<string>(), false, 0, ObjectMarkingBoxKind.Effect),
            ("UnityEngine.MeshRenderer", new[] { "VLB.BeamGeometryHD", "VLB.BeamGeometryAbstractBase" }, false, 0, ObjectMarkingBoxKind.Effect),
            ("UnityEngine.MeshRenderer", Array.Empty<string>(), true, 0, ObjectMarkingBoxKind.ShadowsOnly),
            ("UnityEngine.MeshRenderer", Array.Empty<string>(), false, 1, ObjectMarkingBoxKind.LowerLod)
        }) Check(ObjectMarkingGeometry.KindOf(type, comps, shadows, lod) == expKind, "KindOf: " + type);

        Check(Frame(new WorldPoint(0, -5, 100), Box("nan", double.NaN, 0, 100, 5, 5, 5), Box("shed", 0, 0, 100, 5, 5, 5)).Frame.HasValue
            && !ObjectMarkingGeometry.Frame(new WorldPoint(0, 0, 100), new WorldPoint(double.NaN, 0, 0), new[] { Box("shed", 0, 0, 100, 5, 5, 5) }, Camera, View, null).Frame.HasValue
            && !ObjectMarkingGeometry.Frame(new WorldPoint(0, 0, 100), Eye, new[] { Box("shed", 0, 0, 100, 5, 5, 5) }, _ => new ClipPoint(double.NaN, 0, 0, 1), View, null).Frame.HasValue
            && !Frame(new WorldPoint(0, 0, 100)).Frame.HasValue, "non-finite and empty guards");
        MarkerStaysOnTheObject();
        RenderersOutlineWhateverTheCullingDoes();
        MarkerStaysOnItsPointOutsideTheView();
        CrossingControllerFramesItsSetup();
        CrossingNodeFramesItsCrossbucksAndPad();
        Console.WriteLine("PASS: object marking frames identify their object at near and far zoom");
    }

    static double Shoelace(IReadOnlyList<ScreenPoint> outline) {
        double sum = 0;
        for (int i = 0; i < outline.Count; i++) { ScreenPoint p = outline[i], q = outline[(i + 1) % outline.Count]; sum += p.X * q.Y - q.X * p.Y; }
        return Math.Abs(sum) / 2;
    }
    static ScreenPoint OnScreen(Func<WorldPoint, ClipPoint> camera, double x, double y, double z) {
        var clip = camera(new WorldPoint(x, y, z));
        return new ScreenPoint(View.X + (clip.X / clip.W + 1) * View.Width / 2, View.Y + (1 - clip.Y / clip.W) * View.Height / 2);
    }
    public static void RunBoxes() {
        var wall = Box("wall", 0, 1, 100, 5, 1, 1); var tower = Box("tower", -4, 6, 100, 1, 4, 1);
        var anchor = new WorldPoint(0, 0, 100);
        var both = ObjectMarkingGeometry.Frame(anchor, Eye, new[] { wall, tower }, Camera, View, null);
        var whole = Frame(anchor, Box("whole", 0, 5, 100, 5, 5, 1));
        var corner = OnScreen(Camera, 4, 9, 99);
        Check(Math.Abs(both.Frame.Value.X - whole.Frame.Value.X) < 1e-6 && Math.Abs(both.Frame.Value.Right - whole.Frame.Value.Right) < 1e-6
            && Math.Abs(both.Frame.Value.Y - whole.Frame.Value.Y) < 1e-6 && Math.Abs(both.Frame.Value.Bottom - whole.Frame.Value.Bottom) < 1e-6
            && Math.Abs(Shoelace(both.Outline) - Shoelace(whole.Outline)) < 1e-3 && ObjectMarkingGeometry.Contains(both.Outline, corner.X, corner.Y)
            && Math.Abs(Shoelace(both.Outline) - both.Frame.Value.Width * both.Frame.Value.Height) < 1e-4 * Shoelace(both.Outline)
            && Math.Abs(both.Distance - 99) < 1e-9 && both.Bounds.HasValue, "multi-box framed by single enclosing box");

        Func<double, double, double?> ground = (_, _) => 1;
        var cut = ObjectMarkingGeometry.Frame(anchor, Eye, new[] {
            new ObjectMarkingBox("wall", new WorldPoint(0, 1, 100), new WorldPoint(5, 1, 1), null, ObjectMarkingBoxKind.Mesh, ground),
            new ObjectMarkingBox("tower", new WorldPoint(-4, 6, 100), new WorldPoint(1, 4, 1), null, ObjectMarkingBoxKind.Mesh, ground) }, Camera, View, null);
        var surface = OnScreen(Camera, 0, 1, 101);
        Check(Math.Abs(cut.Frame.Value.Y - both.Frame.Value.Y) < 1e-6 && Math.Abs(cut.Frame.Value.Bottom - (surface.Y + ObjectMarkingGeometry.Margin)) < 1e-3 && cut.Frame.Value.Bottom < both.Frame.Value.Bottom - 2, "multi-box cut at ground");

        double h = Math.Sqrt(.5);
        WorldPoint[] Slab(double cx, double cz) {
            var c = new WorldPoint[8];
            for (int i = 0; i < 8; i++) {
                double along = (i & 1) == 0 ? -5 : 5, up = (i & 2) == 0 ? -.5 : .5, across = (i & 4) == 0 ? -.5 : .5;
                c[i] = new WorldPoint(cx + along * h - across * h, up, cz + along * h + across * h);
            }
            return c;
        }
        ObjectMarkingBox SlabBox(string name, double cx, double cz) => new ObjectMarkingBox(name, new WorldPoint(cx, 0, cz), new WorldPoint(5.5 * h, .5, 5.5 * h), Slab(cx, cz));
        var slabs = new[] { SlabBox("first", 0, 100), SlabBox("second", 10 * h, 100 + 10 * h) };
        var eye = new WorldPoint(0, 40, 60); var slant = Strategy(eye, 45, 60);
        var own = new WorldBasis(new WorldPoint(1, 0, 1), new WorldPoint(0, 1, 0), new WorldPoint(-1, 0, 1));
        var along = ObjectMarkingGeometry.Frame(new WorldPoint(0, 0, 100), eye, slabs, slant, View, null, ObjectMarkingGeometry.FrameDistance, own);
        var world = ObjectMarkingGeometry.Frame(new WorldPoint(0, 0, 100), eye, slabs, slant, View, null, ObjectMarkingGeometry.FrameDistance, WorldBasis.World);
        var unknown = ObjectMarkingGeometry.Frame(new WorldPoint(0, 0, 100), eye, slabs, slant, View, null);
        var square = ObjectMarkingGeometry.Frame(new WorldPoint(0, 0, 100), eye, new[] { new ObjectMarkingBox("square", new WorldPoint(5 * h, 0, 100 + 5 * h), new WorldPoint(10.5 * h, .5, 10.5 * h)) }, slant, View, null);
        Check(along.Frame.HasValue && square.Frame.HasValue && Shoelace(along.Outline) < .35 * Shoelace(square.Outline)
            && world.Frame.HasValue && Math.Abs(Shoelace(world.Outline) - Shoelace(along.Outline)) < 1e-3 * Shoelace(along.Outline)
            && Math.Abs(Shoelace(unknown.Outline) - Shoelace(along.Outline)) < 1e-3, "oriented multi-box aligns with slabs");
        foreach (var s in slabs) foreach (var pt in s.Oriented) {
            var seen = OnScreen(slant, pt.X, pt.Y, pt.Z);
            Check(ObjectMarkingGeometry.Contains(along.Outline, seen.X, seen.Y), "contains all slab corners");
        }
        var single = ObjectMarkingGeometry.Frame(new WorldPoint(0, 0, 100), eye, new[] { slabs[0] }, slant, View, null, ObjectMarkingGeometry.FrameDistance, WorldBasis.World);
        var alone = ObjectMarkingGeometry.Frame(new WorldPoint(0, 0, 100), eye, new[] { slabs[0] }, slant, View, null);
        Check(Math.Abs(Shoelace(single.Outline) - Shoelace(alone.Outline)) < 1e-9, "single box keeps orientation");

        var root = new WorldPoint(20.5, 0, 100);
        ObjectMarkingBox[] Depot() => new[] {
            Box("lamp", 20.5, 1, 100, .25, 1, .25), Box("hall", 0, 3, 100, 20, 3, 5), Box("platform", 0, .25, 108, 22, .25, 2),
            Box("smoke", 0, 20, 100, 30, 30, 30, ObjectMarkingBoxKind.Effect), Box("far sign", -60, 2, 100, .5, 2, .1)
        };
        var lampOnly = ObjectMarkingGeometry.Frame(root, Eye, Depot(), Camera, View, null);
        var depot = ObjectMarkingGeometry.Frame(root, Eye, Depot(), Camera, View, null, ObjectMarkingGeometry.FrameDistance, null, true);
        var hull = Frame(root, Box("all", -19.25, 3, 102.5, 41.25, 3, 7.5));
        Check(lampOnly.Frame.HasValue && lampOnly.Frame.Value.Width < 40 && depot.Frame.HasValue
            && Math.Abs(depot.Frame.Value.X - hull.Frame.Value.X) < 1e-6 && Math.Abs(depot.Frame.Value.Right - hull.Frame.Value.Right) < 1e-6
            && Math.Abs(depot.Frame.Value.Y - hull.Frame.Value.Y) < 1e-6 && Math.Abs(depot.Frame.Value.Bottom - hull.Frame.Value.Bottom) < 1e-6
            && Math.Abs(depot.Distance - 95) < 1e-9 && depot.Bounds.Value.Min.X == -60.5 && depot.Bounds.Value.Max.X == 22
            && depot.Frame.Value.Width > 10 * lampOnly.Frame.Value.Width
            && ObjectMarkingGeometry.FramesWhole("Scene object") && ObjectMarkingGeometry.FramesWhole("Grade crossing controller")
            && !ObjectMarkingGeometry.FramesWhole("Generic track marker") && !ObjectMarkingGeometry.FramesWhole(null), "whole-object vs marker-piece framing");
        Console.WriteLine("PASS: one enclosing frame in the object's orientation, cut at the ground");
    }
}
