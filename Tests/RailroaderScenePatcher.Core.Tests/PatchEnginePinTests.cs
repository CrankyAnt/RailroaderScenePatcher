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

static class PatchEnginePinTests {
    static readonly double[] IdentityRotation = { 0, 0, 0, 1 };
    static readonly double[] AtTen = { 10, 2, 3 };
    static readonly double[] AtTwenty = { 20, 2, 3 };
    static readonly double[] AtThirty = { 30, 2, 3 };
    static readonly string[] EmptyStrings = Array.Empty<string>();
    static readonly string[] MissingMap = { "other-map" };
    static readonly string[] PendingTile = { "tile" };
    static readonly string[] PatcherDeps = { LoadedMod.PatcherId };
    static readonly string[] RemainingB = { "remaining-from-b" };
    static readonly string[] FirstUnsafeRemaining = { "second-tracked-first-unsafe" };
    static readonly string[] SecondUnsafeRemaining = { "first-tracked-second-unsafe" };
    static readonly string[] EnvelopeKeys = { "old", "future" };
    static readonly string[] SharedKeys = { "first", "second" };
    static readonly string[] RemainingA = { "remaining-from-a" };
    static readonly string[] RemainingC = { "remaining-from-c" };

    sealed class PinScene : Scene {
        public bool ThrowOnRestore;
        public bool ThrowOnMapIds;
        public bool UsesPlan;
        public int PlanNullCalls;
        public int PlanValueCalls;
        public DependentOutput CurrentOutput = DependentOutput.None;
        public readonly Dictionary<object, DependentOutput> OutputOf = new();
        public Exception? NextCheckRelationshipFailure;

        public override IEnumerable<string> MapIds {
            get {
                if (ThrowOnMapIds) throw new InvalidOperationException("map context exploded");
                return base.MapIds;
            }
        }

        internal override bool UsesPlannedState => UsesPlan;

        public override void Plan(IReadOnlyDictionary<object, ObjectState> desired) {
            if (desired == null) PlanNullCalls++;
            else PlanValueCalls++;
        }

        public override DependentOutput Output(object target) => OutputOf.TryGetValue(target, out var output) ? output : CurrentOutput;

        public override bool Restore(object target, object snapshot) {
            if (ThrowOnRestore) throw new InvalidOperationException("restore exploded");
            return base.Restore(target, snapshot);
        }

        public override void CheckRelationships(object target, ObjectState state) {
            if (NextCheckRelationshipFailure != null) {
                var failure = NextCheckRelationshipFailure;
                NextCheckRelationshipFailure = null;
                throw failure;
            }
            base.CheckRelationships(target, state);
        }
    }

    sealed class TrackingModObjectScene : Scene, IModObjectScene {
        public readonly List<string> RemovedPaths = new List<string>();
        public readonly Dictionary<object, string> PathsByObject = new Dictionary<object, string>();
        public bool ThrowOnRemove;
        public int Builds;

        public object Build(TargetIdentity identity, object source, Placement placement, string markerId) {
            var box = new Box {
                Position = new[] { placement.Position[0] - Origin, placement.Position[1], placement.Position[2] },
                Rotation = (double[])placement.Rotation.Clone()
            };
            Objects[identity.Path] = new List<object> { box };
            PathsByObject[box] = identity.Path;
            Builds++;
            return box;
        }

        public void Remove(object modObject) {
            if (PathsByObject.TryGetValue(modObject, out var path)) RemovedPaths.Add(path);
            if (ThrowOnRemove) throw new InvalidOperationException("remove failed");
            if (path != null) Objects.Remove(path);
        }
    }

    sealed class PinMarkerWorld : FakeMarkerWorld {
        public int LocationWrites;

        public PinMarkerWorld() {
            Segments["S1"] = new List<double> { 100 };
            Segments["S2"] = new List<double> { 100 };
        }

        public FakeMarker AddMarker(string path, string id, string segment = "S1", double distance = 10) {
            var marker = new FakeMarker {
                Id = id,
                Segment = segment,
                End = "a",
                Distance = distance,
                Position = new[] { 1.0, 2.0, 3.0 },
                Rotation = new[] { 0.0, 0.0, 0.0, 1.0 }
            };
            Objects[path] = new List<object> { marker };
            Load(marker);
            return marker;
        }

        public override void AfterVerifiedState(object target) {
            LocationWrites++;
            base.AfterVerifiedState(target);
        }
    }

    static Box NewBox(double x) => new Box { Position = new[] { x, 2, 3 }, Rotation = (double[])IdentityRotation.Clone() };

    static string FixedMod(string id, string path, double x, string dependsOn = "[]", string extra = "") =>
        "\"" + id + "\":{\"target\":{\"scene\":\"s\",\"path\":\"" + path + "\",\"component\":\"c\"},"
        + "\"placement\":{\"mode\":\"fixed\",\"position\":[" + x + ",2,3],\"rotation\":[0,0,0,1]}"
        + extra + ",\"dependsOn\":" + dependsOn + "}";

    static string ModObjectJson(string id, string sourcePath, string targetPath, double x) =>
        "\"" + id + "\":{\"target\":{\"scene\":\"s\",\"path\":\"" + targetPath + "\",\"component\":\"c\"},"
        + "\"source\":{\"scene\":\"s\",\"path\":\"" + sourcePath + "\",\"component\":\"c\"},"
        + "\"placement\":{\"mode\":\"fixed\",\"position\":[" + x + ",2,3],\"rotation\":[0,0,0,1]},\"dependsOn\":[]}";

    internal static void Run() {
        ApplyDependsOnCycleRefusesWithoutLooping();
        RestoreThrowingAndBeforeReadFailureMarkIncompleteCleanup();
        InspectedApplyAndGuardMutationPreventStaleMutations();
        SceneCheckFailedUnplansAndReturnsError();
        ReenterReleasesReconstructedModObjectAndClearsEarlyMarkers();
        DroppedModObjectRemovalOrdersDeepestFirstHandlesDroppedSourceAndIsolatesFailure();
        OutputErrorPromotesAwaitingOutputToPermanentUnsafe();
        EarlyMarkerSafetyGuardsAndRuntimeDiscoverIndex();
        TypedUnsupportedVsInvalidDefinitionMatrixAndEditingBlock();
        EffectiveDesiredAndIneffectiveReasonOrderingAndSharedAdditions();
        CrossingBellMissingForwardsReportingGuidanceAcrossRetry();
        GuardReportingPreservesUnsafeFirstAndWithinGroupOrder();
        ReenterPreservesMastProvenanceWhileExplicitRemovalDropsIt();
        RepeatedEarlyMarkerCheckConfirmsWithoutReapplying();
        LegacyPrefixedDetectionAdditionCollidesWithReplacementMarkerId();
        ValidationOrderAndMetadataMatchBaseline();
        ClearedUnsafeGuardSlotIsReusedByNextUnsafeTarget();
        ClearedAwaitingGuardSlotIsReusedByNextAwaitingTarget();
        EarlyRenameAppliesBeforeLaterRenameCollidesWithDetectionAddition();
    }

