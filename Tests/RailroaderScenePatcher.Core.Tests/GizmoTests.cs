// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class GizmoTests
{
    static readonly TargetIdentity Target = new TargetIdentity("s", "p", "c");
    static readonly double[] GestureRotation = { 0.0, 0.6, 0.0, 0.8 };
    static readonly double[] TurnedPosition = { 107.0, 2.0, 3.0 };

    static Placement At(double x) => new Placement(new[] { x, 2.0, 3.0 }, GestureRotation);

    static Placement Turned(double degrees)
    {
        var h = degrees * Math.PI / 360;
        return new Placement(TurnedPosition, new[] { 0.0, Math.Sin(h), 0.0, Math.Cos(h) });
    }

    static JToken Mods(Fixture f) => NotNull(JObject.Parse(NotNull(f.Session.ScenePatchFileText))["modifications"]);

    sealed class GizmoScene : Scene
    {
        public string Registration = "original registration";
        public double[]? RestoredRotation;

        public override object Capture(object target) => new object[] { Read(target), Registration };

        public override void Apply(object target, ObjectState state)
        {
            base.Apply(target, state);
            Registration = "preview registration";
        }

        public override bool Restore(object target, object snapshot)
        {
            var captured = (object[])snapshot;
            base.Apply(target, (ObjectState)captured[0]);
            Registration = (string)captured[1];
            if (RestoredRotation != null)
                ((Box)target).Rotation = (double[])RestoredRotation.Clone();
            return true;
        }
    }

    sealed class Fixture
    {
        internal readonly GizmoScene Scene = new GizmoScene();
        internal readonly Box Box = new Box
        {
            Position = new[] { 7.0, 2.0, 3.0 },
            Rotation = new[] { 0.0, 0.0, 0.0, 1.0 },
        };
        internal readonly Store Store = new Store();
        internal readonly NativeMapEditor MapEditor = new NativeMapEditor();
        internal readonly PatchEngine Engine;
        internal readonly PatchEditingSession Session;
        internal readonly SceneInventory Inventory;

        internal Fixture(string? patch = null)
        {
            Store.Patch = patch;
            Scene.Objects["p"] = new List<object> { Box };
            Scene.Observations = () =>
                new[]
                {
                    new SceneObservation(
                        Box,
                        Target,
                        FamilyId.LocationSign,
                        Box.Active,
                        NotNull(Scene.Read(Box).Placement).Position,
                        Box.Rotation,
                        BindingLines.Of("unchanged-binding"),
                        Array.Empty<string>(),
                        Array.Empty<string>(),
                        "placement"
                    ),
                };
            Engine = new PatchEngine(Scene);
            Session = new PatchEditingSession(Engine, MapEditor, Store);
            MapEditor.Session = Session;
            Inventory = new SceneInventory(Scene);
            Inventory.Refresh();
        }

        internal PlacementGesture Begin(bool compared = false) =>
            OneObjectGesture.Begin(
                Engine,
                Session,
                Target,
                compared ? Inventory.PinCompared(Inventory.Entries[0]) : Inventory.Pin(Inventory.Entries[0])
            );
    }

    internal static void Run()
    {
        APressOnAHandleIsAClickUntilThePointerOrTheCameraMoves();
        CompletedGesturePersistsOneFixedOperation();
        SmallRotationsCompleteAsOperations();
        RestorationVerifiesWithinTheReadBackTolerance();
        CancelAndOriginShiftRestoreMapState();
        StaleAndFailedPreviewsStayGuarded();
        UnsupportedAndExternalChangesGuardGestures();
        AStalePreviewKeepsAnExternalChange();
        GesturesCompleteAcrossOneUlpRestoreDrift();
        AChangedTargetIsRefusedWithoutMutation();
        Console.WriteLine("Gizmo tests passed");
    }

    static void APressOnAHandleIsAClickUntilThePointerOrTheCameraMoves()
    {
        foreach (
            var (rule, frames, drags) in new (string, (double X, double Y, bool CameraMoved)[], bool)[]
            {
                ("A still pointer clicks", new[] { (500.0, 300.0, false), (500.0, 300.0, false) }, false),
                ("A pointer 3 pixels away clicks", new[] { (497.0, 300.0, false) }, false),
                ("A pointer 2 pixels away on both axes clicks", new[] { (502.0, 302.0, false) }, false),
                ("A pointer 4 pixels away drags", new[] { (500.0, 296.0, false) }, true),
                ("A pointer 3 pixels away on both axes drags", new[] { (503.0, 303.0, false) }, true),
                ("Small steps add up to a drag", new[] { (502.0, 300.0, false), (504.0, 300.0, false) }, true),
                ("A moved camera drags under a still pointer", new[] { (500.0, 300.0, true) }, true),
                (
                    "A drag back to the pressed point stays a drag",
                    new[] { (510.0, 300.0, false), (500.0, 300.0, false) },
                    true
                ),
                (
                    "A camera back at its place stays a drag",
                    new[] { (500.0, 300.0, true), (500.0, 300.0, false) },
                    true
                ),
            }
        )
        {
            var press = new HandlePress(new ScreenPoint(500, 300));
            var last = false;
            foreach (var (x, y, cameraMoved) in frames)
                last = press.Drags(new ScreenPoint(x, y), cameraMoved);
            Assert(last == drags, rule);
        }
    }

    static void AStalePreviewKeepsAnExternalChange()
    {
        var f = new Fixture();
        var g = f.Begin(compared: true);
        Assert(g.Preview(At(120)).Applied, "Preview before independent change");
        f.Box.X = 55;
        f.Box.Active = false;
        var mutations = f.Scene.MutationCalls;
        Assert(
            !g.Preview(At(121)).Applied && f.Box.X == 55 && !f.Box.Active && f.Scene.MutationCalls == mutations,
            "Stale preview refuses without overwriting external change"
        );
    }

    static void UnsupportedAndExternalChangesGuardGestures()
    {
        var f = new Fixture();
        var g = f.Begin();
        Assert(g.Preview(At(112)).Applied, "Preview precedes external change");
        f.Box.X = 55;
        f.Box.Active = false;
        var mutations = f.Scene.MutationCalls;
        Assert(
            !g.Complete().Applied
                && f.Box.X == 55
                && !f.Box.Active
                && f.Scene.MutationCalls == mutations
                && f.MapEditor.UndoGroups.Count == 0,
            "Stale completion preserves external change without history"
        );

        var patch = Doc(
            "\"future\":{\"target\":{\"scene\":\"s\",\"path\":\"p\",\"component\":\"c\"},\"futureOperation\":true,\"dependsOn\":[]}"
        );
        var u = new Fixture(patch);
        var refused = false;
        try
        {
            u.Begin();
        }
        catch (InvalidOperationException)
        {
            refused = true;
        }
        Assert(
            refused && u.Scene.MutationCalls == 0 && u.Store.Patch == patch && u.MapEditor.UndoGroups.Count == 0,
            "Unsupported existing content rejects gesture"
        );
    }

    static void CancelAndOriginShiftRestoreMapState()
    {
        var f = new Fixture();
        var g = f.Begin();
        Assert(g.Preview(At(112)).Applied, "Initial preview applies");
        f.Scene.Origin = 110;
        f.Box.X -= 10;
        Assert(
            g.Preview(At(114)).Applied
                && f.Box.X == 4
                && g.Cancel().Applied
                && f.Box.X == -3
                && f.Box.Rotation[3] == 1
                && f.Scene.Registration == "original registration"
                && f.MapEditor.UndoGroups.Count == 0
                && !f.MapEditor.IsDirty
                && f.Store.Patch == null,
            "Cancel restores state at shifted origin without history or dirty state"
        );
        f.Inventory.Refresh();
        g = f.Begin();
        Assert(
            g.Preview(At(116)).Applied && g.Complete().Applied && f.Box.X == 6,
            "Subsequent gesture commits at new origin"
        );
        f.MapEditor.Undo();
        Assert(f.Box.X == -3, "Undo restores prior state at new origin");
    }

    static void StaleAndFailedPreviewsStayGuarded()
    {
        var f = new Fixture();
        var g = f.Begin();
        var replacement = new Box { X = 52, Rotation = new[] { 0.0, 0.0, 0.0, 1.0 } };
        f.Scene.Objects["p"] = new List<object> { replacement };
        Assert(
            !g.Preview(At(112)).Applied && f.Scene.MutationCalls == 0 && f.Box.X == 7 && replacement.X == 52,
            "Replaced target rejected before preview"
        );

        f = new Fixture();
        g = f.Begin();
        Assert(g.Preview(At(112)).Applied, "Preview precedes ambiguous commit");
        f.Scene.Objects["p"] = new List<object> { f.Box, replacement };
        var mutations = f.Scene.MutationCalls;
        Assert(
            !g.Complete().Applied
                && f.Scene.MutationCalls == mutations
                && replacement.X == 52
                && f.MapEditor.UndoGroups.Count == 0,
            "Ambiguous commit mutates nothing"
        );

        f = new Fixture();
        g = f.Begin();
        f.Scene.FailNextApplies = 1;
        Assert(
            !g.Preview(At(112)).Applied && f.Box.X == 7 && f.Box.Rotation[3] == 1 && f.MapEditor.UndoGroups.Count == 0,
            "Failed preview restores prior placement"
        );

        f = new Fixture();
        g = f.Begin();
        f.Scene.FailApply = true;
        Assert(!g.Preview(At(112)).Applied, "Preview and restoration failure reported");
        f.Scene.FailApply = false;
        f.Inventory.Refresh();
        var refused = false;
        try
        {
            f.Begin();
        }
        catch (InvalidOperationException)
        {
            refused = true;
        }
        Assert(refused && f.Session.Recheck(Target).Applied, "Unverified cleanup blocks next gesture until Recheck");
        f.Inventory.Refresh();
        Assert(f.Begin().Cancel().Applied, "Verified recheck permits later gesture");
    }

    static void CompletedGesturePersistsOneFixedOperation()
    {
        var f = new Fixture();
        var g = f.Begin();
        Assert(
            g.Preview(At(112)).Applied
                && f.Box.X == 12
                && g.Preview(At(114)).Applied
                && f.Box.X == 14
                && f.MapEditor.UndoGroups.Count == 0
                && !f.MapEditor.IsDirty
                && !Mods(f).Any(),
            "Previews track absolute state without history"
        );
        var moved = g.Complete();
        var p = NotNull(NotNull(NotNull(Mods(f).First).First)["placement"]);
        Assert(
            moved.Applied
                && !moved.Unchanged
                && f.MapEditor.UndoGroups.Count == 1
                && (string?)p["mode"] == "fixed"
                && (double)NotNull(NotNull(p["position"])[0]) == 114
                && (double)NotNull(NotNull(p["rotation"])[1]) == 0.6,
            "Complete records canonical fixed placement"
        );
        f.MapEditor.Undo();
        Assert(f.Box.X == 7 && f.Box.Rotation[3] == 1 && !Mods(f).Any(), "Undo restores world and file");
        f.MapEditor.Redo();
        Assert(
            f.Box.X == 14
                && f.MapEditor.Save() == null
                && !f.MapEditor.IsDirty
                && f.Store.Info.Contains("crankyant/scene-patcher"),
            "Redo and Save persist"
        );
        var loaded = new Fixture();
        loaded.Scene.Origin = 110;
        var applied = loaded.Engine.Apply(NotNull(f.Store.Patch));
        Assert(
            applied.Error == null
                && applied.Outcomes.Values.Single().Applied
                && loaded.Box.X == 4
                && loaded.Box.Rotation[1] == 0.6,
            "Saved file reapplies at another origin"
        );
        loaded.Engine.Apply(NotNull(f.Store.Patch));
        Assert(loaded.Box.X == 4, "Repeated load does not accumulate movement");
    }

    static void SmallRotationsCompleteAsOperations()
    {
        foreach (var degrees in new[] { 0.4, 0.1, 0.02 })
        {
            var f = new Fixture();
            var g = f.Begin();
            var placement = Turned(degrees);
            Assert(
                g.Preview(placement).Applied
                    && f.Box.Rotation[1] == placement.Rotation[1]
                    && g.Complete().Applied
                    && f.MapEditor.UndoGroups.Count == 1
                    && Mods(f).Count() == 1,
                $"Rotation {degrees} deg previews and completes"
            );
            var r = NotNull(NotNull(NotNull(NotNull(Mods(f).First).First)["placement"])["rotation"]);
            Assert(
                (double)NotNull(r[1]) == placement.Rotation[1]
                    && (double)NotNull(r[3]) == placement.Rotation[3]
                    && f.Box.X == 7,
                "File holds small rotation"
            );
            f.MapEditor.Undo();
            Assert(f.Box.Rotation[1] == 0 && f.Box.Rotation[3] == 1 && !Mods(f).Any(), "Undo restores rotation");
            f.MapEditor.Redo();
            Assert(f.Box.Rotation[1] == placement.Rotation[1] && Mods(f).Count() == 1, "Redo reapplies rotation");
        }
        var back = new Fixture();
        var returned = back.Begin();
        Assert(returned.Preview(Turned(0.4)).Applied && returned.Preview(Turned(0)).Applied, "Drag returns to start");
        var ended = returned.Complete();
        var stillFixture = new Fixture();
        var still = stillFixture.Begin().Complete();
        Assert(
            ended.Applied
                && ended.Unchanged
                && back.MapEditor.UndoGroups.Count == 0
                && !Mods(back).Any()
                && back.Box.Rotation[3] == 1
                && back.Scene.Registration == "original registration"
                && still.Applied
                && still.Unchanged
                && stillFixture.Scene.MutationCalls == 0
                && stillFixture.MapEditor.UndoGroups.Count == 0
                && !stillFixture.MapEditor.IsDirty
                && stillFixture.Store.Patch == null,
            "Zero-net-change gestures complete unchanged"
        );
    }

    static void RestorationVerifiesWithinTheReadBackTolerance()
    {
        var f = new Fixture();
        f.Scene.RestoredRotation = Turned(0.05).Rotation;
        var g = f.Begin();
        Assert(
            g.Preview(Turned(0.4)).Applied
                && g.Cancel().Applied
                && f.MapEditor.UndoGroups.Count == 0
                && !Mods(f).Any()
                && g.CleanupFailure == null,
            "Cancel verifies within tolerance"
        );
        f.Inventory.Refresh();
        g = f.Begin();
        Assert(
            g.Preview(Turned(0.02)).Applied
                && g.Complete().Applied
                && f.MapEditor.UndoGroups.Count == 1
                && f.Box.Rotation[1] == Turned(0.02).Rotation[1],
            "Subsequent small rotation completes"
        );

        var far = new Fixture();
        far.Scene.RestoredRotation = Turned(2).Rotation;
        g = far.Begin();
        Assert(
            g.Preview(Turned(0.4)).Applied && !g.Cancel().Applied && g.CleanupFailure != null,
            "Out-of-tolerance restore fails"
        );
        far.Inventory.Refresh();
        var refused = false;
        try
        {
            far.Begin();
        }
        catch (InvalidOperationException)
        {
            refused = true;
        }
        Assert(refused, "Unverified restore guards next gesture");
    }

    const string StationPath = "World/Large Scenery/Hemingway/Hemingway flagstopstation";
    static readonly TargetIdentity StationTarget = new TargetIdentity(
        "BushnellWhittier",
        StationPath,
        "Track.TrackMarker",
        TrackMarkerScene.Structure
    );

    sealed class MarkerFixture
    {
        internal bool Drift;
        internal readonly FakeMarkerWorld World;
        internal readonly FakeMarker Station = new FakeMarker
        {
            Id = "Mo0j",
            Segment = "S9sc",
            End = "a",
            Distance = 46.52,
        };
        internal readonly PatchEngine Engine;
        internal readonly NativeMapEditor MapEditor = new NativeMapEditor();
        internal readonly PatchEditingSession Session;
        internal readonly SceneInventory Inventory;

        internal MarkerFixture(bool drift)
        {
            World = new FakeMarkerWorld
            {
                OnSetPlacement = m =>
                {
                    if (Drift)
                        m.Rotation[3] = Math.BitIncrement(m.Rotation[3]);
                },
            };
            World.Objects[StationPath] = new List<object> { Station };
            World.Load(Station);
            World.Relative(Station);
            var capabilities = new SceneCapabilities(() => World.MapIds, new FakeMarkerInspection(World));
            capabilities.Add(new TrackMarkerScene(World, Capability.Unchecked));
            Engine = new PatchEngine(capabilities);
            Session = new PatchEditingSession(Engine, MapEditor, new Store());
            MapEditor.Session = Session;
            Inventory = new SceneInventory(capabilities);
            Inventory.Refresh();
            Drift = drift;
        }

        internal SceneObservation Entry => Inventory.Entries.Single(e => ReferenceEquals(e.Handle, Station));

        internal PlacementGesture Begin() =>
            OneObjectGesture.Begin(Engine, Session, StationTarget, Inventory.PinCompared(Entry));

        internal Placement Moved(double x) => new Placement(new[] { x, 1.0, 2.0 }, (double[])Station.Rotation.Clone());
    }

    static void GesturesCompleteAcrossOneUlpRestoreDrift()
    {
        foreach (
            var (rule, holds) in new (string, Func<MarkerFixture, bool>)[]
            {
                ("Repeated gestures complete across 1-ULP restore drift", f =>
                    Enumerable
                        .Range(1, 3)
                        .All(attempt =>
                        {
                            var gesture = f.Begin();
                            var completed =
                                gesture.Preview(f.Moved(1030 + attempt)).Applied
                                && gesture.Complete().Applied
                                && f.Station.Position[0] == 30 + attempt;
                            f.Inventory.Refresh();
                            return completed;
                        })
                ),
                ("A gesture after a cancel completes across 1-ULP restore drift", f =>
                {
                    var cancelled = f.Begin();
                    if (
                        !cancelled.Preview(f.Moved(1025)).Applied
                        || !cancelled.Cancel().Applied
                        || f.Inventory.Reobserved(f.Entry) == null
                    )
                        return false;
                    var next = f.Begin();
                    return next.Preview(f.Moved(1026)).Applied
                        && next.Complete().Applied
                        && f.Station.Position[0] == 26;
                }),
            }
        )
            Assert(holds(new MarkerFixture(drift: true)), rule);
    }

    static void AChangedTargetIsRefusedWithoutMutation()
    {
        var f = new MarkerFixture(drift: false);
        var pinned = f.Inventory.PinCompared(f.Entry);
        var xBefore = f.Station.Position[0] += 1;
        var refused = f.Session.Edit(StationTarget, f.Moved(1040), null, pinned);
        Assert(
            !refused.Applied
                && refused.Failure == FailureKind.Refused
                && refused.Error != null
                && f.Station.Position[0] == xBefore
                && f.MapEditor.UndoGroups.Count == 0,
            "Moved target is refused without mutation"
        );
    }
}
