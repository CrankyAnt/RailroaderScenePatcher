// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

// Controlled track for the detection checks: segments by ID and length. The game's route search finds a route for
// every span unless the fixture lists the span's ends under NoRoutes.
class FakeDetectionTrack : IDetectionTrack {
    public readonly Dictionary<string, double> Segments = new Dictionary<string, double>(StringComparer.Ordinal);
    // The spans, by "lower|upper" key, between whose ends the game's route search finds no route.
    public readonly HashSet<string> NoRoutes = new HashSet<string>(StringComparer.Ordinal);
    public FakeDetectionTrack Segment(string id, double length) { Segments[id] = length; return this; }
    public double? SegmentLength(string segment) => Segments.TryGetValue(segment, out var length) ? length : (double?)null;
    public static string Key(TrackLocation from, TrackLocation to) => from + "|" + to;
    public bool HasRoute(TrackLocation lower, TrackLocation upper) => !NoRoutes.Contains(Key(lower, upper));
}
static class DetectionCheckTests {
    static TrackLocation At(string segment, string end, double distance) => new TrackLocation(segment, end, distance);
    static FakeDetectionTrack Track() => new FakeDetectionTrack().Segment("S1", 100).Segment("S2", 200).Segment("S3", 100);
    static ISet<string> Ids(FakeDetectionTrack track) => new HashSet<string>(track.Segments.Keys, StringComparer.Ordinal);
    static DetectionSpan[] Valid() => new[] {
        new DetectionSpan("PA", At("S2", "a", 50), At("S1", "a", 50)),
        new DetectionSpan("PI", At("S2", "a", 50), At("S2", "a", 70)),
        new DetectionSpan("PB", At("S2", "a", 70), At("S3", "a", 50)) };
    static string Lines(DetectionFindings f) => String.Join(" | ", f.Problems.Concat(f.Information).Concat(f.Notes));
    static DetectionFindings Check(IDetectionTrack track, DetectionSpan[] spans = null, ISet<string> ids = null, string circuit = "PI", string reason = null, int index = 0) =>
        CircuitSpanChecks.Findings(index, circuit, spans ?? Valid(), ids ?? Ids((track as CountingTrack)?.Inner ?? (track as ThrowingTrack)?.Inner ?? (FakeDetectionTrack)track), track, reason);

    public static void Run() {
        EndOutsideItsSegmentIsAProblemWithARepairRoute();
        EndToleranceFollowsTheGame();
        ProblemDistancesReadToThreeDecimals();
        MissingSegmentIsLeftToTheExistingCheck();
        NoRouteIsAProblemWithARepairRoute();
        AdditionNamesEditDetectionAddition();
        NonEditableControllerListsFindingsAsInformation();
        ValidCrossingListsNothingAndInspectionIsRepeatable();
        UnmeasurableSpanIsANote();
        InformationIsPartOfTheObservation();
        OnlyTheControllerItselfIsJudgedWithItsOwnRefusal();
        MissingRoleFollowsTheRepairRoute();
        UnreadableSpanIsANote();
        ExistingAndDetectionFindingsShareOneRecovery();
        RouteCacheSearchesEachSpanOnceUntilCleared();
        BaseMapCrossingsListNothing();
        SegmentLengthsAreReadFreshAfterAMoveNode();
        Console.WriteLine("PASS: crossing detection checks");
    }

    static void EndOutsideItsSegmentIsAProblemWithARepairRoute() {
        var findings = Check(Track().Segment("S1", 40));
        var problem = findings.Problems.Single();
        Assert(findings.Information.Count == 0 && !BindingRules.IsNote(problem) && problem.Contains("PI") && problem.Contains("PA") && problem.Contains("S1") && problem.Contains("50") && problem.Contains("40") && problem.EndsWith(" " + CircuitSpanProblems.Recovery("PI"), StringComparison.Ordinal),
            "Problem identifies circuit, span, segment, lengths, and repair route: " + problem);
    }

    static void ProblemDistancesReadToThreeDecimals() {
        var problem = Check(Track().Segment("S1", 40.5), new[] { new DetectionSpan("PA", At("S1", "a", 10), At("S1", "a", 50.12345678)), Valid()[1], Valid()[2] }).Problems.Single();
        Assert(problem.Contains("50.123 m") && problem.Contains("40.5 m"), "Problem distances format to 3 decimals: " + problem);
    }

