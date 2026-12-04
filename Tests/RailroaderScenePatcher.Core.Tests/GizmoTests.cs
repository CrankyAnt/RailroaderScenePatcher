// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class GizmoTests {
    static readonly TargetIdentity Target = new TargetIdentity("s", "p", "c");
    static Placement At(double x) => new Placement(new[] { x, 2.0, 3.0 }, new[] { 0.0, 0.6, 0.0, 0.8 });
    static Placement Turned(double degrees) { var h = degrees * Math.PI / 360; return new Placement(new[] { 107.0, 2.0, 3.0 }, new[] { 0.0, Math.Sin(h), 0.0, Math.Cos(h) }); }
    static JToken Mods(Fixture f) => JObject.Parse(f.Session.ScenePatchFileText)["modifications"];

    sealed class GizmoScene : Scene, IScene {
        public string Registration = "original registration";
        public double[] RestoredRotation;
        public bool SingleObserve;
        public int Discoveries, Targeted;
        public override bool CanObserveSingle => SingleObserve;
        public override IEnumerable<SceneObservation> Discover() { Discoveries++; return base.Discover(); }
        public override SceneObservation Observe(object handle, TargetIdentity identity) { Targeted++; return base.Discover().FirstOrDefault(o => ReferenceEquals(o.Handle, handle)); }
        object IScene.Capture(object target) => new object[] { Read(target), Registration };
        void IScene.Apply(object target, ObjectState state) { Apply(target, state); Registration = "preview registration"; }
        bool IScene.Restore(object target, object snapshot) {
            var captured = (object[])snapshot; Apply(target, (ObjectState)captured[0]); Registration = (string)captured[1];
            if (RestoredRotation != null) ((Box)target).Rotation = (double[])RestoredRotation.Clone();
            return true;
        }
    }
    sealed class Fixture {
        internal readonly GizmoScene Scene = new GizmoScene();
        internal readonly Box Box = new Box { Position = new[] { 7.0, 2.0, 3.0 }, Rotation = new[] { 0.0, 0.0, 0.0, 1.0 } };
        internal readonly Store Store = new Store();
        internal readonly NativeMapEditor MapEditor = new NativeMapEditor();
        internal readonly PatchEngine Engine;
        internal readonly PatchEditingSession Session;
        internal readonly SceneInventory Inventory;
        internal Fixture(string patch = null, bool singleObserve = false) {
            Store.Patch = patch; Scene.SingleObserve = singleObserve; Scene.Objects["p"] = new List<object> { Box };
            Scene.Observations = () => new[] { new SceneObservation(Box, Target, "board", Box.Active,
                Scene.Read(Box).Placement.Position, Box.Rotation, new[] { "unchanged-binding" }, Array.Empty<string>(), Array.Empty<string>(), "placement") };
            Engine = new PatchEngine(Scene); Session = new PatchEditingSession(Engine, MapEditor, Store); MapEditor.Session = Session;
            Inventory = new SceneInventory(Scene); Inventory.Refresh();
        }
        internal PlacementGesture Begin(bool compared = false) => new PlacementGesture(Engine, Session, Target,
            compared ? Inventory.PinCompared(Inventory.Entries[0]) : Inventory.Pin(Inventory.Entries[0]));
    }

    internal static void Run() {
        CompletedGesturePersistsOneFixedOperation();
        SmallRotationsCompleteAsOperations();
        RestorationVerifiesWithinTheReadBackTolerance();
        RefusalsAreChecksAndOneDragWritesOneError();
        LocalHandlesMoveAndTurnAlongTheObjectsOwnAxes();
        CancelAndOriginShiftRestoreMapState();
        StaleAndFailedPreviewsStayGuarded();
        UnsupportedAndExternalChangesGuardGestures();
        APreviewObservesOnlyTheGestureTarget();
        Console.WriteLine("Gizmo tests passed");
    }

    static void APreviewObservesOnlyTheGestureTarget() {
        var f = new Fixture(singleObserve: true); var g = f.Begin(compared: true);
        f.Scene.Discoveries = 0; f.Scene.Targeted = 0;
        Assert(g.Preview(At(112)).Applied && g.Preview(At(113)).Applied && g.Preview(At(114)).Applied
            && f.Scene.Discoveries == 0 && f.Scene.Targeted >= 3 && f.Box.X == 14
            && g.Complete().Applied && f.Box.X == 14 && f.MapEditor.UndoGroups.Count == 1 && f.Scene.Discoveries == 0,
            "Previews and completion observe target without full discovery");
        f.Inventory.Refresh(); g = f.Begin(compared: true);
        Assert(g.Preview(At(120)).Applied, "Preview before independent change");
        f.Box.X = 55; f.Box.Active = false; var mutations = f.Scene.MutationCalls;
        Assert(!g.Preview(At(121)).Applied && f.Box.X == 55 && !f.Box.Active && f.Scene.MutationCalls == mutations, "Stale preview refuses without overwriting external change");
    }
    static void UnsupportedAndExternalChangesGuardGestures() {
        var f = new Fixture(); var g = f.Begin();
        Assert(g.Preview(At(112)).Applied, "Preview precedes external change");
        f.Box.X = 55; f.Box.Active = false; var mutations = f.Scene.MutationCalls;
        Assert(!g.Complete().Applied && f.Box.X == 55 && !f.Box.Active && f.Scene.MutationCalls == mutations && f.MapEditor.UndoGroups.Count == 0,
            "Stale completion preserves external change without history");

        var patch = Doc("\"future\":{\"target\":{\"scene\":\"s\",\"path\":\"p\",\"component\":\"c\"},\"futureOperation\":true,\"dependsOn\":[]}");
        var u = new Fixture(patch); var refused = false;
        try { u.Begin(); } catch (InvalidOperationException) { refused = true; }
        Assert(refused && u.Scene.MutationCalls == 0 && u.Store.Patch == patch && u.MapEditor.UndoGroups.Count == 0, "Unsupported existing content rejects gesture");
    }
    static void CancelAndOriginShiftRestoreMapState() {
        var f = new Fixture(); var g = f.Begin();
        Assert(g.Preview(At(112)).Applied, "Initial preview applies");
        f.Scene.Origin = 110; f.Box.X -= 10;
        Assert(g.Preview(At(114)).Applied && f.Box.X == 4
            && g.Cancel().Applied && f.Box.X == -3 && f.Box.Rotation[3] == 1 && f.Scene.Registration == "original registration"
            && f.MapEditor.UndoGroups.Count == 0 && !f.MapEditor.IsDirty && f.Store.Patch == null,
            "Cancel restores state at shifted origin without history or dirty state");
        f.Inventory.Refresh(); g = f.Begin();
        Assert(g.Preview(At(116)).Applied && g.Complete().Applied && f.Box.X == 6, "Subsequent gesture commits at new origin");
        f.MapEditor.Undo(); Assert(f.Box.X == -3, "Undo restores prior state at new origin");
    }
    static void StaleAndFailedPreviewsStayGuarded() {
        var f = new Fixture(); var g = f.Begin();
        var replacement = new Box { X = 52, Rotation = new[] { 0.0, 0.0, 0.0, 1.0 } };
        f.Scene.Objects["p"] = new List<object> { replacement };
        Assert(!g.Preview(At(112)).Applied && f.Scene.MutationCalls == 0 && f.Box.X == 7 && replacement.X == 52, "Replaced target rejected before preview");

        f = new Fixture(); g = f.Begin(); Assert(g.Preview(At(112)).Applied, "Preview precedes ambiguous commit");
        f.Scene.Objects["p"] = new List<object> { f.Box, replacement }; var mutations = f.Scene.MutationCalls;
        Assert(!g.Complete().Applied && f.Scene.MutationCalls == mutations && replacement.X == 52 && f.MapEditor.UndoGroups.Count == 0, "Ambiguous commit mutates nothing");

        f = new Fixture(); g = f.Begin(); f.Scene.FailNextApplies = 1;
        Assert(!g.Preview(At(112)).Applied && f.Box.X == 7 && f.Box.Rotation[3] == 1 && f.MapEditor.UndoGroups.Count == 0, "Failed preview restores prior placement");

        f = new Fixture(); g = f.Begin(); f.Scene.FailApply = true;
        Assert(!g.Preview(At(112)).Applied, "Preview and restoration failure reported");
        f.Scene.FailApply = false; f.Inventory.Refresh();
        var refused = false; try { f.Begin(); } catch (InvalidOperationException) { refused = true; }
        Assert(refused && f.Session.Recheck(Target).Applied, "Unverified cleanup blocks next gesture until Recheck");
        f.Inventory.Refresh(); Assert(f.Begin().Cancel().Applied, "Verified recheck permits later gesture");
    }
    static void CompletedGesturePersistsOneFixedOperation() {
        var f = new Fixture(); var g = f.Begin();
        Assert(g.Preview(At(112)).Applied && f.Box.X == 12 && g.Preview(At(114)).Applied && f.Box.X == 14
            && f.MapEditor.UndoGroups.Count == 0 && !f.MapEditor.IsDirty && Mods(f).Count() == 0, "Previews track absolute state without history");
        var moved = g.Complete(); var p = Mods(f).First.First["placement"];
        Assert(moved.Applied && !moved.Unchanged && f.MapEditor.UndoGroups.Count == 1
            && (string)p["mode"] == "fixed" && (double)p["position"][0] == 114 && (double)p["rotation"][1] == 0.6, "Complete records canonical fixed placement");
        f.MapEditor.Undo(); Assert(f.Box.X == 7 && f.Box.Rotation[3] == 1 && Mods(f).Count() == 0, "Undo restores world and file");
        f.MapEditor.Redo(); Assert(f.Box.X == 14 && f.MapEditor.Save() == null && !f.MapEditor.IsDirty && f.Store.Info.Contains("crankyant/scene-patcher"), "Redo and Save persist");
        var loaded = new Fixture(); loaded.Scene.Origin = 110;
        var applied = loaded.Engine.Apply(f.Store.Patch);
        Assert(applied.Error == null && applied.Outcomes.Values.Single().Applied && loaded.Box.X == 4 && loaded.Box.Rotation[1] == 0.6, "Saved file reapplies at another origin");
        loaded.Engine.Apply(f.Store.Patch); Assert(loaded.Box.X == 4, "Repeated load does not accumulate movement");
    }
    static void SmallRotationsCompleteAsOperations() {
        foreach (var degrees in new[] { 0.4, 0.1, 0.02 }) {
            var f = new Fixture(); var g = f.Begin(); var placement = Turned(degrees);
            Assert(g.Preview(placement).Applied && f.Box.Rotation[1] == placement.Rotation[1] && g.Complete().Applied && f.MapEditor.UndoGroups.Count == 1 && Mods(f).Count() == 1,
                $"Rotation {degrees} deg previews and completes");
            var r = Mods(f).First.First["placement"]["rotation"];
            Assert((double)r[1] == placement.Rotation[1] && (double)r[3] == placement.Rotation[3] && f.Box.X == 7, "File holds small rotation");
            f.MapEditor.Undo(); Assert(f.Box.Rotation[1] == 0 && f.Box.Rotation[3] == 1 && Mods(f).Count() == 0, "Undo restores rotation");
            f.MapEditor.Redo(); Assert(f.Box.Rotation[1] == placement.Rotation[1] && Mods(f).Count() == 1, "Redo reapplies rotation");
        }
        var back = new Fixture(); var returned = back.Begin();
        Assert(returned.Preview(Turned(0.4)).Applied && returned.Preview(Turned(0)).Applied, "Drag returns to start");
        var ended = returned.Complete(); var still = new Fixture().Begin().Complete();
        Assert(ended.Applied && ended.Unchanged && back.MapEditor.UndoGroups.Count == 0 && Mods(back).Count() == 0 && back.Box.Rotation[3] == 1
            && back.Scene.Registration == "original registration" && still.Applied && still.Unchanged, "Zero-net-change gestures complete unchanged");
    }
    static void RestorationVerifiesWithinTheReadBackTolerance() {
        var f = new Fixture(); f.Scene.RestoredRotation = Turned(0.05).Rotation;
        var g = f.Begin();
        Assert(g.Preview(Turned(0.4)).Applied && g.Cancel().Applied && f.MapEditor.UndoGroups.Count == 0 && Mods(f).Count() == 0 && g.CleanupFailure == null, "Cancel verifies within tolerance");
        f.Inventory.Refresh(); g = f.Begin();
        Assert(g.Preview(Turned(0.02)).Applied && g.Complete().Applied && f.MapEditor.UndoGroups.Count == 1 && f.Box.Rotation[1] == Turned(0.02).Rotation[1], "Subsequent small rotation completes");

        var far = new Fixture(); far.Scene.RestoredRotation = Turned(2).Rotation; g = far.Begin();
        Assert(g.Preview(Turned(0.4)).Applied && !g.Cancel().Applied && g.CleanupFailure != null, "Out-of-tolerance restore fails");
        var fault = new EditingFault();
        var log = RecordingLog.Capture(false, () => fault.Fail(EditingFailure.GizmoRestore, g.CleanupFailure, "World/Box"));
        Assert(log.Lines.Count == 1 && log.Lines[0].Key == LogLevel.Error && fault.Text == g.CleanupFailure, "Unverified restore logs player error");
        far.Inventory.Refresh(); var refused = false; try { far.Begin(); } catch (InvalidOperationException) { refused = true; }
        Assert(refused, "Unverified restore guards next gesture");
    }
    static void RefusalsAreChecksAndOneDragWritesOneError() {
        EditRefusal Caught(Action step) { try { step(); return null; } catch (EditRefusal r) { return r; } }
        Assert(Caught(() => EditRefusal.Check(() => throw new InvalidOperationException("stale"))).Message == "stale"
            && Caught(() => EditRefusal.Check(() => throw new NullReferenceException("missing"))).Message == "missing"
            && Caught(() => EditRefusal.Check(() => throw new EditRefusal("own"))).Message == "own"
            && Caught(() => EditRefusal.Check(() => throw new TargetInvocationException(new ArgumentException("No track at the location")))).Message == "No track at the location",
            "Check converts exceptions, unwraps TargetInvocationException, and preserves EditRefusal");
        var other = false; try { new Action(() => throw new InvalidOperationException("outside"))(); } catch (EditRefusal) { } catch (InvalidOperationException) { other = true; }
        Assert(other, "Exception outside Check is not EditRefusal");
        var drag = new DragFault(new EditingFault());
        var log = RecordingLog.Capture(false, () => {
            drag.Begin();
            Assert(drag.Fail(EditingFailure.GizmoPreview, "first", "World/Box"), "First failure in drag writes");
            Assert(!drag.Fail(EditingFailure.GizmoRestore, "second", "World/Box") && !drag.Fail(EditingFailure.GizmoCleanup, "third", "World/Box"), "Later failures in same drag write nothing");
            drag.Begin(); Assert(drag.Fail(EditingFailure.GizmoRestore, "next drag", "World/Box"), "Next drag writes its failure");
        });
        Assert(log.Lines.Count(l => l.Key == LogLevel.Error) == 2, "One error logged per drag");
    }
    static void LocalHandlesMoveAndTurnAlongTheObjectsOwnAxes() {
        double[] AxisAngle(double[] axis, double degrees) { var h = degrees * Math.PI / 360; var s = Math.Sin(h); return new[] { axis[0] * s, axis[1] * s, axis[2] * s, Math.Cos(h) }; }
        bool SameTurn(double[] a, double[] b) => Near(a, b, 1e-9) || Near(a, b.Select(v => -v).ToArray(), 1e-9);
        var tilted = Turn.Multiply(Turn.Yaw(90), AxisAngle(new[] { 1.0, 0, 0 }, 30));
        var start = new Placement(new[] { 10.0, 5, 20 }, tilted);
        foreach (var axis in new[] { new[] { 1.0, 0, 0 }, new[] { 0.0, 1, 0 }, new[] { 0.0, 0, 1 } }) {
            var handle = Turn.Rotate(tilted, axis);
            var moved = GizmoDrag.Moved(start, handle.Select(v => v * 2).ToArray());
            var local = Turn.Rotate(Turn.Inverse(tilted), new[] { moved.Position[0] - 10, moved.Position[1] - 5, moved.Position[2] - 20 });
            Assert(Near(local, axis.Select(v => v * 2).ToArray(), 1e-9) && Near(moved.Rotation, tilted, 1e-9), "Move follows local axis");
            var turned = GizmoDrag.Turned(start, AxisAngle(handle, 25));
            Assert(SameTurn(turned.Rotation, Turn.Multiply(tilted, AxisAngle(axis, 25))) && Near(turned.Position, start.Position, 1e-9), "Turn rotates about local axis");
        }
    }
}
