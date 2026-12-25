// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using static CoverageKit;

static class CoverageTests
{
    static readonly string[] RouteAndRetainedSegments = { "Sold", "Smiddle", "Sspur", "Sother" };
    static readonly string[] RetainedSegments = { "Sother" };
    static readonly string[] GraphSegments = { "S1", "S2" };
    static readonly string[] MapIds = { "map" };

    public static void Run()
    {
        MarkingsIncludeTheWholeRouteOfEvaluatedSpans();
        ScenePatchFileDistinguishesOmittedSelectedAndDetached();
        ExplicitAlternativeTransfersDetectionAndRetainsCoverage();
        DetachStopsDetectionAndKeepsOthers();
        AFileKeepsACircuitThatDetects();
        OnlyACircuitOnConnectedTrackCountsAsDetecting();
        RepetitionAndReplacementKeepOneOwnedSet();
        UnresolvedAndObsoleteReferencesChangeNothing();
        MapMismatchRejectsWholeScenePatchFile();
        PrerequisitesResolveRegardlessOfOrder();
        UnsupportedSettingsAreRefusedBeforeMutation();
        PreflightRefusalLeavesCoverageUnchanged();
        FailureAfterMutationRestoresCoverage();
        IncompleteCleanupGuardsRetry();
        EditingPreviewSelectUndoRedoAndRemoval();
        EditingRefusalAndFailureRestore();
        RefusedFileCoverageKeepsHistoryComplete();
        SaveAndReloadReproduceCoverageOnce();
        DependedCoverageKeepsItsLastEntry();
        UnresolvedDetectionSpanIsAControllerProblem();
        CircuitsKeepTheMapIslandsTheyAreNamedAfter();
        CircuitKeysWrittenAsAdditionKeysAreRefused();
        CircuitsThatLostTheirTrackAreRepairedOneByOne();
        TheLastCircuitThatDetectsTrainsStaysWhileOthersLostTheirTrack();
        AFailedRepairRestoresTheCircuitsThatLostTheirTrack();
        LostTrackNeverPassesAsNewTrack();
        SpansThatSomethingElseChangedStillRefuseEdits();
        Console.WriteLine(
            "PASS: crossing coverage omission, explicit selection, detachment, retention, refusal, restoration and scene patch editing"
        );
    }

    static void MarkingsIncludeTheWholeRouteOfEvaluatedSpans()
    {
        var f = new Fixture();
        f.OldSpans[0].Range = new SpanRange(new TrackLocation("Sold", "a", 10), new TrackLocation("Sspur", "a", 30));
        f.OldSpans[0].Route = new[] { "Sold", "Smiddle", "Sspur" };
        Assert(
            f.Scene.CoveredSegments(f.Crossing).SequenceEqual(RouteAndRetainedSegments),
            "Markings include route once per segment"
        );
        Assert(
            ApplyOne(f, Cover("detach", Detached("Pipr")), "detach").Applied
                && f.World.IdRegistered("Pcyi")
                && f.Scene.CoveredSegments(f.Crossing).SequenceEqual(RetainedSegments),
            "Detached span stays registered and unmarked"
        );
    }

    const string AdditionText = "addition:0:x",
        LongPrefixText = "addition:2147483647:x",
        ShortPrefixText = "addition:50:x";

    static Fixture WithIsland(string? islandId)
    {
        var f = new Fixture();
        if (islandId == null)
            return f;
        var island = f.OldSpans[1];
        f.World.Graph.Remove(island.Id);
        island.Id = islandId;
        f.World.Graph[islandId] = island;
        return f;
    }

    static string CircuitsOf(FakeCrossing crossing) =>
        String.Join(
            "; ",
            crossing.Circuits.Select(c =>
                (c.Addition?.ToString() ?? "map")
                + " "
                + String.Join(",", c.Spans.Select(s => s.Owned ? "owned" : s.Id))
            )
        );

    static void CircuitKeysWrittenAsAdditionKeysAreRefused()
    {
        const string mapIsland = "map Pcyi," + AdditionText + ",Pws9; map Pdlh,P6id,P1db",
            plain = "map Pcyi,Pipr,Pws9; map Pdlh,P6id,P1db";
        const string added = "; " + AdditionText + " owned,owned,owned";
        var rows = new (string Case, string? Island, string Item, string Id, bool Applies, string Circuits)[]
        {
            (
                "a circuits key in the addition key format beside a map island of that ID",
                AdditionText,
                Cover("c", Detached(AdditionText)),
                "c",
                false,
                mapIsland
            ),
            (
                "a circuits key in the addition key format without such an island",
                null,
                Cover("c", Detached(AdditionText)),
                "c",
                false,
                plain
            ),
            (
                "an addition whose key reads as that text beside a map island of that ID",
                AdditionText,
                Add("c", Addition("x")),
                "c",
                true,
                mapIsland + added
            ),
            (
                "the addition and the circuits key in one modification",
                AdditionText,
                Add("c", Addition("x"), circuits: Detached(AdditionText)),
                "c",
                false,
                mapIsland
            ),
            (
                "a circuits key in the addition key format with the largest owner length beside a map island of that ID",
                LongPrefixText,
                Cover("c", Detached(LongPrefixText)),
                "c",
                false,
                "map Pcyi," + LongPrefixText + ",Pws9; map Pdlh,P6id,P1db"
            ),
            (
                "a circuits key whose owner length runs past its text beside a map island of that ID",
                ShortPrefixText,
                Cover("c", Detached(ShortPrefixText)),
                "c",
                true,
                "map Pdlh,P6id,P1db"
            ),
        };
        var other = Add("other", Addition("spur", "Sspur"), OtherPath);
        foreach (var row in rows)
        {
            var f = WithIsland(row.Island);
            var outcome = ApplyOne(f, row.Item, row.Id);
            Assert(
                outcome.Applied == row.Applies
                    && (
                        row.Applies
                        || (outcome.Failure == FailureKind.Refused && outcome.Cause == FailureCause.InvalidDefinition)
                    )
                    && CircuitsOf(f.Crossing) == row.Circuits,
                "Apply, " + row.Case + ": " + outcome.Error + " | " + CircuitsOf(f.Crossing)
            );
            var (g, session, _, store) = Session(null, WithIsland(row.Island));
            store.Patch = Doc(row.Item + "," + other);
            session.CheckFileVersion();
            Assert(session.OpenImport().Applied, "Import opens, " + row.Case);
            var imported = session.ApplyImport();
            Assert(
                imported.Applied && CircuitsOf(g.Crossing) == row.Circuits && g.Other.Circuits.Count == 2,
                "Import, " + row.Case + ": " + imported.Error + " | " + CircuitsOf(g.Crossing)
            );
        }
    }