    static void ApplyDependsOnCycleRefusesWithoutLooping() {
        var scene = new PinScene { Origin = 0 };
        var p = NewBox(1);
        var q = NewBox(2);
        var r = NewBox(3);
        scene.Objects["p"] = new List<object> { p };
        scene.Objects["q"] = new List<object> { q };
        scene.Objects["r"] = new List<object> { r };
        var engine = new PatchEngine(scene);
        var doc = Doc(
            FixedMod("self", "p", 50, "[\"self\"]"),
            FixedMod("a", "p", 60, "[\"b\"]"),
            FixedMod("b", "q", 70, "[\"a\"]"),
            FixedMod("good", "r", 80));
        var result = engine.Apply(doc, "pack");
        Assert(result.Error == null && result.Outcomes.Count == 4, "Cycle doc produces per-entry outcomes");
        Assert(!result.Outcomes["self"].Applied && result.Outcomes["self"].Cause == FailureCause.InvalidDefinition
            && result.Outcomes["self"].Failure == FailureKind.DependencyFailed, "Self-cycle fails via dependency");
        Assert(!result.Outcomes["a"].Applied && result.Outcomes["a"].Cause == FailureCause.InvalidDefinition, "Two-node cycle a fails");
        Assert(!result.Outcomes["b"].Applied && result.Outcomes["b"].Cause == FailureCause.InvalidDefinition, "Two-node cycle b fails");
        Assert(result.Outcomes["good"].Applied && r.X == 80 && p.X == 1 && q.X == 2, "Independent entry still applies beside cycle");
    }

    static void RestoreThrowingAndBeforeReadFailureMarkIncompleteCleanup() {
        var scene = new PinScene { Origin = 0, FailApply = true, ThrowOnRestore = true };
        var p = NewBox(4);
        scene.Objects["p"] = new List<object> { p };
        var engine = new PatchEngine(scene);
        var failed = engine.Apply(Doc(FixedMod("move", "p", 90)), "pack").Outcomes["move"];
        Assert(!failed.Applied && failed.Failure == FailureKind.IncompleteCleanup && failed.Remaining.Count > 0,
            "Restore throwing marks IncompleteCleanup with remaining state");
        scene.FailApply = false;
        scene.ThrowOnRestore = false;
        var blocked = engine.Apply(Doc(FixedMod("other", "p", 30)), "other").Outcomes["other"];
        Assert(!blocked.Applied && blocked.Failure == FailureKind.Blocked && p.X == 90,
            "Target stays blocked after throwing restore");

        var readFailScene = new PinScene { Origin = 0 };
        var q = NewBox(5);
        readFailScene.Objects["q"] = new List<object> { q };
        var readEngine = new PatchEngine(readFailScene);
        readEngine.Underlying(q);
        readFailScene.FailRead = true;
        var appliedDespiteRead = readEngine.Apply(Doc(FixedMod("move", "q", 40)), "pack").Outcomes["move"];
        Assert(appliedDespiteRead.Applied && q.X == 40, "Best-effort before-read failure does not block apply");

        readFailScene.FailApply = true;
        readFailScene.FailRestore = true;
        var unverified = readEngine.Apply(Doc(FixedMod("break", "q", 99)), "pack2").Outcomes["break"];
        Assert(!unverified.Applied && unverified.Failure == FailureKind.IncompleteCleanup && unverified.Remaining.Count == 1,
            "Failed restore after unreadable before-state still reports IncompleteCleanup honestly");
    }

    static void InspectedApplyAndGuardMutationPreventStaleMutations() {
        var scene = new PinScene { Origin = 0 };
        var p = NewBox(4);
        var q = NewBox(5);
        scene.Objects["p"] = new List<object> { p };
        scene.Objects["q"] = new List<object> { q };
        var pId = new TargetIdentity("s", "p", "c");
        var qId = new TargetIdentity("s", "q", "c");
        scene.Observations = () => new[] {
            new SceneObservation(p, pId, "Board", true, p.Position.ToArray(), p.Rotation.ToArray(), Array.Empty<ObservedBinding>(), EmptyStrings, EmptyStrings, "Fixed"),
            new SceneObservation(q, qId, "Board", true, q.Position.ToArray(), q.Rotation.ToArray(), Array.Empty<ObservedBinding>(), EmptyStrings, EmptyStrings, "Fixed")
        };
        var inventory = new SceneInventory(scene);
        inventory.Refresh();
        var pinnedP = inventory.Pin(inventory.Entries.Single(e => e.Identity.Path == "p"));
        var pinnedQ = inventory.Pin(inventory.Entries.Single(e => e.Identity.Path == "q"));

        var engine = new PatchEngine(scene);
        var missingPin = engine.Apply(Doc(FixedMod("move", "p", 40)), "pack", new Dictionary<string, InspectedTarget>());
        Assert(!missingPin.Outcomes["move"].Applied && missingPin.Outcomes["move"].Failure == FailureKind.Refused && p.X == 4,
            "3-arg Apply refuses entry missing from inspectedTargets without mutating");

        var replacedEngine = new PatchEngine(scene);
        var replacement = NewBox(4);
        scene.BeforeCapture = () => {
            scene.BeforeCapture = null!;
            scene.Objects["p"] = new List<object> { replacement };
        };
        var targetChanged = replacedEngine.Apply(Doc(FixedMod("move", "p", 40)), "pack", new Dictionary<string, InspectedTarget> { ["move"] = pinnedP });
        Assert(!targetChanged.Outcomes["move"].Applied && targetChanged.Outcomes["move"].Failure == FailureKind.Refused
            && p.X == 4 && replacement.X == 4, "GuardMutation refuses target replacement before mutation");

        var mapEngine = new PatchEngine(scene);
        scene.BeforeCapture = () => {
            scene.BeforeCapture = null!;
            scene.Maps = MissingMap;
        };
        var mapChanged = mapEngine.Apply(Doc(FixedMod("move", "q", 50)), "pack", new Dictionary<string, InspectedTarget> { ["move"] = pinnedQ });
        Assert(!mapChanged.Outcomes["move"].Applied && mapChanged.Outcomes["move"].Failure == FailureKind.Refused && q.X == 5,
            "GuardMutation refuses map context change before mutation");
    }

    static void SceneCheckFailedUnplansAndReturnsError() {
        var scene = new PinScene { Origin = 0, UsesPlan = true, ThrowOnMapIds = true };
        var engine = new PatchEngine(scene);
        var result = engine.Apply(Doc(FixedMod("move", "p", 20)), "pack");
        Assert(result.SceneCheckFailed && result.Error != null && scene.PlanNullCalls == 1,
            "Unexpected outer exception sets SceneCheckFailed and runs Unplan in finally");
    }

