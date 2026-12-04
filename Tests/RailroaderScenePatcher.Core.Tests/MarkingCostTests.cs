// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Scene;

static class MarkingCostTests {
    static readonly ScreenRect View = new ScreenRect(0, 0, 2560, 1440);
    const double Near = .3, Far = 20000;

    static Func<WorldPoint, ClipPoint> LookAt(WorldPoint eye, WorldPoint at, double fov = 60) {
        double t = Math.Tan(fov * Math.PI / 360), aspect = View.Width / View.Height;
        double fx = at.X - eye.X, fy = at.Y - eye.Y, fz = at.Z - eye.Z, fl = Math.Sqrt(fx * fx + fy * fy + fz * fz);
        fx /= fl; fy /= fl; fz /= fl;
        double rx = fz, rz = -fx, rl = Math.Sqrt(rx * rx + rz * rz);
        rx /= rl; rz /= rl;
        double ux = fy * rz, uy = fz * rx - fx * rz, uz = -fy * rx;
        return q => {
            double dx = q.X - eye.X, dy = q.Y - eye.Y, dz = q.Z - eye.Z;
            double depth = dx * fx + dy * fy + dz * fz, right = dx * rx + dz * rz, up = dx * ux + dy * uy + dz * uz;
            return new ClipPoint(right / (t * aspect), up / t, (Far + Near) / (Far - Near) * depth - 2 * Far * Near / (Far - Near), depth);
        };
    }
    static ObjectMarkingBox Box(string name, double x, double y, double z, double ex, double ey, double ez, Func<double, double, double?> ground = null, IReadOnlyList<WorldPoint> oriented = null) =>
        new ObjectMarkingBox(name, new WorldPoint(x, y, z), new WorldPoint(ex, ey, ez), oriented, ObjectMarkingBoxKind.Mesh, ground);
    static WorldPoint[] Turned(double x, double y, double z, double ex, double ey, double ez, double degrees) {
        double a = degrees * Math.PI / 180, c = Math.Cos(a), s = Math.Sin(a);
        var corners = new WorldPoint[8];
        for (var i = 0; i < 8; i++) {
            double lx = ((i & 1) == 0 ? -1 : 1) * ex, ly = ((i & 2) == 0 ? -1 : 1) * ey, lz = ((i & 4) == 0 ? -1 : 1) * ez;
            corners[i] = new WorldPoint(x + c * lx + s * lz, y + ly, z - s * lx + c * lz);
        }
        return corners;
    }
    static bool Near1(double a, double b) => (Double.IsNaN(a) && Double.IsNaN(b)) || Math.Abs(a - b) < 1e-6;
    static bool SamePoint(WorldPoint? a, WorldPoint? b) => a.HasValue == b.HasValue && (!a.HasValue || (Near1(a.Value.X, b.Value.X) && Near1(a.Value.Y, b.Value.Y) && Near1(a.Value.Z, b.Value.Z)));
    static bool SameRect(ScreenRect? a, ScreenRect? b) => a.HasValue == b.HasValue && (!a.HasValue || (Near1(a.Value.X, b.Value.X) && Near1(a.Value.Y, b.Value.Y) && Near1(a.Value.Width, b.Value.Width) && Near1(a.Value.Height, b.Value.Height)));
    static bool SameOutline(IReadOnlyList<ScreenPoint> a, IReadOnlyList<ScreenPoint> b) =>
        (a == null && b == null) || (a != null && b != null && a.Count == b.Count && a.Select((p, i) => Near1(p.X, b[i].X) && Near1(p.Y, b[i].Y)).All(x => x));
    static bool SameBounds(WorldBox? a, WorldBox? b) => a.HasValue == b.HasValue && (!a.HasValue || (SamePoint(a.Value.Min, b.Value.Min) && SamePoint(a.Value.Max, b.Value.Max)));
    static void Same(ObjectMarkingFrame kept, ObjectMarkingFrame fresh, string what) {
        var a = Lent(kept); var b = Lent(fresh);
        Check(SameRect(kept.Frame, fresh.Frame) && SameOutline(kept.Outline, fresh.Outline) && SamePoint(kept.Marker, fresh.Marker)
            && Near1(kept.Distance, fresh.Distance) && SameBounds(kept.Bounds, fresh.Bounds)
            && SamePoint(a.Center, b.Center) && Near1(a.Distance, b.Distance), what + ": kept piece differs");
    }
    static GroupMarking Lent(ObjectMarkingFrame frame) => ObjectMarkingGeometry.GroupFrame(new WorldPoint(5000, 50, 5000), new[] { new WorldPoint(-9999, 0, -9999) },
        new[] { frame }, null, null, _ => new ClipPoint(0, 0, 0, 1), View);