    static void UnresolvedDetectionSpanIsAControllerProblem()
    {
        var f = new Fixture();
        var result = Apply(f, Cover("reroute", Tracks("Pipr"), additions: Addition("siding")));
        Assert(result.Error == null && result.Outcomes["reroute"].Applied, "Fixture applies");
        var selectedIsland = f.Rerouted.Spans[1].Id;
        var added = f.Crossing.Circuits[2];
        Assert(
            selectedIsland.StartsWith("CrankyAnt.ScenePatcher.", StringComparison.Ordinal) && added.Addition != null,
            "Fixture holds owned spans"
        );
        var pipr = CircuitKey.Native("Pipr");
        Assert(
            CircuitKey.Of("Pipr", null) == pipr
                && CircuitKey.Of(selectedIsland, null) == pipr
                && CircuitKey.Of(selectedIsland + ".2", null) == pipr
                && CircuitKey.Of(added.Spans[1].Id, added.Addition) == added.Addition,
            "CircuitKey maps native, owned, and added circuits"
        );
        var segments = new HashSet<string>(GraphSegments, StringComparer.Ordinal);
        Assert(SpanFaults(pipr, "island", "Pipr", "S1", "S2", segments).Length == 0, "Resolving span gives no problem");
        var missing = SpanFaults(
            NotNull(CircuitKey.Of(selectedIsland, null)),
            "approachA",
            f.Rerouted.Spans[0].Id,
            "S1",
            "Sgone",
            segments
        );
        Assert(
            missing.SequenceEqual(new[] { Gone(CircuitRole.ApproachA, f.Rerouted.Spans[0].Id) }),
            "Missing segment is a fault of the rerouted span"
        );
        var empty = SpanFaults(pipr, "approachB", "P1db", "", "S2", segments);
        Assert(empty.SequenceEqual(new[] { Gone(CircuitRole.ApproachB, "P1db") }), "Empty end segment is a problem");
        var addition = SpanFaults(
            NotNull(CircuitKey.Of(added.Spans[1].Id, added.Addition)),
            "island",
            added.Spans[1].Id,
            "Sgone",
            "S2",
            segments
        );
        Assert(
            addition.SequenceEqual(new[] { Gone(CircuitRole.Island, added.Spans[1].Id) }),
            "Missing segment is a fault of the added span"
        );
        Assert(
            SpanFaults(pipr, "island", "Pipr", "S1", "S2", null).Length == 0
                && SpanFaults(pipr, "island", "Pipr", "", "S2", null).Length == 1,
            "Missing graph checks only empty ends"
        );
    }

    static (CircuitRole Role, DetectionFaultKind Kind, string? Span) Gone(CircuitRole role, string span) =>
        (role, DetectionFaultKind.MissingSegment, span);

    static (CircuitRole Role, DetectionFaultKind Kind, string? Span)[] SpanFaults(
        CircuitKey circuit,
        string role,
        string span,
        string lower,
        string upper,
        ISet<string>? segments
    )
    {
        var spans = CircuitCoverage
            .Roles.Select(r =>
                r == role
                    ? new DetectionSpan(span, new TrackLocation(lower, "a", 0), new TrackLocation(upper, "a", 0))
                    : new DetectionSpan("resolving", new TrackLocation("S1", "a", 0), new TrackLocation("S2", "a", 0))
            )
            .ToArray();
        var findings = CircuitSpanChecks.Findings(0, circuit, spans, segments, null, null, lastDetecting: false);
        Assert(findings.Problems.Count == findings.Faults.Count, "Every fault is a problem");
        return findings.Faults.Select(x => (x.Role, x.Kind, x.SpanId)).ToArray();
    }

    static void CircuitsKeepTheMapIslandsTheyAreNamedAfter()
    {
        foreach (var (name, entry) in new[] { ("rerouted", Tracks("Pipr")), ("detached", Detached("Pipr")) })
        {
            var f = new Fixture();
            var expected = new (CircuitKey, object?)[]
            {
                (CircuitKey.Native("Pipr"), f.OldSpans[1]),
                (CircuitKey.Native("P6id"), f.Retained.Spans[1]),
            };
            Assert(ApplyOne(f, Cover("c", entry), "c").Applied, name + ": coverage applies");
            Assert(
                f.Scene.MapIslands(f.Crossing)?.SequenceEqual(expected) == true
                    && !(
                        f.Crossing.Circuits.Contains(f.Rerouted) && ReferenceEquals(f.Rerouted.Spans[1], f.OldSpans[1])
                    ),
                name + ": every circuit keeps its map island"
            );
        }
    }

    static void ScenePatchFileDistinguishesOmittedSelectedAndDetached()
    {
        var f = new Fixture();
        Assert(
            ApplyOne(f, Cover("reroute", Tracks("Pipr") + "," + Detached("P6id")), "reroute").Applied,
            "Selected and detached apply"
        );
        var observed = NotNull(f.Scene.Read(f.Crossing).Coverage);
        Assert(
            observed[CircuitKey.Native("Pipr")]?.Kind == CircuitKind.Tracks
                && observed[CircuitKey.Native("P6id")]?.Kind == CircuitKind.Detached,
            "File distinguishes selected and detached"
        );
        f = new Fixture();
        Assert(
            ApplyOne(f, Cover("reroute", Tracks("Pipr")), "reroute").Applied
                && NotNull(f.Scene.Read(f.Crossing).Coverage)[CircuitKey.Native("P6id")]?.Kind == CircuitKind.Native
                && Fixture.Spans(f.Retained) == "Pdlh,P6id,P1db"
                && NotNull(f.Scene.Read(f.Other).Coverage)[CircuitKey.Native("Qi")]?.Kind == CircuitKind.Native,
            "Omitted circuits and crossings keep native coverage"
        );
        foreach (
            var invalid in new[]
            {
                "",
                Detached("Pipr").Replace("true", "false"),
                Detached("Pipr").Replace("}", ",\"island\":" + Range("Snew", 1, 2) + "}"),
                Tracks("Pipr").Replace(",\"approachB\":" + Range("Snew", 292, 50), ""),
                "\"Pipr\":null",
                "\"Pipr\":{}",
            }
        )
        {
            f = new Fixture();
            var refused = ApplyOne(f, Cover("bad", invalid), "bad");
            Assert(
                !refused.Applied && refused.Failure == FailureKind.Refused && f.World.Mutations == 0 && f.Native,
                "Invalid coverage refused: " + invalid
            );
        }
        f = new Fixture();
        var future = ApplyOne(
            f,
            Cover("future", Tracks("Pipr").Replace("\"Pipr\":{", "\"Pipr\":{\"bell\":true,")),
            "future"
        );
        Assert(!future.Applied && future.MapEditorOnly && f.Native, "Unknown circuit content preserved as unsupported");
    }

