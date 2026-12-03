// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Scene;

// A frame follows its model: the one box around an object, a group or a mesh lies along what it holds, also where the
// scene object's own axes do not, as with a top scene object that stands square to the world while its building lies along
// the track, or a crossing pad whose mesh is built along a curve in axes of its own.
static class FittedFrameTests {
    static readonly ScreenRect View = new ScreenRect(0, 0, 2560, 1440);
    const double Near = .3, Far = 20000;
    static void Check(bool value, string message) { if (!value) throw new Exception("Fitted frame: " + message); }

    // A camera at a position looking north (+Z), pitched down by an angle, with a 60 degree vertical field.
    static Func<WorldPoint, ClipPoint> Camera(WorldPoint eye, double pitch) {
        double p = pitch * Math.PI / 180, t = Math.Tan(Math.PI / 6), aspect = View.Width / View.Height;
        return q => {
            double dx = q.X - eye.X, dy = q.Y - eye.Y, dz = q.Z - eye.Z;
            double depth = -Math.Sin(p) * dy + Math.Cos(p) * dz, up = Math.Cos(p) * dy + Math.Sin(p) * dz;
            return new ClipPoint(dx / (t * aspect), up / t, (Far + Near) / (Far - Near) * depth - 2 * Far * Near / (Far - Near), depth);
        };
    }
    static double Shoelace(IReadOnlyList<ScreenPoint> outline) {
        double sum = 0;
        for (int i = 0; i < outline.Count; i++) { var a = outline[i]; var b = outline[(i + 1) % outline.Count]; sum += a.X * b.Y - b.X * a.Y; }
        return Math.Abs(sum) / 2;
    }
    static double Edge(IReadOnlyList<WorldPoint> box, int bit) =>
        Math.Sqrt(Math.Pow(box[bit].X - box[0].X, 2) + Math.Pow(box[bit].Y - box[0].Y, 2) + Math.Pow(box[bit].Z - box[0].Z, 2));
    static IEnumerable<double> Edges(IReadOnlyList<WorldPoint> box) => new[] { Edge(box, 1), Edge(box, 2), Edge(box, 4) }.OrderBy(e => e);
    static bool Near3(IEnumerable<double> a, params double[] b) => a.Zip(b, (x, y) => Math.Abs(x - y) < 1e-6).All(x => x) && a.Count() == b.Length;

    // A box of a length, height and width turned by a yaw about the vertical, around a centre, as eight corners.
    static WorldPoint[] Turned(double cx, double cy, double cz, double length, double height, double width, double yaw) {
        double c = Math.Cos(yaw * Math.PI / 180), s = Math.Sin(yaw * Math.PI / 180);
        var corners = new WorldPoint[8];
        for (int i = 0; i < 8; i++) {
            double along = ((i & 1) == 0 ? -.5 : .5) * length, up = ((i & 2) == 0 ? -.5 : .5) * height, across = ((i & 4) == 0 ? -.5 : .5) * width;
            corners[i] = new WorldPoint(cx + along * c - across * s, cy + up, cz + along * s + across * c);
        }
        return corners;
    }
    static ObjectMarkingBox BoxOf(string name, WorldPoint[] corners) {
        double minX = corners.Min(p => p.X), maxX = corners.Max(p => p.X), minY = corners.Min(p => p.Y), maxY = corners.Max(p => p.Y), minZ = corners.Min(p => p.Z), maxZ = corners.Max(p => p.Z);
        return new ObjectMarkingBox(name, new WorldPoint((minX + maxX) / 2, (minY + maxY) / 2, (minZ + maxZ) / 2), new WorldPoint((maxX - minX) / 2, (maxY - minY) / 2, (maxZ - minZ) / 2), corners);
    }

    public static void Run() {
        MeshAlongACurve();
        TopObjectSquareToTheWorld();
        SmallGainKeepsTheObjectsAxes();
        TiltedObjectKeepsItsAxes();
        WithoutAnOrientation();
        PartByPart();
        GroupFrameFollowsItsObjects();
        GroupDistanceToItsBox();
        ScatteredPiecesKeepTheRootsAxes();
        SpreadContainerHasNoEnclosingFrame();
        Console.WriteLine("PASS: frames follow their models");
    }

