// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class DetectionCheckTests
{
    static readonly string[] OutsideSegmentInformation = { "Span PA upper end outside segment." };

    static TrackLocation At(string segment, string end, double distance) => new TrackLocation(segment, end, distance);

    static FakeDetectionTrack Track() =>
        new FakeDetectionTrack().Segment("S1", 100).Segment("S2", 200).Segment("S3", 100);

    static HashSet<string> Ids(FakeDetectionTrack track) =>
        new HashSet<string>(track.Segments.Keys, StringComparer.Ordinal);

    static DetectionSpan[] Valid() =>
        new[]
        {
            new DetectionSpan("PA", At("S2", "a", 50), At("S1", "a", 50)),
            new DetectionSpan("PI", At("S2", "a", 50), At("S2", "a", 70)),
            new DetectionSpan("PB", At("S2", "a", 70), At("S3", "a", 50)),
        };

    static string Lines(DetectionFindings f) => String.Join(" | ", f.Problems.Concat(f.Information).Concat(f.Notes));

    static DetectionFindings Check(
        IDetectionTrack track,
        DetectionSpan?[]? spans = null,
        ISet<string>? ids = null,
        string? reason = null,
        int index = 0
    ) => CheckCircuit(CircuitKey.Native("PI"), track, spans, ids, reason, index);

    static DetectionFindings CheckCircuit(
        CircuitKey? circuit,
        IDetectionTrack track,
        DetectionSpan?[]? spans = null,
        ISet<string>? ids = null,
        string? reason = null,
        int index = 0
    ) =>
        CircuitSpanChecks.Findings(
            index,
            circuit,
            spans ?? Valid(),
            ids ?? Ids((track as CountingTrack)?.Inner ?? (track as ThrowingTrack)?.Inner ?? (FakeDetectionTrack)track),
            track,
            Refusal.Custom(reason),
            lastDetecting: false
        );

    public static void Run()
    {
        FindingsSortEachFaultIntoProblemsInformationAndNotes();
        MissingSegmentIsLeftToTheExistingCheck();
        ValidCrossingListsNothingAndInspectionIsRepeatable();
        InformationIsPartOfTheObservation();
        OnlyTheControllerItselfIsJudgedWithItsOwnRefusal();
        RouteCacheSearchesEachSpanOnceUntilCleared();
        SegmentLengthsAreReadFreshAfterAMoveNode();
        Console.WriteLine("PASS: crossing detection checks");
    }

    static DetectionSpan?[] With(DetectionSpan?[] spans, int index, DetectionSpan? span)
    {
        spans[index] = span;
        return spans;
    }

    static FakeDetectionTrack NoRoute(FakeDetectionTrack track, DetectionSpan span)
    {
        track.NoRoutes.Add(FakeDetectionTrack.Key(NotNull(span.Lower), NotNull(span.Upper)));
        return track;
    }

    static void FindingsSortEachFaultIntoProblemsInformationAndNotes()
    {
        const string reason = "Missing script on the crossing object";
        DetectionSpan?[] Island(double lower, double upper) =>
            With(Valid(), 1, new DetectionSpan("PI", At("S2", "a", lower), At("S2", "a", upper)));
        var bryson = new FakeDetectionTrack()
            .Segment("S9xx", 149.9)
            .Segment("Sz8t", 54.3)
            .Segment("S8rj", 25.4)
            .Segment("Sx88", 212.2)
            .Segment("Snp1", 158.1)
            .Segment("Sccw", 59.255)
            .Segment("S63c", 450.8)
            .Segment("S3ddf", 91.0);
        var setup2 = new FakeDetectionTrack().Segment("S1nb", 200).Segment("St3r", 434.58).Segment("Ssay", 200);
        var rows = new (
            string Case,
            Func<IDetectionTrack> Track,
            DetectionSpan?[] Spans,
            CircuitKey? Circuit,
            string? Reason,
            int Index,
            int Problems,
            int Information,
            int Notes,
            string[] Names
        )[]
        {
            (
                "end outside its segment",
                () => Track().Segment("S1", 40),
                Valid(),
                CircuitKey.Native("PI"),
                null,
                0,
                1,
                0,
                0,
                new[] { "PI", "PA", "S1", "50", "40" }
            ),
            (
                "ends within the game's tolerance",
                () => Track(),
                Island(-0.00005, 200.00005),
                CircuitKey.Native("PI"),
                null,
                0,
                0,
                0,
                0,
                Array.Empty<string>()
            ),
            (
                "upper end past the tolerance",
                () => Track(),
                Island(0, 200.001),
                CircuitKey.Native("PI"),
                null,
                0,
                1,
                0,
                0,
                new[] { "PI" }
            ),
            (
                "lower end past the tolerance",
                () => Track(),
                Island(-0.001, 200),
                CircuitKey.Native("PI"),
                null,
                0,
                1,
                0,
                0,
                new[] { "PI" }
            ),
            (
                "end not a number",
                () => Track(),
                Island(Double.NaN, 70),
                CircuitKey.Native("PI"),
                null,
                0,
                1,
                0,
                0,
                new[] { "PI" }
            ),
            (
                "no route",
                () => NoRoute(Track(), Valid()[2]),
                Valid(),
                CircuitKey.Native("PI"),
                null,
                0,
                1,
                0,
                0,
                new[] { "PB" }
            ),
            (
                "no route and an end outside its segment",
                () => NoRoute(Track(), Valid()[2]).Segment("S3", 40),
                Valid(),
                CircuitKey.Native("PI"),
                null,
                0,
                2,
                0,
                0,
                new[] { "PB" }
            ),
            (
                "no route of an addition",
                () => NoRoute(Track(), Valid()[1]),
                Valid(),
                CircuitKey.Addition("crankyant/maptest", "siding"),
                null,
                0,
                1,
                0,
                0,
                new[] { "PI" }
            ),
            (
                "non-editable controller",
                () => NoRoute(Track().Segment("S1", 40), Valid()[1]),
                With(Valid(), 2, new DetectionSpan("PB", At("S2", "a", 70), At("Sgone", "a", 5))),
                CircuitKey.Native("PI"),
                reason,
                0,
                0,
                3,
                0,
                Array.Empty<string>()
            ),
            (
                "failed route search",
                () => new ThrowingTrack(Track().Segment("S1", 40)),
                Valid(),
                CircuitKey.Native("PI"),
                null,
                0,
                1,
                0,
                1,
                new[] { "PA", "PB", "route unavailable" }
            ),
            (
                "missing role",
                () => Track(),
                With(Valid(), 2, null),
                CircuitKey.Native("PI"),
                null,
                1,
                1,
                0,
                0,
                new[] { "PI" }
            ),
            (
                "missing role without a circuit key",
                () => Track(),
                With(Valid(), 2, null),
                null,
                null,
                1,
                1,
                0,
                0,
                Array.Empty<string>()
            ),
            (
                "missing role of a refused controller",
                () => Track(),
                With(Valid(), 2, null),
                CircuitKey.Native("PI"),
                "test refusal reason",
                1,
                0,
                1,
                0,
                new[] { "PI", "test refusal reason" }
            ),
            (
                "unreadable span",
                () => Track(),
                With(Valid(), 1, DetectionSpan.Unreadable("PI", "field _upper unavailable")),
                CircuitKey.Native("PI"),
                reason,
                0,
                0,
                0,
                1,
                new[] { "PI", "field _upper unavailable" }
            ),
            (
                "unreadable span without a circuit key",
                () => Track(),
                With(Valid(), 0, DetectionSpan.Unreadable("PA", "field _upper unavailable")),
                null,
                reason,
                1,
                0,
                0,
                1,
                new[] { "PA", "field _upper unavailable" }
            ),
            (
                "base-game map circuit Pipr",
                () => bryson,
                new[]
                {
                    new DetectionSpan("Pcyi", At("S8rj", "b", 0.342), At("Sx88", "a", 2.823)),
                    new DetectionSpan("Pipr", At("Sz8t", "a", 0.157), At("Sz8t", "b", 45.127)),
                    new DetectionSpan("Pws9", At("Sz8t", "a", 9.086), At("S9xx", "b", 38.571)),
                },
                CircuitKey.Native("Pipr"),
                null,
                0,
                0,
                0,
                0,
                Array.Empty<string>()
            ),
            (
                "base-game map circuit P6id",
                () => bryson,
                new[]
                {
                    new DetectionSpan("Pdlh", At("S63c", "b", 1.704), At("S3ddf", "a", 8.988)),
                    new DetectionSpan("P6id", At("Sccw", "a", 0.117), At("Sccw", "b", 50.8)),
                    new DetectionSpan("P1db", At("Sccw", "a", 9.715), At("Snp1", "b", 43.592)),
                },
                CircuitKey.Native("P6id"),
                null,
                1,
                0,
                0,
                0,
                Array.Empty<string>()
            ),
            (
                "base-game map circuit Pp1v",
                () => setup2,
                new[]
                {
                    new DetectionSpan("Pqlb", At("St3r", "b", 99.279), At("S1nb", "a", 50.434)),
                    new DetectionSpan("Pp1v", At("St3r", "b", 38.366), At("St3r", "a", 344.392)),
                    new DetectionSpan("Pcau", At("St3r", "a", 404.916), At("Ssay", "a", 48.513)),
                },
                CircuitKey.Native("Pp1v"),
                null,
                0,
                0,
                0,
                0,
                Array.Empty<string>()
            ),
        };
        foreach (var row in rows)
        {
            var findings = CheckCircuit(row.Circuit, row.Track(), row.Spans, reason: row.Reason, index: row.Index);
            var lines = Lines(findings);
            Assert(
                findings.Problems.Count == row.Problems
                    && findings.Information.Count == row.Information
                    && findings.Notes.Count == row.Notes
                    && row.Names.All(lines.Contains),
                row.Case
                    + ": "
                    + findings.Problems.Count
                    + " problems, "
                    + findings.Information.Count
                    + " information, "
                    + findings.Notes.Count
                    + " notes: "
                    + lines
            );
        }
    }

    static void MissingSegmentIsLeftToTheExistingCheck()
    {
        var track = Track();
        var spans = Valid();
        spans[0] = new DetectionSpan("PA", At("S2", "a", 50), At("Sgone", "a", 500));
        spans[2] = new DetectionSpan("PB", At("S2", "a", 70), At("S3", "a", 150));
        var findings = Check(track, spans);
        Assert(
            findings.Problems.Count == 2
                && findings.Problems.Count(p => p.Contains("Sgone")) == 1
                && findings.Problems.Any(p => p.Contains("PB"))
                && findings.Information.Count == 0
                && findings.Notes.Count == 0,
            "Missing segment reported once alongside other valid-segment faults"
        );
    }

    static void ValidCrossingListsNothingAndInspectionIsRepeatable()
    {
        var track = Track();
        var findings = Check(track);
        Assert(
            findings.Problems.Count == 0
                && findings.Information.Count == 0
                && findings.Notes.Count == 0
                && Lines(Check(track)) == Lines(findings),
            "Valid crossing yields no findings repeatably"
        );
        var faulty = Valid();
        track.Segment("S1", 40);
        var first = Check(track, faulty);
        var second = Check(track, faulty);
        Assert(
            first.Problems.Count == 1
                && Lines(first) == Lines(second)
                && faulty[0].Upper?.Distance == 50
                && track.Segments["S1"] == 40,
            "Faulty inspection repeatable and read-only"
        );
    }

    static void InformationIsPartOfTheObservation()
    {
        var handle = new object();
        SceneObservation Entry(params string[] information) =>
            new SceneObservation(
                handle,
                new TargetIdentity("s", "World/Crossing", CrossingCoverageScene.ComponentType),
                "Grade crossing controller",
                true,
                new double[] { 1, 2, 3 },
                new double[] { 0, 0, 0, 1 },
                Array.Empty<ObservedBinding>(),
                Array.Empty<string>(),
                Array.Empty<string>(),
                "none",
                new SceneObservationDetails { Information = information }
            );
        var before = Entry("Span PA upper end outside segment.");
        var after = Entry("Span PA has no track route.");
        Assert(
            before.Information.SequenceEqual(OutsideSegmentInformation)
                && before.Problems.Count == 0
                && before.Difference(after) != null
                && before.Matches(Entry(before.Information.ToArray()))
                && !before.Matches(after),
            "Information stays distinct and tracks staleness"
        );
    }

    static void OnlyTheControllerItselfIsJudgedWithItsOwnRefusal()
    {
        const string shared = "2 objects share this hierarchy path and component";
        foreach (
            var (itself, structure, coverage, path, expectedJudge, expectedRefusal) in new (
                bool,
                string?,
                string?,
                string?,
                bool,
                string?
            )[]
            {
                (false, null, null, null, false, null),
                (false, CrossingCoverageScene.Structure, null, null, false, null),
                (true, CrossingCoverageScene.Structure, null, null, true, null),
                (
                    true,
                    null,
                    "Missing script on the crossing object",
                    null,
                    true,
                    "Missing script on the crossing object"
                ),
                (true, null, null, shared, true, shared),
                (true, null, null, null, true, CircuitSpanChecks.NoCoverageEdit),
            }
        )
            Assert(
                CircuitSpanChecks.Judges(
                    itself,
                    structure,
                    Refusal.Custom(coverage),
                    Refusal.Custom(path),
                    out var refusal
                ) == expectedJudge
                    && refusal?.Detail == expectedRefusal,
                "Judges mismatch"
            );
        DetectionSpan?[] spans = Valid();
        spans[2] = null;
        var findings = Check(Track(), spans, reason: CircuitSpanChecks.NoCoverageEdit, index: 1);
        Assert(
            findings.Problems.Count == 0
                && findings.Information.Count == 1
                && findings.Information[0].Contains(CircuitSpanChecks.NoCoverageEdit),
            "Neutral refusal moves finding to information"
        );
    }

    static void RouteCacheSearchesEachSpanOnceUntilCleared()
    {
        var inner = new CountingTrack(Track());
        var cache = new DetectionRouteCache(inner);
        var ids = Ids(inner.Inner);
        var first = Check(cache, ids: ids);
        var routes = inner.Routes;
        var second = Check(cache, ids: ids);
        Assert(
            routes == 3 && inner.Routes == routes && Lines(first) == Lines(second),
            "Cache avoids repeat route searches"
        );
        inner.Inner.NoRoutes.Add(FakeDetectionTrack.Key(NotNull(Valid()[2].Lower), NotNull(Valid()[2].Upper)));
        Assert(Check(cache, ids: ids).Problems.Count == 0, "Cached routes hold until cleared");
        cache.Clear();
        var fresh = Check(cache, ids: ids);
        Assert(
            inner.Routes > routes && fresh.Problems.Count == 1 && fresh.Problems[0].Contains("PB"),
            "Clear refreshes routes"
        );
        var moved = Valid();
        moved[2] = new DetectionSpan("PB", At("S2", "a", 70), At("S3", "a", 60));
        var before = inner.Routes;
        Check(cache, moved, ids);
        Assert(inner.Routes > before, "Different span ends bypass cache");
    }

    sealed class CountingTrack : IDetectionTrack
    {
        public readonly FakeDetectionTrack Inner;
        public int Routes;

        public CountingTrack(FakeDetectionTrack inner)
        {
            Inner = inner;
        }

        public double? SegmentLength(string segment) => Inner.SegmentLength(segment);

        public bool HasRoute(TrackLocation lower, TrackLocation upper)
        {
            Routes++;
            return Inner.HasRoute(lower, upper);
        }
    }

    sealed class ThrowingTrack : IDetectionTrack
    {
        public readonly FakeDetectionTrack Inner;

        public ThrowingTrack(FakeDetectionTrack inner)
        {
            Inner = inner;
        }

        public double? SegmentLength(string segment) => Inner.SegmentLength(segment);

        public bool HasRoute(TrackLocation lower, TrackLocation upper) =>
            upper.Segment == "S3"
                ? throw new InvalidOperationException("route unavailable")
                : Inner.HasRoute(lower, upper);
    }

    static void SegmentLengthsAreReadFreshAfterAMoveNode()
    {
        var inner = Track();
        var cache = new DetectionRouteCache(inner);
        var ids = Ids(inner);
        Assert(Check(cache, ids: ids).Problems.Count == 0, "Starts valid");
        inner.Segment("S1", 40);
        var moved = Check(cache, ids: ids);
        Assert(moved.Problems.Count == 1 && moved.Problems[0].Contains("S1"), "Shortened segment flagged immediately");
        inner.Segment("S1", 100);
        cache.Clear();
        Assert(Check(cache, ids: ids).Problems.Count == 0, "Restored segment clears fault");
    }
}
