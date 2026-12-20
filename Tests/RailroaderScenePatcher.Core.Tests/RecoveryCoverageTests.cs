// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using static CoverageKit;

static class RecoveryCoverageTests
{
    static readonly string[] CompletedAddition = { "siding" };

    public static void Run()
    {
        InterruptedAdditionReconcilesBeforeConstruction();
        InterruptedWorldLoadAdditionNamesItsResidue();
        Console.WriteLine("PASS: interrupted detection additions reconcile before construction and name their residue");
    }

    static void InterruptedAdditionReconcilesBeforeConstruction()
    {
        var (f, session, _, _) = Session();
        Assert(
            session.AddDetection(Crossing, "siding", Extra()).Applied && OwnedAnywhere(f) == 3,
            "First addition applies"
        );
        var kept = f.Crossing.Circuits[2];
        var keptSpans = kept.Spans.ToArray();
        f.World.FailSetSpansOnce = true;
        f.World.StickyDestroy = true;
        var panel = new Scene
        {
            Observations = () =>
                new[]
                {
                    new SceneObservation(
                        f.Crossing,
                        Crossing,
                        FamilyId.CrossingController,
                        true,
                        new double[] { 5, 0, 7 },
                        new double[] { 0, 0, 0, 1 },
                        Array.Empty<ObservedBinding>(),
                        Array.Empty<string>(),
                        Array.Empty<string>(),
                        "Crossing coverage",
                        new SceneObservationDetails
                        {
                            CoverageReferences = f
                                .World.Graph.Values.Where(span => span.Owned)
                                .Select(span =>
                                    ObservedReference.ForId(
                                        ReferenceRole.SpanId,
                                        ReferenceKind.Span,
                                        span.Id,
                                        ReferenceStatus.Observed
                                    )
                                ),
                        }
                    ),
                },
        };
        var inventory = new SceneInventory(panel);
        inventory.Refresh();
        var failed = session.AddDetection(Crossing, "spur", Extra("Sspur"));
        Assert(
            failed.Failure == FailureKind.IncompleteCleanup && OwnedAnywhere(f) == 6 && failed.Remaining.Count > 0,
            "Failed addition reports incomplete cleanup and residue"
        );
        var modifications = NotNull((JObject?)JObject.Parse(NotNull(session.ScenePatchFileText))["modifications"]);
        Assert(
            modifications.Count == 1
                && NotNull(
                        (JObject?)
                            NotNull(
                                NotNull(modifications.Properties().Single().Value["relationships"])["crossingCoverage"]
                            )["additions"]
                    )
                    .Properties()
                    .Select(p => p.Name)
                    .SequenceEqual(CompletedAddition),
            "File keeps only completed addition"
        );
        f.World.StickyDestroy = false;
        var created = f.World.Created;
        Assert(
            session.AddDetection(Crossing, "spur", Extra("Sspur")).Failure == FailureKind.Blocked
                && f.World.Created == created,
            "Construction waits for cleanup verification"
        );
        inventory.CheckFreshness();
        Assert(inventory.IsStale, "Leftover spans mark inspection stale");
        var staleCode = RefusalCode.None;
        try
        {
            inventory.Pin(inventory.Entries.Single());
        }
        catch (RefusalException e)
        {
            staleCode = e.Code;
        }
        Assert(
            staleCode == RefusalCode.StaleInventory && OwnedAnywhere(f) == 6,
            "A stale inspection cannot pin the Recheck"
        );
        var recheck = session.Recheck(Crossing);
        Assert(
            recheck.Applied
                && OwnedAnywhere(f) == 3
                && f.Crossing.Circuits.Count == 3
                && ReferenceEquals(f.Crossing.Circuits[2], kept)
                && kept.Spans.SequenceEqual(keptSpans)
                && f.World.Created == created
                && DetectsBothWays(f, f.Crossing, "Snew"),
            "Recheck clears residue and keeps saved addition"
        );
        Assert(
            session.AddDetection(Crossing, "spur", Extra("Sspur")).Applied
                && OwnedAnywhere(f) == 6
                && f.Crossing.Circuits.Count == 4,
            "Retry builds second addition once"
        );
    }

#if SCENE_PATCHER_FAULTS
    internal static void RunInjectedInterruption()
    {
        var (f, session, _, _) = Session();
        FaultInjection.Arm(FaultInjection.BetweenAdditionSteps);
        var failed = session.AddDetection(Crossing, "siding", Extra());
        Assert(
            failed.Failure == FailureKind.IncompleteCleanup
                && OwnedAnywhere(f) == 3
                && f.Crossing.Circuits.Count == 2
                && failed.Remaining.Count > 0,
            "Interrupted addition leaves spans and residue"
        );
        Assert(
            FaultInjection.Armed == null && NotNull(session.ScenePatchFileText).Contains("\"modifications\": {}"),
            "Fault disarms and file stays empty"
        );
        Assert(
            session.Recheck(Crossing).Applied && f.Native && OwnedAnywhere(f) == 0,
            "Recheck removes interrupted spans"
        );
        Assert(
            session.AddDetection(Crossing, "siding", Extra()).Applied
                && OwnedAnywhere(f) == 3
                && f.Crossing.Circuits.Count == 3,
            "Retry builds addition once"
        );
        var g = new Fixture();
        FaultInjection.Arm(FaultInjection.BetweenAdditionSteps);
        var load = new PatchEngine(g.Scene).Apply(Doc(Add("add", Addition("siding")))).Outcomes["add"];
        Assert(
            load.Failure == FailureKind.IncompleteCleanup && OwnedAnywhere(g) == 3,
            "World-load interruption guarded"
        );
        var (h, recheckSession, _, _) = Session(Doc(Add("add", Addition("siding"))));
        FaultInjection.Arm(FaultInjection.BetweenAdditionSteps);
        var interrupted = recheckSession.Recheck(Crossing);
        Assert(
            interrupted.Failure == FailureKind.IncompleteCleanup
                && OwnedAnywhere(h) == 3
                && FaultInjection.Armed == null,
            "Recheck addition can be interrupted"
        );
        var other = new Scene { Origin = 0 };
        var box = new Box { Position = new[] { 4.0, 2, 3 }, Rotation = new[] { 0.0, 0, 0, 1 } };
        other.Objects["p"] = new System.Collections.Generic.List<object> { box };
        other.FailNextApplies = 1;
        var unrelated = new PatchEngine(other)
            .Apply(Doc(SceneMod("move", "s", "p", "c", "", new[] { 90.0, 2, 3 })), "pack")
            .Outcomes["move"];
        Assert(unrelated.Failure == FailureKind.Restored && box.X == 4, "Unrelated restoration unaffected");
        Assert(
            recheckSession.Recheck(Crossing).Applied && OwnedAnywhere(h) == 3 && h.Crossing.Circuits.Count == 3,
            "Next Recheck completes addition"
        );
    }
#endif

    static void InterruptedWorldLoadAdditionNamesItsResidue()
    {
        var f = new Fixture();
        f.World.FailSetSpansOnce = true;
        f.World.StickyDestroy = true;
        var failed = new PatchEngine(f.Scene).Apply(Doc(Add("add", Addition("siding")))).Outcomes["add"];
        Assert(
            failed.Failure == FailureKind.IncompleteCleanup && failed.Remaining.Count > 0,
            "World-load failure reports remaining owned spans"
        );
    }
}
