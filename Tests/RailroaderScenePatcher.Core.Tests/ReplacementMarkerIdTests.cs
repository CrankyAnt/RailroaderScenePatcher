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

static class ReplacementMarkerIdTests
{
    const string Scene = FakeMarkerIdWorld.Scene,
        SpeedPath = FakeMarkerIdWorld.SpeedPath,
        YardPath = FakeMarkerIdWorld.YardPath,
        UnrelatedPath = FakeMarkerIdWorld.UnrelatedPath;
    static readonly string[] WhistlePaths = FakeMarkerIdWorld.WhistlePaths;
    static readonly string[] OwnDependencyOnly = { "a-unrelated" };
    static readonly string[] CanonicalYardOrder = { "target", "markerId", "relationships", "dependsOn", "active" };

    static TargetIdentity Marker(string path) => FakeMarkerIdWorld.Marker(path);

    static string Item(string key, string path, string body) => FakeMarkerIdWorld.Item(key, path, body);

    static Dictionary<string, JProperty> ModsOf(FakeMarkerIdWorld w) =>
        NotNull(JObject.Parse(NotNull(w.Session.ScenePatchFileText))["modifications"])
            .Children<JProperty>()
            .ToDictionary(p => NotNull((string?)NotNull(p.Value["target"])["path"]), p => p);

    static JObject ModFor(FakeMarkerIdWorld w, string path) => (JObject)ModsOf(w)[path].Value;

    public static void Run()
    {
        RepairAndClearKeepTheRegistrationOfASameSegmentHolder();
        UndoOffTheTrackRegistersTheMarkerWhenItsTrackReturns();
        ARegistrationClaimDoesNotCountAsARepairedDuplicate();
        RefusesInvalidAndConflictingIdsBeforeMutation();
        YardLimitRepairAppliesBeforeEnableAndRebind();
        RepairedHolderProblemsAndGateAvailability();
        AnySharerCanTakeReplacementId();
        LoadOrderCollisionAndDuplicateInSameFile();
        CrossingPadsTakeAReplacementId();
        RepeatedApplicationAndReentryConverge();
        FailedAttemptRestoresTheIdAndEveryRegistration();
        IncompleteCleanupBlocksTheRetryUntilRecheck();
        AWorldReloadReleasesTheBlockedRetry();
        ScenePatchEditingAppliesUndoesRemovesAndSaves();
        ReplacementIdAppliesBeforeFollowingPlacement();
        DependentEditsLoadAfterTheReplacementId();
        ADependentEditAppliesWhenTheReplacementIdGoesWithAModFeature();
        UseFileVersionFollowsTheDependencyOnTheReplacementId();
        AFailedUseFileVersionRestoresTheRepairedPair();
        ARefusedImportOfTheRepairedPairChangesNothing();
        RemoveAllAndItsHistoryFollowTheDependencyOnTheReplacementId();
        ARetainedWorldTakesTheChangedPair();
        SettingTheUnderlyingIdIsAClear();
        StaleDependencyLeavesWithTheSetting();
        OwnDependenciesStayWhenTheReplacementEntriesLeave();
        AHolderThatTakesItsOwnIdDropsTheDependency();
        AMapLabelCacheMakesAPlacementDependOnTheReplacementId();
        GeneratedIdsTakeTheSpPrefixAndTheBaseGameMarkerCode();
        GenerateDrawsLettersAndDigitsFromTheInjectedSource();
        GenerateSkipsEveryIdTheWorldAndTheFileUse();
        GenerateEndsAtARefusalAnotherDrawWouldMeet();
        AGeneratedIdRepairsAsATypedIdDoes();
        Console.WriteLine(
            "PASS: a replacement ID repairs a duplicate marker ID and every other holder keeps its registration"
        );
    }

    static Func<int, int> Draws(params string[] ids)
    {
        var fixedPart = ReplacementMarkerIds.GeneratedPrefix + ReplacementMarkerIds.GeneratedCodeLetter;
        if (
            ids.Any(id =>
                !id.StartsWith(fixedPart, StringComparison.Ordinal)
                || id.Length != fixedPart.Length + ReplacementMarkerIds.GeneratedDraws
            )
        )
            throw new TestFailureException("Scripted draw is not a generated ID");
        var indices = new Queue<int>(
            String
                .Concat(ids.Select(id => id.Substring(fixedPart.Length)))
                .Select(c => ReplacementMarkerIds.GeneratedCharacters.IndexOf(c))
        );
        return n =>
        {
            if (n != ReplacementMarkerIds.GeneratedCharacters.Length)
                throw new TestFailureException("Unexpected character set size: " + n);
            if (indices.Count == 0)
                throw new TestFailureException("Generator drew more IDs than scripted");
            return indices.Dequeue();
        };
    }

    static readonly System.Text.RegularExpressions.Regex GeneratedForm = new System.Text.RegularExpressions.Regex(
        "^SP_M[a-z0-9]{6}$"
    );

    static void GeneratedIdsTakeTheSpPrefixAndTheBaseGameMarkerCode()
    {
        foreach (
            var (draws, expected) in new[]
            {
                (new[] { 0, 0, 0, 0, 0, 0 }, "SP_Maaaaaa"),
                (new[] { 25, 26, 35, 0, 1, 34 }, "SP_Mz09ab8"),
                (new[] { 12, 3, 30, 17, 8, 27 }, "SP_Mmd4ri1"),
            }
        )
        {
            var queue = new Queue<int>(draws);
            Assert(
                ReplacementMarkerIds.Generate(
                    n => n == 36 ? queue.Dequeue() : throw new TestFailureException("Draws from " + n + " characters"),
                    _ => null,
                    out var reason
                ) == expected
                    && reason == null
                    && queue.Count == 0,
                "Draws give " + expected
            );
        }
        var code = ReplacementMarkerIds.GeneratedCodeLetter.Length + ReplacementMarkerIds.GeneratedDraws;
        var combinations = (long)
            Math.Pow(ReplacementMarkerIds.GeneratedCharacters.Length, ReplacementMarkerIds.GeneratedDraws);
        Assert(
            code >= 4 && code <= 7 && combinations == 2176782336L,
            "The code has " + code + " characters and allows " + combinations + " combinations"
        );
        var random = new Random(3);
        foreach (var draw in Enumerable.Range(0, 500))
        {
            var id = ReplacementMarkerIds.Generate(random.Next, candidate => null, out _);
            Assert(
                GeneratedForm.IsMatch(NotNull(id)) && ReplacementMarkerIds.Problem(NotNull(id)) == null,
                "Random draw gives SP_ and a base-game style code: " + id
            );
        }
    }

    static void GenerateDrawsLettersAndDigitsFromTheInjectedSource()
    {
        var w = new FakeMarkerIdWorld();
        var yard = Marker(YardPath);
        var before = w.Registrations();
        var text = w.Session.ScenePatchFileText;
        foreach (var seed in Enumerable.Range(1, 200))
        {
            var id = w.Session.GenerateMarkerId(yard, new Random(seed).Next, out var reason);
            Assert(
                id != null && reason == null && GeneratedForm.IsMatch(id),
                "Seed " + seed + " generates SP_ and a base-game style code: " + id
            );
            Assert(
                ReplacementMarkerIds.Problem(NotNull(id)) == null
                    && w.Session.GenerateMarkerId(yard, new Random(seed).Next, out _) == id,
                "Generated ID valid and deterministic: " + id
            );
        }
        Assert(
            w.Registrations() == before
                && w.Markers.Mutations == 0
                && w.Session.ScenePatchFileText == text
                && !w.MapEditor.IsDirty
                && !w.MapEditor.CanUndo,
            "Generate changes nothing"
        );
    }