    public static void Run() {
        KeptPieceGivesTheFreshFrame();
        OutsideTheViewAndFarReadNoGround();
        StillCameraReusesItsPass();
        DiagnosticsOncePerCameraRest();
        RepeatedObservationKeepsOneEntry();
        KeptGroupPieceGivesTheFreshGroupFrame();
        GroupPieceHoldsWhileItsObjectsStay();
        FrameCheckSkipsARendererLostAfterACrossingMove();
    }

    static void FrameCheckSkipsARendererLostAfterACrossingMove() {
        var cached = new[] { new[] { "old crossbuck" }, new[] { "other crossbuck" }, new[] { "pad" } };
        var oldCrossbuck = cached[0];
        var lines = WorldMarkingDiagnostics.RendererLines(cached, r => r != null && r != oldCrossbuck,
            (r, i) => r == oldCrossbuck ? throw new NullReferenceException("destroyed") : i + ": " + r[0]);
        Check(lines.SequenceEqual(new[] { "1: other crossbuck", "2: pad" }), "surviving renderers keep original indices");
    }

    static bool SameGroup(GroupMarking a, GroupMarking b) =>
        Near1(a.Distance, b.Distance) && SamePoint(a.Center, b.Center) && SamePoint(a.Marker, b.Marker) && SameRect(a.Frame, b.Frame) && SameOutline(a.Outline, b.Outline) && a.Spread == b.Spread && a.Shows == b.Shows;
    static void KeptGroupPieceGivesTheFreshGroupFrame() {
        Func<double, double, double?> slope = (x, _) => x * .05;
        var eye0 = new WorldPoint(0, 50, -300); var cam0 = LookAt(eye0, new WorldPoint(0, 0, 0));
        var frames = new[] {
            ObjectMarkingGeometry.Frame(new WorldPoint(0, 0, 0), eye0, new[] { Box("hall", 0, 4, 0, 10, 4, 6, slope) }, cam0, View, null, Double.PositiveInfinity),
            ObjectMarkingGeometry.Frame(new WorldPoint(30, 0, 10), eye0, new[] { Box("shed", 30, 2, 10, 4, 2, 4, slope) }, cam0, View, null, Double.PositiveInfinity),
            null,
            ObjectMarkingGeometry.Frame(new WorldPoint(-40, 0, 0), eye0, new[] { Box("span", -40, 0, 0, 30, .1, 2) }, cam0, View, null, Double.PositiveInfinity),
        };
        var anchors = new[] { new WorldPoint(0, 0, 0), new WorldPoint(30, 0, 10), new WorldPoint(12, 3, -8), new WorldPoint(-40, 0, 0) };
        var listed = new[] { true, true, true, false };
        WorldBasis? axes = new WorldBasis(new WorldPoint(.966, 0, -.259), new WorldPoint(0, 1, 0), new WorldPoint(.259, 0, .966));
        var piece = ObjectMarkingGeometry.GroupPieceOf(anchors, frames, axes, listed);
        var compared = 0; var shows = new HashSet<GroupShows>();
        foreach (var distance in new[] { 40.0, 110, 140, 300, 480, 520, 1500 })
            for (var angle = 0; angle < 360; angle += 45) {
                var a = angle * Math.PI / 180;
                var eye = new WorldPoint(Math.Cos(a) * distance, 10 + distance / 6, Math.Sin(a) * distance);
                foreach (var at in new[] { new WorldPoint(0, 0, 0), new WorldPoint(0, 0, 400) }) {
                    var project = LookAt(eye, at);
                    var kept = ObjectMarkingGeometry.GroupFrame(piece, eye, slope, project, View);
                    var fresh = ObjectMarkingGeometry.GroupFrame(eye, anchors, frames, axes, slope, project, View, listed);
                    Check(SameGroup(kept, fresh), "kept group matches fresh");
                    shows.Add(fresh.Shows); compared++;
                }
            }
        Check(compared == 112 && shows.Count == 3, "covers all GroupShows modes");
    }