    static void EndToleranceFollowsTheGame() {
        var track = Track();
        DetectionFindings With(double lower, double upper) => Check(track, new[] { Valid()[0], new DetectionSpan("PI", At("S2", "a", lower), At("S2", "a", upper)), Valid()[2] });
        Assert(With(-0.00005, 200.00005).Problems.Count == 0 && With(0, 200.001).Problems.Count == 1 && With(-0.001, 200).Problems.Count == 1 && With(Double.NaN, 70).Problems.Count == 1, "Tolerance and NaN bounds enforced");
    }

    static void MissingSegmentIsLeftToTheExistingCheck() {
        var track = Track(); var spans = Valid();
        spans[0] = new DetectionSpan("PA", At("S2", "a", 50), At("Sgone", "a", 500));
        spans[2] = new DetectionSpan("PB", At("S2", "a", 70), At("S3", "a", 150));
        var findings = Check(track, spans);
        var existing = CircuitSpanProblems.Unresolved("PI", "approachA", "PA", "S2", "Sgone", Ids(track));
        Assert(existing != null && findings.Problems.Count == 2 && findings.Problems.Contains(existing) && findings.Problems.Count(p => p.Contains("Sgone")) == 1
            && findings.Problems.Any(p => p.Contains("PB")) && findings.Information.Count == 0 && findings.Notes.Count == 0, "Missing segment reported once alongside other valid-segment faults");
    }

    static void NoRouteIsAProblemWithARepairRoute() {
        var track = Track(); var spans = Valid(); track.NoRoutes.Add(FakeDetectionTrack.Key(spans[2].Lower, spans[2].Upper));
        var findings = Check(track, spans);
        Assert(findings.Problems.Count == 1 && findings.Problems[0].Contains("PB") && findings.Information.Count == 0, "Missing route is a repairable problem that names the span");
        track.Segment("S3", 40); Assert(Check(track, spans).Problems.Count == 2, "Missing route and out-of-range end both reported");
    }

    static void AdditionNamesEditDetectionAddition() {
        var key = DetectionAddition.Key("crankyant/maptest", "siding");
        var p1 = Check(Track().Segment("S1", 40), circuit: key).Problems;
        Assert(p1.Count == 1 && p1[0].EndsWith(" " + CircuitSpanProblems.Recovery(key), StringComparison.Ordinal), "Addition out-of-range names the detection addition route");
        var track = Track(); var spans = Valid(); track.NoRoutes.Add(FakeDetectionTrack.Key(spans[1].Lower, spans[1].Upper));
        var p2 = Check(track, spans, circuit: key).Problems;
        Assert(p2.Count == 1 && p2[0].EndsWith(" " + CircuitSpanProblems.Recovery(key), StringComparison.Ordinal), "Addition missing route names the detection addition route");
    }

    static void NonEditableControllerListsFindingsAsInformation() {
        var track = Track().Segment("S1", 40); var spans = Valid();
        track.NoRoutes.Add(FakeDetectionTrack.Key(spans[1].Lower, spans[1].Upper));
        spans[2] = new DetectionSpan("PB", At("S2", "a", 70), At("Sgone", "a", 5));
        const string reason = "Missing script on the crossing object";
        var findings = Check(track, spans, reason: reason);
        Assert(findings.Problems.Count == 0 && findings.Information.Count == 3
            && findings.Information.All(line => line.Contains(reason) && !BindingRules.IsNote(line)),
            "Non-editable controller emits all faults as information with reason and no repair route");
    }

    static void ValidCrossingListsNothingAndInspectionIsRepeatable() {
        var track = Track(); var findings = Check(track);
        Assert(findings.Problems.Count == 0 && findings.Information.Count == 0 && findings.Notes.Count == 0 && Lines(Check(track)) == Lines(findings), "Valid crossing yields no findings repeatably");
        var faulty = Valid(); track.Segment("S1", 40);
        var first = Check(track, faulty); var second = Check(track, faulty);
        Assert(first.Problems.Count == 1 && Lines(first) == Lines(second) && faulty[0].Upper.Distance == 50 && track.Segments["S1"] == 40, "Faulty inspection repeatable and read-only");
    }

    static void UnmeasurableSpanIsANote() {
        var track = new ThrowingTrack(Track()); track.Inner.Segment("S1", 40);
        var findings = Check(track);
        Assert(findings.Notes.Count == 1 && BindingRules.IsNote(findings.Notes[0]) && findings.Notes[0].Contains("PB") && findings.Notes[0].Contains("route unavailable")
            && findings.Problems.Count == 1 && findings.Problems[0].Contains("PA"), "Failed route search becomes note without halting other spans");
    }