    static void ReenterReleasesReconstructedModObjectAndClearsEarlyMarkers() {
        var modScene = new TrackingModObjectScene { Origin = 0 };
        var source = NewBox(1);
        modScene.Objects["root/box"] = new List<object> { source };
        var engine = new PatchEngine(modScene);
        var modPath = ModObjects.Path("root/box", "pack", "mod-object-box");
        var doc = Doc(ModObjectJson("mod-object-box", "root/box", modPath, 40));

        var first = engine.Apply(doc, "pack");
        Assert(first.Outcomes["mod-object-box"].Applied && modScene.Builds == 1, "First apply builds mod object");
        var builtFirst = modScene.Objects[modPath][0];

        modScene.Objects.Remove(modPath);
        var reentry = engine.Reenter();
        Assert(reentry.Released == 1 && reentry.Retained == 0 && reentry.Failures.Count == 0,
            "Reenter releases missing built mod object");

        var second = engine.Apply(doc, "pack");
        Assert(second.Outcomes["mod-object-box"].Applied && modScene.Builds == 2
            && !ReferenceEquals(modScene.Objects[modPath][0], builtFirst),
            "Next apply rebuilds mod object after Reenter cleared builtObjects");

        var markerWorld = new PinMarkerWorld();
        markerWorld.AddMarker("World/Markers/M1", "M1");
        var markerScene = new TrackMarkerScene(markerWorld, Capability.Checked);
        var markerEngine = new PatchEngine(markerScene);
        var target = new TargetIdentity("s", "World/Markers/M1", TargetKeys.MarkerComponent, TrackMarkerScene.Structure);
        var markerDoc = Doc("\"bind\":{\"target\":{\"scene\":\"s\",\"path\":\"World/Markers/M1\",\"component\":\"Track.TrackMarker\",\"structure\":\"track-marker-v1\"},"
            + "\"relationships\":{\"trackMarker\":{\"segment\":\"S2\",\"end\":\"a\",\"distance\":15}},\"dependsOn\":[]}");

        var early = markerEngine.BeforeNativeCheck(markerDoc, "pack", target);
        Assert(early.Outcomes["bind"].Applied && markerWorld.LocationWrites == 1, "Early marker check applies once");
        var confirmed = markerEngine.Apply(markerDoc, "pack");
        Assert(confirmed.Outcomes["bind"].Applied && markerWorld.LocationWrites == 1, "Normal pass confirms early apply without re-applying");

        markerEngine.Reenter();
        var afterReenter = markerEngine.Apply(markerDoc, "pack");
        Assert(afterReenter.Outcomes["bind"].Applied && markerWorld.LocationWrites == 2,
            "Reenter clears earlyMarkers so next load applies normally");
    }

    static void DroppedModObjectRemovalOrdersDeepestFirstHandlesDroppedSourceAndIsolatesFailure() {
        var modScene = new TrackingModObjectScene { Origin = 0 };
        modScene.Objects["a"] = new List<object> { NewBox(1) };
        modScene.Objects["a/b/c"] = new List<object> { NewBox(2) };
        var engine = new PatchEngine(modScene);
        var shallowPath = ModObjects.Path("a", "pack", "mod-object-shallow");
        var deepPath = ModObjects.Path("a/b/c", "pack", "mod-object-deep");
        var twoMods = Doc(
            ModObjectJson("mod-object-shallow", "a", shallowPath, 10),
            ModObjectJson("mod-object-deep", "a/b/c", deepPath, 20));
        var initial = engine.Apply(twoMods, "pack");
        Assert(initial.Outcomes["mod-object-shallow"].Applied && initial.Outcomes["mod-object-deep"].Applied,
            "Both mod objects build");

        var dropBoth = engine.Apply(Doc(), "pack");
        Assert(dropBoth.Error == null && modScene.RemovedPaths.Count == 2
            && modScene.RemovedPaths[0] == deepPath && modScene.RemovedPaths[1] == shallowPath,
            "Dropped mod objects are removed deepest-path-first");

        modScene.RemovedPaths.Clear();
        engine.Apply(Doc(ModObjectJson("mod-object-shallow", "a", shallowPath, 10)), "pack");
        var sourceDroppedDoc = Doc(FixedMod("mod-object-shallow", "a", 55));
        var sourceDropped = engine.Apply(sourceDroppedDoc, "pack");
        Assert(sourceDropped.Outcomes["mod-object-shallow"].Applied
            && modScene.RemovedPaths.SequenceEqual(new[] { shallowPath }),
            "Dropping source member while keeping modification key removes old mod object");

        modScene.RemovedPaths.Clear();
        engine.Apply(Doc(ModObjectJson("mod-object-shallow", "a", shallowPath, 10)), "pack");
        modScene.ThrowOnRemove = true;
        var isolated = engine.Apply(Doc(FixedMod("other", "a", 77)), "pack");
        Assert(isolated.Error == null && isolated.Outcomes["other"].Applied,
            "Remove throwing during dropped mod object cleanup does not abort Apply");
    }

    static void OutputErrorPromotesAwaitingOutputToPermanentUnsafe() {
        var scene = new PinScene { Origin = 0, FailApply = true };
        var p = NewBox(4);
        scene.Objects["p"] = new List<object> { p };
        scene.CurrentOutput = new DependentOutput(EmptyStrings, PendingTile, null);
        var engine = new PatchEngine(scene);
        var restoredPending = engine.Apply(Doc(FixedMod("move", "p", 50)), "pack").Outcomes["move"];
        Assert(restoredPending.Failure == FailureKind.AwaitingOutput && engine.IsUnsafe(p),
            "Restored target awaiting output starts unsafe");

        scene.CurrentOutput = new DependentOutput(EmptyStrings, EmptyStrings, "terrain rebuild failed");
        Assert(engine.IsUnsafe(p), "Output error keeps target unsafe and promotes to permanent unsafe");

        scene.CurrentOutput = DependentOutput.None;
        Assert(engine.IsUnsafe(p), "Promoted target remains unsafe even after output later clears");
    }