    // A crossing pad 6 m long and 3 m wide lies along a track turned 25 degrees, while its mesh is built in axes
    // square to the world. The box around its points lies along the pad: 6 by 3 m, as tall as the pad, not the
    // larger square-to-the-world box.
    static void MeshAlongACurve() {
        var pad = Turned(0, .1, 0, 6, .2, 3, 25);
        var fitted = ObjectMarkingGeometry.BoxAlong(pad, WorldBasis.World);
        Check(Near3(Edges(fitted), .2, 3, 6), "the box around a turned pad's points is the pad's own box: " + String.Join(", ", Edges(fitted)));
        foreach (var corner in pad) Check(fitted.Any(c => Math.Abs(c.X - corner.X) < 1e-6 && Math.Abs(c.Y - corner.Y) < 1e-6 && Math.Abs(c.Z - corner.Z) < 1e-6), "the fitted box has the pad's corners at its corners");
        // The points of a mesh need not be a box: the corners of a pad and some points along its middle give the same box.
        var more = pad.Concat(new[] { new WorldPoint(0, .2, 0), new WorldPoint(1, 0, .5) }).ToArray();
        Check(Near3(Edges(ObjectMarkingGeometry.BoxAlong(more, WorldBasis.World)), .2, 3, 6), "points inside the pad change nothing");
        // Points that are no shape give no box.
        Check(ObjectMarkingGeometry.BoxAlong(new WorldPoint[0], WorldBasis.World) == null, "no points give no box");
    }

    // Bryson Coal Dealer: its root stands nearly square to the world, while the trestle and the bins lie along the
    // track at 35 degrees. Framed whole, the one box around them lies along the track: about as small as the box
    // the trestle's own axes give, and much smaller than the box in the root's axes, which also covers ground beside
    // the trestle.
    static void TopObjectSquareToTheWorld() {
        var trestle = Turned(0, 4, 100, 60, 8, 6, 35); var bins = Turned(20 * Math.Cos(35 * Math.PI / 180) - 6 * Math.Sin(35 * Math.PI / 180), 2, 100 + 20 * Math.Sin(35 * Math.PI / 180) + 6 * Math.Cos(35 * Math.PI / 180), 12, 4, 6, 35);
        var boxes = new[] { BoxOf("trestle", trestle), BoxOf("bins", bins) };
        var eye = new WorldPoint(0, 120, 20); var view = Camera(eye, 55);
        var root = new WorldPoint(0, 0, 100);
        var square = new WorldBasis(new WorldPoint(Math.Cos(2.8 * Math.PI / 180), 0, -Math.Sin(2.8 * Math.PI / 180)), new WorldPoint(0, 1, 0), new WorldPoint(Math.Sin(2.8 * Math.PI / 180), 0, Math.Cos(2.8 * Math.PI / 180)));
        var along = new WorldBasis(new WorldPoint(Math.Cos(35 * Math.PI / 180), 0, Math.Sin(35 * Math.PI / 180)), new WorldPoint(0, 1, 0), new WorldPoint(-Math.Sin(35 * Math.PI / 180), 0, Math.Cos(35 * Math.PI / 180)));
        var framed = ObjectMarkingGeometry.Frame(root, eye, boxes, view, View, null, ObjectMarkingGeometry.FrameDistance, square, true);
        var trestleAxes = ObjectMarkingGeometry.Frame(root, eye, boxes, view, View, null, ObjectMarkingGeometry.FrameDistance, along, true);
        // The box in the root's axes, as a single box of those corners: the frame the root's axes would give.
        var rootBox = ObjectMarkingGeometry.Enclose(trestle.Concat(bins), square);
        var rootAxes = ObjectMarkingGeometry.Frame(root, eye, new[] { BoxOf("root axes", rootBox) }, view, View, null);
        Check(framed.Frame.HasValue && trestleAxes.Frame.HasValue && rootAxes.Frame.HasValue, "all three are framed");
        Check(Math.Abs(Shoelace(framed.Outline) - Shoelace(trestleAxes.Outline)) < .02 * Shoelace(trestleAxes.Outline),
            "a group framed whole lies along its objects, not along its root: " + Shoelace(framed.Outline) + " against " + Shoelace(trestleAxes.Outline));
        Check(Shoelace(framed.Outline) < .75 * Shoelace(rootAxes.Outline), "the box along the objects covers less ground than the box in the root's axes: " + Shoelace(framed.Outline) + " against " + Shoelace(rootAxes.Outline));
        foreach (var point in trestle.Concat(bins)) {
            var clip = view(point);
            double x = View.X + (clip.X / clip.W + 1) * View.Width / 2, y = View.Y + (1 - clip.Y / clip.W) * View.Height / 2;
            Check(ObjectMarkingGeometry.Contains(framed.Outline, x, y), "the box holds every corner of every box");
        }
        // The marker beyond the frame distance stands on the center of the same box.
        var far = new WorldPoint(0, 600, -400);
        var marker = ObjectMarkingGeometry.Frame(root, far, boxes, Camera(far, 55), View, null, ObjectMarkingGeometry.FrameDistance, square, true);
        Check(marker.Marker.HasValue && !marker.Frame.HasValue, "beyond the frame distance only the marker shows");
        var fitted = ObjectMarkingGeometry.BoxAlong(trestle.Concat(bins), square);
        double mx = fitted.Average(p => p.X), my = fitted.Average(p => p.Y), mz = fitted.Average(p => p.Z);
        Check(Math.Abs(marker.Marker.Value.X - mx) < 1e-6 && Math.Abs(marker.Marker.Value.Y - my) < 1e-6 && Math.Abs(marker.Marker.Value.Z - mz) < 1e-6, "the far marker stands on the center of the fitted box");
    }

