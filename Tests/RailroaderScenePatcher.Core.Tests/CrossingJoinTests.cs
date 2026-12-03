// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;

// Crossing changes across a later join and a reconnect, through complete scene patch files: every peer reconstructs the
// detection of a supplying mod in its own world from the persistent identities in the scene patch file.
static class CrossingJoinTests {
    const string CrossingPath = "World/Crossings/Bryson Everett", OtherPath = "World/Crossings/Whittier";
    const string Pack = "author/pack";
    static void Assert(bool value, string message) { if (!value) throw new Exception(message); }
    static string N(double value) => value.ToString(CultureInfo.InvariantCulture);
    static string Target(string path = CrossingPath) => "\"target\":{\"scene\":\"BushnellWhittier\",\"path\":\"" + path + "\",\"component\":\"" + CrossingCoverageScene.ComponentType + "\",\"structure\":\"" + CrossingCoverageScene.Structure + "\"}";
    static string Loc(string segment, double distance) => "{\"segment\":\"" + segment + "\",\"end\":\"a\",\"distance\":" + N(distance) + "}";
    static string Range(string segment, double from, double to) => "{\"from\":" + Loc(segment, from) + ",\"to\":" + Loc(segment, to) + "}";
    // Approach A 308-550, island 292-308 and approach B 292-50 on one segment.
    static string Tracks(string key, string segment) => "\"" + key + "\":{\"approachA\":" + Range(segment, 308, 550) + ",\"island\":" + Range(segment, 292, 308) + ",\"approachB\":" + Range(segment, 292, 50) + "}";
    static string Modification(string id, string relationships, string path = CrossingPath) => "\"" + id + "\":{" + Target(path) + ",\"relationships\":{" + relationships + "},\"dependsOn\":[]}";
    static string Doc(string items) => "{\"formatVersion\":1,\"sourceMap\":{\"mapId\":\"map\"},\"modifications\":{" + items + "}}";
    static readonly string Reroute = Modification("reroute", "\"crossingCoverage\":{\"circuits\":{" + Tracks("Pipr", "Snew") + "}}");
    static readonly string Siding = Modification("siding", "\"crossingCoverage\":{\"additions\":{" + Tracks("siding", "Sspur") + "}}");
    static readonly string File = Doc(Reroute + "," + Siding);
    static readonly string[] NativeSpanIds = { "Pcyi", "Pipr", "Pws9", "Pdlh", "P6id", "P1db", "Qa", "Qi", "Qb" };
    sealed class Rows : IPatchDiagnostics { public readonly List<PatchFailure> Failures = new List<PatchFailure>(); public void Warning(PatchFailure failure) => Failures.Add(failure); }

