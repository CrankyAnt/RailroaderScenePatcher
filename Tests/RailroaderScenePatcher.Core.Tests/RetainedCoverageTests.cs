// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using static CoverageKit;

static class RetainedCoverageTests
{
    public static void Run()
    {
        RetainedCrossingReconcilesWithoutDuplicates();
        ReconstructedCrossingReleasesOnlyItsOwnedSpans();
        IncompleteReleaseIsReportedLocallyAndRetried();
        EarlyCheckKeepsACrossingWhoseSceneIsNotLoaded();
        DiscardedStateRestoresNativeCoverageWhileTheSceneStays();
        FreshStateRefusesPatchedCircuitsAsNative();
        Console.WriteLine(
            "PASS: retained crossing coverage reconciliation, owned cleanup, isolated cleanup failure, early checks over an unloaded scene and discarded state over a remaining scene"
        );
    }

    static string RetainedScenePatchFile =>
        Doc(Cover("reroute", Tracks("Pipr")) + "," + Add("add", Addition("siding", "Sspur")));
    static readonly string[] NativeSpanIds = { "Pcyi", "Pipr", "Pws9", "Pdlh", "P6id", "P1db", "Qa", "Qi", "Qb" };

    static bool NativeSpansRegistered(Fixture f) =>
        NativeSpanIds.All(id => f.World.Graph.TryGetValue(id, out var s) && !s.Owned && !s.Destroyed);

    static bool NoSuffixedIds(Fixture f) => f.World.Graph.Keys.All(id => !id.EndsWith(".2", StringComparison.Ordinal));

    static FakeCrossing Rebuild(Fixture f)
    {
        var crossing = new FakeCrossing();
        crossing.Circuits.Add(new FakeCircuit { Spans = f.OldSpans });
        crossing.Circuits.Add(new FakeCircuit { Spans = f.Retained.Spans });
        f.World.Objects[CrossingPath] = new List<object> { crossing };
        return crossing;
    }

    static void RetainedCrossingReconcilesWithoutDuplicates()
    {
        var f = new Fixture();
        var peer = new LocalPeer(() => f.Scene);
        peer.Enter("map", "graph");
        Assert(
            NotNull(peer.Engine).Apply(RetainedScenePatchFile, "pack").Outcomes.Values.All(o => o.Applied)
                && f.World.Created == 6
                && OwnedAnywhere(f) == 6,
            "Initial coverage applies"
        );
        var circuits = f.Crossing.Circuits.ToArray();
        Assert(
            peer.Enter("map", "rebuilt-graph") == WorldEntry.Reentered
                && NotNull(peer.LastReentry).Retained == 1
                && NotNull(peer.LastReentry).Released == 0,
            "Retained crossing kept on re-entry"
        );
        Assert(
            NotNull(peer.Engine).Apply(RetainedScenePatchFile, "pack").Outcomes.Values.All(o => o.Applied)
                && f.World.Created == 6
                && OwnedAnywhere(f) == 6
                && NoSuffixedIds(f)
                && f.Crossing.Circuits.SequenceEqual(circuits)
                && f.NewRouteDetectsBothWays
                && !f.OldRouteDetects
                && f.RetainedDetectsBothWays
                && DetectsBothWays(f, f.Crossing, "Sspur")
                && NativeSpansRegistered(f),
            "Reconciliation reuses owned state and preserves detection"
        );
    }