    // The object's own axes keep their box unless the box along the points is clearly smaller: at most FitShare of
    // its size. A 6 by 3 m pad whose axes are 1 degree off keeps them (the box along it is 0.959 of theirs); at 1.4
    // degrees (0.944) and at 5 degrees, a small but consistent skew against the rails, the box lies along the pad.
    static WorldBasis Yawed(double degrees) {
        double c = Math.Cos(degrees * Math.PI / 180), s = Math.Sin(degrees * Math.PI / 180);
        return new WorldBasis(new WorldPoint(c, 0, s), new WorldPoint(0, 1, 0), new WorldPoint(-s, 0, c));
    }
    static bool SameBox(IReadOnlyList<WorldPoint> a, IReadOnlyList<WorldPoint> b) =>
        a != null && b != null && a.Count == 8 && b.Count == 8 && Enumerable.Range(0, 8).All(i => Math.Abs(a[i].X - b[i].X) < 1e-9 && Math.Abs(a[i].Y - b[i].Y) < 1e-9 && Math.Abs(a[i].Z - b[i].Z) < 1e-9);
    static void SmallGainKeepsTheObjectsAxes() {
        var pad = Turned(0, .1, 0, 6, .2, 3, 0);
        Check(SameBox(ObjectMarkingGeometry.BoxAlong(pad, Yawed(1)), ObjectMarkingGeometry.Enclose(pad, Yawed(1))), "axes 1 degree off a pad keep their box, just over the share");
        Check(Near3(Edges(ObjectMarkingGeometry.BoxAlong(pad, Yawed(1.4))), .2, 3, 6), "axes 1.4 degrees off a pad give way to the pad's own box, just under the share");
        Check(Near3(Edges(ObjectMarkingGeometry.BoxAlong(pad, Yawed(5))), .2, 3, 6), "a consistent 5 degree skew on a 6 by 3 m pad lies along the rails");
        // A nearly round tank, a ring of 16 points 5 m out, keeps its object's axes whatever their turn: no box
        // along it is clearly smaller.
        var ring = Enumerable.Range(0, 32).Select(k => new WorldPoint(5 * Math.Cos(Math.PI * (k / 2) / 8), (k & 1) * 8, 5 * Math.Sin(Math.PI * (k / 2) / 8))).ToArray();
        foreach (var turn in new[] { 0.0, 5, 11.25 })
            Check(SameBox(ObjectMarkingGeometry.BoxAlong(ring, Yawed(turn)), ObjectMarkingGeometry.Enclose(ring, Yawed(turn))), "a nearly round model keeps its object's axes at " + turn + " degrees");
        // An L of two bars square to the world: the world's box is the smallest; the box along the L's diagonal edge is larger.
        var ell = Turned(5, 1, 1, 10, 2, 2, 0).Concat(Turned(1, 1, 5, 2, 2, 10, 0)).ToArray();
        Check(Near3(Edges(ObjectMarkingGeometry.BoxAlong(ell, WorldBasis.World)), 2, 10, 10), "an L square to the world keeps the world's box");
    }

