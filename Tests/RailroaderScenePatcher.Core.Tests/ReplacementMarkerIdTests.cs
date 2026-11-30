// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher;
using RailroaderScenePatcher.Core;

// A replacement ID repairs a duplicate marker ID: one holder takes a new id that no other scene marker, map object
// or game registration uses, while every other holder of the old id keeps its registration. The id applies before the
// marker's binding, track-following placement and activity in the same modification.
static class ReplacementMarkerIdTests {
    static void Assert(bool value, string message) { if (!value) throw new Exception(message); }
    const string Scene = "BushnellWhittier";
    const string SpeedPath = "World/Large Scenery/Signs/Speed - Fontana South Curve (3)", YardPath = "World/Large Scenery/Signs/Yard Limit", UnrelatedPath = "World/Large Scenery/Signs/Unrelated";
    static readonly string[] WhistlePaths = { "World/Roads/Grade Crossing - A/Whistle Sign W", "World/Roads/Grade Crossing - B/Whistle Sign W", "World/Roads/Grade Crossing - C/Whistle Sign W" };
    static TargetIdentity Marker(string path) => new TargetIdentity(Scene, path, "Track.TrackMarker", TrackMarkerScene.Structure);

    // A pair: the active speed sign holds the registration of Mg6m; the inactive Yard Limit holds the same marker ID. A
    // group: three active whistle signs hold Mkft, each registered on its own segment. An unrelated marker has an id of its
    // own, the map context holds a map object, and a passenger stop has a game registration of its own.
    sealed class World {
        public readonly FakeMarkerWorld Markers;
        public FakeMarker Speed, Yard, Unrelated;
        public FakeMarker[] Whistles;
        public Store Store;
        public NativeMapEditor MapEditor = new NativeMapEditor();
        public PatchEditingSession Session;
        public SceneCapabilities Capabilities;
        public PatchEngine Engine;
        public TrackScene Tracks = new TrackScene();
        public World(Store store = null, FakeMarkerWorld markers = null) {
            Markers = markers ?? new FakeMarkerWorld();
            Store = store ?? new Store();
            foreach (var segment in new[] { "Sa", "Sb", "Sc", "pi3pzp", "Sps" }) { Markers.Segments[segment] = new List<double> { 50 }; Markers.Groups[segment] = null; }
            Speed = new FakeMarker { Id = "Mg6m", Segment = "Sjdl", End = "a", Distance = 10 };
            Yard = new FakeMarker { Id = "Mg6m", Segment = "S9sc", End = "b", Distance = 20, Active = false, Position = new double[] { 40, 1, 2 } };
            Unrelated = new FakeMarker { Id = "Mown", Segment = "Nnew", End = "a", Distance = 5, Position = new double[] { 60, 1, 2 } };
            Whistles = new[] { "Sa", "Sb", "Sc" }.Select((s, i) => new FakeMarker { Id = "Mkft", Segment = s, End = "a", Distance = 5 + i, Position = new double[] { 80 + i, 1, 2 } }).ToArray();
            Add(SpeedPath, Speed); Add(YardPath, Yard); Add(UnrelatedPath, Unrelated);
            for (var i = 0; i < Whistles.Length; i++) Add(WhistlePaths[i], Whistles[i]);
            Markers.MapObjects.Add("water-tower-1");
            Markers.Buckets["Sps"] = new Dictionary<string, (string, double, object)> { ["passengerStop:ela:Sps"] = ("a", 1, new object()) };
            Tracks.Poses["node:N1"] = new TrackPose(new[] { 1050.0, 1, 2 }, new[] { 0.0, 0, 0, 1 });
            Capabilities = new SceneCapabilities(() => Markers.MapIds) { Tracks = Tracks };
            Capabilities.Add(new TrackMarkerScene(Markers, Capability.Unchecked));
            Engine = new PatchEngine(Capabilities);
            Session = new PatchEditingSession(new PatchEngine(Capabilities), MapEditor, Store); MapEditor.Session = Session;
            Markers.Mutations = 0;
        }
        void Add(string path, FakeMarker m) { Markers.Objects[path] = new List<object> { m }; Markers.Load(m); Markers.Relative(m); }
        // Every marker's id, activity and segment, with every registration under its id and its owner.
        public string Registrations() => String.Join(" ", new[] { Speed, Yard, Unrelated }.Concat(Whistles).Select(m =>
            m.Id + ":" + m.Active + ":" + m.Segment + ":" + String.Join(",", Markers.Registrations(m).Select(r => r.Bucket + "|" + r.Location.End + "|" + r.Location.Distance + (r.HoldsMarker ? "" : "|" + (r.OwnerName ?? "foreign"))))));
        // The registration a marker holds under its own id, as bucket|end|distance, or "none".
        public string Own(FakeMarker m) {
            var own = Markers.Registrations(m).Where(r => r.HoldsMarker).Select(r => r.Bucket + "|" + r.Location.End + "|" + r.Location.Distance).ToArray();
            return own.Length == 0 ? "none" : String.Join(",", own);
        }
    }

    public static void Run() {
        StarterConnectionsShowOneReplacementIdSection();
        RepairAndClearKeepTheRegistrationOfASameSegmentHolder();
        ARegistrationClaimDoesNotCountAsARepairedDuplicate();
        ParseRefusesEmptyAndReservedIdsBeforeMutation();
        UniquenessNamesTheMarkerOrMapObjectThatUsesTheId();
        YardLimitRepairAppliesBeforeEnableAndRebind();
        ARepairedHolderShowsItsMissingSegmentAsAnotherProblem();
        AnIdEditReobservesTheHoldersOfBothIds();
        WhistleRepairLetsOneHolderBeDisabled();
        LoadOrderCollisionFailsTheLaterModification();
        TheSameIdInTwoModificationsFailsBoth();
        CrossingPadsTakeAReplacementId();
        RepeatedApplicationAndReentryConverge();
        FailedAttemptRestoresTheIdAndEveryRegistration();
        IncompleteCleanupBlocksTheRetryUntilRecheck();
        AWorldReloadReleasesTheBlockedRetry();
        RefusalOffersTheReplacementIdForSupportedMarkers();
        ActiveHolderShowsTheProblemAndInactiveHolderTheExplanation();
        ScenePatchEditingAppliesUndoesRemovesAndSaves();
        ScenePatchEditingRefusesBeforeMutation();
        MarkerIdRowStatesItsReasons();
        ReplacementIdAppliesBeforeTrackFollowing();
        DependentEditsLoadAfterTheReplacementId();
        SettingTheUnderlyingIdIsAClear();
        StaleDependencyLeavesWithTheSetting();
        OwnDependenciesStayWhenTheReplacementEntriesLeave();
        AHolderThatTakesItsOwnIdDropsTheDependency();
        AMapLabelCacheMakesAPlacementDependOnTheReplacementId();
        UnreadMapObjectsRefuseTheId();
        SpacesAtEitherEndAreRefused();
        ReviewChecksTheIdAgainstTheWorld();
        ClearBindingStatesWhenThereIsNothingToClear();
        GenerateDrawsLettersAndDigitsFromTheInjectedSource();
        GenerateSkipsEveryIdTheWorldAndTheFileUse();
        GenerateEndsAtARefusalAnotherDrawWouldMeet();
        AGeneratedIdRepairsAsATypedIdDoes();
        Console.WriteLine("PASS: a replacement ID repairs a duplicate marker ID and every other holder keeps its registration");
    }
    // A random source that draws the given IDs in turn, one character per call, for the generator's character set.
    static Func<int, int> Draws(params string[] ids) {
        var indices = new Queue<int>(String.Concat(ids).Select(c => ReplacementMarkerIds.GeneratedCharacters.IndexOf(c)));
        return n => {
            if (n != ReplacementMarkerIds.GeneratedCharacters.Length) throw new Exception("The generator draws from its character set: " + n);
            if (indices.Count == 0) throw new Exception("The generator drew more IDs than scripted");
            return indices.Dequeue();
        };
    }
    static void GenerateDrawsLettersAndDigitsFromTheInjectedSource() {
        var w = new World(); var yard = Marker(YardPath); var before = w.Registrations(); var text = w.Session.ScenePatchFileText;
        foreach (var seed in Enumerable.Range(1, 200)) {
            var id = w.Session.GenerateMarkerId(yard, new Random(seed).Next, out var reason);
            Assert(id != null && reason == null && id.Length == ReplacementMarkerIds.GeneratedLength && id.All(c => c < 128 && Char.IsLetterOrDigit(c)), "Seed " + seed + " generates letters and digits only: " + id + " / " + reason);
            Assert(ReplacementMarkerIds.Problem(id) == null && w.Session.MarkerIdRefusal(yard, id) == null, "The generated ID meets the replacement marker ID rules: " + id);
            Assert(w.Session.GenerateMarkerId(yard, new Random(seed).Next, out _) == id, "The same source draws the same ID: " + id);
        }
        Assert(w.Registrations() == before && w.Markers.Mutations == 0 && w.Session.ScenePatchFileText == text && !w.MapEditor.IsDirty && !w.MapEditor.CanUndo, "Generate changes nothing");
    }
    // Draws that another scene marker, a foreign registration, a map object of the map context, another modification's
    // replacement ID or the marker's own underlying ID already use are skipped; the next free draw is the ID.
    static void GenerateSkipsEveryIdTheWorldAndTheFileUse() {
        var w = new World();
        w.Markers.MapObjects.Add("Mapobject1");
        w.Markers.Buckets["Sps"]["Foreignreg"] = ("a", 1, new object());
        var other = new FakeMarker { Id = "Scenemark1", Segment = "Sa", End = "b", Distance = 30, Position = new double[] { 90, 1, 2 } };
        w.Markers.Objects["World/Large Scenery/Signs/Other"] = new List<object> { other }; w.Markers.Load(other); w.Markers.Relative(other);
        Assert(w.Session.SetMarkerId(Marker(SpeedPath), "Fileuses01", null).Applied, "The speed sign's modification holds a replacement ID");
        w.Speed.Id = "Mg6m";  // The file still names Fileuses01; the world no longer shows it, so only the file check can skip it.
        var yard = Marker(YardPath);
        var used = new[] { "Mapobject1", "Foreignreg", "Scenemark1", "Fileuses01" };
        foreach (var id in used) Assert(ReplacementMarkerIds.Problem(id) == null && id.Length == ReplacementMarkerIds.GeneratedLength, "The scripted draw " + id + " is a well-formed ID");
        var generated = w.Session.GenerateMarkerId(yard, Draws(used.Concat(new[] { "Freeid0001" }).ToArray()), out var reason);
        Assert(generated == "Freeid0001" && reason == null, "Every used draw is skipped and the first unused one is the ID: " + generated + " / " + reason);
        var underlying = new World(); underlying.Yard.Id = "Underlyin1";  // Only the inactive Yard Limit holds it, without a registration.
        var own = underlying.Session.GenerateMarkerId(yard, Draws("Underlyin1", "Freeid0002"), out _);
        Assert(own == "Freeid0002", "The marker's own underlying ID is not generated: " + own);
        // A crossing mod object that failed to build holds its pad IDs only in the file's partMarkerIds.
        const string Pad = "{\"scene\":\"" + Scene + "\",\"path\":\"World/Roads/Missing Crossing\",\"component\":\"" + CrossingCoverageScene.ComponentType + "\",\"structure\":\"" + CrossingCoverageScene.Structure + "\"}";
        var crossing = new Store { Patch = "{\"formatVersion\":1,\"sourceMap\":{\"mapId\":\"map\"},\"modifications\":{\"mod-object-crossing\":{\"target\":"
            + Pad.Replace("Missing Crossing", "Missing Crossing [mod object author:pack mod-object-crossing]") + ",\"source\":" + Pad
            + ",\"partMarkerIds\":[\"Padsused01\",\"Padsused02\"],\"placement\":{\"mode\":\"fixed\",\"position\":[1,2,3],\"rotation\":[0,0,0,1]},\"dependsOn\":[]}}}" };
        var pads = new World(crossing);
        Assert(pads.Session.Blocked == null, "The scene patch file with the crossing mod object opens: " + pads.Session.Blocked);
        var free = pads.Session.GenerateMarkerId(yard, Draws("Padsused01", "Padsused02", "Freeid0003"), out reason);
        Assert(free == "Freeid0003" && reason == null, "The file's part marker IDs are skipped as well: " + free + " / " + reason);
    }
    // A refusal that every draw would meet ends the search with its reason: unread map objects, an object that takes no
    // replacement ID; a world in which every draw is used ends after the attempts with an instruction.
    static void GenerateEndsAtARefusalAnotherDrawWouldMeet() {
        var unread = new World(); unread.Markers.MapObjects = null;
        Assert(unread.Session.GenerateMarkerId(Marker(YardPath), Draws("Freeid0001"), out var reason) == null && reason == ReplacementMarkerIds.GeneratedMapObjectsUnknown, "Unread map objects end the search after one draw: " + reason);
        var missing = new World();
        Assert(missing.Session.GenerateMarkerId(new TargetIdentity(Scene, "World/Missing", "Track.TrackMarker", TrackMarkerScene.Structure), Draws("Freeid0001"), out reason) == null && reason != null && !reason.Contains("Freeid0001"),
            "A target that can't be resolved ends the search after one draw with its reason: " + reason);
        var full = new World(); full.Markers.MapObjects.Add("Mapobject1");
        Assert(full.Session.GenerateMarkerId(Marker(YardPath), Draws(Enumerable.Repeat("Mapobject1", ReplacementMarkerIds.GenerationAttempts).ToArray()), out reason) == null && reason == ReplacementMarkerIds.NoUnusedId,
            "Used draws end after the attempts with the instruction: " + reason);
        Assert(ReplacementMarkerIds.Generate(Draws("Freeid0001"), id => ReplacementMarkerIds.NotSupported, out reason) == null && reason == ReplacementMarkerIds.NotSupported, "An object that takes no replacement ID ends the search with its reason");
    }
    // Set replacement ID with a generated ID repairs the duplicate as a typed ID does: the pair and a group of three,
    // every other holder keeps its registration, and the repaired holder's edits apply.
    static void AGeneratedIdRepairsAsATypedIdDoes() {
        var w = new World(); var yard = Marker(YardPath);
        var id = w.Session.GenerateMarkerId(yard, new Random(7).Next, out _);
        Assert(w.Session.SetMarkerId(yard, id, null).Applied && w.Yard.Id == id, "The Yard Limit takes the generated ID " + id);
        Assert(w.Own(w.Speed) == "Sjdl|a|10" && w.Speed.Id == "Mg6m", "The speed sign keeps its registration under Mg6m: " + w.Registrations());
        Assert(w.Session.RepairedMarkerId(yard) == "Mg6m" && w.Session.MarkerIdUsers(yard, id).Count == 0, "The duplicate Mg6m reads as repaired and no other holder shares the generated ID");
        Assert(w.Session.Edit(yard, null, true).Applied && w.Own(w.Yard) == "S9sc|b|20", "Enable now applies under the generated ID: " + w.Registrations());
        var g = new World(); var others = new[] { g.Own(g.Whistles[0]), g.Own(g.Whistles[1]) };
        var whistle = Marker(WhistlePaths[2]);
        var gid = g.Session.GenerateMarkerId(whistle, new Random(11).Next, out _);
        Assert(g.Session.SetMarkerId(whistle, gid, null).Applied && g.Session.Edit(whistle, null, false).Applied, "A whistle sign takes the generated ID " + gid + " and is disabled");
        Assert(g.Own(g.Whistles[0]) == others[0] && g.Own(g.Whistles[1]) == others[1] && g.Whistles[0].Id == "Mkft" && g.Whistles[1].Id == "Mkft", "The other whistle signs keep their registrations: " + g.Registrations());
    }
    static string Doc(string items) => "{\"formatVersion\":1,\"sourceMap\":{\"mapId\":\"map\"},\"modifications\":{" + items + "}}";
    static string Item(string key, string path, string body) => "\"" + key + "\":{\"target\":{\"scene\":\"" + Scene + "\",\"path\":\"" + path + "\",\"component\":\"Track.TrackMarker\",\"structure\":\"track-marker-v1\"}," + body + ",\"dependsOn\":[]}";

