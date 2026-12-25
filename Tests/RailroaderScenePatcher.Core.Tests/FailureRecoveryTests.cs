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

static class FailureRecoveryTests
{
    static string Item(string id, string path, double x = 112, string dependsOn = "[]") =>
        "\""
        + id
        + "\":{\"target\":{\"scene\":\"s\",\"path\":\""
        + path
        + "\",\"component\":\"c\"},\"placement\":{\"mode\":\"fixed\",\"position\":["
        + x
        + ",2,3],\"rotation\":[0,0,0,1]},\"dependsOn\":"
        + dependsOn
        + "}";

    static readonly TargetIdentity P = new TargetIdentity("s", "p", "c"),
        Q = new TargetIdentity("s", "q", "c");
    static readonly double[] Identity = { 0.0, 0.0, 0.0, 1.0 };

    static Placement At(double x) => new Placement(new[] { x, 2.0, 3.0 }, Identity);

    static Box NewBox(double x) =>
        new Box { Position = new[] { x, 2.0, 3.0 }, Rotation = new[] { 0.0, 0.0, 0.0, 1.0 } };

    internal static void Run()
    {
        WholeScenePatchFileFailuresAreDistinguished();
        IncompleteCleanupNamesWhatRemainsAndBlocksRetry();
        ReloadEvaluatesAgainWithoutWithinLoadRetry();
        SessionDistinguishesRefusalRestoredAndIncompleteCleanup();
        RecheckRunsFreshChecksAndRefreshDoesNotMutate();
        RemainingStateIsHonestWhenItCannotCompare();
        PendingRestoredOutputIsNoIncompleteCleanup();
        FailedOutputKeepsTheTargetBlocked();
        UnreadableBeforeStateDoesNotBlockAndCleanupStaysHonest();
        Console.WriteLine(
            "PASS: failure classification, remaining state, guarded retry, recheck reconciliation and recovery guidance"
        );
    }

    static (Scene scene, Box p, Box q, Box r) World()
    {
        var scene = new Scene { Origin = 0 };
        var p = NewBox(4);
        var q = NewBox(5);
        var r = NewBox(6);
        scene.Objects["p"] = new List<object> { p };
        scene.Objects["q"] = new List<object> { q };
        scene.Objects["r"] = new List<object> { r };
        return (scene, p, q, r);
    }

    sealed class EditWorld
    {
        public Scene Scene;
        public Box P,
            Q;
        public Store Store = new Store();
        public NativeMapEditor MapEditor = new NativeMapEditor();
        public PatchEditingSession Session;
        public SceneInventory Inventory;

        public EditWorld()
        {
            var w = World();
            Scene = w.scene;
            P = w.p;
            Q = w.q;
            Scene.Observations = () => new[] { Observation(P, "p"), Observation(Q, "q") };
            Session = new PatchEditingSession(new PatchEngine(Scene), MapEditor, Store);
            MapEditor.Session = Session;
            Inventory = new SceneInventory(Scene);
            Inventory.Refresh();
        }

        static SceneObservation Observation(Box box, string path) =>
            new SceneObservation(
                box,
                new TargetIdentity("s", path, "c"),
                FamilyId.LocationSign,
                box.Active,
                box.Position.ToArray(),
                box.Rotation.ToArray(),
                Array.Empty<ObservedBinding>(),
                Array.Empty<string>(),
                Array.Empty<string>(),
                "Fixed placement"
            );

        public InspectedTarget Pin(TargetIdentity target)
        {
            Inventory.Refresh();
            return Inventory.Pin(Inventory.Entries.Single(e => e.Identity.Path == target.Path));
        }

        public JObject ScenePatchFile => JObject.Parse(NotNull(Session.ScenePatchFileText));
    }

    sealed class OutputScene : Scene
    {
        static readonly string[] TerrainTile = { "terrain tile" };
        public bool Pending;
        public string? Failed;

        public override DependentOutput Output(object target) =>
            Failed != null ? new DependentOutput(Array.Empty<string>(), Array.Empty<string>(), Failed)
            : Pending ? new DependentOutput(Array.Empty<string>(), TerrainTile, null)
            : DependentOutput.None;

        public override void RetryOutput(object target) { }
    }