    static void GroupPieceHoldsWhileItsObjectsStay() {
        var eye = new WorldPoint(0, 50, -300); var project = LookAt(eye, new WorldPoint(0, 0, 0));
        var hall = ObjectMarkingGeometry.PieceOf(new WorldPoint(0, 0, 0), new[] { Box("hall", 0, 4, 0, 10, 4, 6) });
        var frames = new[] { ObjectMarkingGeometry.Frame(hall, eye, project, View, null), null };
        var anchors = new[] { new WorldPoint(0, 0, 0), new WorldPoint(12, 3, -8) };
        var piece = ObjectMarkingGeometry.GroupPieceOf(anchors, frames, null, null);
        var otherCamera = new WorldPoint(100, 20, 0);
        var again = new[] { ObjectMarkingGeometry.Frame(hall, otherCamera, LookAt(otherCamera, new WorldPoint(0, 0, 0)), View, null), null };
        var moved = ObjectMarkingGeometry.PieceOf(new WorldPoint(0, 0, 0), new[] { Box("hall", 0, 4, 1, 10, 4, 6) });
        foreach (var (testAnchors, testFrames, testAxes, testListed, expected, label) in new[] {
            (new[] { new WorldPoint(0, 0, 0), new WorldPoint(12, 3, -8) }, again, (WorldBasis?)null, (bool[])null, true, "same boxes from another camera"),
            (new[] { new WorldPoint(0, 0, 0), new WorldPoint(12, 3, -7) }, again, null, null, false, "moved boxless object"),
            (anchors, new[] { ObjectMarkingGeometry.Frame(moved, eye, project, View, null), null }, null, null, false, "remeasured object"),
            (anchors, frames, new WorldBasis(new WorldPoint(0, 0, 1), new WorldPoint(0, 1, 0), new WorldPoint(-1, 0, 0)), null, false, "turned anchor"),
            (anchors, frames, null, new[] { true, false }, false, "changed counted list")
        }) Check(piece.Holds(testAnchors, testFrames, testAxes, testListed) == expected, "GroupPiece.Holds: " + label);
    }

    static void RepeatedObservationKeepsOneEntry() {
        var kept = new KeptGeometry<int>(3);
        object building = new object(), lamp = new object(), crossing = new object(), pad = new object(), buck = new object();
        for (var repaint = 0; repaint < 1000; repaint++) {
            var key = new MarkingKey(building, null, null, "Scene object");
            if (!kept.TryGet(key, out _)) kept.Keep(key, repaint);
            var part = new MarkingKey(crossing, new List<object> { pad, buck }, new List<object> { pad }, "Grade crossing");
            if (!kept.TryGet(part, out _)) kept.Keep(part, repaint);
        }
        Check(kept.Count == 2 && kept.TryGet(new MarkingKey(building, null, null, "Scene object"), out var first) && first == 0
            && !kept.TryGet(new MarkingKey(crossing, new List<object> { pad }, null, "Grade crossing"), out _)
            && !kept.TryGet(new MarkingKey(building, null, null, "Child object"), out _), "KeptGeometry keys by handle, parts, and family");
        kept.Keep(new MarkingKey(lamp, null, null, "Scene object"), 1); Check(kept.Count == 3, "third entry");
        kept.Keep(new MarkingKey(new object(), null, null, "Scene object"), 1); Check(kept.Count == 1, "resets past limit");
        kept.RemoveWhere(_ => true); Check(kept.Count == 0, "RemoveWhere clears");
    }

    static void KeptPieceGivesTheFreshFrame() {
        Func<double, double, double?> slope = (x, _) => x * .05;
        var objects = new[] {
            ("station", new WorldPoint(0, 0, 0), new[] { Box("hall", 0, 4, 0, 10, 4, 6, slope), Box("wing", 14, 3, 0, 4, 3, 4, slope), Box("chimney", 3, 10, 2, .5f, 2, .5f, slope) }, (WorldBasis?)null, false),
            ("shed", new WorldPoint(40, 0, 30), new[] { Box("shed", 40, 2, 30, 4, 2, 4, slope, Turned(40, 2, 30, 3, 2, 2, 30)) }, (WorldBasis?)new WorldBasis(new WorldPoint(.866, 0, -.5), new WorldPoint(0, 1, 0), new WorldPoint(.5, 0, .866)), false),
            ("crossing", new WorldPoint(-30, 0, 10), new[] { Box("gate", -30, 2, 10, 1, 2, 1), Box("pad", -34, .1, 10, 3, .1, 2), Box("sign", -26, 1.5, 12, .3, 1.5, .1) }, (WorldBasis?)null, true),
        };
        var eyes = (from d in new[] { 15.0, 60, 240, 480, 520, 900 } from angle in Enumerable.Range(0, 12).Select(i => i * 30.0)
                    let a = angle * Math.PI / 180
                    select new WorldPoint(Math.Cos(a) * d, 3 + d / 8, Math.Sin(a) * d)).ToList();
        var targets = new[] { new WorldPoint(0, 0, 0), new WorldPoint(300, 0, 0), new WorldPoint(0, 0, -300), new WorldPoint(0, 400, 0) };
        var compared = 0; var culled = 0;
        foreach (var (name, anchor, boxes, basis, whole) in objects) {
            var piece = ObjectMarkingGeometry.PieceOf(anchor, boxes, basis, whole);
            foreach (var eye in eyes)
                foreach (var at in targets) {
                    var project = LookAt(eye, at);
                    foreach (var frameDistance in new[] { ObjectMarkingGeometry.FrameDistance, Double.PositiveInfinity }) {
                        var kept = ObjectMarkingGeometry.Frame(piece, eye, project, View, null, frameDistance);
                        var fresh = ObjectMarkingGeometry.Frame(anchor, eye, boxes, project, View, new List<string>(), frameDistance, basis, whole);
                        Same(kept, fresh, name);
                        compared++;
                        if (!fresh.Frame.HasValue && fresh.Distance <= frameDistance) culled++;
                    }
                }
        }
        Check(compared > 1000 && culled > 100, "covers culled frames within frame distance");
    }