    static void EarlyMarkerSafetyGuardsAndRuntimeDiscoverIndex() {
        var world = new PinMarkerWorld();
        var m1 = world.AddMarker("World/Markers/M1", "M1");
        var m2 = world.AddMarker("World/Markers/M2", "M2");
        var child = world.AddMarker("World/Markers/M1/Child", "MC");
        var scene = new TrackMarkerScene(world, Capability.Checked);
        var m1Id = new TargetIdentity("s", "World/Markers/M1", TargetKeys.MarkerComponent, TrackMarkerScene.Structure);
        var bindM1 = "\"target\":{\"scene\":\"s\",\"path\":\"World/Markers/M1\",\"component\":\"Track.TrackMarker\",\"structure\":\"track-marker-v1\"},"
            + "\"relationships\":{\"trackMarker\":{\"segment\":\"S2\",\"end\":\"a\",\"distance\":15}}";

        var engine = new PatchEngine(scene);
        var twoRoots = engine.BeforeNativeCheck(Doc("\"a\":{" + bindM1 + ",\"dependsOn\":[]},\"b\":{" + bindM1 + ",\"dependsOn\":[]}"), "pack", m1Id);
        Assert(twoRoots.Outcomes.Count == 0 && twoRoots.EarlyRouteUnavailable != null,
            "Multiple readable roots defer early marker application");

        var relatedSkipped = engine.BeforeNativeCheck(Doc(
            "\"a\":{" + bindM1 + ",\"dependsOn\":[]},"
            + "\"c\":{\"target\":{\"scene\":\"s\",\"path\":\"World/Markers/M1/Child\",\"component\":\"Track.TrackMarker\",\"structure\":\"track-marker-v1\"},\"active\":false,\"dependsOn\":[]}"),
            "pack", m1Id);
        Assert(relatedSkipped.Outcomes.Count == 0 && relatedSkipped.EarlyRouteUnavailable != null,
            "Skipped entry on child path defers early marker application");

        var cycle = engine.BeforeNativeCheck(Doc("\"a\":{" + bindM1 + ",\"dependsOn\":[\"a\"]}"), "pack", m1Id);
        Assert(cycle.Outcomes.Count == 0 && cycle.EarlyRouteUnavailable != null,
            "Cyclic early dependency defers early marker application");

        var localConflict = engine.BeforeNativeCheck(Doc(
            "\"a\":{\"target\":{\"scene\":\"s\",\"path\":\"World/Markers/M1\",\"component\":\"Track.TrackMarker\",\"structure\":\"track-marker-v1\"},\"markerId\":\"NEW1\",\"dependsOn\":[]},"
            + "\"b\":{\"target\":{\"scene\":\"s\",\"path\":\"World/Markers/M2\",\"component\":\"Track.TrackMarker\",\"structure\":\"track-marker-v1\"},\"markerId\":\"NEW1\",\"dependsOn\":[]}"),
            "pack", m1Id);
        Assert(localConflict.Outcomes.Count == 0 && localConflict.EarlyRouteUnavailable != null,
            "Same-file markerId collision defers early marker application");

        var wrongNative = engine.BeforeNativeCheck(Doc("\"a\":{" + bindM1 + ",\"dependsOn\":[]}"), "pack", m1Id, m2, null!, null!);
        Assert(wrongNative.Outcomes.Count == 0 && wrongNative.EarlyRouteUnavailable != null,
            "Native target mismatch defers early marker application");

        var otherModTarget = engine.BeforeNativeCheck(Doc("\"a\":{" + bindM1 + ",\"dependsOn\":[]}"), "pack", m1Id, m1, null!,
            new[] { ("s", "World/Markers/M1/Child") });
        Assert(otherModTarget.Outcomes.Count == 0 && otherModTarget.EarlyRouteUnavailable != null,
            "Other mod targeting related path defers early marker application");

        engine.SetUnsafe(m1, true);
        var unsafeMarker = engine.BeforeNativeCheck(Doc("\"a\":{" + bindM1 + ",\"dependsOn\":[]}"), "pack", m1Id);
        Assert(unsafeMarker.Outcomes.Count == 0 && unsafeMarker.EarlyRouteUnavailable != null,
            "Unsafe marker defers early marker application");
        engine.SetUnsafe(m1, false);

        var runtimeWorld = new PinMarkerWorld();
        var rm1 = runtimeWorld.AddMarker("World/Markers/M1", "M1");
        runtimeWorld.AddMarker("World/Markers/M2", "M2");
        var runtimeEngine = new PatchEngine(new TrackMarkerScene(runtimeWorld, Capability.Checked));
        var runtime = new PatchRuntime(runtimeEngine, new TestDiagnostics(), "0.5.0", "game");
        var modA = new LoadedMod(new PatchSource("a/mod", "Mod A", "1.0"), Doc("\"a\":{" + bindM1 + ",\"dependsOn\":[]}"), PatcherDeps);
        var modOverlap = new LoadedMod(new PatchSource("b/mod", "Mod B", "1.0"),
            Doc("\"b\":{\"target\":{\"scene\":\"s\",\"path\":\"World/Markers/M1/Child\",\"component\":\"Track.TrackMarker\",\"structure\":\"track-marker-v1\"},\"active\":false,\"dependsOn\":[]}"),
            PatcherDeps);
        var discoverCalls = 0;
        var deferred = runtime.BeforeNativeCheck(() => { discoverCalls++; return new[] { modA, modOverlap }; }, m1Id, rm1);
        Assert(discoverCalls == 1 && deferred != null && deferred.Outcomes.Count == 0 && deferred.EarlyRouteUnavailable != null,
            "PatchRuntime.BeforeNativeCheck defers when another mod targets related path");
        var noMatch = runtime.BeforeNativeCheck(() => { discoverCalls++; return new[] { modA, modOverlap }; },
            new TargetIdentity("s", "World/Markers/M2", TargetKeys.MarkerComponent, TrackMarkerScene.Structure), null!);
        Assert(discoverCalls == 1 && noMatch == null, "PatchRuntime.BeforeNativeCheck indexes once per load attempt");
        Assert(child != null, "Child marker registered");
    }