    static void GenerateSkipsEveryIdTheWorldAndTheFileUse()
    {
        var w = new FakeMarkerIdWorld();
        NotNull(w.Markers.MapObjects).Add("SP_Mmapob1");
        w.Markers.Buckets["Sps"]["SP_Mforeig"] = ("a", 1, new object());
        var other = new FakeMarker
        {
            Id = "SP_Mscene1",
            Segment = "Sa",
            End = "b",
            Distance = 30,
            Position = new double[] { 90, 1, 2 },
        };
        w.Markers.Objects["World/Large Scenery/Signs/Other"] = new List<object> { other };
        w.Markers.Load(other);
        w.Markers.Relative(other);
        Assert(w.Session.SetMarkerId(Marker(SpeedPath), "SP_Mfile01", null).Applied, "Speed sign takes replacement ID");
        w.Speed.Id = "Mg6m";
        var yard = Marker(YardPath);
        Assert(
            w.Session.GenerateMarkerId(
                yard,
                Draws("SP_Mmapob1", "SP_Mforeig", "SP_Mscene1", "SP_Mfile01", "SP_Mfree01"),
                out var reason
            ) == "SP_Mfree01"
                && reason == null,
            "Used draws skipped"
        );

        var underlying = new FakeMarkerIdWorld();
        underlying.Yard.Id = "SP_Munder1";
        Assert(
            underlying.Session.GenerateMarkerId(yard, Draws("SP_Munder1", "SP_Mfree02"), out _) == "SP_Mfree02",
            "Own underlying ID skipped"
        );

        const string pad =
            "{\"scene\":\""
            + Scene
            + "\",\"path\":\"World/Roads/Missing Crossing\",\"component\":\""
            + CrossingCoverageScene.ComponentType
            + "\",\"structure\":\""
            + CrossingCoverageScene.Structure
            + "\"}";
        var crossing = new Store
        {
            Patch =
                "{\"formatVersion\":1,\"sourceMap\":{\"mapId\":\"map\"},\"modifications\":{\"mod-object-crossing\":{\"target\":"
                + pad.Replace("Missing Crossing", "Missing Crossing [mod object author:pack mod-object-crossing]")
                + ",\"source\":"
                + pad
                + ",\"partMarkerIds\":[\"SP_Mpads01\",\"SP_Mpads02\"],\"placement\":{\"mode\":\"fixed\",\"position\":[1,2,3],\"rotation\":[0,0,0,1]},\"dependsOn\":[]}}}",
        };
        var pads = new FakeMarkerIdWorld(crossing);
        Assert(
            pads.Session.Blocked == null
                && pads.Session.GenerateMarkerId(yard, Draws("SP_Mpads01", "SP_Mpads02", "SP_Mfree03"), out reason)
                    == "SP_Mfree03"
                && reason == null,
            "File partMarkerIds skipped"
        );
    }

    static void GenerateEndsAtARefusalAnotherDrawWouldMeet()
    {
        var unread = new FakeMarkerIdWorld();
        unread.Markers.MapObjects = null;
        Assert(
            unread.Session.GenerateMarkerId(Marker(YardPath), Draws("SP_Mfree01"), out var reason) == null
                && reason == ReplacementMarkerIds.GeneratedMapObjectsUnknown,
            "Unread map objects stop after one draw"
        );
        Assert(
            new FakeMarkerIdWorld().Session.GenerateMarkerId(Marker("World/Missing"), Draws("SP_Mfree01"), out reason)
                == null
                && reason != null
                && !reason.Contains("SP_Mfree01"),
            "Missing target stops before using draw"
        );
        var full = new FakeMarkerIdWorld();
        NotNull(full.Markers.MapObjects).Add("SP_Mmapob1");
        Assert(
            full.Session.GenerateMarkerId(
                Marker(YardPath),
                Draws(Enumerable.Repeat("SP_Mmapob1", ReplacementMarkerIds.GenerationAttempts).ToArray()),
                out reason
            ) == null
                && reason == ReplacementMarkerIds.NoUnusedId,
            "Exhausted attempts fail"
        );
        Assert(
            ReplacementMarkerIds.Generate(
                Draws("SP_Mfree01"),
                _ => new MarkerIdProblem(MarkerIdProblemKind.Unusable, ReplacementMarkerIds.NotSupported),
                out reason
            ) == null
                && reason == ReplacementMarkerIds.NotSupported,
            "Unsupported target stops"
        );
    }

    static void AGeneratedIdRepairsAsATypedIdDoes()
    {
        var w = new FakeMarkerIdWorld();
        var yard = Marker(YardPath);
        var id = w.Session.GenerateMarkerId(yard, new Random(7).Next, out _);
        Assert(
            w.Session.SetMarkerId(yard, id, null).Applied
                && w.Yard.Id == id
                && w.Own(w.Speed) == "Sjdl|a|10"
                && w.Speed.Id == "Mg6m",
            "Generated ID repairs pair"
        );
        Assert(
            w.Session.RepairedMarkerId(yard) == "Mg6m"
                && w.Session.MarkerIdUsers(yard, id).Count == 0
                && w.Session.Edit(yard, null, true).Applied
                && w.Own(w.Yard) == "S9sc|b|20",
            "Generated ID enables yard"
        );

        var g = new FakeMarkerIdWorld();
        var others = new[] { g.Own(g.Whistles[0]), g.Own(g.Whistles[1]) };
        var whistle = Marker(WhistlePaths[2]);
        var gid = g.Session.GenerateMarkerId(whistle, new Random(11).Next, out _);
        Assert(
            g.Session.SetMarkerId(whistle, gid, null).Applied
                && g.Session.Edit(whistle, null, false).Applied
                && g.Own(g.Whistles[0]) == others[0]
                && g.Own(g.Whistles[1]) == others[1]
                && g.Whistles[0].Id == "Mkft",
            "Generated ID disables whistle keeping others"
        );
    }

    static void ARegistrationClaimDoesNotCountAsARepairedDuplicate()
    {
        var w = new FakeMarkerIdWorld();
        var owner = new object();
        w.Markers.Buckets["Sps"][w.Unrelated.Id] = ("a", 8, owner);
        var target = Marker(UnrelatedPath);
        Assert(
            w.Session.SetMarkerId(target, "M-replace-registration-claim", null).Applied
                && w.Session.RepairedMarkerId(target) == null
                && ReferenceEquals(w.Markers.Buckets["Sps"]["Mown"].owner, owner),
            "Foreign registration not counted as repaired duplicate"
        );
    }

    static void RepairAndClearKeepTheRegistrationOfASameSegmentHolder()
    {
        var w = new FakeMarkerIdWorld();
        var peer = new FakeMarker
        {
            Id = w.Speed.Id,
            Segment = w.Speed.Segment,
            End = "a",
            Distance = 11,
        };
        w.Markers.Objects["World/Signs/Duplicate peer"] = new List<object> { peer };
        w.Markers.Load(peer);
        var target = Marker(SpeedPath);
        var before = w.Own(peer);
        Assert(
            w.Markers.IdHolders(w.Speed).Problem(w.Speed, true, enabled: true) != null
                && before != "none"
                && w.Own(w.Speed) == "none",
            "Same-segment peer holds registration"
        );
        Assert(
            !w.Engine.Apply(Doc(Item("same-id", YardPath, "\"markerId\":\"Mg6m\""))).Outcomes["same-id"].Applied
                && w.Own(peer) == before,
            "File cannot declare shared current ID"
        );
        Assert(
            w.Session.SetMarkerId(target, "M-same-segment", null).Applied
                && w.Own(peer) == before
                && w.Own(w.Speed) != "none",
            "Repair registers alongside peer"
        );
        Assert(
            w.Session.SetMarkerId(target, null, null).Applied
                && w.Speed.Id == peer.Id
                && w.Own(peer) == before
                && w.Own(w.Speed) == "none",
            "Clear preserves peer registration"
        );
    }

