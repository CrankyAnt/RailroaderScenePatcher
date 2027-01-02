// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class FaultInjectionTests
{
#if SCENE_PATCHER_FAULTS
    internal static void Run()
    {
        AfterMutationIsRestoredOnce();
        DuringRestorationLeavesAnIncompleteCleanup();
        FileImportTests.InjectedImportFaultIsHandledOnce();
        RecoveryCoverageTests.RunInjectedInterruption();
        RoadBridgeTests.RunFailureAfterRebuild();
        DuplicatedPartTests.AnOriginalThatCannotBePutBackIsReported();
        foreach (var point in new[] { FaultInjection.AfterMutation, FaultInjection.AfterTakingOver })
            EditorToolsTests.FailedTakeOver(null, _ => FaultInjection.Arm(point), point + ": ");
        Console.WriteLine("PASS: fault build arms each injected failure once and handles it as a real failure");
    }

    static string Item(string id, string path, double x) =>
        "\""
        + id
        + "\":{\"target\":{\"scene\":\"s\",\"path\":\""
        + path
        + "\",\"component\":\"c\"},\"placement\":{\"mode\":\"fixed\",\"position\":["
        + x
        + ",2,3],\"rotation\":[0,0,0,1]},\"dependsOn\":[]}";

    static Box NewBox(double x) =>
        new Box { Position = new[] { x, 2.0, 3.0 }, Rotation = new[] { 0.0, 0.0, 0.0, 1.0 } };

    static void AfterMutationIsRestoredOnce()
    {
        var scene = new Scene { Origin = 0 };
        var p = NewBox(4);
        var q = NewBox(5);
        scene.Objects["p"] = new List<object> { p };
        scene.Objects["q"] = new List<object> { q };
        var engine = new PatchEngine(scene);
        FaultInjection.Arm(FaultInjection.AfterMutation);
        var result = engine.Apply(Doc(Item("move", "p", 90) + "," + Item("next", "q", 50)), "pack");
        Assert(
            result.Outcomes["move"].Failure == FailureKind.Restored && p.X == 4,
            "The armed failure trips at the first mutation and is restored"
        );
        Assert(
            result.Outcomes["next"].Applied && q.X == 50 && FaultInjection.Armed == null,
            "The failure trips once and disarms"
        );
        engine.Reenter();
        Assert(
            engine.Apply(Doc(Item("move", "p", 90)), "pack").Outcomes["move"].Applied && p.X == 90,
            "The next load attempt applies normally"
        );
    }

    static void DuringRestorationLeavesAnIncompleteCleanup()
    {
        var scene = new Scene { Origin = 0 };
        var p = NewBox(4);
        scene.Objects["p"] = new List<object> { p };
        var session = new PatchEditingSession(new PatchEngine(scene), new NativeMapEditor(), new Store());
        FaultInjection.Arm(FaultInjection.DuringRestoration);
        var failed = session.Edit(
            new TargetIdentity("s", "p", "c"),
            new Placement(new[] { 80.0, 2, 3 }, new[] { 0.0, 0, 0, 1 }),
            null
        );
        Assert(
            failed.Failure == FailureKind.IncompleteCleanup && p.X == 80 && failed.Remaining.Count > 0,
            "A failed restoration leaves the attempt's state and names what remains"
        );
        Assert(FaultInjection.Armed == null, "The failure disarmed");
        var recheck = session.Recheck(new TargetIdentity("s", "p", "c"));
        Assert(
            recheck.Applied && p.X == 4 && !session.CleanupUnverified(new TargetIdentity("s", "p", "c")),
            "Recheck returns the object to the scene patch file and ends the guard: " + recheck.Error
        );
    }
#endif
}
