// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using static CoverageKit;

static class DetectionAdditionTests
{
    public static void Run()
    {
        DetectionIdProposalSkipsIdsInUse();
        ScenePatchFileAddsDetectionForExplicitTracks();
        InvalidAdditionsChangeNothing();
        UnresolvedTracksAndMapMismatchChangeNothing();
        AdditionIdentityIsScopedToItsScenePatchFile();
        AdditionDependenciesResolveRegardlessOfOrder();
        RepetitionReentryAndFreshWorldKeepOneOwnedSet();
        AdditionFailureRestoresAndPreservesIndependentWork();
        IncompleteAdditionCleanupGuardsRetry();
        EditingPreviewAddUndoRedoAndDelete();
        EditingKeepsDetectionAndRestoresAfterFailure();
        SaveAndReloadReproduceAdditionOnce();
        CoverageWritesLeaveNoEmptyObject();
        ALegacyPrefixedAdditionIdCollidesWithAReplacementMarkerId();
        Console.WriteLine(
            "PASS: detection additions with scoped identity, explicit tracks and area, convergence, deletion, refusal, restoration and scene patch editing"
        );
    }

    static void DetectionIdProposalSkipsIdsInUse()
    {
        var (_, session, _, _) = Session();
        Func<int, int> Draws()
        {
            var n = 0;
            return _ => n++ / ReplacementMarkerIds.GeneratedDraws;
        }
        var first = session.NewDetectionId(Draws());
        Assert(
            first == IdPrefix.Current + "_Paaaaaa" && session.AddDetection(Crossing, first, Extra()).Applied,
            "Proposed ID has the generated ID form and applies: " + first
        );
        Assert(
            session.PreviewAddition(Other, NotNull(first), Extra("Sspur")).Error != null,
            "Duplicate typed ID refused"
        );
        var second = session.NewDetectionId(Draws());
        Assert(
            second == IdPrefix.Current + "_Pbbbbbb" && session.AddDetection(Other, second, Extra("Sspur")).Applied,
            "Next proposal skips unsaved ID: " + second
        );
        var drawn = session.NewDetectionId();
        Assert(
            drawn != null
                && drawn.StartsWith(IdPrefix.Current + "_P", StringComparison.Ordinal)
                && drawn.Length == IdPrefix.Current.Length + 8,
            "A random draw has the same form: " + drawn
        );
    }

    static void ScenePatchFileAddsDetectionForExplicitTracks()
    {
        var f = new Fixture();
        f.World.Segments["Snear"] = new List<double> { 600 };
        Assert(DetectsNowhere(f, f.Crossing, "Snew"), "Extra track inactive before addition");
        var result = Apply(f, Add("add", Addition("siding")));
        Assert(
            result.Error == null
                && result.Outcomes["add"].Applied
                && f.Crossing.Circuits.Count == 3
                && ReferenceEquals(f.Crossing.Circuits[0], f.Rerouted)
                && ReferenceEquals(f.Crossing.Circuits[1], f.Retained),
            "Addition appended after native circuits"
        );
        var added = f.Crossing.Circuits[2];
        Assert(
            OwnedAnywhere(f) == 3
                && added.Spans.All(s =>
                    s.Owned
                    && f.World.Registered(s)
                    && f.World.Covers(s)
                    && s.Id.StartsWith("CrankyAnt.ScenePatcher.added.siding.", StringComparison.Ordinal)
                ),
            "Owned spans registered with addition identity"
        );
        Assert(
            DetectsBothWays(f, f.Crossing, "Snew")
                && DetectsBothWays(f, f.Crossing, "Sold")
                && f.RetainedDetectsBothWays
                && DetectsNowhere(f, f.Crossing, "Snear")
                && Fixture.Spans(f.Rerouted) == "Pcyi,Pipr,Pws9"
                && Fixture.Spans(f.Retained) == "Pdlh,P6id,P1db",
            "Detection covers selected and native tracks only"
        );
        var observed = NotNull(f.Scene.Read(f.Crossing).Coverage);
        var key = CircuitKey.Addition("", "siding");
        Assert(
            observed.Circuits.Count == 3
                && observed[CircuitKey.Native("Pipr")]?.Kind == CircuitKind.Native
                && observed[CircuitKey.Native("P6id")]?.Kind == CircuitKind.Native
                && observed[key]?.Kind == CircuitKind.Added
                && observed[key].TrackRanges()[0].To.Distance == 550
                && observed[key].TrackRanges()[1].From.Segment == "Snew"
                && f.Other.Circuits.Count == 1
                && NotNull(f.Scene.Read(f.Other).Coverage).Circuits.Count == 1
                && f.Crossing.Position.SequenceEqual(new double[] { 5, 0, 7 }),
            "Observed coverage distinguishes native/added without touching other crossing"
        );
    }