    // A tilted object keeps the box of its own axes, which turns with it: a box is fitted upright only to an object
    // that stands upright. A pad tilted 10 degrees about its length, with axes 25 degrees off it about the vertical,
    // keeps those axes.
    static void TiltedObjectKeepsItsAxes() {
        double t = 10 * Math.PI / 180;
        var tilted = new WorldBasis(new WorldPoint(Math.Cos(25 * Math.PI / 180), 0, Math.Sin(25 * Math.PI / 180)),
            new WorldPoint(-Math.Sin(25 * Math.PI / 180) * Math.Sin(t), Math.Cos(t), Math.Cos(25 * Math.PI / 180) * Math.Sin(t)),
            new WorldPoint(-Math.Sin(25 * Math.PI / 180) * Math.Cos(t), -Math.Sin(t), Math.Cos(25 * Math.PI / 180) * Math.Cos(t)));
        var pad = Turned(0, .1, 0, 6, .2, 3, 0);
        Check(SameBox(ObjectMarkingGeometry.BoxAlong(pad, tilted), ObjectMarkingGeometry.Enclose(pad, tilted)), "a tilted object keeps the box of its own axes");
        Check(ObjectMarkingGeometry.Stands(Yawed(30)) && ObjectMarkingGeometry.Stands(WorldBasis.World) && !ObjectMarkingGeometry.Stands(tilted), "an object stands upright when its up axis is the world's");
    }

    // Without an orientation the box of several boxes takes the directions of the box at the marker; a box square
    // to the world gives the world's, and the box still lies along the boxes. A group without an anchoring object
    // does the same with the world's directions.
    static void WithoutAnOrientation() {
        var eye = new WorldPoint(0, 120, 20); var view = Camera(eye, 55);
        var first = Turned(0, 1, 100, 2, 2, 2, 0); var second = Turned(14, 1, 114, 2, 2, 2, 0); var third = Turned(-14, 1, 86, 2, 2, 2, 0);
        // Three cubes of 2 m on a diagonal 40 m long, joined in one piece: their box is about 41.6 by 2.8 m along
        // the diagonal, where the world's would be 30 by 30 m.
        var boxes = new[] { first, second, third }.Select((c, k) => BoxOf("cube " + k, c)).ToArray();
        var framed = ObjectMarkingGeometry.Frame(new WorldPoint(0, 0, 100), eye, boxes, view, View, null, ObjectMarkingGeometry.FrameDistance, null, true);
        var along = ObjectMarkingGeometry.BoxAlong(first.Concat(second).Concat(third), WorldBasis.World);
        var single = ObjectMarkingGeometry.Frame(new WorldPoint(0, 0, 100), eye, new[] { BoxOf("along", along) }, view, View, null);
        Check(framed.Frame.HasValue && Math.Abs(Shoelace(framed.Outline) - Shoelace(single.Outline)) < 1e-6 * Shoelace(single.Outline), "without an orientation the box lies along the boxes");
        Check(Edges(along).Last() > 40 && Edges(along).Skip(1).First() < 3, "the box along the diagonal is long and narrow: " + String.Join(", ", Edges(along)));
        var far = new WorldPoint(0, 300, -100); var farView = Camera(far, 60);
        var frames = boxes.Select(b => ObjectMarkingGeometry.Frame(b.Center, far, new[] { b }, farView, View, null, Double.PositiveInfinity)).ToArray();
        var group = ObjectMarkingGeometry.GroupFrame(far, boxes.Select(b => b.Center).ToArray(), frames, null, null, farView, View);
        var alone = ObjectMarkingGeometry.Frame(new WorldPoint(0, 0, 100), far, new[] { BoxOf("along", along) }, farView, View, null, Double.PositiveInfinity);
        Check(group.Frame.HasValue && Math.Abs(Shoelace(group.Outline) - Shoelace(alone.Outline)) < 1e-6 * Shoelace(alone.Outline), "a group without an anchoring object lies along its objects");
    }

