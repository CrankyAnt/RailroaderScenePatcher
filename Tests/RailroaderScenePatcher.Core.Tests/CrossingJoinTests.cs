// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using static CoverageKit;

static class CrossingJoinTests
{
    const string Pack = "author/pack";

    static string Modification(string id, string relationships, string path = CrossingPath) =>
        "\"" + id + "\":{" + Target(path) + ",\"relationships\":{" + relationships + "},\"dependsOn\":[]}";

    static readonly string Reroute = Modification(
        "reroute",
        "\"crossingCoverage\":{\"circuits\":{" + Tracks("Pipr", "Snew") + "}}"
    );
    static readonly string Siding = Modification(
        "siding",
        "\"crossingCoverage\":{\"additions\":{" + Tracks("siding", "Sspur") + "}}"
    );
    static readonly string File = Doc(Reroute + "," + Siding);
    static readonly string[] NativeSpanIds = { "Pcyi", "Pipr", "Pws9", "Pdlh", "P6id", "P1db", "Qa", "Qi", "Qb" };

    sealed class World : IDisposable
    {
        public readonly FakeCrossingWorld Coverage = new FakeCrossingWorld();
        FakeCrossing? crossing,
            other;
        public FakeCrossing Crossing
        {
            get => crossing ?? throw new MissingValueException();
            set => crossing = value;
        }
        public FakeCrossing Other
        {
            get => other ?? throw new MissingValueException();
            set => other = value;
        }
        public readonly LocalPeer Local;
        public readonly TestDiagnostics Diagnostics = new TestDiagnostics();
        PatchRuntime? runtime;
        public int Scenes;
        public object? Graph;

        public World()
        {
            Build();
            Local = new LocalPeer(() =>
            {
                Scenes++;
                return new CrossingCoverageScene(Coverage, Capability.Unchecked);
            });
        }

        void Build()
        {
            Crossing = new FakeCrossing();
            Other = new FakeCrossing();
            Crossing.Circuits.Add(
                new FakeCircuit
                {
                    Spans = new[]
                    {
                        Coverage.Span("Pcyi", "Sold", 308, 550),
                        Coverage.Span("Pipr", "Sold", 292, 308),
                        Coverage.Span("Pws9", "Sold", 292, 50),
                    },
                }
            );
            Crossing.Circuits.Add(
                new FakeCircuit
                {
                    Spans = new[]
                    {
                        Coverage.Span("Pdlh", "Sother", 200, 390),
                        Coverage.Span("P6id", "Sother", 190, 200),
                        Coverage.Span("P1db", "Sother", 190, 10),
                    },
                }
            );
            Other.Circuits.Add(
                new FakeCircuit
                {
                    Spans = new[]
                    {
                        Coverage.Span("Qa", "Sother", 1, 5),
                        Coverage.Span("Qi", "Sother", 5, 6),
                        Coverage.Span("Qb", "Sother", 6, 9),
                    },
                }
            );
            Coverage.Objects[CrossingPath] = new List<object> { Crossing };
            Coverage.Objects[OtherPath] = new List<object> { Other };
        }

        public void Leave()
        {
            Coverage.SceneUnloaded();
            Local.Unload();
        }

        public void Dispose() => Local.Dispose();

        public ScenePatchFileResult Join(string? file = null)
        {
            Build();
            return Callback(Graph = new object(), file);
        }

        public ScenePatchFileResult Callback(object graph, string? file = null)
        {
            if (Local.Enter("map", graph) != WorldEntry.Repeated || runtime == null)
                runtime = new PatchRuntime(NotNull(Local.Engine), Diagnostics, "0.5.0", "0.6.3");
            return RuntimeRuns.Load(runtime, file ?? File, new PatchSource(Pack, "Pack", "1.0.0"));
        }

        bool Both(string segment) => new[] { 500.0, 300, 100 }.All(d => Coverage.Detects(Crossing, segment, d));

        bool Nowhere(string segment) => !new[] { 500.0, 300, 100 }.Any(d => Coverage.Detects(Crossing, segment, d));