    static void InvalidAdditionsChangeNothing()
    {
        var valid = Addition("siding");
        foreach (
            var invalid in new[]
            {
                "\"siding\":{\"detach\":true}",
                "\"siding\":{}",
                "\"siding\":7",
                valid.Replace(",\"approachB\":" + Range("Snew", 292, 50), ""),
                valid.Replace(
                    "\"island\":" + Range("Snew", 292, 308),
                    "\"island\":{\"from\":" + Loc("Snew", 292) + "}"
                ),
            }
        )
        {
            var f = new Fixture();
            var refused = ApplyOne(f, Add("bad", invalid), "bad");
            Assert(
                !refused.Applied && refused.Failure == FailureKind.Refused && f.World.Mutations == 0 && f.Native,
                "Invalid addition refused: " + invalid
            );
        }
        var g = new Fixture();
        var future = ApplyOne(g, Add("future", valid.Replace("\"siding\":{", "\"siding\":{\"bell\":true,")), "future");
        Assert(
            !future.Applied && future.MapEditorOnly && g.Native,
            "Unknown addition content preserved as unsupported"
        );
        g = new Fixture();
        var moved = ApplyOne(g, Add("moved", valid, extra: ",\"active\":false"), "moved");
        Assert(
            !moved.Applied && moved.Failure == FailureKind.Refused && g.World.Mutations == 0 && g.Native,
            "Active refused beside addition"
        );
    }

    static void UnresolvedTracksAndMapMismatchChangeNothing()
    {
        var independent = Add("other", Addition("spur", "Sspur"), OtherPath);
        foreach (
            var (circuits, lost) in new[]
            {
                (Addition("siding", "Smissing"), true),
                (Addition("siding", "Stwin"), true),
                (Addition("siding").Replace("550", "650"), true),
                (Addition("siding").Replace(Range("Snew", 292, 308), Range("Snew", 300, 300)), false),
            }
        )
        {
            var f = new Fixture();
            var result = Apply(f, Add("bad", circuits) + "," + independent);
            Assert(
                result.Outcomes["bad"].Applied == lost
                    && (
                        lost
                            ? f.Crossing.Circuits.Count == 3
                            : result.Outcomes["bad"].Failure == FailureKind.Refused
                                && NotNull(result.Outcomes["bad"].Error).Contains("siding")
                                && Untouched(f)
                                && OwnedAnywhere(f) == 3
                    )
                    && result.Outcomes["other"].Applied
                    && f.Other.Circuits.Count == 2,
                "An addition keeps its circuit without its track, and no other crossing is blocked: " + circuits
            );
        }
        var m = new Fixture();
        var mismatch = new PatchEngine(m.Scene).Apply(DocFor("other-map", Add("add", Addition("siding"))));
        Assert(
            mismatch.Error != null && mismatch.Outcomes.Count == 0 && m.World.Mutations == 0 && m.Native,
            "Map mismatch rejects file"
        );
        var u = new Fixture();
        var unknown = ApplyOne(u, Add("add", Addition("siding"), "World/Crossings/Gone"), "add");
        Assert(
            !unknown.Applied
                && unknown.Error == PatchEngine.TargetMissing + " " + PatchEngine.TargetMissingAction
                && u.World.Mutations == 0,
            "Missing crossing refused"
        );
        u.World.Objects[CrossingPath].Add(u.Other);
        var ambiguous = ApplyOne(u, Add("add", Addition("siding")), "add");
        Assert(
            !ambiguous.Applied
                && ambiguous.Error == PatchEngine.TargetAmbiguous + " " + PatchEngine.TargetAmbiguousAction
                && u.World.Mutations == 0,
            "Ambiguous crossing refused"
        );
    }