    static void UndoOffTheTrackRegistersTheMarkerWhenItsTrackReturns()
    {
        foreach (var (peers, registered) in new[] { ("none", true), ("one without", true), ("one with", false) })
        {
            var when = "Same-segment holder: " + peers;
            var w = new FakeMarkerIdWorld();
            var peer = new FakeMarker
            {
                Id = w.Speed.Id,
                Segment = w.Speed.Segment,
                End = "a",
                Distance = 3,
            };
            if (peers != "none")
            {
                w.Markers.Objects["World/Signs/Duplicate peer"] = new List<object> { peer };
                w.Markers.Load(peer);
                if (registered)
                    w.Markers.Load(w.Speed);
            }
            void Reconcile() => _ = w.Session.ReconcileFollowingAndPads();
            var target = Marker(SpeedPath);
            var file = w.Session.ScenePatchFileText;
            var track = w.Markers.Segments["Sjdl"];
            w.Markers.Segments["Sjdl"] = new List<double> { 5 };
            Reconcile();
            Assert(w.Session.SetMarkerId(target, "SP_Mrepair", null).Applied, when + ", replacement ID applies");
            Reconcile();
            w.MapEditor.Undo();
            Reconcile();
            w.Markers.Segments["Sjdl"] = track;
            Reconcile();
            Reconcile();
            Assert(
                w.Speed.Id == "Mg6m"
                    && w.Own(w.Speed) == (registered ? "Sjdl|a|10" : "none")
                    && w.Own(peer) == (registered ? "none" : "Sjdl|a|3")
                    && w.Session.ScenePatchFileText == file,
                when + ", registrations and file: " + w.Registrations()
            );
            var unverified = w.Session.CleanupUnverified(target);
            var rechecked = w.Session.Recheck(target);
            Assert(!unverified && rechecked.Applied, when + ", Recheck confirms the marker: " + rechecked.Error);
            Assert(
                w.Session.Edit(target, FakeMarkerIdWorld.Place(1090), null).Applied && w.Speed.Position[0] == 90,
                when + ", the marker can be edited"
            );
            Assert(
                !w.Session.Bind(target, MarkerBinding.At(new TrackLocation("Nnew", "a", 30))).Applied
                    && w.Speed.Segment == "Sjdl",
                when + ", a duplicate marker ID still refuses a new track location"
            );
            if (registered)
                continue;
            Assert(
                w.Session.SetMarkerId(Marker("World/Signs/Duplicate peer"), "SP_Mpeer00", null).Applied,
                when + ", the other holder takes a replacement ID"
            );
            Reconcile();
            Assert(
                w.Own(w.Speed) == "Sjdl|a|10" && w.Own(peer) == "Sjdl|a|3",
                when + ", the marker takes the freed registration"
            );
        }
    }

    static void RefusesInvalidAndConflictingIdsBeforeMutation()
    {
        foreach (
            var (editId, jsonValue, expected) in new[]
            {
                ("", "\"\"", ReplacementMarkerIds.Empty),
                ("   ", "\"   \"", ReplacementMarkerIds.Empty),
                (null, "7", ReplacementMarkerIds.NotAString),
                ("passengerStop:ela", "\"passengerStop:ela\"", "passengerStop:"),
                ("flare:12", "\"flare:12\"", "flare:"),
                ("Mown", "\"Mown\"", UnrelatedPath),
                ("Mkft", "\"Mkft\"", WhistlePaths[0]),
                ("water-tower-1", "\"water-tower-1\"", "water-tower-1"),
                (" Mg6m-yard", "\" Mg6m-yard\"", "Mg6m-yard"),
                ("Mg6m-yard ", "\"Mg6m-yard \"", "Mg6m-yard"),
            }
        )
        {
            var w = new FakeMarkerIdWorld();
            var before = w.Registrations();
            var text = w.Session.ScenePatchFileText;
            var load = w
                .Engine.Apply(Doc(Item("yard", YardPath, "\"markerId\":" + jsonValue + ",\"active\":true")))
                .Outcomes["yard"];
            Assert(
                !load.Applied
                    && load.Failure == FailureKind.Refused
                    && load.Cause == FailureCause.InvalidDefinition
                    && NotNull(load.Error).Contains(expected)
                    && w.Registrations() == before
                    && w.Markers.Mutations == 0
                    && w.Yard.Id == "Mg6m",
                "Load refuses " + jsonValue
            );
            if (editId == null)
                continue;
            var edit = w.Session.SetMarkerId(Marker(YardPath), editId, null);
            Assert(
                !edit.Applied
                    && edit.Failure == FailureKind.Refused
                    && NotNull(edit.Error).Contains(expected)
                    && w.Registrations() == before
                    && w.Markers.Mutations == 0
                    && w.Session.ScenePatchFileText == text
                    && !w.MapEditor.IsDirty
                    && !w.MapEditor.CanUndo,
                "Edit refuses " + editId
            );
        }
        Assert(
            NotNull(ReplacementMarkerIds.Problem("flare:12")).Contains("flare:")
                && ReplacementMarkerIds.Problem("Mg6m-yard") == null,
            "Static problem check"
        );

        var unread = new FakeMarkerIdWorld();
        unread.Markers.MapObjects = null;
        var uBefore = unread.Registrations();
        var loadUnread = unread.Engine.Apply(Doc(Item("yard", YardPath, "\"markerId\":\"Mg6m-yard\""))).Outcomes[
            "yard"
        ];
        var editUnread = unread.Session.SetMarkerId(Marker(YardPath), "Mg6m-yard", null);
        Assert(
            !loadUnread.Applied
                && loadUnread.Failure == FailureKind.Refused
                && !editUnread.Applied
                && editUnread.Failure == FailureKind.Refused
                && unread.Registrations() == uBefore
                && unread.Yard.Id == "Mg6m"
                && unread.Markers.Mutations == 0,
            "Unread map objects refuse ID"
        );
    }

    static void YardLimitRepairAppliesBeforeEnableAndRebind()
    {
        var w = new FakeMarkerIdWorld();
        var speedBefore = w.Own(w.Speed);
        var outcome = w
            .Engine.Apply(
                Doc(
                    Item(
                        "yard",
                        YardPath,
                        "\"markerId\":\"Mg6m-yard\",\"active\":true,\"relationships\":{\"trackMarker\":{\"segment\":\"pi3pzp\",\"end\":\"a\",\"distance\":3}}"
                    )
                )
            )
            .Outcomes["yard"];
        Assert(
            outcome.Applied
                && w.Yard.Id == "Mg6m-yard"
                && w.Yard.Active
                && w.Own(w.Yard) == "pi3pzp|a|3"
                && w.Speed.Id == "Mg6m"
                && w.Own(w.Speed) == speedBefore,
            "Repair, enable and rebind apply together"
        );
        Assert(
            !new FakeMarkerIdWorld()
                .Engine.Apply(Doc(Item("yard", YardPath, "\"active\":true")))
                .Outcomes["yard"]
                .Applied,
            "Enable alone stays refused"
        );
    }