        public List<FakeSpan> OwnedSpans => Coverage.Graph.Values.Where(s => s.Owned).ToList();
        public string OwnedIds =>
            String.Join(",", OwnedSpans.Select(s => s.Id).OrderBy(id => id, StringComparer.Ordinal));
        public string? DetectionProblem =>
            !Both("Snew") ? "the selected track does not detect"
            : !Both("Sspur") ? "the added track does not detect"
            : !new[] { 300.0, 195, 100 }.All(d => Coverage.Detects(Crossing, "Sother", d))
                ? "the retained circuit does not detect"
            : !Nowhere("Sold") ? "the old route still detects"
            : null;
        public string? SetProblem
        {
            get
            {
                if (Crossing.Circuits.Count != 3 || Crossing.Circuits.Count(c => c.Addition != null) != 1)
                    return "the crossing evaluates " + Crossing.Circuits.Count + " circuits";
                if (OwnedSpans.Count != 6 || OwnedSpans.Any(s => s.Destroyed))
                    return OwnedSpans.Count + " owned spans are registered: " + OwnedIds;
                if (OwnedSpans.Any(s => s.Id.EndsWith(".2", StringComparison.Ordinal)))
                    return "an owned span has a suffixed ID: " + OwnedIds;
                if (!NativeSpanIds.All(id => Coverage.Graph.TryGetValue(id, out var s) && !s.Owned && !s.Destroyed))
                    return "a detection span from the map is not registered";
                return Other.Circuits.Count != 1 ? "the other crossing changed" : null;
            }
        }
        public string? Problem => DetectionProblem ?? SetProblem;
        public string? Leftover => OwnedSpans.Count != 0 ? "owned spans remain: " + OwnedIds : null;
        public string Counters =>
            Coverage.Mutations + "/" + Coverage.Created + "/" + Scenes + "/" + Diagnostics.Failures.Count;
    }

    static string Errors(ScenePatchFileResult result) =>
        result.Error
        ?? String.Join("; ", result.Outcomes.Where(o => !o.Value.Applied).Select(o => o.Key + ": " + o.Value.Error));

    static bool Applied(ScenePatchFileResult result) =>
        result.Error == null && result.Outcomes.Count > 0 && result.Outcomes.Values.All(o => o.Applied);

    public static void Run()
    {
        ALaterJoinReconstructsTheCrossingOnTheJoiningPeerOnly();
        RepeatedCallbacksDuplicateNothing();
        AReconnectBuildsOneSetInTheRebuiltWorld();
        ARetainedWorldKeepsItsOneSet();
        EachSupplyingModIsReconstructedUnderItsOwnIdentities();
        AMissingPrerequisiteFailsOnThatPeerOnly();
        AnEarlyCheckKeepsCoverageOfACrossingWhoseSceneIsNotLoaded();
        EndingTheStateRestoresNativeCoverage();
        Console.WriteLine("PASS: crossing detection reconstructed per peer on later join and reconnect");
    }

    static void ALaterJoinReconstructsTheCrossingOnTheJoiningPeerOnly()
    {
        var host = new World();
        var client = new World();
        Assert(Applied(host.Join()) && host.Problem == null, "Host builds crossing changes");
        var before = host.Counters;
        var hostIds = host.OwnedIds;
        Assert(
            client.OwnedSpans.Count == 0
                && client.Crossing.Circuits.Count == 2
                && Applied(client.Join())
                && client.Problem == null
                && client.OwnedIds == hostIds
                && host.Counters == before
                && host.Problem == null
                && client.Diagnostics.Failures.Count == 0,
            "Joining peer builds identical persistent identities without touching host"
        );
    }

    static void RepeatedCallbacksDuplicateNothing()
    {
        var peer = new World();
        Assert(Applied(peer.Join()), "Join applies");
        var before = peer.Counters;
        var circuits = peer.Crossing.Circuits.ToArray();
        for (var i = 0; i < 3; i++)
            Assert(Applied(peer.Callback(NotNull(peer.Graph))) && peer.Problem == null, "Repeated callback reconciles");
        Assert(
            peer.Counters == before && peer.Crossing.Circuits.SequenceEqual(circuits) && peer.Local.Reentries == 0,
            "Repeated callbacks mutate nothing"
        );
    }

    static void AReconnectBuildsOneSetInTheRebuiltWorld()
    {
        var host = new World();
        var client = new World();
        host.Join();
        client.Join();
        var ids = client.OwnedIds;
        var hostState = host.Counters;
        var old = client.Crossing;
        client.Leave();
        Assert(
            client.Leftover == null && host.Problem == null && host.Counters == hostState,
            "Leave unloads client additions without affecting host"
        );
        var rejoined = client.Join();
        var reentry = NotNull(client.Local.LastReentry);
        Assert(
            client.Local.Reentries == 1
                && reentry.Released == 1
                && reentry.Retained == 0
                && reentry.Failures.Count == 0
                && client.Scenes == 1,
            "Rejoin releases destroyed crossing cleanly"
        );
        Assert(
            Applied(rejoined)
                && client.Problem == null
                && client.OwnedIds == ids
                && !ReferenceEquals(client.Crossing, old)
                && old.Circuits.Count == 3
                && client.Diagnostics.Failures.Count == 0
                && host.Counters == hostState,
            "Rebuilt crossing patched once without touching old crossing or host"
        );
        client.Leave();
        client.Join();
        client.Leave();
        Assert(
            Applied(client.Join())
                && client.Problem == null
                && client.OwnedIds == ids
                && NotNull(client.Local.LastReentry).Failures.Count == 0,
            "Further reconnects keep one set"
        );
    }