    static void AdditionIdentityIsScopedToItsScenePatchFile()
    {
        foreach (
            var items in new[]
            {
                Add("a", Addition("siding"))
                    + ","
                    + Add("b", Addition("siding", "Sspur"), OtherPath)
                    + ","
                    + Add("c", Addition("spur", "Sspur"), OtherPath, "[]"),
                Add("c", Addition("spur", "Sspur"), OtherPath)
                    + ","
                    + Add("b", Addition("siding", "Sspur"), OtherPath)
                    + ","
                    + Add("a", Addition("siding")),
            }
        )
        {
            var f = new Fixture();
            var result = Apply(f, items);
            Assert(
                !result.Outcomes["a"].Applied
                    && !result.Outcomes["b"].Applied
                    && result.Outcomes["a"].Failure == FailureKind.Refused
                    && Untouched(f)
                    && OwnedAnywhere(f) == 3
                    && result.Outcomes["c"].Applied
                    && f.Other.Circuits.Count == 2,
                "Duplicate addition ID fails both entries only"
            );
        }
        var g = new Fixture();
        var engine = new PatchEngine(g.Scene);
        var first = engine.Apply(Doc(Add("add", Addition("siding"))), "pack/a");
        var second = engine.Apply(Doc(Add("add", Addition("siding", "Sspur"))), "pack/b");
        Assert(
            first.Outcomes["add"].Applied
                && second.Outcomes["add"].Applied
                && g.Crossing.Circuits.Count == 4
                && OwnedAnywhere(g) == 6
                && DetectsBothWays(g, g.Crossing, "Snew")
                && g.Crossing.Circuits[2]
                    .Spans.All(s =>
                        s.Id.StartsWith("CrankyAnt.ScenePatcher.added.pack/a.siding.", StringComparison.Ordinal)
                    )
                && g.Crossing.Circuits[3]
                    .Spans.All(s =>
                        s.Id.StartsWith("CrankyAnt.ScenePatcher.added.pack/b.siding.", StringComparison.Ordinal)
                    ),
            "Two mods coexist under their own scopes"
        );
        var observed = NotNull(g.Scene.Read(g.Crossing).Coverage);
        Assert(
            observed[CircuitKey.Addition("pack/a", "siding")].TrackRanges()[0].From.Segment == "Snew"
                && observed[CircuitKey.Addition("pack/b", "siding")].TrackRanges()[0].From.Segment == "Sspur",
            "Observed additions scoped per mod"
        );
        engine.Apply(Doc(Add("add", Addition("siding"))), "pack/a");
        Assert(g.Crossing.Circuits.Count == 4 && g.World.Created == 6, "Repeating one mod keeps other addition");
        var h = new Fixture();
        Apply(h, Add("add", Addition("b", "Sspur") + "," + Addition("a")));
        var i = new Fixture();
        Apply(i, Add("add", Addition("a") + "," + Addition("b", "Sspur")));
        Assert(
            h.Crossing.Circuits.Count == 4
                && Fixture.Spans(h.Crossing.Circuits[2]) == Fixture.Spans(i.Crossing.Circuits[2])
                && Fixture.Spans(h.Crossing.Circuits[2]).Contains("added.a."),
            "Added circuit order is canonical"
        );
    }

    static void AdditionDependenciesResolveRegardlessOfOrder()
    {
        var f = new Fixture();
        var result = Apply(
            f,
            Add("dependent", Addition("spur", "Sspur"), OtherPath, "[\"base\"]") + "," + Add("base", Addition("siding"))
        );
        Assert(
            result.Outcomes["dependent"].Applied
                && result.Outcomes["base"].Applied
                && f.Crossing.Circuits.Count == 3
                && f.Other.Circuits.Count == 2,
            "Dependencies resolve out of order"
        );
        f = new Fixture();
        result = Apply(
            f,
            Add("dependent", Addition("spur", "Sspur"), OtherPath, "[\"base\"]")
                + ","
                + Add("base", Addition("siding").Replace(Range("Snew", 292, 308), Range("Snew", 300, 300)))
        );
        Assert(
            !result.Outcomes["base"].Applied
                && result.Outcomes["dependent"].Failure == FailureKind.DependencyFailed
                && f.Other.Circuits.Count == 1
                && OwnedAnywhere(f) == 0,
            "Failed prerequisite blocks dependent addition"
        );
        f = new Fixture();
        Assert(
            !ApplyOne(f, Add("dependent", Addition("spur", "Sspur"), OtherPath, "[\"absent\"]"), "dependent").Applied
                && f.World.Mutations == 0,
            "Missing prerequisite refused"
        );
    }