    static void ReconstructedCrossingReleasesOnlyItsOwnedSpans()
    {
        var f = new Fixture();
        var peer = new LocalPeer(() => f.Scene);
        peer.Enter("map", "graph");
        NotNull(peer.Engine).Apply(RetainedScenePatchFile, "pack");
        var owned = f.World.Graph.Values.Where(s => s.Owned).ToArray();
        var otherCircuits = f.Other.Circuits.ToArray();
        var rebuilt = Rebuild(f);
        peer.Unload();
        Assert(
            peer.Enter("map", "graph") == WorldEntry.Reentered
                && NotNull(peer.LastReentry).Released == 1
                && NotNull(peer.LastReentry).Failures.Count == 0,
            "Re-entry releases reconstructed crossing"
        );
        Assert(
            owned.All(s => s.Destroyed && !f.World.Registered(s))
                && OwnedAnywhere(f) == 0
                && NativeSpansRegistered(f)
                && f.Other.Circuits.SequenceEqual(otherCircuits)
                && rebuilt.Circuits.Count == 2,
            "Only owned spans released"
        );
        Assert(
            NotNull(peer.Engine).Apply(RetainedScenePatchFile, "pack").Outcomes.Values.All(o => o.Applied)
                && OwnedAnywhere(f) == 6
                && NoSuffixedIds(f)
                && rebuilt.Circuits.Count == 3
                && DetectsBothWays(f, rebuilt, "Snew")
                && DetectsBothWays(f, rebuilt, "Sspur")
                && !new[] { 500.0, 300, 100 }.Any(d => f.World.Detects(rebuilt, "Sold", d)),
            "Rebuilt crossing gets one owned set"
        );
    }

    static void IncompleteReleaseIsReportedLocallyAndRetried()
    {
        var f = new Fixture();
        var peer = new LocalPeer(() => f.Scene);
        peer.Enter("map", "graph");
        NotNull(peer.Engine).Apply(RetainedScenePatchFile, "pack");
        var owned = f.World.Graph.Values.Where(s => s.Owned).ToArray();
        Rebuild(f);
        f.World.StickyDestroy = true;
        peer.Unload();
        peer.Enter("map", "graph");
        var report = NotNull(peer.LastReentry);
        Assert(
            report.Released == 0
                && report.Failures.Count == 1
                && report.Failures[0].Contains(CrossingPath)
                && peer.ReentryError == null
                && peer.Engine != null,
            "Failed release reported locally without breaking engine"
        );
        var otherTracks =
            "\"Qi\":{\"approachA\":"
            + Range("Sother", 1, 5)
            + ",\"island\":"
            + Range("Sother", 5, 6)
            + ",\"approachB\":"
            + Range("Sother", 6, 9)
            + "}";
        Assert(
            NotNull(peer.Engine).Apply(Doc(Cover("other", otherTracks, OtherPath)), "pack").Outcomes["other"].Applied,
            "Unrelated crossing editable after local failure"
        );
        f.World.StickyDestroy = false;
        peer.Unload();
        peer.Enter("map", "graph");
        Assert(
            NotNull(peer.LastReentry).Released == 1
                && NotNull(peer.LastReentry).Failures.Count == 0
                && owned.All(s => !f.World.Registered(s)),
            "Next attempt finishes release"
        );
        Assert(
            NotNull(peer.Engine).Apply(RetainedScenePatchFile, "pack").Outcomes.Values.All(o => o.Applied)
                && f.OwnedRegistered == 6
                && NoSuffixedIds(f),
            "Rebuilt crossing gets one owned set"
        );
    }