    static void TypedUnsupportedVsInvalidDefinitionMatrixAndEditingBlock() {
        const string validTarget = "\"target\":{\"scene\":\"s\",\"path\":\"p\",\"component\":\"c\"}";
        var cases = new (string Name, string Json, bool MapEditorOnly)[] {
            ("id member", "{\"id\":\"x\"," + validTarget + ",\"active\":false,\"dependsOn\":[]}", true),
            ("unknown top-level member", "{" + validTarget + ",\"active\":false,\"futureFlag\":1,\"dependsOn\":[]}", true),
            ("invalid target extra member", "{\"target\":{\"scene\":\"s\",\"path\":\"p\",\"component\":\"c\",\"extra\":1},\"active\":false,\"dependsOn\":[]}", true),
            ("invalid target bad mapPosition", "{\"target\":{\"scene\":\"s\",\"path\":\"p\",\"component\":\"c\",\"mapPosition\":[1]},\"active\":false,\"dependsOn\":[]}", true),
            ("invalid target two keys", "{\"target\":{\"scene\":\"s\",\"path\":\"p\",\"component\":\"c\",\"markerId\":\"M1\",\"mapPosition\":[1,2]},\"active\":false,\"dependsOn\":[]}", true),
            ("unsupported placement mode", "{" + validTarget + ",\"placement\":{\"mode\":\"orbit\"},\"dependsOn\":[]}", true),
            ("unsupported fixed placement extra member", "{" + validTarget + ",\"placement\":{\"mode\":\"fixed\",\"position\":[1,2,3],\"rotation\":[0,0,0,1],\"scale\":2},\"dependsOn\":[]}", true),
            ("empty modification with no settings", "{" + validTarget + ",\"dependsOn\":[]}", true),
            ("unsupported following anchor type", "{" + validTarget + ",\"placement\":{\"mode\":\"following\",\"anchor\":{\"type\":\"road\",\"id\":\"r1\"},\"offset\":[0,0,0],\"rotation\":[0,0,0,1]},\"dependsOn\":[]}", true),
            ("unsupported relationships empty", "{" + validTarget + ",\"relationships\":{},\"dependsOn\":[]}", true),
            ("unsupported relationships unknown member", "{" + validTarget + ",\"relationships\":{\"futureRel\":{}},\"dependsOn\":[]}", true),
            ("unsupported trackMarker non-object", "{" + validTarget + ",\"relationships\":{\"trackMarker\":5},\"dependsOn\":[]}", true),
            ("unsupported trackMarker location extra member", "{" + validTarget + ",\"relationships\":{\"trackMarker\":{\"segment\":\"S1\",\"end\":\"a\",\"distance\":1,\"extra\":2}},\"dependsOn\":[]}", true),
            ("unsupported constructionSegments extra member", "{" + validTarget + ",\"relationships\":{\"constructionSegments\":{\"segments\":[\"S1\"],\"extra\":1}},\"dependsOn\":[]}", true),
            ("unsupported starterPlacement extra member", "{" + validTarget + ",\"starterPlacement\":{\"setup\":\"main\",\"wreck\":true,\"extra\":1},\"dependsOn\":[]}", true),
            ("unsupported starter track extra member", "{" + validTarget + ",\"starterPlacement\":{\"setup\":\"main\",\"track\":{\"segment\":\"S1\",\"end\":\"a\",\"distance\":1,\"extra\":2}},\"dependsOn\":[]}", true),
            ("unsupported coverage extra member", "{" + validTarget + ",\"relationships\":{\"crossingCoverage\":{\"circuits\":{},\"extra\":1}},\"dependsOn\":[]}", true),
            ("unsupported coverage circuit extra member", "{" + validTarget + ",\"relationships\":{\"crossingCoverage\":{\"circuits\":{\"c1\":{\"extra\":1}}}},\"dependsOn\":[]}", true),
            ("unsupported coverage span extra member", "{" + validTarget + ",\"relationships\":{\"crossingCoverage\":{\"circuits\":{\"c1\":{\"approachA\":{\"from\":{\"segment\":\"S1\",\"end\":\"a\",\"distance\":0},\"to\":{\"segment\":\"S1\",\"end\":\"a\",\"distance\":1},\"extra\":1},\"island\":{\"from\":{\"segment\":\"S1\",\"end\":\"a\",\"distance\":0},\"to\":{\"segment\":\"S1\",\"end\":\"a\",\"distance\":1}},\"approachB\":{\"from\":{\"segment\":\"S1\",\"end\":\"a\",\"distance\":0},\"to\":{\"segment\":\"S1\",\"end\":\"a\",\"distance\":1}}}}}},\"dependsOn\":[]}", true),
            ("invalid crossingBell empty", "{" + validTarget + ",\"relationships\":{\"crossingBell\":\" \"},\"dependsOn\":[]}", false),
            ("invalid crossingBell non-string", "{" + validTarget + ",\"relationships\":{\"crossingBell\":42},\"dependsOn\":[]}", false),
            ("invalid separatePart non-bool", "{" + validTarget + ",\"placement\":{\"mode\":\"fixed\",\"position\":[1,2,3],\"rotation\":[0,0,0,1],\"separatePart\":\"yes\"},\"dependsOn\":[]}", false),
            ("invalid padLength non-number", "{" + validTarget + ",\"padLength\":\"wide\",\"dependsOn\":[]}", false),
            ("invalid padLength non-positive", "{" + validTarget + ",\"padLength\":0,\"dependsOn\":[]}", false),
            ("invalid dependsOn non-array", "{" + validTarget + ",\"active\":false,\"dependsOn\":\"x\"}", false),
            ("invalid dependsOn blank item", "{" + validTarget + ",\"active\":false,\"dependsOn\":[\" \"]}", false),
            ("invalid teleportName non-string", "{\"target\":{\"scene\":\"s\",\"path\":\"p [mod object pack m]\",\"component\":\"c\",\"structure\":\"spawn-point-v1\"},\"source\":{\"scene\":\"s\",\"path\":\"p\",\"component\":\"c\",\"structure\":\"spawn-point-v1\"},\"teleportName\":99,\"placement\":{\"mode\":\"fixed\",\"position\":[1,2,3],\"rotation\":[0,0,0,1]},\"dependsOn\":[]}", false),
            ("invalid destinationController without source", "{" + validTarget + ",\"destinationController\":{\"scene\":\"s\",\"path\":\"ctrl\",\"component\":\"Track.CrossingController\",\"structure\":\"crossing-coverage-v1\"},\"active\":false,\"dependsOn\":[]}", false),
            ("invalid mast source without destinationController", "{\"target\":{\"scene\":\"s\",\"path\":\"ctrl/mast [mod object pack m]\",\"component\":\"c\",\"structure\":\"crossing-mast-v1\"},\"source\":{\"scene\":\"s\",\"path\":\"ctrl/mast\",\"component\":\"c\",\"structure\":\"crossing-mast-v1\"},\"placement\":{\"mode\":\"fixed\",\"position\":[1,2,3],\"rotation\":[0,0,0,1]},\"dependsOn\":[]}", false),
            ("invalid partTrackLocations shape", "{\"target\":{\"scene\":\"s\",\"path\":\"p [mod object pack m]\",\"component\":\"c\",\"structure\":\"crossing-coverage-v1\"},\"source\":{\"scene\":\"s\",\"path\":\"p\",\"component\":\"c\",\"structure\":\"crossing-coverage-v1\"},\"partMarkerIds\":[\"M1\"],\"partTrackLocations\":[123],\"placement\":{\"mode\":\"fixed\",\"position\":[1,2,3],\"rotation\":[0,0,0,1]},\"dependsOn\":[]}", false),
        };

        foreach (var (name, json, expectedMapEditorOnly) in cases) {
            var scene = new PinScene { Origin = 0 };
            var box = NewBox(4);
            scene.Objects["p"] = new List<object> { box };
            var engine = new PatchEngine(scene);
            var outcome = engine.Apply(Doc("\"m\":" + json), "pack").Outcomes["m"];
            Assert(!outcome.Applied && outcome.Failure == FailureKind.Refused
                && outcome.MapEditorOnly == expectedMapEditorOnly && box.X == 4,
                name + ": expected refused with MapEditorOnly=" + expectedMapEditorOnly + ", got MapEditorOnly=" + outcome.MapEditorOnly + ", error=" + outcome.Error);
            if (!expectedMapEditorOnly) {
                Assert(outcome.Cause == FailureCause.InvalidDefinition, name + ": invalid definition must have InvalidDefinition cause");
            }
        }

        var blockedEdits = new (string Name, string Entry)[] {
            ("unknown follow anchor", "{" + validTarget + ",\"placement\":{\"mode\":\"following\",\"anchor\":{\"type\":\"road\",\"id\":\"r1\"},\"offset\":[0,0,0],\"rotation\":[0,0,0,1]},\"dependsOn\":[]}"),
            ("unsupported relationships", "{" + validTarget + ",\"relationships\":{\"futureRel\":{}},\"dependsOn\":[]}"),
            ("unsupported starter placement", "{" + validTarget + ",\"starterPlacement\":{\"setup\":\"main\",\"wreck\":true,\"extra\":1},\"dependsOn\":[]}")
        };
        var pId = new TargetIdentity("s", "p", "c");
        foreach (var (name, entry) in blockedEdits) {
            var scene = new PinScene { Origin = 0 };
            var box = NewBox(4);
            scene.Objects["p"] = new List<object> { box };
            var doc = Doc("\"m\":" + entry);
            var store = new Store { Patch = doc };
            var editor = new NativeMapEditor();
            var session = new PatchEditingSession(new PatchEngine(scene), editor, store);
            editor.Session = session;

            var edit = session.Edit(pId, new Placement(AtTen, IdentityRotation), null);
            Assert(!edit.Applied && box.X == 4 && ScenePatchFile.SameContent(session.ScenePatchFileText!, doc),
                name + ": Edit is blocked and preserves file");

            var remove = session.Remove(pId, null);
            Assert(!remove.Applied && box.X == 4 && ScenePatchFile.SameContent(session.ScenePatchFileText!, doc),
                name + ": Remove is blocked and preserves file");
        }
    }