    static void RepetitionReentryAndFreshWorldKeepOneOwnedSet()
    {
        var scenePatchFile = Doc(Add("add", Addition("siding")));
        var f = new Fixture();
        var engine = new PatchEngine(f.Scene);
        engine.Apply(scenePatchFile);
        var set = f.Crossing.Circuits[2];
        var spans = set.Spans.ToArray();
        Assert(
            engine.Apply(scenePatchFile).Outcomes.Values.All(o => o.Applied)
                && f.Crossing.Circuits.Count == 3
                && ReferenceEquals(f.Crossing.Circuits[2], set)
                && set.Spans.SequenceEqual(spans)
                && f.World.Created == 3
                && OwnedAnywhere(f) == 3,
            "Repeat apply reuses circuit and spans"
        );
        var reentered = new CrossingCoverageScene(f.World, Capability.Unchecked);
        Assert(
            new PatchEngine(reentered).Apply(scenePatchFile).Outcomes.Values.All(o => o.Applied)
                && f.Crossing.Circuits.Count == 3
                && ReferenceEquals(f.Crossing.Circuits[2], set)
                && set.Spans.SequenceEqual(spans)
                && f.World.Created == 3
                && OwnedAnywhere(f) == 3,
            "Re-entry reconciles retained addition"
        );
        var observed = NotNull(reentered.Read(f.Crossing).Coverage);
        Assert(
            observed.Circuits.Count == 3
                && observed[CircuitKey.Native("Pipr")]?.Kind == CircuitKind.Native
                && observed[CircuitKey.Native("P6id")]?.Kind == CircuitKind.Native
                && observed[CircuitKey.Addition("", "siding")]?.Kind == CircuitKind.Added
                && DetectsBothWays(f, f.Crossing, "Snew")
                && DetectsBothWays(f, f.Crossing, "Sold"),
            "Re-entry preserves native and added detection"
        );
        var movedTracks =
            "\"siding\":{\"approachA\":"
            + Range("Sother", 350, 395)
            + ",\"island\":"
            + Range("Sother", 340, 350)
            + ",\"approachB\":"
            + Range("Sother", 340, 220)
            + "}";
        Assert(
            new PatchEngine(reentered).Apply(Doc(Add("add", movedTracks))).Outcomes["add"].Applied
                && ReferenceEquals(f.Crossing.Circuits[2], set)
                && OwnedAnywhere(f) == 3
                && spans.All(s => s.Destroyed && !f.World.Registered(s))
                && DetectsNowhere(f, f.Crossing, "Snew"),
            "Changed tracks replace spans"
        );
        var fresh = new Fixture();
        Assert(
            Apply(fresh, Add("add", Addition("siding"))).Outcomes.Values.All(o => o.Applied)
                && fresh.Crossing.Circuits.Count == 3
                && fresh.World.Created == 3
                && DetectsBothWays(fresh, fresh.Crossing, "Snew"),
            "Fresh world builds addition once"
        );
    }

    static void AdditionFailureRestoresAndPreservesIndependentWork()
    {
        foreach (
            var inject in new Action<FakeCrossingWorld>[]
            {
                w => w.FailSetCircuits = true,
                w => w.FailSetSpansOnce = true,
                w => w.FailCreateAfter = 2,
                w => w.SkipRegisterOnCreate = true,
                w => w.FailCreateCircuit = true,
            }
        )
        {
            var f = new Fixture();
            Assert(
                ApplyOne(f, Add("other", Addition("spur", "Sspur"), OtherPath), "other").Applied,
                "Independent addition applies"
            );
            inject(f.World);
            var outcome = ApplyOne(f, Add("add", Addition("siding"), circuits: Detached("P6id")), "add");
            Assert(
                !outcome.Applied
                    && outcome.Failure == FailureKind.Restored
                    && Untouched(f)
                    && DetectsBothWays(f, f.Crossing, "Sold")
                    && f.RetainedDetectsBothWays
                    && DetectsNowhere(f, f.Crossing, "Snew")
                    && f.Other.Circuits.Count == 2
                    && OwnedAnywhere(f) == 3
                    && DetectsBothWays(f, f.Other, "Sspur"),
                "Failure restores crossing while preserving prior addition"
            );
        }
        var g = new Fixture();
        Apply(g, Add("add", Addition("siding")));
        var set = g.Crossing.Circuits[2];
        var owned = set.Spans.ToArray();
        g.World.FailSetCircuits = true;
        var failed = ApplyOne(g, Add("more", Addition("second", "Sspur")), "more");
        Assert(
            !failed.Applied
                && failed.Failure == FailureKind.Restored
                && g.Crossing.Circuits.Count == 3
                && ReferenceEquals(g.Crossing.Circuits[2], set)
                && set.Spans.SequenceEqual(owned)
                && OwnedAnywhere(g) == 3
                && DetectsBothWays(g, g.Crossing, "Snew"),
            "Failure restores captured addition"
        );
    }

    static void IncompleteAdditionCleanupGuardsRetry()
    {
        var f = new Fixture();
        f.World.FailSetSpansOnce = true;
        f.World.StickyDestroy = true;
        var engine = new PatchEngine(f.Scene);
        var result = engine.Apply(
            Doc(
                Add("add", Addition("siding"))
                    + ","
                    + Add("dependent", Addition("spur", "Sspur"), OtherPath, "[\"add\"]")
            )
        );
        Assert(
            !result.Outcomes["add"].Applied
                && result.Outcomes["add"].Failure == FailureKind.IncompleteCleanup
                && result.Outcomes["add"].Remaining.Count > 0,
            "Stuck spans report incomplete cleanup"
        );
        Assert(
            f.Crossing.Circuits.Count == 2
                && Fixture.Spans(f.Rerouted) == "Pcyi,Pipr,Pws9"
                && DetectsNowhere(f, f.Crossing, "Snew")
                && !result.Outcomes["dependent"].Applied
                && f.Other.Circuits.Count == 1
                && NotNull(f.Scene.Read(f.Crossing).Coverage).Residue.Count == 3,
            "Residue tracked; dependent skipped"
        );
        f.World.StickyDestroy = false;
        f.World.Mutations = 0;
        var retry = engine.Apply(Doc(Add("retry", Addition("siding")))).Outcomes["retry"];
        Assert(!retry.Applied && retry.Failure == FailureKind.Blocked && f.World.Mutations == 0, "Retry guarded");
        Assert(
            engine.Apply(Doc(Add("other", Addition("spur", "Sspur"), OtherPath))).Outcomes["other"].Applied
                && f.Other.Circuits.Count == 2,
            "Other crossing still editable"
        );
    }

