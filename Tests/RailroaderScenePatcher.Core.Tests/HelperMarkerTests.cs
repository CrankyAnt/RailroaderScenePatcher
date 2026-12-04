// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

// Invisible scene objects, light-only and collider-only, show a helper marker: a square marker at the pivot and a frame
// for the colliders' bounds, which follows the object's physical placement and is never written anywhere.
static class HelperMarkerTests {
    static readonly ScreenRect View = new ScreenRect(0, 0, 2560, 1440);
    const double Near = .3, Far = 20000;
    static ClipPoint Camera(WorldPoint p) =>
        new ClipPoint(p.X * View.Height / View.Width, p.Y, (Far + Near) / (Far - Near) * p.Z - 2 * Far * Near / (Far - Near), p.Z);
    static readonly WorldPoint Eye = new WorldPoint(0, 0, 0);
    static ObjectMarkingBox Box(string name, double x, double y, double z, double e, ObjectMarkingBoxKind kind = ObjectMarkingBoxKind.Mesh, Func<double, double, double?> ground = null) =>
        new ObjectMarkingBox(name, new WorldPoint(x, y, z), new WorldPoint(e, e, e), null, kind, ground);
    static bool Near1(double a, double b) => Math.Abs(a - b) < .01;
    static HelperCollider Solid(params MarkingLink[] chain) => new HelperCollider(true, false, false, chain);
    static readonly MarkingLink On = new MarkingLink(true, false), Off = new MarkingLink(false, false), Culled = new MarkingLink(false, true);

    internal static void Run() {
        ShowsRules();
        FramingRules();
        AFarLargerColliderDoesNotOutlineTheObject();
        ALightOnlyAndColliderBounds();
        ACollidersOnlyObjectGetsItsColliderFrame();
        DistanceAndCameraRules();
        SelectInWorldPicksTheObjectByItsHelperMarker();
        TheMarkerFollowsPlacementPreviewAndUndoAndIsNeverWritten();
    }

    static void ShowsRules() {
        var anchor = new WorldPoint(0, 0, 50);
        foreach (var (boxes, waiting, hiddenUnknown, expected, label) in new[] {
            (Array.Empty<ObjectMarkingBox>(), false, 0, true, "no renderers"),
            (new[] { Box("beam", 0, 0, 50, 2, ObjectMarkingBoxKind.Effect) }, false, 0, true, "effect-only light"),
            (new[] { Box("shadow", 0, 0, 50, 2, ObjectMarkingBoxKind.ShadowsOnly) }, false, 0, true, "shadows-only"),
            (new[] { Box("mesh", 0, 0, 50, 2) }, false, 0, false, "visible mesh"),
            (new[] { Box("mesh", 0, 0, 50, 2), Box("beam", 0, 0, 50, 2, ObjectMarkingBoxKind.Effect) }, false, 0, false, "mesh + effect"),
            (Array.Empty<ObjectMarkingBox>(), false, 1, false, "static-batched hidden unknown box"),
            (Array.Empty<ObjectMarkingBox>(), true, 0, false, "waiting on renderer read")
        }) {
            var frame = ObjectMarkingGeometry.Frame(anchor, Eye, boxes, Camera, View, null);
            Check(HelperMarkers.Shows(frame, waiting, hiddenUnknown) == expected, "Shows: " + label);
        }
    }

    static void FramingRules() {
        foreach (var (colliders, expected, label) in new[] {
            (new[] {
                Solid(On, On),
                new HelperCollider(false, false, false, new[] { On }),
                Solid(Off, On),
                Solid(Culled, On),
                Solid(On, Off),
                new HelperCollider(true, false, true, new[] { On }),
            }, new[] { 0, 3 }, "on or culled-off solids only, no terrain"),
            (new[] { new HelperCollider(true, false, true, new[] { On }) }, Array.Empty<int>(), "terrain alone"),
            (new[] { new HelperCollider(true, true, false, new[] { On }), Solid(On) }, new[] { 1 }, "triggers ignored beside solid"),
            (new[] { new HelperCollider(true, true, false, new[] { On }), new HelperCollider(false, true, false, new[] { On }) }, new[] { 0 }, "enabled triggers when no solid")
        }) Check(HelperMarkers.Framing(colliders).SequenceEqual(expected), "Framing: " + label);
    }

    static void AFarLargerColliderDoesNotOutlineTheObject() {
        var pivot = new WorldPoint(0, 0, 50);
        var spot = Box("spot", 0, 1, 50, 1);
        var alone = HelperMarkers.Mark(pivot, Eye, new[] { spot }, Camera, View);
        var zone = HelperMarkers.Mark(pivot, Eye, new[] { spot, Box("zone", 0, 1, 60, 100), Box("terrain", 0, -5, 50, 1000) }, Camera, View);
        Check(zone.Frame.HasValue && Near1(zone.Frame.Value.Width, alone.Frame.Value.Width) && Near1(zone.Frame.Value.Height, alone.Frame.Value.Height),
            "far larger collider does not outline");
        var apart = HelperMarkers.Mark(pivot, Eye, new[] { spot, Box("apart", 30, 1, 50, 1) }, Camera, View);
        Check(apart.Frame.HasValue && Near1(apart.Frame.Value.Width, alone.Frame.Value.Width), "distant collider does not outline");
    }