    static void EffectiveDesiredAndIneffectiveReasonOrderingAndSharedAdditions() {
        var scene = new PinScene { Origin = 0 };
        var box = NewBox(4);
        scene.Objects["p"] = new List<object> { box };
        var engine = new PatchEngine(scene);

        var ordered = JObject.Parse(Doc(
            FixedMod("b", "p", 20, "[]"),
            FixedMod("a", "p", 30, "[\"b\"]")))["modifications"] as JObject;
        var effective = engine.EffectiveFor(ordered!, box, "pack");
        Assert(effective.Count == 2 && effective[0].Id == "b" && effective[1].Id == "a",
            "EffectiveFor orders prerequisite before dependent");
        var desired = engine.Desired(ordered!, box, "pack");
        Assert(Near(desired.Placement!.Position, AtThirty), "Desired overlays effective modifications in dependency order");

        var shared = JObject.Parse(Doc(
            "\"first\":{\"target\":{\"scene\":\"s\",\"path\":\"p\",\"component\":\"c\"},\"markerId\":\"DUP\",\"dependsOn\":[]}",
            "\"second\":{\"target\":{\"scene\":\"s\",\"path\":\"p\",\"component\":\"c\"},\"markerId\":\"DUP\",\"dependsOn\":[]}",
            FixedMod("third", "p", 20, "[\"first\"]")))["modifications"] as JObject;
        Assert(engine.EffectiveFor(shared!, box, "pack").Count == 0, "Shared markerId excludes both entries and dependents");
        Assert(engine.IneffectiveReason(shared!, "third", "pack") != null, "IneffectiveReason reports shared addition dependency");

        var badDeps = JObject.Parse(Doc(
            "\"bad\":{\"target\":{\"scene\":\"s\",\"path\":\"p\",\"component\":\"c\"},\"active\":false,\"dependsOn\":\"not-an-array\"}"))["modifications"] as JObject;
        Assert(engine.IneffectiveReason(badDeps!, "bad", "pack") != null, "IneffectiveReason reports malformed dependsOn");
        Assert(AtTwenty.Length == 3, "Fixture sanity");
    }

    sealed class ThrowOnceDiagnostics : IPatchDiagnostics {
        public bool ThrowNext = true;
        public readonly List<PatchFailure> Rows = new List<PatchFailure>();

        public void Warning(PatchFailure failure) {
            if (ThrowNext) { ThrowNext = false; throw new InvalidOperationException("sink failure"); }
            Rows.Add(failure);
        }
    }

    sealed class MastCapScene : Scene {
        internal override bool HandlesMasts => true;
        internal override Placement MapForController(object controller, Placement placement) => placement;
    }

    sealed class MastModHost : ModObjectHost {
        readonly Scene scene;
        public MastModHost(Scene scene) { this.scene = scene; }
        public override bool SupportsMasts => true;
        public override object Build(TargetIdentity identity, object source, Placement placement, string markerId) => throw new InvalidOperationException("unexpected");

        public override object BuildMast(TargetIdentity identity, object source, Placement placement, object destination) {
            var mast = NewBox(placement.Position[0]);
            scene.Objects[identity.Path] = new List<object> { mast };
            return mast;
        }

        public override void Remove(object modObject) {
            foreach (var pair in scene.Objects.Where(p => p.Value.Contains(modObject)).ToArray()) scene.Objects.Remove(pair.Key);
        }
    }

    static void CrossingBellMissingForwardsReportingGuidanceAcrossRetry() {
        var scene = new PinScene { Origin = 0 };
        var box = NewBox(4);
        scene.Objects["p"] = new List<object> { box };
        scene.NextCheckRelationshipFailure = CrossingBellChoice.Missing("missing-bell");
        var diagnostics = new ThrowOnceDiagnostics();
        var engine = new PatchEngine(scene);
        var runtime = new PatchRuntime(engine, diagnostics, "0.5.0", "game-build");
        var source = new PatchSource("example/mod", "Example Mod", "1.0", "Mod Author", "https://example.com");
        var doc = Doc("\"bell\":{\"target\":{\"scene\":\"s\",\"path\":\"p\",\"component\":\"c\"},\"active\":false,\"dependsOn\":[]}");

        var threw = false;
        try { runtime.Apply(doc, source); } catch (InvalidOperationException) { threw = true; }
        Assert(threw && diagnostics.Rows.Count == 0, "First warning delivery failure leaves row undelivered");
        var first = engine.Failure("example/mod", "bell");
        Assert(first != null && first.Cause == FailureCause.InvalidDefinition && first.IncludesReportingGuidance,
            "Initial missing-bell outcome carries IncludesReportingGuidance");

        var retry = runtime.Apply(doc, source).Outcomes["bell"];
        Assert(retry.Failure == FailureKind.AlreadyFailed && retry.Cause == FailureCause.InvalidDefinition
            && retry.IncludesReportingGuidance && diagnostics.Rows.Count == 1 && diagnostics.Rows[0].Cause == FailureCause.InvalidDefinition,
            "AlreadyFailed retry preserves IncludesReportingGuidance");
    }

    static void GuardReportingPreservesUnsafeFirstAndWithinGroupOrder() {
        var scene = new PinScene { Origin = 0 };
        var engine = new PatchEngine(scene);
        var id = new TargetIdentity("s", "p", "c");
        var boxA = NewBox(1);
        var boxB = NewBox(2);
        scene.Objects["p"] = new List<object> { boxA };
        engine.ResolveFresh(id);
        scene.Objects["p"] = new List<object> { boxB };
        engine.ResolveFresh(id);

        scene.CurrentOutput = new DependentOutput(EmptyStrings, PendingTile, null);
        Assert(engine.AwaitOutput(boxA), "boxA enters awaitingOutput");
        engine.SetUnsafe(boxB, true, RemainingB);

        var guard = engine.GuardFor(id, "blocked") as AttemptFailure;
        Assert(guard != null && guard.Kind == FailureKind.Blocked && ReferenceEquals(guard.Remaining, RemainingB),
            "GuardFor reports unsafe target ahead of earlier-tracked awaitingOutput target");

        var qId = new TargetIdentity("s", "q", "c");
        var firstTracked = NewBox(3);
        var secondTracked = NewBox(4);
        scene.Objects["q"] = new List<object> { firstTracked };
        engine.ResolveFresh(qId);
        scene.Objects["q"] = new List<object> { secondTracked };
        engine.ResolveFresh(qId);

        engine.SetUnsafe(secondTracked, true, FirstUnsafeRemaining);
        engine.SetUnsafe(firstTracked, true, SecondUnsafeRemaining);

        Assert(ReferenceEquals(engine.UnverifiedCleanup(qId), FirstUnsafeRemaining),
            "UnverifiedCleanup picks first target marked unsafe regardless of tracking order");
        var qGuard = engine.GuardFor(qId, "blocked") as AttemptFailure;
        Assert(qGuard != null && qGuard.Kind == FailureKind.Blocked && ReferenceEquals(qGuard.Remaining, FirstUnsafeRemaining),
            "GuardFor picks first target marked unsafe regardless of tracking order");
    }