    static JObject Coverage(PatchEditingSession session, string id) =>
        NotNull(
            (JObject?)
                NotNull(
                    NotNull(NotNull(JObject.Parse(NotNull(session.ScenePatchFileText))["modifications"])[id])[
                        "relationships"
                    ]
                )["crossingCoverage"]
        );

    static int Entries(PatchEditingSession session, string id) =>
        Coverage(session, id).Properties().Sum(p => ((JObject)p.Value).Count);

    static void EditingPreviewAddUndoRedoAndDelete()
    {
        var (f, session, mapEditor, _) = Session();
        var preview = session.PreviewAddition(Crossing, "siding", Extra());
        Assert(
            preview.Error == null
                && preview.Lines.Count == 3
                && f.World.Mutations == 0
                && f.Native
                && NotNull(session.ScenePatchFileText).Contains("\"modifications\": {}")
                && mapEditor.UndoGroups.Count == 0,
            "Preview reports addition without mutating"
        );
        Assert(
            session.PreviewAddition(Crossing, "siding", Extra("Smissing")).Error != null
                && session.PreviewAddition(Crossing, " ", Extra()).Error != null,
            "Preview refuses missing track or blank ID"
        );
        Assert(
            !session.AddDetection(Crossing, "siding", null).Applied
                && !session.AddDetection(Crossing, "siding", Selected()).Applied
                && f.World.Mutations == 0
                && mapEditor.UndoGroups.Count == 0,
            "Addition requires explicit tracks"
        );
        Assert(
            session.AddDetection(Crossing, "siding", Extra()).Applied
                && f.Crossing.Circuits.Count == 3
                && DetectsBothWays(f, f.Crossing, "Snew")
                && DetectsBothWays(f, f.Crossing, "Sold")
                && f.RetainedDetectsBothWays,
            "Session addition detects on selected tracks"
        );
        var only = (JProperty)NotNull(JObject.Parse(NotNull(session.ScenePatchFileText))["modifications"]).Single();
        var item = (JObject)only.Value;
        var entry = NotNull(
            (JObject?)NotNull(NotNull(NotNull(item["relationships"])["crossingCoverage"])["additions"])["siding"]
        );
        Assert(
            only.Name.StartsWith("cover-", StringComparison.Ordinal)
                && item["id"] == null
                && NotNull(NotNull(item["relationships"])["crossingCoverage"])["circuits"] == null
                && (double)NotNull(NotNull(NotNull(entry["approachA"])["to"])["distance"]) == 550
                && (string?)NotNull(NotNull(entry["island"])["from"])["segment"] == "Snew"
                && item["placement"] == null
                && item["active"] == null
                && session.MinimumPatcherVersion == "0.5.0",
            "File stores addition and version"
        );
        var id = only.Name;
        var set = f.Crossing.Circuits[2];
        var spans = set.Spans.ToArray();
        Assert(
            session.Cover(Crossing, "P6id", CircuitCoverage.Detached).Applied
                && f.Crossing.Circuits.Count == 2
                && ReferenceEquals(f.Crossing.Circuits[1], set)
                && Entries(session, id) == 2,
            "Native circuit detached beside addition"
        );
        var groups = mapEditor.UndoGroups.Count;
        Assert(
            session.AddDetection(Other, "siding", Extra("Sspur")).Failure == FailureKind.Refused
                && f.Other.Circuits.Count == 1
                && mapEditor.UndoGroups.Count == groups,
            "Duplicate ID at other crossing refused without history"
        );
        Assert(
            session.AddDetection(Other, "spur", Extra("Sspur")).Applied
                && f.Other.Circuits.Count == 2
                && DetectsBothWays(f, f.Other, "Sspur"),
            "Distinct ID at other crossing applies"
        );
        var changed = session.AddDetection(
            Crossing,
            "siding",
            CircuitCoverage.Added(R("Sother", 350, 395), R("Sother", 340, 350), R("Sother", 340, 220))
        );
        Assert(
            changed.Applied
                && ReferenceEquals(f.Crossing.Circuits[1], set)
                && spans.All(s => s.Destroyed)
                && DetectsNowhere(f, f.Crossing, "Snew")
                && f.World.Detects(f.Crossing, "Sother", 345)
                && Entries(session, id) == 2,
            "Changed tracks replace spans"
        );
        mapEditor.Undo();
        Assert(
            DetectsBothWays(f, f.Crossing, "Snew") && f.Crossing.Circuits.Count == 2 && OwnedAnywhere(f) == 6,
            "Undo restores prior tracks"
        );
        var deletePreview = session.PreviewAddition(Crossing, "siding", null);
        Assert(
            deletePreview.Error == null
                && !deletePreview.Unchanged
                && deletePreview.Lines.Any(l => l.Contains("siding")),
            "Delete preview valid"
        );
        Assert(
            session.DeleteDetection(Crossing, "siding").Applied
                && f.Crossing.Circuits.Count == 1
                && ReferenceEquals(f.Crossing.Circuits[0], f.Rerouted)
                && DetectsNowhere(f, f.Crossing, "Snew")
                && OwnedAnywhere(f) == 3
                && Fixture.Spans(f.Rerouted) == "Pcyi,Pipr,Pws9"
                && DetectsBothWays(f, f.Crossing, "Sold")
                && NotNull(f.Scene.Read(f.Crossing).Coverage)[CircuitKey.Native("P6id")]?.Kind == CircuitKind.Detached
                && NotNull(f.Scene.Read(f.Crossing).Coverage).Residue.Count == 0
                && f.Other.Circuits.Count == 2
                && DetectsBothWays(f, f.Other, "Sspur")
                && Entries(session, id) == 1
                && NotNull(Coverage(session, id)["circuits"])["P6id"] != null
                && Coverage(session, id)["additions"] == null,
            "Delete removes only target addition"
        );
        Assert(
            !session.DeleteDetection(Crossing, "siding").Applied && !session.DeleteDetection(Crossing, "Pipr").Applied,
            "Deleting absent addition or native circuit refused"
        );
        mapEditor.Undo();
        Assert(
            f.Crossing.Circuits.Count == 2
                && DetectsBothWays(f, f.Crossing, "Snew")
                && OwnedAnywhere(f) == 6
                && Entries(session, id) == 2,
            "Undo restores deleted addition"
        );
        mapEditor.Redo();
        Assert(
            f.Crossing.Circuits.Count == 1 && DetectsNowhere(f, f.Crossing, "Snew") && OwnedAnywhere(f) == 3,
            "Redo deletes addition"
        );
        mapEditor.Undo();
        while (mapEditor.CanUndo)
            mapEditor.Undo();
        Assert(
            f.Native
                && OwnedAnywhere(f) == 0
                && f.Other.Circuits.Count == 1
                && NotNull(session.ScenePatchFileText).Contains("\"modifications\": {}"),
            "Full undo restores native state"
        );
        while (mapEditor.CanRedo)
            mapEditor.Redo();
        Assert(
            f.Crossing.Circuits.Count == 1
                && DetectsNowhere(f, f.Crossing, "Snew")
                && f.Other.Circuits.Count == 2
                && OwnedAnywhere(f) == 3,
            "Full redo replays history"
        );
        mapEditor.Undo();
        Assert(
            f.Crossing.Circuits.Count == 2 && DetectsBothWays(f, f.Crossing, "Snew") && OwnedAnywhere(f) == 6,
            "Undo of redone delete restores addition"
        );
        Assert(
            session.Remove(Crossing).Applied
                && Untouched(f)
                && DetectsNowhere(f, f.Crossing, "Snew")
                && OwnedAnywhere(f) == 3
                && f.Other.Circuits.Count == 2,
            "Remove leaves no owned addition at crossing"
        );
        mapEditor.Undo();
        Assert(
            f.Crossing.Circuits.Count == 2 && DetectsBothWays(f, f.Crossing, "Snew") && OwnedAnywhere(f) == 6,
            "Undo of removal restores addition"
        );
    }

