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

static class InspectionTests
{
    static readonly string[] BoardDependencies = { "Culling registration", "Terrain mask" };
    static readonly string[] SignBindings = { "Segment missing-segment: missing" };
    static readonly string[] SignDependencies = { "Track-relative placement" };
    static readonly string[] SignProblems = { "Broken binding" };
    static readonly string[] StoppedWalkReads =
    {
        "read Widget",
        "reads done",
        "classify Widget",
        "classify Sign",
        "classify Holder",
        "classify Board",
        "classified",
        "observe Sign",
        "observe Board",
    };
    static readonly string[] BellReferenceDependency = { "Referenced by Crossing [Controller].bell" };
    static readonly string[] RuntimeReferenceState = { "Referenced at runtime by Audio Manager [Audio.Culler].active" };
    static readonly string[] PooledRuntimeChildrenState =
    {
        "Runtime object World/Bell/AS07 [UnityEngine.AudioSource]",
        "Runtime object World/Bell/AS07 [UnityEngine.AudioLowPassFilter]",
    };
    static readonly double[] ComparedPosition = { 1.0, 2.0, 3.0 };
    static readonly double[] ComparedRotation = { 0.0, 0.0, 0.0, 1.0 };
    static readonly double[] TurnedComparedRotation = { 0.0, 1.0, 0.0, 0.0 };
    static readonly string[] ComparedBindings = { "b1" };
    static readonly string[] TwoCarsAB =  { "A", "B" },
        OneCarNamedAB =  { "A, B" };
    static readonly string[] ChangedBindings = { "b2" };
    static readonly string[] ComparedDependencies = { "d1" };
    static readonly string[] ChangedDependencies = { "d2" };
    static readonly string[] ComparedNotes = { "n1" };
    static readonly string[] ChangedNotes = { "n2" };
    static readonly string[] TwoNotes = { "n1", "n2" };
    static readonly string[] ComparedInformation = { "i1" };
    static readonly string[] ChangedInformation = { "i2" };
    static readonly string[] ComparedRuntimeState = { "r1" };
    static readonly string[] ChangedRuntimeState = { "r2" };

    static FakeInspectionScene Fixture() => new FakeInspectionScene { Maps = new[] { "map", "layer" } };

    static string MovePatch(double x = 112, string path = "p", string deps = "[]") =>
        "{\"formatVersion\":1,\"sourceMap\":{\"mapId\":\"map\"},\"modifications\":{\"move\":{\"target\":{\"scene\":\"scene\",\"path\":\""
        + path
        + "\",\"component\":\"Culler\"},\"placement\":{\"mode\":\"fixed\",\"position\":["
        + x
        + ",2,3],\"rotation\":[0,0,0,1]},\"dependsOn\":"
        + deps
        + "}}}";

    static SceneObservation Obs(
        object? handle,
        string path,
        string comp,
        FamilyId family,
        bool active,
        IReadOnlyList<double>? pos,
        string[]? bindings = null,
        string[]? deps = null,
        string[]? problems = null,
        string? ops = "Inspection only",
        string[]? runtime = null,
        bool? enabled = null,
        string[]? notes = null,
        string? only = null,
        string? displayName = null,
        string[]? referrers = null
    ) =>
        new SceneObservation(
            handle ?? new object(),
            new TargetIdentity("scene", path, comp),
            family,
            active,
            pos?.ToArray() ?? new double[] { 1, 2, 3 },
            new double[] { 0, 0, 0, 1 },
            BindingLines.Of(bindings ?? Array.Empty<string>()),
            deps ?? Array.Empty<string>(),
            problems ?? Array.Empty<string>(),
            ops,
            new SceneObservationDetails
            {
                RuntimeState = runtime,
                Enabled = enabled,
                Notes = notes,
                InspectionOnly = only,
                DisplayName = displayName,
                HierarchyDependencies = referrers?.Select(name => new HierarchyReference(
                    new TargetIdentity("scene", name, "c"),
                    HierarchyReferenceKind.Referrer
                )),
            }
        );

    static SceneObservation Thing(object handle, string path, bool active = true) =>
        Obs(handle, path, "Marker", FamilyId.TrackMarker, active, null);

    static SceneObservation Changed(SceneObservation o) => Thing(o.Handle, o.Identity.Path, !o.Active);