    static void ExplicitAlternativeTransfersDetectionAndRetainsCoverage()
    {
        var f = new Fixture();
        Assert(f.OldRouteDetects && f.RetainedDetectsBothWays && !f.NewRouteDetectsBothWays, "Initial detection state");
        Assert(ApplyOne(f, Cover("reroute", Tracks("Pipr")), "reroute").Applied, "Reroute applies");
        Assert(
            f.NewRouteDetectsBothWays
                && !f.OldRouteDetects
                && f.OldRouteStillOccupied
                && f.OldSpans.All(s => f.World.Registered(s) && f.World.Covers(s)),
            "Selected tracks trigger; old spans remain registered"
        );
        Assert(
            f.RetainedDetectsBothWays
                && Fixture.Spans(f.Retained) == "Pdlh,P6id,P1db"
                && ReferenceEquals(f.Crossing.Circuits[0], f.Rerouted)
                && f.Crossing.Circuits.Count == 2,
            "Retained circuit and order preserved"
        );
        Assert(
            f.OwnedRegistered == 3
                && f.Rerouted.Spans.All(s =>
                    s.Owned && s.Id.StartsWith("CrankyAnt.ScenePatcher.Pipr.", StringComparison.Ordinal)
                )
                && f.Crossing.Position.SequenceEqual(new double[] { 5, 0, 7 })
                && NotNull(f.Scene.Read(f.Crossing).Coverage)[CircuitKey.Native("Pipr")].TrackRanges()[2].To.Distance
                    == 50,
            "Owned spans created without moving crossing"
        );
    }

    static void DetachStopsDetectionAndKeepsOthers()
    {
        var f = new Fixture();
        Assert(
            ApplyOne(f, Cover("detach", Detached("Pipr")), "detach").Applied
                && f.Crossing.Circuits.Count == 1
                && ReferenceEquals(f.Crossing.Circuits[0], f.Retained)
                && !f.OldRouteDetects
                && f.OldRouteStillOccupied
                && f.RetainedDetectsBothWays
                && Fixture.Spans(f.Rerouted) == "Pcyi,Pipr,Pws9"
                && f.OwnedRegistered == 0,
            "Detach stops detection while retaining others"
        );
        f = new Fixture();
        var all = ApplyOne(f, Cover("all", Detached("Pipr") + "," + Detached("P6id")), "all");
        Assert(
            !all.Applied && all.Failure == FailureKind.Refused && f.World.Mutations == 0 && f.Native,
            "Detaching every circuit refused"
        );
        f = new Fixture();
        var split = Apply(
            f,
            Cover("first", Detached("P6id")) + "," + Cover("second", Detached("Pipr"), deps: "[\"first\"]")
        );
        Assert(
            split.Outcomes["first"].Applied
                && !split.Outcomes["second"].Applied
                && split.Outcomes["second"].Failure == FailureKind.Refused
                && f.Crossing.Circuits.Count == 1
                && ReferenceEquals(f.Crossing.Circuits[0], f.Rerouted)
                && f.OldRouteDetects,
            "Detaching remaining circuit in dependent edit refused"
        );
        f = new Fixture();
        Assert(
            ApplyOne(f, Cover("mixed", Tracks("Pipr") + "," + Detached("P6id")), "mixed").Applied
                && f.Crossing.Circuits.Count == 1
                && f.NewRouteDetectsBothWays,
            "Selected plus detach applies together"
        );
    }

    static void AFileKeepsACircuitThatDetects()
    {
        foreach (
            var (name, circuits, lost, refused) in new (string, string, string[], bool)[]
            {
                ("the other circuit lost its track", Detached("P6id"), new[] { "Sold" }, true),
                ("the other circuit has its track", Detached("P6id"), Array.Empty<string>(), false),
                ("the lost circuit is detached", Detached("Pipr"), new[] { "Sold" }, false),
                ("the lost circuit gets new tracks", Tracks("Pipr") + "," + Detached("P6id"), new[] { "Sold" }, false),
                ("no circuit has its track", Detached("P6id"), new[] { "Sold", "Sother" }, false),
            }
        )
        {
            var f = new Fixture();
            foreach (var segment in lost)
                f.World.Segments.Remove(segment);
            var outcome = ApplyOne(f, Cover("detach", circuits), "detach");
            Assert(
                refused
                    ? !outcome.Applied
                        && outcome.Failure == FailureKind.Refused
                        && f.World.Mutations == 0
                        && f.Native
                        && f.RetainedDetectsBothWays
                    : outcome.Applied,
                "Detach from a file when " + name + ": " + outcome.Error
            );
        }
    }

    static void OnlyACircuitOnConnectedTrackCountsAsDetecting()
    {
        string Route(string circuit) =>
            "\""
            + circuit
            + "\":{\"approachA\":{\"from\":"
            + Loc("Snew", 308)
            + ",\"to\":"
            + Loc("Sspur", 550)
            + "},\"island\":{\"from\":"
            + Loc("Sspur", 292)
            + ",\"to\":"
            + Loc("Snew", 308)
            + "},\"approachB\":{\"from\":"
            + Loc("Sspur", 292)
            + ",\"to\":"
            + Loc("Snew", 50)
            + "}}";
        foreach (var connected in new[] { true, false })
        foreach (
            var (kept, before, after, segment, load, import) in new (string, string, string, string, string, string)[]
            {
                (
                    "reselected circuit",
                    Cover("cover", Route("Pipr")),
                    Cover("cover", Route("Pipr") + "," + Detached("P6id")),
                    "Sspur",
                    "applied without detection",
                    "refused"
                ),
                (
                    "added circuit",
                    Cover("cover", Detached("Pipr"), additions: Route("spur")),
                    Cover("cover", Detached("Pipr") + "," + Detached("P6id"), additions: Route("spur")),
                    "Sspur",
                    "applied without detection",
                    "refused"
                ),
                ("map circuit", "", Cover("cover", Detached("P6id")), "Sold", "refused", "refused"),
            }
        )
        foreach (
            var (route, lost) in new[] { ("repeated application", load), ("file version", load), ("import", import) }
        )
        {
            var f = new Fixture();
            f.World.Segments["Sspur"] = new List<double> { 600 };
            var store = new Store { Patch = Doc(before) };
            var engine = new PatchEngine(f.Scene);
            var loaded = engine.Apply(store.Patch);
            var session = new PatchEditingSession(engine, new NativeMapEditor(), store);
            if (!connected)
                f.World.Disconnected.Add(segment);
            store.Patch = Doc(after);
            session.CheckFileVersion();
            var applied =
                route == "repeated application" ? engine.Apply(store.Patch).Outcomes["cover"].Applied
                : route == "import" ? session.OpenImport().Applied && session.ApplyImport().Applied
                : session.UseFileVersion(session.ObservedVersion).Applied
                    && NotNull(session.LastVersionApplication).Outcomes["cover"].Applied;
            var detects = f.Crossing.Circuits.Any(c => c.Spans.All(f.World.Covers));
            var result =
                !applied ? "refused"
                : detects ? "applied"
                : "applied without detection";
            Assert(
                loaded.Outcomes.Values.All(o => o.Applied)
                    && result == (connected ? "applied" : lost)
                    && (applied || detects),
                kept + ", connected: " + connected + ", " + route + ": " + result
            );
        }
    }