    // Each peer has its own crossings, track graph and patcher state.
    sealed class World {
        public readonly FakeCrossingWorld Coverage = new FakeCrossingWorld();
        public FakeCrossing Crossing, Other;
        public readonly LocalPeer Local;
        public readonly Rows Diagnostics = new Rows();
        PatchRuntime runtime;
        public int Scenes;
        public World() {
            Build();
            Local = new LocalPeer(() => { Scenes++; return new CrossingCoverageScene(Coverage, Capability.Unchecked); });
        }
        // The crossings as the game builds them from map data: circuit Pipr on the old route and circuit P6id on another track.
        void Build() {
            Crossing = new FakeCrossing(); Other = new FakeCrossing();
            Crossing.Circuits.Add(new FakeCircuit { Spans = new[] { Coverage.Span("Pcyi", "Sold", 308, 550), Coverage.Span("Pipr", "Sold", 292, 308), Coverage.Span("Pws9", "Sold", 292, 50) } });
            Crossing.Circuits.Add(new FakeCircuit { Spans = new[] { Coverage.Span("Pdlh", "Sother", 200, 390), Coverage.Span("P6id", "Sother", 190, 200), Coverage.Span("P1db", "Sother", 190, 10) } });
            Other.Circuits.Add(new FakeCircuit { Spans = new[] { Coverage.Span("Qa", "Sother", 1, 5), Coverage.Span("Qi", "Sother", 5, 6), Coverage.Span("Qb", "Sother", 6, 9) } });
            Coverage.Objects[CrossingPath] = new List<object> { Crossing }; Coverage.Objects[OtherPath] = new List<object> { Other };
        }
        // The peer leaves the session and the game returns to its main menu: the map scenes unload, which destroys the
        // crossings with everything beneath them and every span, and the world-unload callback ends the load attempt.
        public void Leave() {
            Coverage.SceneUnloaded();
            Local.Unload();
        }
        // The peer joins: the game loads the map scenes, which builds new crossings and the map's own detection spans, and calls the
        // world-load callback once with the new track graph.
        public ScenePatchFileResult Join(string file = null) { Build(); return Callback(Graph = new object(), file); }
        public object Graph;
        // The game builds the crossings again while the objects of the earlier ones still stand: no route of the game is
        // known to do this, so it stands for a world the patcher has to clean up itself.
        public void RebuildInPlace() { Local.Unload(); Build(); }
        // A world-load callback: a new load attempt gets its own runtime, as the native entry point gives it.
        public ScenePatchFileResult Callback(object graph, string file = null) {
            if (Local.Enter("map", graph) != WorldEntry.Repeated || runtime == null) runtime = new PatchRuntime(Local.Engine, Diagnostics, "0.5.0", "0.6.3");
            var result = runtime.Apply(file ?? File, new PatchSource(Pack, "Pack", "1.0.0"));
            return result;
        }
        bool Both(string segment) => new[] { 500.0, 300, 100 }.All(d => Coverage.Detects(Crossing, segment, d));
        bool Nowhere(string segment) => !new[] { 500.0, 300, 100 }.Any(d => Coverage.Detects(Crossing, segment, d));
        public List<FakeSpan> OwnedSpans => Coverage.Graph.Values.Where(s => s.Owned).ToList();
        public string OwnedIds => String.Join(",", OwnedSpans.Select(s => s.Id).OrderBy(id => id, StringComparer.Ordinal));
        // Detection covers the selected and added tracks in both passage directions, the untouched circuit keeps
        // detecting, and the old route no longer triggers the crossing.
        public string DetectionProblem => !Both("Snew") ? "the selected track does not detect" : !Both("Sspur") ? "the added track does not detect" : !new[] { 300.0, 195, 100 }.All(d => Coverage.Detects(Crossing, "Sother", d)) ? "the retained circuit does not detect"
            : !Nowhere("Sold") ? "the old route still detects" : null;
        // One set has three circuits, six owned spans and every native span registered.
        public string SetProblem {
            get {
                if (Crossing.Circuits.Count != 3 || Crossing.Circuits.Count(c => c.Addition != null) != 1) return "the crossing evaluates " + Crossing.Circuits.Count + " circuits";
                if (OwnedSpans.Count != 6 || OwnedSpans.Any(s => s.Destroyed)) return OwnedSpans.Count + " owned spans are registered: " + OwnedIds;
                if (OwnedSpans.Any(s => s.Id.EndsWith(".2", StringComparison.Ordinal))) return "an owned span has a suffixed ID: " + OwnedIds;
                if (!NativeSpanIds.All(id => Coverage.Graph.TryGetValue(id, out var s) && !s.Owned && !s.Destroyed)) return "a detection span from the map is not registered";
                if (Other.Circuits.Count != 1) return "the other crossing changed";
                return null;
            }
        }
        public string Problem => DetectionProblem ?? SetProblem;
        // Nothing the patcher owns stands in this world.
        public string Leftover => OwnedSpans.Count != 0 ? "owned spans remain: " + OwnedIds : null;
        public string Counters => Coverage.Mutations + "/" + Coverage.Created + "/" + Scenes + "/" + Diagnostics.Failures.Count;
    }
    static string Errors(ScenePatchFileResult result) => result.Error ?? String.Join("; ", result.Outcomes.Where(o => !o.Value.Applied).Select(o => o.Key + ": " + o.Value.Error));
    static bool Applied(ScenePatchFileResult result) => result.Error == null && result.Outcomes.Count > 0 && result.Outcomes.Values.All(o => o.Applied);