    static void RepairedHolderProblemsAndGateAvailability()
    {
        var w = new FakeMarkerIdWorld();
        w.Yard.Segment = "z5w8si";
        var yard = Marker(YardPath);
        MarkerIdHolders Holders(FakeMarker m) => w.Markers.IdHolders(m).With(w.Markers.Registrations(m));
        List<InspectionProblem> Problems(FakeMarker m)
        {
            var all = new List<InspectionProblem>();
            if (Holders(m).Problem(m, true) is string dup)
                all.Add(new InspectionProblem(dup));
            if (
                BindingRules.MarkerProblem(
                    BindingNeed.Optional,
                    m.Active,
                    new TrackReading(
                        new TrackLocation(NotNull(m.Segment), NotNull(m.End), m.Distance),
                        w.Markers.SegmentLengths(NotNull(m.Segment)),
                        TrackMargin.Game
                    )
                )
                is InspectionProblem b
            )
                all.Add(b);
            return all;
        }
        Assert(
            Problems(w.Speed).Count == 1 && Problems(w.Yard).Count == 0,
            "Active holder shows duplicate; inactive shows none"
        );
        Assert(
            Holders(w.Yard).Problem(w.Yard, true) == null
                && Holders(w.Yard).Dependencies(w.Yard, true).Count == 3
                && Holders(w.Speed).Problem(w.Speed, false) == null
                && Holders(w.Unrelated).Problem(w.Unrelated, true) == null,
            "Holder problem and dependency gates"
        );
        Assert(
            w.Session.SetMarkerId(yard, "Mg6m-yard", null).Applied
                && Problems(w.Speed).Count == 0
                && w.Session.RepairedMarkerId(yard) == "Mg6m"
                && w.Session.RepairedMarkerId(Marker(SpeedPath)) == null,
            "Repair clears peer problem"
        );
        Assert(
            w.Session.Edit(yard, null, true).Applied
                && Problems(w.Yard).Count == 1
                && w.Session.Bind(yard, MarkerBinding.At(new TrackLocation("pi3pzp", "a", 3))).Applied
                && Problems(w.Yard).Count == 0,
            "Missing segment surfaces after enable and clears on rebind"
        );

        var unrelated = Marker(UnrelatedPath);
        Assert(
            !w.Session.HasTrackBinding(unrelated)
                && w.Session.Bind(unrelated, MarkerBinding.At(new TrackLocation("Sa", "a", 10))).Applied
                && w.Session.HasTrackBinding(unrelated),
            "HasTrackBinding tracks bind"
        );
        Assert(
            w.Session.Edit(Marker(WhistlePaths[0]), FakeMarkerIdWorld.Place(1080), null).Applied
                && !w.Session.HasTrackBinding(Marker(WhistlePaths[0])),
            "Placement alone sets no binding"
        );
    }

    static void AnySharerCanTakeReplacementId()
    {
        var load = new FakeMarkerIdWorld();
        var othersLoad = new[] { load.Own(load.Whistles[0]), load.Own(load.Whistles[2]) };
        var wOutcome = load
            .Engine.Apply(Doc(Item("whistle", WhistlePaths[1], "\"markerId\":\"Mkft-b\",\"active\":false")))
            .Outcomes["whistle"];
        Assert(
            wOutcome.Applied
                && load.Whistles[1].Id == "Mkft-b"
                && !load.Whistles[1].Active
                && load.Own(load.Whistles[1]) == "none"
                && load.Own(load.Whistles[0]) == othersLoad[0]
                && load.Own(load.Whistles[2]) == othersLoad[1],
            "Load repairs and disables one whistle"
        );

        var any = new FakeMarkerIdWorld();
        Assert(
            any.Session.SetMarkerId(Marker(SpeedPath), "Mg6m-speed", null).Applied
                && any.Own(any.Speed) == "Sjdl|a|10"
                && any.Session.Edit(Marker(YardPath), null, true).Applied
                && any.Own(any.Yard) == "S9sc|b|20"
                && any.Yard.Id == "Mg6m",
            "Speed repair unblocks Yard enable"
        );

        var group = new FakeMarkerIdWorld();
        var others = new[] { group.Own(group.Whistles[0]), group.Own(group.Whistles[1]) };
        Assert(
            group.Session.SetMarkerId(Marker(WhistlePaths[2]), "Mkft-c", null).Applied
                && group.Session.Edit(Marker(WhistlePaths[2]), null, false).Applied
                && group.Own(group.Whistles[0]) == others[0]
                && group.Own(group.Whistles[1]) == others[1],
            "Edited whistle repairs and disables"
        );
        Assert(
            !group.Session.Edit(Marker(WhistlePaths[1]), null, false).Applied,
            "Remaining pair still refuses disable"
        );
    }

    static void LoadOrderCollisionAndDuplicateInSameFile()
    {
        var w = new FakeMarkerIdWorld();
        Assert(
            w.Engine.Apply(Doc(Item("yard", YardPath, "\"markerId\":\"Mnew\"")), "a/first").Outcomes["yard"].Applied
                && w.Yard.Id == "Mnew",
            "Earlier file applies"
        );
        var before = w.Registrations();
        var later = w
            .Engine.Apply(Doc(Item("unrelated", UnrelatedPath, "\"markerId\":\"Mnew\",\"active\":false")), "b/later")
            .Outcomes["unrelated"];
        Assert(
            !later.Applied
                && later.Failure == FailureKind.Refused
                && NotNull(later.Error).Contains(YardPath)
                && w.Registrations() == before
                && w.Unrelated.Id == "Mown"
                && w.Unrelated.Active,
            "Later collision fails naming earlier holder"
        );

        var same = new FakeMarkerIdWorld();
        var sBefore = same.Registrations();
        var result = same.Engine.Apply(
            Doc(
                Item("speed", SpeedPath, "\"markerId\":\"Mtwice\"")
                    + ","
                    + Item("yard", YardPath, "\"markerId\":\"Mtwice\"")
                    + ","
                    + Item("unrelated", UnrelatedPath, "\"active\":false")
            )
        );
        foreach (var key in new[] { "speed", "yard" })
            Assert(
                !result.Outcomes[key].Applied
                    && result.Outcomes[key].Cause == FailureCause.InvalidDefinition
                    && NotNull(result.Outcomes[key].Error).Contains("Mtwice"),
                key + " fails for shared ID"
            );
        Assert(
            result.Outcomes["unrelated"].Applied
                && same.Speed.Id == "Mg6m"
                && same.Yard.Id == "Mg6m"
                && same.Registrations() == sBefore.Replace("Mown:True:Nnew:Nnew|a|5", "Mown:False:Nnew:"),
            "Unrelated applies"
        );
    }

    static void CrossingPadsTakeAReplacementId()
    {
        var (world, pad, other, caps, _, _) = FakeMarkerIdWorld.PadWorld();
        Assert(
            new PatchEngine(caps)
                .Apply(Doc(FakeMarkerIdWorld.PadItem("pad", FakeMarkerIdWorld.PadPath, "\"markerId\":\"Mpad-2\"")))
                .Outcomes["pad"]
                .Applied
                && pad.Id == "Mpad-2"
                && other.Id == "Mpad"
                && world.Registrations(other).Any(r => r.HoldsMarker),
            "Pad takes replacement ID"
        );

        var board = new Scene();
        board.Objects["b"] = new List<object> { new Box { Rotation = new[] { 0.0, 0, 0, 1 } } };
        var boxed = new PatchEngine(board)
            .Apply(
                "{\"formatVersion\":1,\"sourceMap\":{\"mapId\":\"map\"},\"modifications\":{\"b\":{\"target\":{\"scene\":\"s\",\"path\":\"b\",\"component\":\"c\"},\"markerId\":\"Mx\",\"dependsOn\":[]}}}"
            )
            .Outcomes["b"];
        Assert(
            !boxed.Applied && boxed.Error == ReplacementMarkerIds.NotSupported && board.MutationCalls == 0,
            "Non-marker refuses replacement ID"
        );

        Assert(
            NotNull(new FakeMarkerIdWorld().Session.Edit(Marker(WhistlePaths[1]), null, false).Error)
                .Contains(ReplacementMarkerIds.Offer),
            "Generic refusal offers replacement ID"
        );
        var padRefusal = NotNull(
            new PatchEngine(FakeMarkerIdWorld.PadWorld().Capabilities)
                .Apply(Doc(FakeMarkerIdWorld.PadItem("pad", FakeMarkerIdWorld.PadPath, "\"active\":false")))
                .Outcomes["pad"]
                .Error
        );
        Assert(
            padRefusal.Contains("Mpad") && padRefusal.Contains(ReplacementMarkerIds.Offer),
            "Pad refusal offers replacement ID"
        );
    }

