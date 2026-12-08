// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class InspectionTests {
    static FakeInspectionScene Fixture() => new FakeInspectionScene { Maps = new[] { "map", "layer" } };
    static string MovePatch(double x = 112, string path = "p", string deps = "[]") =>
        "{\"formatVersion\":1,\"sourceMap\":{\"mapId\":\"map\"},\"modifications\":{\"move\":{\"target\":{\"scene\":\"scene\",\"path\":\"" + path + "\",\"component\":\"Culler\"},\"placement\":{\"mode\":\"fixed\",\"position\":[" + x + ",2,3],\"rotation\":[0,0,0,1]},\"dependsOn\":" + deps + "}}}";
    static SceneObservation Obs(object handle, string path, string comp, string family, bool active, IReadOnlyList<double> pos,
        string[] bindings = null, string[] deps = null, string[] problems = null, string ops = "Inspection only",
        string[] runtime = null, bool? enabled = null, string[] notes = null, string only = null, string displayName = null) =>
        new SceneObservation(handle ?? new object(), new TargetIdentity("scene", path, comp), family, active,
            pos?.ToArray() ?? new double[] { 1, 2, 3 }, new double[] { 0, 0, 0, 1 }, bindings ?? Array.Empty<string>(), deps ?? Array.Empty<string>(),
            problems ?? Array.Empty<string>(), ops, new SceneObservationDetails { RuntimeState = runtime, Enabled = enabled, Notes = notes, InspectionOnly = only, DisplayName = displayName });
    static SceneObservation Thing(object handle, string path, bool active = true) => Obs(handle, path, "Marker", "Generic track marker", active, null);
    static SceneObservation Changed(SceneObservation o) => Thing(o.Handle, o.Identity.Path, !o.Active);
    static bool Refused(Action action) { try { action(); return false; } catch (InvalidOperationException) { return true; } }
    static void CompletePass(SceneInventory inv) { var p = inv.CompletedPasses; while (inv.CompletedPasses == p && !inv.IsStale) inv.AdvanceFreshnessCheck(() => false); }
    static SceneInventory BoxScene(out Scene scene, out Box box, Func<string[]> bindings = null) {
        var s = scene = new Scene(); var b = box = new Box { X = 7 }; s.Objects["p"] = new List<object> { b };
        s.Observations = () => new[] { Obs(b, "p", "Culler", "Board", true, b.Position, bindings?.Invoke(), ops: "Fixed placement") };
        var inv = new SceneInventory(s); inv.Refresh(); return inv;
    }

    internal static void Run() {
        var debug = PatcherLog.DebugEnabled; PatcherLog.DebugEnabled = true;
        try { RunWithDebug(); } finally { PatcherLog.DebugEnabled = debug; }
    }

    static void RunWithDebug() {
        var fixture = Fixture();
        fixture.Objects.Add(Obs(null, "World/Board", "Culler", "Location sign", false, new double[] { 12, 2, 3 }, deps: new[] { "Culling registration", "Terrain mask" }));
        fixture.Objects.Add(Obs(null, "World/Sign", "Marker", "Generic track marker", true, new double[] { 14, 2, 3 }, bindings: new[] { "Segment missing-segment: missing" }, deps: new[] { "Track-relative placement" }, problems: new[] { "Broken binding" }));
        var inventory = new SceneInventory(fixture); inventory.Refresh();
        var board = inventory.Search("board").Single();
        Check(!board.Active && board.Bindings.Count == 0 && board.Dependencies.Contains("Terrain mask")
            && inventory.Search("world/sign").Single().Problems.Contains("Broken binding") && !inventory.Search("missing-segment").Any()
            && inventory.Entries.Count == 2 && !inventory.IsStale, "Initial search and entries");

        var originalBoard = fixture.Objects[0];
        RefreshPresentation(fixture, inventory, originalBoard);
        fixture.Objects[0] = Obs(originalBoard.Handle, originalBoard.Identity.Path, originalBoard.Identity.Component, originalBoard.Family, true, originalBoard.Position, originalBoard.Bindings.ToArray(), originalBoard.Dependencies.ToArray(), originalBoard.Problems.ToArray(), originalBoard.Operations);
        inventory.CheckFreshness(); Check(inventory.IsStale && !board.Active, "Change marks stale without mutating prior entry");
        var changedBoard = fixture.Objects[0]; inventory.Refresh();
        var refreshedBoard = inventory.Search("board").Single();
        Check(!inventory.IsStale && refreshedBoard.Active && !board.Active && refreshedBoard.Position.SequenceEqual(new double[] { 12, 2, 3 })
            && ReferenceEquals(fixture.Objects[0], changedBoard) && fixture.Objects[1].Bindings.Single() == "Segment missing-segment: missing", "Refresh updates entry");

        fixture.Objects[0] = originalBoard; inventory.CheckFreshness(); fixture.Objects[0] = changedBoard; inventory.CheckFreshness();
        Check(inventory.IsStale, "Stale persists");
        inventory.Refresh();
        fixture.Objects.Add(Obs(null, originalBoard.Identity.Path, originalBoard.Identity.Component, originalBoard.Family, false, originalBoard.Position, originalBoard.Bindings.ToArray(), originalBoard.Dependencies.ToArray(), originalBoard.Problems.ToArray(), originalBoard.Operations));
        inventory.CheckFreshness(); Check(inventory.IsStale, "Ambiguous target invalidates");

        var mutable = new Scene(); var oldTarget = new Box { X = 7 }; var replacement = new Box { X = 9 };
        mutable.Objects["p"] = new List<object> { oldTarget }; mutable.BeforeCapture = () => mutable.Objects["p"] = new List<object> { replacement };
        var patch = MovePatch();
        Check(!new PatchEngine(mutable).Apply(patch).Outcomes["move"].Applied && mutable.MutationCalls == 0 && oldTarget.X == 7 && replacement.X == 9, "Replaced target rejected");

        var mutInv = BoxScene(out mutable, out oldTarget);
        var expected = mutInv.Pin(mutInv.Entries.Single()); oldTarget.X = 8;
        Check(!new PatchEngine(mutable).Apply(patch, "pack", new Dictionary<string, InspectedTarget> { ["move"] = expected }).Outcomes["move"].Applied && mutable.MutationCalls == 0 && oldTarget.X == 8, "Changed placement rejects pin");
        mutInv.Refresh(); expected = mutInv.Pin(mutInv.Entries.Single());
        Check(new PatchEngine(mutable).Apply(patch, "pack", new Dictionary<string, InspectedTarget> { ["move"] = expected }).Outcomes["move"].Applied && oldTarget.X == 12, "Fresh pin applies");

        mutInv.Refresh();
        var defMissingDep = mutInv.InspectScenePatchFile(MovePatch(deps: "[\"missing-edit\"]")).Single();
        var defMissingTarget = mutInv.InspectScenePatchFile(MovePatch(path: "missing-object")).Single();
        Check(defMissingDep.MatchCount == 1 && defMissingDep.Problems.Any(p => p.Contains("missing-edit"))
            && defMissingTarget.MatchCount == 0 && defMissingTarget.Problems.Count > 0
            && mutInv.InspectScenePatchFile("{broken").Single().Problems.Count > 0 && mutable.MutationCalls == 1, "Scene patch inspection");

        var mutationCount = mutable.MutationCalls;
        foreach (var change in new Action[] { () => mutable.Objects["p"] = new List<object>(), () => mutable.Objects["p"] = new List<object> { oldTarget, replacement }, () => mutable.Maps = new[] { "another-map" } }) {
            mutable.Maps = new[] { "map", "layer" }; mutable.Objects["p"] = new List<object> { oldTarget }; mutable.BeforeCapture = change;
            Check(!new PatchEngine(mutable).Apply(patch).Outcomes["move"].Applied && mutable.MutationCalls == mutationCount, "Post-capture invalidation");
        }

        var bindings = new[] { "segment=original" };
        mutInv = BoxScene(out mutable, out oldTarget, () => bindings);
        expected = mutInv.Pin(mutInv.Entries.Single()); bindings[0] = "segment=rebound";
        Check(!new PatchEngine(mutable).Apply(patch, "pack", new Dictionary<string, InspectedTarget> { ["move"] = expected }).Outcomes["move"].Applied && mutable.MutationCalls == 0, "Changed binding blocks edit");

        SteppedFreshness(); FreshnessConfirmsAChangedPadBinding(); PadFreshnessChecksTheOtherEntriesOnRetry(); SteppedPadFreshnessRetryUsesTheFrameBudget();
        ComponentsLeavingDuringAPass(); EditFeedbackNamesEveryRefusal(); StaleNoticePromisesOnlyWhatPinRefuses(); ProblemsFilterLimitsTheOutliner();
        BindingProblemsFollowTheGame(); InspectionOnlyObjectsAreNotProblems(); ChangesReadOneLinePerSetting();
        ChangesListOnlyValuesThatDiffer(); RuntimeStateDoesNotMarkStale();
        RuntimeReferencesAreNotSerializedSceneState(); AnEditScansTheSceneTwice(); AnEditAfterASteppedPassBlocksForOneScan(); OriginRoundingDoesNotMarkStale();
        TheGuardObservesOnlyTheTarget(); AnObjectOutsideTheMovingOriginDoesNotMarkStale(); APlacementOutsideTheMovingOriginKeepsItsMapPosition();
        RecordedPositionsKeepTheirCoordinates(); FocusLandsOnTheObject(); CullerDrivenActivityDoesNotMarkStale(); AnOwnEditTakesItsRelatedObservations();
        AComparedSnapshotPinsWithoutAScan(); AutoFitSizesTheOutlinerToMostNames(); FeedbackLifecycleAndScope();
        MatchesAgreesWithFingerprint(); SteppedRefreshCommitsAtomically(); OutlinerScrollResetsOnSearchAndViewChanges();
        Console.WriteLine("PASS: inventory classification and dependencies");
    }

    sealed class Stepped : FakeInspectionScene {
        public int Starts, Units, Ended; public Action<int> BeforeObservation;
        public override IEnumerable<SceneObservation> Discover() => DiscoverInSteps().Where(o => o != null);
        public override IEnumerable<SceneObservation> DiscoverInSteps() {
            Starts++;
            try { for (var i = 0; i < Objects.Count; i++) { Units++; yield return null; BeforeObservation?.Invoke(i); Units++; yield return Objects[i]; } }
            finally { Ended++; }
        }
    }

    sealed class Part { public string Name, Family; public bool Gone, Active = true; public Part Refers; public readonly object Handle = new object(); }
    sealed class PartScene : FakeInspectionScene {
        public readonly List<Part> Parts = new List<Part>(); public readonly List<string> Reads = new List<string>(); public Part FailingRead;
        Part Use(Part p, string what) { if (p.Gone) throw new InvalidOperationException("Gone: " + p.Name); Reads.Add(what + " " + p.Name); return p; }
        public override IEnumerable<SceneObservation> Discover() => DiscoverInSteps().Where(o => o != null);
        public override IEnumerable<SceneObservation> DiscoverInSteps() {
            var referrers = new Dictionary<Part, List<string>>();
            return DiscoveryWalk.Steps(() => Parts.ToArray(), p => !p.Gone,
                p => { if (ReferenceEquals(p, FailingRead)) return false; var t = Use(p, "read").Refers; if (t != null) { if (!referrers.TryGetValue(t, out var r)) referrers.Add(t, r = new List<string>()); r.Add("Referenced by " + p.Name); } return true; },
                () => Reads.Add("reads done"), p => Use(p, "classify").Family, () => Reads.Add("classified"),
                (p, family) => Obs(Use(p, "observe").Handle, p.Name, "Component", family, p.Active, null, deps: referrers.TryGetValue(p, out var found) ? found.ToArray() : null));
        }
    }

    static void ComponentsLeavingDuringAPass() {
        var one = new Func<bool>(() => false);
        PartScene StepParts(int steps, out SceneInventory inv, out Part widget, out Part sign, out Part holder, out Part board) {
            var s = new PartScene();
            s.Parts.AddRange(new[] { widget = new Part { Name = "Widget" }, sign = new Part { Name = "Sign", Family = "Generic track marker" }, holder = new Part { Name = "Holder", Refers = sign }, board = new Part { Name = "Board", Family = "Location sign" } });
            inv = new SceneInventory(s); inv.Refresh();
            for (var i = 0; i < steps; i++) inv.AdvanceFreshnessCheck(one);
            return s;
        }
        var parts = StepParts(0, out var inv, out var widget, out var sign, out var holder, out var board);
        Check(inv.Entries.Count == 2 && inv.Entries[0].Dependencies.Single() == "Referenced by Holder", "Walk observes referrers");
        var whole = parts.Reads.ToArray(); parts.Reads.Clear();
        for (var i = 0; i < 100 && (i == 0 || inv.CheckInProgress); i++) inv.AdvanceFreshnessCheck(one);
        Check(!inv.IsStale && parts.Reads.SequenceEqual(whole) && whole.SequenceEqual(new[] { "read Widget", "read Sign", "read Holder", "read Board", "reads done", "classify Widget", "classify Sign", "classify Holder", "classify Board", "classified", "observe Sign", "observe Board" }), "Walk order");

        foreach (var steps in new[] { 5, 9 }) {
            StepParts(steps, out inv, out widget, out sign, out holder, out board);
            widget.Gone = true; inv.AdvanceFreshnessCheck(() => true);
            Check(!inv.IsStale && !inv.CheckInProgress && inv.Pin(inv.Entries[0]) != null, "Unobserved widget leaving stays fresh");
        }
        StepParts(9, out inv, out widget, out sign, out holder, out board);
        board.Gone = true; inv.AdvanceFreshnessCheck(() => true);
        Check(inv.IsStale && !String.IsNullOrEmpty(inv.StaleReason), "Observed leaving marks stale");

        StepParts(5, out inv, out widget, out sign, out holder, out board);
        holder.Gone = true; inv.AdvanceFreshnessCheck(() => true);
        Check(inv.IsStale && (inv.StaleReason ?? "").Contains("Sign") && Refused(() => inv.Pin(inv.Entries[1])), "Referrer leaving marks stale");
        inv.Refresh(); Check(!inv.IsStale && inv.StaleReason == null && inv.Entries[0].Dependencies.Count == 0, "Refresh clears referrer");

        StepParts(0, out inv, out widget, out sign, out holder, out board);
        sign.Active = false; inv.AdvanceFreshnessCheck(() => true); Check(inv.IsStale && (inv.StaleReason ?? "").Contains("Sign"), "Value change names Sign");
        parts = StepParts(0, out inv, out widget, out sign, out holder, out board);
        parts.Parts.Add(new Part { Name = "Late", Family = "Generic track marker" });
        inv.CheckFreshness(); Check(inv.IsStale && !String.IsNullOrEmpty(inv.StaleReason), "Added candidate marks stale");
        parts = StepParts(0, out inv, out widget, out sign, out holder, out board); parts.Reads.Clear(); parts.FailingRead = sign;
        Check(parts.Discover().Count() == 2 && parts.Reads.SequenceEqual(new[] { "read Widget", "reads done", "classify Widget", "classify Sign", "classify Holder", "classify Board", "classified", "observe Sign", "observe Board" }), "Stopped owner walk");
    }

    sealed class PadInspection : FakeInspectionScene {
        public SceneObservation Scanned, Current, Refreshed, Other, RetriedOther;
        public int Discoveries, WholeDiscoveries, Observations;
        public override IEnumerable<SceneObservation> Discover() { WholeDiscoveries++; return DiscoverInSteps(); }
        public override IEnumerable<SceneObservation> DiscoverInSteps() {
            var retry = ++Discoveries > 2; Observations++; yield return retry && Refreshed != null ? Refreshed : Scanned;
            var other = retry ? RetriedOther : Other; if (other != null) { Observations++; yield return other; }
        }
        public override SceneObservation Observe(object handle, TargetIdentity identity) => Current;
    }

    static SceneObservation PadAt(object handle, string segment, double distance, string location, string path = "World/Crossing Pad", double? length = null) =>
        new SceneObservation(handle, new TargetIdentity("BushnellWhittier-MapManager", path, "Track.TrackMarker", CrossingPadScene.Structure),
            SceneFamilies.CrossingPad, true, new double[] { 1, 2, 3 }, new double[] { 0, 0, 0, 1 }, new[] { location },
            Array.Empty<string>(), Array.Empty<string>(), "Bind", new SceneObservationDetails { MarkerLocation = new TrackLocation(segment, "a", distance), MarkerSegmentLength = length });

    static void FreshnessConfirmsAChangedPadBinding() {
        var handle = new object();
        var original = PadAt(handle, "Sbye", 85.445, "Marker segment=Sbye; end=A; distance=85.445; segment length=99.15");
        var transient = PadAt(handle, "Spx4", 29.1735, "Marker segment=Spx4; end=A; distance=29.1735; segment length=109.8501");
        var changed = PadAt(handle, "Sbye", 80, "Marker segment=Sbye; end=A; distance=80; segment length=99.15");
        const string whittier = "World/Roads Whittier/Crossing Unprotected - Wye (2)/Crossing Pad";
        var whittierPad = new object();
        var lengthScene = new PadInspection { Scanned = original, Other = PadAt(whittierPad, "Spx4", 29.1735, "Marker segment=Spx4; segment length=109.8501", whittier, 109.8501) };
        var lengthInv = new SceneInventory(lengthScene); lengthInv.Refresh();
        lengthScene.Other = PadAt(whittierPad, "Spx4", 29.1735, "Marker segment=Spx4; segment length=200.1753", whittier, 200.1753);
        lengthInv.CheckFreshness();
        Check(lengthInv.IsStale && lengthScene.Discoveries == 2 && (lengthInv.StaleReason ?? "").Contains(whittier) && (lengthInv.StaleReason ?? "").Contains("109.85"), "Length-only change skips retry and identifies path");

        foreach (var stepped in new[] { false, true }) {
            SceneInventory Compare(SceneObservation retried) {
                var scene = new PadInspection { Scanned = original, Current = transient, Refreshed = retried };
                var inv = new SceneInventory(scene); inv.Refresh(); scene.Scanned = transient;
                if (stepped) inv.AdvanceFreshnessCheck(() => true); else inv.CheckFreshness();
                Check(scene.Discoveries == 3, "Pad change retries once"); return inv;
            }
            var recovered = Compare(original); Check(!recovered.IsStale && recovered.PinCompared(recovered.Entries.Single()) != null, "Matching retry pins");
            var stale = Compare(changed); Check(stale.IsStale && (stale.StaleReason ?? "").Contains("Sbye") && !(stale.StaleReason ?? "").Contains("Spx4"), "Persistent pad change blocks");
        }
    }

    static void PadFreshnessChecksTheOtherEntriesOnRetry() {
        var handle = new object(); var sign = new object();
        var original = PadAt(handle, "Sbye", 50, "Marker segment=Sbye"); var transient = PadAt(handle, "Spx4", 50, "Marker segment=Spx4");
        foreach (var stepped in new[] { false, true }) {
            var scene = new PadInspection { Scanned = original, Current = transient, Refreshed = original, Other = Thing(sign, "Sign"), RetriedOther = Thing(sign, "Sign", active: false) };
            var inv = new SceneInventory(scene); inv.Refresh(); scene.Scanned = transient;
            if (stepped) inv.AdvanceFreshnessCheck(() => true); else inv.CheckFreshness();
            Check(inv.IsStale && (inv.StaleReason ?? "").Contains("Sign"), "Recovered pad still reports unrelated change");
        }
    }

    static void SteppedPadFreshnessRetryUsesTheFrameBudget() {
        var handle = new object(); var original = PadAt(handle, "Sbye", 50, "Marker segment=Sbye"); var transient = PadAt(handle, "Spx4", 50, "Marker segment=Spx4");
        var sign = Thing(new object(), "Sign");
        var scene = new PadInspection { Scanned = original, Current = transient, Refreshed = original, Other = sign, RetriedOther = sign };
        var inv = new SceneInventory(scene); inv.Refresh(); var pad = inv.Entries[0]; scene.Scanned = transient;
        var one = new Func<bool>(() => false);
        for (var i = 0; i < 3; i++) inv.AdvanceFreshnessCheck(one);
        Check(scene.Discoveries == 2 && scene.Observations == 4 && inv.CheckInProgress && inv.CompletedPasses == 0, "Retry waits for budget");
        inv.AdvanceFreshnessCheck(one);
        Check(scene.Discoveries == 3 && scene.WholeDiscoveries == 1 && scene.Observations == 5 && inv.CheckInProgress && Refused(() => inv.PinAfterPass(pad, 0)), "Stepped retry mid-pass");
        inv.AdvanceFreshnessCheck(one); inv.AdvanceFreshnessCheck(one);
        Check(!inv.IsStale && !inv.CheckInProgress && scene.Observations == 6 && inv.CompletedPasses == 1 && inv.PinAfterPass(pad, 0) != null, "Completed retry pins");
    }

    static void StaleNoticePromisesOnlyWhatPinRefuses() {
        var scene = new Scene(); var box = new Box { X = 7 }; scene.Objects["p"] = new List<object> { box };
        scene.Observations = () => new[] { Obs(box, "p", "Culler", "Board", true, box.Position, ops: "Fixed placement") };
        var inv = new SceneInventory(scene);
        Check(Refused(() => inv.Pin(null)), "Unscanned refuses Pin");
        inv.Refresh(); Check(inv.Pin(inv.Entries.Single()) != null, "Refreshed pins regardless of definitions");
        box.X = 8; inv.CheckFreshness(); Check(inv.IsStale && Refused(() => inv.Pin(inv.Entries.Single())), "Stale refuses Pin");
    }

    static void EditFeedbackNamesEveryRefusal() {
        var inv = BoxScene(out var scene, out var box);
        var patch = MovePatch(); var log = new List<string>(); var calls = 0;
        var feedback = new EditFeedback { Describe = text => { log.Add(text); return text; } };
        Func<InspectedTarget, Outcome> move = inspection => { calls++; return new PatchEngine(scene).Apply(patch, "pack", new Dictionary<string, InspectedTarget> { ["move"] = inspection }).Outcomes["move"]; };

        box.X = 8;
        Check(!feedback.Run("placement", "Placement", null, inv, inv.Entries.Single(), move) && calls == 0 && box.X == 8 && feedback.Place == "placement" && !String.IsNullOrEmpty(feedback.Result) && log.Single() == feedback.Result, "Stale refused");
        inv.Refresh(); log.Clear();
        Check(!feedback.Run("binding", "Track binding", "pending", inv, inv.Entries.Single(), move) && calls == 0 && feedback.Place == "binding" && !String.IsNullOrEmpty(feedback.Result) && log.Single() == feedback.Result, "Pending refused");
        log.Clear();
        Check(!feedback.Run("placement", "Placement", null, null, null, move) && calls == 0 && !String.IsNullOrEmpty(feedback.Result) && log.Single() == feedback.Result, "Missing refused");
        log.Clear();
        Check(!feedback.Run("placement", "Placement", null, inv, inv.Entries.Single(), _ => throw new InvalidOperationException("injected")) && !String.IsNullOrEmpty(feedback.Result) && log.Single() == feedback.Result, "Exception logged");
        log.Clear(); scene.FailApply = true;
        Check(!feedback.Run("placement", "Placement", null, inv, inv.Entries.Single(), move) && calls == 1 && feedback.Recovery?.Kind == FailureKind.Restored && log.Single() == feedback.Result, "Undone failure");
        scene.FailApply = false; log.Clear(); inv.Refresh();
        feedback.Refuse("binding", "Track binding", "enter a segment ID");
        Check(feedback.Place == "binding" && !String.IsNullOrEmpty(feedback.Result) && log.Single() == feedback.Result, "Direct refusal logged");
        log.Clear();
        Check(feedback.Run("placement", "Placement", null, inv, inv.Entries.Single(), move) && box.X == 12 && !String.IsNullOrEmpty(feedback.Result) && log.Single() == feedback.Result, "Completed logged");
    }

    static void SteppedFreshness() {
        var one = new Func<bool>(() => false);
        Stepped Scene(out SceneInventory inv, int steps = 0) {
            var s = new Stepped(); foreach (var path in new[] { "A", "B", "C" }) s.Objects.Add(Thing(new object(), path));
            inv = new SceneInventory(s); inv.Refresh(); s.Starts = s.Units = s.Ended = 0;
            for (var i = 0; i < steps; i++) inv.AdvanceFreshnessCheck(one);
            return s;
        }
        void Drain(SceneInventory inv) { for (var i = 0; i < 20 && inv.CheckInProgress; i++) inv.AdvanceFreshnessCheck(one); }

        var stepped = Scene(out var checkedInv, 1); var snapshot = checkedInv.Entries;
        Check(stepped.Units == 1 && checkedInv.CheckInProgress && !checkedInv.IsStale, "Single unit");
        var budget = 2; checkedInv.AdvanceFreshnessCheck(() => budget-- > 0); Check(stepped.Units == 4 && checkedInv.CheckInProgress, "Budgeted");
        Drain(checkedInv); Check(stepped.Starts == 1 && stepped.Ended == 1 && !checkedInv.CheckInProgress && !checkedInv.IsStale && ReferenceEquals(snapshot, checkedInv.Entries), "Completed pass");
        checkedInv.AdvanceFreshnessCheck(one); Check(stepped.Starts == 2 && checkedInv.CheckInProgress, "Starts next pass");
        checkedInv.CancelFreshnessCheck(); Check(stepped.Ended == 2 && !checkedInv.CheckInProgress && !checkedInv.IsStale, "Cancel pass");

        stepped = Scene(out checkedInv, 2);
        var inspected = checkedInv.Entries[2]; stepped.Objects[2] = Changed(stepped.Objects[2]);
        Check(!checkedInv.IsStale, "Unreached change"); Drain(checkedInv);
        Check(checkedInv.IsStale && !checkedInv.CheckInProgress && stepped.Ended == 1 && ReferenceEquals(checkedInv.Entries[2], inspected) && inspected.Active, "Ahead change");
        var units = stepped.Units; checkedInv.AdvanceFreshnessCheck(() => true); Check(stepped.Units == units && checkedInv.IsStale, "Stale stops scan");
        checkedInv.Refresh(); Check(!checkedInv.IsStale && !checkedInv.Entries[2].Active, "Refresh updates");

        stepped = Scene(out checkedInv, 4); stepped.Objects[0] = Changed(stepped.Objects[0]);
        Check(checkedInv.CheckInProgress && Refused(() => checkedInv.Pin(checkedInv.Entries[2])) && checkedInv.IsStale, "Pin catches behind change");

        stepped = Scene(out checkedInv, 4); stepped.Objects[0] = Changed(stepped.Objects[0]);
        Drain(checkedInv); Check(!checkedInv.IsStale, "Behind change missed on current pass");
        for (var i = 0; i < 20 && !checkedInv.IsStale; i++) checkedInv.AdvanceFreshnessCheck(one); Check(checkedInv.IsStale && stepped.Starts == 2, "Next pass catches behind change");

        stepped = Scene(out checkedInv, 4);
        Check(checkedInv.Pin(checkedInv.Entries[1]) != null && checkedInv.CheckInProgress && !checkedInv.IsStale, "Mid-pass Pin");

        foreach (Action<Stepped> mutate in new Action<Stepped>[] {
            s => s.Objects.Add(Thing(new object(), "D")), s => s.Objects.RemoveAt(2),
            s => s.Objects[1] = Thing(new object(), "B"), s => s.Objects.Add(s.Objects[0]),
            s => s.BeforeObservation = i => { if (i == 2) s.Maps = new[] { "another-map" }; },
            s => s.BeforeObservation = i => { if (i == 1) throw new Exception("injected"); },
        }) {
            stepped = Scene(out checkedInv, 1); mutate(stepped); checkedInv.AdvanceFreshnessCheck(() => true);
            Check(checkedInv.IsStale && !checkedInv.CheckInProgress && stepped.Ended == 1, "Pass mutation/failure");
        }

        stepped = Scene(out checkedInv); stepped.Maps = new[] { "another-map" }; checkedInv.AdvanceFreshnessCheck(one); Check(checkedInv.IsStale && stepped.Units == 0, "Map change");
        stepped = Scene(out checkedInv); checkedInv.AdvanceFreshnessCheck(() => throw new Exception("injected")); Check(checkedInv.IsStale && stepped.Ended == 1, "Budget failure");

        stepped = Scene(out checkedInv, 4); stepped.Objects.RemoveAt(2); checkedInv.Refresh();
        Check(stepped.Ended == 2 && !checkedInv.CheckInProgress && !checkedInv.IsStale && checkedInv.Entries.Count == 2, "Refresh ends pass");
        var starts = stepped.Starts; CompletePass(checkedInv); Check(stepped.Starts == starts + 1 && !checkedInv.IsStale, "Fresh pass after refresh");

        stepped = Scene(out checkedInv, 1); stepped.BeforeObservation = _ => throw new Exception("injected");
        Check(Refused(() => { try { checkedInv.Refresh(); } catch (Exception e) { throw new InvalidOperationException(e.Message); } }) && !checkedInv.CheckInProgress, "Failed refresh ends pass");

        var plain = Fixture(); plain.Objects.Add(Thing(new object(), "A")); plain.Objects.Add(Thing(new object(), "B"));
        var plainInv = new SceneInventory(plain); plainInv.Refresh(); plainInv.AdvanceFreshnessCheck(one);
        Check(plainInv.CheckInProgress && !plainInv.IsStale, "Plain scene stepped");
        plain.Objects[1] = Changed(plain.Objects[1]); plainInv.AdvanceFreshnessCheck(() => true); Check(plainInv.IsStale, "Plain scene detects change");
    }

    static void RefreshPresentation(FakeInspectionScene fixture, SceneInventory inventory, SceneObservation original) {
        var presentation = new InventoryPresentationState(); var selected = original;
        Check(presentation.Observe(inventory, selected, "board") && !presentation.Observe(inventory, selected, "board"), "Observe once");
        fixture.Objects[0] = Obs(original.Handle, original.Identity.Path, original.Identity.Component, original.Family, original.Active, original.Position, original.Bindings.ToArray(), original.Dependencies.ToArray(), original.Problems.ToArray(), original.Operations);
        inventory.Refresh(); selected = InventoryPresentationState.CurrentSelection(inventory, selected);
        Check(presentation.Observe(inventory, selected, "board") && ReferenceEquals(selected, inventory.Entries[0]), "Refresh replaces selection");

        var refreshed = selected; if (InventoryPresentationState.CanSelect(inventory, original)) selected = original;
        Check(ReferenceEquals(selected, refreshed) && InventoryPresentationState.CanSelect(inventory, refreshed) && inventory.Pin(refreshed) != null && Refused(() => inventory.Pin(original)), "Old observation rejected");
        Check(presentation.Observe(inventory, null, "board") && presentation.Observe(inventory, null, "marker") && !presentation.Observe(inventory, null, "marker"), "Filter invalidation");
        inventory.Refresh(); Check(presentation.Observe(inventory, null, "marker"), "Refresh invalidates");

        var current = inventory.Entries[0];
        fixture.Objects[0] = Obs(null, original.Identity.Path, original.Identity.Component, original.Family, original.Active, original.Position, original.Bindings.ToArray(), original.Dependencies.ToArray(), original.Problems.ToArray(), original.Operations);
        inventory.CheckFreshness();
        Check(inventory.IsStale && InventoryPresentationState.CanSelect(inventory, current) && Refused(() => inventory.Pin(current)), "Stale allows select, blocks Pin");
        inventory.Refresh(); Check(InventoryPresentationState.CurrentSelection(inventory, current) == null, "Replaced handle dropped");
        fixture.Objects[0] = original; inventory.Refresh();
    }

    static void ProblemsFilterLimitsTheOutliner() {
        var fixture = Fixture();
        fixture.Objects.AddRange(new[] {
            Obs(null, "World/Board", "Component", "Location sign", true, null),
            Obs(null, "World/Sign", "Component", "Generic track marker", true, null, problems: new[] { "Broken binding" }, displayName: "Added Alpha"),
            Obs(null, "World/Post", "Component", "Generic track marker", true, null, problems: new[] { "Segment missing" }, displayName: "Added Zulu"),
            Obs(null, "World/Bridges/Ela", "Component", "Bridge", true, null),
        });
        var inv = new SceneInventory(fixture); inv.Refresh();
        Func<SceneObservation, bool> changed = e => e.Identity.Path == "World/Board" || e.Identity.Path == "World/Post";
        string[] Paths(string search, OutlinerFilter filter) => InventoryPresentationState.Rows(inv, search, filter, changed).Select(e => e.Identity.Path).ToArray();
        Check(Paths("", OutlinerFilter.Problems).SequenceEqual(new[] { "World/Sign", "World/Post" })
            && Paths("", OutlinerFilter.Changed).SequenceEqual(new[] { "World/Board", "World/Post" })
            && Paths("", OutlinerFilter.All).SequenceEqual(new[] { "World/Board", "World/Sign", "World/Post", "World/Bridges/Ela" })
            && Paths("post", OutlinerFilter.Problems).SequenceEqual(new[] { "World/Post" })
            && Paths("board", OutlinerFilter.Problems).Length == 0 && Paths("alpha", OutlinerFilter.Changed).Length == 0
            && Paths("marker", OutlinerFilter.All).Length == 0 && Paths("segment missing", OutlinerFilter.All).Length == 0
            && Paths("Added Alpha", OutlinerFilter.All).SequenceEqual(new[] { "World/Sign" })
            && Paths("World/Post", OutlinerFilter.All).SequenceEqual(new[] { "World/Post" })
            && inv.Entries.Count == 4 && !inv.IsStale
            && InventoryPresentationState.Rows(null, "", OutlinerFilter.Problems, changed).Count == 0
            && InventoryPresentationState.Rows(inv, "", OutlinerFilter.Changed, null).Count == 0, "Filters and search");

        var switched = Fixture();
        switched.Objects.AddRange(new[] {
            Obs(null, "World/On", "Component", "Generic track marker", true, null, enabled: null),
            Obs(null, "World/Off", "Component", "Generic track marker", false, null, enabled: null),
            Obs(null, "World/Parent off", "Component", "Generic track marker", false, null, enabled: true),
            Obs(null, "World/Own off", "Component", "Generic track marker", false, null, enabled: false),
        });
        var flags = new SceneInventory(switched); flags.Refresh();
        Check(InventoryPresentationState.Rows(flags, "", OutlinerFilter.Disabled, null).Select(e => e.Identity.Path).SequenceEqual(new[] { "World/Off", "World/Own off" })
            && flags.Entries[0].Enabled && !flags.Entries[1].Enabled && flags.Entries[2].Enabled && !flags.Entries[2].Active
            && Obs(null, "World/X", "Component", "Generic track marker", false, null, enabled: true).Difference(Obs(null, "World/X", "Component", "Generic track marker", false, null, enabled: false)) == "identity", "Disabled filter");

        var checkedScene = Fixture(); checkedScene.Checks = new List<string?> { SceneObjectRules.RuntimeObject, SceneObjectRules.RuntimeObject, SceneObjectRules.MapLabel };
        var checkedInv = new SceneInventory(checkedScene); checkedInv.Refresh();
        Check(checkedInv.CheckedCount == 3 && checkedInv.UnlistedReasons.Count == 3 && checkedInv.UnlistedReasons.Count(r => r == SceneObjectRules.RuntimeObject) == 2 && checkedInv.UnlistedReasons.Contains(SceneObjectRules.MapLabel), "UnlistedReasons");
        var listedScene = Fixture(); listedScene.Checks = new List<string?> { SceneObjectRules.RuntimeObject, null };
        var listedInv = new SceneInventory(listedScene); listedInv.Refresh();
        Check(listedInv.CheckedCount == 2 && listedInv.UnlistedReasons.SequenceEqual(new[] { SceneObjectRules.RuntimeObject })
            && InventoryPresentationState.EmptyListReason(listedInv) == null, "A listed row counts as checked but gives no exclusion reason");

        var every = new[] { "Marker broken binding: Track segment Sgone (missing)", "Missing script in inspected hierarchy", "Lower broken binding: missing segment S9", "Inspection unavailable: no graph" };
        Check(BindingRules.Problems(true, every, Array.Empty<string>()).SequenceEqual(every) && BindingRules.Problems(false, every, Array.Empty<string>()).Count == 0
            && BindingRules.Problems(false, every, null).Count == 0 && BindingRules.Problems(false, every, new[] { every[0] }).SequenceEqual(new[] { every[0] })
            && BindingRules.Problems(true, null, null).Count == 0, "BindingRules.Problems");
        Check(SerializedActivity.Enabled(true, false, false) && !SerializedActivity.Enabled(false, false, false) && SerializedActivity.Enabled(true, true, true)
            && SerializedActivity.Enabled(true, true, false) && SerializedActivity.Enabled(false, true, false) && !SerializedActivity.Enabled(false, true, true), "SerializedActivity.Enabled");

        var p = new InventoryPresentationState();
        Check(p.Observe(inv, null, "", OutlinerFilter.All, "1") && !p.Observe(inv, null, "", OutlinerFilter.All, "1")
            && p.Observe(inv, null, "", OutlinerFilter.Problems, "1") && !p.Observe(inv, null, "", OutlinerFilter.Problems, "1")
            && p.Observe(inv, null, "", OutlinerFilter.All, "1") && p.Observe(inv, null, "", OutlinerFilter.All, "2") && !p.Observe(inv, null, "", OutlinerFilter.All, "2"), "Presentation Observe");
    }

    static void RuntimeStateDoesNotMarkStale() {
        var bell = new object();
        SceneObservation Bell(bool on, string dep = "Component Crossing Bell [Audio.IntegerLoopingPlayer]", bool active = true) =>
            Obs(bell, "World/Crossing Bell", "Audio.IntegerLoopingPlayer", "Crossing bell", active, null, deps: new[] { dep }, runtime: new[] { "Crossing Bell [Audio.IntegerLoopingPlayer] enabled=" + on });
        var fixture = Fixture(); fixture.Objects.Add(Bell(true)); var inv = new SceneInventory(fixture); inv.Refresh();
        var inspected = inv.Entries.Single(); Check(inspected.RuntimeState.Single() == "Crossing Bell [Audio.IntegerLoopingPlayer] enabled=True", "RuntimeState");
        fixture.Objects[0] = Bell(false); inv.CheckFreshness(); Check(!inv.IsStale && inspected.Matches(fixture.Objects[0]) && inv.Pin(inspected) != null, "Runtime toggle fresh");
        inv.AdvanceFreshnessCheck(() => true); Check(!inv.IsStale, "Stepped runtime toggle fresh");
        fixture.Objects[0] = Bell(false, "Component Crossing Bell [Audio.OtherPlayer]"); inv.CheckFreshness(); Check(inv.IsStale, "Dep change stale");
        inv.Refresh(); fixture.Objects[0] = Bell(false, "Component Crossing Bell [Audio.OtherPlayer]", active: false); inv.CheckFreshness(); Check(inv.IsStale, "Activity change stale");
    }

    static void RuntimeReferencesAreNotSerializedSceneState() {
        foreach (var (field, writableInstance, notSerialized, isPublic, serializeField, serialized) in new[] {
            ("public", true, false, true, false, true),
            ("private with SerializeField", true, false, false, true, true),
            ("private", true, false, false, false, false),
            ("public NonSerialized", true, true, true, false, false),
            ("public readonly, const or static", false, false, true, false, false),
            ("static with SerializeField", false, false, false, true, false)
        }) Check(ReferenceScan.IsSerialized(writableInstance, notSerialized, isPublic, serializeField) == serialized, "Serialized field: " + field);
        Check(new ReferenceField("f", true, () => null).Serialized && !new ReferenceField("f", true, () => null, false).Serialized
            && ReferenceField.ForOwner("f", true, o => null).Serialized && !ReferenceField.ForOwner("f", true, o => null, false).Serialized, "Serialized flag");
        var bell = new object();
        SceneObservation Bell(params string[] runtime) => Obs(bell, "World/Bell", "Audio.Player", "Crossing bell", true, null, deps: new[] { "Referenced by Crossing [Controller].bell" }, runtime: runtime);
        var fixture = Fixture(); fixture.Objects.Add(Bell()); var inv = new SceneInventory(fixture); inv.Refresh();
        fixture.Objects[0] = Bell("Referenced at runtime by Audio Manager [Audio.Culler].active"); inv.CheckFreshness(); Check(!inv.IsStale, "Runtime ref fresh");
        fixture.Objects[0] = Bell("Runtime object World/Bell/AS07 [UnityEngine.AudioSource]", "Runtime object World/Bell/AS07 [UnityEngine.AudioLowPassFilter]"); inv.CheckFreshness(); Check(!inv.IsStale, "Pooled child fresh");
        fixture.Objects[0] = Obs(bell, "World/Bell", "Audio.Player", "Crossing bell", true, null); inv.CheckFreshness(); Check(inv.IsStale, "Removed serialized ref stale");
    }

    static void AnEditScansTheSceneTwice() {
        var inv = BoxScene(out var scene, out var box);
        var scans = 0; var innerObs = scene.Observations;
        scene.Observations = () => { scans++; return innerObs(); };
        var patch = MovePatch();
        scans = 0; Check(new PatchEngine(scene).Apply(patch, "pack", new Dictionary<string, InspectedTarget> { ["move"] = inv.PinForEdit(inv.Entries.Single()) }).Outcomes["move"].Applied && box.X == 12 && scans == 2, "PinForEdit scans 2");
        inv.Refresh(); scans = 0; Check(new PatchEngine(scene).Apply(patch, "pack", new Dictionary<string, InspectedTarget> { ["move"] = inv.Pin(inv.Entries.Single()) }).Outcomes["move"].Applied && scans == 3, "Pin scans 3");
        inv.Refresh(); box.X = 12; var mutations = scene.MutationCalls; var token = inv.PinForEdit(inv.Entries.Single());
        scene.BeforeCapture = () => box.Position[1] = 99;
        var blocked = new PatchEngine(scene).Apply(MovePatch(120), "pack", new Dictionary<string, InspectedTarget> { ["move"] = token });
        scene.BeforeCapture = null; Check(!blocked.Outcomes["move"].Applied && scene.MutationCalls == mutations, "Guard blocks mid-edit change");
    }

    static void AnEditAfterASteppedPassBlocksForOneScan() {
        var inv = BoxScene(out var scene, out var box);
        var scans = 0; var innerObs = scene.Observations; scene.Observations = () => { scans++; return innerObs(); };
        var passes = inv.CompletedPasses;
        Check(Refused(() => inv.PinAfterPass(inv.Entries.Single(), passes)), "Refuses before pass");
        CompletePass(inv); Check(inv.CompletedPasses == passes + 1 && !inv.IsStale, "Pass completes");
        scans = 0; Check(new PatchEngine(scene).Apply(MovePatch(), "pack", new Dictionary<string, InspectedTarget> { ["move"] = inv.PinAfterPass(inv.Entries.Single(), passes) }).Outcomes["move"].Applied && box.X == 12 && scans == 1, "Guard scans once");

        inv.Refresh(); passes = inv.CompletedPasses; box.Position[2] = 50; CompletePass(inv);
        Check(inv.IsStale && Refused(() => inv.PinAfterPass(inv.Entries.Single(), passes)), "Stale pass refuses PinAfterPass");

        inv.Refresh(); passes = inv.CompletedPasses; var mutations = scene.MutationCalls; CompletePass(inv);
        var token = inv.PinAfterPass(inv.Entries.Single(), passes); scene.BeforeCapture = () => box.Position[1] = 99;
        var blocked = new PatchEngine(scene).Apply(MovePatch(130), "pack", new Dictionary<string, InspectedTarget> { ["move"] = token });
        scene.BeforeCapture = null; Check(!blocked.Outcomes["move"].Applied && scene.MutationCalls == mutations, "Guard blocks post-pass change");
    }

    static void OriginRoundingDoesNotMarkStale() {
        var post = new object();
        SceneObservation Post(double x, params string[] bindings) => Obs(post, "World/Mile Posts/T-60", "Helpers.MilePost", "Milepost", true, new[] { x, 633.25, 441.5 }, bindings.Length == 0 ? new[] { "Marker segment=S1; end=A; distance=10" } : bindings);
        var fixture = Fixture(); fixture.Objects.Add(Post(25692.9766)); var inv = new SceneInventory(fixture); inv.Refresh();
        fixture.Objects[0] = Post(25692.9785); inv.CheckFreshness(); Check(!inv.IsStale && inv.Pin(inv.Entries.Single()) != null, "Rounding fresh");
        inv.AdvanceFreshnessCheck(() => true); Check(!inv.IsStale, "Stepped rounding fresh");
        fixture.Objects[0] = Post(25693.0766); inv.CheckFreshness(); Check(inv.IsStale && (inv.StaleReason ?? "").Contains("T-60"), "10cm move stale");
        inv.Refresh(); fixture.Objects[0] = Post(25693.0766, "Marker segment=S2; end=A; distance=10"); inv.AdvanceFreshnessCheck(() => true);
        Check(inv.IsStale && !String.IsNullOrEmpty(inv.StaleReason), "Binding change stale");
    }

    sealed class TargetedScene : SceneTargetHandler, IInspectionScene {
        public readonly Scene Inner = new Scene(); public int Discoveries, Observations;
        public override IEnumerable<string> MapIds => Inner.MapIds;
        public IEnumerable<SceneObservation> Discover() { Discoveries++; return Inner.Discover(); }
        public IEnumerable<SceneObservation> DiscoverInSteps() => Discover();
        public SceneObservation Observe(object handle, TargetIdentity identity) { Observations++; return Inner.Discover().FirstOrDefault(o => ReferenceEquals(o.Handle, handle)); }
        public IEnumerable<SceneObservation> ObserveRelated(object handle, TargetIdentity identity) => null;
        public bool Present(object handle) => false;
        public IEnumerable<string?> CheckedObjects() => Array.Empty<string?>();
        public object? HolderOf(object handle) => null;
        public override Capability Capability => Inner.Capability;
        public override IReadOnlyList<object> Resolve(TargetIdentity identity) => Inner.Resolve(identity);
        public override void Preflight(object target) => Inner.Preflight(target);
        public override object Capture(object target) => Inner.Capture(target);
        public override ObjectState Read(object target) => Inner.Read(target);
        public override void Apply(object target, ObjectState state) => Inner.Apply(target, state);
        public override bool Restore(object target, object snapshot) => Inner.Restore(target, snapshot);
    }

    static void TheGuardObservesOnlyTheTarget() {
        var scene = new TargetedScene(); var box = new Box { X = 7 }; scene.Inner.Objects["p"] = new List<object> { box };
        scene.Inner.Observations = () => new[] { Obs(box, "p", "Culler", "Board", true, box.Position, ops: "Fixed placement") };
        var inv = new SceneInventory(scene); inv.Refresh(); var passes = inv.CompletedPasses; CompletePass(inv);
        scene.Discoveries = 0; scene.Observations = 0;
        Check(new PatchEngine(scene).Apply(MovePatch(), "pack", new Dictionary<string, InspectedTarget> { ["move"] = inv.PinAfterPass(inv.Entries.Single(), passes) }).Outcomes["move"].Applied && box.X == 12 && scene.Discoveries == 0 && scene.Observations == 1, "Targeted guard");
        var before = inv.Entries.Single(); var after = inv.Reobserve(before);
        Check(after != null && !ReferenceEquals(after, before) && ReferenceEquals(inv.Entries.Single(), after) && after.Position[0] == 12 && scene.Discoveries == 0 && !inv.IsStale, "Reobserve");
        inv.CheckFreshness(); Check(!inv.IsStale, "Reobserved agrees");
        passes = inv.CompletedPasses; var mutations = scene.Inner.MutationCalls; CompletePass(inv);
        var token = inv.PinAfterPass(inv.Entries.Single(), passes); scene.Inner.BeforeCapture = () => box.Position[1] = 99;
        var blocked = new PatchEngine(scene).Apply(MovePatch(130), "pack", new Dictionary<string, InspectedTarget> { ["move"] = token });
        scene.Inner.BeforeCapture = null; Check(!blocked.Outcomes["move"].Applied && scene.Inner.MutationCalls == mutations && inv.Reobserve(before) == null, "Targeted guard blocks change");
    }

    static void AnObjectOutsideTheMovingOriginDoesNotMarkStale() {
        var offset = new double[3]; var moved = new double[] { 10, 0, 20 }; var kept = new double[] { 5, 0, 5 };
        object board = new object(), marker = new object(); var scene = new Scene();
        scene.Observations = () => new[] { Obs(board, "World/board", "Component", "Family", true, MapOrigin.Position(moved, offset, true)), Obs(marker, "Setups/marker", "Component", "Family", true, MapOrigin.Position(kept, offset, false)) };
        var inv = new SceneInventory(scene); inv.Refresh();
        Check(inv.Entries[0].Position.SequenceEqual(new double[] { 10, 0, 20 }) && inv.Entries[1].Position.SequenceEqual(new double[] { 5, 0, 5 }), "Initial origin positions");
        moved[0] -= 1500; offset[0] -= 1500; moved[2] += 500; offset[2] += 500;
        inv.CheckFreshness(); Check(!inv.IsStale, "Origin shift fresh"); CompletePass(inv); Check(!inv.IsStale && inv.CompletedPasses == 1, "Stepped origin shift fresh");
        kept[0] += 1; inv.CheckFreshness(); Check(inv.IsStale && (inv.StaleReason ?? "").Contains("Setups/marker"), "Unshifted move stale");
        inv.Refresh(); moved[2] += 1; inv.CheckFreshness(); Check(inv.IsStale && (inv.StaleReason ?? "").Contains("World/board"), "Shifted move stale");
        var refused = false; try { MapOrigin.Position(moved, new double[2], true); } catch (ArgumentException) { refused = true; }
        Check(refused, "Invalid offset throws");
    }

    static void APlacementOutsideTheMovingOriginKeepsItsMapPosition() {
        var scene = new double[] { 4174.06, 528.62, 5327.77 }; var offset = new double[] { -4500, 0, -5500 }; var map = new double[] { 1000, 500, 2000 };
        Check(MapOrigin.Position(scene, offset, false).SequenceEqual(scene) && MapOrigin.ScenePosition(scene, offset, false).SequenceEqual(scene)
            && MapOrigin.ScenePosition(map, offset, true).SequenceEqual(new double[] { -3500, 500, -3500 })
            && MapOrigin.Position(MapOrigin.ScenePosition(map, offset, true), offset, true).SequenceEqual(map), "MapOrigin round-trip");
        var refused = false; try { MapOrigin.ScenePosition(map, new double[2], true); } catch (ArgumentException) { refused = true; }
        Check(refused, "Invalid offset write throws");
        var change = new double[] { -1500, 0, 500 }; var moved = offset.Select((v, i) => v + change[i]).ToArray();
        var before = MapOrigin.MarkPosition(scene, offset); var shifted = before.Select((v, i) => v + change[i]).ToArray();
        Check(before.Select((v, i) => Math.Abs(v - new double[] { -325.94, 528.62, -172.23 }[i])).Max() < 1e-9
            && shifted.Select((v, i) => Math.Abs(v - MapOrigin.MarkPosition(scene, moved)[i])).Max() < 1e-9
            && MapOrigin.ScenePosition(scene, moved, false).SequenceEqual(scene)
            && MapOrigin.MarkPosition(map, offset).SequenceEqual(MapOrigin.ScenePosition(map, offset, true))
            && MapOrigin.MarkPosition(map, moved).SequenceEqual(MapOrigin.ScenePosition(map, moved, true)), "MarkPosition");
    }

    static void RecordedPositionsKeepTheirCoordinates() {
        var sign = new[] { 25692.9765625, 633.4856, 441.8125 }; var shiftedSign = new[] { 40192.9765625, 633.4856, 9941.8125 }; var starter = new[] { 4174.06, 528.62, 5327.77 };
        foreach (var (map, scenePos, offset, moves) in new[] { (sign, sign, new double[3], true), (sign, shiftedSign, new[] { 14500d, 0, 9500 }, true), (starter, starter, new[] { -4500d, 0, -5500 }, false) })
            Check(MapOrigin.Position(scenePos, offset, moves).SequenceEqual(map) && MapOrigin.ScenePosition(map, offset, moves).SequenceEqual(scenePos), "Recorded coords");
    }

    static void FocusLandsOnTheObject() {
        var board = new double[] { 5306.8, 529.95, 5737.6 };
        Check(FocusTarget.Point("Location sign", board, Array.Empty<double[]>(), out var refusal).SequenceEqual(board) && refusal == null, "FocusTarget.Point");
    }

    static void CullerDrivenActivityDoesNotMarkStale() {
        var on = new[] { true, true, true }; var culled = new[] { false, true, false }; var signal = new object(); var scene = new Scene();
        scene.Observations = () => new[] { Obs(signal, "Crossing/Signal 1/Signal 1", "Lamp", "Crossing light", SerializedActivity.Of(on.Select((a, i) => new KeyValuePair<bool, bool>(a, culled[i]))), null, runtime: new[] { "Culled object active=" + on[1] }) };
        var inv = new SceneInventory(scene); inv.Refresh(); Check(inv.Entries[0].Active, "Culled active");
        on[1] = false; inv.CheckFreshness(); Check(!inv.IsStale, "Culler toggle fresh");
        CompletePass(inv); Check(!inv.IsStale && inv.CompletedPasses == 1, "Stepped culler fresh");
        inv.Refresh(); Check(inv.Entries[0].Active && inv.Entries[0].RuntimeState.Single() == "Culled object active=False", "Refresh keeps serialized active");
        on[1] = true; on[0] = false; inv.CheckFreshness(); Check(inv.IsStale && !String.IsNullOrEmpty(inv.StaleReason), "Signal off stale");
        on[0] = true; inv.Refresh(); on[2] = false; inv.CheckFreshness(); Check(inv.IsStale && !String.IsNullOrEmpty(inv.StaleReason), "Ancestor off stale");
        Check(SerializedActivity.Of(Array.Empty<KeyValuePair<bool, bool>>()), "Empty chain active");
    }

    sealed class RelatedScene : FakeInspectionScene {
        public List<SceneObservation> All = new List<SceneObservation>(); public Func<object, IEnumerable<SceneObservation>> Related; public int Discoveries;
        public override IEnumerable<SceneObservation> Discover() { Discoveries++; return All.ToArray(); }
        public override SceneObservation Observe(object handle, TargetIdentity identity) => All.FirstOrDefault(o => ReferenceEquals(o.Handle, handle));
        public override IEnumerable<SceneObservation> ObserveRelated(object handle, TargetIdentity identity) => Related(handle);
        public override bool Present(object handle) => All.Any(o => ReferenceEquals(o.Handle, handle));
    }

    static void AnOwnEditTakesItsRelatedObservations() {
        object crossing = new object(), bell = new object(), other = new object(), span = new object();
        SceneObservation Of(object handle, string path, string binding) => Obs(handle, path, "Component", "Family", true, null, bindings: new[] { binding });
        var scene = new RelatedScene(); scene.All.AddRange(new[] { Of(crossing, "crossing", "detection spans"), Of(bell, "crossing/bell", "detection spans"), Of(other, "other", "none") });
        scene.Related = _ => scene.All.Where(o => !ReferenceEquals(o.Handle, other)).ToArray();
        var inv = new SceneInventory(scene); inv.Refresh(); var unrelated = inv.Entries[2];

        scene.All[0] = Of(crossing, "crossing", "selected tracks"); scene.All[1] = Of(bell, "crossing/bell", "selected tracks"); scene.All.Add(Of(span, "owned/span", "span"));
        var discoveries = scene.Discoveries; var updated = inv.ReobserveRelated(inv.Entries[0]);
        Check(updated != null && updated.Bindings[0] == "selected tracks" && inv.Entries.Count == 4 && inv.Entries.Any(e => ReferenceEquals(e, unrelated)) && scene.Discoveries == discoveries, "Related add");
        inv.CheckFreshness(); Check(!inv.IsStale, "Fresh after add"); CompletePass(inv); Check(!inv.IsStale, "Stepped fresh after add");

        scene.All.RemoveAt(3); scene.All[0] = Of(crossing, "crossing", "detection spans"); scene.All[1] = Of(bell, "crossing/bell", "detection spans");
        updated = inv.ReobserveRelated(updated);
        Check(updated != null && inv.Entries.Count == 3 && inv.Entries.Any(e => ReferenceEquals(e, unrelated)), "Related remove");
        inv.CheckFreshness(); Check(!inv.IsStale, "Fresh after remove");

        scene.All[2] = Of(other, "other", "changed"); inv.ReobserveRelated(updated); inv.CheckFreshness();
        Check(inv.IsStale && (inv.StaleReason ?? "").Contains("other") && inv.ReobserveRelated(Of(crossing, "crossing", "x")) == null, "Unrelated change detected");

        var targeted = new TargetedScene(); var box = new Box { X = 7 };
        targeted.Inner.Observations = () => new[] { Obs(box, "p", "Culler", "Board", true, box.Position, ops: "Fixed placement") };
        var single = new SceneInventory(targeted); single.Refresh(); box.X = 9;
        Check(single.ReobserveRelated(single.Entries.Single())?.Position[0] == 9, "Single-object fallback");
    }

    static void AComparedSnapshotPinsWithoutAScan() {
        var scene = new TargetedScene(); var box = new Box { X = 7 }; scene.Inner.Objects["p"] = new List<object> { box };
        scene.Inner.Observations = () => new[] { Obs(box, "p", "Culler", "Board", true, box.Position, ops: "Fixed placement") };
        var inv = new SceneInventory(scene); inv.Refresh(); scene.Discoveries = 0; scene.Observations = 0;
        Check(new PatchEngine(scene).Apply(MovePatch(), "pack", new Dictionary<string, InspectedTarget> { ["move"] = inv.PinCompared(inv.Entries.Single()) }).Outcomes["move"].Applied && box.X == 12 && scene.Discoveries == 0 && scene.Observations >= 1, "PinCompared skips discovery");

        var token = inv.PinCompared(inv.Reobserve(inv.Entries.Single())); var mutations = scene.Inner.MutationCalls;
        scene.Inner.BeforeCapture = () => box.Position[1] = 99;
        var blocked = new PatchEngine(scene).Apply(MovePatch(130), "pack", new Dictionary<string, InspectedTarget> { ["move"] = token });
        scene.Inner.BeforeCapture = null; Check(!blocked.Outcomes["move"].Applied && scene.Inner.MutationCalls == mutations, "PinCompared guard");

        inv.Refresh(); var passes = inv.CompletedPasses; CompletePass(inv); scene.Observations = 0;
        inv.PinAfterPass(inv.Entries.Single(), passes, true).Validate(scene, inv.Entries.Single().Identity, box);
        Check(scene.Observations == 1, "Validate observes once");
        box.Position[2] = 50; Check(Refused(() => inv.PinAfterPass(inv.Entries.Single(), passes, true).Validate(scene, inv.Entries.Single().Identity, box)), "Validate refuses change");
        inv.CheckFreshness(); Check(inv.IsStale && Refused(() => inv.PinCompared(inv.Entries.Single())), "Stale refuses PinCompared");
    }

    static void BindingProblemsFollowTheGame() {
        Check(BindingRules.Need("Generic", true, false) == BindingNeed.Required && BindingRules.Need("Crossing", false, false) == BindingNeed.Required
            && BindingRules.Need("Generic", false, true) == BindingNeed.ReadAnyway && BindingRules.Need("Crossing", true, true) == BindingNeed.ReadAnyway
            && BindingRules.Need("Generic", false, false) == BindingNeed.Optional && BindingRules.Need("PassengerStop", false, false) == BindingNeed.Optional
            && BindingRules.Need("Flare", false, false) == BindingNeed.Never
            && !BindingRules.Listed("Signal", false, false) && !BindingRules.Listed("Generic", true, false) && !BindingRules.Listed("Generic", false, true)
            && BindingRules.Listed("Generic", false, false) && BindingRules.Listed("Crossing", false, false)
            && SceneFamilies.OfMarker("Generic", false) == "Generic track marker" && SceneFamilies.OfMarker("Crossing", true) == "Crossing pad marker" && SceneFamilies.OfMarker("Generic", true) == "Crossing pad marker", "Binding Need/Listed/Family");
        foreach (var other in new[] { "Signal", "Crossing", "Flare", "PassengerStop" }) Check(SceneFamilies.OfMarker(other, false) == null, "Unclaimed " + other);

        foreach (var (need, enabled, seg, resolves, expectProblem) in new (BindingNeed, bool, string, bool?, bool)[] {
            (BindingNeed.Never, false, "", false, false), (BindingNeed.Optional, false, "Sgone", false, false), (BindingNeed.Required, false, "", false, false),
            (BindingNeed.Required, true, "", false, true), (BindingNeed.Required, true, " ", false, true), (BindingNeed.Required, true, "Sgone", false, true), (BindingNeed.Required, true, "S1", true, false),
            (BindingNeed.ReadAnyway, true, "", false, true), (BindingNeed.ReadAnyway, false, "", false, true), (BindingNeed.ReadAnyway, true, "Sgone", false, true), (BindingNeed.ReadAnyway, false, "Sgone", false, true), (BindingNeed.ReadAnyway, true, "S1", true, false), (BindingNeed.ReadAnyway, false, "S1", true, false),
            (BindingNeed.Optional, true, "", false, false), (BindingNeed.Optional, true, "Sgone", false, true), (BindingNeed.Never, true, "", false, false), (BindingNeed.Never, true, "Sgone", false, false), (BindingNeed.Optional, true, "S1", null, false),
        }) Check((BindingRules.Problem(need, enabled, "Marker", seg, resolves) != null) == expectProblem, "Problem " + need);

        Check(BindingRules.Unknown(BindingNeed.Never, false, "Marker", "S1", null, "no graph") == null && BindingRules.Unknown(BindingNeed.Optional, true, "Marker", "S1", null, "no graph") != null
            && BindingRules.Unknown(BindingNeed.Optional, true, "Marker", "", false, "no graph") == null && BindingRules.Unknown(BindingNeed.Never, true, "Marker", "S1", null, "no graph") == null
            && BindingRules.Unknown(BindingNeed.ReadAnyway, false, "Marker", "S1", null, "no graph") != null, "Unknown");

        foreach (var (need, enabled, seg, resolves, follows, expectNote) in new (BindingNeed, bool, string, bool?, bool, bool)[] {
            (BindingNeed.Optional, true, "", false, false, true), (BindingNeed.Optional, false, "", false, true, true), (BindingNeed.Required, false, "", false, false, true),
            (BindingNeed.Optional, false, "Sgone", false, false, true), (BindingNeed.Required, true, "", false, false, false), (BindingNeed.Optional, true, "Sgone", false, false, false),
            (BindingNeed.Optional, true, "S1", true, true, false), (BindingNeed.Never, true, "", false, false, false), (BindingNeed.ReadAnyway, false, "", false, false, false),
        }) Check((BindingRules.Note(need, enabled, seg, resolves, follows) != null) == expectNote, "Note " + need);
    }

    static void InspectionOnlyObjectsAreNotProblems() {
        const string reason = "Not yet supported: Milepost";
        var fixture = Fixture();
        fixture.Objects.AddRange(new[] {
            Obs(null, "World/Sign", "Component", "Generic track marker", true, null, problems: new[] { "Marker broken binding: Track segment Sgone (missing)" }, ops: "Track binding"),
            Obs(null, "World/Post 1", "Component", "Milepost", true, null, problems: new[] { "Marker broken binding: missing segment S9" }, ops: reason, only: reason),
            Obs(null, "World/Board", "Component", "Location sign", true, null, ops: "Track binding", notes: new[] { "Direct-reference scan incomplete: 2 unreadable fields" }),
            Obs(null, "World/Span", "Component", "Track span", false, null, ops: "Not yet supported: Track span", only: "Not yet supported: Track span"),
            Obs(null, "World/Refused", "Component", "Generic track marker", true, null, ops: "Track binding"),
        });
        var inv = new SceneInventory(fixture); inv.Refresh();
        string[] Paths(OutlinerFilter f) => InventoryPresentationState.Rows(inv, "", f, null).Select(e => e.Identity.Path).ToArray();
        var post = inv.Entries.Single(e => e.Identity.Path == "World/Post 1");
        var board = inv.Entries.Single(e => e.Identity.Path == "World/Board");
        var refused = inv.Entries.Single(e => e.Identity.Path == "World/Refused");
        Check(Paths(OutlinerFilter.Disabled).SequenceEqual(new[] { "World/Span" }) && Paths(OutlinerFilter.All).Length == 5 && Paths(OutlinerFilter.Problems).SequenceEqual(new[] { "World/Sign" })
            && post.InspectionOnly == reason && post.Problems.Count == 0 && post.Notes.SequenceEqual(new[] { "Marker broken binding: missing segment S9" }) && ObjectLabels.RowMarkers(false, false, false) == ""
            && board.Problems.Count == 0 && board.Notes.Count == 1 && refused.InspectionOnly == null && refused.Problems.Count == 0, "Inspection-only notes and filters");

        foreach (var (line, isNote) in new (string, bool)[] {
            ("Direct-reference scan incomplete: 3 unreadable fields", true), ("Inspection unavailable: no graph", true),
            ("Marker binding validity unknown: no graph", true), ("Lower binding validity unknown: no graph", true),
            ("Construction segment validity unknown: no graph", true), ("Missing script in inspected hierarchy", true),
            ("Marker broken binding: Track segment Sgone (missing)", false), ("Marker has an empty segment binding", false),
            ("Lower broken binding: missing segment S9", false), ("Missing circuit 0 island", false),
            ("Construction segment S4 no longer exists. On the Connections tab, select the segments of the bridge's track and click Set.", false),
            ("Missing construction-scenery target", false), (null, false),
        }) Check(BindingRules.IsNote(line) == isNote, "IsNote: " + line);

        var twin = new object(); SceneObservation Twin(string b) => Obs(twin, "CTC/Module/BC-E/BC-E", "Track.TrackSpan", "Track span", true, null, bindings: new[] { b }, ops: reason, only: reason);
        var twins = Fixture(); twins.Objects.Add(Twin("Span ID=A")); twins.Objects.Add(Twin("Span ID=B"));
        var doubled = new SceneInventory(twins); doubled.Refresh();
        var first = doubled.Entries[0]; var second = doubled.Entries[1];
        Check(InventoryPresentationState.CanSelect(doubled, first) && InventoryPresentationState.CanSelect(doubled, second) && ReferenceEquals(InventoryPresentationState.CurrentSelection(doubled, first), first) && ReferenceEquals(InventoryPresentationState.CurrentSelection(doubled, second), second), "Twin select");
        twins.Objects[0] = Twin("Span ID=A"); twins.Objects[1] = Twin("Span ID=B"); doubled.Refresh();
        Check(ReferenceEquals(InventoryPresentationState.CurrentSelection(doubled, second), doubled.Entries[1]) && ReferenceEquals(InventoryPresentationState.CurrentSelection(doubled, first), doubled.Entries[0]), "Twin refresh");
        Check(Obs(null, "World/X", "Component", "Milepost", true, null, ops: reason, only: reason).Difference(Obs(null, "World/X", "Component", "Milepost", true, null, ops: "other", only: "other")) == "supported edits"
            && Obs(null, "World/X", "Component", "Generic track marker", true, null, notes: new[] { "a" }).Difference(Obs(null, "World/X", "Component", "Generic track marker", true, null, notes: new[] { "b" })) != null, "Difference");
    }

    // A mod object's state before the mod already holds its own marker ID, so an unchanged value must not read as a change.
    static void ChangesListOnlyValuesThatDiffer() {
        var track = new TrackLocation("S377", "a", 7.5116);
        var segments = ConstructionSegments.Of(new[] { "Sa", "Sb" });
        var starter = new StarterSetting("Yard", MarkerBinding.At(track), false);
        var before = new ObjectState(null, true, MarkerBinding.At(track), null, starter)
            .WithMarkerId("SP_M71pboj")
            .WithPadLength(4)
            .WithSegments(segments);
        var cases = new (string Name, ObjectState State, int Lines)[] {
            ("same marker ID", new ObjectState(null, null).WithMarkerId("SP_M71pboj"), 0),
            ("other marker ID", new ObjectState(null, null).WithMarkerId("SP_Other"), 1),
            ("same activity", new ObjectState(null, true), 0),
            ("other activity", new ObjectState(null, false), 1),
            ("same binding", new ObjectState(null, null, MarkerBinding.At(new TrackLocation("S377", "a", 7.5118))), 0),
            ("other binding", new ObjectState(null, null, MarkerBinding.Detached), 1),
            ("same pad length", new ObjectState(null, null).WithPadLength(4), 0),
            ("other pad length", new ObjectState(null, null).WithPadLength(6), 1),
            ("same segments", new ObjectState(null, null).WithSegments(ConstructionSegments.Of(new[] { "Sb", "Sa" })), 0),
            ("other segments", new ObjectState(null, null).WithSegments(ConstructionSegments.Detached), 1),
            ("same starter", new ObjectState(null, null, null, null, new StarterSetting("Yard", MarkerBinding.At(track), false)), 0),
            ("other starter track", new ObjectState(null, null, null, null, new StarterSetting("Yard", MarkerBinding.Detached, null)), 1),
            ("other starter wreck", new ObjectState(null, null, null, null, new StarterSetting("Yard", null, true)), 1),
        };
        foreach (var (name, state, lines) in cases) {
            var shown = PatchEditingSession.ChangeLines(state, before).Count;
            Check(shown == lines, $"Changes tab, {name}: {shown} lines, expected {lines}");
        }
        var unknownBefore = PatchEditingSession.ChangeLines(new ObjectState(null, null).WithMarkerId("SP_M71pboj"), null).Count;
        Check(unknownBefore == 1, "Changes tab, unknown value before the mod: the set value is listed");
    }

    static void ChangesReadOneLinePerSetting() {
        var before = new ObjectState(new Placement(new[] { 10.0, 2, 3 }, new[] { 0.0, 0, 0, 1 }), true, MarkerBinding.At(new TrackLocation("S377", "a", 7.5116)));
        var rebound = MarkerBinding.At(new TrackLocation("Srrh", "b", 3));
        Check(PatchEditingSession.ChangeLines(new ObjectState(new Placement(new[] { 12.5, 2, 3 }, new[] { 0.0, 0, 0, 1 }), null), before).Count == 1
            && PatchEditingSession.ChangeLines(new ObjectState(new Placement(new[] { 10.0, 2, 3 }, new[] { 0.0, 0.7071, 0, 0.7071 }), null), before).Count == 1
            && PatchEditingSession.ChangeLines(new ObjectState(null, false), before).Count == 1
            && PatchEditingSession.ChangeLines(new ObjectState(null, null, MarkerBinding.At(new TrackLocation("Srrh", "b", 3))), before).Count == 1
            && PatchEditingSession.ChangeLines(new ObjectState(null, null, MarkerBinding.Detached), before).Count == 1
            && PatchEditingSession.ChangeLines(new ObjectState(null, false, rebound), before).Count == 2
            && PatchEditingSession.ChangeLines(new ObjectState(null, null), before).Count == 0
            && PatchEditingSession.ChangeLines(null, before).Count == 0, "ChangeLines counts");

        var sign = new object();
        SceneObservation Marker(double x, bool active, object handle = null) => Obs(handle ?? sign, "World/Sign", "Marker", "Generic track marker", active, new[] { x, 2, 3 }, ops: "Track binding");
        var reasons = new[] { InspectedTarget.Changed(Marker(1, true), Marker(5, true)), InspectedTarget.Changed(Marker(1, true), Marker(1, false)), InspectedTarget.Changed(Marker(1, true), null), InspectedTarget.Changed(Marker(1, true), Marker(1, true, new object())) };
        Check(reasons.All(r => !String.IsNullOrEmpty(r)) && reasons.Distinct().Count() == 4, "InspectedTarget.Changed");
    }

    static void AutoFitSizesTheOutlinerToMostNames() {
        float Fit(IEnumerable<float> widths, float window) => InventoryPresentationState.FitWidth(widths, 40, window, 140, 320, 6);
        var many = Enumerable.Range(1, 100).Select(i => (float)i).ToList(); many[99] = 900;
        var wide = Enumerable.Range(1, 100).Select(i => 200f + i).ToList();
        Check(Fit(new float[] { 60, 80, 100 }, 1000) == 140 && Fit(new float[] { 60, 80, 170 }, 1000) == 210
            && Fit(many, 1000) == 140 && Fit(wide, 1000) == 335 && Fit(wide, 600) == 240
            && Fit(wide, 500) == 174 && Fit(wide, 400) == 140 && Fit(Array.Empty<float>(), 1000) == 140, "FitWidth");
    }

    static void FeedbackLifecycleAndScope() {
        var log = new List<string>();
        var feedback = new EditFeedback { Describe = text => { log.Add(text); return text; } };
        string Line(EditFeedback.Message m) => m.Source + ": " + m.Text;
        Check(feedback.Messages.Count == 0, "Starts empty");
        feedback.Follow("Terrain output", "complete", StatusTone.Plain); Check(feedback.Messages.Select(Line).SequenceEqual(new[] { "Terrain output: complete" }), "Standalone follow-up");
        feedback.Report("Placement", "placed", StatusTone.Plain); Check(feedback.Messages.Select(Line).SequenceEqual(new[] { "Placement: placed" }), "Result replaces follow-up");
        feedback.Report("Activity", "enabled", StatusTone.Plain); feedback.Follow("Terrain output", "outstanding", StatusTone.Plain); feedback.Follow("Terrain output", "complete", StatusTone.Plain);
        Check(feedback.Messages.Select(Line).SequenceEqual(new[] { "Terrain output: complete", "Activity: enabled" }) && feedback.Messages.Count(m => m.FollowUp) == 1 && log.Count == 5 && feedback.Result == "complete", "Latest follow-up above result");
        feedback.Report("Activity", "disabled", StatusTone.Plain); Check(feedback.Messages.Select(Line).SequenceEqual(new[] { "Activity: disabled" }), "New result clears follow-up");

        log.Clear(); feedback.Clear();
        feedback.Refuse("Track binding", "Track binding", "enter a segment ID");
        Check(feedback.Messages.Count == 1 && feedback.Messages[0].Source == "Track binding" && !String.IsNullOrEmpty(feedback.Messages[0].Text), "Source kept");
        feedback.Report("Placement", "done", StatusTone.Plain); Check(feedback.Place == "Placement" && feedback.Result == "done" && feedback.Messages.Count == 1 && log.Count == 2, "Newest shown and logged");

        log.Clear(); feedback.Clear();
        feedback.Refuse("Placement", "Placement", "stale"); feedback.Refuse("Placement", "Placement", "stale");
        Check(feedback.Messages.Count == 1 && log.Count == 2, "Duplicate refusal collapses");
        feedback.Refuse("Placement", "Placement", "bad"); feedback.Report("Placement", "done", StatusTone.Plain);
        Check(feedback.Messages.Select(m => m.Text).SequenceEqual(new[] { "done" }), "Success replaces refusal");

        feedback.GeneralPlaces.Add("Modification");
        object board = new object(), sign = new object();
        feedback.Inspecting(board); feedback.View("object/0"); feedback.Report("Activity", "disabled", StatusTone.Plain); Check(!feedback.Messages[0].General, "Tab-scoped");
        feedback.View("changes/0"); Check(feedback.Messages.Count == 0, "Tab switch clears");
        feedback.Report("Modification", "removed", StatusTone.Plain); Check(feedback.Messages[0].General, "General flag");
        feedback.View("placement/0"); feedback.View("placement/2"); feedback.View("object/0"); Check(feedback.Result == "removed", "General survives switches");
        feedback.Follow("Terrain output", "complete", StatusTone.Plain); feedback.View("connections/0"); Check(feedback.Messages.Count == 1 && feedback.Result == "removed", "Tab follow-up clears");
        feedback.Report("Activity", "enabled", StatusTone.Plain); Check(feedback.Messages.Count == 1 && feedback.Result == "enabled", "New result replaces general");
        feedback.Report("Modification", "rechecked", StatusTone.Plain); feedback.HistoryMoved(); Check(feedback.Messages.Count == 0, "History clears general");
        feedback.Report("Modification", "rechecked", StatusTone.Plain); feedback.Inspecting(sign); Check(feedback.Messages.Count == 0, "New object clears general");

        feedback.View("placement/0"); feedback.Report("Placement", "done", StatusTone.Plain); feedback.View("placement/0"); Check(feedback.Messages.Count == 1, "Same view retains");
        feedback.View("placement/2"); Check(feedback.Messages.Count == 0 && feedback.Result == "", "Mode switch clears");
        feedback.Report("Snap", "done", StatusTone.Plain); feedback.View("object"); Check(feedback.Messages.Count == 0, "Tab switch clears");
        feedback.Report("Activity", "done", StatusTone.Plain); feedback.Follow("Terrain output", "done", StatusTone.Plain); feedback.HistoryMoved(); Check(feedback.Messages.Count == 0 && feedback.Result == "", "History clears");

        feedback.Refuse("Track binding", "Set", "missing"); Check(feedback.Messages.Count == 1 && !String.IsNullOrEmpty(feedback.Result), "Refusal visible");
        feedback.ChoiceStarted(); Check(feedback.Messages.Count == 0, "ChoiceStarted clears");
        feedback.Released(); feedback.Refuse("Activity", "Enable", "closed"); feedback.ChoiceStarted(); Check(feedback.Messages.Count == 1, "Kept survives ChoiceStarted");
        feedback.Clear(); feedback.Report("Crossing coverage", "open", StatusTone.Plain); feedback.Withdraw("Crossing coverage", "open"); Check(feedback.Messages.Count == 0, "Withdraw removes");

        log.Clear();
        feedback.Inspecting(board); feedback.Refuse("placement", "Placement", "Target must resolve uniquely");
        var shown = feedback.Result; feedback.Inspecting(board);
        Check(feedback.Place == "placement" && !String.IsNullOrEmpty(shown) && feedback.Result == shown, "Same object retains");
        feedback.Inspecting(null); Check(feedback.Result == shown, "Null keeps result");
        feedback.Inspecting(sign); Check(feedback.Place == null && feedback.Result == "" && log.Count == 1, "New object clears without log");
        feedback.Report("modification", "done", StatusTone.Plain); feedback.Inspecting(sign); Check(feedback.Result == "done", "New object stays");
        feedback.Inspecting(board); Check(feedback.Result == "", "Returning does not restore old result");
    }

    static void MatchesAgreesWithFingerprint() {
        var handle = new object();
        var refTarget = new TargetIdentity("scene", "World/Owner", "Comp", "struct", "pad1") { MarkerId = "M1", MapPosition = new[] { 10.25, 20.5 } };
        var refTargetSame = new TargetIdentity("scene", "World/Owner", "Comp", "struct", "pad1") { MarkerId = "M1", MapPosition = new[] { 10.25, 20.5 } };
        var refTargetDiff = new TargetIdentity("scene", "World/Owner", "Comp", "struct", "pad1") { MarkerId = "M2", MapPosition = new[] { 10.25, 20.5 } };
        var loc = new TrackLocation("S1", "a", 12.5);
        SceneObservation Make(
            string scene = "scene", string path = "World/Obj", string comp = "Comp", string structure = "struct",
            string family = "Scene object", string groupPath = "World/Group", bool separatePart = false, bool active = true,
            double? padLength = 4.5, double[] rot = null, string[] bindings = null, string[] deps = null,
            string[] problems = null, string ops = "Ops", string[] notes = null, string only = null, string[] info = null,
            string markerId = "MK1", ReferenceStatus markerIdStatus = ReferenceStatus.Observed, TrackLocation markerLoc = null,
            ReferenceStatus markerLocStatus = ReferenceStatus.Observed, double? segLen = 50.0,
            ObservedReference[] conn = null, ObservedReference[] depRefs = null, HierarchyReference[] hier = null,
            ObservedReference[] cov = null, InspectionProblem[] probDetails = null,
            string[] runtime = null, bool? enabled = null, string storage = "Logs", InteractiveBindings interactive = null,
            IndustryStorage industry = null, GroundMaskHolders mask = null, bool noMask = false, string groupMove = null) =>
            new SceneObservation(handle, new TargetIdentity(scene, path, comp, structure), family, active,
                new[] { 1.0, 2.0, 3.0 }, rot ?? new[] { 0.0, 0.0, 0.0, 1.0 },
                bindings ?? new[] { "b1" }, deps ?? new[] { "d1" }, problems ?? Array.Empty<string>(), ops,
                new SceneObservationDetails {
                    GroupPath = groupPath, SeparatePart = separatePart, PadLength = padLength,
                    Notes = notes ?? new[] { "n1" }, InspectionOnly = only, Information = info ?? new[] { "i1" },
                    MarkerId = markerId, MarkerIdStatus = markerIdStatus, MarkerLocation = markerLoc ?? loc,
                    MarkerLocationStatus = markerLocStatus, MarkerSegmentLength = segLen,
                    ConnectionReferences = conn ?? new[] { ObservedReference.ForLocation("Conn", loc, ReferenceStatus.Observed) },
                    DependencyReferences = depRefs ?? new[] { ObservedReference.ForTarget("Dep", refTarget, ReferenceStatus.Observed) },
                    HierarchyDependencies = hier ?? new[] { new HierarchyReference(refTarget, "Component ", "", null, "") },
                    CoverageReferences = cov ?? new[] { ObservedReference.ForId("Span", ReferenceKind.Span, "SP1", ReferenceStatus.Observed) },
                    ProblemDetails = probDetails ?? new[] { new InspectionProblem("P1", InspectionProblemKind.MarkerBinding, readsWhenDisabled: true) },
                    RuntimeState = runtime ?? new[] { "r1" }, Enabled = enabled ?? true, Storage = storage,
                    Interactive = interactive ?? Interactive(),
                    IndustryStorage = industry ?? Industry(),
                    GroundMask = noMask ? null : mask ?? Mask(), GroupMoveRefusal = groupMove
                });
        static IndustryStorage Industry(string industryId = "industry-1", string load = "logs", bool linked = true, bool logPond = true, int pondsBelow = 1, int piles = 2) =>
            new IndustryStorage(linked ? new StorageLink(industryId, load) : null, logPond, pondsBelow, piles);
        static GroundMaskHolders Mask(bool self = false, string[] names = null, bool flattens = true, bool parts = true, bool group = false) =>
            new GroundMaskHolders(self, names ?? new[] { "A", "B" }, flattens, parts, group);
        static InteractiveBindings Interactive(InteractiveBinding toggle = null, InteractiveBinding saved = null, InteractiveBinding name = null,
            int savedBelow = 1, int togglesBelow = 2, bool reversed = false) {
            var owned = new[] { toggle ?? new ToggleBinding(ToggleKind.DoorToggle, "door-1"), saved ?? new SavedStatesBinding("saves-1"), name ?? new NameTextBinding("Sylva") };
            return new InteractiveBindings(reversed ? owned.Reverse() : owned, savedBelow, togglesBelow);
        }

        var baseline = Make();
        var variants = new (string Name, SceneObservation Candidate, bool ExpectMatch)[] {
            ("identical copy", Make(depRefs: new[] { ObservedReference.ForTarget("Dep", refTargetSame, ReferenceStatus.Observed) }, hier: new[] { new HierarchyReference(refTargetSame, "Component ", "", null, "") }), true),
            ("excluded RuntimeState/Enabled/Storage", Make(runtime: new[] { "r2" }, enabled: false, storage: "Coal"), true),
            ("scene", Make(scene: "other"), false),
            ("path", Make(path: "World/Other"), false),
            ("component", Make(comp: "Other"), false),
            ("structure", Make(structure: "other"), false),
            ("family", Make(family: "Other"), false),
            ("groupPath", Make(groupPath: null), false),
            ("separatePart", Make(separatePart: true), false),
            ("active", Make(active: false), false),
            ("padLength", Make(padLength: 5.0), false),
            ("rotation", Make(rot: new[] { 0.0, 1.0, 0.0, 0.0 }), false),
            ("bindings", Make(bindings: new[] { "b2" }), false),
            ("dependencies", Make(deps: new[] { "d2" }), false),
            ("operations", Make(ops: "Other"), false),
            ("notes", Make(notes: new[] { "n2" }), false),
            ("inspectionOnly", Make(only: "Read only"), false),
            ("information", Make(info: new[] { "i2" }), false),
            ("markerId", Make(markerId: "MK2"), false),
            ("markerIdStatus", Make(markerIdStatus: ReferenceStatus.Ambiguous), false),
            ("markerLocation", Make(markerLoc: new TrackLocation("S2", "a", 12.5)), false),
            ("markerLocationStatus", Make(markerLocStatus: ReferenceStatus.Missing), false),
            ("markerSegmentLength", Make(segLen: 60.0), false),
            ("connectionReferences", Make(conn: new[] { ObservedReference.ForLocation("Conn", new TrackLocation("S1", "b", 12.5), ReferenceStatus.Observed) }), false),
            ("dependencyReferences target key", Make(depRefs: new[] { ObservedReference.ForTarget("Dep", refTargetDiff, ReferenceStatus.Observed) }), false),
            ("hierarchyDependencies target key", Make(hier: new[] { new HierarchyReference(refTargetDiff, "Component ", "", null, "") }), false),
            ("coverageReferences", Make(cov: new[] { ObservedReference.ForId("Span", ReferenceKind.Span, "SP2", ReferenceStatus.Observed) }), false),
            ("problemKind", Make(probDetails: new[] { new InspectionProblem("P1", InspectionProblemKind.SpanBinding) }), false),
            ("equivalent interactive bindings", Make(interactive: Interactive(toggle: new ToggleBinding(ToggleKind.DoorToggle, "door-1"))), true),
            ("toggle key", Make(interactive: Interactive(toggle: new ToggleBinding(ToggleKind.DoorToggle, "door-2"))), false),
            ("toggle kind", Make(interactive: Interactive(toggle: new ToggleBinding(ToggleKind.LanternSwitch, "door-1"))), false),
            ("saved states ID", Make(interactive: Interactive(saved: new SavedStatesBinding("saves-2"))), false),
            ("saved states without ID", Make(interactive: Interactive(saved: new SavedStatesBinding(null))), false),
            ("name text", Make(interactive: Interactive(name: new NameTextBinding("Bryson"))), false),
            ("saved states below count", Make(interactive: Interactive(savedBelow: 2)), false),
            ("toggles below count", Make(interactive: Interactive(togglesBelow: 3)), false),
            ("interactive binding order", Make(interactive: Interactive(reversed: true)), false),
            ("no interactive bindings", Make(interactive: InteractiveBindings.None), false),
            ("equivalent storage and ground mask facts", Make(industry: Industry(), mask: Mask(names: new[] { "A", "B" })), true),
            ("storage industry", Make(industry: Industry(industryId: "industry-2")), false),
            ("storage load", Make(industry: Industry(load: "coal")), false),
            ("storage link", Make(industry: Industry(linked: false)), false),
            ("log pond", Make(industry: Industry(logPond: false)), false),
            ("log ponds below count", Make(industry: Industry(pondsBelow: 2)), false),
            ("storage piles count", Make(industry: Industry(piles: 3)), false),
            ("no industry storage", Make(industry: IndustryStorage.None), false),
            ("ground mask holders that render alike", Make(mask: Mask(names: new[] { "A, B" })), false),
            ("ground mask holder order", Make(mask: Mask(names: new[] { "B", "A" })), false),
            ("ground mask on the object itself", Make(mask: Mask(self: true)), false),
            ("ground mask flattening", Make(mask: Mask(flattens: false)), false),
            ("ground mask on a whole object", Make(mask: Mask(parts: false)), false),
            ("ground mask on the group root", Make(mask: Mask(group: true)), false),
            ("no ground mask", Make(noMask: true), false),
            ("group move refusal", Make(groupMove: "Station click spots hold the group."), false),
        };
        foreach (var (name, candidate, expect) in variants) {
            var fpAgree = baseline.Fingerprint == candidate.Fingerprint;
            var matches = baseline.Matches(candidate);
            Check(matches == expect && matches == fpAgree, "Matches/Fingerprint agreement: " + name);
        }
        Check(Mask().Dependency == Mask(names: new[] { "A, B" }).Dependency, "Holders A and B render like one holder A, B");
        var shownInteractive = new[] { "b1" }.Concat(Interactive().Lines).ToArray();
        var descriptions = new (string Name, SceneObservation Candidate, string Expected)[] {
            ("industry storage", Make(industry: Industry(load: "coal")), "industry storage"),
            ("no industry storage", Make(industry: IndustryStorage.None), "industry storage"),
            ("log pond", Make(industry: Industry(logPond: false)), "log pond"),
            ("log ponds below", Make(industry: Industry(pondsBelow: 2)), "log ponds below"),
            ("storage piles", Make(industry: Industry(piles: 3)), "storage piles"),
            ("ground mask holders that render alike", Make(mask: Mask(names: new[] { "A, B" })), "ground mask holders"),
            ("ground mask on this object", Make(mask: Mask(self: true)), "ground mask on this object"),
            ("ground mask flattening", Make(mask: Mask(flattens: false)), "ground mask flattening"),
            ("ground mask on a part", Make(mask: Mask(parts: false)), "ground mask on a part"),
            ("ground mask on the group root", Make(mask: Mask(group: true)), "ground mask on the group root"),
            ("no ground mask", Make(noMask: true), "ground mask"),
            ("group placement refusal", Make(groupMove: "Station click spots hold the group."), "group placement refusal"),
            ("interactive bindings shown as plain bindings", Make(bindings: shownInteractive, interactive: InteractiveBindings.None), "interactive bindings"),
            ("shown binding change", Make(bindings: new[] { "b2" }), "bindings: b1"),
            ("shown dependency change", Make(deps: new[] { "d2" }, mask: Mask(names: new[] { "B" })), "dependencies: d1"),
        };
        foreach (var (name, candidate, expected) in descriptions)
            Check(baseline.Difference(candidate) == expected, "Stale description: " + name + " gave " + baseline.Difference(candidate));
    }

    static void SteppedRefreshCommitsAtomically() {
        var stepped = new Stepped { Maps = new[] { "map" } };
        stepped.Objects.AddRange(new[] { Thing(new object(), "World/A"), Thing(new object(), "World/B") });
        var inv = new SceneInventory(stepped);
        inv.BeginSteppedRefresh();
        Check(inv.RefreshInProgress && inv.IsStale && inv.Entries.Count == 0, "Stepped refresh starts without committing");
        var done = inv.AdvanceRefresh(() => false);
        Check(!done && inv.RefreshInProgress && inv.IsStale && inv.Entries.Count == 0, "Partial step keeps prior state");
        while (!inv.AdvanceRefresh(() => false)) { }
        Check(!inv.RefreshInProgress && !inv.IsStale && inv.Entries.Count == 2 && inv.Entries[0].Identity.Path == "World/A" && inv.Entries[1].Identity.Path == "World/B", "Stepped refresh commits all entries");

        var committed = inv.Entries;
        stepped.Objects.Add(Thing(new object(), "World/C"));
        inv.BeginSteppedRefresh();
        inv.AdvanceRefresh(() => false);
        Check(inv.RefreshInProgress && ReferenceEquals(inv.Entries, committed), "New stepped refresh preserves prior snapshot until finish");
        inv.CancelRefresh();
        Check(!inv.RefreshInProgress && ReferenceEquals(inv.Entries, committed) && !inv.IsStale, "CancelRefresh leaves prior snapshot intact");

        inv.BeginSteppedRefresh();
        inv.FinishSteppedRefresh();
        Check(!inv.RefreshInProgress && inv.Entries.Count == 3 && !inv.IsStale, "FinishSteppedRefresh completes remaining steps");
    }

    static void OutlinerScrollResetsOnSearchAndViewChanges() {
        var exp = new OutlinerExpansion();
        var brysonPath = new[] { "cat/Station", "cat/Station/Bryson" };
        var placePath = new[] { "place/Bryson", "place/Bryson/Station" };
        var empty = Array.Empty<string>();

        var steps = new (string Label, string Search, string Selected, string[] Path, OutlinerFilter Filter, bool ByPlace, bool FinishScroll,
            bool ForceExpand, bool HasOpenPath, bool ScrollToSelection, bool ResetScroll)[] {
            ("initial open keeps scroll", "", null, empty, OutlinerFilter.All, false, false, false, false, false, false),
            ("entering search resets scroll", "Bryson", null, empty, OutlinerFilter.All, false, false, true, false, false, true),
            ("selecting within same search keeps scroll", "Bryson", "row/bryson", brysonPath, OutlinerFilter.All, false, false, true, false, false, false),
            ("clearing search with selection scrolls to selection", "", "row/bryson", brysonPath, OutlinerFilter.All, false, true, false, true, true, false),
            ("starting new search after selection resets scroll", "Gov Island", null, empty, OutlinerFilter.All, false, false, true, false, false, true),
            ("changing search term resets scroll", "Grade Crossing", null, empty, OutlinerFilter.All, false, false, true, false, false, true),
            ("selecting within new search keeps scroll", "Grade Crossing", "row/sig1", empty, OutlinerFilter.All, false, false, true, false, false, false),
            ("clearing inspection during search keeps search scroll", "Grade Crossing", null, empty, OutlinerFilter.All, false, false, true, false, false, false),
            ("clearing search with no selection resets scroll to top", "", null, empty, OutlinerFilter.All, false, false, false, false, false, true),
            ("same full list rebuild keeps scroll", "", null, empty, OutlinerFilter.All, false, false, false, false, false, false),
            ("switching filter with no selection resets scroll", "", null, empty, OutlinerFilter.Changed, false, false, false, false, false, true),
            ("switching back to All with selection scrolls to selection", "", "row/bryson", brysonPath, OutlinerFilter.All, false, true, false, true, true, false),
            ("switching to ByPlace with selection scrolls to selection", "", "row/bryson", placePath, OutlinerFilter.All, true, true, false, true, true, false),
            ("clearing inspection in full list keeps scroll", "", null, empty, OutlinerFilter.All, true, false, false, false, false, false),
            ("switching ByPlace back with no selection resets scroll", "", null, empty, OutlinerFilter.All, false, false, false, false, false, true),
        };
        foreach (var s in steps) {
            var r = exp.Update(s.Search, s.Selected, s.Path, s.Filter, s.ByPlace);
            Check(r.ForceExpand == s.ForceExpand
                && (r.OpenPath.Count != 0) == s.HasOpenPath
                && r.ScrollToSelection == s.ScrollToSelection
                && r.ResetScroll == s.ResetScroll,
                "OutlinerExpansion: " + s.Label);
            if (s.FinishScroll) exp.FinishScroll();
        }
    }
}