    static void RepetitionAndReplacementKeepOneOwnedSet()
    {
        var f = new Fixture();
        Apply(f, Cover("reroute", Tracks("Pipr")));
        var spans = f.Rerouted.Spans.ToArray();
        Assert(
            ApplyOne(f, Cover("reroute", Tracks("Pipr")), "reroute").Applied
                && f.Rerouted.Spans.SequenceEqual(spans)
                && f.OwnedRegistered == 3
                && f.World.Created == 3,
            "Repeat reuses owned spans"
        );
        var moved = ApplyOne(
            f,
            Cover(
                "reroute",
                "\"Pipr\":{\"approachA\":"
                    + Range("Sother", 350, 395)
                    + ",\"island\":"
                    + Range("Sother", 340, 350)
                    + ",\"approachB\":"
                    + Range("Sother", 340, 220)
                    + "}"
            ),
            "reroute"
        );
        Assert(
            moved.Applied
                && f.OwnedRegistered == 3
                && spans.All(s => s.Destroyed && !f.World.Registered(s))
                && new[] { 380.0, 345, 250 }.All(d => f.World.Detects(f.Crossing, "Sother", d))
                && !f.NewRouteDetectsBothWays,
            "Replacement swaps owned spans cleanly"
        );
    }

    static void UnresolvedAndObsoleteReferencesChangeNothing()
    {
        foreach (
            var (circuits, lost) in new[]
            {
                (Tracks("Pipr", "Smissing"), true),
                (Tracks("Pipr", "Stwin"), true),
                (Tracks("Pipr").Replace("550", "650"), true),
                (Tracks("Pzzz"), false),
                (Tracks("Pipr").Replace(Range("Snew", 292, 308), Range("Snew", 300, 300)), false),
            }
        )
        {
            var f = new Fixture();
            var result = Apply(
                f,
                Cover("bad", circuits)
                    + ","
                    + Cover(
                        "other",
                        Detached("Qi")
                            .Replace(
                                "\"detach\":true",
                                "\"approachA\":"
                                    + Range("Sother", 1, 5)
                                    + ",\"island\":"
                                    + Range("Sother", 5, 6)
                                    + ",\"approachB\":"
                                    + Range("Sother", 6, 9)
                            ),
                        OtherPath
                    )
            );
            Assert(
                result.Outcomes["bad"].Applied == lost
                    && (
                        lost
                            ? !f.OldRouteDetects && f.Crossing.Circuits.Count == 2
                            : result.Outcomes["bad"].Failure == FailureKind.Refused && f.Native && f.OldRouteDetects
                    )
                    && result.Outcomes["other"].Applied,
                "Only an obsolete reference is refused, without blocking the other crossing: " + circuits
            );
        }
    }

    static void MapMismatchRejectsWholeScenePatchFile()
    {
        var f = new Fixture();
        var result = new PatchEngine(f.Scene).Apply(DocFor("other-map", Cover("reroute", Tracks("Pipr"))));
        Assert(
            result.Error != null && result.Outcomes.Count == 0 && f.World.Mutations == 0 && f.Native,
            "Map mismatch rejects file"
        );
    }

    static void PrerequisitesResolveRegardlessOfOrder()
    {
        var f = new Fixture();
        var result = Apply(
            f,
            Cover("dependent", Detached("P6id"), deps: "[\"base\"]") + "," + Cover("base", Tracks("Pipr"))
        );
        Assert(
            result.Outcomes["dependent"].Applied
                && result.Outcomes["base"].Applied
                && f.NewRouteDetectsBothWays
                && f.Crossing.Circuits.Count == 1,
            "Dependencies resolve regardless of order"
        );
        f = new Fixture();
        result = Apply(
            f,
            Cover("dependent", Tracks("Pipr"), deps: "[\"base\"]") + "," + Cover("base", Tracks("Pzzz"), OtherPath)
        );
        Assert(
            !result.Outcomes["dependent"].Applied
                && result.Outcomes["dependent"].Failure == FailureKind.DependencyFailed
                && f.Native,
            "Failed prerequisite blocks dependent"
        );
    }

    static void UnsupportedSettingsAreRefusedBeforeMutation()
    {
        var f = new Fixture();
        Assert(
            ApplyOne(
                f,
                Cover("moved", Tracks("Pipr"), extra: "," + FixedPlacement(new[] { 1.0, 2, 3 })),
                "moved"
            ).Failure == FailureKind.Refused
                && f.World.Mutations == 0
                && f.Native,
            "Placement on crossing refused"
        );
        Assert(
            ApplyOne(
                f,
                Cover("marker", Tracks("Pipr"))
                    .Replace("\"crossingCoverage\"", "\"trackMarker\":{\"detach\":true},\"crossingCoverage\""),
                "marker"
            ).Failure == FailureKind.Refused
                && f.World.Mutations == 0
                && f.Native,
            "Track marker on crossing refused"
        );
        var markers = new FakeMarkerWorld();
        var sign = new FakeMarker
        {
            Id = "Mi4f",
            Segment = "S9sc",
            Distance = 5,
        };
        markers.Objects["sign"] = new List<object> { sign };
        markers.Load(sign);
        var capabilities = new SceneCapabilities(() => MapIds);
        capabilities.Add(new TrackMarkerScene(markers, Capability.Unchecked));
        capabilities.Add(f.Scene);
        Assert(
            new PatchEngine(capabilities)
                .Apply(
                    Doc(
                        "\"m\":{\"target\":{\"scene\":\"s\",\"path\":\"sign\",\"component\":\"Track.TrackMarker\"},\"relationships\":{\"crossingCoverage\":{\"circuits\":{"
                            + Detached("Pipr")
                            + "}}},\"dependsOn\":[]}"
                    )
                )
                .Outcomes["m"]
                .Failure == FailureKind.Refused
                && markers.Mutations == 0,
            "Track marker refuses crossing coverage"
        );
        Assert(
            new PatchEngine(new Scene { Objects = { ["p"] = new List<object> { new Box() } } })
                .Apply(
                    Doc(
                        "\"b\":{\"target\":{\"scene\":\"s\",\"path\":\"p\",\"component\":\"c\"},\"relationships\":{\"crossingCoverage\":{\"circuits\":{"
                            + Detached("Pipr")
                            + "}}},\"dependsOn\":[]}"
                    )
                )
                .Outcomes["b"]
                .Failure == FailureKind.Refused
                && f.Scene.MinimumPatcherVersion(Crossing) == "0.5.0",
            "Plain object refuses coverage; version is 0.5.0"
        );
    }