    public static void Run() {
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
    static void ALaterJoinReconstructsTheCrossingOnTheJoiningPeerOnly() {
        var host = new World(); var client = new World();
        var hosted = host.Join();
        Assert(Applied(hosted) && host.Problem == null, "The host builds the crossing changes in its own world: " + Errors(hosted) + " " + host.Problem);
        var before = host.Counters; var hostIds = host.OwnedIds;
        Assert(client.OwnedSpans.Count == 0 && client.Crossing.Circuits.Count == 2, "Nothing reaches the client's world before it joins");
        var joined = client.Join();
        Assert(Applied(joined) && client.Problem == null, "A later join builds detection in the client's world: " + Errors(joined) + " " + client.Problem);
        Assert(client.OwnedIds == hostIds, "The client's additions carry the same persistent identities and belong to its own crossing: " + client.OwnedIds);
        Assert(host.Counters == before && host.Problem == null && client.Diagnostics.Failures.Count == 0, "The join changes nothing in the host's world and reports nothing: " + host.Counters);
    }
    static void RepeatedCallbacksDuplicateNothing() {
        var peer = new World();
        Assert(Applied(peer.Join()), "The join applies");
        var before = peer.Counters; var circuits = peer.Crossing.Circuits.ToArray();
        for (var i = 0; i < 3; i++) {
            var again = peer.Callback(peer.Graph);
            Assert(Applied(again) && peer.Problem == null, "A repeated callback reconciles: " + Errors(again) + " " + peer.Problem);
        }
        Assert(peer.Counters == before && peer.Crossing.Circuits.SequenceEqual(circuits) && peer.Local.Reentries == 0, "Repeated callbacks write and build nothing: " + before + " -> " + peer.Counters);
    }
    // A reconnect goes through the main menu: the game destroyed the crossing with the patcher's additions. The patcher
    // forgets the old crossing without touching the new world and builds one set under the same identities.
    static void AReconnectBuildsOneSetInTheRebuiltWorld() {
        var host = new World(); var client = new World();
        host.Join(); client.Join();
        var ids = client.OwnedIds; var hostState = host.Counters; var old = client.Crossing;
        client.Leave();
        Assert(client.Leftover == null && host.Problem == null && host.Counters == hostState, "Leaving unloads the client's additions with its scenes and leaves the host as it was: " + client.Leftover);
        var rejoined = client.Join();
        var reentry = client.Local.LastReentry;
        Assert(client.Local.Reentries == 1 && reentry.Released == 1 && reentry.Retained == 0 && reentry.Failures.Count == 0 && client.Scenes == 1, "The new load attempt releases the crossing the game destroyed, without a cleanup failure: released " + reentry.Released + "; " + String.Join("; ", reentry.Failures));
        Assert(Applied(rejoined) && client.Problem == null && client.OwnedIds == ids, "The rebuilt crossing gets one set under the same identities: " + Errors(rejoined) + " " + client.Problem + " " + client.OwnedIds);
        Assert(!ReferenceEquals(client.Crossing, old) && old.Circuits.Count == 3, "The destroyed crossing is not written to");
        Assert(client.Diagnostics.Failures.Count == 0 && host.Counters == hostState, "The reconnect reports nothing and changes nothing on the host");
        client.Leave(); client.Join(); client.Leave();
        Assert(Applied(client.Join()) && client.Problem == null && client.OwnedIds == ids && client.Local.LastReentry.Failures.Count == 0, "Further reconnects keep one set: " + client.Problem);
    }
    // A new load attempt over a world the game kept, as a host that stops and starts hosting keeps its map: the crossing
    // still stands under its identity, so its additions are reconciled and nothing is built again.
    static void ARetainedWorldKeepsItsOneSet() {
        var peer = new World();
        peer.Join();
        var before = peer.Counters; var ids = peer.OwnedIds;
        peer.Local.Unload();
        var again = peer.Callback(new object());
        Assert(peer.Local.LastReentry.Retained == 1 && peer.Local.LastReentry.Released == 0 && Applied(again) && peer.Problem == null, "The retained crossing reconciles: " + Errors(again) + " " + peer.Problem);
        Assert(peer.Counters == before && peer.OwnedIds == ids, "Reconciling a retained crossing writes and builds nothing: " + before + " -> " + peer.Counters);
    }
    // Two supplying mods use the same addition IDs at one crossing. After a reconnect each mod's additions exist once, under
    // that mod's scope.
    static void EachSupplyingModIsReconstructedUnderItsOwnIdentities() {
        var peer = new World();
        peer.Coverage.Segments["Sloop"] = new List<double> { 600 };
        var other = Doc(Modification("siding", "\"crossingCoverage\":{\"additions\":{" + Tracks("siding", "Sloop") + "}}"));
        string Twice() {
            var second = peer.Local.Engine.Apply(other, "other/pack");
            if (!Applied(second)) return Errors(second);
            if (peer.OwnedSpans.Count != 9 || peer.Crossing.Circuits.Count != 4 || peer.OwnedSpans.Any(s => s.Id.EndsWith(".2", StringComparison.Ordinal))) return "owned spans: " + peer.OwnedIds;
            return new[] { 500.0, 300, 100 }.All(d => peer.Coverage.Detects(peer.Crossing, "Sloop", d)) ? peer.DetectionProblem : "the other mod's track does not detect";
        }
        Assert(Applied(peer.Join()) && Twice() == null, "Both mods apply at the first join: " + Twice());
        var ids = peer.OwnedIds;
        peer.Leave();
        Assert(Applied(peer.Join()) && Twice() == null && peer.OwnedIds == ids, "After a reconnect each mod's additions exist once under its own scope: " + Twice());
        Assert(Twice() == null, "A repeated application of the second mod adds nothing");
    }
    // A prerequisite that one peer lacks refuses that modification on that peer before any change. Its other modifications
    // apply, and the other peer has the whole set.
    static void AMissingPrerequisiteFailsOnThatPeerOnly() {
        var host = new World(); host.Join();
        var hostState = host.Counters;
        ScenePatchFileResult result;
        var noTrack = new World(); noTrack.Coverage.Segments.Remove("Sspur");
        result = noTrack.Join();
        Assert(!result.Outcomes["siding"].Applied && result.Outcomes["siding"].Error.Contains("track segment Sspur is missing") && result.Outcomes["reroute"].Applied && noTrack.OwnedSpans.Count == 3 && noTrack.Crossing.Circuits.Count == 2,
            "A track this peer lacks refuses the detection addition and builds no span for it: " + Errors(result));
        var twin = new World();
        twin.Local.Enter("map", new object());
        twin.Coverage.Objects[CrossingPath].Add(new FakeCrossing());
        result = twin.Local.Engine.Apply(File, Pack);
        Assert(result.Outcomes.Values.All(o => !o.Applied && o.Error.Contains(PatchEngine.TargetAmbiguous)) && twin.Coverage.Mutations == 0, "A crossing identity that is ambiguous on this peer changes nothing: " + Errors(result));
        Assert(host.Counters == hostState && host.Problem == null, "The host keeps its set");
    }
    // A native check retains a crossing that exists while its scene is not reported as loaded.
    static void AnEarlyCheckKeepsCoverageOfACrossingWhoseSceneIsNotLoaded() {
        var peer = new World();
        peer.Join();
        var before = peer.Counters;
        peer.Local.Unload();
        peer.Crossing.SceneLoaded = false;
        peer.Local.Prepare("map");
        Assert(peer.Local.LastReentry.Retained == 1 && peer.Local.LastReentry.Released == 0 && peer.Local.LastReentry.Failures.Count == 0 && peer.SetProblem == null, "The early check keeps the crossing and its coverage: " + peer.SetProblem);
        peer.Crossing.SceneLoaded = true;
        var again = peer.Callback(new object());
        Assert(Applied(again) && peer.Problem == null && peer.Counters == before && peer.Local.Reentries == 1, "The world-load callback joins that attempt and builds nothing: " + Errors(again) + " " + before + " -> " + peer.Counters);
    }
    static void EndingTheStateRestoresNativeCoverage() {
        var peer = new World();
        peer.Join();
        var ids = peer.OwnedIds;
        peer.Local.Dispose();
        Assert(peer.Leftover == null && peer.Crossing.Circuits.Count == 2 && String.Join(",", peer.Crossing.Circuits.SelectMany(c => c.Spans).Select(s => s.Id)) == "Pcyi,Pipr,Pws9,Pdlh,P6id,P1db", "Ending the state leaves nothing of the patcher and returns the native circuits: " + peer.Leftover);
        Assert(new[] { 500.0, 300, 100 }.All(d => peer.Coverage.Detects(peer.Crossing, "Sold", d)), "The native route detects again");
        var again = peer.Callback(new object());
        Assert(peer.Scenes == 2 && Applied(again) && peer.Problem == null && peer.OwnedIds == ids, "A new state builds one set under the same identities: " + Errors(again) + " " + peer.Problem);
    }
}