    static void WholeScenePatchFileFailuresAreDistinguished()
    {
        var (scene, p, q, r) = World();
        var structural = new PatchEngine(scene).Apply(Doc(Item("keep", "q") + ",\"keep\":{}"));
        Assert(
            structural.Error != null && structural.Outcomes.Count == 0 && scene.MutationCalls == 0 && q.X == 5,
            "Structurally invalid file is skipped"
        );
        scene.FailingTarget = p;
        var result = new PatchEngine(scene).Apply(
            Doc(
                Item("keep", "q", 50)
                    + ","
                    + Item("missing", "absent")
                    + ","
                    + Item("dependent", "r", 60, "[\"missing\"]")
                    + ","
                    + Item("fail", "p", 70)
            )
        );
        Assert(
            result.Error == null
                && result.Outcomes["keep"].Applied
                && result.Outcomes["keep"].Failure == FailureKind.None
                && q.X == 50
                && result.Outcomes["missing"].Failure == FailureKind.Refused
                && result.Outcomes["dependent"].Failure == FailureKind.DependencyFailed
                && r.X == 6
                && result.Outcomes["fail"].Failure == FailureKind.Restored
                && result.Outcomes["fail"].Remaining.Count == 0
                && p.X == 4,
            "Each failure mode classified and isolated"
        );
    }

    static void IncompleteCleanupNamesWhatRemainsAndBlocksRetry()
    {
        var restorations = new (string Name, Action<Scene> Break, Action<Scene> Mend)[]
        {
            ("a restoration that reports failure", s => s.FailRestore = true, s => s.FailRestore = false),
            ("a restoration that throws", s => s.ThrowRestore = true, s => s.ThrowRestore = false),
        };
        foreach (var c in restorations)
        {
            var (scene, p, q, r) = World();
            var engine = new PatchEngine(scene);
            Assert(
                engine.Apply(Doc(Item("first", "q", 40)), "pack").Outcomes["first"].Applied && q.X == 40,
                c.Name + ": earlier work applies"
            );
            scene.FailingTarget = p;
            c.Break(scene);
            var failed = engine.Apply(Doc(Item("move", "p", 90) + "," + Item("sibling", "r", 60)), "pack").Outcomes;
            Assert(
                failed["move"].Failure == FailureKind.IncompleteCleanup
                    && failed["move"].Remaining.Count == 1
                    && failed["sibling"].Applied
                    && r.X == 60,
                c.Name + ": an unverified restoration has remaining state and leaves its sibling applied"
            );
            scene.FailingTarget = null;
            c.Mend(scene);
            var calls = scene.MutationCalls;
            var other = engine.Apply(Doc(Item("other", "p", 20) + "," + Item("unrelated", "r", 30)), "other").Outcomes;
            Assert(
                other["other"].Failure == FailureKind.Blocked
                    && other["other"].Remaining.SequenceEqual(failed["move"].Remaining)
                    && p.X == 90
                    && other["unrelated"].Applied
                    && r.X == 30
                    && scene.MutationCalls == calls + 1
                    && q.X == 40,
                c.Name + ": the blocked target leaves unrelated and prior work intact"
            );
        }
    }

    static void ReloadEvaluatesAgainWithoutWithinLoadRetry()
    {
        var (scene, p, _, _) = World();
        var engine = new PatchEngine(scene);
        var json = Doc(Item("move", "p", 90) + "," + Item("keep", "q", 50));
        scene.FailingTarget = p;
        var first = engine.Apply(json, "pack");
        scene.FailingTarget = null;
        var calls = scene.MutationCalls;
        var again = engine.Apply(json, "pack");
        Assert(
            first.Outcomes["move"].Failure == FailureKind.Restored
                && first.Outcomes["keep"].Applied
                && again.Outcomes["move"].Failure == FailureKind.AlreadyFailed
                && p.X == 4
                && again.Outcomes["keep"].Applied
                && scene.MutationCalls == calls + 1,
            "Same load skips failed entry"
        );
        engine.Reenter();
        Assert(engine.Apply(json, "pack").Outcomes["move"].Applied && p.X == 90, "Next load evaluates again");

        var g = World();
        var guarded = new PatchEngine(g.scene);
        g.scene.FailingTarget = g.p;
        g.scene.FailRestore = true;
        guarded.Apply(Doc(Item("move", "p", 90)), "pack");
        g.scene.FailingTarget = null;
        g.scene.FailRestore = false;
        guarded.Reenter();
        Assert(
            guarded.Apply(Doc(Item("move", "p", 90)), "pack").Outcomes["move"].Failure == FailureKind.Blocked,
            "Retained object stays blocked across reload"
        );
        g.scene.Objects["p"] = new List<object> { NewBox(4) };
        Assert(
            guarded.Reenter().Released == 1
                && guarded.Apply(Doc(Item("move", "p", 90)), "pack").Outcomes["move"].Applied,
            "Reloaded object evaluates afresh"
        );
    }