    static void PreflightRefusalLeavesCoverageUnchanged()
    {
        foreach (
            var setup in new Action<Fixture>[]
            {
                f => f.Crossing.Pattern = "The crossing controller has no circuit list",
                f =>
                {
                    f.Scene.Preflight(f.Crossing);
                    f.Retained.Spans = new[]
                    {
                        f.Retained.Spans[0],
                        f.World.Span("Pforeign", "Sother", 190, 200),
                        f.Retained.Spans[2],
                    };
                    f.World.Mutations = 0;
                },
                f => f.World.Graph.Remove("Pws9"),
            }
        )
        {
            var f = new Fixture();
            setup(f);
            var outcome = ApplyOne(f, Cover("reroute", Tracks("Pipr")), "reroute");
            Assert(
                !outcome.Applied
                    && outcome.Failure == FailureKind.Refused
                    && f.World.Mutations == 0
                    && Fixture.Spans(f.Rerouted) == "Pcyi,Pipr,Pws9",
                "Preflight refusal leaves coverage unchanged"
            );
        }
    }

    static void FailureAfterMutationRestoresCoverage()
    {
        foreach (
            var inject in new Action<FakeCrossingWorld>[]
            {
                w => w.FailSetCircuits = true,
                w => w.FailSetSpansOnce = true,
                w => w.FailCreateAfter = 2,
                w => w.SkipRegisterOnCreate = true,
            }
        )
        {
            var f = new Fixture();
            inject(f.World);
            var outcome = ApplyOne(f, Cover("reroute", Tracks("Pipr") + "," + Detached("P6id")), "reroute");
            Assert(
                !outcome.Applied
                    && outcome.Failure == FailureKind.Restored
                    && f.Native
                    && f.OldRouteDetects
                    && f.RetainedDetectsBothWays,
                "Failure restores coverage"
            );
        }
        var g = new Fixture();
        Apply(g, Cover("reroute", Tracks("Pipr")));
        var owned = g.Rerouted.Spans.ToArray();
        g.World.FailSetCircuits = true;
        var failed = ApplyOne(g, Cover("more", Detached("P6id")), "more");
        Assert(
            !failed.Applied
                && failed.Failure == FailureKind.Restored
                && g.Rerouted.Spans.SequenceEqual(owned)
                && g.Crossing.Circuits.Count == 2
                && g.NewRouteDetectsBothWays
                && g.RetainedDetectsBothWays,
            "Failure restores captured patched coverage"
        );
    }

    static void IncompleteCleanupGuardsRetry()
    {
        var f = new Fixture();
        var engine = new PatchEngine(f.Scene);
        f.World.FailSetSpansOnce = true;
        f.World.StickyDestroy = true;
        var outcome = engine.Apply(Doc(Cover("reroute", Tracks("Pipr")))).Outcomes["reroute"];
        Assert(
            !outcome.Applied && outcome.Failure == FailureKind.IncompleteCleanup && outcome.Remaining.Count > 0,
            "Stuck owned spans report incomplete cleanup"
        );
        f.World.StickyDestroy = false;
        f.World.Mutations = 0;
        var retry = engine.Apply(Doc(Cover("retry", Tracks("Pipr")))).Outcomes["retry"];
        Assert(!retry.Applied && retry.Failure == FailureKind.Blocked && f.World.Mutations == 0, "Retry guarded");
        Assert(
            engine
                .Apply(
                    Doc(
                        Cover(
                            "other",
                            Detached("Qi")
                                .Replace(
                                    "\"detach\":true",
                                    "\"approachA\":"
                                        + Range("Sother", 1, 5)
                                        + ",\"island\":"
                                        + Range("Sother", 5, 6)
                                        + ",\"approachB\":"
                                        + Range("Sother", 6, 9)
                                ),
                            OtherPath
                        )
                    )
                )
                .Outcomes["other"]
                .Applied,
            "Other crossing editable"
        );
    }

    static void RefusedFileCoverageKeepsHistoryComplete()
    {
        var (f, session, mapEditor, store) = Session();
        store.Patch = Doc(Cover("bad", Tracks("Pzzz")));
        session.CheckFileVersion();
        Assert(session.UseFileVersion(session.ObservedVersion).Applied, "File version used");
        var outcome = NotNull(session.LastVersionApplication).Outcomes["bad"];
        Assert(
            !outcome.Applied
                && outcome.Failure == FailureKind.Refused
                && f.World.Mutations == 0
                && f.Native
                && session.Changes(Crossing).Count == 1,
            "Unknown circuit refused without mutation"
        );
        Assert(session.Remove(Crossing).Applied, "Remove refused coverage applies");
        mapEditor.Undo();
        Assert(
            session.IncompleteOperation == null && f.World.Mutations == 0 && f.Native,
            "Undo keeps history complete"
        );
        mapEditor.Redo();
        mapEditor.Undo();
        Assert(session.IncompleteOperation == null, "Redo/Undo stay complete");
    }

