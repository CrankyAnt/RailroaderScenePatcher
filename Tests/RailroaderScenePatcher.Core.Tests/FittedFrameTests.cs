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

    static ObjectMarkingFrame FrameOf(WorldPoint root, WorldPoint eye, ObjectMarkingBox[] boxes, Func<WorldPoint, ClipPoint> cam, WorldBasis? basis = null, bool whole = false) =>
        ObjectMarkingGeometry.Frame(root, eye, boxes, cam, View, null, ObjectMarkingGeometry.FrameDistance, basis, whole);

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

    static void MeshAlongACurve() {
        var pad = Turned(0, .1, 0, 6, .2, 3, 25);
        var fitted = ObjectMarkingGeometry.BoxAlong(pad, WorldBasis.World);
        Check(Near3(Edges(fitted), .2, 3, 6), "turned pad fitted box edges");
        foreach (var corner in pad) Check(fitted.Any(c => Math.Abs(c.X - corner.X) < 1e-6 && Math.Abs(c.Y - corner.Y) < 1e-6 && Math.Abs(c.Z - corner.Z) < 1e-6), "fitted box preserves pad corners");
        var more = pad.Concat(new[] { new WorldPoint(0, .2, 0), new WorldPoint(1, 0, .5) }).ToArray();
        Check(Near3(Edges(ObjectMarkingGeometry.BoxAlong(more, WorldBasis.World)), .2, 3, 6), "interior points keep same box");
        Check(ObjectMarkingGeometry.BoxAlong(Array.Empty<WorldPoint>(), WorldBasis.World) == null, "empty points give no box");
    }

    static void TopObjectSquareToTheWorld() {
        var trestle = Turned(0, 4, 100, 60, 8, 6, 35);
        var bins = Turned(20 * Math.Cos(35 * Math.PI / 180) - 6 * Math.Sin(35 * Math.PI / 180), 2, 100 + 20 * Math.Sin(35 * Math.PI / 180) + 6 * Math.Cos(35 * Math.PI / 180), 12, 4, 6, 35);
        var boxes = new[] { BoxOf("trestle", trestle), BoxOf("bins", bins) };
        var eye = new WorldPoint(0, 120, 20); var view = Camera(eye, 55); var root = new WorldPoint(0, 0, 100);
        var square = Yawed(-2.8); var along = Yawed(35);
        var framed = FrameOf(root, eye, boxes, view, square, true);
        var trestleAxes = FrameOf(root, eye, boxes, view, along, true);
        var rootBox = ObjectMarkingGeometry.Enclose(trestle.Concat(bins), square);
        var rootAxes = FrameOf(root, eye, new[] { BoxOf("root axes", rootBox) }, view);
        Check(framed.Frame.HasValue && trestleAxes.Frame.HasValue && rootAxes.Frame.HasValue, "all three framed");
        Check(Math.Abs(Shoelace(framed.Outline) - Shoelace(trestleAxes.Outline)) < .02 * Shoelace(trestleAxes.Outline)
            && Shoelace(framed.Outline) < .75 * Shoelace(rootAxes.Outline), "group framed whole lies along objects, smaller than root axes");
        foreach (var point in trestle.Concat(bins)) {
            var clip = view(point);
            Check(ObjectMarkingGeometry.Contains(framed.Outline, View.X + (clip.X / clip.W + 1) * View.Width / 2, View.Y + (1 - clip.Y / clip.W) * View.Height / 2), "box holds every corner");
        }
        var far = new WorldPoint(0, 600, -400);
        var marker = FrameOf(root, far, boxes, Camera(far, 55), square, true);
        var fitted = ObjectMarkingGeometry.BoxAlong(trestle.Concat(bins), square);
        Check(marker.Marker.HasValue && !marker.Frame.HasValue
            && Math.Abs(marker.Marker.Value.X - fitted.Average(p => p.X)) < 1e-6
            && Math.Abs(marker.Marker.Value.Y - fitted.Average(p => p.Y)) < 1e-6
            && Math.Abs(marker.Marker.Value.Z - fitted.Average(p => p.Z)) < 1e-6, "far marker stands on center of fitted box");
    }

    static WorldBasis Yawed(double degrees) {
        double c = Math.Cos(degrees * Math.PI / 180), s = Math.Sin(degrees * Math.PI / 180);
        return new WorldBasis(new WorldPoint(c, 0, s), new WorldPoint(0, 1, 0), new WorldPoint(-s, 0, c));
    }
    static bool SameBox(IReadOnlyList<WorldPoint> a, IReadOnlyList<WorldPoint> b) =>
        a != null && b != null && a.Count == 8 && b.Count == 8 && Enumerable.Range(0, 8).All(i => Math.Abs(a[i].X - b[i].X) < 1e-9 && Math.Abs(a[i].Y - b[i].Y) < 1e-9 && Math.Abs(a[i].Z - b[i].Z) < 1e-9);
    static void SmallGainKeepsTheObjectsAxes() {
        var pad = Turned(0, .1, 0, 6, .2, 3, 0);
        foreach (var (yaw, keepsOwn) in new[] { (1.0, true), (1.4, false), (5.0, false) }) {
            var fitted = ObjectMarkingGeometry.BoxAlong(pad, Yawed(yaw));
            Check(keepsOwn ? SameBox(fitted, ObjectMarkingGeometry.Enclose(pad, Yawed(yaw))) : Near3(Edges(fitted), .2, 3, 6), "pad fit at yaw " + yaw);
        }
        var ring = Enumerable.Range(0, 32).Select(k => new WorldPoint(5 * Math.Cos(Math.PI * (k / 2) / 8), (k & 1) * 8, 5 * Math.Sin(Math.PI * (k / 2) / 8))).ToArray();
        foreach (var turn in new[] { 0.0, 5, 11.25 })
            Check(SameBox(ObjectMarkingGeometry.BoxAlong(ring, Yawed(turn)), ObjectMarkingGeometry.Enclose(ring, Yawed(turn))), "round model keeps axes at " + turn);
        var ell = Turned(5, 1, 1, 10, 2, 2, 0).Concat(Turned(1, 1, 5, 2, 2, 10, 0)).ToArray();
        Check(Near3(Edges(ObjectMarkingGeometry.BoxAlong(ell, WorldBasis.World)), 2, 10, 10), "L square to world keeps world box");
    }

    static void TiltedObjectKeepsItsAxes() {
        double t = 10 * Math.PI / 180;
        var tilted = new WorldBasis(new WorldPoint(Math.Cos(25 * Math.PI / 180), 0, Math.Sin(25 * Math.PI / 180)),
            new WorldPoint(-Math.Sin(25 * Math.PI / 180) * Math.Sin(t), Math.Cos(t), Math.Cos(25 * Math.PI / 180) * Math.Sin(t)),
            new WorldPoint(-Math.Sin(25 * Math.PI / 180) * Math.Cos(t), -Math.Sin(t), Math.Cos(25 * Math.PI / 180) * Math.Cos(t)));
        var pad = Turned(0, .1, 0, 6, .2, 3, 0);
        Check(SameBox(ObjectMarkingGeometry.BoxAlong(pad, tilted), ObjectMarkingGeometry.Enclose(pad, tilted)), "tilted object keeps own axes");
        Check(ObjectMarkingGeometry.Stands(Yawed(30)) && ObjectMarkingGeometry.Stands(WorldBasis.World) && !ObjectMarkingGeometry.Stands(tilted), "upright check");
    }

    static void WithoutAnOrientation() {
        var eye = new WorldPoint(0, 120, 20); var view = Camera(eye, 55);
        var first = Turned(0, 1, 100, 2, 2, 2, 0); var second = Turned(14, 1, 114, 2, 2, 2, 0); var third = Turned(-14, 1, 86, 2, 2, 2, 0);
        var boxes = new[] { first, second, third }.Select((c, k) => BoxOf("cube " + k, c)).ToArray();
        var framed = FrameOf(new WorldPoint(0, 0, 100), eye, boxes, view, null, true);
        var along = ObjectMarkingGeometry.BoxAlong(first.Concat(second).Concat(third), WorldBasis.World);
        var single = FrameOf(new WorldPoint(0, 0, 100), eye, new[] { BoxOf("along", along) }, view);
        Check(framed.Frame.HasValue && Math.Abs(Shoelace(framed.Outline) - Shoelace(single.Outline)) < 1e-6 * Shoelace(single.Outline), "without orientation lies along boxes");
        Check(Edges(along).Last() > 40 && Edges(along).Skip(1).First() < 3, "diagonal box is long and narrow");
        var far = new WorldPoint(0, 300, -100); var farView = Camera(far, 60);
        var frames = boxes.Select(b => ObjectMarkingGeometry.Frame(b.Center, far, new[] { b }, farView, View, null, Double.PositiveInfinity)).ToArray();
        var group = ObjectMarkingGeometry.GroupFrame(far, boxes.Select(b => b.Center).ToArray(), frames, null, null, farView, View);
        var alone = ObjectMarkingGeometry.Frame(new WorldPoint(0, 0, 100), far, new[] { BoxOf("along", along) }, farView, View, null, Double.PositiveInfinity);
        Check(group.Frame.HasValue && Math.Abs(Shoelace(group.Outline) - Shoelace(alone.Outline)) < 1e-6 * Shoelace(alone.Outline), "group without anchor lies along boxes");
    }

    static void PartByPart() {
        var rng = new Random(38);
        var points = Enumerable.Range(0, 2000).Select(_ => {
            double a = rng.NextDouble() * 40 - 20, b = rng.NextDouble() * 4 - 2;
            return new WorldPoint(a * Math.Cos(.6) - b * Math.Sin(.6), rng.NextDouble() * 6, a * Math.Sin(.6) + b * Math.Cos(.6));
        }).ToArray();
        foreach (var axes in new[] { WorldBasis.World, Yawed(12), new WorldBasis(new WorldPoint(1, 0, 0), new WorldPoint(0, Math.Cos(.3), Math.Sin(.3)), new WorldPoint(0, -Math.Sin(.3), Math.Cos(.3))) }) {
            var builder = new BoxAlongBuilder(axes);
            for (int at = 0; at < points.Length; at += 300) builder.Add(points.Skip(at).Take(300));
            Check(SameBox(builder.Box, ObjectMarkingGeometry.BoxAlong(points, axes)), "part-by-part equals whole-mesh fit");
        }
        Check(new BoxAlongBuilder(WorldBasis.World).Box == null, "empty builder has no box");
    }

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
        var framed = FrameOf(new WorldPoint(0, 0, 100), eye, boxes, view, root, true);
        var rootBox = ObjectMarkingGeometry.Enclose(pieces.SelectMany(c => c), root);
        Check(!SameBox(ObjectMarkingGeometry.BoxAlong(pieces.SelectMany(c => c), root), rootBox) && framed.Box != null && SameBox(framed.Box, rootBox), "scattered pieces keep root axes");
        var deck = new[] { Turned(-7.5 * Math.Cos(72 * Math.PI / 180), 1, 100 + 7.5 * Math.Sin(72 * Math.PI / 180), 15, 2, 10, -72), Turned(7.5 * Math.Cos(72 * Math.PI / 180), 1, 100 - 7.5 * Math.Sin(72 * Math.PI / 180), 15, 2, 10, -72) };
        var deckFrame = FrameOf(new WorldPoint(0, 0, 100), eye, deck.Select((c, k) => BoxOf("slab " + k, c)).ToArray(), view, root, true);
        Check(deckFrame.Box != null && Near3(Edges(deckFrame.Box), 2, 10, 30), "coherent deck lies along deck");
        var far = new WorldPoint(0, 200, -100); var farView = Camera(far, 60);
        var frames = boxes.Select(b => ObjectMarkingGeometry.Frame(b.Center, far, new[] { b }, farView, View, null, Double.PositiveInfinity)).ToArray();
        var group = ObjectMarkingGeometry.GroupFrame(far, boxes.Select(b => b.Center).ToArray(), frames, root, null, farView, View);
        var rootFrame = ObjectMarkingGeometry.Frame(new WorldPoint(0, 0, 100), far, new[] { BoxOf("root axes", rootBox) }, farView, View, null, Double.PositiveInfinity);
        Check(group.Frame.HasValue && Math.Abs(Shoelace(group.Outline) - Shoelace(rootFrame.Outline)) < 1e-6 * Shoelace(rootFrame.Outline), "group of scattered pieces keeps root axes");
    }

    static void SpreadContainerHasNoEnclosingFrame() {
        var eye = new WorldPoint(0, 150, -200); var view = Camera(eye, 30);
        var boxes = new[] { Turned(-300, 2, 200, 1, 4, .2, 0), Turned(0, 2, 200, 1, 4, .2, 0), Turned(400, 2, 200, 1, 4, .2, 0) }.Select((c, k) => BoxOf("sign " + k, c)).ToArray();
        var framed = FrameOf(new WorldPoint(0, 0, 200), eye, boxes, view, null, true);
        var field = view(new WorldPoint(-150, 0, 200));
        Check(!framed.Frame.HasValue && framed.Outline == null && framed.Box == null && !framed.Marker.HasValue
            && !ObjectMarkingGeometry.Contains(framed.Outline, View.X + (field.X / field.W + 1) * View.Width / 2, View.Y + (1 - field.Y / field.W) * View.Height / 2), "spread container has no enclosing frame");
        var far = new WorldPoint(0, 400, -300); var farView = Camera(far, 45);
        var frames = boxes.Select(b => ObjectMarkingGeometry.Frame(b.Center, far, new[] { b }, farView, View, null, Double.PositiveInfinity)).ToArray();
        Check(ObjectMarkingGeometry.GroupFrame(far, boxes.Select(b => b.Center).ToArray(), frames, null, null, farView, View) is var group && group.Spread && !group.Frame.HasValue, "spread group has no frame");
        var station = new[] { Turned(-14, 3, 200, 1, 1, .2, 0), Turned(14, 3, 200, 1, 1, .2, 0), Turned(0, 5, 206, 2, 1, .2, 0) }.Select((c, k) => BoxOf("clock " + k, c)).ToArray();
        Check(FrameOf(new WorldPoint(0, 0, 200), eye, station, view, null, true).Frame.HasValue, "grouped boxes together keep frame");
        var stationFrames = station.Select(b => ObjectMarkingGeometry.Frame(b.Center, far, new[] { b }, farView, View, null, Double.PositiveInfinity)).ToArray();
        Check(!ObjectMarkingGeometry.GroupFrame(far, station.Select(b => b.Center).ToArray(), stationFrames, null, null, farView, View).Spread, "station group is not spread");
    }

    static void GroupDistanceToItsBox() {
        var trestle = Turned(0, 4, 1000, 60, 8, 6, 45);
        double d = 150, h = Math.Sqrt(.5);
        var eye = new WorldPoint(d * h, 4, 1000 - d * h); var view = Camera(eye, 0);
        var frame = ObjectMarkingGeometry.Frame(new WorldPoint(0, 0, 1000), eye, new[] { BoxOf("trestle", trestle) }, view, View, null, Double.PositiveInfinity);
        var group = ObjectMarkingGeometry.GroupFrame(eye, new[] { new WorldPoint(0, 0, 1000) }, new[] { frame }, null, null, view, View);
        Check(Math.Abs(group.Distance - (d - 3)) < 1e-6 && group.Shows == GroupShows.MarkerAndFrame
            && Math.Abs(group.Center.X) < 1e-6 && Math.Abs(group.Center.Y - 4) < 1e-6 && Math.Abs(group.Center.Z - 1000) < 1e-6, "group distance and center use box");
    }

    static void GroupFrameFollowsItsObjects() {
        var eye = new WorldPoint(0, 300, -100); var view = Camera(eye, 60);
        var trestle = Turned(0, 4, 100, 60, 8, 6, 35);
        var frame = ObjectMarkingGeometry.Frame(new WorldPoint(0, 0, 100), eye, new[] { BoxOf("trestle", trestle) }, view, View, null, Double.PositiveInfinity);
        var pivot = new WorldPoint(25, 0, 80);
        var group = ObjectMarkingGeometry.GroupFrame(eye, new[] { pivot }, new[] { frame }, WorldBasis.World, null, view, View);
        var alone = ObjectMarkingGeometry.Frame(new WorldPoint(0, 0, 100), eye, new[] { BoxOf("trestle", trestle) }, view, View, null, Double.PositiveInfinity);
        Check(group.Frame.HasValue && Math.Abs(Shoelace(group.Outline) - Shoelace(alone.Outline)) < .02 * Shoelace(alone.Outline), "group box leaves apart pivot out");
        var controller = new WorldPoint(0, 0, 130);
        var held = ObjectMarkingGeometry.GroupFrame(eye, new[] { pivot, controller }, new[] { frame, null }, WorldBasis.World, null, view, View);
        var spot = view(controller);
        Check(held.Frame.HasValue && ObjectMarkingGeometry.Contains(held.Outline, View.X + (spot.X / spot.W + 1) * View.Width / 2, View.Y + (1 - spot.Y / spot.W) * View.Height / 2), "boxless object counts with pivot");
    }
}