    // A mesh is read in parts, so that no single read of a large mesh takes a frame's share: the box built from
    // the points part by part is the box of all points at once, upright or tilted.
    static void PartByPart() {
        var rng = new Random(38);
        var points = Enumerable.Range(0, 2000).Select(_ => {
            double a = rng.NextDouble() * 40 - 20, b = rng.NextDouble() * 4 - 2;
            return new WorldPoint(a * Math.Cos(.6) - b * Math.Sin(.6), rng.NextDouble() * 6, a * Math.Sin(.6) + b * Math.Cos(.6));
        }).ToArray();
        foreach (var axes in new[] { WorldBasis.World, Yawed(12), new WorldBasis(new WorldPoint(1, 0, 0), new WorldPoint(0, Math.Cos(.3), Math.Sin(.3)), new WorldPoint(0, -Math.Sin(.3), Math.Cos(.3))) }) {
            var builder = new BoxAlongBuilder(axes);
            for (int at = 0; at < points.Length; at += 300) builder.Add(points.Skip(at).Take(300));
            Check(SameBox(builder.Box, ObjectMarkingGeometry.BoxAlong(points, axes)), "the box built part by part is the box of all points");
        }
        Check(new BoxAlongBuilder(WorldBasis.World).Box == null, "a builder without points has no box");
    }

    // A group shows its objects, its marker or its frame by the distance to the same box its marker stands on. A
    // trestle 60 m long on a diagonal, seen from 150 m across it: the world-aligned bounds around it would come
    // within 125 m, while the trestle itself is 147 m away, so the group shows its marker and frame.
    // Bryson Depot: the group's boxes are only clocks and station signs, small pieces scattered over the building,
    // whose own mesh is not among them. The root stands at 70 degrees, along the building. The pieces lie at its
    // corners, the far pair a metre further out on one side, so a box turned about 2 degrees is some 8 percent
    // smaller than the box in the root's axes. Small scattered pieces are no shape to follow: the box keeps the
    // root's axes. A coherent shape still turns: the trestle and the pad cases above.
    static void ScatteredPiecesKeepTheRootsAxes() {
        double y = 70 * Math.PI / 180;
        WorldPoint right = new WorldPoint(Math.Cos(y), 0, -Math.Sin(y)), forward = new WorldPoint(Math.Sin(y), 0, Math.Cos(y));
        var root = new WorldBasis(right, new WorldPoint(0, 1, 0), forward);
        WorldPoint[] Piece(double u, double v) {
            var corners = new WorldPoint[8];
            for (int i = 0; i < 8; i++) {
                double a = u + ((i & 1) == 0 ? -.5 : .5), h = 3 + ((i & 2) == 0 ? -.5 : .5), b = v + ((i & 4) == 0 ? -.5 : .5);
                corners[i] = new WorldPoint(a * right.X + b * forward.X, h, 100 + a * right.Z + b * forward.Z);
            }
            return corners;
        }
        var pieces = new[] { Piece(-15, -6), Piece(15, -5), Piece(-15, 5), Piece(15, 6) };
        var boxes = pieces.Select((c, k) => BoxOf("sign " + k, c)).ToArray();
        var eye = new WorldPoint(0, 80, 40); var view = Camera(eye, 60);
        var framed = ObjectMarkingGeometry.Frame(new WorldPoint(0, 0, 100), eye, boxes, view, View, null, ObjectMarkingGeometry.FrameDistance, root, true);
        var rootBox = ObjectMarkingGeometry.Enclose(pieces.SelectMany(c => c), root);
        // The points alone would turn: the box along them is smaller by more than the share for a mesh's points.
        var alongPoints = ObjectMarkingGeometry.BoxAlong(pieces.SelectMany(c => c), root);
        Check(!SameBox(alongPoints, rootBox), "the points of the scattered pieces alone give a turned box");
        Check(framed.Box != null && SameBox(framed.Box, rootBox), "small scattered pieces keep the root's axes: box yaw " + ObjectMarkingGeometry.Yaw(framed.Box) + " against " + ObjectMarkingGeometry.Yaw(rootBox));
        // Two slabs that together make a deck 30 by 10 m, turned 2 degrees off the root, are a shape: their box,
        // some 10 percent smaller than the root's, lies along the deck.
        var deck = new[] { Turned(-7.5 * Math.Cos(72 * Math.PI / 180), 1, 100 + 7.5 * Math.Sin(72 * Math.PI / 180), 15, 2, 10, -72), Turned(7.5 * Math.Cos(72 * Math.PI / 180), 1, 100 - 7.5 * Math.Sin(72 * Math.PI / 180), 15, 2, 10, -72) };
        var deckFrame = ObjectMarkingGeometry.Frame(new WorldPoint(0, 0, 100), eye, deck.Select((c, k) => BoxOf("slab " + k, c)).ToArray(), view, View, null, ObjectMarkingGeometry.FrameDistance, root, true);
        Check(deckFrame.Box != null && Near3(Edges(deckFrame.Box), 2, 10, 30), "a coherent shape a little off its root lies along the shape: " + String.Join(", ", Edges(deckFrame.Box)));
        // As a group of those pieces, from beyond 125 m, the same.
        var far = new WorldPoint(0, 200, -100); var farView = Camera(far, 60);
        var frames = boxes.Select(b => ObjectMarkingGeometry.Frame(b.Center, far, new[] { b }, farView, View, null, Double.PositiveInfinity)).ToArray();
        var group = ObjectMarkingGeometry.GroupFrame(far, boxes.Select(b => b.Center).ToArray(), frames, root, null, farView, View);
        var rootFrame = ObjectMarkingGeometry.Frame(new WorldPoint(0, 0, 100), far, new[] { BoxOf("root axes", rootBox) }, farView, View, null, Double.PositiveInfinity);
        Check(group.Frame.HasValue && Math.Abs(Shoelace(group.Outline) - Shoelace(rootFrame.Outline)) < 1e-6 * Shoelace(rootFrame.Outline), "a group of small scattered pieces keeps its root's axes");
    }