    static void RepeatedApplicationAndReentryConverge()
    {
        var w = new FakeMarkerIdWorld();
        var json = Doc(Item("yard", YardPath, "\"markerId\":\"Mg6m-yard\",\"active\":true"));
        Assert(w.Engine.Apply(json, "pack").Outcomes["yard"].Applied, "First application applies");
        var after = w.Registrations();
        Assert(
            w.Engine.Apply(json, "pack").Outcomes["yard"].Applied && w.Registrations() == after,
            "Repeated application converges"
        );
        var reentry = w.Engine.Reenter();
        Assert(
            reentry.Retained > 0
                && reentry.Failures.Count == 0
                && w.Engine.Apply(json, "pack").Outcomes["yard"].Applied
                && w.Registrations() == after,
            "Re-entry converges"
        );
        Assert(
            w.Markers.Buckets.Values.Count(b => b.ContainsKey("Mg6m-yard")) == 1
                && w.Markers.Buckets.Values.Count(b => b.ContainsKey("Mg6m")) == 1,
            "Both IDs hold one registration"
        );
    }

    static void FailedAttemptRestoresTheIdAndEveryRegistration()
    {
        foreach (
            var (key, path, body) in new[]
            {
                (
                    "yard",
                    YardPath,
                    "\"markerId\":\"Mg6m-yard\",\"relationships\":{\"trackMarker\":{\"segment\":\"pi3pzp\",\"end\":\"a\",\"distance\":3}}"
                ),
                (
                    "speed",
                    SpeedPath,
                    "\"markerId\":\"Mg6m-speed\",\"relationships\":{\"trackMarker\":{\"segment\":\"Sjdl\",\"end\":\"a\",\"distance\":12}}"
                ),
            }
        )
        {
            var w = new FakeMarkerIdWorld();
            var before = w.Registrations();
            w.Markers.ThrowAfterLocation = true;
            var outcome = w.Engine.Apply(Doc(Item(key, path, body))).Outcomes[key];
            Assert(
                !outcome.Applied && outcome.Failure == FailureKind.Restored && w.Registrations() == before,
                key + " restores ID and all registrations"
            );
        }
    }

    static void IncompleteCleanupBlocksTheRetryUntilRecheck()
    {
        var w = new FakeMarkerIdWorld();
        w.Markers.ThrowAfterLocation = true;
        w.Markers.FailMarkerId = "Mg6m";
        var outcome = w
            .Engine.Apply(
                Doc(
                    Item(
                        "yard",
                        YardPath,
                        "\"markerId\":\"Mg6m-yard\",\"relationships\":{\"trackMarker\":{\"segment\":\"pi3pzp\",\"end\":\"a\",\"distance\":3}}"
                    )
                ),
                "pack"
            )
            .Outcomes["yard"];
        Assert(
            !outcome.Applied
                && outcome.Failure == FailureKind.IncompleteCleanup
                && outcome.Remaining.Count > 0
                && w.Engine.Apply(Doc(Item("yard", YardPath, "\"markerId\":\"Mg6m-yard\"")), "other")
                    .Outcomes["yard"]
                    .Failure == FailureKind.Blocked,
            "Load incomplete cleanup blocks retry"
        );

        var e = new FakeMarkerIdWorld();
        var yard = Marker(YardPath);
        Assert(
            e.Session.SetMarkerId(yard, "Mg6m-yard", null).Applied
                && e.Session.Bind(yard, MarkerBinding.At(new TrackLocation("Sjdl", "a", 30))).Applied,
            "Setup replacement and rebind"
        );
        e.Markers.FailMarkerId = "Mg6m";
        e.Markers.FailRestoreLocation = true;
        var removed = e.Session.Remove(yard);
        Assert(
            !removed.Applied
                && removed.Failure == FailureKind.IncompleteCleanup
                && removed.Remaining.Count > 0
                && e.Session.SetMarkerId(yard, "Mg6m-other", null).Failure == FailureKind.Blocked
                && e.Own(e.Speed) == "Sjdl|a|10",
            "Edit blocked until Recheck"
        );
        e.Markers.FailMarkerId = null;
        e.Markers.FailRestoreLocation = false;
        Assert(
            e.Session.Recheck(yard).Applied
                && e.Yard.Id == "Mg6m-yard"
                && e.Yard.Segment == "Sjdl"
                && e.Session.Remove(yard).Applied
                && e.Yard.Id == "Mg6m"
                && e.Yard.Segment == "S9sc"
                && e.Own(e.Speed) == "Sjdl|a|10",
            "Recheck releases remove"
        );
    }

    static void AWorldReloadReleasesTheBlockedRetry()
    {
        var w = new FakeMarkerIdWorld();
        var json = Doc(
            Item(
                "yard",
                YardPath,
                "\"markerId\":\"Mg6m-yard\",\"relationships\":{\"trackMarker\":{\"segment\":\"pi3pzp\",\"end\":\"a\",\"distance\":3}}"
            )
        );
        w.Markers.ThrowAfterLocation = true;
        w.Markers.FailMarkerId = "Mg6m";
        Assert(
            w.Engine.Apply(json, "pack").Outcomes["yard"].Failure == FailureKind.IncompleteCleanup,
            "Leaves incomplete cleanup"
        );
        w.Markers.FailMarkerId = null;
        w.Engine.Reenter();
        Assert(
            w.Engine.Apply(json, "pack").Outcomes["yard"].Failure == FailureKind.Blocked,
            "Retained world stays blocked"
        );

        var reloaded = new FakeMarkerIdWorld();
        w.Markers.Objects.Clear();
        w.Markers.Buckets.Clear();
        w.Markers.Owners.Clear();
        foreach (var p in reloaded.Markers.Objects.Keys)
            w.Markers.Objects[p] = reloaded.Markers.Objects[p];
        foreach (var b in reloaded.Markers.Buckets)
            w.Markers.Buckets[b.Key] = b.Value;
        w.Markers.Owners.AddRange(reloaded.Markers.Owners);
        var release = w.Engine.Reenter();
        var retry = w.Engine.Apply(json, "pack").Outcomes["yard"];
        Assert(
            release.Released > 0
                && release.Failures.Count == 0
                && retry.Applied
                && reloaded.Yard.Id == "Mg6m-yard"
                && reloaded.Own(reloaded.Yard) == "none"
                && reloaded.Yard.Segment == "pi3pzp"
                && reloaded.Own(reloaded.Speed) == "Sjdl|a|10",
            "Reload releases blocked retry"
        );
        Assert(new FakeMarkerIdWorld().Engine.Apply(json, "pack").Outcomes["yard"].Applied, "New session applies");
    }

    static void ReplacementIdAppliesBeforeFollowingPlacement()
    {
        var follow = FollowingPlacementJson(TrackNodeAnchor("N1"));
        Assert(
            !new FakeMarkerIdWorld().Engine.Apply(Doc(Item("yard", YardPath, follow))).Outcomes["yard"].Applied,
            "Track following alone stays refused"
        );
        var w = new FakeMarkerIdWorld();
        var speed = w.Own(w.Speed);
        var outcome = w.Engine.Apply(Doc(Item("yard", YardPath, "\"markerId\":\"Mg6m-yard\"," + follow))).Outcomes[
            "yard"
        ];
        Assert(
            outcome.Applied
                && w.Yard.Id == "Mg6m-yard"
                && w.Yard.Position[0] == 50
                && w.Own(w.Speed) == speed
                && w.Speed.Id == "Mg6m",
            "Replacement ID applies before track following"
        );
    }