    static void InformationIsPartOfTheObservation() {
        var handle = new object();
        SceneObservation Entry(params string[] information) => new SceneObservation(handle, new TargetIdentity("s", "World/Crossing", CrossingCoverageScene.ComponentType),
            "Grade crossing controller", true, new double[] { 1, 2, 3 }, new double[] { 0, 0, 0, 1 }, Array.Empty<ObservedBinding>(), Array.Empty<string>(), Array.Empty<string>(), "none",
            new SceneObservationDetails { Information = information });
        var before = Entry("Span PA upper end outside segment."); var after = Entry("Span PA has no track route.");
        Assert(before.Information.SequenceEqual(new[] { "Span PA upper end outside segment." }) && before.Problems.Count == 0
            && before.Difference(after).StartsWith("information: ", StringComparison.Ordinal) && before.Matches(Entry(before.Information.ToArray())) && !before.Matches(after)
            && !before.MatchesItself("no track route") && !after.MatchesItself("no track route"), "Information stays distinct, tracks staleness, and doesn't match search");
    }

    static void OnlyTheControllerItselfIsJudgedWithItsOwnRefusal() {
        const string shared = "2 objects share this hierarchy path and component";
        foreach (var (itself, structure, coverage, path, expectedJudge, expectedRefusal) in new (bool, string, string, string, bool, string)[] {
            (false, null, null, null, false, null), (false, CrossingCoverageScene.Structure, null, null, false, null),
            (true, CrossingCoverageScene.Structure, null, null, true, null), (true, null, "Missing script on the crossing object", null, true, "Missing script on the crossing object"),
            (true, null, null, shared, true, shared), (true, null, null, null, true, CircuitSpanChecks.NoCoverageEdit)
        }) Assert(CircuitSpanChecks.Judges(itself, structure, coverage, path, out var refusal) == expectedJudge && refusal == expectedRefusal, "Judges mismatch");
        var spans = Valid(); spans[2] = null;
        var findings = Check(Track(), spans, reason: CircuitSpanChecks.NoCoverageEdit, index: 1);
        Assert(findings.Problems.Count == 0 && findings.Information.Count == 1 && findings.Information[0].Contains(CircuitSpanChecks.NoCoverageEdit), "Neutral refusal moves finding to information");
    }

    static void MissingRoleFollowsTheRepairRoute() {
        var track = Track(); var spans = Valid(); spans[2] = null;
        // approachB is the role's key in the scene patch file.
        bool NamesRole(IReadOnlyList<string> lines) => lines.Count == 1 && lines[0].Contains("approachB");
        Assert(NamesRole(Check(track, spans, index: 1).Problems) && NamesRole(Check(track, spans, circuit: null, index: 1).Problems), "Editable controller reports missing role as problem");
        const string reason = "test refusal reason";
        var findings = Check(track, spans, reason: reason, index: 1);
        Assert(findings.Problems.Count == 0 && NamesRole(findings.Information) && findings.Information[0].Contains(reason), "Refused controller reports missing role as information");
    }

    static void UnreadableSpanIsANote() {
        var spans = Valid(); spans[1] = DetectionSpan.Unreadable("PI", "field _upper unavailable");
        var findings = Check(Track(), spans, reason: "Missing script on the crossing object");
        Assert(findings.Notes.Count == 1 && findings.Notes[0].EndsWith(spans[1].Error, StringComparison.Ordinal) && findings.Problems.Count == 0 && findings.Information.Count == 0, "Unreadable span emits note regardless of repair route");
    }

    static void ExistingAndDetectionFindingsShareOneRecovery() {
        var track = Track().Segment("S1", 40); var spans = Valid(); spans[2] = new DetectionSpan("PB", At("S2", "a", 70), At("Sgone", "a", 5));
        var findings = Check(track, spans);
        Assert(findings.Problems.Count == 2 && findings.Problems.All(p => p.EndsWith(" " + CircuitSpanProblems.Recovery("PI"), StringComparison.Ordinal)), "Missing segment and out-of-range share one circuit recovery");
        Assert(CircuitSpanProblems.Unresolved(DetectionAddition.Key("crankyant/maptest", "siding"), "island", "PI", "Sgone", "S2", Ids(track)).EndsWith(" " + CircuitSpanProblems.Recovery(DetectionAddition.Key("crankyant/maptest", "siding")), StringComparison.Ordinal), "Addition missing segment shares addition recovery");
    }