    static void SessionDistinguishesRefusalRestoredAndIncompleteCleanup()
    {
        var w = new EditWorld();
        Assert(w.Session.Edit(Q, At(40), null).Applied && w.Q.X == 40, "Independent edit applies");
        var calls = w.Scene.MutationCalls;
        var groups = w.MapEditor.UndoGroups.Count;
        Assert(
            w.Session.Edit(P, null, null).Failure == FailureKind.Refused && w.Scene.MutationCalls == calls,
            "Empty edit refused without mutation"
        );
        w.Scene.FailNextApplies = 1;
        Assert(
            w.Session.Edit(P, At(70), null).Failure == FailureKind.Restored
                && w.P.X == 4
                && w.MapEditor.UndoGroups.Count == groups
                && NotNull(w.ScenePatchFile["modifications"]).Count() == 1,
            "Failed edit restores"
        );
        Assert(w.Session.Edit(P, At(71), null).Applied && w.P.X == 71, "Restored failure accepts immediate retry");
        w.Scene.FailNextApplies = 1;
        w.Scene.RefuseState = s => s.Placement?.Position[0] != 80;
        w.Scene.FailRestore = true;
        var incomplete = w.Session.Edit(P, At(80), null);
        w.Scene.RefuseState = null;
        w.Scene.FailRestore = false;
        Assert(
            incomplete.Failure == FailureKind.IncompleteCleanup
                && incomplete.Remaining.Count > 0
                && w.Session.CleanupUnverified(P)
                && w.Session.RemainingState(P).SequenceEqual(incomplete.Remaining)
                && (double)NotNull(
                    NotNull(
                        NotNull(NotNull(NotNull(w.ScenePatchFile["modifications"])["place-p"])["placement"])["position"]
                    )[0]
                ) == 71,
            "Incomplete cleanup preserves file"
        );
        calls = w.Scene.MutationCalls;
        var blocked = w.Session.Edit(P, At(72), null);
        Assert(
            blocked.Failure == FailureKind.Blocked
                && blocked.Remaining.SequenceEqual(incomplete.Remaining)
                && w.Scene.MutationCalls == calls
                && w.Session.Edit(Q, At(41), null).Applied
                && w.Q.X == 41,
            "Further edit blocked while unrelated edit stays open"
        );
    }

    static void RecheckRunsFreshChecksAndRefreshDoesNotMutate()
    {
        var w = new EditWorld();
        Assert(w.Session.Edit(P, At(30), null, w.Pin(P)).Applied, "Edit applies");
        w.Inventory.Refresh();
        w.Scene.FailNextApplies = 1;
        w.Scene.RefuseState = s => s.Placement?.Position[0] != 80;
        w.Scene.FailRestore = true;
        Assert(
            w.Session.Edit(P, At(80), null, w.Pin(P)).Failure == FailureKind.IncompleteCleanup,
            "Cleanup is incomplete"
        );
        w.Scene.RefuseState = null;
        w.Scene.FailRestore = false;
        var calls = w.Scene.MutationCalls;
        w.Inventory.Refresh();
        Assert(
            w.Scene.MutationCalls == calls && w.P.X == 80 && w.Session.CleanupUnverified(P),
            "Refresh mutates nothing and keeps guard"
        );
        w.Scene.FailApply = true;
        var stuck = w.Session.Recheck(P, w.Pin(P));
        w.Scene.FailApply = false;
        Assert(
            stuck.Failure == FailureKind.IncompleteCleanup && w.Session.CleanupUnverified(P),
            "Failing recheck keeps guard"
        );
        w.Inventory.Refresh();
        var resolves = w.Scene.ResolveCalls;
        Assert(
            w.Session.Recheck(P, w.Pin(P)).Applied
                && w.P.X == 30
                && !w.Session.CleanupUnverified(P)
                && w.Session.RemainingState(P).Count == 0
                && w.Scene.ResolveCalls > resolves,
            "Recheck resolves afresh and lifts guard"
        );
        var stale = w.Pin(P);
        w.P.X = 31;
        calls = w.Scene.MutationCalls;
        Assert(
            w.Session.Recheck(P, stale).Failure == FailureKind.Refused && w.Scene.MutationCalls == calls,
            "Stale recheck refused"
        );
        w.P.X = 30;
        w.Inventory.Refresh();
        calls = w.Scene.MutationCalls;
        Assert(
            w.Session.Recheck(P, w.Pin(P)).Applied
                && w.Scene.MutationCalls == calls
                && w.Session.Edit(P, At(33), null, w.Pin(P)).Applied
                && w.P.X == 33,
            "Agreeing recheck mutates nothing and unblocks"
        );
    }