    // Ela Signs: a container whose signs stand along the track, hundreds of metres apart, is listed as one object
    // framed whole, but its signs form no one thing. It gets no frame enclosing them: one box around them would cover
    // the land between them, and a click on an empty field there would find the container. It shows its marker
    // only, as an object without boxes does. A group of such objects is no group either: its objects show on their
    // own. Objects whose boxes stand together, such as a station with its clocks and signs, keep their frame.
    static void SpreadContainerHasNoEnclosingFrame() {
        var eye = new WorldPoint(0, 150, -200); var view = Camera(eye, 30);
        var signs = new[] { Turned(-300, 2, 200, 1, 4, .2, 0), Turned(0, 2, 200, 1, 4, .2, 0), Turned(400, 2, 200, 1, 4, .2, 0) };
        var boxes = signs.Select((c, k) => BoxOf("sign " + k, c)).ToArray();
        var decisions = new List<string>();
        var framed = ObjectMarkingGeometry.Frame(new WorldPoint(0, 0, 200), eye, boxes, view, View, decisions, ObjectMarkingGeometry.FrameDistance, null, true);
        Check(!framed.Frame.HasValue && framed.Outline == null && framed.Box == null, "a container of spread objects gets no enclosing frame");
        Check(!framed.Marker.HasValue, "its marker stands where the object stands, as for an object without boxes");
        Check(decisions.Any(d => d.Contains("form separate sets")), "the frame check says why: " + String.Join("; ", decisions));
        // An empty field between two signs lies inside no outline.
        var field = view(new WorldPoint(-150, 0, 200));
        double fx = View.X + (field.X / field.W + 1) * View.Width / 2, fy = View.Y + (1 - field.Y / field.W) * View.Height / 2;
        Check(!ObjectMarkingGeometry.Contains(framed.Outline, fx, fy), "a click on an empty field between the signs finds no frame");
        // The same signs as the objects of a group: no group frame and no group.
        var far = new WorldPoint(0, 400, -300); var farView = Camera(far, 45);
        var frames = boxes.Select(b => ObjectMarkingGeometry.Frame(b.Center, far, new[] { b }, farView, View, null, Double.PositiveInfinity)).ToArray();
        var group = ObjectMarkingGeometry.GroupFrame(far, boxes.Select(b => b.Center).ToArray(), frames, null, null, farView, View);
        Check(group.Spread && !group.Frame.HasValue, "a group of spread objects is no group and has no frame");
        // A station 30 m long with clocks and signs a few metres apart keeps its frame, as one object and as a group.
        var station = new[] { Turned(-14, 3, 200, 1, 1, .2, 0), Turned(14, 3, 200, 1, 1, .2, 0), Turned(0, 5, 206, 2, 1, .2, 0) }.Select((c, k) => BoxOf("clock " + k, c)).ToArray();
        Check(ObjectMarkingGeometry.Frame(new WorldPoint(0, 0, 200), eye, station, view, View, null, ObjectMarkingGeometry.FrameDistance, null, true).Frame.HasValue, "boxes that stand together keep their frame");
        var stationFrames = station.Select(b => ObjectMarkingGeometry.Frame(b.Center, far, new[] { b }, farView, View, null, Double.PositiveInfinity)).ToArray();
        Check(!ObjectMarkingGeometry.GroupFrame(far, station.Select(b => b.Center).ToArray(), stationFrames, null, null, farView, View).Spread, "a group whose objects stand together is a group");
    }