    static void EditingKeepsDetectionAndRestoresAfterFailure()
    {
        var (f, session, mapEditor, _) = Session();
        session.AddDetection(Crossing, "siding", Extra());
        Assert(
            session.Cover(Crossing, "Pipr", CircuitCoverage.Detached).Applied
                && session.Cover(Crossing, "P6id", CircuitCoverage.Detached).Applied
                && f.Crossing.Circuits.Count == 1
                && DetectsBothWays(f, f.Crossing, "Snew"),
            "Addition satisfies minimum detection"
        );
        var groups = mapEditor.UndoGroups.Count;
        f.World.Mutations = 0;
        var last = session.DeleteDetection(Crossing, "siding");
        Assert(
            !last.Applied
                && last.Failure == FailureKind.Refused
                && f.World.Mutations == 0
                && mapEditor.UndoGroups.Count == groups
                && f.Crossing.Circuits.Count == 1
                && session.PreviewAddition(Crossing, "siding", null).Error != null,
            "Deleting last detection refused in edit and preview"
        );
        (f, session, mapEditor, _) = Session();
        f.World.FailSetSpansOnce = true;
        var failed = session.AddDetection(Crossing, "siding", Extra());
        Assert(
            !failed.Applied
                && failed.Failure == FailureKind.Restored
                && f.Native
                && OwnedAnywhere(f) == 0
                && NotNull(session.ScenePatchFileText).Contains("\"modifications\": {}")
                && mapEditor.UndoGroups.Count == 0,
            "Failed addition restores file and scene"
        );
        f.World.FailSetSpansOnce = true;
        f.World.StickyDestroy = true;
        failed = session.AddDetection(Crossing, "siding", Extra());
        Assert(
            !failed.Applied && failed.Failure == FailureKind.IncompleteCleanup && OwnedAnywhere(f) == 3,
            "Incomplete cleanup reported"
        );
        f.World.StickyDestroy = false;
        Assert(
            session.AddDetection(Crossing, "siding", Extra()).Failure == FailureKind.Blocked,
            "Further edit blocked until recheck"
        );
        Assert(
            session.Recheck(Crossing).Applied && f.Native && OwnedAnywhere(f) == 0,
            "Recheck clears residue and guard"
        );
        Assert(
            session.AddDetection(Crossing, "siding", Extra()).Applied
                && OwnedAnywhere(f) == 3
                && f.Crossing.Circuits.Count == 3,
            "Addition applies after recheck"
        );
    }

