// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class GizmoRefusalTests {
    const string StationPath = "World/Large Scenery/Hemingway/Hemingway flagstopstation";
    static readonly TargetIdentity Station = new TargetIdentity("BushnellWhittier", StationPath, "Track.TrackMarker", TrackMarkerScene.Structure);
    sealed class Marker {
        internal bool Drift;
        internal readonly FakeMarkerWorld World;
        internal readonly FakeMarker Station = new FakeMarker { Id = "Mo0j", Segment = "S9sc", End = "a", Distance = 46.52 };
        internal readonly PatchEngine Engine;
        internal readonly NativeMapEditor MapEditor = new NativeMapEditor();
        internal readonly PatchEditingSession Session;
        internal readonly SceneInventory Inventory;
        internal Marker() {
            // Simulates native read-back 1-ULP drift after placement restoration.
            World = new FakeMarkerWorld { OnSetPlacement = m => { if (Drift) m.Rotation[3] = Math.BitIncrement(m.Rotation[3]); } };
            World.Objects[StationPath] = new List<object> { Station };
            World.Load(Station); World.Relative(Station);
            var capabilities = new SceneCapabilities(() => World.MapIds, new FakeMarkerInspection(World));
            capabilities.Add(new TrackMarkerScene(World, Capability.Unchecked));
            Engine = new PatchEngine(capabilities);
            Session = new PatchEditingSession(Engine, MapEditor, new Store()); MapEditor.Session = Session;
            Inventory = new SceneInventory(capabilities); Inventory.Refresh();
            Drift = true;
        }
        internal SceneObservation Entry => Inventory.Entries.Single(e => ReferenceEquals(e.Handle, Station));
        internal PlacementGesture Begin() => new PlacementGesture(Engine, Session, GizmoRefusalTests.Station, Inventory.PinCompared(Entry));
        internal Placement Moved(double x) => new Placement(new[] { x, 1.0, 2.0 }, (double[])Station.Rotation.Clone());
    }
    internal static void Run() {
        var failures = new List<string>();
        foreach (var test in new Action[] { RestoreWithinOneUlpCompletes, GestureAfterCancelCompletes, ChangedTargetRefusesWithoutMutation }) {
            try { test(); } catch (Exception e) { failures.Add(test.Method.Name + ": " + e.Message); }
        }
        if (failures.Count != 0) throw new Exception("Gizmo refusal tests failed:\n" + String.Join("\n", failures));
        Console.WriteLine("Gizmo refusal tests passed");
    }
    static void RestoreWithinOneUlpCompletes() {
        var f = new Marker();
        for (var attempt = 1; attempt <= 3; attempt++) {
            var gesture = f.Begin();
            Assert(gesture.Preview(f.Moved(1030 + attempt)).Applied && gesture.Complete().Applied && f.Station.Position[0] == 30 + attempt,
                $"Attempt {attempt} completes across 1-ULP restore drift");
            f.Inventory.Refresh();
        }
    }
    static void GestureAfterCancelCompletes() {
        var f = new Marker();
        var cancelled = f.Begin();
        Assert(cancelled.Preview(f.Moved(1025)).Applied && cancelled.Cancel().Applied && f.Inventory.Reobserve(f.Entry) != null,
            "Cancel restores and panel reobserves");
        var next = f.Begin();
        Assert(next.Preview(f.Moved(1026)).Applied && next.Complete().Applied && f.Station.Position[0] == 26,
            "Gesture after cancel completes");
    }
    static void ChangedTargetRefusesWithoutMutation() {
        var f = new Marker { Drift = false };
        var pinned = f.Inventory.PinCompared(f.Entry);
        var xBefore = f.Station.Position[0] += 1;
        var refused = f.Session.Placements.Edit(Station, f.Moved(1040), null, pinned);
        Assert(!refused.Applied && refused.Failure == FailureKind.Refused && refused.Error != null && f.Station.Position[0] == xBefore && f.MapEditor.UndoGroups.Count == 0,
            "Moved target is refused without mutation");
    }
}