    static void ReenterPreservesMastProvenanceWhileExplicitRemovalDropsIt() {
        var mastScene = new MastCapScene { Origin = 0 };
        var sourceMast = NewBox(1);
        var controller = NewBox(2);
        mastScene.Objects["ctrl/mast"] = new List<object> { sourceMast };
        mastScene.Objects["ctrl"] = new List<object> { controller };
        var capabilities = new SceneCapabilities(() => mastScene.MapIds) {
            ModObjectWorld = new MastModHost(mastScene),
            Live = (target, id) => mastScene.Objects.TryGetValue(id.Path, out var list) && list.Contains(target)
        };
        capabilities.Add(mastScene);
        var engine = new PatchEngine(capabilities);
        var builtPath = ModObjects.Path("ctrl/mast", "pack", "mod-object-mast");
        var doc = Doc("\"mod-object-mast\":{"
            + "\"target\":{\"scene\":\"s\",\"path\":\"" + builtPath + "\",\"component\":\"c\",\"structure\":\"" + ExistingEquipmentScene.MastStructure + "\"},"
            + "\"source\":{\"scene\":\"s\",\"path\":\"ctrl/mast\",\"component\":\"c\",\"structure\":\"" + ExistingEquipmentScene.MastStructure + "\"},"
            + "\"destinationController\":{\"scene\":\"s\",\"path\":\"ctrl\",\"component\":\"" + CrossingCoverageScene.ComponentType + "\",\"structure\":\"" + CrossingCoverageScene.Structure + "\"},"
            + "\"placement\":{\"mode\":\"fixed\",\"position\":[10,2,3],\"rotation\":[0,0,0,1]},\"dependsOn\":[]}");

        var applied = engine.Apply(doc, "pack").Outcomes["mod-object-mast"];
        Assert(applied.Applied && applied.ResolvedTarget != null, "Mast mod object builds and applies");
        var mast = applied.ResolvedTarget!;
        Assert(engine.MastCopyOf(mast) != null, "Mast provenance recorded after build");

        mastScene.Objects.Remove(builtPath);
        var reentry = engine.Reenter();
        Assert(reentry.Released == 1 && engine.MastCopyOf(mast) != null,
            "Reenter preserves weak mast provenance when live mast temporarily fails resolution");

        engine.RemoveModObject("pack", "mod-object-mast", mast);
        Assert(engine.MastCopyOf(mast) == null, "Explicit RemoveModObject drops mast provenance");
    }

    static void RepeatedEarlyMarkerCheckConfirmsWithoutReapplying() {
        var world = new PinMarkerWorld();
        world.AddMarker("World/Markers/M1", "M1");
        var engine = new PatchEngine(new TrackMarkerScene(world, Capability.Checked));
        var target = new TargetIdentity("s", "World/Markers/M1", TargetKeys.MarkerComponent, TrackMarkerScene.Structure);
        var doc = Doc("\"bind\":{\"target\":{\"scene\":\"s\",\"path\":\"World/Markers/M1\",\"component\":\"Track.TrackMarker\",\"structure\":\"track-marker-v1\"},"
            + "\"relationships\":{\"trackMarker\":{\"segment\":\"S2\",\"end\":\"a\",\"distance\":15}},\"dependsOn\":[]}");

        var first = engine.BeforeNativeCheck(doc, "pack", target);
        var second = engine.BeforeNativeCheck(doc, "pack", target);
        Assert(first.Outcomes["bind"].Applied && second.Outcomes["bind"].Applied && world.LocationWrites == 1,
            "Repeated early check with same revision and handle confirms without reapplying");
    }

    static void LegacyPrefixedDetectionAdditionCollidesWithReplacementMarkerId() {
        var scene = new PinScene { Origin = 0 };
        var p = NewBox(1);
        var q = NewBox(2);
        scene.Objects["p"] = new List<object> { p };
        scene.Objects["q"] = new List<object> { q };
        var engine = new PatchEngine(scene);
        const string span = "{\"from\":{\"segment\":\"S1\",\"end\":\"a\",\"distance\":0},\"to\":{\"segment\":\"S1\",\"end\":\"a\",\"distance\":10}}";
        var addEntry = "{\"target\":{\"scene\":\"s\",\"path\":\"p\",\"component\":\"c\"},"
            + "\"relationships\":{\"crossingCoverage\":{\"additions\":{\"marker ID M1\":{\"approachA\":" + span + ",\"island\":" + span + ",\"approachB\":" + span + "}}}},\"dependsOn\":[]}";
        var repEntry = "{\"target\":{\"scene\":\"s\",\"path\":\"q\",\"component\":\"c\"},\"markerId\":\"M1\",\"dependsOn\":[]}";

        var result = engine.Apply(Doc("\"add\":" + addEntry + ",\"rep\":" + repEntry), "pack");
        var addOutcome = result.Outcomes["add"];
        var repOutcome = result.Outcomes["rep"];
        Assert(!addOutcome.Applied && addOutcome.Cause == FailureCause.InvalidDefinition && !addOutcome.MapEditorOnly && addOutcome.Failure == FailureKind.Refused && addOutcome.Target == null,
            "Detection addition named 'marker ID M1' collides with replacement markerId 'M1' before target resolution");
        Assert(!repOutcome.Applied && repOutcome.Cause == FailureCause.InvalidDefinition && !repOutcome.MapEditorOnly && repOutcome.Failure == FailureKind.Refused && repOutcome.Target == null,
            "Replacement markerId 'M1' collides with detection addition named 'marker ID M1' before target resolution");
        Assert(PatchEngine.AdditionIds(JObject.Parse(repEntry)).Contains("marker ID M1", StringComparer.Ordinal),
            "AdditionIds exposes legacy prefixed markerId claim for editing collision checks");
    }