    static void GroupDistanceToItsBox() {
        var trestle = Turned(0, 4, 1000, 60, 8, 6, 45);
        double d = 150, h = Math.Sqrt(.5);
        var eye = new WorldPoint(d * h, 4, 1000 - d * h); var view = Camera(eye, 0);
        var frame = ObjectMarkingGeometry.Frame(new WorldPoint(0, 0, 1000), eye, new[] { BoxOf("trestle", trestle) }, view, View, null, Double.PositiveInfinity);
        var group = ObjectMarkingGeometry.GroupFrame(eye, new[] { new WorldPoint(0, 0, 1000) }, new[] { frame }, null, null, view, View);
        Check(Math.Abs(group.Distance - (d - 3)) < 1e-6, "the distance runs to the group's box: " + group.Distance);
        Check(group.Shows == GroupShows.MarkerAndFrame, "beyond 125 m from its box the group shows its marker and frame");
        Check(Math.Abs(group.Center.X) < 1e-6 && Math.Abs(group.Center.Y - 4) < 1e-6 && Math.Abs(group.Center.Z - 1000) < 1e-6, "the group's center is the center of its box");
    }

    // A group's one box lies along its objects too, and where its objects stand counts only for an object without a
    // box of its own: the pivot of a top scene object that stands apart from the root's building does not widen the box,
    // while a controller without a box of its own still counts.
    static void GroupFrameFollowsItsObjects() {
        var eye = new WorldPoint(0, 300, -100); var view = Camera(eye, 60);
        var trestle = Turned(0, 4, 100, 60, 8, 6, 35);
        var frame = ObjectMarkingGeometry.Frame(new WorldPoint(0, 0, 100), eye, new[] { BoxOf("trestle", trestle) }, view, View, null, Double.PositiveInfinity);
        // The member's pivot stands 25 m from its building.
        var pivot = new WorldPoint(25, 0, 80);
        var square = WorldBasis.World;
        var group = ObjectMarkingGeometry.GroupFrame(eye, new[] { pivot }, new[] { frame }, square, null, view, View);
        var alone = ObjectMarkingGeometry.Frame(new WorldPoint(0, 0, 100), eye, new[] { BoxOf("trestle", trestle) }, view, View, null, Double.PositiveInfinity);
        Check(group.Frame.HasValue && Math.Abs(Shoelace(group.Outline) - Shoelace(alone.Outline)) < .02 * Shoelace(alone.Outline),
            "the group's box lies along its object and leaves the pivot apart from it out: " + Shoelace(group.Outline) + " against " + Shoelace(alone.Outline));
        // An object without a box of its own counts with where it stands.
        var controller = new WorldPoint(0, 0, 130);
        var held = ObjectMarkingGeometry.GroupFrame(eye, new[] { pivot, controller }, new[] { frame, null }, square, null, view, View);
        var spot = view(controller);
        double sx = View.X + (spot.X / spot.W + 1) * View.Width / 2, sy = View.Y + (1 - spot.Y / spot.W) * View.Height / 2;
        Check(held.Frame.HasValue && ObjectMarkingGeometry.Contains(held.Outline, sx, sy), "an object without a box counts with where it stands");
    }
}