    static void OutsideTheViewAndFarReadNoGround() {
        var reads = 0;
        Func<double, double, double?> ground = (_, _) => { reads++; return 0; };
        var eye = new WorldPoint(0, 2, 0);
        var ahead = LookAt(eye, new WorldPoint(0, 2, 100), 40);
        foreach (var place in new[] { new WorldPoint(0, 2, -100), new WorldPoint(100, 2, 0) }) {
            var piece = ObjectMarkingGeometry.PieceOf(place, new[] { Box("shed", place.X, place.Y, place.Z, 4, 2, 4, ground) });
            var frame = ObjectMarkingGeometry.Frame(piece, eye, ahead, View, null);
            Check(!frame.Frame.HasValue && !frame.Marker.HasValue && Math.Abs(frame.Distance - 96) < 1e-9
                && frame.Bounds.HasValue && SamePoint(Lent(frame).Center, place), "outside view: no frame/marker, keeps distance and bounds");
        }
        Check(reads == 0, "outside view reads no ground");
        var far = ObjectMarkingGeometry.PieceOf(new WorldPoint(0, 0, 800), new[] { Box("shed", 0, 2, 800, 4, 2, 4, ground) });
        var farFrame = ObjectMarkingGeometry.Frame(far, eye, LookAt(eye, new WorldPoint(0, 2, 100)), View, null);
        Check(!farFrame.Frame.HasValue && SamePoint(farFrame.Marker, new WorldPoint(0, 2, 800)) && Math.Abs(farFrame.Distance - 796) < 1e-9 && reads == 0, "far shed reads no ground");
        var front = ObjectMarkingGeometry.PieceOf(new WorldPoint(0, 2, 100), new[] { Box("shed", 0, 2, 100, 4, 2, 4, ground) });
        Check(ObjectMarkingGeometry.Frame(front, eye, ahead, View, null).Frame.HasValue && reads > 0, "in-view shed reads ground");
    }

    static void StillCameraReusesItsPass() {
        var reuse = new MarkingReuse(30, 4);
        object candidates = new object(), chosen = new object();
        var view = new double[] { 1, 2, 3, 0, 0, 0, 1 };
        Check(!reuse.Reuses(view, new[] { candidates, chosen }, 10), "nothing reused before Keep");
        reuse.Keep(view, new[] { candidates, chosen }, 10, true);
        foreach (var (cam, inputs, tick, expected, label) in new[] {
            (new double[] { 1, 2, 3, 0, 0, 0, 1 }, new[] { candidates, chosen }, 11, true, "still camera reuses"),
            (view, new[] { candidates, chosen }, 39, true, "reused within age"),
            (view, new[] { candidates, chosen }, 40, false, "remade at max age"),
            (new double[] { 1, 2, 3.01, 0, 0, 0, 1 }, new[] { candidates, chosen }, 11, false, "moved camera remakes"),
            (view, new[] { candidates, new object() }, 11, false, "changed choice remakes"),
            (view, new object[] { candidates, null }, 11, false, "ended choice remakes"),
            (new double[] { 1, 2, 3.000001, 0, 0, 1e-9, 1 }, new[] { candidates, chosen }, 11, true, "sub-millionth jitter stands still")
        }) Check(reuse.Reuses(cam, inputs, tick) == expected, "MarkingReuse: " + label);

        reuse.Keep(view, new[] { candidates, chosen }, 12, false);
        Check(reuse.Reuses(view, new[] { candidates, chosen }, 15) && !reuse.Reuses(view, new[] { candidates, chosen }, 16), "incomplete pass uses shorter age");
        reuse.Keep(view, new[] { candidates, chosen }, 12, true);
        reuse.Forget();
        Check(!reuse.Reuses(view, new[] { candidates, chosen }, 13), "forgotten pass is remade");
    }

    static void DiagnosticsOncePerCameraRest() {
        var pace = new ObservationPace();
        object set1 = new object(), set2 = new object();
        var a = new double[] { 1, 2, 3 }; var b = new double[] { 4, 5, 6 };
        foreach (var (cam, set, expected, label) in new[] {
            (a, set1, false, "first pass not rest"),
            (a, set1, true, "second pass rests"),
            (a, set1, false, "stays at rest once"),
            (b, set1, false, "moving camera does not run"),
            (b, set1, true, "rests again runs"),
            (b, set2, true, "new candidates at rest runs")
        }) Check(pace.Due(cam, set) == expected, "ObservationPace: " + label);
    }
}