    static void ARegistrationClaimDoesNotCountAsARepairedDuplicate() {
        var w = new World();
        var owner = new object();
        w.Markers.Buckets["Sps"][w.Unrelated.Id] = ("a", 8, owner);
        var target = Marker(UnrelatedPath);
        var replacement = w.Session.SetMarkerId(target, "M-replace-registration-claim", null);
        Assert(replacement.Applied && w.Session.RepairedMarkerId(target) == null
            && ReferenceEquals(w.Markers.Buckets["Sps"]["Mown"].owner, owner), "A named-location registration still owns the ID and is not a scene marker: " + replacement.Error);
    }

    static void StarterConnectionsShowOneReplacementIdSection([CallerFilePath] string path = "") {
        // The layout uses Unity's panel builder, so inspect both parts of the starter route without loading the game.
        var layout = File.ReadAllText(Path.Combine(Path.GetDirectoryName(path), "..", "..", "Src", "RailroaderScenePatcher", "ScenePatcherLayout.cs"));
        var starterRoute = Regex.Match(layout, @"if \(IsStarter\)\s*\{\s*DrawStarterLocation\(builder\);(?<rest>[^}]*\breturn;)\s*\}");
        var starterPanel = Regex.Match(layout, @"void DrawStarterLocation\(UIPanelBuilder builder\)\s*\{(?<body>[\s\S]*?)^        \}", RegexOptions.Multiline);
        Assert(starterRoute.Success && starterPanel.Success, "The starter Connections route and its panel are present");
        const string drawSection = @"\bDrawMarkerId\s*\(";
        var sections = Regex.Matches(starterRoute.Groups["rest"].Value, drawSection).Count
            + Regex.Matches(starterPanel.Groups["body"].Value, drawSection).Count;
        Assert(sections == 1, "Starter Connections draws one Replacement marker ID section, found " + sections);
    }

    static void RepairAndClearKeepTheRegistrationOfASameSegmentHolder() {
        var w = new World();
        var peer = new FakeMarker { Id = w.Speed.Id, Segment = w.Speed.Segment, End = "a", Distance = 11 };
        w.Markers.Objects["World/Signs/Duplicate peer"] = new List<object> { peer };
        w.Markers.Load(peer);
        var target = Marker(SpeedPath);
        var before = w.Own(peer);
        Assert(w.Markers.IdHolders(w.Speed).Problem(w.Speed, true, enabled: true) != null, "The enabled supported holder shows the duplicate problem even when a peer owns its registration");
        Assert(before != "none" && w.Own(w.Speed) == "none", "The later same-segment registration owns the shared key");
        var declared = w.Engine.Apply(Doc(Item("same-id", YardPath, "\"markerId\":\"Mg6m\""))).Outcomes["same-id"];
        Assert(!declared.Applied && w.Own(peer) == before && w.Own(w.Speed) == "none", "A file cannot declare the marker's current ID when other holders claim it");
        var repair = w.Session.SetMarkerId(target, "M-same-segment", null);
        Assert(repair.Applied && w.Own(peer) == before && w.Own(w.Speed) != "none", "The repair registers the edited marker alongside the peer: " + repair.Error);
        var clear = w.Session.SetMarkerId(target, null, null);
        Assert(clear.Applied && w.Speed.Id == peer.Id && w.Own(peer) == before && w.Own(w.Speed) == "none", "Clearing preserves the existing registration under the shared ID: " + clear.Error);
    }