    static void EditingPreviewSelectUndoRedoAndRemoval()
    {
        var (f, session, mapEditor, _) = Session();
        var preview = session.PreviewCoverage(Crossing, "Pipr", Selected());
        Assert(
            preview.Error == null
                && preview.Lines.Count == 2
                && !preview.Unchanged
                && preview.Ranges?.Count == 3
                && preview.Ranges[0].To.Segment == "Snew"
                && preview.Ranges[0].To.Distance == 550
                && f.World.Mutations == 0
                && f.Native
                && NotNull(session.ScenePatchFileText).Contains("\"modifications\": {}")
                && mapEditor.UndoGroups.Count == 0,
            "Preview supplies routes without mutating"
        );
        var refused = session.PreviewCoverage(Crossing, "Pzzz", Selected());
        Assert(refused.Error != null && refused.Ranges == null, "Preview refuses obsolete circuit");
        Assert(
            session.Cover(Crossing, "Pipr", Selected()).Applied
                && f.NewRouteDetectsBothWays
                && !f.OldRouteDetects
                && f.RetainedDetectsBothWays,
            "Selection transfers detection"
        );
        var item = Only(session);
        var covered = NotNull((JObject?)NotNull(item["relationships"])["crossingCoverage"]);
        Assert(
            (double)NotNull(NotNull(covered["circuits"])["Pipr"]?["approachB"]?["to"]?["distance"]) == 50
                && covered.Count == 1
                && NotNull((JObject?)covered["circuits"]).Count == 1
                && item["placement"] == null
                && item["active"] == null
                && item["id"] == null
                && session.MinimumPatcherVersion == "0.5.0",
            "File stores coverage and version"
        );
        Assert(
            session.Cover(Crossing, "P6id", CircuitCoverage.Detached).Applied
                && f.Crossing.Circuits.Count == 1
                && f.NewRouteDetectsBothWays
                && NotNull(
                    (JObject?)NotNull(NotNull(Only(session)["relationships"])["crossingCoverage"])["circuits"]
                ).Count == 2,
            "Second circuit detached in same modification"
        );
        var lastPreview = session.PreviewCoverage(Crossing, "Pipr", CircuitCoverage.Detached);
        Assert(
            lastPreview.Error != null
                && lastPreview.Lines.Count == 0
                && CrossingCoverage.LastDetecting(session.Coverage(Crossing), CircuitKey.Native("Pipr"))
                && !CrossingCoverage.LastDetecting(session.Coverage(Crossing), CircuitKey.Native("P6id")),
            "Preview refuses detaching last covered circuit"
        );
        var groups = mapEditor.UndoGroups.Count;
        var last = session.Cover(Crossing, "Pipr", CircuitCoverage.Detached);
        Assert(
            !last.Applied
                && last.Failure == FailureKind.Refused
                && f.NewRouteDetectsBothWays
                && mapEditor.UndoGroups.Count == groups,
            "Detach of last circuit refused without history"
        );
        var owned = f.Rerouted.Spans.ToArray();
        mapEditor.Undo();
        Assert(
            f.Crossing.Circuits.Count == 2 && f.Rerouted.Spans.SequenceEqual(owned) && f.RetainedDetectsBothWays,
            "Undo restores detached circuit"
        );
        mapEditor.Undo();
        Assert(
            f.Native && f.OldRouteDetects && NotNull(session.ScenePatchFileText).Contains("\"modifications\": {}"),
            "Undo restores native coverage"
        );
        mapEditor.Redo();
        Assert(f.NewRouteDetectsBothWays && !f.OldRouteDetects && f.OwnedRegistered == 3, "Redo reapplies selection");
        mapEditor.Redo();
        Assert(f.Crossing.Circuits.Count == 1 && f.OwnedRegistered == 3, "Redo reapplies detach");
        Assert(
            session.Cover(Crossing, "P6id", null).Applied
                && f.Crossing.Circuits.Count == 2
                && f.RetainedDetectsBothWays
                && f.NewRouteDetectsBothWays,
            "Clear returns underlying coverage"
        );
        Assert(!session.Cover(Crossing, "P6id", null).Applied, "Clear of absent circuit refused");
        Assert(
            session.Remove(Crossing).Applied && f.Native && f.OldRouteDetects && f.OwnedRegistered == 0,
            "Remove returns native coverage"
        );
        mapEditor.Undo();
        Assert(
            f.NewRouteDetectsBothWays
                && f.OwnedRegistered == 3
                && NotNull(f.Scene.Read(f.Other).Coverage)[CircuitKey.Native("Qi")]?.Kind == CircuitKind.Native,
            "Undo of removal restores coverage and keeps other crossing native"
        );
    }

    static void EditingRefusalAndFailureRestore()
    {
        var (f, session, mapEditor, _) = Session();
        Assert(
            session.Edit(Crossing, new Placement(new[] { 1.0, 2, 3 }, new[] { 0.0, 0, 0, 1 }), null).Failure
                == FailureKind.Refused
                && f.World.Mutations == 0
                && f.Native,
            "Placement edit refused"
        );
        Assert(
            session.Cover(Crossing, "Pipr", Selected("Smissing")).Failure == FailureKind.Refused
                && f.World.Mutations == 0
                && f.Native
                && mapEditor.UndoGroups.Count == 0,
            "Missing track refused"
        );
        f.World.FailSetSpansOnce = true;
        var failed = session.Cover(Crossing, "Pipr", Selected());
        Assert(
            !failed.Applied
                && failed.Failure == FailureKind.Restored
                && f.Native
                && NotNull(session.ScenePatchFileText).Contains("\"modifications\": {}"),
            "Failed edit restores coverage and file"
        );
        f.World.FailSetSpansOnce = true;
        f.World.StickyDestroy = true;
        failed = session.Cover(Crossing, "Pipr", Selected());
        Assert(
            !failed.Applied && failed.Failure == FailureKind.IncompleteCleanup && failed.Remaining.Count > 0,
            "Incomplete cleanup reported"
        );
        f.World.StickyDestroy = false;
        Assert(
            session.Cover(Crossing, "Pipr", Selected()).Failure == FailureKind.Blocked,
            "Further edit blocked until recheck"
        );
        Assert(
            session.Recheck(Crossing).Applied
                && f.Native
                && f.OwnedRegistered == 0
                && !f.World.Graph.Values.Any(s => s.Owned),
            "Recheck clears guard"
        );
        Assert(
            session.Cover(Crossing, "Pipr", Selected()).Applied && f.OwnedRegistered == 3,
            "Edit applies after recheck"
        );
    }

    static void DependedCoverageKeepsItsLastEntry()
    {
        var other = Cover(
            "other",
            Detached("Qi")
                .Replace(
                    "\"detach\":true",
                    "\"approachA\":"
                        + Range("Sother", 1, 5)
                        + ",\"island\":"
                        + Range("Sother", 5, 6)
                        + ",\"approachB\":"
                        + Range("Sother", 6, 9)
                ),
            OtherPath,
            "[\"reroute\"]"
        );
        var text = Doc(Cover("reroute", Tracks("Pipr")) + "," + other);
        var f = new Fixture();
        new PatchEngine(f.Scene).Apply(text, "");
        var (_, session, mapEditor, _) = Session(text, f);
        var groups = mapEditor.UndoGroups.Count;
        var mutations = f.World.Mutations;
        var cleared = session.Cover(Crossing, "Pipr", null);
        Assert(
            !cleared.Applied
                && cleared.Failure == FailureKind.Refused
                && NotNull(cleared.Error).Contains("other")
                && f.NewRouteDetectsBothWays
                && f.World.Mutations == mutations
                && mapEditor.UndoGroups.Count == groups
                && NotNull(
                    NotNull(
                        NotNull(
                            NotNull(
                                NotNull(JObject.Parse(NotNull(session.ScenePatchFileText))["modifications"])["reroute"]
                            )["relationships"]
                        )["crossingCoverage"]
                    )["circuits"]
                )["Pipr"] != null,
            "Depended modification refuses clearing last entry"
        );
        Assert(
            !session.Remove(Crossing).Applied && f.NewRouteDetectsBothWays,
            "Removing depended modification refused"
        );
    }