    static void ValidationOrderAndMetadataMatchBaseline() {
        var scene = new PinScene { Origin = 0 };
        scene.Objects["p"] = new List<object> { NewBox(1) };
        scene.Objects["q"] = new List<object> { NewBox(2) };
        var engine = new PatchEngine(scene);

        var unsupported = engine.Apply(Doc(
            "\"old\":{\"id\":\"old\",\"target\":{\"scene\":\"s\",\"path\":\"p\",\"component\":\"c\"},\"active\":false,\"dependsOn\":[]}",
            "\"future\":{\"target\":{\"scene\":\"s\",\"path\":\"q\",\"component\":\"c\"},\"active\":false,\"futureField\":1,\"dependsOn\":[]}"), "pack");
        foreach (var key in EnvelopeKeys) {
            var o = unsupported.Outcomes[key];
            Assert(!o.Applied && o.MapEditorOnly && o.Failure == FailureKind.Refused && o.Target == null && o.Cause == FailureCause.Unknown,
                key + ": unsupported envelope leaves Target null and Cause Unknown");
        }

        var shared = engine.Apply(Doc(
            "\"first\":{\"target\":{\"scene\":\"s\",\"path\":\"p\",\"component\":\"c\"},\"markerId\":\"DUP\",\"dependsOn\":[]}",
            "\"second\":{\"target\":{\"scene\":\"s\",\"path\":\"q\",\"component\":\"c\"},\"markerId\":\"DUP\",\"dependsOn\":[]}"), "pack");
        foreach (var key in SharedKeys) {
            var o = shared.Outcomes[key];
            Assert(!o.Applied && !o.MapEditorOnly && o.Failure == FailureKind.Refused && o.Cause == FailureCause.InvalidDefinition && o.Target == null,
                key + ": shared claim leaves Target null and sets InvalidDefinition");
        }

        var ownedMast = JObject.Parse("{\"target\":{\"scene\":\"s\",\"path\":\"ctrl/mast [mod object pack m]\",\"component\":\"c\",\"structure\":\"" + ExistingEquipmentScene.MastStructure + "\"},"
            + "\"source\":{\"scene\":\"s\",\"path\":\"ctrl/mast\",\"component\":\"c\",\"structure\":\"" + ExistingEquipmentScene.MastStructure + "\"},"
            + "\"placement\":{\"mode\":\"fixed\",\"position\":[1,2,3],\"rotation\":[0,0,0,1]},\"dependsOn\":[]}");
        var misownedMast = JObject.Parse("{\"target\":{\"scene\":\"s\",\"path\":\"ctrl/mast [mod object other m]\",\"component\":\"c\",\"structure\":\"" + ExistingEquipmentScene.MastStructure + "\"},"
            + "\"source\":{\"scene\":\"s\",\"path\":\"ctrl/mast\",\"component\":\"c\",\"structure\":\"" + ExistingEquipmentScene.MastStructure + "\"},"
            + "\"placement\":{\"mode\":\"fixed\",\"position\":[1,2,3],\"rotation\":[0,0,0,1]},\"dependsOn\":[]}");
        var misownedCopy = JObject.Parse("{\"target\":{\"scene\":\"s\",\"path\":\"p [mod object other m]\",\"component\":\"c\"},"
            + "\"source\":{\"scene\":\"s\",\"path\":\"p\",\"component\":\"c\"},"
            + "\"placement\":{\"mode\":\"fixed\",\"position\":[1,2,3],\"rotation\":[0,0,0,1]},\"dependsOn\":[]}");
        var parseFaults = new (string Name, JObject Item, PatchDefinitionProblem Expected)[] {
            ("owned mast without destinationController", ownedMast, PatchDefinitionProblem.MastDestinationRequired),
            ("misowned mast without destinationController", misownedMast, PatchDefinitionProblem.MastDestinationRequired),
            ("misowned mod object", misownedCopy, PatchDefinitionProblem.ModObjectOwnerMismatch),
        };
        foreach (var (name, item, expected) in parseFaults) {
            PatchDefinitionProblem? problem = null;
            try { PatchEngine.Parse(item, "pack", "m"); } catch (InvalidPatchDefinitionException e) { problem = e.Problem; }
            Assert(problem == expected, name + ": expected " + expected + ", got " + problem);
        }
    }

    static (PinScene Scene, PatchEngine Engine, TargetIdentity Id, Box A, Box B, Box C) ThreeTrackedTargets() {
        var scene = new PinScene { Origin = 0 };
        var engine = new PatchEngine(scene);
        var id = new TargetIdentity("s", "p", "c");
        var boxes = new[] { NewBox(1), NewBox(2), NewBox(3) };
        foreach (var box in boxes) {
            scene.Objects["p"] = new List<object> { box };
            engine.ResolveFresh(id);
        }
        return (scene, engine, id, boxes[0], boxes[1], boxes[2]);
    }

    static void ClearedUnsafeGuardSlotIsReusedByNextUnsafeTarget() {
        var (_, engine, id, a, b, c) = ThreeTrackedTargets();
        engine.SetUnsafe(a, true, RemainingA);
        engine.SetUnsafe(b, true, RemainingB);
        engine.SetUnsafe(a, false);
        engine.SetUnsafe(c, true, RemainingC);

        Assert(ReferenceEquals(engine.UnverifiedCleanup(id), RemainingC),
            "UnverifiedCleanup reports the target that took the cleared unsafe target's place");
        var guard = engine.GuardFor(id, "blocked") as AttemptFailure;
        Assert(guard != null && guard.Kind == FailureKind.Blocked && ReferenceEquals(guard.Remaining, RemainingC),
            "GuardFor reports the target that took the cleared unsafe target's place");
    }

    static void ClearedAwaitingGuardSlotIsReusedByNextAwaitingTarget() {
        var (scene, engine, id, a, b, c) = ThreeTrackedTargets();
        scene.CurrentOutput = new DependentOutput(EmptyStrings, PendingTile, null);
        Assert(engine.AwaitOutput(a) && engine.AwaitOutput(b), "A and B wait for terrain output");
        engine.SetUnsafe(a, false);
        Assert(engine.AwaitOutput(c), "C waits for terrain output");
        scene.OutputOf[c] = new DependentOutput(EmptyStrings, EmptyStrings, "terrain rebuild failed");

        var guard = engine.GuardFor(id, "blocked") as AttemptFailure;
        Assert(guard != null && guard.Kind == FailureKind.Blocked && !guard.WasGuarded && engine.IsUnsafe(c),
            "GuardFor checks the target that took the cleared awaiting target's place first and reports its failed output");
    }

    static void EarlyRenameAppliesBeforeLaterRenameCollidesWithDetectionAddition() {
        var world = new PinMarkerWorld();
        world.AddMarker("World/Markers/M1", "M1");
        var m2 = world.AddMarker("World/Markers/M2", "M2");
        var m3 = world.AddMarker("World/Markers/M3", "M3");
        var engine = new PatchEngine(new TrackMarkerScene(world, Capability.Checked));
        var m1Id = new TargetIdentity("s", "World/Markers/M1", TargetKeys.MarkerComponent, TrackMarkerScene.Structure);
        static string Marker(string path) => "\"target\":{\"scene\":\"s\",\"path\":\"" + path + "\",\"component\":\"Track.TrackMarker\",\"structure\":\"track-marker-v1\"}";
        const string span = "{\"from\":{\"segment\":\"S1\",\"end\":\"a\",\"distance\":0},\"to\":{\"segment\":\"S1\",\"end\":\"a\",\"distance\":10}}";
        var doc = Doc(
            "\"r\":{" + Marker("World/Markers/M1") + ",\"relationships\":{\"trackMarker\":{\"segment\":\"S2\",\"end\":\"a\",\"distance\":15}},\"dependsOn\":[\"a\",\"b\"]}",
            "\"a\":{" + Marker("World/Markers/M2") + ",\"markerId\":\"N2\",\"dependsOn\":[]}",
            "\"b\":{" + Marker("World/Markers/M3") + ",\"markerId\":\"X1\",\"dependsOn\":[]}",
            "\"d\":{\"target\":{\"scene\":\"s\",\"path\":\"Other/p\",\"component\":\"c\"},"
                + "\"relationships\":{\"crossingCoverage\":{\"additions\":{\"marker ID X1\":{\"approachA\":" + span + ",\"island\":" + span + ",\"approachB\":" + span + "}}}},\"dependsOn\":[]}");

        var early = engine.BeforeNativeCheck(doc, "pack", m1Id);
        Assert(early.Outcomes.Count == 1 && early.Outcomes.TryGetValue("a", out var renamed) && renamed.Applied && m2.Id == "N2" && m3.Id == "M3"
            && early.EarlyRouteUnavailable != null,
            "Early route applies the first rename and defers the rename whose marker ID collides with a detection addition");
    }
}