    static void ARetainedWorldKeepsItsOneSet()
    {
        var peer = new World();
        peer.Join();
        var before = peer.Counters;
        var ids = peer.OwnedIds;
        peer.Local.Unload();
        var again = peer.Callback(new object());
        Assert(
            NotNull(peer.Local.LastReentry).Retained == 1
                && NotNull(peer.Local.LastReentry).Released == 0
                && Applied(again)
                && peer.Problem == null
                && peer.Counters == before
                && peer.OwnedIds == ids,
            "Retained crossing reconciles without writes or rebuilds"
        );
    }

    static void EachSupplyingModIsReconstructedUnderItsOwnIdentities()
    {
        var peer = new World();
        peer.Coverage.Segments["Sloop"] = new List<double> { 600 };
        var other = Doc(
            Modification("siding", "\"crossingCoverage\":{\"additions\":{" + Tracks("siding", "Sloop") + "}}")
        );
        string? Twice()
        {
            var second = NotNull(peer.Local.Engine).Apply(other, "other/pack");
            if (!Applied(second))
                return Errors(second);
            if (
                peer.OwnedSpans.Count != 9
                || peer.Crossing.Circuits.Count != 4
                || peer.OwnedSpans.Any(s => s.Id.EndsWith(".2", StringComparison.Ordinal))
            )
                return "owned spans: " + peer.OwnedIds;
            return new[] { 500.0, 300, 100 }.All(d => peer.Coverage.Detects(peer.Crossing, "Sloop", d))
                ? peer.DetectionProblem
                : "the other mod's track does not detect";
        }
        Assert(Applied(peer.Join()) && Twice() == null, "Both mods apply on first join");
        var ids = peer.OwnedIds;
        peer.Leave();
        Assert(
            Applied(peer.Join()) && Twice() == null && peer.OwnedIds == ids && Twice() == null,
            "Reconnect reconstructs each mod under its own scope once"
        );
    }

    static void AMissingPrerequisiteFailsOnThatPeerOnly()
    {
        var host = new World();
        host.Join();
        var hostState = host.Counters;
        var noTrack = new World();
        noTrack.Coverage.Segments.Remove("Sspur");
        var result = noTrack.Join();
        Assert(
            Applied(result)
                && noTrack.Crossing.Circuits.Count == host.Crossing.Circuits.Count
                && !noTrack.Coverage.Detects(noTrack.Crossing, "Sspur", 300)
                && noTrack.Coverage.Detects(noTrack.Crossing, "Snew", 300),
            "A missing track costs that peer only the detection on it: " + Errors(result)
        );
        var twin = new World();
        twin.Local.Enter("map", new object());
        twin.Coverage.Objects[CrossingPath].Add(new FakeCrossing());
        result = NotNull(twin.Local.Engine).Apply(File, Pack);
        Assert(
            result.Outcomes.Values.All(o => !o.Applied && NotNull(o.Error).Contains(PatchEngine.TargetAmbiguous))
                && twin.Coverage.Mutations == 0
                && host.Counters == hostState
                && host.Problem == null,
            "Ambiguous crossing changes nothing and keeps host intact"
        );
    }

    static void AnEarlyCheckKeepsCoverageOfACrossingWhoseSceneIsNotLoaded()
    {
        var peer = new World();
        peer.Join();
        var before = peer.Counters;
        peer.Local.Unload();
        peer.Crossing.SceneLoaded = false;
        peer.Local.Prepare("map");
        Assert(
            NotNull(peer.Local.LastReentry).Retained == 1
                && NotNull(peer.Local.LastReentry).Released == 0
                && NotNull(peer.Local.LastReentry).Failures.Count == 0
                && peer.SetProblem == null,
            "Early check retains unloaded crossing"
        );
        peer.Crossing.SceneLoaded = true;
        Assert(
            Applied(peer.Callback(new object()))
                && peer.Problem == null
                && peer.Counters == before
                && peer.Local.Reentries == 1,
            "World-load callback joins early attempt without mutations"
        );
    }

    static void EndingTheStateRestoresNativeCoverage()
    {
        var peer = new World();
        peer.Join();
        var ids = peer.OwnedIds;
        peer.Local.Dispose();
        Assert(
            peer.Leftover == null
                && peer.Crossing.Circuits.Count == 2
                && String.Join(",", peer.Crossing.Circuits.SelectMany(c => c.Spans).Select(s => s.Id))
                    == "Pcyi,Pipr,Pws9,Pdlh,P6id,P1db"
                && new[] { 500.0, 300, 100 }.All(d => peer.Coverage.Detects(peer.Crossing, "Sold", d)),
            "Dispose restores native circuits and detection"
        );
        Assert(
            Applied(peer.Callback(new object())) && peer.Scenes == 2 && peer.Problem == null && peer.OwnedIds == ids,
            "New state rebuilds same persistent identities"
        );
    }
}