    static readonly CircuitKey Pipr = CircuitKey.Native("Pipr"),
        P6id = CircuitKey.Native("P6id"),
        Siding = CircuitKey.Addition("", "siding");

    static (Fixture f, PatchEditingSession session, NativeMapEditor mapEditor, Store store) WithTwoLostCircuits(
        Action<FakeCrossingWorld>? loseTrack = null
    )
    {
        var (f, session, mapEditor, store) = Session();
        f.World.Segments["Snear"] = new List<double> { 600 };
        Assert(
            session.Cover(Crossing, "Pipr", Selected()).Applied
                && session.AddDetection(Crossing, "siding", Extra("Sspur")).Applied
                && session.Coverage(Crossing).LostTrack.Count == 0,
            "Two circuits on selected tracks"
        );
        if (loseTrack != null)
            loseTrack(f.World);
        else
        {
            f.World.Segments.Remove("Snew");
            f.World.Segments["Sspur"] = new List<double> { 400 };
        }
        return (f, session, mapEditor, store);
    }

    static string Observed(PatchEditingSession session) =>
        String.Join("; ", session.Coverage(Crossing).Circuits.Select(c => c.Key + " " + c.Value));

    static string Lost(PatchEditingSession session) =>
        String.Join(",", session.Coverage(Crossing).LostTrack.Select(key => key.Id));

    static void CircuitsThatLostTheirTrackAreRepairedOneByOne()
    {
        var rows = new (
            string Case,
            Func<PatchEditingSession, CoveragePreview>? Preview,
            Func<PatchEditingSession, Outcome> Edit,
            CircuitKey Circuit,
            CircuitKind? After,
            string StillLost
        )[]
        {
            (
                "new tracks",
                s => s.PreviewCoverage(Crossing, "Pipr", Selected("Snear")),
                s => s.Cover(Crossing, "Pipr", Selected("Snear")),
                Pipr,
                CircuitKind.Tracks,
                "siding"
            ),
            (
                "detach",
                s => s.PreviewCoverage(Crossing, "Pipr", CircuitCoverage.Detached),
                s => s.Cover(Crossing, "Pipr", CircuitCoverage.Detached),
                Pipr,
                CircuitKind.Detached,
                "siding"
            ),
            (
                "clear",
                s => s.PreviewCoverage(Crossing, "Pipr", null),
                s => s.Cover(Crossing, "Pipr", null),
                Pipr,
                CircuitKind.Native,
                "siding"
            ),
            (
                "new tracks of an addition",
                s => s.PreviewAddition(Crossing, "siding", Extra("Snear")),
                s => s.AddDetection(Crossing, "siding", Extra("Snear")),
                Siding,
                CircuitKind.Added,
                "Pipr"
            ),
            (
                "delete an addition",
                s => s.PreviewAddition(Crossing, "siding", null),
                s => s.DeleteDetection(Crossing, "siding"),
                Siding,
                null,
                "Pipr"
            ),
            ("remove the modification", null, s => s.Remove(Crossing), Pipr, CircuitKind.Native, ""),
        };
        foreach (var row in rows)
        {
            var (f, session, mapEditor, store) = WithTwoLostCircuits();
            Assert(Lost(session) == "Pipr,siding", row.Case + ": both circuits are reported: " + Lost(session));
            var before = Observed(session);
            var text = session.ScenePatchFileText;
            var preview = row.Preview?.Invoke(session);
            Assert(
                preview == null || (preview.Error == null && !preview.Unchanged),
                row.Case + " previews: " + preview?.Error
            );
            var edit = row.Edit(session);
            void Repaired(string step) =>
                Assert(
                    session.IncompleteOperation == null
                        && session.Coverage(Crossing)[row.Circuit]?.Kind == row.After
                        && Lost(session) == row.StillLost
                        && f.RetainedDetectsBothWays
                        && session.Coverage(Crossing).Residue.Count == 0,
                    row.Case + ", " + step + ": " + session.IncompleteOperation + " | " + Lost(session)
                );
            Assert(edit.Applied, row.Case + " applies: " + edit.Error);
            Repaired("edit");
            mapEditor.Undo();
            Assert(
                session.IncompleteOperation == null
                    && Observed(session) == before
                    && Lost(session) == "Pipr,siding"
                    && session.ScenePatchFileText == text,
                row.Case
                    + ", undo brings the lost circuits back: "
                    + session.IncompleteOperation
                    + " | "
                    + Lost(session)
            );
            mapEditor.Redo();
            Repaired("redo");
            mapEditor.Undo();
            f.World.Segments["Snew"] = new List<double> { 600 };
            f.World.Segments["Sspur"] = new List<double> { 600 };
            Assert(
                Lost(session) == "" && f.NewRouteDetectsBothWays && DetectsBothWays(f, f.Crossing, "Sspur"),
                row.Case + ": the circuits detect trains again once their track is back"
            );
        }
        var (_, saved, editor, disk) = WithTwoLostCircuits();
        Assert(
            saved.Cover(Crossing, "Pipr", Selected("Snear")).Applied && editor.Save() == null,
            "A crossing with an unrepaired circuit saves"
        );
        var fresh = new Fixture();
        fresh.World.Segments["Snear"] = new List<double> { 600 };
        fresh.World.Segments["Sspur"] = new List<double> { 400 };
        var loaded = new PatchEngine(fresh.Scene).Apply(NotNull(disk.Patch)).Outcomes.Values.Single();
        Assert(
            loaded.Applied && !DetectsBothWays(fresh, fresh.Crossing, "Sspur"),
            "The next load keeps the repaired circuit beside the unrepaired one: " + loaded.Error
        );
        Assert(
            saved.AddDetection(Crossing, "siding", Extra("Snear")).Applied
                && Lost(saved) == ""
                && editor.Save() == null,
            "The second circuit is repaired"
        );
        Assert(
            new PatchEngine(fresh.Scene).Apply(NotNull(disk.Patch)).Outcomes.Values.Single().Applied,
            "The next load applies both repaired circuits"
        );
    }