    static void RouteCacheSearchesEachSpanOnceUntilCleared() {
        var inner = new CountingTrack(Track()); var cache = new DetectionRouteCache(inner); var ids = Ids(inner.Inner);
        var first = Check(cache, ids: ids); var routes = inner.Routes; var second = Check(cache, ids: ids);
        Assert(routes == 3 && inner.Routes == routes && Lines(first) == Lines(second), "Cache avoids repeat route searches");
        inner.Inner.NoRoutes.Add(FakeDetectionTrack.Key(Valid()[2].Lower, Valid()[2].Upper));
        Assert(Check(cache, ids: ids).Problems.Count == 0, "Cached routes hold until cleared");
        cache.Clear(); var fresh = Check(cache, ids: ids);
        Assert(inner.Routes > routes && fresh.Problems.Count == 1 && fresh.Problems[0].Contains("PB"), "Clear refreshes routes");
        var moved = Valid(); moved[2] = new DetectionSpan("PB", At("S2", "a", 70), At("S3", "a", 60)); var before = inner.Routes;
        Check(cache, moved, ids); Assert(inner.Routes > before, "Different span ends bypass cache");
    }

    sealed class CountingTrack : IDetectionTrack {
        public readonly FakeDetectionTrack Inner; public int Routes;
        public CountingTrack(FakeDetectionTrack inner) { Inner = inner; }
        public double? SegmentLength(string segment) => Inner.SegmentLength(segment);
        public bool HasRoute(TrackLocation lower, TrackLocation upper) { Routes++; return Inner.HasRoute(lower, upper); }
    }
    sealed class ThrowingTrack : IDetectionTrack {
        public readonly FakeDetectionTrack Inner; public ThrowingTrack(FakeDetectionTrack inner) { Inner = inner; }
        public double? SegmentLength(string segment) => Inner.SegmentLength(segment);
        public bool HasRoute(TrackLocation lower, TrackLocation upper) => upper.Segment == "S3" ? throw new InvalidOperationException("route unavailable") : Inner.HasRoute(lower, upper);
    }

    static void BaseMapCrossingsListNothing() {
        var bryson = new FakeDetectionTrack().Segment("S9xx", 149.9).Segment("Sz8t", 54.3).Segment("S8rj", 25.4).Segment("Sx88", 212.2)
            .Segment("Snp1", 158.1).Segment("Sccw", 59.255).Segment("S63c", 450.8).Segment("S3ddf", 91.0);
        var setup2 = new FakeDetectionTrack().Segment("S1nb", 200).Segment("St3r", 434.58).Segment("Ssay", 200);
        foreach (var (track, index, key, spans) in new[] {
            (bryson, 0, "Pipr", new[] { new DetectionSpan("Pcyi", At("S8rj", "b", 0.342), At("Sx88", "a", 2.823)), new DetectionSpan("Pipr", At("Sz8t", "a", 0.157), At("Sz8t", "b", 45.127)), new DetectionSpan("Pws9", At("Sz8t", "a", 9.086), At("S9xx", "b", 38.571)) }),
            (bryson, 1, "P6id", new[] { new DetectionSpan("Pdlh", At("S63c", "b", 1.704), At("S3ddf", "a", 8.988)), new DetectionSpan("P6id", At("Sccw", "a", 0.117), At("Sccw", "b", 50.8)), new DetectionSpan("P1db", At("Sccw", "a", 9.715), At("Snp1", "b", 43.592)) }),
            (setup2, 0, "Pp1v", new[] { new DetectionSpan("Pqlb", At("St3r", "b", 99.279), At("S1nb", "a", 50.434)), new DetectionSpan("Pp1v", At("St3r", "b", 38.366), At("St3r", "a", 344.392)), new DetectionSpan("Pcau", At("St3r", "a", 404.916), At("Ssay", "a", 48.513)) })
        }) {
            var f = Check(track, spans, circuit: key, index: index);
            Assert(f.Problems.Count == 0 && f.Information.Count == 0 && f.Notes.Count == 0, "Base-game map circuit " + key + " lists nothing");
        }
    }

    static void SegmentLengthsAreReadFreshAfterAMoveNode() {
        var inner = Track(); var cache = new DetectionRouteCache(inner); var ids = Ids(inner);
        Assert(Check(cache, ids: ids).Problems.Count == 0, "Starts valid");
        inner.Segment("S1", 40); var moved = Check(cache, ids: ids);
        Assert(moved.Problems.Count == 1 && moved.Problems[0].Contains("S1"), "Shortened segment flagged immediately");
        inner.Segment("S1", 100); cache.Clear();
        Assert(Check(cache, ids: ids).Problems.Count == 0, "Restored segment clears fault");
    }
}
