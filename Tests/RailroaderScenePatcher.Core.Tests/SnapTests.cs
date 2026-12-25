// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class SnapTests
{
    static readonly TargetIdentity ObjectId = new TargetIdentity("s", "p", "c");
    static readonly double[] GizmoPreviewPosition = { 116.0, 8.0, 9.0 };
    static readonly double[] CompletedGesturePosition = { 135.0, 3.0, 5.0 };
    static readonly double[] PriorEditPosition = { 106.0, 8.0, 9.0 };
    static readonly double[][] CubicCurvePoints =
    {
        new[] { 100.0, 0.0, 0.0 },
        new[] { 100.0, 0.0, 10.0 },
        new[] { 110.0, 0.0, 10.0 },
        new[] { 110.0, 0.0, 0.0 },
    };
    static readonly double[] CurveSnapPosition = { 2.16, 0.0, 6.3 };

    sealed class BoundBox : Box
    {
        public object LogicalTrack = new object();
        public double DependentX = 4;
    }

    sealed class SnapObjects : Scene
    {
        public int FailAfterDependentUpdate;

        public override void Apply(object target, ObjectState state)
        {
            base.Apply(target, state);
            ((BoundBox)target).DependentX = ((BoundBox)target).X;
            if (FailAfterDependentUpdate > 0)
            {
                FailAfterDependentUpdate--;
                throw new InvalidOperationException("dependent update injected");
            }
        }

        public override bool Restore(object target, object snapshot)
        {
            if (!base.Restore(target, snapshot))
                return false;
            ((BoundBox)target).DependentX = ((BoundBox)target).X;
            return true;
        }
    }

    sealed class Tracks : ISnapScene
    {
        public IEnumerable<string> MapIds => new[] { "map", "layer" };
        public List<SnapGeometry> Items = new List<SnapGeometry>();
        public Action? BeforeScan;

        public IEnumerable<SnapGeometry> DiscoverSnapTargets(SelectionKind kind)
        {
            BeforeScan?.Invoke();
            return Items.Where(g => g.Candidate.Identity.Kind == kind);
        }

        public IEnumerable<SelectionCandidate> Discover(SelectionKind kind) =>
            DiscoverSnapTargets(kind).Select(g => g.Candidate);

        public IEnumerable<SelectionCandidate> Find(SelectionIdentity identity) => Discover(identity.Kind);
    }

    sealed class World
    {
        public readonly SnapObjects Scene = new SnapObjects();
        public readonly BoundBox Box = new BoundBox
        {
            Position = new[] { 4.0, 8.0, 9.0 },
            Rotation = new[] { 0.0, 1.0, 0.0, 0.0 },
        };
        public readonly Tracks Tracks = new Tracks();
        public readonly Store Store = new Store();
        public readonly NativeMapEditor MapEditor = new NativeMapEditor();
        public readonly PatchEngine Engine;
        public readonly PatchEditingSession Session;
        public readonly SnapController Snap;

        public World()
        {
            Scene.Objects["p"] = new List<object> { Box };
            Scene.Observations = () =>
                new[]
                {
                    new SceneObservation(
                        Box,
                        ObjectId,
                        FamilyId.SceneObject,
                        Box.Active,
                        new[] { Box.X + Scene.Origin, Box.Position[1], Box.Position[2] },
                        Box.Rotation,
                        BindingLines.Of("binding-to-other-track"),
                        Array.Empty<string>(),
                        Array.Empty<string>(),
                        "fixed placement"
                    ),
                };
            Engine = new PatchEngine(Scene);
            Session = new PatchEditingSession(Engine, MapEditor, Store);
            MapEditor.Session = Session;
            Snap = new SnapController(Session, Scene, Tracks);
        }

        public SnapRequest Prepare(SnapGeometry geometry)
        {
            var inv = new SceneInventory(Scene);
            inv.Refresh();
            var sel = new PendingSelection(Tracks, geometry.Candidate.Identity.Kind, "Snap physical position");
            sel.Offer(new[] { geometry.Candidate });
            Assert(sel.Confirm(), "Snap target confirms");
            return Snap.Prepare(ObjectId, inv.Pin(inv.Entries.Single()), sel.Confirmed, geometry.Candidate);
        }

        public PlacementGesture BeginGesture()
        {
            var inv = new SceneInventory(Scene);
            inv.Refresh();
            return new PlacementGesture(Engine, Session, ObjectId, inv.Pin(inv.Entries.Single()));
        }
    }

    static Box Replay(string patch, double origin = 100)
    {
        var s = new Scene { Origin = origin };
        var box = new Box();
        s.Objects["p"] = new List<object> { box };
        var e = new PatchEngine(s);
        Assert(
            e.Apply(patch).Outcomes.Values.Single().Applied && e.Apply(patch).Outcomes.Values.Single().Applied,
            "Replayed patch applies idempotently"
        );
        return box;
    }

    static SnapGeometry Node(object? handle = null, double x = 120) =>
        new SnapGeometry(
            new SelectionCandidate(
                handle ?? new object(),
                SelectionIdentity.Graph(SelectionKind.TrackNode, "node-a"),
                "Node A"
            ),
            new[] { new[] { x, 3.0, 5.0 } }
        );

    static SnapGeometry Seg(string id, double[][] pts) =>
        new SnapGeometry(
            new SelectionCandidate(new object(), SelectionIdentity.Graph(SelectionKind.TrackSegment, id), id),
            pts
        );

    public static void Run()
    {
        EndpointPersistsAsFixedPlacement();
        SelectedCurveSuppliesTheClosestPoint();
        TrackAndObjectPreflightRefusals();
        MissingAmbiguousAndChangedTargetsRefuseWithoutMutation();
        FailedSnapRestoresAndGuardsRetry();
        CurveEndsAndInvalidGeometry();
        SnapAndGizmoShareFixedHistoryWithoutPersistingPreviews();
        Console.WriteLine("PASS: snap tests");
    }

    static void SnapAndGizmoShareFixedHistoryWithoutPersistingPreviews()
    {
        var w = new World();
        var node = Node();
        w.Tracks.Items.Add(node);
        var binding = w.Box.LogicalTrack;
        var request = w.Prepare(node);
        var file = w.Session.ScenePatchFileText;
        var gesture = w.BeginGesture();
        Assert(gesture.Preview(new Placement(GizmoPreviewPosition, w.Box.Rotation)).Applied, "Gizmo preview applies");
        var calls = w.Scene.MutationCalls;
        Assert(
            !w.Snap.Apply(request).Applied
                && w.Box.X == 16
                && w.Scene.MutationCalls == calls
                && w.Session.ScenePatchFileText == file,
            "Stale snap cannot overwrite preview"
        );
        Assert(
            gesture.Cancel().Applied
                && w.Box.X == 4
                && w.MapEditor.UndoGroups.Count == 0
                && w.Session.ScenePatchFileText == file,
            "Cancel preserves file and history"
        );
        Assert(w.Snap.Apply(w.Prepare(node)).Applied && w.Box.X == 20, "Snap follows cancelled gesture");
        gesture = w.BeginGesture();
        Assert(
            gesture.Preview(new Placement(CompletedGesturePosition, w.Box.Rotation)).Applied
                && gesture.Complete().Applied
                && w.Box.X == 35
                && w.MapEditor.UndoGroups.Count == 2
                && ReferenceEquals(binding, w.Box.LogicalTrack),
            "Completed gesture follows snap"
        );
        w.MapEditor.Undo();
        Assert(w.Box.X == 20, "Undo restores snap placement");
        w.MapEditor.Undo();
        Assert(
            w.Box.X == 4 && !NotNull(JObject.Parse(NotNull(w.Session.ScenePatchFileText))["modifications"]).Any(),
            "Undo restores initial placement"
        );
        w.MapEditor.Redo();
        w.MapEditor.Redo();
        Assert(
            w.Box.X == 35 && w.MapEditor.Save() == null && Replay(NotNull(w.Store.Patch)).X == 35,
            "Redo, Save, and reload preserve placement without drift"
        );
    }

    static void TrackAndObjectPreflightRefusals()
    {
        var w = new World();
        var node = Node();
        w.Tracks.Items.Add(node);
        var request = w.Prepare(node);
        var scans = 0;
        var replacement = new BoundBox();
        w.Tracks.BeforeScan = () =>
        {
            if (++scans == 2)
                w.Scene.Objects["p"] = new List<object> { replacement };
        };
        Assert(
            !w.Snap.Apply(request).Applied && w.Scene.MutationCalls == 0 && w.Box.X == 4 && replacement.X == 0,
            "Replaced object during track scan mutates nothing"
        );

        w = new World();
        w.Tracks.Items.Add(node);
        request = w.Prepare(node);
        var file = w.Session.ScenePatchFileText;
        w.Scene.BeforeRead = () => w.Tracks.Items.Clear();
        var result = w.Snap.Apply(request);
        Assert(
            !result.Applied
                && result.Error != null
                && w.Scene.MutationCalls == 0
                && w.Box.X == 4
                && w.Session.ScenePatchFileText == file
                && w.MapEditor.UndoGroups.Count == 0,
            "Track recheck after object callbacks refuses before mutation"
        );
    }

    static void MissingAmbiguousAndChangedTargetsRefuseWithoutMutation()
    {
        foreach (var change in new[] { "missing", "ambiguous", "replacement", "geometry", "map", "object" })
        {
            var w = new World();
            var node = Node();
            w.Tracks.Items.Add(node);
            Assert(
                w.Session.Edit(ObjectId, new Placement(PriorEditPosition, w.Box.Rotation), null).Applied,
                "Prior edit succeeds"
            );
            var request = w.Prepare(node);
            var file = w.Session.ScenePatchFileText;
            var calls = w.Scene.MutationCalls;
            switch (change)
            {
                case "missing":
                    w.Tracks.Items.Clear();
                    break;
                case "ambiguous":
                    w.Tracks.Items.Add(Node());
                    break;
                case "replacement":
                    w.Tracks.Items[0] = Node();
                    break;
                case "geometry":
                    w.Tracks.Items[0] = Node(node.Candidate.Handle, 130);
                    break;
                case "map":
                    w.Scene.Maps = new[] { "other" };
                    break;
                case "object":
                    w.Scene.Objects["p"] = new List<object> { new BoundBox() };
                    break;
            }
            var result = w.Snap.Apply(request);
            Assert(
                !result.Applied
                    && result.Error != null
                    && w.Scene.MutationCalls == calls
                    && w.Box.X == 6
                    && w.Session.ScenePatchFileText == file
                    && w.MapEditor.UndoGroups.Count == 1
                    && Replay(NotNull(file)).X == 6,
                $"{change} refuses without mutation and preserves prior file"
            );
        }
    }

    static void FailedSnapRestoresAndGuardsRetry()
    {
        var w = new World();
        var node = Node();
        w.Tracks.Items.Add(node);
        var request = w.Prepare(node);
        var original = w.Session.ScenePatchFileText;
        var binding = w.Box.LogicalTrack;
        w.Scene.FailAfterDependentUpdate = 1;
        var result = w.Snap.Apply(request);
        Assert(
            !result.Applied
                && result.Failure == FailureKind.Restored
                && w.Box.X == 4
                && w.Box.DependentX == 4
                && ReferenceEquals(binding, w.Box.LogicalTrack)
                && w.Session.ScenePatchFileText == original
                && w.MapEditor.UndoGroups.Count == 0,
            "Failed snap restores state, logical binding, file, and history"
        );
        w.Scene.FailAfterDependentUpdate = 2;
        w.Scene.FailRestore = true;
        result = w.Snap.Apply(request);
        w.Scene.FailRestore = false;
        var calls = w.Scene.MutationCalls;
        var blocked = w.Snap.Apply(w.Prepare(node));
        Assert(
            !result.Applied
                && result.Failure == FailureKind.IncompleteCleanup
                && !blocked.Applied
                && blocked.Failure == FailureKind.Blocked
                && w.Scene.MutationCalls == calls,
            "Incomplete restoration blocks retry"
        );
        Assert(
            w.Session.Recheck(ObjectId).Applied
                && w.Snap.Apply(w.Prepare(node)).Applied
                && w.Box.DependentX == 20
                && ReferenceEquals(binding, w.Box.LogicalTrack),
            "Verified recovery permits snap and updates dependent state"
        );
        var file = w.Session.ScenePatchFileText;
        w.Scene.FailAfterDependentUpdate = 1;
        var outcome = new PatchEngine(w.Scene).Apply(NotNull(file)).Outcomes.Values.Single();
        Assert(
            !outcome.Applied
                && outcome.Failure == FailureKind.Restored
                && w.Box.X == 20
                && w.Box.DependentX == 20
                && ReferenceEquals(binding, w.Box.LogicalTrack),
            "Failed file apply restores dependent state and binding"
        );
        w.MapEditor.Save();
        Assert(w.Store.Patch == file, "Save after recovery writes successful snap");
    }

    static void CurveEndsAndInvalidGeometry()
    {
        var pts = new[]
        {
            new[] { 100.0, 0.0, 0.0 },
            new[] { 103.0, 0.0, 0.0 },
            new[] { 107.0, 0.0, 0.0 },
            new[] { 110.0, 0.0, 0.0 },
        };
        foreach (var x in new[] { 90.0, 115.0, 104.0 })
        {
            var w = new World();
            w.Box.Position = new[] { x - 100, 5.0, 0.0 };
            var line = Seg("line", pts);
            w.Tracks.Items.Add(line);
            Assert(
                w.Snap.Apply(w.Prepare(line)).Applied
                    && Math.Abs(
                        w.Box.X
                            - (
                                x < 100 ? 0
                                : x > 110 ? 10
                                : 4
                            )
                    ) < 1e-6,
                "Closest point respects segment bounds"
            );
        }
        var invalid = new World();
        var bad = Node(x: Double.NaN);
        invalid.Tracks.Items.Add(bad);
        var threw = false;
        try
        {
            invalid.Prepare(bad);
        }
        catch (InvalidOperationException)
        {
            threw = true;
        }
        Assert(
            threw
                && invalid.Scene.MutationCalls == 0
                && !NotNull(JObject.Parse(NotNull(invalid.Session.ScenePatchFileText))["modifications"]).Any(),
            "Nonfinite geometry refused without mutation"
        );
    }

    static void SelectedCurveSuppliesTheClosestPoint()
    {
        var w = new World();
        w.Box.Position = new[] { 2.16, 5.0, 6.3 };
        var curve = Seg("curve-a", CubicCurvePoints);
        w.Tracks.Items.Add(curve);
        Assert(
            w.Snap.Apply(w.Prepare(curve)).Applied && Near(w.Box.Position, CurveSnapPosition, 1e-6),
            "Selected cubic curve supplies closest point"
        );
        var other = new BoundBox();
        w.Scene.Objects["p"] = new List<object> { other };
        Assert(
            new PatchEngine(w.Scene).Apply(NotNull(w.Session.ScenePatchFileText)).Outcomes.Values.Single().Applied
                && Math.Abs(other.Position[2] - 6.3) < 1e-6,
            "File replays curve snap"
        );
    }

    static void EndpointPersistsAsFixedPlacement()
    {
        var w = new World();
        var node = Node();
        w.Tracks.Items.Add(node);
        var binding = w.Box.LogicalTrack;
        var request = w.Prepare(node);
        Assert(
            w.Box.X == 4
                && w.MapEditor.UndoGroups.Count == 0
                && !NotNull(JObject.Parse(NotNull(w.Session.ScenePatchFileText))["modifications"]).Any(),
            "Prepare has no side effects"
        );
        Assert(
            w.Snap.Apply(request).Applied
                && w.Box.Position.SequenceEqual(new[] { 20.0, 3.0, 5.0 })
                && w.Box.Rotation.SequenceEqual(new[] { 0.0, 1.0, 0.0, 0.0 })
                && ReferenceEquals(binding, w.Box.LogicalTrack)
                && w.Box.DependentX == 20,
            "Endpoint snap sets map position, keeps rotation and logical binding, and updates dependent state"
        );
        var item = NotNull(
            NotNull(JObject.Parse(NotNull(w.Session.ScenePatchFileText))["modifications"]).Single().First
        );
        Assert(
            (string?)NotNull(item["placement"])["mode"] == "fixed"
                && item["binding"] == null
                && w.MapEditor.UndoGroups.Count == 1,
            "Canonical file stores fixed placement"
        );
        w.MapEditor.Undo();
        Assert(w.Box.Position.SequenceEqual(new[] { 4.0, 8.0, 9.0 }), "Undo restores original position");
        w.MapEditor.Redo();
        Assert(
            w.Box.X == 20 && w.MapEditor.Save() == null && w.Store.Patch == w.Session.ScenePatchFileText,
            "Redo and Save persist snap"
        );
        w.Tracks.Items.Clear();
        Assert(
            Replay(NotNull(w.Store.Patch), origin: 110).X == 10,
            "Reload applies fixed snap at new origin without drift"
        );
    }
}