    static void TheLastCircuitThatDetectsTrainsStaysWhileOthersLostTheirTrack()
    {
        var (f, session, _, _) = WithTwoLostCircuits();
        bool Last(CircuitKey key) => CrossingCoverage.LastDetecting(session.Coverage(Crossing), key);
        Assert(
            Last(P6id) && !Last(Pipr) && !Last(Siding),
            "Only the circuit that still detects trains is the last one"
        );
        var mutations = f.World.Mutations;
        Assert(
            session.PreviewCoverage(Crossing, "P6id", CircuitCoverage.Detached).Error != null
                && session.Cover(Crossing, "P6id", CircuitCoverage.Detached).Failure == FailureKind.Refused
                && f.World.Mutations == mutations
                && f.RetainedDetectsBothWays,
            "Detaching it is refused"
        );
        Assert(
            session.Cover(Crossing, "Pipr", Selected("Snear")).Applied
                && !Last(P6id)
                && session.Cover(Crossing, "P6id", CircuitCoverage.Detached).Applied
                && Last(Pipr)
                && !Last(Siding),
            "A repaired circuit takes its place"
        );
        Assert(session.Cover(Crossing, "P6id", null).Applied, "Map circuit back");
        f.World.Segments.Remove("Snear");
        f.World.Segments.Remove("Sother");
        Assert(
            Lost(session) == "Pipr,P6id,siding"
                && !Last(Pipr)
                && session.Cover(Crossing, "Pipr", CircuitCoverage.Detached).Applied
                && session.DeleteDetection(Crossing, "siding").Applied
                && Last(P6id)
                && session.Cover(Crossing, "P6id", CircuitCoverage.Detached).Failure == FailureKind.Refused,
            "Without any detecting circuit, one attached circuit stays"
        );
    }

    static void AFailedRepairRestoresTheCircuitsThatLostTheirTrack()
    {
        foreach (
            var inject in new Action<FakeCrossingWorld>[] { w => w.FailSetSpansOnce = true, w => w.FailCreateAfter = 1 }
        )
        {
            var (f, session, mapEditor, _) = WithTwoLostCircuits();
            var before = Observed(session);
            var groups = mapEditor.UndoGroups.Count;
            inject(f.World);
            var failed = session.Cover(Crossing, "Pipr", Selected("Snear"));
            f.World.FailCreateAfter = -1;
            Assert(
                !failed.Applied
                    && failed.Failure == FailureKind.Restored
                    && Observed(session) == before
                    && Lost(session) == "Pipr,siding"
                    && mapEditor.UndoGroups.Count == groups,
                "Failed repair restores both circuits: " + failed.Error
            );
            Assert(
                session.Cover(Crossing, "Pipr", Selected("Snear")).Applied && Lost(session) == "siding",
                "The repair works on a second try"
            );
        }
    }

    static void LostTrackNeverPassesAsNewTrack()
    {
        foreach (
            var loseTrack in new Action<FakeCrossingWorld>?[]
            {
                null,
                w =>
                {
                    w.Disconnected.Add("Snew");
                    w.Disconnected.Add("Sspur");
                },
            }
        )
        {
            var (f, session, mapEditor, _) = WithTwoLostCircuits(loseTrack);
            var groups = mapEditor.UndoGroups.Count;
            var mutations = f.World.Mutations;
            Assert(Lost(session) == "Pipr,siding", "Both circuits are reported: " + Lost(session));
            foreach (
                var (name, preview, edit) in new (string, CoveragePreview, Func<Outcome>)[]
                {
                    ("the circuit's own lost tracks", session.PreviewCoverage(Crossing, "Pipr", Selected()), () =>
                        session.Cover(Crossing, "Pipr", Selected())
                    ),
                    (
                        "the addition's own lost tracks",
                        session.PreviewAddition(Crossing, "siding", Extra("Sspur")),
                        () => session.AddDetection(Crossing, "siding", Extra("Sspur"))
                    ),
                    ("lost tracks of another circuit", session.PreviewCoverage(Crossing, "P6id", Selected()), () =>
                        session.Cover(Crossing, "P6id", Selected())
                    ),
                    ("other missing tracks", session.PreviewCoverage(Crossing, "Pipr", Selected("Sgone")), () =>
                        session.Cover(Crossing, "Pipr", Selected("Sgone"))
                    ),
                }
            )
                Assert(
                    preview.Error != null
                        && edit().Failure == FailureKind.Refused
                        && f.World.Mutations == mutations
                        && mapEditor.UndoGroups.Count == groups,
                    name + " are refused: " + preview.Error
                );
        }
    }

    static void SpansThatSomethingElseChangedStillRefuseEdits()
    {
        foreach (
            var (name, change) in new (string, Action<Fixture>)[]
            {
                ("ends moved to missing track", f => f.Rerouted.Spans[0].Range = R("Sgone", 308, 550)),
                ("owned span no longer registered", f => f.World.Graph.Remove(f.Rerouted.Spans[0].Id)),
                ("map span no longer registered", f => f.World.Graph.Remove("Pws9")),
                ("foreign span in the circuit", f =>
                    f.Rerouted.Spans = new[]
                    {
                        f.World.Span("Pforeign", "Sother", 190, 200),
                        f.Rerouted.Spans[1],
                        f.Rerouted.Spans[2],
                    }
                ),
                ("foreign circuit on the crossing", f =>
                    f.Crossing.Circuits.Add(new FakeCircuit { Spans = f.OldSpans })
                ),
            }
        )
        {
            var (f, session, _, _) = WithTwoLostCircuits();
            change(f);
            var mutations = f.World.Mutations;
            var refused = session.Cover(Crossing, "Pipr", Selected("Snear"));
            Assert(
                !refused.Applied
                    && refused.Failure == FailureKind.Refused
                    && refused.RefusalKind == RefusalKind.ReloadRequired
                    && f.World.Mutations == mutations,
                name + " refuses the edit: " + refused.Error
            );
        }
    }

    static void SaveAndReloadReproduceCoverageOnce()
    {
        var (f, session, mapEditor, store) = Session();
        session.Cover(Crossing, "Pipr", Selected());
        session.Cover(Crossing, "P6id", CircuitCoverage.Detached);
        Assert(
            mapEditor.Save() == null && store.Info.Contains("crankyant/scene-patcher >=0.5.0"),
            "Save records version dependency"
        );
        var fresh = new Fixture();
        var engine = new PatchEngine(fresh.Scene);
        Assert(
            engine.Apply(NotNull(store.Patch)).Outcomes.Values.All(o => o.Applied)
                && fresh.NewRouteDetectsBothWays
                && !fresh.OldRouteDetects
                && fresh.Crossing.Circuits.Count == 1,
            "Reload reproduces coverage"
        );
        engine.Apply(NotNull(store.Patch));
        Assert(fresh.OwnedRegistered == 3 && fresh.World.Created == 3, "Repeat load keeps one owned set");
        var (f2, reopened, _, _) = Session(store.Patch);
        Assert(
            reopened.Blocked == null
                && reopened.Cover(Crossing, "P6id", null).Applied
                && f2.Crossing.Circuits.Count == 2,
            "Reopened session edits saved file"
        );
    }
}