    static void CoverageWritesLeaveNoEmptyObject()
    {
        var (f, session, mapEditor, store) = Session();
        JObject Relationships() =>
            NotNull(
                (JObject?)
                    NotNull((JObject?)JObject.Parse(NotNull(session.ScenePatchFileText))["modifications"])
                        .PropertyValues()
                        .Single()["relationships"]
            );
        void NoEmptyObject(string step)
        {
            var text = NotNull(session.ScenePatchFileText);
            Assert(
                !text.Contains("\"circuits\": {}")
                    && !text.Contains("\"additions\": {}")
                    && !text.Contains("\"crossingCoverage\": {}")
                    && !text.Contains("\"relationships\": {}"),
                step + ": empty object written"
            );
        }
        Assert(session.AddDetection(Crossing, "siding", Extra()).Applied, "Addition set");
        NoEmptyObject("first addition");
        Assert(
            NotNull(NotNull(Relationships()["crossingCoverage"])["additions"])["siding"] != null
                && NotNull(Relationships()["crossingCoverage"])["circuits"] == null,
            "Addition omits empty circuits"
        );
        Assert(
            session.Cover(Crossing, "P6id", CircuitCoverage.Detached).Applied
                && session.Cover(Crossing, "Pipr", Selected()).Applied,
            "Two circuits set"
        );
        NoEmptyObject("circuits beside addition");
        Assert(
            session.Cover(Crossing, "P6id", null).Applied
                && NotNull((JObject?)NotNull(Relationships()["crossingCoverage"])["circuits"]).Count == 1,
            "Clearing one keeps circuits"
        );
        Assert(session.Cover(Crossing, "Pipr", null).Applied, "Last circuit cleared");
        NoEmptyObject("last circuit cleared");
        Assert(
            NotNull(Relationships()["crossingCoverage"])["circuits"] == null
                && NotNull((JObject?)Relationships()["crossingCoverage"]).Count == 1
                && NotNull(NotNull(Relationships()["crossingCoverage"])["additions"])["siding"] != null,
            "Empty circuits removed"
        );
        Assert(
            session.Cover(Crossing, "P6id", CircuitCoverage.Detached).Applied
                && session.DeleteDetection(Crossing, "siding").Applied,
            "Circuit set and last addition deleted"
        );
        NoEmptyObject("last addition deleted");
        Assert(
            NotNull(Relationships()["crossingCoverage"])["additions"] == null
                && NotNull(NotNull(Relationships()["crossingCoverage"])["circuits"])["P6id"] != null,
            "Empty additions removed"
        );
        Assert(
            session.Cover(Crossing, "P6id", null).Applied
                && NotNull(session.ScenePatchFileText).Contains("\"modifications\": {}")
                && mapEditor.Save() == null
                && store.Patch == null,
            "Empty crossingCoverage and modification removed"
        );
        Assert(
            session.AddDetection(Crossing, "siding", Extra()).Applied
                && session.Cover(Crossing, "P6id", CircuitCoverage.Detached).Applied
                && session.DeleteDetection(Crossing, "siding").Applied
                && mapEditor.Save() == null
                && !NotNull(store.Patch).Contains("additions")
                && !NotNull(store.Patch).Contains("{}")
                && NotNull(
                    NotNull(
                        NotNull(
                            NotNull(NotNull(JObject.Parse(NotNull(store.Patch))["modifications"]).Single().First)[
                                "relationships"
                            ]
                        )["crossingCoverage"]
                    )["circuits"]
                )["P6id"] != null,
            "Saved file holds circuits alone"
        );
    }