    static void DependentEditsLoadAfterTheReplacementId()
    {
        var yard = Marker(YardPath);
        var speed = Marker(SpeedPath);
        foreach (var isFollow in new[] { false, true })
        {
            var w = new FakeMarkerIdWorld();
            Assert(
                w.Session.SetMarkerId(yard, "Mg6m-yard", null).Applied
                    && (
                        isFollow
                            ? w.Session.Follow(speed, FollowAnchor.Endpoint("N1"))
                            : w.Session.Bind(speed, MarkerBinding.At(new TrackLocation("Sjdl", "a", 12)))
                    ).Applied,
                "Apply repair and dependent edit"
            );
            var items = ModsOf(w);
            var yardKey = items[YardPath].Name;
            Assert(
                String.CompareOrdinal(items[SpeedPath].Name, yardKey) < 0
                    && NotNull(items[SpeedPath].Value["dependsOn"])
                        .Select(d => (string?)d)
                        .SequenceEqual(new[] { yardKey }),
                "Speed modification depends on Yard"
            );
            if (!isFollow)
                Assert(
                    !w.Session.Remove(yard).Applied
                        && w.Session.Edit(yard, FakeMarkerIdWorld.Place(1041), null).Applied
                        && !w.Session.SetMarkerId(yard, null, null).Applied
                        && w.Yard.Id == "Mg6m-yard",
                    "Remove and clear refused while dependent exists"
                );
            Assert(w.MapEditor.Save() == null, "Save succeeds");
            var fresh = new FakeMarkerIdWorld();
            Assert(
                fresh.Engine.Apply(NotNull(w.Store.Patch)).Outcomes.Values.All(o => o.Applied)
                    && fresh.Registrations() == w.Registrations(),
                "Reload applies replacement ID before dependent edit"
            );
        }
    }

    static string RepairedPair(bool prerequisiteFirst, string id = "Mg6m-yard", double distance = 40)
    {
        var (yardKey, speedKey) = prerequisiteFirst ? ("m-yard", "n-speed") : ("n-yard", "m-speed");
        var yard = Item(yardKey, YardPath, "\"markerId\":\"" + id + "\"");
        var speed = Item(
                speedKey,
                SpeedPath,
                "\"relationships\":{\"trackMarker\":{\"segment\":\"Nnew\",\"end\":\"a\",\"distance\":" + distance + "}}"
            )
            .Replace("\"dependsOn\":[]", "\"dependsOn\":[\"" + yardKey + "\"]");
        return prerequisiteFirst ? yard + "," + speed : speed + "," + yard;
    }

    static (FakeMarkerIdWorld World, Store Store, PatchEditingSession Session, PatchEngine Engine) Loaded(string text)
    {
        var w = new FakeMarkerIdWorld();
        var engine = new PatchEngine(w.Capabilities);
        Assert(
            engine.Apply(text, "author/pack").Outcomes.Values.All(o => o.Applied),
            "Loading applies every modification of " + text
        );
        var store = new Store { Patch = text };
        var session = new PatchEditingSession(engine, w.MapEditor, store, LoadedMod.PatcherId, "author/pack");
        w.MapEditor.Session = session;
        return (w, store, session, engine);
    }

    static Outcome UseFile(PatchEditingSession session)
    {
        session.CheckFileVersion();
        return session.UseFileVersion(session.ObservedVersion);
    }

    static void ADependentEditAppliesWhenTheReplacementIdGoesWithAModFeature()
    {
        var feature = new ModFeature("yard");
        TargetIdentity yard = Marker(YardPath),
            speed = Marker(SpeedPath);
        foreach (var hasBaseVariant in new[] { false, true })
        {
            var w = new FakeMarkerIdWorld();
            var edits = new List<Outcome>();
            if (hasBaseVariant)
            {
                edits.Add(w.Session.Edit(yard, FakeMarkerIdWorld.Place(1041), null));
                edits.Add(w.Session.AddModFeature(yard, new ModFeature("depot")));
                edits.Add(w.Session.ChooseModFeatures(yard, Array.Empty<ModFeature>()));
                edits.Add(w.Session.Edit(yard, FakeMarkerIdWorld.Place(1042), null));
            }
            edits.Add(w.Session.AddModFeature(yard, feature));
            edits.Add(w.Session.SetMarkerId(yard, "Mg6m-yard", null));
            edits.Add(w.Session.Bind(speed, MarkerBinding.At(new TrackLocation("Sjdl", "a", 12))));
            Assert(
                edits.All(edit => edit.Applied),
                "The repair goes with the yard, and the dependent edit with nothing"
            );
            foreach (var on in new[] { Array.Empty<ModFeature>(), new[] { feature } })
            {
                var playing = new FakeMarkerIdWorld();
                var played = RuntimeRuns.InPlay(playing.Engine, w.Session.ScenePatchFileText, on);
                Assert(
                    played.Outcomes.Values.All(outcome => outcome.Applied)
                        && playing.Speed.Distance == 12
                        && playing.Yard.Position[0] == (hasBaseVariant ? 42 : 40),
                    "The dependent edit applies with and without the mod feature of the repair: "
                        + String.Join("; ", played.Outcomes.Values.Select(outcome => outcome.Error))
                );
            }
        }
    }

    static void UseFileVersionFollowsTheDependencyOnTheReplacementId()
    {
        foreach (var first in new[] { true, false })
        {
            var other = Item("z-other", UnrelatedPath, "\"active\":false");
            var pair = Doc(RepairedPair(first), other);
            foreach (
                var (change, before, after) in new[]
                {
                    (
                        "another modification changes",
                        pair,
                        Doc(RepairedPair(first), Item("z-other", UnrelatedPath, FakeMarkerIdWorld.Fix(1070)))
                    ),
                    ("the replacement ID changes", pair, Doc(RepairedPair(first, id: "Mg6m-new"), other)),
                    ("the binding changes", pair, Doc(RepairedPair(first, distance: 50), other)),
                    ("the pair leaves", pair, Doc(other)),
                    ("the pair is new", Doc(other), pair),
                }
            )
            {
                var line = "Prerequisite first: " + first + ", " + change;
                var (w, store, session, _) = Loaded(before);
                store.Patch = after;
                var taken = UseFile(session);
                Assert(
                    taken.Applied && w.Registrations() == Loaded(after).World.Registrations(),
                    line + ": the scene matches a fresh load: " + taken.Error
                );
            }
        }
    }

    static void AFailedUseFileVersionRestoresTheRepairedPair()
    {
        foreach (var first in new[] { true, false })
        foreach (var otherKey in new[] { "a-other", "z-other" })
        {
            var line = "Prerequisite first: " + first + ", " + otherKey;
            var other = Item(otherKey, UnrelatedPath, FakeMarkerIdWorld.Fix(1065));
            var (w, store, session, _) = Loaded(
                otherKey == "a-other" ? Doc(other, RepairedPair(first)) : Doc(RepairedPair(first), other)
            );
            var before = SceneState(w);
            var editorVersion = session.ScenePatchFileText;
            store.Patch = Doc(Item(otherKey, UnrelatedPath, FakeMarkerIdWorld.Fix(1070)));
            var fail = true;
            w.Markers.OnSetPlacement = marker =>
            {
                if (!fail || !ReferenceEquals(marker, w.Unrelated))
                    return;
                fail = false;
                throw new InjectedFailureException("placement injected");
            };
            Assert(
                !UseFile(session).Applied
                    && !fail
                    && SceneState(w) == before
                    && session.ScenePatchFileText == editorVersion,
                line + ": a failure restores the scene and the editor version"
            );
            Assert(
                NoMarkerLocked(session) && UseFile(session).Applied,
                line + ": no object stays locked and the next attempt applies"
            );
        }
    }