    static void ALightOnlyAndColliderBounds() {
        var light = HelperMarkers.Mark(new WorldPoint(2, 1, 50), Eye, Array.Empty<ObjectMarkingBox>(), Camera, View);
        Check(light.Marker.HasValue && Near1(light.Marker.Value.X, 1308.8) && Near1(light.Marker.Value.Y, 705.6), "marker on light pivot");
        Check(!light.ColliderFrame && light.Frame.HasValue && Near1(light.Frame.Value.Width, 32) && Near1(light.Frame.Value.Height, 32)
            && Near1(light.Frame.Value.X + 16, 1308.8) && Near1(light.Frame.Value.Y + 16, 705.6) && Near1(light.Distance, Math.Sqrt(2505)), "least 32x32 frame centered on marker");

        var pivot = new WorldPoint(0, 0, 50);
        var mark = HelperMarkers.Mark(pivot, Eye, new[] { Box("collider", 0, 1, 50, 1) }, Camera, View);
        Check(mark.ColliderFrame && mark.Frame.HasValue && Near1(mark.Frame.Value.Y, 720 * (1 - 2.0 / 49) - 4) && Near1(mark.Frame.Value.Bottom, 724)
            && Near1(mark.Frame.Value.Width, 2 * 1280 * .5625 / 49 + 8) && mark.Marker.HasValue && Near1(mark.Marker.Value.X, 1280) && Near1(mark.Marker.Value.Y, 720), "collider bounds framed with marker on pivot");
        var buried = HelperMarkers.Mark(pivot, Eye, new[] { Box("collider", 0, 1, 50, 1, ground: (_, _) => 1.5) }, Camera, View);
        Check(buried.Frame.HasValue && Near1(buried.Frame.Value.Y, mark.Frame.Value.Y) && Near1(buried.Frame.Value.Bottom, mark.Frame.Value.Bottom), "collider frame never cut at ground");
        var two = HelperMarkers.Mark(pivot, Eye, new[] { Box("a", -1, 1, 50, 1), Box("b", 1, 1, 50, 1) }, Camera, View);
        Check(two.Frame.HasValue && Near1(two.Frame.Value.X, 1280 - 2 * 1280 * .5625 / 49 - 4) && Near1(two.Frame.Value.Right, 1280 + 2 * 1280 * .5625 / 49 + 4), "adjacent colliders framed together");
    }

    static void ACollidersOnlyObjectGetsItsColliderFrame() {
        var pivot = new WorldPoint(0, 0, 50);
        Check(HelperMarkers.Shows(ObjectMarkingGeometry.Frame(pivot, Eye, Array.Empty<ObjectMarkingBox>(), Camera, View, null), false, 0), "collider-only shows helper marker");
        var facts = new[] { new HelperCollider(true, false, true, new[] { On }), Solid(On), new HelperCollider(false, false, false, new[] { On }), Solid(On) };
        var cube = (from x in new[] { -1.0, 1 } from y in new[] { 0.0, 2 } from z in new[] { 49.0, 51 } select new WorldPoint(x, y, z)).ToList();
        var read = new List<int>();
        IReadOnlyList<WorldPoint> Corners(int i) { read.Add(i); if (i == 3) throw new InvalidOperationException("collider destroyed"); return cube; }
        var boxes = HelperMarkers.ColliderBoxes(HelperMarkers.Framing(facts), Corners);
        Check(read.SequenceEqual(new[] { 1, 3 }) && boxes.Count == 1 && boxes[0].Name == "collider #1"
            && Near1(boxes[0].Center.Y, 1) && Near1(boxes[0].Center.Z, 50) && Near1(boxes[0].Extents.X, 1) && Near1(boxes[0].Extents.Y, 1) && boxes[0].Oriented.Count == 8,
            "only counted colliders read and surviving box built");
        var mark = HelperMarkers.Mark(pivot, Eye, boxes, Camera, View);
        Check(mark.ColliderFrame && mark.Frame.HasValue && Near1(mark.Frame.Value.Y, 720 * (1 - 2.0 / 49) - 4) && Near1(mark.Frame.Value.Bottom, 724)
            && Near1(mark.Frame.Value.Width, 2 * 1280 * .5625 / 49 + 8) && mark.Marker.HasValue && Near1(mark.Marker.Value.X, 1280) && Near1(mark.Marker.Value.Y, 720), "collider-only gets collider frame");
        Check(HelperMarkers.ColliderBoxes(new[] { 0 }, _ => cube.Take(7).ToArray()).Count == 0 && HelperMarkers.ColliderBoxes(new[] { 0 }, _ => null).Count == 0, "incomplete corners omitted");
        var terrainOnly = HelperMarkers.Mark(pivot, Eye, HelperMarkers.ColliderBoxes(HelperMarkers.Framing(new[] { facts[0] }), Corners), Camera, View);
        Check(!terrainOnly.ColliderFrame && terrainOnly.Frame.HasValue && Near1(terrainOnly.Frame.Value.Width, 32), "terrain-only keeps least frame");
    }