    static bool Refused(Action action)
    {
        try
        {
            action();
            return false;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
    }

    static DetectionFindings OutsideItsSegment(double upper) =>
        CircuitSpanChecks.Findings(
            0,
            CircuitKey.Native("PI"),
            new[]
            {
                new DetectionSpan("PA", new TrackLocation("S2", "a", 10), new TrackLocation("S1", "a", 30)),
                new DetectionSpan("PI", new TrackLocation("S1", "a", 10), new TrackLocation("S1", "a", upper)),
                new DetectionSpan("PB", new TrackLocation("S1", "a", 20), new TrackLocation("S2", "a", 30)),
            },
            new HashSet<string>(StringComparer.Ordinal) { "S1", "S2" },
            new FakeDetectionTrack().Segment("S1", 40).Segment("S2", 200),
            null,
            lastDetecting: false
        );

    static void CompletePass(SceneInventory inv)
    {
        var p = inv.CompletedPasses;
        while (inv.CompletedPasses == p && !inv.IsStale)
            inv.AdvanceFreshnessCheck(() => false);
    }

    static SceneInventory BoxScene(out Scene scene, out Box box, Func<string[]>? bindings = null)
    {
        var s = scene = new Scene();
        var b = box = new Box { X = 7 };
        s.Objects["p"] = new List<object> { b };
        s.Observations = () =>
            new[]
            {
                Obs(
                    b,
                    "p",
                    "Culler",
                    FamilyId.LocationSign,
                    true,
                    b.Position,
                    bindings?.Invoke(),
                    ops: "Fixed placement"
                ),
            };
        var inv = new SceneInventory(s);
        inv.Refresh();
        return inv;
    }

    internal static void Run()
    {
        SearchRefreshAndPins();
        SteppedFreshness();
        FreshnessConfirmsAChangedPadBinding();
        PadFreshnessChecksTheOtherEntriesOnRetry();
        ComponentsLeavingDuringAPass();
        StaleNoticePromisesOnlyWhatPinRefuses();
        BindingProblemsFollowTheGame();
        FreshnessBoundary();
        EveryPinGuardsTheEdit();
        PinsRefuseWhatChanged();
        PlacementsKeepTheirMapPosition();
        AnOwnEditTakesItsRelatedObservations();
        MatchesComparesTheObservedState();
        ReferencesCompareByTheirTypedFacts();
        SteppedRefreshCommitsAtomically();
        AnEntryMissingFromTheInspectedTargetsIsRefused();
        RemovalTakesTheGroupOfItsOnlyPart();
        ADuplicateStandsBesideItsHomeGroup();
        CrossingRowsJoinByTheirPadMarkerId();
        Console.WriteLine("PASS: inventory classification and dependencies");
    }

    static SceneObservation GroupRow(
        string path,
        FamilyId family,
        string? group = null,
        bool separate = false,
        TargetIdentity? identity = null,
        SceneObservationDetails? details = null
    )
    {
        var d = details ?? new SceneObservationDetails();
        d.GroupPath = separate ? null : group;
        d.SeparatePart = separate;
        d.SeparateFrom = separate ? group : null;
        return new SceneObservation(
            new object(),
            identity ?? new TargetIdentity("scene", path, "UnityEngine.Transform"),
            family,
            true,
            new double[] { 1, 2, 3 },
            new double[] { 0, 0, 0, 1 },
            Array.Empty<ObservedBinding>(),
            Array.Empty<string>(),
            Array.Empty<string>(),
            null,
            d
        );
    }

    static void RemovalTakesTheGroupOfItsOnlyPart()
    {
        const string Group = "World/Yard",
            Shed = Group + "/Shed",
            Tank = Group + "/Tank";
        var rows = new (string Case, string[] Parts, string Removed, bool SeparateShed, string[] Targets)[]
        {
            ("the only part of a group", new[] { Shed }, Shed, false, new[] { Shed, Group }),
            ("one of two parts of a group", new[] { Shed, Tank }, Shed, false, new[] { Shed }),
            ("the group of an only part", new[] { Shed }, Group, false, new[] { Group }),
            ("a separate part split from its group", new[] { Shed }, Shed, true, new[] { Shed }),
        };
        foreach (var row in rows)
        {
            var scene = Fixture();
            scene.Objects.Add(GroupRow(Group, FamilyId.SceneObject));
            foreach (var part in row.Parts)
                scene.Objects.Add(
                    GroupRow(part, FamilyId.ChildObject, Group, separate: row.SeparateShed && part == Shed)
                );
            var inventory = new SceneInventory(scene);
            inventory.Refresh();
            var targets = inventory
                .RemovalTargets(inventory.Entries.Single(e => e.Identity.Path == row.Removed))
                .Select(t => t.Path)
                .ToArray();
            Check(
                targets.SequenceEqual(row.Targets),
                "Removal targets, " + row.Case + ": " + String.Join(", ", targets)
            );
        }
    }

    static void ADuplicateStandsBesideItsHomeGroup()
    {
        var rows = new (string Case, SceneObservation Row, string? Home)[]
        {
            ("a part in its group", GroupRow("World/Yard/Shed", FamilyId.ChildObject, "World/Yard"), "World/Yard"),
            (
                "a separate part",
                GroupRow("World/Yard/Shed", FamilyId.ChildObject, "World/Yard", separate: true),
                "World/Yard"
            ),
            ("an object on its own", GroupRow("World/Yard", FamilyId.SceneObject), null),
        };
        foreach (var row in rows)
            Check(row.Row.HomeGroup == row.Home, "Home group, " + row.Case + ": " + row.Row.HomeGroup);
    }

    static void CrossingRowsJoinByTheirPadMarkerId()
    {
        const string Path = "World/Crossing/Crossbuck";
        TargetIdentity Target(string? pad) => new TargetIdentity("scene", Path, "Track.TrackMarker", null, pad);
        var rows = new (string Case, TargetIdentity Target, string? Original, string? Marker, string? Expected)[]
        {
            ("a target with a pad marker ID", Target("Mpad"), "Mold", "Mown", "Mpad"),
            ("a marker with a replaced ID", Target(null), "Mold", "Mown", "Mold"),
            ("a marker with its own ID", Target(null), null, "Mown", "Mown"),
            ("a row without any marker ID", Target(null), null, null, null),
        };
        foreach (var row in rows)
        {
            var observed = GroupRow(
                Path,
                FamilyId.CrossingPad,
                identity: row.Target,
                details: new SceneObservationDetails { OriginalPadMarkerId = row.Original, MarkerId = row.Marker }
            );
            Check(
                observed.CrossingPadMarkerId == row.Expected,
                "Crossing pad marker ID, " + row.Case + ": " + observed.CrossingPadMarkerId
            );
        }
    }

    static void SearchRefreshAndPins()
    {
        var fixture = Fixture();
        fixture.Objects.Add(
            Obs(
                null,
                "World/Board",
                "Culler",
                FamilyId.LocationSign,
                false,
                new double[] { 12, 2, 3 },
                deps: BoardDependencies
            )
        );
        fixture.Objects.Add(
            Obs(
                null,
                "World/Sign",
                "Marker",
                FamilyId.TrackMarker,
                true,
                new double[] { 14, 2, 3 },
                bindings: SignBindings,
                deps: SignDependencies,
                problems: SignProblems
            )
        );
        var inventory = new SceneInventory(fixture);
        inventory.Refresh();
        var board = inventory.Search("board").Single();
        Check(
            !board.Active
                && board.Bindings.Count == 0
                && board.Dependencies.Contains("Terrain mask")
                && inventory.Search("world/sign").Single().Problems.Contains("Broken binding")
                && !inventory.Search("missing-segment").Any()
                && inventory.Entries.Count == 2
                && !inventory.IsStale,
            "Initial search and entries"
        );

        var originalBoard = fixture.Objects[0];
        fixture.Objects[0] = Obs(
            originalBoard.Handle,
            originalBoard.Identity.Path,
            originalBoard.Identity.Component,
            originalBoard.FamilyId,
            true,
            originalBoard.Position,
            originalBoard.Bindings.ToArray(),
            originalBoard.Dependencies.ToArray(),
            originalBoard.Problems.ToArray(),
            originalBoard.Operations
        );
        inventory.CheckFreshness();
        Check(inventory.IsStale && !board.Active, "Change marks stale without mutating prior entry");
        var changedBoard = fixture.Objects[0];
        inventory.Refresh();
        var refreshedBoard = inventory.Search("board").Single();
        Check(
            !inventory.IsStale
                && refreshedBoard.Active
                && !board.Active
                && refreshedBoard.Position.SequenceEqual(new double[] { 12, 2, 3 })
                && ReferenceEquals(fixture.Objects[0], changedBoard)
                && fixture.Objects[1].Bindings.Single() == "Segment missing-segment: missing",
            "Refresh updates entry"
        );

        fixture.Objects[0] = originalBoard;
        inventory.CheckFreshness();
        fixture.Objects[0] = changedBoard;
        inventory.CheckFreshness();
        Check(inventory.IsStale, "Stale persists");
        inventory.Refresh();
        fixture.Objects.Add(
            Obs(
                null,
                originalBoard.Identity.Path,
                originalBoard.Identity.Component,
                originalBoard.FamilyId,
                false,
                originalBoard.Position,
                originalBoard.Bindings.ToArray(),
                originalBoard.Dependencies.ToArray(),
                originalBoard.Problems.ToArray(),
                originalBoard.Operations
            )
        );
        inventory.CheckFreshness();
        Check(inventory.IsStale, "Ambiguous target invalidates");

        var mutable = new Scene();
        var oldTarget = new Box { X = 7 };
        var replacement = new Box { X = 9 };
        mutable.Objects["p"] = new List<object> { oldTarget };
        mutable.BeforeCapture = () => mutable.Objects["p"] = new List<object> { replacement };
        var patch = MovePatch();
        Check(
            !new PatchEngine(mutable).Apply(patch).Outcomes["move"].Applied
                && mutable.MutationCalls == 0
                && oldTarget.X == 7
                && replacement.X == 9,
            "Replaced target rejected"
        );

        var mutInv = BoxScene(out mutable, out oldTarget);
        var expected = mutInv.Pin(mutInv.Entries.Single());
        oldTarget.X = 8;
        Check(
            !new PatchEngine(mutable)
                .Apply(patch, "pack", new Dictionary<string, InspectedTarget> { ["move"] = expected })
                .Outcomes["move"]
                .Applied
                && mutable.MutationCalls == 0
                && oldTarget.X == 8,
            "Changed placement rejects pin"
        );
        mutInv.Refresh();
        expected = mutInv.Pin(mutInv.Entries.Single());
        Check(
            new PatchEngine(mutable)
                .Apply(patch, "pack", new Dictionary<string, InspectedTarget> { ["move"] = expected })
                .Outcomes["move"]
                .Applied
                && oldTarget.X == 12,
            "Fresh pin applies"
        );

        mutInv.Refresh();
        var defMissingDep = mutInv.InspectScenePatchFile(MovePatch(deps: "[\"missing-edit\"]")).Single();
        var defMissingTarget = mutInv.InspectScenePatchFile(MovePatch(path: "missing-object")).Single();
        Check(
            defMissingDep.MatchCount == 1
                && defMissingDep.Problems.Count > 0
                && defMissingTarget.MatchCount == 0
                && defMissingTarget.Problems.Count > 0
                && mutInv.InspectScenePatchFile("{broken").Single().Problems.Count > 0
                && mutable.MutationCalls == 1,
            "Scene patch inspection"
        );

        var mutationCount = mutable.MutationCalls;
        foreach (
            var change in new Action[]
            {
                () => mutable.Objects["p"] = new List<object>(),
                () => mutable.Objects["p"] = new List<object> { oldTarget, replacement },
                () => mutable.Maps = new[] { "another-map" },
            }
        )
        {
            mutable.Maps = new[] { "map", "layer" };
            mutable.Objects["p"] = new List<object> { oldTarget };
            mutable.BeforeCapture = change;
            Check(
                !new PatchEngine(mutable).Apply(patch).Outcomes["move"].Applied
                    && mutable.MutationCalls == mutationCount,
                "Post-capture invalidation"
            );
        }

        var bindings = new[] { "segment=original" };
        mutInv = BoxScene(out mutable, out oldTarget, () => bindings);
        expected = mutInv.Pin(mutInv.Entries.Single());
        bindings[0] = "segment=rebound";
        Check(
            !new PatchEngine(mutable)
                .Apply(patch, "pack", new Dictionary<string, InspectedTarget> { ["move"] = expected })
                .Outcomes["move"]
                .Applied
                && mutable.MutationCalls == 0,
            "Changed binding blocks edit"
        );
    }

    sealed class Stepped : FakeInspectionScene
    {
        public Action<int>? BeforeObservation;

        public override IEnumerable<SceneObservation> Discover() => DiscoverInSteps().OfType<SceneObservation>();

        public override IEnumerable<SceneObservation?> DiscoverInSteps()
        {
            for (var i = 0; i < Objects.Count; i++)
            {
                yield return null;
                BeforeObservation?.Invoke(i);
                yield return Objects[i];
            }
        }
    }

    sealed class Part
    {
        public required string Name;
        public FamilyId Family;
        public bool Gone,
            Active = true;
        public Part? Refers;
        public readonly object Handle = new object();
    }

    sealed class PartScene : FakeInspectionScene
    {
        public readonly List<Part> Parts = new List<Part>();
        public readonly List<string> Reads = new List<string>();
        public Part? FailingRead;

        Part Use(Part p, string what)
        {
            if (p.Gone)
                throw new InvalidOperationException("Gone: " + p.Name);
            Reads.Add(what + " " + p.Name);
            return p;
        }

        public override IEnumerable<SceneObservation> Discover() => DiscoverInSteps().OfType<SceneObservation>();

        public override IEnumerable<SceneObservation?> DiscoverInSteps()
        {
            var referrers = new Dictionary<Part, List<string>>();
            return DiscoveryWalk.Steps(
                () => Parts.ToArray(),
                p => !p.Gone,
                p =>
                {
                    if (ReferenceEquals(p, FailingRead))
                        return false;
                    var t = Use(p, "read").Refers;
                    if (t != null)
                    {
                        if (!referrers.TryGetValue(t, out var r))
                            referrers.Add(t, r = new List<string>());
                        r.Add("Referenced by " + p.Name);
                    }
                    return true;
                },
                () => Reads.Add("reads done"),
                p => Use(p, "classify").Family,
                () => Reads.Add("classified"),
                (p, family) =>
                    Obs(
                        Use(p, "observe").Handle,
                        p.Name,
                        "Component",
                        family,
                        p.Active,
                        null,
                        deps: referrers.TryGetValue(p, out var found) ? found.ToArray() : null,
                        referrers: found?.ToArray()
                    )
            );
        }
    }

    static void ComponentsLeavingDuringAPass()
    {
        var one = new Func<bool>(() => false);
        PartScene StepParts(
            int steps,
            out SceneInventory inv,
            out Part widget,
            out Part sign,
            out Part holder,
            out Part board
        )
        {
            var s = new PartScene();
            s.Parts.AddRange(
                new[]
                {
                    widget = new Part { Name = "Widget" },
                    sign = new Part { Name = "Sign", Family = FamilyId.TrackMarker },
                    holder = new Part { Name = "Holder", Refers = sign },
                    board = new Part { Name = "Board", Family = FamilyId.LocationSign },
                }
            );
            inv = new SceneInventory(s);
            inv.Refresh();
            for (var i = 0; i < steps; i++)
                inv.AdvanceFreshnessCheck(one);
            return s;
        }
        var parts = StepParts(0, out var inv, out var widget, out var sign, out var holder, out var board);
        Check(
            inv.Entries.Count == 2 && inv.Entries[0].Dependencies.Single() == "Referenced by Holder",
            "Walk observes referrers"
        );
        var whole = parts.Reads.ToArray();
        parts.Reads.Clear();
        for (var i = 0; i < 100 && (i == 0 || inv.CheckInProgress); i++)
            inv.AdvanceFreshnessCheck(one);
        Check(
            !inv.IsStale
                && parts.Reads.SequenceEqual(whole)
                && whole.SequenceEqual(
                    new[]
                    {
                        "read Widget",
                        "read Sign",
                        "read Holder",
                        "read Board",
                        "reads done",
                        "classify Widget",
                        "classify Sign",
                        "classify Holder",
                        "classify Board",
                        "classified",
                        "observe Sign",
                        "observe Board",
                    }
                ),
            "Walk order"
        );

        foreach (var steps in new[] { 5, 9 })
        {
            StepParts(steps, out inv, out widget, out sign, out holder, out board);
            widget.Gone = true;
            inv.AdvanceFreshnessCheck(() => true);
            Check(
                !inv.IsStale && !inv.CheckInProgress && inv.Pin(inv.Entries[0]) != null,
                "Unobserved widget leaving stays fresh"
            );
        }
        StepParts(9, out inv, out widget, out sign, out holder, out board);
        board.Gone = true;
        inv.AdvanceFreshnessCheck(() => true);
        Check(inv.IsStale && !String.IsNullOrEmpty(inv.StaleReason), "Observed leaving marks stale");

        StepParts(5, out inv, out widget, out sign, out holder, out board);
        holder.Gone = true;
        inv.AdvanceFreshnessCheck(() => true);
        Check(inv.IsStale && Refused(() => inv.Pin(inv.Entries[1])), "Referrer leaving marks stale");
        inv.Refresh();
        Check(
            !inv.IsStale && inv.StaleReason == null && inv.Entries[0].Dependencies.Count == 0,
            "Refresh clears referrer"
        );

        StepParts(0, out inv, out widget, out sign, out holder, out board);
        sign.Active = false;
        inv.AdvanceFreshnessCheck(() => true);
        Check(inv.IsStale, "Value change marks stale");
        parts = StepParts(0, out inv, out widget, out sign, out holder, out board);
        parts.Parts.Add(new Part { Name = "Late", Family = FamilyId.TrackMarker });
        inv.CheckFreshness();
        Check(inv.IsStale && !String.IsNullOrEmpty(inv.StaleReason), "Added candidate marks stale");
        parts = StepParts(0, out inv, out widget, out sign, out holder, out board);
        parts.Reads.Clear();
        parts.FailingRead = sign;
        Check(parts.Discover().Count() == 2 && parts.Reads.SequenceEqual(StoppedWalkReads), "Stopped owner walk");
    }

    sealed class PadInspection : FakeInspectionScene
    {
        public required SceneObservation Scanned;
        public SceneObservation? Current,
            Refreshed,
            Other,
            RetriedOther;
        public int Discoveries;

        public override IEnumerable<SceneObservation> Discover() => DiscoverInSteps();

        public override IEnumerable<SceneObservation> DiscoverInSteps()
        {
            var retry = ++Discoveries > 2;
            yield return retry && Refreshed != null ? Refreshed : Scanned;
            var other = retry ? RetriedOther : Other;
            if (other != null)
                yield return other;
        }

        public override SceneObservation? Observe(object handle, TargetIdentity identity) => Current;
    }

    static SceneObservation PadAt(
        object handle,
        string segment,
        double distance,
        string location,
        string path = "World/Crossing Pad",
        double? length = null
    ) =>
        new SceneObservation(
            handle,
            new TargetIdentity("BushnellWhittier-MapManager", path, "Track.TrackMarker", CrossingPadScene.Structure),
            FamilyId.CrossingPad,
            true,
            new double[] { 1, 2, 3 },
            new double[] { 0, 0, 0, 1 },
            BindingLines.Of(location),
            Array.Empty<string>(),
            Array.Empty<string>(),
            "Bind",
            new SceneObservationDetails
            {
                MarkerLocation = new TrackLocation(segment, "a", distance),
                MarkerSegmentLength = length,
            }
        );

    static void FreshnessConfirmsAChangedPadBinding()
    {
        var handle = new object();
        var original = PadAt(
            handle,
            "Sbye",
            85.445,
            "Marker segment=Sbye; end=A; distance=85.445; segment length=99.15"
        );
        var transient = PadAt(
            handle,
            "Spx4",
            29.1735,
            "Marker segment=Spx4; end=A; distance=29.1735; segment length=109.8501"
        );
        var changed = PadAt(handle, "Sbye", 80, "Marker segment=Sbye; end=A; distance=80; segment length=99.15");
        const string whittier = "World/Roads Whittier/Crossing Unprotected - Wye (2)/Crossing Pad";
        var whittierPad = new object();
        var lengthScene = new PadInspection
        {
            Scanned = original,
            Other = PadAt(
                whittierPad,
                "Spx4",
                29.1735,
                "Marker segment=Spx4; segment length=109.8501",
                whittier,
                109.8501
            ),
        };
        var lengthInv = new SceneInventory(lengthScene);
        lengthInv.Refresh();
        lengthScene.Other = PadAt(
            whittierPad,
            "Spx4",
            29.1735,
            "Marker segment=Spx4; segment length=200.1753",
            whittier,
            200.1753
        );
        lengthInv.CheckFreshness();
        Check(lengthInv.IsStale, "A segment length change marks stale");

        foreach (var stepped in new[] { false, true })
        {
            SceneInventory Compare(SceneObservation retried)
            {
                var scene = new PadInspection
                {
                    Scanned = original,
                    Current = transient,
                    Refreshed = retried,
                };
                var inv = new SceneInventory(scene);
                inv.Refresh();
                scene.Scanned = transient;
                if (stepped)
                    inv.AdvanceFreshnessCheck(() => true);
                else
                    inv.CheckFreshness();
                return inv;
            }
            var recovered = Compare(original);
            Check(
                !recovered.IsStale && recovered.PinCompared(recovered.Entries.Single()) != null,
                "Matching retry pins"
            );
            var stale = Compare(changed);
            Check(stale.IsStale, "Persistent pad change blocks");
        }
    }

    static void PadFreshnessChecksTheOtherEntriesOnRetry()
    {
        var handle = new object();
        var sign = new object();
        var original = PadAt(handle, "Sbye", 50, "Marker segment=Sbye");
        var transient = PadAt(handle, "Spx4", 50, "Marker segment=Spx4");
        foreach (var stepped in new[] { false, true })
        {
            var scene = new PadInspection
            {
                Scanned = original,
                Current = transient,
                Refreshed = original,
                Other = Thing(sign, "Sign"),
                RetriedOther = Thing(sign, "Sign", active: false),
            };
            var inv = new SceneInventory(scene);
            inv.Refresh();
            scene.Scanned = transient;
            if (stepped)
                inv.AdvanceFreshnessCheck(() => true);
            else
                inv.CheckFreshness();
            Check(inv.IsStale, "Recovered pad still reports unrelated change");
        }
    }

    static void StaleNoticePromisesOnlyWhatPinRefuses()
    {
        var scene = new Scene();
        var box = new Box { X = 7 };
        scene.Objects["p"] = new List<object> { box };
        object handle = box;
        scene.Observations = () =>
            new[] { Obs(handle, "p", "Culler", FamilyId.LocationSign, true, box.Position, ops: "Fixed placement") };
        var inv = new SceneInventory(scene);
        Check(
            Refused(() =>
                inv.Pin(Obs(handle, "p", "Culler", FamilyId.LocationSign, true, box.Position, ops: "Fixed placement"))
            ),
            "Unscanned refuses Pin"
        );
        inv.Refresh();
        var first = inv.Entries.Single();
        Check(inv.Pin(first) != null, "Refreshed pins regardless of definitions");
        inv.Refresh();
        var refreshed = inv.Entries.Single();
        Check(inv.Pin(refreshed) != null && Refused(() => inv.Pin(first)), "Refresh retires the earlier observation");
        handle = new object();
        inv.CheckFreshness();
        Check(inv.IsStale && Refused(() => inv.Pin(refreshed)), "Replaced object refuses Pin");
        inv.Refresh();
        box.X = 8;
        inv.CheckFreshness();
        Check(inv.IsStale && Refused(() => inv.Pin(inv.Entries.Single())), "Stale refuses Pin");
    }

    static void SteppedFreshness()
    {
        var one = new Func<bool>(() => false);
        Stepped Scene(out SceneInventory inv, int steps = 0)
        {
            var s = new Stepped();
            foreach (var path in new[] { "A", "B", "C" })
                s.Objects.Add(Thing(new object(), path));
            inv = new SceneInventory(s);
            inv.Refresh();
            for (var i = 0; i < steps; i++)
                inv.AdvanceFreshnessCheck(one);
            return s;
        }
        void Drain(SceneInventory inv)
        {
            for (var i = 0; i < 20 && inv.CheckInProgress; i++)
                inv.AdvanceFreshnessCheck(one);
        }

        var stepped = Scene(out var checkedInv, 1);
        var snapshot = checkedInv.Entries;
        Check(checkedInv.CheckInProgress && !checkedInv.IsStale, "Single unit");
        var budget = 2;
        checkedInv.AdvanceFreshnessCheck(() => budget-- > 0);
        Check(checkedInv.CheckInProgress, "Budgeted");
        Drain(checkedInv);
        Check(
            !checkedInv.CheckInProgress && !checkedInv.IsStale && ReferenceEquals(snapshot, checkedInv.Entries),
            "Completed pass"
        );
        checkedInv.AdvanceFreshnessCheck(one);
        Check(checkedInv.CheckInProgress, "Starts next pass");
        checkedInv.CancelFreshnessCheck();
        Check(!checkedInv.CheckInProgress && !checkedInv.IsStale, "Cancel pass");

        stepped = Scene(out checkedInv, 2);
        var inspected = checkedInv.Entries[2];
        stepped.Objects[2] = Changed(stepped.Objects[2]);
        Check(!checkedInv.IsStale, "Unreached change");
        Drain(checkedInv);
        Check(
            checkedInv.IsStale
                && !checkedInv.CheckInProgress
                && ReferenceEquals(checkedInv.Entries[2], inspected)
                && inspected.Active,
            "Ahead change"
        );
        checkedInv.AdvanceFreshnessCheck(() => true);
        Check(checkedInv.IsStale, "Stale stays stale");
        checkedInv.Refresh();
        Check(!checkedInv.IsStale && !checkedInv.Entries[2].Active, "Refresh updates");

        stepped = Scene(out checkedInv, 4);
        stepped.Objects[0] = Changed(stepped.Objects[0]);
        Check(
            checkedInv.CheckInProgress && Refused(() => checkedInv.Pin(checkedInv.Entries[2])) && checkedInv.IsStale,
            "Pin catches behind change"
        );

        stepped = Scene(out checkedInv, 4);
        stepped.Objects[0] = Changed(stepped.Objects[0]);
        Drain(checkedInv);
        Check(!checkedInv.IsStale, "Behind change missed on current pass");
        for (var i = 0; i < 20 && !checkedInv.IsStale; i++)
            checkedInv.AdvanceFreshnessCheck(one);
        Check(checkedInv.IsStale, "Next pass catches behind change");

        stepped = Scene(out checkedInv, 4);
        Check(
            checkedInv.Pin(checkedInv.Entries[1]) != null && checkedInv.CheckInProgress && !checkedInv.IsStale,
            "Mid-pass Pin"
        );

        foreach (
            Action<Stepped> mutate in new Action<Stepped>[]
            {
                s => s.Objects.Add(Thing(new object(), "D")),
                s => s.Objects.RemoveAt(2),
                s => s.Objects[1] = Thing(new object(), "B"),
                s => s.Objects.Add(s.Objects[0]),
                s =>
                    s.BeforeObservation = i =>
                    {
                        if (i == 2)
                            s.Maps = new[] { "another-map" };
                    },
                s =>
                    s.BeforeObservation = i =>
                    {
                        if (i == 1)
                            throw new InjectedFailureException("injected");
                    },
            }
        )
        {
            stepped = Scene(out checkedInv, 1);
            mutate(stepped);
            checkedInv.AdvanceFreshnessCheck(() => true);
            Check(checkedInv.IsStale && !checkedInv.CheckInProgress, "Pass mutation/failure");
        }

        stepped = Scene(out checkedInv);
        stepped.Maps = new[] { "another-map" };
        checkedInv.AdvanceFreshnessCheck(one);
        Check(checkedInv.IsStale, "Map change");
        stepped = Scene(out checkedInv);
        checkedInv.AdvanceFreshnessCheck(() => throw new InjectedFailureException("injected"));
        Check(checkedInv.IsStale && !checkedInv.CheckInProgress, "Budget failure");

        stepped = Scene(out checkedInv, 4);
        stepped.Objects.RemoveAt(2);
        checkedInv.Refresh();
        Check(!checkedInv.CheckInProgress && !checkedInv.IsStale && checkedInv.Entries.Count == 2, "Refresh ends pass");
        CompletePass(checkedInv);
        Check(!checkedInv.IsStale, "Fresh pass after refresh");

        stepped = Scene(out checkedInv, 1);
        stepped.BeforeObservation = _ => throw new InjectedFailureException("injected");
        Check(
            Refused(() =>
            {
                try
                {
                    checkedInv.Refresh();
                }
                catch (Exception e)
                {
                    throw new InvalidOperationException(e.Message);
                }
            }) && !checkedInv.CheckInProgress,
            "Failed refresh ends pass"
        );

        var plain = Fixture();
        plain.Objects.Add(Thing(new object(), "A"));
        plain.Objects.Add(Thing(new object(), "B"));
        var plainInv = new SceneInventory(plain);
        plainInv.Refresh();
        plainInv.AdvanceFreshnessCheck(one);
        Check(plainInv.CheckInProgress && !plainInv.IsStale, "Plain scene stepped");
        plain.Objects[1] = Changed(plain.Objects[1]);
        plainInv.AdvanceFreshnessCheck(() => true);
        Check(plainInv.IsStale, "Plain scene detects change");
    }

    static void FreshnessBoundary()
    {
        foreach (
            var (field, writableInstance, notSerialized, isPublic, serializeField, serialized) in new[]
            {
                ("public", true, false, true, false, true),
                ("private with SerializeField", true, false, false, true, true),
                ("private", true, false, false, false, false),
                ("public NonSerialized", true, true, true, false, false),
                ("public readonly, const or static", false, false, true, false, false),
                ("static with SerializeField", false, false, false, true, false),
            }
        )
            Check(
                ReferenceScan.IsSerialized(writableInstance, notSerialized, isPublic, serializeField) == serialized,
                "Serialized field: " + field
            );
        Check(
            new ReferenceField("f", true, () => new object()).Serialized
                && !new ReferenceField("f", true, () => new object(), false).Serialized
                && ReferenceField.ForOwner("f", true, o => null).Serialized
                && !ReferenceField.ForOwner("f", true, o => null, false).Serialized,
            "Serialized flag"
        );
        foreach (
            var (activeSelf, listedByCuller, cullerShows, enabled) in new[]
            {
                (true, false, false, true),
                (false, false, false, false),
                (true, true, true, true),
                (true, true, false, true),
                (false, true, false, true),
                (false, true, true, false),
            }
        )
            Check(
                ActivityApartFromCulling.Enabled(activeSelf, listedByCuller, cullerShows) == enabled,
                "Enabled: " + activeSelf + ", " + listedByCuller + ", " + cullerShows
            );
        (bool Enabled, bool Culled) Link(bool enabled, bool culled) => (enabled, culled);
        foreach (
            var (name, chain, active) in new (string, (bool Enabled, bool Culled)[], bool)[]
            {
                ("empty chain", Array.Empty<(bool Enabled, bool Culled)>(), true),
                ("all active", new[] { Link(true, false), Link(true, true) }, true),
                ("culled link off", new[] { Link(true, false), Link(false, true) }, true),
                ("unculled link off", new[] { Link(false, false), Link(true, true) }, false),
            }
        )
            Check(ActivityApartFromCulling.InHierarchy(chain) == active, "Activity apart from culling: " + name);

        object bell = new object(),
            post = new object(),
            signal = new object(),
            board = new object(),
            marker = new object();
        SceneObservation Bell(
            bool on,
            string dep = "Component Crossing Bell [Audio.IntegerLoopingPlayer]",
            bool active = true
        ) =>
            Obs(
                bell,
                "World/Crossing Bell",
                "Audio.IntegerLoopingPlayer",
                FamilyId.CrossingBell,
                active,
                null,
                deps: new[] { dep },
                referrers: new[] { dep },
                runtime: new[] { "Crossing Bell [Audio.IntegerLoopingPlayer] enabled=" + on }
            );
        SceneObservation Referenced(string[]? runtime, bool serialized = true) =>
            Obs(
                bell,
                "World/Bell",
                "Audio.Player",
                FamilyId.CrossingBell,
                true,
                null,
                deps: serialized ? BellReferenceDependency : null,
                referrers: serialized ? BellReferenceDependency : null,
                runtime: runtime
            );
        SceneObservation Post(double x, string binding = "Marker segment=S1; end=A; distance=10") =>
            Obs(
                post,
                "World/Mile Posts/T-60",
                "Helpers.MilePost",
                FamilyId.Milepost,
                true,
                new[] { x, 633.25, 441.5 },
                new[] { binding }
            );
        var culled = new[] { false, true, false };
        SceneObservation Signal(params bool[] on) =>
            Obs(
                signal,
                "Crossing/Signal 1/Signal 1",
                "Lamp",
                FamilyId.CrossingMast,
                ActivityApartFromCulling.InHierarchy(on.Select((a, i) => Link(a, culled[i]))),
                null,
                runtime: new[] { "Culled object active=" + on[1] }
            );
        SceneObservation Origin(object handle, string path, double[] scenePosition, double[] offset, bool moves) =>
            Obs(
                handle,
                path,
                "Component",
                FamilyId.SceneObject,
                true,
                MapOrigin.Position(scenePosition, offset, moves)
            );
        double[] none = new double[3],
            shifted =  { -1500, 0, 500 };
        var cases = new (string Name, SceneObservation Before, SceneObservation After, bool Stale)[]
        {
            ("runtime toggle", Bell(true), Bell(false), false),
            ("dependency change", Bell(false), Bell(false, "Component Crossing Bell [Audio.OtherPlayer]"), true),
            ("activity change", Bell(false), Bell(false, active: false), true),
            ("runtime reference", Referenced(null), Referenced(RuntimeReferenceState), false),
            ("pooled runtime children", Referenced(null), Referenced(PooledRuntimeChildrenState), false),
            ("removed serialized reference", Referenced(null), Referenced(null, serialized: false), true),
            ("origin rounding", Post(25692.9766), Post(25692.9785), false),
            ("10 cm move", Post(25692.9766), Post(25693.0766), true),
            ("binding change", Post(25693.0766), Post(25693.0766, "Marker segment=S2; end=A; distance=10"), true),
            ("culler toggles a culled link", Signal(true, true, true), Signal(true, false, true), false),
            ("signal off", Signal(true, true, true), Signal(false, true, true), true),
            ("ancestor off", Signal(true, true, true), Signal(true, true, false), true),
            (
                "origin shift on an object that moves with it",
                Origin(board, "World/board", new double[] { 10, 0, 20 }, none, true),
                Origin(board, "World/board", new double[] { -1490, 0, 520 }, shifted, true),
                false
            ),
            (
                "origin shift on an object that stays",
                Origin(marker, "Setups/marker", new double[] { 5, 0, 5 }, none, false),
                Origin(marker, "Setups/marker", new double[] { 5, 0, 5 }, shifted, false),
                false
            ),
            (
                "move after an origin shift",
                Origin(board, "World/board", new double[] { 10, 0, 20 }, none, true),
                Origin(board, "World/board", new double[] { -1490, 0, 521 }, shifted, true),
                true
            ),
            (
                "move of an object outside the origin",
                Origin(marker, "Setups/marker", new double[] { 5, 0, 5 }, none, false),
                Origin(marker, "Setups/marker", new double[] { 6, 0, 5 }, shifted, false),
                true
            ),
        };
        foreach (var (name, before, after, stale) in cases)
        foreach (var stepped in new[] { false, true })
        {
            var fixture = Fixture();
            fixture.Objects.Add(before);
            var inv = new SceneInventory(fixture);
            inv.Refresh();
            var inspected = inv.Entries.Single();
            fixture.Objects[0] = after;
            if (stepped)
                CompletePass(inv);
            else
                inv.CheckFreshness();
            Check(
                inv.IsStale == stale && inspected.Matches(after) != stale && (stale || inv.Pin(inspected) != null),
                name + (stepped ? ", stepped" : "")
            );
        }
    }

    static void BindingProblemsFollowTheGame()
    {
        Check(
            BindingRules.Need("Generic", true, false) == BindingNeed.Required
                && BindingRules.Need("Crossing", false, false) == BindingNeed.Required
                && BindingRules.Need("Generic", false, true) == BindingNeed.ReadAnyway
                && BindingRules.Need("Crossing", true, true) == BindingNeed.ReadAnyway
                && BindingRules.Need("Generic", false, false) == BindingNeed.Optional
                && BindingRules.Need("PassengerStop", false, false) == BindingNeed.Optional
                && BindingRules.Need("Flare", false, false) == BindingNeed.Never
                && !BindingRules.Listed("Signal", false, false)
                && !BindingRules.Listed("Generic", true, false)
                && !BindingRules.Listed("Generic", false, true)
                && BindingRules.Listed("Generic", false, false)
                && BindingRules.Listed("Crossing", false, false)
                && SceneFamilies.OfMarker("Generic", false) == FamilyId.TrackMarker
                && SceneFamilies.OfMarker("Crossing", true) == FamilyId.CrossingPad
                && SceneFamilies.OfMarker("Generic", true) == FamilyId.CrossingPad,
            "Binding Need/Listed/Family"
        );
        foreach (var other in new[] { "Signal", "Crossing", "Flare", "PassengerStop" })
            Check(SceneFamilies.OfMarker(other, false) == FamilyId.None, "Unclaimed " + other);
    }

    sealed class TargetedScene : SceneTargetHandler, IInspectionScene
    {
        public readonly Scene Inner = new Scene();
        public override IEnumerable<string> MapIds => Inner.MapIds;

        public IEnumerable<SceneObservation> Discover() => Inner.Discover();

        public IEnumerable<SceneObservation> DiscoverInSteps() => Discover();

        public SceneObservation? Observe(object handle, TargetIdentity identity) =>
            Inner.Discover().FirstOrDefault(o => ReferenceEquals(o.Handle, handle));

        public IEnumerable<SceneObservation?>? ObserveRelated(object handle, TargetIdentity identity) => null;

        public bool Present(object handle) => false;

        public IEnumerable<UnlistedRule?> CheckedObjects() => Array.Empty<UnlistedRule?>();

        public object? HolderOf(object handle) => null;

        public IReadOnlyList<FamilyId>? FamiliesBelow(object handle) => null;

        public override Capability Capability => Inner.Capability;

        public override IReadOnlyList<object> Resolve(TargetIdentity identity) => Inner.Resolve(identity);

        public override void Preflight(object target) => Inner.Preflight(target);

        public override object Capture(object target) => Inner.Capture(target);

        public override ObjectState Read(object target) => Inner.Read(target);

        public override void Apply(object target, ObjectState state) => Inner.Apply(target, state);

        public override bool Restore(object target, object snapshot) => Inner.Restore(target, snapshot);
    }

    static TargetedScene TargetedBox(out Box box)
    {
        var scene = new TargetedScene();
        var b = box = new Box { X = 7 };
        scene.Inner.Objects["p"] = new List<object> { b };
        scene.Inner.Observations = () =>
            new[] { Obs(b, "p", "Culler", FamilyId.LocationSign, true, b.Position, ops: "Fixed placement") };
        return scene;
    }

    static void EveryPinGuardsTheEdit()
    {
        InspectedTarget AfterPass(SceneInventory inv, bool validateEvery)
        {
            var passes = inv.CompletedPasses;
            CompletePass(inv);
            return inv.PinAfterPass(inv.Entries.Single(), passes, validateEvery);
        }
        var pins = new (string Name, Func<SceneInventory, InspectedTarget> Pin)[]
        {
            ("Pin", inv => inv.Pin(inv.Entries.Single())),
            ("PinForEdit", inv => inv.PinForEdit(inv.Entries.Single())),
            ("PinAfterPass", inv => AfterPass(inv, false)),
            ("PinAfterPass validating every object", inv => AfterPass(inv, true)),
            ("PinCompared", inv => inv.PinCompared(inv.Entries.Single())),
            ("PinCompared on a reobserved entry", inv =>
                inv.PinCompared(
                    inv.Reobserved(inv.Entries.Single()) ?? throw new InvalidOperationException("not reobserved")
                )
            ),
        };
        foreach (var targeted in new[] { false, true })
        foreach (var (name, pin) in pins)
        foreach (var changed in new[] { false, true })
        {
            Box box;
            Scene inner;
            SceneTargetHandler handler;
            SceneInventory inv;
            if (targeted)
            {
                var scene = TargetedBox(out box);
                inner = scene.Inner;
                handler = scene;
                inv = new SceneInventory(scene);
                inv.Refresh();
            }
            else
            {
                inv = BoxScene(out inner, out box);
                handler = inner;
            }
            var token = pin(inv);
            var mutations = inner.MutationCalls;
            if (changed)
                inner.BeforeCapture = () => box.Position[1] = 99;
            var outcome = new PatchEngine(handler)
                .Apply(MovePatch(), "pack", new Dictionary<string, InspectedTarget> { ["move"] = token })
                .Outcomes["move"];
            inner.BeforeCapture = null;
            Check(
                changed
                    ? !outcome.Applied && inner.MutationCalls == mutations && box.X == 7
                    : outcome.Applied && box.X == 12,
                name + (targeted ? ", targeted scene" : ", whole scene") + (changed ? ", changed before capture" : "")
            );
        }
    }

    static void PinsRefuseWhatChanged()
    {
        var scene = TargetedBox(out var box);
        var inv = new SceneInventory(scene);
        inv.Refresh();
        var passes = inv.CompletedPasses;
        Check(
            Refused(() => inv.PinAfterPass(inv.Entries.Single(), passes)),
            "PinAfterPass refuses before the pass completes"
        );
        CompletePass(inv);
        var before = inv.Entries.Single();
        Check(
            new PatchEngine(scene)
                .Apply(
                    MovePatch(),
                    "pack",
                    new Dictionary<string, InspectedTarget> { ["move"] = inv.PinAfterPass(before, passes) }
                )
                .Outcomes["move"]
                .Applied,
            "Pinned edit applies"
        );
        var after = inv.Reobserved(before);
        Check(
            after != null
                && !ReferenceEquals(after, before)
                && ReferenceEquals(inv.Entries.Single(), after)
                && after.Position[0] == 12
                && !inv.IsStale,
            "Reobserve takes the edited state"
        );
        inv.CheckFreshness();
        Check(!inv.IsStale && inv.Reobserved(before) == null, "Reobserved entry agrees and replaces the old one");

        passes = inv.CompletedPasses;
        CompletePass(inv);
        var entry = inv.Entries.Single();
        inv.PinAfterPass(entry, passes, true).Validate(scene, entry.Identity, box);
        box.Position[2] = 50;
        Check(
            Refused(() => inv.PinAfterPass(entry, passes, true).Validate(scene, entry.Identity, box)),
            "Validate refuses a changed object"
        );
        inv.Refresh();
        passes = inv.CompletedPasses;
        entry = inv.Entries.Single();
        box.Position[2] = 60;
        CompletePass(inv);
        Check(
            inv.IsStale && Refused(() => inv.PinAfterPass(entry, passes)) && Refused(() => inv.PinCompared(entry)),
            "A stale pass refuses every pin"
        );
    }

    static void PlacementsKeepTheirMapPosition()
    {
        var sign = new[] { 25692.9765625, 633.4856, 441.8125 };
        var shiftedSign = new[] { 40192.9765625, 633.4856, 9941.8125 };
        var starter = new[] { 4174.06, 528.62, 5327.77 };
        var offset = new double[] { -4500, 0, -5500 };
        var map = new double[] { 1000, 500, 2000 };
        foreach (
            var (name, mapPosition, scenePosition, originOffset, moves) in new[]
            {
                ("sign without an origin shift", sign, sign, new double[3], true),
                ("sign after an origin shift", sign, shiftedSign, new[] { 14500d, 0, 9500 }, true),
                ("starter outside the moving origin", starter, starter, offset, false),
                ("map point inside the moving origin", map, new double[] { -3500, 500, -3500 }, offset, true),
            }
        )
            Check(
                MapOrigin.Position(scenePosition, originOffset, moves).SequenceEqual(mapPosition)
                    && MapOrigin.ScenePosition(mapPosition, originOffset, moves).SequenceEqual(scenePosition),
                "Recorded coordinates: " + name
            );
        foreach (
            Action invalid in new Action[]
            {
                () => MapOrigin.Position(map, new double[2], true),
                () => MapOrigin.ScenePosition(map, new double[2], true),
            }
        )
        {
            var refused = false;
            try
            {
                invalid();
            }
            catch (ArgumentException)
            {
                refused = true;
            }
            Check(refused, "Invalid offset throws");
        }
        var change = new double[] { -1500, 0, 500 };
        var moved = offset.Select((v, i) => v + change[i]).ToArray();
        var before = MapOrigin.ScenePosition(starter, offset, true);
        var shifted = before.Select((v, i) => v + change[i]).ToArray();
        Check(
            before.Select((v, i) => Math.Abs(v - new double[] { -325.94, 528.62, -172.23 }[i])).Max() < 1e-9
                && shifted.Select((v, i) => Math.Abs(v - MapOrigin.ScenePosition(starter, moved, true)[i])).Max() < 1e-9
                && MapOrigin.ScenePosition(starter, moved, false).SequenceEqual(starter),
            "Mark position"
        );
    }

    sealed class RelatedScene : FakeInspectionScene
    {
        public List<SceneObservation> All = new List<SceneObservation>();
        public Func<object, IEnumerable<SceneObservation>>? Related;

        public override IEnumerable<SceneObservation> Discover() => All.ToArray();

        public override SceneObservation? Observe(object handle, TargetIdentity identity) =>
            All.FirstOrDefault(o => ReferenceEquals(o.Handle, handle));

        public override IEnumerable<SceneObservation> ObserveRelated(object handle, TargetIdentity identity) =>
            NotNull(Related)(handle);

        public override bool Present(object handle) => All.Any(o => ReferenceEquals(o.Handle, handle));
    }

    static void AnOwnEditTakesItsRelatedObservations()
    {
        object crossing = new object(),
            bell = new object(),
            other = new object(),
            span = new object();
        SceneObservation Of(object handle, string path, string binding) =>
            Obs(handle, path, "Component", FamilyId.SceneObject, true, null, bindings: new[] { binding });
        var scene = new RelatedScene();
        scene.All.AddRange(
            new[]
            {
                Of(crossing, "crossing", "detection spans"),
                Of(bell, "crossing/bell", "detection spans"),
                Of(other, "other", "none"),
            }
        );
        scene.Related = _ => scene.All.Where(o => !ReferenceEquals(o.Handle, other)).ToArray();
        var inv = new SceneInventory(scene);
        inv.Refresh();
        var unrelated = inv.Entries[2];

        scene.All[0] = Of(crossing, "crossing", "selected tracks");
        scene.All[1] = Of(bell, "crossing/bell", "selected tracks");
        scene.All.Add(Of(span, "owned/span", "span"));
        var updated = inv.Reobserved(inv.Entries[0]);
        Check(
            updated != null
                && updated.Bindings[0] == "selected tracks"
                && inv.Entries.Count == 4
                && inv.Entries.Any(e => ReferenceEquals(e, unrelated)),
            "Related add"
        );
        inv.CheckFreshness();
        Check(!inv.IsStale, "Fresh after add");
        CompletePass(inv);
        Check(!inv.IsStale, "Stepped fresh after add");

        scene.All.RemoveAt(3);
        scene.All[0] = Of(crossing, "crossing", "detection spans");
        scene.All[1] = Of(bell, "crossing/bell", "detection spans");
        updated = inv.Reobserved(updated);
        Check(
            updated != null && inv.Entries.Count == 3 && inv.Entries.Any(e => ReferenceEquals(e, unrelated)),
            "Related remove"
        );
        inv.CheckFreshness();
        Check(!inv.IsStale, "Fresh after remove");

        scene.All[2] = Of(other, "other", "changed");
        inv.Reobserved(updated);
        inv.CheckFreshness();
        Check(inv.IsStale && inv.Reobserved(Of(crossing, "crossing", "x")) == null, "Unrelated change detected");

        scene.Related = handle =>
            scene.All.Where(o => ReferenceEquals(o.Handle, other) == ReferenceEquals(handle, other));
        inv.Refresh();
        scene.All[0] = Of(crossing, "crossing", "no track");
        scene.All[2] = Of(other, "other", "changed again");
        var several = inv.ReobserveRelated(inv.Entries);
        Check(
            several.Count == 3 && several.All(entry => inv.Entries.Any(now => ReferenceEquals(now, entry.Now))),
            "Several objects are observed together"
        );
        inv.CheckFreshness();
        Check(!inv.IsStale && inv.Entries.Count == 3, "Fresh after several");

        var targeted = TargetedBox(out var box);
        var single = new SceneInventory(targeted);
        single.Refresh();
        box.X = 9;
        Check(single.Reobserved(single.Entries.Single())?.Position[0] == 9, "Single-object fallback");
    }

    static void MatchesComparesTheObservedState()
    {
        var handle = new object();
        var refTarget = new TargetIdentity("scene", "World/Owner", "Comp", "struct", "pad1")
        {
            MarkerId = "M1",
            MapPosition = new[] { 10.25, 20.5 },
        };
        var refTargetSame = new TargetIdentity("scene", "World/Owner", "Comp", "struct", "pad1")
        {
            MarkerId = "M1",
            MapPosition = new[] { 10.25, 20.5 },
        };
        var refTargetDiff = new TargetIdentity("scene", "World/Owner", "Comp", "struct", "pad1")
        {
            MarkerId = "M2",
            MapPosition = new[] { 10.25, 20.5 },
        };
        var loc = new TrackLocation("S1", "a", 12.5);
        var twoCars = new[] { new SetupReader("ewh-steam", 0, 1, TwoCarsAB, false) };
        SceneObservation Make(
            string scene = "scene",
            string path = "World/Obj",
            string comp = "Comp",
            string structure = "struct",
            FamilyId family = FamilyId.SceneObject,
            string? groupPath = "World/Group",
            bool separatePart = false,
            bool active = true,
            double? padLength = 4.5,
            double[]? rot = null,
            string[]? bindings = null,
            string[]? deps = null,
            string[]? problems = null,
            string ops = "Ops",
            string[]? notes = null,
            string? only = null,
            string[]? info = null,
            string markerId = "MK1",
            ReferenceStatus markerIdStatus = ReferenceStatus.Observed,
            TrackLocation? markerLoc = null,
            ReferenceStatus markerLocStatus = ReferenceStatus.Observed,
            double? segLen = 50.0,
            ObservedReference[]? conn = null,
            ObservedReference[]? depRefs = null,
            HierarchyReference[]? hier = null,
            ObservedReference[]? cov = null,
            InspectionProblem[]? probDetails = null,
            string[]? runtime = null,
            bool? enabled = null,
            string storage = "Logs",
            SetupReader[]? readers = null,
            Refusal? refusal = null,
            DetectionFault[]? faults = null,
            InspectionFact[]? facts = null,
            bool batched = false,
            bool crossbuck = false
        ) =>
            new SceneObservation(
                handle,
                new TargetIdentity(scene, path, comp, structure),
                family,
                active,
                ComparedPosition,
                rot ?? ComparedRotation,
                BindingLines.Of(bindings ?? ComparedBindings),
                deps ?? ComparedDependencies,
                problems ?? Array.Empty<string>(),
                ops,
                new SceneObservationDetails
                {
                    GroupPath = groupPath,
                    SeparatePart = separatePart,
                    PadLength = padLength,
                    Notes = notes ?? ComparedNotes,
                    InspectionOnly = only,
                    Information = info ?? ComparedInformation,
                    MarkerId = markerId,
                    MarkerIdStatus = markerIdStatus,
                    MarkerLocation = markerLoc ?? loc,
                    MarkerLocationStatus = markerLocStatus,
                    MarkerSegmentLength = segLen,
                    ConnectionReferences = conn
                        ?? new[]
                        {
                            ObservedReference.ForLocation(ReferenceRole.LowerEndpoint, loc, ReferenceStatus.Observed),
                        },
                    DependencyReferences = depRefs
                        ?? new[]
                        {
                            ObservedReference.ForTarget(ReferenceRole.Controller, refTarget, ReferenceStatus.Observed),
                        },
                    HierarchyDependencies = hier
                        ?? new[] { new HierarchyReference(refTarget, HierarchyReferenceKind.Component) },
                    CoverageReferences = cov
                        ?? new[]
                        {
                            ObservedReference.ForId(
                                ReferenceRole.SpanId,
                                ReferenceKind.Span,
                                "SP1",
                                ReferenceStatus.Observed
                            ),
                        },
                    ProblemDetails = probDetails
                        ?? new[]
                        {
                            new InspectionProblem("P1", InspectionProblemKind.MarkerBinding, readsWhenDisabled: true),
                        },
                    RuntimeState = runtime ?? ComparedRuntimeState,
                    Enabled = enabled ?? true,
                    Storage = storage,
                    SetupReaders = readers ?? twoCars,
                    Refusal = refusal ?? new Refusal(RefusalCode.Structure, "first wording"),
                    DetectionFaults = faults ?? OutsideItsSegment(50).Faults,
                    Facts = facts,
                    BatchedLake = batched,
                    Crossbuck = crossbuck,
                }
            );

        var baseline = Make();
        Assert(
            new[] { 50.0, 55 }.All(upper =>
                OutsideItsSegment(upper).Faults.Single().Kind == DetectionFaultKind.UpperEndOutsideSegment
            ),
            "Both span ends lie outside the same segment"
        );
        var variants = new (string Name, SceneObservation Candidate, bool ExpectMatch)[]
        {
            (
                "identical copy",
                Make(
                    depRefs: new[]
                    {
                        ObservedReference.ForTarget(ReferenceRole.Controller, refTargetSame, ReferenceStatus.Observed),
                    },
                    hier: new[] { new HierarchyReference(refTargetSame, HierarchyReferenceKind.Component) }
                ),
                true
            ),
            (
                "excluded RuntimeState/Enabled/Storage",
                Make(runtime: ChangedRuntimeState, enabled: false, storage: "Coal"),
                true
            ),
            ("scene", Make(scene: "other"), false),
            ("path", Make(path: "World/Other"), false),
            ("component", Make(comp: "Other"), false),
            ("structure", Make(structure: "other"), false),
            ("family", Make(family: FamilyId.ChildObject), false),
            ("groupPath", Make(groupPath: null), false),
            ("separatePart", Make(separatePart: true), false),
            ("active", Make(active: false), false),
            ("padLength", Make(padLength: 5.0), false),
            ("rotation", Make(rot: TurnedComparedRotation), false),
            ("bindings", Make(bindings: ChangedBindings), false),
            (
                "other wording",
                Make(
                    deps: ChangedDependencies,
                    ops: "Other",
                    notes: ChangedNotes,
                    info: ChangedInformation,
                    probDetails: new[]
                    {
                        new InspectionProblem("P2", InspectionProblemKind.MarkerBinding, readsWhenDisabled: true),
                    }
                ),
                true
            ),
            ("refusal", Make(refusal: new Refusal(RefusalCode.SharedPath, "first wording")), false),
            ("refusal reason", Make(refusal: new Refusal(RefusalCode.Structure, "second reason")), false),
            (
                "a scene field became unreadable",
                Make(facts: new[] { new InspectionFact(InspectionFactKind.UnreadSceneFields, "1") }),
                false
            ),
            (
                "a check failed",
                Make(facts: new[] { new InspectionFact(InspectionFactKind.CheckUnavailable, "read failed") }),
                false
            ),
            (
                "a marker segment stopped resolving",
                Make(facts: new[] { new InspectionFact(InspectionFactKind.MarkerSegment, "S1", "false") }),
                false
            ),
            ("one more note", Make(notes: TwoNotes), false),
            ("a span end moved on its segment", Make(faults: OutsideItsSegment(55).Faults.ToArray()), false),
            ("batched lake", Make(batched: true), false),
            ("crossbuck", Make(crossbuck: true), false),
            ("no detection faults", Make(faults: Array.Empty<DetectionFault>()), false),
            (
                "another detection fault",
                Make(faults: new[] { new DetectionFault(0, CircuitRole.Island, DetectionFaultKind.MissingSpan, 40) }),
                false
            ),
            (
                "another segment length",
                Make(faults: new[] { new DetectionFault(0, CircuitRole.Island, DetectionFaultKind.NoRoute, 41) }),
                false
            ),
            ("inspectionOnly", Make(only: "Read only"), false),
            ("markerId", Make(markerId: "MK2"), false),
            ("markerIdStatus", Make(markerIdStatus: ReferenceStatus.Ambiguous), false),
            ("markerLocation", Make(markerLoc: new TrackLocation("S2", "a", 12.5)), false),
            ("markerLocationStatus", Make(markerLocStatus: ReferenceStatus.Missing), false),
            ("markerSegmentLength", Make(segLen: 60.0), false),
            (
                "connectionReferences",
                Make(
                    conn: new[]
                    {
                        ObservedReference.ForLocation(
                            ReferenceRole.LowerEndpoint,
                            new TrackLocation("S1", "b", 12.5),
                            ReferenceStatus.Observed
                        ),
                    }
                ),
                false
            ),
            (
                "dependencyReferences target key",
                Make(
                    depRefs: new[]
                    {
                        ObservedReference.ForTarget(ReferenceRole.Controller, refTargetDiff, ReferenceStatus.Observed),
                    }
                ),
                false
            ),
            (
                "hierarchyDependencies target key",
                Make(hier: new[] { new HierarchyReference(refTargetDiff, HierarchyReferenceKind.Component) }),
                false
            ),
            (
                "coverageReferences",
                Make(
                    cov: new[]
                    {
                        ObservedReference.ForId(
                            ReferenceRole.SpanId,
                            ReferenceKind.Span,
                            "SP2",
                            ReferenceStatus.Observed
                        ),
                    }
                ),
                false
            ),
            (
                "problemKind",
                Make(probDetails: new[] { new InspectionProblem("P1", InspectionProblemKind.SpanBinding) }),
                false
            ),
            (
                "one car named A, B for two cars A and B",
                Make(readers: new[] { new SetupReader("ewh-steam", 0, 1, OneCarNamedAB, false) }),
                false
            ),
        };
        foreach (var (name, candidate, expect) in variants)
            Check(baseline.Matches(candidate) == expect, "Matches: " + name);
    }

    static void ReferencesCompareByTheirTypedFacts()
    {
        var handle = new object();
        var holder = new TargetIdentity("scene", "World/Holder", "Track.TrackMarker");
        var at = new TrackLocation("S1", "a", 12.5);
        SceneObservation Entry(
            ObservedReference? connection = null,
            ObservedReference? dependency = null,
            HierarchyReference? hierarchy = null
        ) =>
            new SceneObservation(
                handle,
                new TargetIdentity("scene", "World/Obj", "Comp"),
                FamilyId.SceneObject,
                true,
                ComparedPosition,
                ComparedRotation,
                Array.Empty<ObservedBinding>(),
                Array.Empty<string>(),
                Array.Empty<string>(),
                "Ops",
                new SceneObservationDetails
                {
                    ConnectionReferences = connection == null ? null : new[] { connection },
                    DependencyReferences = dependency == null ? null : new[] { dependency },
                    HierarchyDependencies = hierarchy == null ? null : new[] { hierarchy },
                }
            );
        var rows = new (string Name, SceneObservation Before, SceneObservation After, bool Same)[]
        {
            (
                "same endpoint",
                Entry(ObservedReference.ForLocation(ReferenceRole.LowerEndpoint, at, ReferenceStatus.Observed)),
                Entry(ObservedReference.ForLocation(ReferenceRole.LowerEndpoint, at, ReferenceStatus.Observed)),
                true
            ),
            (
                "other endpoint at the same location",
                Entry(ObservedReference.ForLocation(ReferenceRole.LowerEndpoint, at, ReferenceStatus.Observed)),
                Entry(ObservedReference.ForLocation(ReferenceRole.UpperEndpoint, at, ReferenceStatus.Observed)),
                false
            ),
            (
                "marker ID holder stops registering",
                Entry(
                    dependency: ObservedReference.ForTarget(
                        ReferenceRole.ActiveMarkerIdHolder,
                        holder,
                        ReferenceStatus.Observed
                    )
                ),
                Entry(
                    dependency: ObservedReference.ForTarget(
                        ReferenceRole.InactiveMarkerIdHolder,
                        holder,
                        ReferenceStatus.Observed
                    )
                ),
                false
            ),
            (
                "same circuit span",
                Entry(ObservedReference.ForCircuitSpan(0, CircuitRole.Island, holder)),
                Entry(ObservedReference.ForCircuitSpan(0, CircuitRole.Island, holder)),
                true
            ),
            (
                "span in another circuit",
                Entry(ObservedReference.ForCircuitSpan(0, CircuitRole.Island, holder)),
                Entry(ObservedReference.ForCircuitSpan(1, CircuitRole.Island, holder)),
                false
            ),
            (
                "span in another role",
                Entry(ObservedReference.ForCircuitSpan(0, CircuitRole.Island, holder)),
                Entry(ObservedReference.ForCircuitSpan(0, CircuitRole.ApproachA, holder)),
                false
            ),
            (
                "unknown binding becomes detached",
                Entry(dependency: ObservedReference.StoredMarkerBinding(null, null)),
                Entry(dependency: ObservedReference.StoredMarkerBinding(new TrackLocation("", "a", 0), null)),
                false
            ),
            (
                "same component",
                Entry(hierarchy: new HierarchyReference(holder, HierarchyReferenceKind.Component)),
                Entry(hierarchy: new HierarchyReference(holder, HierarchyReferenceKind.Component)),
                true
            ),
            (
                "component becomes a referrer",
                Entry(hierarchy: new HierarchyReference(holder, HierarchyReferenceKind.Component)),
                Entry(hierarchy: new HierarchyReference(holder, HierarchyReferenceKind.Referrer)),
                false
            ),
            (
                "referrer through another field",
                Entry(hierarchy: new HierarchyReference(holder, HierarchyReferenceKind.Referrer, "bell")),
                Entry(hierarchy: new HierarchyReference(holder, HierarchyReferenceKind.Referrer, "gate")),
                false
            ),
            (
                "same construction target",
                Entry(
                    hierarchy: HierarchyReference.ConstructionTarget(holder, 0, "Complete", ConstructionCondition.Equal)
                ),
                Entry(
                    hierarchy: HierarchyReference.ConstructionTarget(holder, 0, "Complete", ConstructionCondition.Equal)
                ),
                true
            ),
            (
                "construction target under another condition",
                Entry(
                    hierarchy: HierarchyReference.ConstructionTarget(holder, 0, "Complete", ConstructionCondition.Equal)
                ),
                Entry(
                    hierarchy: HierarchyReference.ConstructionTarget(
                        holder,
                        0,
                        "Complete",
                        ConstructionCondition.NoOverlap
                    )
                ),
                false
            ),
        };
        foreach (var row in rows)
            Check(row.Before.Matches(row.After) == row.Same, "References compare: " + row.Name);
    }

    static void SteppedRefreshCommitsAtomically()
    {
        var stepped = new Stepped { Maps = new[] { "map" } };
        stepped.Objects.AddRange(new[] { Thing(new object(), "World/A"), Thing(new object(), "World/B") });
        var inv = new SceneInventory(stepped);
        inv.BeginSteppedRefresh();
        Check(
            inv.RefreshInProgress && inv.IsStale && inv.Entries.Count == 0,
            "Stepped refresh starts without committing"
        );
        var done = inv.AdvanceRefresh(() => false);
        Check(
            !done && inv.RefreshInProgress && inv.IsStale && inv.Entries.Count == 0,
            "Partial step keeps prior state"
        );
        while (!inv.AdvanceRefresh(() => false)) { }
        Check(
            !inv.RefreshInProgress
                && !inv.IsStale
                && inv.Entries.Count == 2
                && inv.Entries[0].Identity.Path == "World/A"
                && inv.Entries[1].Identity.Path == "World/B",
            "Stepped refresh commits all entries"
        );

        var committed = inv.Entries;
        stepped.Objects.Add(Thing(new object(), "World/C"));
        inv.BeginSteppedRefresh();
        inv.AdvanceRefresh(() => false);
        Check(
            inv.RefreshInProgress && ReferenceEquals(inv.Entries, committed),
            "New stepped refresh preserves prior snapshot until finish"
        );
        inv.CancelRefresh();
        Check(
            !inv.RefreshInProgress && ReferenceEquals(inv.Entries, committed) && !inv.IsStale,
            "CancelRefresh leaves prior snapshot intact"
        );

        inv.BeginSteppedRefresh();
        inv.FinishSteppedRefresh();
        Check(
            !inv.RefreshInProgress && inv.Entries.Count == 3 && !inv.IsStale,
            "FinishSteppedRefresh completes remaining steps"
        );
    }

    static void AnEntryMissingFromTheInspectedTargetsIsRefused()
    {
        var scene = new Scene { Origin = 0 };
        var p = new Box { Position = new[] { 4.0, 2, 3 }, Rotation = new[] { 0.0, 0, 0, 1 } };
        scene.Objects["p"] = new List<object> { p };
        var move = new PatchEngine(scene)
            .Apply(
                Doc(SceneMod("move", "s", "p", "c", "", new[] { 40.0, 2, 3 }).Replace(",\"structure\":\"\"", "")),
                "pack",
                new Dictionary<string, InspectedTarget>()
            )
            .Outcomes["move"];
        Check(
            !move.Applied && move.Failure == FailureKind.Refused && p.X == 4 && scene.MutationCalls == 0,
            "An entry missing from the inspected targets is refused without mutating"
        );
    }
}