    static bool NoMarkerLocked(PatchEditingSession session) =>
        new[] { YardPath, SpeedPath, UnrelatedPath }.All(path => !session.CleanupUnverified(Marker(path)));

    static string SceneState(FakeMarkerIdWorld w) =>
        w.Registrations()
        + String.Concat(new[] { w.Speed, w.Yard, w.Unrelated }.Select(m => " " + String.Join(",", m.Position)));

    static void ARefusedImportOfTheRepairedPairChangesNothing()
    {
        var (w, store, session, _) = Loaded(Doc(Item("z-other", UnrelatedPath, FakeMarkerIdWorld.Fix(1065))));
        var before = SceneState(w);
        var editorVersion = session.ScenePatchFileText;
        store.Patch = Doc(
            RepairedPair(prerequisiteFirst: true),
            Item("z-other", UnrelatedPath, FakeMarkerIdWorld.Fix(1070))
        );
        session.CheckFileVersion();
        Assert(session.OpenImport().Applied, "The import of the repaired pair opens");
        var imported = session.ApplyImport();
        Assert(
            !imported.Applied && NotNull(imported.Error).Contains("Mg6m"),
            "The import of the repaired pair is refused for the duplicate marker ID: " + imported.Error
        );
        Assert(
            SceneState(w) == before && session.ScenePatchFileText == editorVersion && NoMarkerLocked(session),
            "The refused import leaves the scene, the bindings and the editor version as they were"
        );
    }

    static void RemoveAllAndItsHistoryFollowTheDependencyOnTheReplacementId()
    {
        foreach (var first in new[] { true, false })
        {
            var line = "Prerequisite first: " + first;
            var (w, _, session, _) = Loaded(Doc(RepairedPair(first)));
            var repaired = w.Registrations();
            session.CheckFileVersion();
            var removed = session.RemoveAll(EmptyFileChoice.Keep, session.ObservedVersion);
            var underlying = new FakeMarkerIdWorld().Registrations();
            Assert(removed.Applied && w.Registrations() == underlying, line + ": all removed: " + removed.Error);
            w.MapEditor.Undo();
            Assert(w.Registrations() == repaired && session.IncompleteOperation == null, line + ": Undo");
            w.MapEditor.Redo();
            Assert(w.Registrations() == underlying && session.IncompleteOperation == null, line + ": Redo");
        }
    }

    static void ARetainedWorldTakesTheChangedPair()
    {
        foreach (var first in new[] { true, false })
        {
            var (w, _, _, engine) = Loaded(Doc(RepairedPair(first)));
            var after = Doc(RepairedPair(first, id: "Mg6m-new", distance: 50));
            engine.Reenter();
            Assert(
                engine.Apply(after, "author/pack").Outcomes.Values.All(o => o.Applied)
                    && w.Registrations() == Loaded(after).World.Registrations(),
                "Prerequisite first: " + first + ": the retained world matches a fresh load"
            );
        }
    }

    static void SettingTheUnderlyingIdIsAClear()
    {
        var w = new FakeMarkerIdWorld();
        var yard = Marker(YardPath);
        var speed = Marker(SpeedPath);
        Assert(
            w.Session.SetMarkerId(yard, "Mg6m-yard", null).Applied
                && w.Session.Edit(yard, null, true).Applied
                && w.Session.Bind(yard, MarkerBinding.At(new TrackLocation("pi3pzp", "a", 3))).Applied,
            "Yard setup"
        );
        Assert(
            !w.Session.SetMarkerId(yard, "Mg6m", null).Applied
                && w.Yard.Id == "Mg6m-yard"
                && w.Session.Bind(speed, MarkerBinding.At(new TrackLocation("Sjdl", "a", 12))).Applied,
            "Own settings block clear; speed binds"
        );
        var before = w.Registrations();
        var text = w.Session.ScenePatchFileText;
        var dependent = w.Session.SetMarkerId(yard, "Mg6m", null);
        Assert(
            !dependent.Applied
                && dependent.Failure == FailureKind.Refused
                && w.Registrations() == before
                && w.Session.ScenePatchFileText == text,
            "Peer dependency blocks clear"
        );

        var only = new FakeMarkerIdWorld();
        Assert(
            only.Session.SetMarkerId(yard, "Mg6m-yard", null).Applied
                && only.Session.Bind(speed, MarkerBinding.At(new TrackLocation("Sjdl", "a", 12))).Applied
                && !only.Session.SetMarkerId(yard, "Mg6m", null).Applied
                && only.Yard.Id == "Mg6m-yard",
            "Cannot remove replacement-only mod while depended on"
        );

        var free = new FakeMarkerIdWorld();
        Assert(
            free.Session.SetMarkerId(yard, "Mg6m-yard", null).Applied
                && free.Session.SetMarkerId(yard, "Mg6m", null).Applied
                && free.Yard.Id == "Mg6m"
                && !free.Session.HasMarkerId(yard),
            "Without dependents, setting underlying ID clears"
        );
    }

    static void StaleDependencyLeavesWithTheSetting()
    {
        var w = new FakeMarkerIdWorld();
        var yard = Marker(YardPath);
        var speed = Marker(SpeedPath);
        Assert(
            w.Session.SetMarkerId(yard, "Mg6m-yard", null).Applied
                && w.Session.Edit(speed, FakeMarkerIdWorld.Place(1031), null).Applied
                && w.Session.Bind(speed, MarkerBinding.At(new TrackLocation("Sjdl", "a", 12))).Applied
                && w.Session.Bind(speed, null).Applied,
            "Bind then clear binding"
        );
        var item = ModFor(w, SpeedPath);
        Assert(
            item["placement"] != null
                && !NotNull(item["dependsOn"]).Any()
                && w.Session.Remove(yard).Applied
                && w.Yard.Id == "Mg6m",
            "Stale dependency leaves when binding clears"
        );
    }

    static void OwnDependenciesStayWhenTheReplacementEntriesLeave()
    {
        var w = new FakeMarkerIdWorld(
            new Store
            {
                Patch = Doc(
                    Item("a-unrelated", UnrelatedPath, FakeMarkerIdWorld.Fix(1061)),
                    Item("b-speed", SpeedPath, FakeMarkerIdWorld.Fix(1031))
                        .Replace("\"dependsOn\":[]", "\"dependsOn\":[\"a-unrelated\"]")
                ),
            }
        );
        var yard = Marker(YardPath);
        var speed = Marker(SpeedPath);
        Assert(
            w.Session.SetMarkerId(yard, "Mg6m-yard", null).Applied
                && w.Session.Bind(speed, MarkerBinding.At(new TrackLocation("Sjdl", "a", 12))).Applied,
            "Setup own + replacement dependency"
        );
        var yardKey = ModsOf(w)[YardPath].Name;
        Assert(
            NotNull(ModFor(w, SpeedPath)["dependsOn"])
                .Select(d => (string?)d)
                .SequenceEqual(new[] { "a-unrelated", yardKey }),
            "Replacement dependency appended"
        );
        Assert(
            w.Session.Bind(speed, null).Applied
                && NotNull(ModFor(w, SpeedPath)["dependsOn"]).Select(d => (string?)d).SequenceEqual(OwnDependencyOnly),
            "Clearing drops only replacement dependency"
        );
    }