    static void RemainingStateIsHonestWhenItCannotCompare()
    {
        var before = new ObjectState(At(4), true);
        foreach (
            var (name, prior, read, cause) in new (string, ObjectState?, Func<ObjectState>, string?)[]
            {
                ("unreadable", before, () => throw new InvalidOperationException("injected read"), null),
                ("unverified capability", before, () => new ObjectState(At(4), true), "mask registration"),
                ("missing prior", null, () => before, null),
                ("changed activity", before, () => new ObjectState(At(4), false), null),
            }
        )
        {
            var lines = RemainingState.Describe(prior, read, cause);
            Assert(
                lines.Count == 1
                    && !String.IsNullOrWhiteSpace(lines[0])
                    && (cause == null || !lines[0].Contains(cause)),
                name + ": remaining state count is 1"
            );
        }
    }

    static void PendingRestoredOutputIsNoIncompleteCleanup()
    {
        var scene = new OutputScene { Origin = 0 };
        var p = NewBox(4);
        scene.Objects["p"] = new List<object> { p };
        var session = new PatchEditingSession(new PatchEngine(scene), new NativeMapEditor(), new Store());
        scene.FailNextApplies = 1;
        scene.Pending = true;
        Assert(
            session.Edit(P, At(70), null).Failure == FailureKind.AwaitingOutput && p.X == 4,
            "Restored edit with pending output waits"
        );
        var waiting = session.Edit(P, At(71), null);
        Assert(
            waiting.Failure == FailureKind.AwaitingOutput
                && waiting.Remaining.Count == 0
                && p.X == 4
                && !session.CleanupUnverified(P)
                && session.GuardOutcome(P) is { } guard
                && RecoveryGuidance.For(guard)?.Kind == FailureKind.AwaitingOutput,
            "Waiting edit is not incomplete cleanup"
        );
        scene.Pending = false;
        Assert(session.Edit(P, At(72), null).Applied && p.X == 72, "Edits resume once output completes");

        var engineScene = new OutputScene { Origin = 0 };
        engineScene.Objects["p"] = new List<object> { NewBox(4) };
        var engine = new PatchEngine(engineScene);
        engineScene.FailNextApplies = 1;
        engineScene.Pending = true;
        Assert(
            engine.Apply(Doc(Item("move", "p", 90)), "pack").Outcomes["move"].Failure == FailureKind.AwaitingOutput
                && engine.Apply(Doc(Item("other", "p", 91)), "other").Outcomes["other"].Failure
                    == FailureKind.AwaitingOutput,
            "World-load failure with pending output waits"
        );
    }

    static void FailedOutputKeepsTheTargetBlocked()
    {
        var scene = new OutputScene
        {
            Origin = 0,
            FailApply = true,
            Pending = true,
        };
        var p = NewBox(4);
        scene.Objects["p"] = new List<object> { p };
        var engine = new PatchEngine(scene);
        Assert(
            engine.Apply(Doc(Item("move", "p", 50)), "pack").Outcomes["move"].Failure == FailureKind.AwaitingOutput
                && p.X == 4,
            "Restored target waits for its output"
        );
        scene.FailApply = false;
        scene.Pending = false;
        scene.Failed = "terrain rebuild failed";
        var failedOutput = engine.Apply(Doc(Item("other", "p", 60)), "other").Outcomes["other"];
        Assert(
            !failedOutput.Applied && failedOutput.Failure == FailureKind.Blocked && p.X == 4,
            "A failed output blocks the target"
        );
        scene.Failed = null;
        var cleared = engine.Apply(Doc(Item("third", "p", 70)), "third").Outcomes["third"];
        Assert(
            !cleared.Applied && cleared.Failure == FailureKind.Blocked && p.X == 4,
            "The target stays blocked after the output later clears"
        );
    }

    static void UnreadableBeforeStateDoesNotBlockAndCleanupStaysHonest()
    {
        var (scene, _, q, _) = World();
        var engine = new PatchEngine(scene);
        Assert(
            engine.Apply(Doc(Item("move", "q", 30)), "pack").Outcomes["move"].Applied && q.X == 30,
            "A first apply records the before-state"
        );
        scene.FailRead = true;
        Assert(
            engine.Apply(Doc(Item("move", "q", 40)), "pack").Outcomes["move"].Applied && q.X == 40,
            "An unreadable before-state does not block a later apply"
        );
        scene.FailApply = true;
        scene.FailRestore = true;
        var unverified = engine.Apply(Doc(Item("break", "q", 99)), "pack2").Outcomes["break"];
        Assert(
            !unverified.Applied
                && unverified.Failure == FailureKind.IncompleteCleanup
                && unverified.Remaining.Count == 1,
            "A failed restoration after an unreadable before-state reports incomplete cleanup"
        );
    }
}