    static void ParseRefusesEmptyAndReservedIdsBeforeMutation() {
        foreach (var (value, expected) in new[] {
            ("\"\"", ReplacementMarkerIds.Empty), ("\"   \"", ReplacementMarkerIds.Empty), ("7", ReplacementMarkerIds.NotAString),
            ("\"passengerStop:ela\"", "passengerStop:"), ("\"flare:12\"", "flare:") }) {
            var w = new World(); var before = w.Registrations();
            var outcome = w.Engine.Apply(Doc(Item("yard", YardPath, "\"markerId\":" + value + ",\"active\":true"))).Outcomes["yard"];
            Assert(!outcome.Applied && outcome.Failure == FailureKind.Refused && outcome.Cause == FailureCause.InvalidDefinition && outcome.Error.Contains(expected),
                "A replacement ID " + value + " fails before mutation with the reason: " + outcome.Error);
            Assert(w.Registrations() == before && w.Markers.Mutations == 0, value + ": nothing changed: " + w.Registrations());
        }
        Assert(ReplacementMarkerIds.Problem("flare:12").Contains("begins with flare:"), "The refusal names the reserved prefix: " + ReplacementMarkerIds.Problem("flare:12"));
        Assert(ReplacementMarkerIds.Problem("Mg6m-yard") == null, "An ordinary id has no static problem");
    }
    static void UniquenessNamesTheMarkerOrMapObjectThatUsesTheId() {
        foreach (var (id, named) in new[] { ("Mown", UnrelatedPath), ("Mkft", WhistlePaths[0]), ("water-tower-1", "map object water-tower-1") }) {
            var w = new World(); var before = w.Registrations();
            var outcome = w.Engine.Apply(Doc(Item("yard", YardPath, "\"markerId\":\"" + id + "\""))).Outcomes["yard"];
            Assert(!outcome.Applied && outcome.Failure == FailureKind.Refused && outcome.Error.Contains(id) && outcome.Error.Contains(named),
                "Replacement ID " + id + " that another holder already uses is refused naming it: " + outcome.Error);
            Assert(w.Registrations() == before && w.Markers.Mutations == 0 && w.Yard.Id == "Mg6m", id + ": the marker keeps its id: " + w.Registrations());
        }
    }
    // The Yard Limit takes a replacement ID, Enable and a rebind to pi3pzp in the same modification; the speed sign keeps
    // its registration under Mg6m.
    static void YardLimitRepairAppliesBeforeEnableAndRebind() {
        var w = new World();
        var speedBefore = w.Own(w.Speed);
        var outcome = w.Engine.Apply(Doc(Item("yard", YardPath, "\"markerId\":\"Mg6m-yard\",\"active\":true,\"relationships\":{\"trackMarker\":{\"segment\":\"pi3pzp\",\"end\":\"a\",\"distance\":3}}"))).Outcomes["yard"];
        Assert(outcome.Applied, "The repair, Enable and rebind apply in one modification: " + outcome.Error);
        Assert(w.Yard.Id == "Mg6m-yard" && w.Yard.Active && w.Own(w.Yard) == "pi3pzp|a|3", "The Yard Limit carries the replacement ID and is registered under it at pi3pzp: " + w.Registrations());
        Assert(w.Speed.Id == "Mg6m" && w.Own(w.Speed) == speedBefore && speedBefore == "Sjdl|a|10", "The speed sign stays registered under Mg6m: " + w.Registrations());
        // Without the replacement ID the same Enable is refused, as before.
        var refused = new World();
        var enable = refused.Engine.Apply(Doc(Item("yard", YardPath, "\"active\":true"))).Outcomes["yard"];
        Assert(!enable.Applied && enable.Error.Contains("Mg6m"), "Enable alone stays refused: " + enable.Error);
    }
    // An active holder A and an inactive holder B of Mg6m, B bound to a segment that does not exist. A shows the duplicate
    // problem and B none. After a replacement ID on B and a refresh A shows none; enabling B shows the missing segment as
    // a problem of its own that says the duplicate is repaired; binding B to an existing segment clears it. The problems
    // are composed as the inventory composes them for a generic track marker.
    static void ARepairedHolderShowsItsMissingSegmentAsAnotherProblem() {
        var w = new World();
        w.Yard.Segment = "z5w8si";
        var yard = Marker(YardPath);
        string[] Problems(FakeMarker m, string path) {
            var all = new List<InspectionProblem>();
            var holders = w.Markers.IdHolders(m).With(w.Markers.Registrations(m));
            if (holders.Problem(m, true) is string duplicate) all.Add(new InspectionProblem(duplicate));
            var binding = BindingRules.MarkerProblem(BindingNeed.Optional, m.Active, m.Segment, w.Markers.Segments.ContainsKey(m.Segment));
            if (binding != null) all.Add(binding);
            var repaired = w.Session.RepairedMarkerId(Marker(path));
            return all.Select(problem => CommandBand.ProblemText(problem, repaired, m.Segment)).ToArray();
        }
        Assert(Problems(w.Speed, SpeedPath).SequenceEqual(new[] { "Marker ID Mg6m (ambiguous) is shared with 1 other scene marker. Give one of them a replacement ID to repair it." }), "A shows the duplicate problem: " + String.Join(" | ", Problems(w.Speed, SpeedPath)));
        Assert(Problems(w.Yard, YardPath).Length == 0, "The inactive B shows none: " + String.Join(" | ", Problems(w.Yard, YardPath)));
        Assert(w.Session.SetMarkerId(yard, "Mg6m-yard", null).Applied, "B takes a replacement ID");
        Assert(Problems(w.Speed, SpeedPath).Length == 0, "After a refresh A shows none: " + String.Join(" | ", Problems(w.Speed, SpeedPath)));
        Assert(w.Session.RepairedMarkerId(Marker(SpeedPath)) == null && w.Session.RepairedMarkerId(Marker(UnrelatedPath)) == null, "Only the holder that took a replacement ID has a repaired duplicate");
        Assert(w.Session.RepairedMarkerId(yard) == "Mg6m", "B repaired duplicate marker ID Mg6m");
        var enable = w.Session.Edit(yard, null, true);
        Assert(enable.Applied && w.Yard.Active, "B is enabled: " + enable.Error);
        Assert(Problems(w.Yard, YardPath).SequenceEqual(new[] { "Marker ID Mg6m (unverified) was the duplicate ID before the repair. The track binding names Track segment z5w8si (missing). Click Repair with guided task, or set an existing track on the Connections tab." }),
            "Enabled B shows the missing segment as another problem: " + String.Join(" | ", Problems(w.Yard, YardPath)));
        var rebind = w.Session.Bind(yard, MarkerBinding.At(new TrackLocation("pi3pzp", "a", 3)));
        Assert(rebind.Applied && Problems(w.Yard, YardPath).Length == 0, "Binding B to an existing segment clears it: " + rebind.Error + " " + String.Join(" | ", Problems(w.Yard, YardPath)));
        // Without a repaired duplicate, a problem reads as before.
        var missing = BindingRules.MarkerProblem(BindingNeed.Optional, true, "z5w8si", false);
        Assert(CommandBand.ProblemText(missing, null, "z5w8si") == missing.Text, "A problem without a repaired duplicate is unchanged");
        // The rewrite follows the binding rule's own missing-segment and empty-binding problems for the marker's bound
        // segment, not the wording of a problem.
        Assert(CommandBand.ProblemText(new InspectionProblem(missing.Text), "Mg6m", "z5w8si") == missing.Text, "Another kind of problem keeps its text even when its wording matches");
        var empty = BindingRules.MarkerProblem(BindingNeed.Required, true, "", false);
        Assert(CommandBand.ProblemText(empty, "Mg6m", "") == "Marker ID Mg6m (unverified) was the duplicate ID before the repair. The marker has no track binding. Click Repair with guided task, or set an existing track on the Connections tab.",
            "The rule's typed empty-binding problem says so in plain words");
        // The two repairs on the Object tab stand where they mean something: on a generic track marker that holds a
        // duplicate marker ID, or that has a replacement ID. With a duplicate both follow the replacement ID's reason. A
        // marker that already has its replacement ID can't start the repair again, and says so with its ID; Set ID on
        // the Connections tab stays available there, because its Marker ID section changes or clears the ID.
        Assert(CommandBand.ShowsDuplicateRepairs(TrackMarkerScene.Structure, true, false) && CommandBand.ShowsDuplicateRepairs(TrackMarkerScene.Structure, false, true), "A holder of a duplicate and a marker with a replacement ID show the repairs");
        Assert(!CommandBand.ShowsDuplicateRepairs(TrackMarkerScene.Structure, false, false) && CommandBand.ShowsDuplicateRepairs(CrossingPadScene.Structure, true, true) && !CommandBand.ShowsDuplicateRepairs(null, true, false), "A crossing pad with a duplicate offers repair. A marker of its own and an unsupported kind offer no repair");
        Assert(CommandBand.DuplicateRepairReason(true, null, "Mg6m") == null && CommandBand.DuplicateRepairReason(true, "Confirm or cancel the pending world choice first.", "Mg6m") == "Confirm or cancel the pending world choice first.", "With a duplicate the repair follows the replacement ID's reason");
        Assert(CommandBand.DuplicateRepairReason(false, null, "Mg6m-yard") == "This marker already uses Marker ID Mg6m-yard as its replacement ID.", "The repaired marker says that it has its replacement ID: " + CommandBand.DuplicateRepairReason(false, null, "Mg6m-yard"));
        Assert(CommandBand.DuplicateRepairReason(false, null, "") == "This marker already has a replacement ID." && CommandBand.DuplicateRepairReason(false, null, null) == "This marker already has a replacement ID.", "An ID that could not be read is never printed empty");
    }
    // After a marker ID edit, its Undo or its Redo, the inventory observes again every other entry that holds the
    // edited marker's old or new ID, so their problems agree with the edit at once. Entries of other IDs, the edited
    // object itself and objects without a marker ID stay as they were.
    static void AnIdEditReobservesTheHoldersOfBothIds() {
        SceneObservation Entry(object handle, string path, params string[] bindings) =>
            new SceneObservation(handle, Marker(path), "Generic track marker", true, new double[] { 0, 0, 0 }, new double[] { 0, 0, 0, 1 }, bindings, new string[0], new string[0], "");
        object yard = new object(), speed = new object(), other = new object(), sign = new object();
        var before = Entry(yard, YardPath, "Marker ID=Mg6m; type=Generic", "Marker segment=z5w8si; end=b; distance=78.7");
        var after = Entry(yard, YardPath, "Marker ID=Mg6m-yard; type=Generic", "Marker segment=z5w8si; end=b; distance=78.7");
        var entries = new[] { after, Entry(speed, SpeedPath, "Marker ID=Mg6m; type=Generic"), Entry(other, UnrelatedPath, "Marker ID=Mown; type=Generic"), Entry(sign, "World/Sign", "Board") };
        Assert(InventoryPresentationState.MarkerIdOf(before) == "Mg6m" && InventoryPresentationState.MarkerIdOf(entries[3]) == null, "The observed marker ID is read from the entry's marker line");
        var parsed = InventoryPresentationState.BindingValues("Circuit 0 lower=Sa; upper=Sb; note=a; b");
        Assert(parsed?.Group == "Circuit 0" && String.Join("|", parsed.Value.Values.Select(v => v.Key + "=" + v.Value)) == "lower=Sa|upper=Sb|note=a; b" && InventoryPresentationState.BindingValues("Graph registration: none") == null,
            "One parser reads a binding line's group and named values, the Object tab's fields and the marker ID alike");
        var holders = InventoryPresentationState.OtherMarkerIdHolders(entries, before, after);
        Assert(holders.Count == 1 && ReferenceEquals(holders[0].Handle, speed), "Only the speed sign, which holds the old ID, is observed again: " + String.Join(", ", holders.Select(h => h.Identity.Path)));
        // Undo: the yard limit returns from Mg6m-yard to Mg6m; the speed sign is again the other holder.
        var undone = InventoryPresentationState.OtherMarkerIdHolders(new[] { before, entries[1], entries[2] }, after, before);
        Assert(undone.Count == 1 && ReferenceEquals(undone[0].Handle, speed), "Undo observes the speed sign again too");
        Assert(InventoryPresentationState.OtherMarkerIdHolders(entries, entries[3], entries[3]).Count == 0 && InventoryPresentationState.OtherMarkerIdHolders(entries, null, null).Count == 0, "An object without a marker ID observes nothing else");
    }
    static void WhistleRepairLetsOneHolderBeDisabled() {
        var w = new World();
        var others = new[] { w.Own(w.Whistles[0]), w.Own(w.Whistles[2]) };
        var outcome = w.Engine.Apply(Doc(Item("whistle", WhistlePaths[1], "\"markerId\":\"Mkft-b\",\"active\":false"))).Outcomes["whistle"];
        Assert(outcome.Applied && w.Whistles[1].Id == "Mkft-b" && !w.Whistles[1].Active && w.Own(w.Whistles[1]) == "none", "One whistle sign takes a replacement ID and is disabled: " + outcome.Error + " " + w.Registrations());
        Assert(w.Own(w.Whistles[0]) == others[0] && w.Own(w.Whistles[2]) == others[1] && others.All(o => o != "none"), "Every other holder of Mkft keeps its registration: " + w.Registrations());
    }
    // A replacement ID that an earlier scene patch file in load order applied is present in the world when a later one applies.
    static void LoadOrderCollisionFailsTheLaterModification() {
        var w = new World();
        var first = w.Engine.Apply(Doc(Item("yard", YardPath, "\"markerId\":\"Mnew\"")), "a/first").Outcomes["yard"];
        Assert(first.Applied && w.Yard.Id == "Mnew", "The earlier scene patch file applies: " + first.Error);
        var before = w.Registrations();
        var later = w.Engine.Apply(Doc(Item("unrelated", UnrelatedPath, "\"markerId\":\"Mnew\",\"active\":false")), "b/later").Outcomes["unrelated"];
        Assert(!later.Applied && later.Failure == FailureKind.Refused && later.Error.Contains(YardPath), "The later modification fails before mutation naming the Yard Limit: " + later.Error);
        Assert(w.Registrations() == before && w.Unrelated.Id == "Mown" && w.Unrelated.Active && w.Yard.Id == "Mnew", "The marker keeps its id and the earlier modification stays applied: " + w.Registrations());
    }
    static void TheSameIdInTwoModificationsFailsBoth() {
        var w = new World(); var before = w.Registrations();
        var result = w.Engine.Apply(Doc(Item("speed", SpeedPath, "\"markerId\":\"Mtwice\"") + "," + Item("yard", YardPath, "\"markerId\":\"Mtwice\"") + "," + Item("unrelated", UnrelatedPath, "\"active\":false")));
        foreach (var key in new[] { "speed", "yard" })
            Assert(!result.Outcomes[key].Applied && result.Outcomes[key].Cause == FailureCause.InvalidDefinition && result.Outcomes[key].Error.Contains("Mtwice") && result.Outcomes[key].Error.Contains("more than one modification"),
                key + " fails for the shared replacement ID: " + result.Outcomes[key].Error);
        Assert(result.Outcomes["unrelated"].Applied && w.Speed.Id == "Mg6m" && w.Yard.Id == "Mg6m", "The other modifications still apply and neither holder changes its id: " + w.Registrations());
        Assert(w.Registrations() == before.Replace("Mown:True:Nnew:Nnew|a|5", "Mown:False:Nnew:"), "Only the unrelated marker changed: " + w.Registrations());
    }
    static void CrossingPadsTakeAReplacementId() {
        var world = new FakePadWorld();
        world.Segments["Sj7c"] = new List<double> { 400 }; world.Segments["Sx"] = new List<double> { 100 };
        const string PadPath = "World/Roads/Crossing/Crossing Pad", OtherPath = "World/Roads/Crossing (1)/Crossing Pad";
        var pad = new FakeMarker { Id = "Mpad", Segment = "Sj7c", End = "a", Distance = 185 };
        var other = new FakeMarker { Id = "Mpad", Segment = "Sx", End = "a", Distance = 10, Position = new double[] { 45, 1, 2 } };
        world.Objects[PadPath] = new List<object> { pad }; world.Objects[OtherPath] = new List<object> { other };
        foreach (var m in new[] { pad, other }) { world.Load(m); world.Relative(m); world.Generated(m); }
        world.Mutations = 0;
        var engine = new PatchEngine(new CrossingPadScene(world, Capability.Unchecked));
        var json = "{\"formatVersion\":1,\"sourceMap\":{\"mapId\":\"map\"},\"modifications\":{\"pad\":{\"target\":{\"scene\":\"" + Scene + "\",\"path\":\"" + PadPath + "\",\"component\":\"Track.TrackMarker\",\"structure\":\"" + CrossingPadScene.Structure + "\"},\"markerId\":\"Mpad-2\",\"dependsOn\":[]}}}";
        var outcome = engine.Apply(json).Outcomes["pad"];
        Assert(outcome.Applied && pad.Id == "Mpad-2" && other.Id == "Mpad" && world.Registrations(other).Any(r => r.HoldsMarker), "The crossing pad takes the replacement and the other holder keeps its registration: " + outcome.Error);
        // An object without a track marker refuses it too.
        var board = new Scene(); board.Objects["b"] = new List<object> { new Box { Rotation = new[] { 0.0, 0, 0, 1 } } };
        var boxed = new PatchEngine(board).Apply("{\"formatVersion\":1,\"sourceMap\":{\"mapId\":\"map\"},\"modifications\":{\"b\":{\"target\":{\"scene\":\"s\",\"path\":\"b\",\"component\":\"c\"},\"markerId\":\"Mx\",\"dependsOn\":[]}}}").Outcomes["b"];
        Assert(!boxed.Applied && boxed.Error == ReplacementMarkerIds.NotSupported && board.MutationCalls == 0, "An object without a marker refuses a replacement ID: " + boxed.Error);
    }
    static void RepeatedApplicationAndReentryConverge() {
        var w = new World();
        var json = Doc(Item("yard", YardPath, "\"markerId\":\"Mg6m-yard\",\"active\":true"));
        Assert(w.Engine.Apply(json, "pack").Outcomes["yard"].Applied, "The first application applies");
        var after = w.Registrations();
        var again = w.Engine.Apply(json, "pack").Outcomes["yard"];
        Assert(again.Applied && w.Registrations() == after, "Repeated application converges: " + again.Error + " " + w.Registrations());
        var reentry = w.Engine.Reenter();
        Assert(reentry.Retained > 0 && reentry.Failures.Count == 0, "The retained Yard Limit stays recorded");
        var reentered = w.Engine.Apply(json, "pack").Outcomes["yard"];
        Assert(reentered.Applied && w.Registrations() == after, "Retained-world re-entry converges: " + reentered.Error + " " + w.Registrations());
        Assert(w.Markers.Buckets.Values.Count(b => b.ContainsKey("Mg6m-yard")) == 1 && w.Markers.Buckets.Values.Count(b => b.ContainsKey("Mg6m")) == 1,
            "One registration under the replacement ID, and the speed sign's one under Mg6m: " + w.Registrations());
    }
    static void FailedAttemptRestoresTheIdAndEveryRegistration() {
        var w = new World(); var before = w.Registrations();
        w.Markers.ThrowAfterLocation = true;
        var outcome = w.Engine.Apply(Doc(Item("yard", YardPath, "\"markerId\":\"Mg6m-yard\",\"relationships\":{\"trackMarker\":{\"segment\":\"pi3pzp\",\"end\":\"a\",\"distance\":3}}"))).Outcomes["yard"];
        Assert(!outcome.Applied && outcome.Failure == FailureKind.Restored, "The failed attempt is restored: " + outcome.Error);
        Assert(w.Yard.Id == "Mg6m" && w.Registrations() == before, "Restoration returns the id and every registration: " + w.Registrations());
        // An active holder that failed after its id changed returns to Mg6m with its registration; the Yard Limit keeps none.
        var speed = new World(); var prior = speed.Registrations();
        speed.Markers.ThrowAfterLocation = true;
        var failed = speed.Engine.Apply(Doc(Item("speed", SpeedPath, "\"markerId\":\"Mg6m-speed\",\"relationships\":{\"trackMarker\":{\"segment\":\"Sjdl\",\"end\":\"a\",\"distance\":12}}"))).Outcomes["speed"];
        Assert(!failed.Applied && failed.Failure == FailureKind.Restored && speed.Speed.Id == "Mg6m" && speed.Registrations() == prior, "The speed sign returns to Mg6m and its registration: " + failed.Error + " " + speed.Registrations());
    }
    static void IncompleteCleanupBlocksTheRetryUntilRecheck() {
        var w = new World();
        w.Markers.ThrowAfterLocation = true; w.Markers.FailMarkerId = "Mg6m";
        var outcome = w.Engine.Apply(Doc(Item("yard", YardPath, "\"markerId\":\"Mg6m-yard\",\"relationships\":{\"trackMarker\":{\"segment\":\"pi3pzp\",\"end\":\"a\",\"distance\":3}}")), "pack").Outcomes["yard"];
        Assert(!outcome.Applied && outcome.Failure == FailureKind.IncompleteCleanup && outcome.Remaining.Any(l => l == "Marker ID: now Mg6m-yard, before Mg6m"),
            "The incomplete cleanup is reported with the remaining marker ID: " + outcome.Error + " | " + String.Join(" | ", outcome.Remaining));
        var retry = w.Engine.Apply(Doc(Item("yard", YardPath, "\"markerId\":\"Mg6m-yard\"")), "other").Outcomes["yard"];
        Assert(!retry.Applied && retry.Failure == FailureKind.Blocked, "A retry on the object is blocked: " + retry.Error);
        // In scene patch editing, the same guard holds until Recheck verifies the object against the scene patch file. The
        // removal fails as the id returns, and its restoration fails as the binding returns.
        var e = new World();
        var yard = Marker(YardPath);
        Assert(e.Session.SetMarkerId(yard, "Mg6m-yard", null).Applied && e.Session.Bind(yard, MarkerBinding.At(new TrackLocation("Sjdl", "a", 30))).Applied, "The Yard Limit takes a replacement ID and a rebind");
        e.Markers.FailMarkerId = "Mg6m"; e.Markers.FailRestoreLocation = true;
        var removed = e.Session.Remove(yard);
        Assert(!removed.Applied && removed.Failure == FailureKind.IncompleteCleanup && removed.Remaining.Contains("Track binding: now S9sc / b / 20, before Sjdl / a / 30"),
            "A removal whose restoration fails reports the incomplete cleanup: " + removed.Error + " | " + String.Join(" | ", removed.Remaining));
        var blocked = e.Session.SetMarkerId(yard, "Mg6m-other", null);
        Assert(!blocked.Applied && blocked.Failure == FailureKind.Blocked, "The next edit is blocked until cleanup is verified: " + blocked.Error);
        Assert(e.Own(e.Speed) == "Sjdl|a|10", "The speed sign keeps its registration through the failure: " + e.Registrations());
        e.Markers.FailMarkerId = null; e.Markers.FailRestoreLocation = false;
        var recheck = e.Session.Recheck(yard);
        Assert(recheck.Applied && e.Yard.Id == "Mg6m-yard" && e.Yard.Segment == "Sjdl", "Recheck verifies the object against the scene patch file: " + recheck.Error + " " + e.Registrations());
        Assert(e.Session.Remove(yard).Applied && e.Yard.Id == "Mg6m" && e.Yard.Segment == "S9sc" && e.Own(e.Speed) == "Sjdl|a|10", "After Recheck the removal returns the id and the binding: " + e.Registrations());
    }
    // A world reload rebuilds every marker from the scene as the game loads it: the next load attempt releases the
    // object whose cleanup stayed unverified and applies the replacement ID afresh. A new session starts with a new
    // engine over the same scene patch file and applies it as well.
    static void AWorldReloadReleasesTheBlockedRetry() {
        var w = new World();
        var json = Doc(Item("yard", YardPath, "\"markerId\":\"Mg6m-yard\",\"relationships\":{\"trackMarker\":{\"segment\":\"pi3pzp\",\"end\":\"a\",\"distance\":3}}"));
        w.Markers.ThrowAfterLocation = true; w.Markers.FailMarkerId = "Mg6m";
        Assert(w.Engine.Apply(json, "pack").Outcomes["yard"].Failure == FailureKind.IncompleteCleanup, "The attempt leaves an incomplete cleanup");
        w.Markers.FailMarkerId = null;
        w.Engine.Reenter();
        Assert(w.Engine.Apply(json, "pack").Outcomes["yard"].Failure == FailureKind.Blocked, "Over the retained world the retry stays blocked");
        // The reload: the game destroys the scene markers and their registrations and loads them from the scene again.
        var reloaded = new World();
        w.Markers.Objects.Clear(); w.Markers.Buckets.Clear(); w.Markers.Owners.Clear();
        foreach (var path in reloaded.Markers.Objects.Keys) w.Markers.Objects[path] = reloaded.Markers.Objects[path];
        foreach (var bucket in reloaded.Markers.Buckets) w.Markers.Buckets[bucket.Key] = bucket.Value;
        w.Markers.Owners.AddRange(reloaded.Markers.Owners);
        var release = w.Engine.Reenter();
        Assert(release.Released > 0 && release.Failures.Count == 0, "The next load attempt releases the reloaded marker: " + String.Join(" | ", release.Failures));
        var retry = w.Engine.Apply(json, "pack").Outcomes["yard"];
        Assert(retry.Applied && reloaded.Yard.Id == "Mg6m-yard" && reloaded.Own(reloaded.Yard) == "none" && reloaded.Yard.Segment == "pi3pzp" && reloaded.Own(reloaded.Speed) == "Sjdl|a|10",
            "After the reload the retry applies the replacement ID and the rebind: " + retry.Error + " " + reloaded.Registrations());
        // A new session over the same scene patch file starts with a new engine.
        var session = new World();
        session.Markers.ThrowAfterLocation = true; session.Markers.FailMarkerId = "Mg6m";
        Assert(session.Engine.Apply(json, "pack").Outcomes["yard"].Failure == FailureKind.IncompleteCleanup, "The first session leaves an incomplete cleanup");
        var next = new World();
        var applied = next.Engine.Apply(json, "pack").Outcomes["yard"];
        Assert(applied.Applied && next.Yard.Id == "Mg6m-yard" && next.Yard.Segment == "pi3pzp", "A new session applies the replacement ID: " + applied.Error + " " + next.Registrations());
    }
    static void RefusalOffersTheReplacementIdForSupportedMarkers() {
        var w = new World();
        var refusal = w.Session.Edit(Marker(WhistlePaths[1]), null, false).Error;
        Assert(refusal.Contains(ReplacementMarkerIds.Offer), "The refusal of a generic marker offers the replacement ID: " + refusal);
        Assert(!refusal.Contains(": "), "The refusal stays plain sentences: " + refusal);
        var pads = new FakePadWorld();
        pads.Segments["Sj7c"] = new List<double> { 400 }; pads.Segments["Sx"] = new List<double> { 100 };
        var pad = new FakeMarker { Id = "Mpad", Segment = "Sj7c", End = "a", Distance = 185 };
        var other = new FakeMarker { Id = "Mpad", Segment = "Sx", End = "a", Distance = 10, Position = new double[] { 45, 1, 2 } };
        pads.Objects["World/Roads/Crossing/Crossing Pad"] = new List<object> { pad }; pads.Objects["World/Roads/Crossing (1)/Crossing Pad"] = new List<object> { other };
        foreach (var m in new[] { pad, other }) { pads.Load(m); pads.Relative(m); pads.Generated(m); }
        var padRefusal = new PatchEngine(new CrossingPadScene(pads, Capability.Unchecked)).Apply("{\"formatVersion\":1,\"sourceMap\":{\"mapId\":\"map\"},\"modifications\":{\"pad\":{\"target\":{\"scene\":\"" + Scene + "\",\"path\":\"World/Roads/Crossing/Crossing Pad\",\"component\":\"Track.TrackMarker\",\"structure\":\"" + CrossingPadScene.Structure + "\"},\"active\":false,\"dependsOn\":[]}}}").Outcomes["pad"].Error;
        Assert(padRefusal.Contains("Mpad") && padRefusal.Contains(ReplacementMarkerIds.Offer), "A crossing pad's refusal offers the replacement ID: " + padRefusal);
    }
    static void ActiveHolderShowsTheProblemAndInactiveHolderTheExplanation() {
        var w = new World();
        MarkerIdHolders Holders(FakeMarker m) => w.Markers.IdHolders(m).With(w.Markers.Registrations(m));
        var speed = Holders(w.Speed).Problem(w.Speed, true);
        Assert(speed != null && speed.Contains("Mg6m") && speed.Contains(ReplacementMarkerIds.Offer) && !speed.Contains(": "), "The active speed sign shows a duplicate-id problem that names the id and offers the replacement ID: " + speed);
        Assert(Holders(w.Yard).Problem(w.Yard, true) == null && Holders(w.Yard).Dependencies(w.Yard, true).Count == 3, "The inactive Yard Limit shows the explanation without a problem");
        Assert(Holders(w.Yard).Dependencies(w.Yard, true)[0].EndsWith(ReplacementMarkerIds.Offer, StringComparison.Ordinal), "The explanation of a holder that can receive a replacement ID offers the repair, also when it is inactive");
        Assert(!Holders(w.Yard).Dependencies(w.Yard)[0].Contains(ReplacementMarkerIds.Offer), "The explanation of a holder that cannot receive one does not offer it");
        Assert(Holders(w.Speed).Problem(w.Speed, false) == null, "An active holder that cannot receive a replacement ID, such as a crossing pad, has no problem");
        Assert(Holders(w.Whistles[0]).Problem(w.Whistles[0], true).Contains("2 other scene markers"), "A group names how many others share the id: " + Holders(w.Whistles[0]).Problem(w.Whistles[0], true));
        Assert(Holders(w.Unrelated).Problem(w.Unrelated, true) == null, "An id of its own is no problem");
        // The Object tab's Detected problems section agrees with the repair it offers: an inactive generic holder has no
        // problem, so the section says why instead of None detected beside Repair duplicate ID.
        var yardLines = Holders(w.Yard).Dependencies(w.Yard, true);
        Assert(CommandBand.OffersDuplicateRepair(TrackMarkerScene.Structure, Holders(w.Yard).Duplicate) && !CommandBand.OffersDuplicateRepair(null, Holders(w.Yard).Duplicate)
            && !CommandBand.OffersDuplicateRepair(TrackMarkerScene.Structure, Holders(w.Unrelated).Duplicate),
            "Repair duplicate ID is offered for a generic track marker whose explanation names a duplicate marker ID");
        Assert(CommandBand.NoDetectedProblems(true) == "None while this marker is inactive. The patcher refuses changes to its activity, binding, and track-following placement until its duplicate marker ID is repaired.",
            "Beside the repair, the section says why the duplicate marker ID is no problem now and what it still refuses: " + CommandBand.NoDetectedProblems(true));
        Assert(CommandBand.NoDetectedProblems(false) == "None detected", "Without the repair the section reads None detected");
    }