    static void DistanceAndCameraRules() {
        foreach (var (z, boxes, limit, expMarker, expFrame, expCollider, label) in new[] {
            (600.0, Array.Empty<ObjectMarkingBox>(), ObjectMarkingGeometry.FrameDistance, true, false, false, "far light"),
            (600.0, new[] { Box("collider", 0, 1, 600, 1) }, ObjectMarkingGeometry.FrameDistance, true, false, false, "far collider"),
            (600.0, new[] { Box("collider", 0, 1, 600, 1) }, Double.PositiveInfinity, true, true, true, "inspected far collider"),
            (-10.0, Array.Empty<ObjectMarkingBox>(), ObjectMarkingGeometry.FrameDistance, false, false, false, "behind camera")
        }) {
            var m = HelperMarkers.Mark(new WorldPoint(0, 0, z), Eye, boxes, Camera, View, limit);
            Check(m.Marker.HasValue == expMarker && m.Frame.HasValue == expFrame && m.ColliderFrame == expCollider, label);
        }
    }

    static void SelectInWorldPicksTheObjectByItsHelperMarker() {
        var spot = HelperMarkers.Mark(new WorldPoint(0, 0, 50), Eye, new[] { Box("collider", 0, 2, 50, 2) }, Camera, View);
        var light = HelperMarkers.Mark(new WorldPoint(8, 0, 50), Eye, Array.Empty<ObjectMarkingBox>(), Camera, View);
        PickTarget Target(HelperMarking m, double x, double y) => new PickTarget(m.Marker.Value.X, m.Marker.Value.Y, true, ObjectMarkingGeometry.Contains(m.Outline, x, y));
        WorldPickResult Click(double x, double y) => WorldPick.Resolve(x, y, new[] { Target(spot, x, y), Target(light, x, y), new PickTarget(400, 400, true, false) }, new PickGroup[0]);
        foreach (var (x, y, expected, label) in new[] {
            (spot.Marker.Value.X, spot.Marker.Value.Y, 0, "click on collider marker"),
            (light.Marker.Value.X + 3, light.Marker.Value.Y - 3, 1, "click on light marker"),
            (1280.0, 720 * (1 - 3.0 / 48), 0, "click inside collider frame")
        }) {
            var res = Click(x, y);
            Check(res.Objects.Count == 1 && res.Objects[0] == expected, label);
        }
    }

    static void TheMarkerFollowsPlacementPreviewAndUndoAndIsNeverWritten() {
        var target = new TargetIdentity("s", "p", "c");
        var scene = new Scene();
        var box = new Box { Position = new[] { 7.0, 2.0, 3.0 }, Rotation = new[] { 0.0, 0.0, 0.0, 1.0 } };
        scene.Objects["p"] = new List<object> { box };
        scene.Observations = () => new[] { new SceneObservation(box, target, "board", box.Active, scene.Read(box).Placement.Position, box.Rotation,
            Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), "placement") };
        var store = new Store(); var history = new NativeMapEditor();
        var engine = new PatchEngine(scene); var session = new PatchEditingSession(engine, history, store); history.Session = session;
        var inventory = new SceneInventory(scene); inventory.Refresh();
        HelperMarking Mark() => HelperMarkers.Mark(new WorldPoint(box.Position[0], box.Position[1], box.Position[2] + 50), Eye, Array.Empty<ObjectMarkingBox>(), Camera, View);
        double ScreenX(double x) => 1280 * (1 + x * .5625 / 53);
        Check(Near1(Mark().Marker.Value.X, ScreenX(7)), "marker at initial placement");
        var gesture = new PlacementGesture(engine, session, target, inventory.Pin(inventory.Entries[0]));
        Check(gesture.Preview(new Placement(new[] { 112.0, 2.0, 3.0 }, new[] { 0.0, 0.0, 0.0, 1.0 })).Applied && Near1(Mark().Marker.Value.X, ScreenX(12)), "marker follows preview");
        Check(gesture.Complete().Applied && Near1(Mark().Marker.Value.X, ScreenX(12)), "marker stays on complete");
        var modification = (JObject)JObject.Parse(session.ScenePatchFileText)["modifications"].First.First;
        Check(modification.Properties().All(p => p.Name == "target" || p.Name == "placement" || p.Name == "dependsOn")
            && session.ScenePatchFileText.IndexOf("helper", StringComparison.OrdinalIgnoreCase) < 0, "no helper marker written to scene patch file");
        history.Undo(); Check(Near1(Mark().Marker.Value.X, ScreenX(7)), "marker returns on Undo");
        history.Redo(); Check(Near1(Mark().Marker.Value.X, ScreenX(12)), "marker moves on Redo");
    }
}