    static void EarlyCheckKeepsACrossingWhoseSceneIsNotLoaded()
    {
        var f = new Fixture();
        var peer = new LocalPeer(() => f.Scene);
        peer.Enter("map", "graph");
        var reroute = Doc(Cover("reroute", Tracks("Pipr")));
        Assert(
            NotNull(peer.Engine).Apply(RetainedScenePatchFile, "pack").Outcomes.Values.All(o => o.Applied),
            "Initial coverage applies"
        );
        var owned = f.World.Graph.Values.Where(s => s.Owned).ToArray();
        peer.Unload();
        f.Crossing.SceneLoaded = false;
        peer.Prepare("map");
        Assert(
            NotNull(peer.LastReentry).Released == 0
                && NotNull(peer.LastReentry).Retained == 1
                && NotNull(peer.LastReentry).Failures.Count == 0,
            "Unloaded scene retains crossing"
        );
        f.Crossing.SceneLoaded = true;
        Assert(
            peer.Enter("map", "graph") == WorldEntry.Reentered && peer.Reentries == 1,
            "Callback joins early attempt"
        );
        Assert(
            owned.All(s => !s.Destroyed && f.World.Registered(s))
                && f.NewRouteDetectsBothWays
                && !f.OldRouteDetects
                && DetectsBothWays(f, f.Crossing, "Sspur"),
            "Detection kept"
        );
        Assert(
            NotNull(peer.Engine).Apply(RetainedScenePatchFile, "pack").Outcomes.Values.All(o => o.Applied)
                && OwnedAnywhere(f) == 6
                && NoSuffixedIds(f)
                && f.World.Created == 6,
            "Reapply reuses owned set"
        );
        var rebuilt = Rebuild(f);
        peer.Unload();
        peer.Prepare("map");
        Assert(
            NotNull(peer.LastReentry).Released == 1 && OwnedAnywhere(f) == 0,
            "Early check releases reconstructed crossing"
        );
        Assert(
            NotNull(peer.Engine).Apply(reroute, "pack").Outcomes["reroute"].Applied
                && DetectsBothWays(f, rebuilt, "Snew"),
            "Rebuilt crossing takes reroute"
        );
    }

    static void DiscardedStateRestoresNativeCoverageWhileTheSceneStays()
    {
        var f = new Fixture();
        var peer = new LocalPeer(() => new CrossingCoverageScene(f.World, Capability.Unchecked));
        peer.Enter("map", "graph");
        var doc = Doc(
            Cover("reroute", Tracks("Pipr") + "," + Detached("P6id")) + "," + Add("add", Addition("siding", "Sspur"))
        );
        Assert(NotNull(peer.Engine).Apply(doc, "pack").Outcomes.Values.All(o => o.Applied), "Initial coverage applies");
        peer.Unload();
        peer.Prepare("another-map");
        Assert(
            OwnedAnywhere(f) == 0
                && f.World.Graph.Values.All(s => !s.Owned)
                && f.Native
                && f.OldRouteDetects
                && f.RetainedDetectsBothWays
                && NativeSpansRegistered(f)
                && NotNull(f.Scene.Read(f.Other).Coverage)[CircuitKey.Native("Qi")]?.Kind == CircuitKind.Native,
            "Discarding state restores native coverage"
        );
        Assert(
            peer.Enter("map", "graph") == WorldEntry.Started
                && NotNull(peer.Engine).Apply(doc, "pack").Outcomes.Values.All(o => o.Applied)
                && OwnedAnywhere(f) == 6
                && NoSuffixedIds(f)
                && f.NewRouteDetectsBothWays
                && !f.OldRouteDetects
                && !f.RetainedDetectsBothWays
                && DetectsBothWays(f, f.Crossing, "Sspur"),
            "New state reapplies cleanly"
        );
        peer.Dispose();
        Assert(OwnedAnywhere(f) == 0 && f.Native, "Dispose restores native coverage");
    }

    static void FreshStateRefusesPatchedCircuitsAsNative()
    {
        var f = new Fixture();
        Assert(
            new PatchEngine(f.Scene).Apply(Doc(Cover("reroute", Tracks("Pipr")))).Outcomes["reroute"].Applied,
            "Reroute applies"
        );
        var mutations = f.World.Mutations;
        var refused = new PatchEngine(new CrossingCoverageScene(f.World, Capability.Unchecked))
            .Apply(Doc(Cover("reroute", Tracks("Pipr"))))
            .Outcomes["reroute"];
        Assert(
            !refused.Applied
                && refused.Failure == FailureKind.Refused
                && f.World.Mutations == mutations
                && f.NewRouteDetectsBothWays
                && f.OwnedRegistered == 3,
            "Fresh state refuses patched circuits as native"
        );
    }
}