    static void SaveAndReloadReproduceAdditionOnce()
    {
        var (f, session, mapEditor, store) = Session();
        session.AddDetection(Crossing, "siding", Extra());
        session.Cover(Crossing, "P6id", CircuitCoverage.Detached);
        Assert(
            mapEditor.Save() == null
                && NotNull(store.Info).Contains("crankyant/scene-patcher >=0.5.0")
                && NotNull(
                    NotNull(
                        NotNull(
                            NotNull(NotNull(NotNull(JObject.Parse(NotNull(store.Patch))["modifications"]).First).First)[
                                "relationships"
                            ]
                        )["crossingCoverage"]
                    )["additions"]
                )["siding"] != null,
            "Save writes addition and dependency"
        );
        var fresh = new Fixture();
        var engine = new PatchEngine(fresh.Scene);
        Assert(
            engine.Apply(NotNull(store.Patch), "author/pack").Outcomes.Values.All(o => o.Applied)
                && fresh.Crossing.Circuits.Count == 2
                && DetectsBothWays(fresh, fresh.Crossing, "Snew")
                && !fresh.RetainedDetectsBothWays,
            "Reload reproduces saved detection"
        );
        engine.Apply(NotNull(store.Patch), "author/pack");
        Assert(
            OwnedAnywhere(fresh) == 3 && fresh.World.Created == 3 && fresh.Crossing.Circuits.Count == 2,
            "Repeat load keeps one owned addition"
        );
        var reopenedMapEditor = new NativeMapEditor();
        var reopened = new PatchEditingSession(
            engine,
            reopenedMapEditor,
            new Store { Patch = store.Patch },
            scenePatchFileKey: "author/pack"
        );
        reopenedMapEditor.Session = reopened;
        var set = fresh.Crossing.Circuits[1];
        Assert(
            reopened.Blocked == null
                && reopened.Cover(Crossing, "P6id", null).Applied
                && fresh.Crossing.Circuits.Count == 3
                && ReferenceEquals(fresh.Crossing.Circuits[2], set)
                && fresh.World.Created == 3,
            "Reopened session edits beside loaded addition"
        );
        Assert(
            reopened.DeleteDetection(Crossing, "siding").Applied && fresh.Native && OwnedAnywhere(fresh) == 0,
            "Reopened session deletes loaded addition"
        );
    }

    static void ALegacyPrefixedAdditionIdCollidesWithAReplacementMarkerId()
    {
        var scene = new Scene { Origin = 0 };
        Box p = new Box { X = 1 },
            q = new Box { X = 2 };
        scene.Objects["p"] = new List<object> { p };
        scene.Objects["q"] = new List<object> { q };
        const string span =
            "{\"from\":{\"segment\":\"S1\",\"end\":\"a\",\"distance\":0},\"to\":{\"segment\":\"S1\",\"end\":\"a\",\"distance\":10}}";
        var addEntry =
            "{\"target\":{\"scene\":\"s\",\"path\":\"p\",\"component\":\"c\"},"
            + "\"relationships\":{\"crossingCoverage\":{\"additions\":{\"marker ID M1\":{\"approachA\":"
            + span
            + ",\"island\":"
            + span
            + ",\"approachB\":"
            + span
            + "}}}},\"dependsOn\":[]}";
        const string replacement =
            "\"rep\":{\"target\":{\"scene\":\"s\",\"path\":\"q\",\"component\":\"c\"},\"markerId\":\"M1\",\"dependsOn\":[]}";
        var result = new PatchEngine(scene).Apply(Doc("\"add\":" + addEntry, replacement), "pack");
        foreach (var key in new[] { "add", "rep" })
        {
            var o = result.Outcomes[key];
            Assert(
                !o.Applied
                    && o.Cause == FailureCause.InvalidDefinition
                    && !o.MapEditorOnly
                    && o.Failure == FailureKind.Refused
                    && o.Target == null,
                key
                    + ": an addition named 'marker ID M1' and the replacement marker ID M1 collide before target resolution"
            );
        }

        var (f, session, _, _) = Session(Doc(replacement));
        var refused = session.AddDetection(Crossing, "marker ID M1", Extra());
        Assert(
            !refused.Applied && OwnedAnywhere(f) == 0 && !NotNull(session.ScenePatchFileText).Contains("marker ID M1"),
            "Editing refuses an addition named after a replacement marker ID in the file"
        );
        Assert(
            session.AddDetection(Crossing, "marker ID M2", Extra()).Applied && OwnedAnywhere(f) == 3,
            "An addition named after a free marker ID applies"
        );
    }
}