    // Guided Review checks the replacement ID against the world as Apply does, before anything changes: an ID that
    // another scene marker or a map object uses is refused in Review, naming its user.
    static void ReviewChecksTheIdAgainstTheWorld() {
        var w = new World(); var yard = Marker(YardPath); var before = w.Registrations();
        var marker = w.Session.MarkerIdRefusal(yard, "Mown");
        Assert(marker != null && marker.StartsWith("Replacement ID Mown is already used by the scene marker ", StringComparison.Ordinal) && marker.Contains(UnrelatedPath), "An ID another scene marker uses is refused, naming it: " + marker);
        Assert(w.Session.MarkerIdRefusal(yard, "water-tower-1") == ReplacementMarkerIds.UsedByMapObject("water-tower-1"), "An ID a map object uses is refused, naming it");
        Assert(w.Session.MarkerIdRefusal(yard, "flare:1").Contains("begins with flare:"), "A reserved prefix is refused");
        Assert(w.Session.MarkerIdRefusal(yard, "Mg6m-yard") == null, "A free ID passes Review");
        Assert(w.Registrations() == before && w.Markers.Mutations == 0 && w.Yard.Id == "Mg6m", "The check changes nothing: " + w.Registrations());
        Assert(w.Session.MarkerIdRefusal(yard, "Mg6m") == null, "The marker's own ID is left to Apply, which treats it as no change or a clear");
        // The guided task's Review step asks the session with its draft, stays in Review with the recovery, and keeps
        // Apply unavailable with the refusal until Back.
        var guided = new RailroaderScenePatcher.GuidedTaskState();
        var target = new SceneObservation(new object(), yard, "Generic track marker", false, new double[] { 1, 2, 3 }, new double[] { 0, 0, 0, 1 }, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), "placement");
        guided.Start(RailroaderScenePatcher.GuidedTaskKind.MarkerId, target, new[] { "Mg6m" });
        guided.SetValues(new[] { "Mown" }); guided.Review();
        var refused = guided.CheckReview(w.Session.MarkerIdRefusal, "Click Back to correct the values.");
        Assert(refused != null && refused.Contains(UnrelatedPath) && guided.Step == RailroaderScenePatcher.GuidedTaskStep.Review && guided.Recovery == "Click Back to correct the values." && guided.ApplyBlock == refused,
            "Review refuses the used ID with its recovery and keeps Apply unavailable: " + refused + " / " + guided.ApplyBlock);
        guided.Back();
        Assert(guided.ApplyBlock == null && guided.Step == RailroaderScenePatcher.GuidedTaskStep.Values, "Back clears the refusal");
        guided.SetValues(new[] { "Mg6m-yard" }); guided.Review();
        Assert(guided.CheckReview(w.Session.MarkerIdRefusal, "Click Back to correct the values.") == null && guided.ApplyBlock == null, "A free ID passes Review and Apply stays available");
        var placement = new RailroaderScenePatcher.GuidedTaskState();
        placement.Start(RailroaderScenePatcher.GuidedTaskKind.Placement, target, new[] { "1", "2", "3", "0", "0", "0" }); placement.Review();
        Assert(placement.CheckReview((t, id) => "asked", "r") == null, "Review asks about a replacement ID only for that task");
        Assert(w.Registrations() == before && w.Markers.Mutations == 0, "Review changes nothing");
        // Every replacement ID refusal already says what to enter instead, so its correction adds no second instruction.
        foreach (var id in new[] { "Mown", "water-tower-1", "flare:1", " Mx", "" }) {
            var outcome = w.Session.SetMarkerId(yard, id, null);
            var recovery = RecoveryGuidance.For(outcome, "Marker ID", "Set marker ID " + id, TrackMarkerScene.Structure);
            Assert(!outcome.Applied && recovery.Correction == "Nothing changed.", "\"" + id + "\": the correction adds no second instruction: " + outcome.Error + " / " + recovery.Correction);
        }
        var other = RecoveryGuidance.For(w.Session.SetMarkerId(new TargetIdentity(Scene, "World/Missing", "Track.TrackMarker", TrackMarkerScene.Structure), "Mfree", null), "Marker ID", "Set marker ID", TrackMarkerScene.Structure);
        Assert(other != null && other.Correction.StartsWith("Nothing changed.", StringComparison.Ordinal) && other.Correction != "Nothing changed.", "Another refusal keeps its correction: " + other?.Correction);
    }
    // Clear binding of a marker or crossing pad is available only while this mod sets its track binding; otherwise it
    // states that there is nothing to clear, as Clear ID and Clear location do.
    static void ClearBindingStatesWhenThereIsNothingToClear() {
        var w = new World(); var unrelated = Marker(UnrelatedPath);
        Assert(!w.Session.HasTrackBinding(unrelated), "An unchanged marker has no track binding value");
        Assert(RailroaderScenePatcher.CommandBand.ClearBindingReason(false) == "This mod sets no track binding for this object, so there is nothing to clear." && RailroaderScenePatcher.CommandBand.ClearBindingReason(true) == null,
            "Clear binding states when there is nothing to clear");
        Assert(w.Session.Bind(unrelated, MarkerBinding.At(new TrackLocation("Sa", "a", 10))).Applied && w.Session.HasTrackBinding(unrelated), "A rebind sets the track binding value");
        Assert(w.Session.Edit(Marker(WhistlePaths[0]), new Placement(new[] { 1080.0, 1, 2 }, new[] { 0.0, 0, 0, 1 }), null).Applied && !w.Session.HasTrackBinding(Marker(WhistlePaths[0])), "A placement alone sets no track binding value");
    }
    // The Marker ID row of the Connections tab and its guided task: the replacement ID stays visible and disabled with its
    // reason for any marker that does not take one, and Set id and Clear id state why they cannot be used.
    static void MarkerIdRowStatesItsReasons() {
        // A milepost and a starter placement marker are native track markers of type Generic too; the reason names the family.
        Assert(RailroaderScenePatcher.CommandBand.MarkerIdUnavailable("Milepost", false, "Mpad", 1, false) == "Requires a supported scene marker",
            "A marker of another family keeps the row disabled with its reason: " + RailroaderScenePatcher.CommandBand.MarkerIdUnavailable("Milepost", false, "Mpad", 1, false));
        Assert(ReplacementMarkerIds.NotSupported.Contains("supported scene marker"),
            "The refusal names the requirement for a supported scene marker: " + ReplacementMarkerIds.NotSupported);
        Assert(RailroaderScenePatcher.CommandBand.MarkerIdUnavailable("Generic track marker", true, "Mown", 0, false) == "No other object uses its marker ID", "A marker ID of its own needs no replacement");
        Assert(RailroaderScenePatcher.CommandBand.MarkerIdUnavailable("Generic track marker", true, "Mg6m", 1, false) == null && RailroaderScenePatcher.CommandBand.MarkerIdUnavailable("Generic track marker", true, "Mg6m", 0, true) == null,
            "A shared native id offers the replacement ID, and a marker that already has one keeps the row");
        Assert(RailroaderScenePatcher.CommandBand.MarkerIdSetReason(null, "", "Mg6m") == ReplacementMarkerIds.Empty, "An empty field states the reason");
        Assert(RailroaderScenePatcher.CommandBand.MarkerIdSetReason(null, "flare:1", "Mg6m").StartsWith("Replacement ID flare:1 begins with flare:", StringComparison.Ordinal), "A reserved prefix states the reason");
        Assert(RailroaderScenePatcher.CommandBand.MarkerIdSetReason(null, "Mg6m", "Mg6m") == "The field already contains the marker's current ID.", "The current id has nothing to set");
        Assert(RailroaderScenePatcher.CommandBand.MarkerIdSetReason("Editing is unavailable.", "Mx", "Mg6m") == "Editing is unavailable." && RailroaderScenePatcher.CommandBand.MarkerIdSetReason(null, "Mx", "Mg6m") == null, "The general reason comes first");
        Assert(RailroaderScenePatcher.CommandBand.ClearMarkerIdReason(false) == "This mod sets no replacement ID for this marker, so there is nothing to clear." && RailroaderScenePatcher.CommandBand.ClearMarkerIdReason(true) == null, "Clear id states when there is nothing to clear");
        Assert(RailroaderScenePatcher.GuidedTaskState.Tasks.Contains(RailroaderScenePatcher.GuidedTaskKind.MarkerId), "The guided task list offers the replacement ID");
        Assert(RailroaderScenePatcher.CommandBand.MarkerIdSetReason(null, " Mx", "Mg6m").Contains("begins or ends with a space"), "A space at either end states the reason");
        Assert(RailroaderScenePatcher.CommandBand.ClearMarkerIdReason("Editing is unavailable.", true) == "Editing is unavailable.", "Clear ID follows the general edit block first");
        Assert(RailroaderScenePatcher.CommandBand.SharersCaption("Mg6m", "Mg6m") == "Also using Marker ID Mg6m (ambiguous)" && RailroaderScenePatcher.CommandBand.SharersCaption("Mg6m", "Mg6m-yard") == "Still using Marker ID Mg6m, the underlying ID",
            "After the repair the caption no longer says the marker holds the underlying ID");
    }

    // Criterion 13 for track following: the replacement ID applies before a track-following placement in the same
    // modification, which without it is refused for a holder of a duplicate marker ID.
    static void ReplacementIdAppliesBeforeTrackFollowing() {
        const string follow = "\"placement\":{\"mode\":\"trackFollowing\",\"track\":{\"node\":\"N1\"},\"offset\":[0,0,0],\"rotation\":[0,0,0,1]}";
        var refused = new World();
        var alone = refused.Engine.Apply(Doc(Item("yard", YardPath, follow))).Outcomes["yard"];
        Assert(!alone.Applied && alone.Error.Contains("Mg6m"), "Track following alone stays refused for the duplicate: " + alone.Error);
        var w = new World(); var speed = w.Own(w.Speed);
        var outcome = w.Engine.Apply(Doc(Item("yard", YardPath, "\"markerId\":\"Mg6m-yard\"," + follow))).Outcomes["yard"];
        Assert(outcome.Applied && w.Yard.Id == "Mg6m-yard" && w.Yard.Position[0] == 50, "The replacement ID applies first and the Yard Limit follows the node: " + outcome.Error + " " + String.Join(",", w.Yard.Position));
        Assert(w.Own(w.Speed) == speed && w.Speed.Id == "Mg6m", "The speed sign keeps its registration: " + w.Registrations());
    }
    // A holder's edit that is possible only because another holder took a replacement ID depends on that modification:
    // scene patch editing names it in dependsOn, so the file loads it first after Save, whatever the key order. The
    // replacement ID cannot then be removed or cleared while that edit needs it.
    static void DependentEditsLoadAfterTheReplacementId() {
        var w = new World();
        var yard = Marker(YardPath); var speed = Marker(SpeedPath);
        Assert(w.Session.SetMarkerId(yard, "Mg6m-yard", null).Applied, "The Yard Limit takes the replacement ID");
        var bind = w.Session.Bind(speed, MarkerBinding.At(new TrackLocation("Sjdl", "a", 12)));
        Assert(bind.Applied && w.Own(w.Speed) == "Sjdl|a|12", "The speed sign, now the only holder of Mg6m, takes a rebind: " + bind.Error);
        var items = JObject.Parse(w.Session.ScenePatchFileText)["modifications"].Children<JProperty>().ToDictionary(p => (string)p.Value["target"]["path"], p => p);
        var yardKey = items[YardPath].Name;
        Assert(String.CompareOrdinal(items[SpeedPath].Name, yardKey) < 0 && items[SpeedPath].Value["dependsOn"].Select(d => (string)d).SequenceEqual(new[] { yardKey }),
            "The speed sign's modification sorts before the Yard Limit's and names it in dependsOn: " + w.Session.ScenePatchFileText);
        var removed = w.Session.Remove(yard);
        Assert(!removed.Applied && removed.Error.Contains(items[SpeedPath].Name) && w.Yard.Id == "Mg6m-yard", "Remove modification on the Yard Limit is refused while the speed sign depends on it: " + removed.Error);
        Assert(w.Session.Edit(yard, new Placement(new[] { 1041.0, 1, 2 }, new[] { 0.0, 0, 0, 1 }), null).Applied, "The Yard Limit's modification takes a placement as well");
        var cleared = w.Session.SetMarkerId(yard, null, null);
        Assert(!cleared.Applied && cleared.Error.Contains(items[SpeedPath].Name) && cleared.Error.Contains("dependsOn") && w.Yard.Id == "Mg6m-yard", "Clear ID is refused while the speed sign depends on it: " + cleared.Error);
        Assert(w.MapEditor.Save() == null, "Save writes the file");
        var fresh = new World();
        var reload = fresh.Engine.Apply(w.Store.Patch);
        Assert(reload.Outcomes.Values.All(o => o.Applied) && fresh.Registrations() == w.Registrations(), "A reload applies the replacement ID before the rebind: " + String.Join(" | ", reload.Outcomes.Values.Select(o => o.Error)) + " " + fresh.Registrations());
        // The follow- case: the speed sign follows a node after the Yard Limit took its replacement ID.
        var f = new World();
        Assert(f.Session.SetMarkerId(yard, "Mg6m-yard", null).Applied, "The Yard Limit takes the replacement ID");
        var follow = f.Session.Follow(speed, TrackAnchor.Endpoint("N1"));
        Assert(follow.Applied, "The speed sign follows the node: " + follow.Error);
        var followItems = JObject.Parse(f.Session.ScenePatchFileText)["modifications"].Children<JProperty>().ToDictionary(p => (string)p.Value["target"]["path"], p => p);
        Assert(String.CompareOrdinal(followItems[SpeedPath].Name, followItems[YardPath].Name) < 0 && followItems[SpeedPath].Value["dependsOn"].Select(d => (string)d).Contains(followItems[YardPath].Name),
            "The follow- modification names the replacement ID's modification in dependsOn: " + f.Session.ScenePatchFileText);
        Assert(f.MapEditor.Save() == null, "Save writes the file");
        var again = new World();
        var followed = again.Engine.Apply(f.Store.Patch);
        Assert(followed.Outcomes.Values.All(o => o.Applied) && again.Registrations() == f.Registrations(), "A reload applies the replacement ID before track following: " + String.Join(" | ", followed.Outcomes.Values.Select(o => o.Error)));
    }
    // Set ID with the underlying ID returns the marker to that ID, as Clear ID does, so it takes the same refusals: while
    // the modification itself still sets activity, a binding or track following, and while another holder depends on it.
    static void SettingTheUnderlyingIdIsAClear() {
        var w = new World();
        var yard = Marker(YardPath); var speed = Marker(SpeedPath);
        Assert(w.Session.SetMarkerId(yard, "Mg6m-yard", null).Applied && w.Session.Edit(yard, null, true).Applied
            && w.Session.Bind(yard, MarkerBinding.At(new TrackLocation("pi3pzp", "a", 3))).Applied, "The Yard Limit takes a replacement ID, Enable and a rebind");
        var own = w.Session.SetMarkerId(yard, "Mg6m", null);
        Assert(!own.Applied && own.Error.Contains("need its replacement ID") && w.Yard.Id == "Mg6m-yard", "Set ID with the underlying ID is refused while the Yard Limit's own settings need the replacement ID: " + own.Error);
        Assert(w.Session.Bind(speed, MarkerBinding.At(new TrackLocation("Sjdl", "a", 12))).Applied, "The speed sign takes a dependent rebind");
        var before = w.Registrations(); var text = w.Session.ScenePatchFileText;
        var dependent = w.Session.SetMarkerId(yard, "Mg6m", null);
        Assert(!dependent.Applied && dependent.Failure == FailureKind.Refused && dependent.Error.Contains("dependsOn") && w.Registrations() == before && w.Session.ScenePatchFileText == text,
            "Set ID with the underlying ID is refused while the speed sign depends on the replacement ID: " + dependent.Error);
        // A Yard Limit whose modification sets only the replacement ID: Set ID with the underlying ID would remove the
        // modification, which the general dependsOn rule refuses.
        var only = new World();
        Assert(only.Session.SetMarkerId(yard, "Mg6m-yard", null).Applied && only.Session.Bind(speed, MarkerBinding.At(new TrackLocation("Sjdl", "a", 12))).Applied, "Replacement ID and a dependent rebind");
        var leave = only.Session.SetMarkerId(yard, "Mg6m", null);
        Assert(!leave.Applied && leave.Error.Contains("dependsOn") && only.Yard.Id == "Mg6m-yard", "Set ID with the underlying ID cannot remove a modification another one depends on: " + leave.Error);
        // Without any dependency it clears, as Clear ID does.
        var free = new World();
        Assert(free.Session.SetMarkerId(yard, "Mg6m-yard", null).Applied, "The Yard Limit takes a replacement ID");
        var back = free.Session.SetMarkerId(yard, "Mg6m", null);
        Assert(back.Applied && free.Yard.Id == "Mg6m" && !free.Session.HasMarkerId(yard), "Set ID with the underlying ID clears the mod's value: " + back.Error);
    }
    // A dependency on another holder's replacement ID leaves dependsOn when the holder's modification no longer sets
    // activity, a binding or track following, so the replacement ID can be removed again.
    static void StaleDependencyLeavesWithTheSetting() {
        var w = new World();
        var yard = Marker(YardPath); var speed = Marker(SpeedPath);
        Assert(w.Session.SetMarkerId(yard, "Mg6m-yard", null).Applied, "The Yard Limit takes a replacement ID");
        Assert(w.Session.Edit(speed, new Placement(new[] { 1031.0, 1, 2 }, new[] { 0.0, 0, 0, 1 }), null).Applied && w.Session.Bind(speed, MarkerBinding.At(new TrackLocation("Sjdl", "a", 12))).Applied,
            "The speed sign takes a placement and a dependent rebind");
        Assert(w.Session.Bind(speed, null).Applied, "Clearing the speed sign's binding keeps its placement");
        var item = JObject.Parse(w.Session.ScenePatchFileText)["modifications"].Children<JProperty>().Single(p => (string)p.Value["target"]["path"] == SpeedPath).Value;
        Assert(item["placement"] != null && !item["dependsOn"].Any(), "The speed sign's modification no longer names the Yard Limit's: " + item.ToString(Newtonsoft.Json.Formatting.None));
        Assert(w.Session.Remove(yard).Applied && w.Yard.Id == "Mg6m", "The Yard Limit's replacement ID can be removed again: " + w.Registrations());
    }
    // Dropping the entries of other holders' replacement IDs leaves the modification's own dependsOn entries alone.
    static void OwnDependenciesStayWhenTheReplacementEntriesLeave() {
        string Move(string key, string path, double x, string deps) => "\"" + key + "\":{\"target\":{\"scene\":\"" + Scene + "\",\"path\":\"" + path + "\",\"component\":\"Track.TrackMarker\",\"structure\":\"track-marker-v1\"},\"placement\":{\"mode\":\"fixed\",\"position\":[" + x + ",1,2],\"rotation\":[0,0,0,1]},\"dependsOn\":" + deps + "}";
        var store = new Store { Patch = Doc(Move("a-unrelated", UnrelatedPath, 1061, "[]") + "," + Move("b-speed", SpeedPath, 1031, "[\"a-unrelated\"]")) };
        var w = new World(store);
        var yard = Marker(YardPath); var speed = Marker(SpeedPath);
        Assert(w.Session.SetMarkerId(yard, "Mg6m-yard", null).Applied && w.Session.Bind(speed, MarkerBinding.At(new TrackLocation("Sjdl", "a", 12))).Applied, "Replacement ID and a dependent rebind");
        string[] Deps() => JObject.Parse(w.Session.ScenePatchFileText)["modifications"]["b-speed"]["dependsOn"].Select(d => (string)d).ToArray();
        var yardKey = JObject.Parse(w.Session.ScenePatchFileText)["modifications"].Children<JProperty>().Single(p => (string)p.Value["target"]["path"] == YardPath).Name;
        Assert(Deps().SequenceEqual(new[] { "a-unrelated", yardKey }), "The rebind adds the replacement ID's key next to the own entry: " + String.Join(",", Deps()));
        Assert(w.Session.Bind(speed, null).Applied && Deps().SequenceEqual(new[] { "a-unrelated" }), "Clearing the binding drops only the replacement ID's key: " + String.Join(",", Deps()));
    }
    // A holder that takes a replacement ID of its own no longer needs another holder's replacement ID first, so the
    // entry leaves and the other holder's replacement ID can be removed again.
    static void AHolderThatTakesItsOwnIdDropsTheDependency() {
        var w = new World();
        var yard = Marker(YardPath); var speed = Marker(SpeedPath);
        Assert(w.Session.SetMarkerId(yard, "Mg6m-yard", null).Applied && w.Session.Bind(speed, MarkerBinding.At(new TrackLocation("Sjdl", "a", 12))).Applied, "Replacement ID and a dependent rebind");
        Assert(w.Session.SetMarkerId(speed, "Mg6m-speed", null).Applied, "The speed sign takes a replacement ID of its own");
        var item = JObject.Parse(w.Session.ScenePatchFileText)["modifications"].Children<JProperty>().Single(p => (string)p.Value["target"]["path"] == SpeedPath).Value;
        Assert(!item["dependsOn"].Any(), "The speed sign's modification no longer names the Yard Limit's: " + item.ToString(Newtonsoft.Json.Formatting.None));
        Assert(w.Session.Remove(yard).Applied && w.Yard.Id == "Mg6m" && w.Own(w.Speed) == "Sjdl|a|12", "The Yard Limit's replacement ID can be removed again: " + w.Registrations());
        Assert(w.MapEditor.Save() == null, "Save writes the file");
        var fresh = new World();
        Assert(fresh.Engine.Apply(w.Store.Patch).Outcomes.Values.All(o => o.Applied) && fresh.Registrations() == w.Registrations(), "A reload reproduces both markers: " + fresh.Registrations());
    }
    // A map label below a holder that caches another track group than its location makes even a fixed placement
    // rewrite the holder's registration, which a duplicate marker ID refuses: such a placement depends on the
    // replacement ID of the other holder as well.
    static void AMapLabelCacheMakesAPlacementDependOnTheReplacementId() {
        var w = new World(); w.Speed.CachedGroup = "stale";
        var yard = Marker(YardPath); var speed = Marker(SpeedPath);
        Assert(w.Session.SetMarkerId(yard, "Mg6m-yard", null).Applied, "The Yard Limit takes a replacement ID");
        Assert(w.Session.Edit(speed, new Placement(new[] { 1031.0, 1, 2 }, new[] { 0.0, 0, 0, 1 }), null).Applied, "The speed sign moves; its stale map label cache is corrected");
        var items = JObject.Parse(w.Session.ScenePatchFileText)["modifications"].Children<JProperty>().ToDictionary(p => (string)p.Value["target"]["path"], p => p);
        Assert(items[SpeedPath].Value["dependsOn"].Select(d => (string)d).SequenceEqual(new[] { items[YardPath].Name }), "The placement names the Yard Limit's modification in dependsOn: " + w.Session.ScenePatchFileText);
        // The edit corrected the cache in this world; a later placement still depends on the replacement ID, because a
        // reload starts from the stale cache again.
        Assert(w.Session.Edit(speed, new Placement(new[] { 1032.0, 1, 2 }, new[] { 0.0, 0, 0, 1 }), null).Applied, "A second placement");
        var again = JObject.Parse(w.Session.ScenePatchFileText)["modifications"].Children<JProperty>().Single(p => (string)p.Value["target"]["path"] == SpeedPath).Value;
        Assert(again["dependsOn"].Select(d => (string)d).SequenceEqual(new[] { items[YardPath].Name }), "The second placement keeps the dependency: " + again.ToString(Newtonsoft.Json.Formatting.None));
        Assert(w.MapEditor.Save() == null, "Save writes the file");
        var fresh = new World(); fresh.Speed.CachedGroup = "stale";
        var reload = fresh.Engine.Apply(w.Store.Patch);
        Assert(reload.Outcomes.Values.All(o => o.Applied) && fresh.Speed.Position[0] == 32 && fresh.Yard.Id == "Mg6m-yard", "A reload applies the replacement ID before the placement: " + String.Join(" | ", reload.Outcomes.Values.Select(o => o.Error)));
        // Without the stale cache a placement needs no replacement ID, so it adds no entry.
        var plain = new World();
        Assert(plain.Session.SetMarkerId(yard, "Mg6m-yard", null).Applied && plain.Session.Edit(speed, new Placement(new[] { 1031.0, 1, 2 }, new[] { 0.0, 0, 0, 1 }), null).Applied, "A plain placement");
        var plainItem = JObject.Parse(plain.Session.ScenePatchFileText)["modifications"].Children<JProperty>().Single(p => (string)p.Value["target"]["path"] == SpeedPath).Value;
        Assert(!plainItem["dependsOn"].Any(), "A plain placement adds no dependency: " + plainItem.ToString(Newtonsoft.Json.Formatting.None));
    }
    // The map objects of the map context could not be read: the ID is refused rather than taken unchecked.
    static void UnreadMapObjectsRefuseTheId() {
        var w = new World(); w.Markers.MapObjects = null; var before = w.Registrations();
        var load = w.Engine.Apply(Doc(Item("yard", YardPath, "\"markerId\":\"Mg6m-yard\""))).Outcomes["yard"];
        Assert(!load.Applied && load.Error.Contains("couldn't be checked against them") && w.Registrations() == before, "At load the ID is refused with the reason: " + load.Error);
        var edit = w.Session.SetMarkerId(Marker(YardPath), "Mg6m-yard", null);
        Assert(!edit.Applied && edit.Failure == FailureKind.Refused && edit.Error.Contains("couldn't be checked against them") && w.Yard.Id == "Mg6m", "In scene patch editing the ID is refused with the reason: " + edit.Error);
    }
    static void SpacesAtEitherEndAreRefused() {
        var w = new World();
        foreach (var id in new[] { " Mg6m-yard", "Mg6m-yard " }) {
            var load = w.Engine.Apply(Doc(Item("yard", YardPath, "\"markerId\":\"" + id + "\""))).Outcomes["yard"];
            Assert(!load.Applied && load.Error.Contains("begins or ends with a space") && w.Yard.Id == "Mg6m", "Replacement ID \"" + id + "\" is refused: " + load.Error);
            var edit = w.Session.SetMarkerId(Marker(YardPath), id, null);
            Assert(!edit.Applied && edit.Error.Contains("begins or ends with a space"), "In scene patch editing too: " + edit.Error);
        }
    }

    // In scene patch editing: the repair, Enable and rebind of the Yard Limit, Undo and Redo with matching dirty state, Remove
    // modification back to the underlying id, Save in canonical order with the patcher dependency, a stricter constraint
    // kept, and a reload that reproduces the replacement ID and every holder's registration.
    static void ScenePatchEditingAppliesUndoesRemovesAndSaves() {
        var w = new World();
        var all = new[] { PatchEditingSession.NativeData, PatchEditingSession.PatchData, PatchEditingSession.Metadata };
        void Persistence(bool dirty, string[] outstanding, string step) {
            var now = w.Session.Outstanding(w.MapEditor.NativeDirty);
            Assert(w.MapEditor.IsDirty == dirty && now.SequenceEqual(outstanding), step + ": title indication and Save availability read " + w.MapEditor.IsDirty + " for outstanding " + String.Join(", ", now));
        }
        var before = w.Registrations();
        var yard = Marker(YardPath);
        Assert(w.Session.SetMarkerId(yard, "Mg6m-yard", null).Applied && w.Yard.Id == "Mg6m-yard", "The Yard Limit takes the replacement ID");
        Assert(w.Session.MarkerIdOf(yard) == "Mg6m-yard" && w.Session.HasMarkerId(yard), "The session reads the id and that this mod sets it");
        Assert(w.Session.Changes(yard).Contains("Marker ID: from Mg6m (unverified) to Mg6m-yard (unverified)"), "The Changes tab names the replacement ID: " + String.Join(" | ", w.Session.Changes(yard)));
        Persistence(true, all, "After the replacement ID");
        var enable = w.Session.Edit(yard, null, true);
        Assert(enable.Applied && w.Yard.Active && w.Own(w.Yard) == "S9sc|b|20", "Enable now applies and registers the Yard Limit under its replacement ID: " + enable.Error + " " + w.Registrations());
        var rebind = w.Session.Bind(yard, MarkerBinding.At(new TrackLocation("pi3pzp", "a", 3)));
        Assert(rebind.Applied && w.Own(w.Yard) == "pi3pzp|a|3", "The rebind to pi3pzp applies: " + rebind.Error);
        Assert(w.Own(w.Speed) == "Sjdl|a|10" && w.Speed.Id == "Mg6m", "The speed sign stays registered under Mg6m: " + w.Registrations());
        var repaired = w.Registrations();
        w.MapEditor.Undo(); w.MapEditor.Undo(); w.MapEditor.Undo();
        Assert(w.Registrations() == before, "Undo returns the underlying id and every registration: " + w.Registrations());
        Persistence(false, new string[0], "After Undo");
        w.MapEditor.Redo(); w.MapEditor.Redo(); w.MapEditor.Redo();
        Assert(w.Registrations() == repaired, "Redo reapplies the replacement ID, Enable and rebind: " + w.Registrations());
        Persistence(true, all, "After Redo");
        var removed = w.Session.Remove(yard);
        Assert(removed.Applied && w.Registrations() == before, "Remove modification returns the underlying id and every registration: " + removed.Error + " " + w.Registrations());
        w.MapEditor.Undo();
        Assert(w.Registrations() == repaired, "Undo of the removal reapplies the repair");
        // The mod's value cleared alone: the id returns while Enable and the rebind stay refused for the duplicate.
        var cleared = w.Session.SetMarkerId(yard, null, null);
        Assert(!cleared.Applied && cleared.Error.Contains("Mg6m") && w.Registrations() == repaired, "Clearing the id while Enable and the rebind need it is refused before mutation: " + cleared.Error);
        // The speed sign takes an id of its own too; Save writes both.
        Assert(w.Session.SetMarkerId(Marker(SpeedPath), "Mg6m-speed", null).Applied && w.Own(w.Speed) == "Sjdl|a|10" && w.Speed.Id == "Mg6m-speed", "An active holder takes a replacement ID and keeps its registration under it: " + w.Registrations());
        Assert(w.MapEditor.Save() == null && w.Store.Info.Contains("crankyant/scene-patcher >=" + ReplacementMarkerIds.RequiredVersion) && (int)JObject.Parse(w.Store.Patch)["formatVersion"] == 1,
            "Save keeps format version 1 and raises the minimum patcher dependency: " + w.Store.Info);
        var saved = JObject.Parse(w.Store.Patch)["modifications"].Children<JProperty>().Select(p => (JObject)p.Value).ToArray();
        var yardItem = saved.Single(i => (string)i["target"]["path"] == YardPath);
        Assert(yardItem.Properties().Select(p => p.Name).SequenceEqual(new[] { "target", "markerId", "relationships", "dependsOn", "active" }) && (string)yardItem["markerId"] == "Mg6m-yard",
            "Save writes the replacement ID at its place in the canonical order: " + yardItem.ToString(Newtonsoft.Json.Formatting.None));
        Persistence(false, new string[0], "After Save");
        var fresh = new World();
        var reload = fresh.Engine.Apply(w.Store.Patch);
        Assert(reload.Outcomes.Values.All(o => o.Applied) && fresh.Registrations() == w.Registrations(), "A reloaded world reproduces the replacement IDs and every holder's registration: " + String.Join(" | ", reload.Outcomes.Values.Select(o => o.Error)) + " " + fresh.Registrations());
        var strict = new World(new Store { Info = "{\"identifier\":\"author/pack\",\"version\":\"1.0.0\",\"dependencies\":{\"required\":[\"crankyant/scene-patcher >=0.9.0\"]}}" });
        Assert(strict.Session.SetMarkerId(yard, "Mg6m-yard", null).Applied && strict.MapEditor.Save() == null && strict.Store.Info.Contains(">=0.9.0") && !strict.Store.Info.Contains(">=" + ReplacementMarkerIds.RequiredVersion),
            "A stricter existing constraint is kept: " + strict.Store.Info);
        // Clearing the mod's value returns the underlying id, and setting the underlying id stores nothing.
        Assert(strict.Session.SetMarkerId(yard, null, null).Applied && strict.Yard.Id == "Mg6m" && !strict.Session.HasMarkerId(yard), "Clearing the mod's value returns the underlying id");
        var same = strict.Session.SetMarkerId(yard, "Mg6m", null);
        Assert(same.Applied && (same.Unchanged || same.Reverted) && !strict.Session.HasMarkerId(yard), "Setting the underlying id stores no modification: " + same.Error);
    }
    static void ScenePatchEditingRefusesBeforeMutation() {
        foreach (var (id, expected) in new[] { ("", ReplacementMarkerIds.Empty), ("Mown", UnrelatedPath), ("water-tower-1", "map object water-tower-1"), ("passengerStop:x", "passengerStop:"), ("Mkft", WhistlePaths[0]) }) {
            var w = new World(); var before = w.Registrations(); var text = w.Session.ScenePatchFileText;
            var outcome = w.Session.SetMarkerId(Marker(YardPath), id, null);
            Assert(!outcome.Applied && outcome.Failure == FailureKind.Refused && outcome.Error.Contains(expected), "Replacement ID \"" + id + "\" is refused before mutation: " + outcome.Error);
            Assert(w.Registrations() == before && w.Markers.Mutations == 0 && w.Session.ScenePatchFileText == text && !w.MapEditor.IsDirty && !w.MapEditor.CanUndo, id + ": nothing changed");
        }
        // Any sharer can receive the replacement ID: here the active speed sign, then one whistle sign of the group.
        var any = new World();
        Assert(any.Session.SetMarkerId(Marker(SpeedPath), "Mg6m-speed", null).Applied && any.Own(any.Speed) == "Sjdl|a|10", "The active speed sign can receive the replacement ID");
        Assert(any.Session.Edit(Marker(YardPath), null, true).Applied && any.Own(any.Yard) == "S9sc|b|20" && any.Yard.Id == "Mg6m", "With the speed sign repaired, the Yard Limit keeps Mg6m and can be enabled: " + any.Registrations());
        var group = new World(); var others = new[] { group.Own(group.Whistles[0]), group.Own(group.Whistles[1]) };
        Assert(group.Session.SetMarkerId(Marker(WhistlePaths[2]), "Mkft-c", null).Applied && group.Session.Edit(Marker(WhistlePaths[2]), null, false).Applied, "A whistle sign takes a replacement ID and is disabled");
        Assert(group.Own(group.Whistles[0]) == others[0] && group.Own(group.Whistles[1]) == others[1], "The other whistle signs keep their registrations: " + group.Registrations());
        // A sign that still shares Mkft with another holder stays refused.
        var still = group.Session.Edit(Marker(WhistlePaths[1]), null, false);
        Assert(!still.Applied && still.Error.Contains("Mkft"), "The remaining pair still refuses an activity edit: " + still.Error);
    }
}