    static void AHolderThatTakesItsOwnIdDropsTheDependency()
    {
        var w = new FakeMarkerIdWorld();
        var yard = Marker(YardPath);
        var speed = Marker(SpeedPath);
        Assert(
            w.Session.SetMarkerId(yard, "Mg6m-yard", null).Applied
                && w.Session.Bind(speed, MarkerBinding.At(new TrackLocation("Sjdl", "a", 12))).Applied
                && w.Session.SetMarkerId(speed, "Mg6m-speed", null).Applied,
            "Own replacement ID added"
        );
        Assert(
            !NotNull(ModFor(w, SpeedPath)["dependsOn"]).Any()
                && w.Session.Remove(yard).Applied
                && w.Yard.Id == "Mg6m"
                && w.Own(w.Speed) == "Sjdl|a|12"
                && w.MapEditor.Save() == null,
            "Dependency dropped and saved"
        );
        var fresh = new FakeMarkerIdWorld();
        Assert(
            fresh.Engine.Apply(NotNull(w.Store.Patch)).Outcomes.Values.All(o => o.Applied)
                && fresh.Registrations() == w.Registrations(),
            "Reload reproduces both markers"
        );
    }

    static void AMapLabelCacheMakesAPlacementDependOnTheReplacementId()
    {
        var w = new FakeMarkerIdWorld();
        w.Speed.CachedGroup = "stale";
        var yard = Marker(YardPath);
        var speed = Marker(SpeedPath);
        Assert(
            w.Session.SetMarkerId(yard, "Mg6m-yard", null).Applied
                && w.Session.Edit(speed, FakeMarkerIdWorld.Place(1031), null).Applied,
            "First placement"
        );
        var yardKey = ModsOf(w)[YardPath].Name;
        Assert(
            NotNull(ModFor(w, SpeedPath)["dependsOn"]).Select(d => (string?)d).SequenceEqual(new[] { yardKey })
                && w.Session.Edit(speed, FakeMarkerIdWorld.Place(1032), null).Applied,
            "Second placement"
        );
        Assert(
            NotNull(ModFor(w, SpeedPath)["dependsOn"]).Select(d => (string?)d).SequenceEqual(new[] { yardKey })
                && w.MapEditor.Save() == null,
            "Dependency retained across placements"
        );
        var fresh = new FakeMarkerIdWorld();
        fresh.Speed.CachedGroup = "stale";
        Assert(
            fresh.Engine.Apply(NotNull(w.Store.Patch)).Outcomes.Values.All(o => o.Applied)
                && fresh.Speed.Position[0] == 32
                && fresh.Yard.Id == "Mg6m-yard",
            "Reload applies replacement ID before placement"
        );

        var plain = new FakeMarkerIdWorld();
        Assert(
            plain.Session.SetMarkerId(yard, "Mg6m-yard", null).Applied
                && plain.Session.Edit(speed, FakeMarkerIdWorld.Place(1031), null).Applied
                && !NotNull(ModFor(plain, SpeedPath)["dependsOn"]).Any(),
            "Plain placement adds no dependency"
        );
    }

    static void ScenePatchEditingAppliesUndoesRemovesAndSaves()
    {
        var w = new FakeMarkerIdWorld(new Store { Info = Store.UnlistedInfo });
        var all = new[] { SaveItem.MapData, SaveItem.PatchFile, SaveItem.PatcherDependency };
        void Persistence(bool dirty, SaveItem[] outstanding, string step) =>
            Assert(
                w.MapEditor.IsDirty == dirty
                    && w.Session.Outstanding(w.MapEditor.NativeDirty).SequenceEqual(outstanding),
                step
            );
        var before = w.Registrations();
        var yard = Marker(YardPath);
        Assert(
            w.Session.SetMarkerId(yard, "Mg6m-yard", null).Applied
                && w.Yard.Id == "Mg6m-yard"
                && w.Session.MarkerIdOf(yard) == "Mg6m-yard"
                && w.Session.HasMarkerId(yard)
                && w.Session.Changes(yard).Any(c => c.Contains("Mg6m-yard")),
            "Replacement ID applied"
        );
        Persistence(true, all, "After ID");
        Assert(
            w.Session.Edit(yard, null, true).Applied
                && w.Yard.Active
                && w.Own(w.Yard) == "S9sc|b|20"
                && w.Session.Bind(yard, MarkerBinding.At(new TrackLocation("pi3pzp", "a", 3))).Applied
                && w.Own(w.Yard) == "pi3pzp|a|3"
                && w.Own(w.Speed) == "Sjdl|a|10"
                && w.Speed.Id == "Mg6m",
            "Enable and rebind apply"
        );
        var repaired = w.Registrations();
        w.MapEditor.Undo();
        w.MapEditor.Undo();
        w.MapEditor.Undo();
        Assert(w.Registrations() == before, "Undo restores original state");
        Persistence(false, Array.Empty<SaveItem>(), "After Undo");
        w.MapEditor.Redo();
        w.MapEditor.Redo();
        w.MapEditor.Redo();
        Assert(w.Registrations() == repaired, "Redo restores repaired state");
        Persistence(true, all, "After Redo");
        Assert(w.Session.Remove(yard).Applied && w.Registrations() == before, "Remove restores original state");
        w.MapEditor.Undo();
        Assert(
            w.Registrations() == repaired
                && !w.Session.SetMarkerId(yard, null, null).Applied
                && w.Registrations() == repaired,
            "Clear refused while depended on"
        );
        Assert(
            w.Session.SetMarkerId(Marker(SpeedPath), "Mg6m-speed", null).Applied
                && w.Own(w.Speed) == "Sjdl|a|10"
                && w.Speed.Id == "Mg6m-speed",
            "Active holder keeps registration"
        );
        Assert(
            w.MapEditor.Save() == null
                && w.Store.Info.Contains("crankyant/scene-patcher >=" + ReplacementMarkerIds.RequiredVersion)
                && (int)NotNull(JObject.Parse(NotNull(w.Store.Patch))["formatVersion"]) == 1,
            "Save updates dependency"
        );
        var yardItem = ModFor(w, YardPath);
        Assert(
            yardItem.Properties().Select(p => p.Name).SequenceEqual(CanonicalYardOrder)
                && (string?)yardItem["markerId"] == "Mg6m-yard",
            "Canonical property order kept"
        );
        Persistence(false, Array.Empty<SaveItem>(), "After Save");
        var fresh = new FakeMarkerIdWorld();
        Assert(
            fresh.Engine.Apply(NotNull(w.Store.Patch)).Outcomes.Values.All(o => o.Applied)
                && fresh.Registrations() == w.Registrations(),
            "Reload reproduces registrations"
        );

        var strict = new FakeMarkerIdWorld(
            new Store
            {
                Info =
                    "{\"identifier\":\"author/pack\",\"version\":\"1.0.0\",\"dependencies\":{\"required\":[\"crankyant/scene-patcher >=0.9.0\"]}}",
            }
        );
        Assert(
            strict.Session.SetMarkerId(yard, "Mg6m-yard", null).Applied
                && strict.MapEditor.Save() == null
                && strict.Store.Info.Contains(">=0.9.0")
                && !strict.Store.Info.Contains(">=" + ReplacementMarkerIds.RequiredVersion),
            "Stricter constraint kept"
        );
        Assert(
            strict.Session.SetMarkerId(yard, null, null).Applied
                && strict.Yard.Id == "Mg6m"
                && !strict.Session.HasMarkerId(yard),
            "Clear returns underlying ID"
        );
        var same = strict.Session.SetMarkerId(yard, "Mg6m", null);
        Assert(
            same.Applied && (same.Unchanged || same.Reverted) && !strict.Session.HasMarkerId(yard),
            "Underlying ID stores no modification"
        );
    }
}
