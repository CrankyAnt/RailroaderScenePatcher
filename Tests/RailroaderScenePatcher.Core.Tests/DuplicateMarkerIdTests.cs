// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

internal sealed class MarkerIdTestWorld {
    public const string Scene = "BushnellWhittier";
    public const string SpeedPath = "World/Large Scenery/Signs/Speed - Fontana South Curve (3)", YardPath = "World/Large Scenery/Signs/Yard Limit", UnrelatedPath = "World/Large Scenery/Signs/Unrelated";
    public static readonly string[] WhistlePaths = { "World/Roads/Grade Crossing - A/Whistle Sign W", "World/Roads/Grade Crossing - B/Whistle Sign W", "World/Roads/Grade Crossing - C/Whistle Sign W" };
    public const string PadPath = "World/Roads/Crossing/Crossing Pad", OtherPadPath = "World/Roads/Crossing (1)/Crossing Pad";

    public static TargetIdentity Marker(string path) => new TargetIdentity(Scene, path, "Track.TrackMarker", TrackMarkerScene.Structure);
    public static TargetIdentity PadMarker(string path) => new TargetIdentity(Scene, path, "Track.TrackMarker", CrossingPadScene.Structure);
    public static string Item(string key, string path, string body) => "\"" + key + "\":{\"target\":{\"scene\":\"" + Scene + "\",\"path\":\"" + path + "\",\"component\":\"Track.TrackMarker\",\"structure\":\"track-marker-v1\"}," + body + ",\"dependsOn\":[]}";
    public static string PadItem(string key, string path, string body) => "\"" + key + "\":{\"target\":{\"scene\":\"" + Scene + "\",\"path\":\"" + path + "\",\"component\":\"Track.TrackMarker\",\"structure\":\"" + CrossingPadScene.Structure + "\"}," + body + ",\"dependsOn\":[]}";
    public static string Fix(double x) => FixedPlacement(new[] { x, 1, 2 });
    public static Placement Place(double x) => new Placement(new[] { x, 1, 2 }, new[] { 0.0, 0, 0, 1 });

    public readonly FakeMarkerWorld Markers;
    public FakeMarker Speed, Yard, Unrelated;
    public FakeMarker[] Whistles;
    public TrackScene Tracks = new TrackScene();
    public Store Store;
    public NativeMapEditor MapEditor = new NativeMapEditor();
    public PatchEditingSession Session;
    public SceneCapabilities Capabilities;
    public PatchEngine Engine;

    public MarkerIdTestWorld(Store store = null, FakeMarkerWorld markers = null) {
        Markers = markers ?? new FakeMarkerWorld(); Store = store ?? new Store();
        foreach (var s in new[] { "Sa", "Sb", "Sc", "pi3pzp", "Sps" }) { Markers.Segments[s] = new List<double> { 50 }; Markers.Groups[s] = null; }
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

    public string Registrations() => String.Join(" ", new[] { Speed, Yard, Unrelated }.Concat(Whistles).Select(m =>
        m.Id + ":" + m.Active + ":" + m.Segment + ":" + String.Join(",", Markers.Registrations(m).Select(r => r.Bucket + "|" + r.Location.End + "|" + r.Location.Distance + (r.HoldsMarker ? "" : "|" + (r.OwnerName ?? "foreign"))))));

    public string Own(FakeMarker m) {
        var own = Markers.Registrations(m).Where(r => r.HoldsMarker).Select(r => r.Bucket + "|" + r.Location.End + "|" + r.Location.Distance).ToArray();
        return own.Length == 0 ? "none" : String.Join(",", own);
    }

    public static (FakePadWorld World, FakeMarker Pad, FakeMarker Other, SceneCapabilities Capabilities, NativeMapEditor Editor, PatchEditingSession Session) PadWorld(bool padActive = true) {
        var world = new FakePadWorld();
        world.Segments["Sj7c"] = new List<double> { 400 }; world.Segments["Sx"] = new List<double> { 100 };
        var pad = new FakeMarker { Id = "Mpad", Segment = "Sj7c", End = "a", Distance = 185, Active = padActive };
        var other = new FakeMarker { Id = "Mpad", Segment = "Sx", End = "a", Distance = 10, Position = new double[] { 45, 1, 2 } };
        world.Objects[PadPath] = new List<object> { pad }; world.Objects[OtherPadPath] = new List<object> { other };
        foreach (var m in new[] { pad, other }) { world.Load(m); world.Relative(m); world.Generated(m); }
        world.Mutations = 0;
        var tracks = new TrackScene(); tracks.Poses["node:N1"] = new TrackPose(new[] { 1050.0, 1, 2 }, new[] { 0.0, 0, 0, 1 });
        var caps = new SceneCapabilities(() => world.MapIds) { Tracks = tracks };
        caps.Add(new CrossingPadScene(world, Capability.Unchecked));
        var editor = new NativeMapEditor();
        var session = new PatchEditingSession(new PatchEngine(caps), editor, new Store()); editor.Session = session;
        return (world, pad, other, caps, editor, session);
    }
}

static class DuplicateMarkerIdTests {
    static TargetIdentity Marker(string path) => MarkerIdTestWorld.Marker(path);
    static string Item(string key, string path, string body) => MarkerIdTestWorld.Item(key, path, body);

    public static void Run() {
        RefusalsBeforeMutation();
        AnotherHoldersRegistrationNeverCountsAsThisMarkers();
        PlacementOfAHolderKeepsEveryRegistration();
        InspectorListsHoldersAndForeignRegistrations();
        LoadFailsChangingModificationsOfHoldersAndKeepsTheRest();
        PadHoldersRefuseActivityBindingAndFollowing();
        RegistrationOwnerOutsideTheLoadedMarkersIsAHolder();
        OneObjectWithTwoMarkersIsOneHolder();
        StaleDependentCacheOfAHolderIsRefusedBeforeMutation();
        WriteRefusesARestoreThatWouldReRegisterAHolder();
        Console.WriteLine("PASS: duplicate marker IDs are named and their unsafe edits are refused before mutation");
    }

    static void AssertRefused(MarkerIdTestWorld w, Outcome outcome, string before, string file, string scenario, params string[] holders) {
        Assert(!outcome.Applied && outcome.Failure == FailureKind.Refused && holders.All(outcome.Error.Contains), scenario + " refused naming holders: " + outcome.Error);
        Assert(w.Registrations() == before && w.Markers.Mutations == 0 && w.Session.ScenePatchFileText == file && !w.MapEditor.CanUndo, scenario + ": unchanged");
    }

    static void RefusalsBeforeMutation() {
        var w = new MarkerIdTestWorld(); var before = w.Registrations(); var file = w.Session.ScenePatchFileText;
        var pair = new[] { "Mg6m", MarkerIdTestWorld.SpeedPath, MarkerIdTestWorld.YardPath };
        var group = new[] { "Mkft" }.Concat(MarkerIdTestWorld.WhistlePaths).ToArray();
        foreach (var (name, attempt, holders) in new (string, Func<Outcome>, string[])[] {
            ("enable yard", () => w.Session.Placements.Edit(Marker(MarkerIdTestWorld.YardPath), null, true), pair),
            ("rebind yard", () => w.Session.Settings.Bind(Marker(MarkerIdTestWorld.YardPath), MarkerBinding.At(new TrackLocation("pi3pzp", "a", 3))), pair),
            ("detach yard", () => w.Session.Settings.Bind(Marker(MarkerIdTestWorld.YardPath), MarkerBinding.Detached), pair),
            ("rebind speed", () => w.Session.Settings.Bind(Marker(MarkerIdTestWorld.SpeedPath), MarkerBinding.At(new TrackLocation("Sjdl", "a", 12))), pair),
            ("disable speed", () => w.Session.Placements.Edit(Marker(MarkerIdTestWorld.SpeedPath), null, false), pair),
            ("disable whistle", () => w.Session.Placements.Edit(Marker(MarkerIdTestWorld.WhistlePaths[1]), null, false), group),
            ("rebind whistle", () => w.Session.Settings.Bind(Marker(MarkerIdTestWorld.WhistlePaths[0]), MarkerBinding.At(new TrackLocation("Sb", "a", 30))), group),
            ("follow whistle", () => w.Session.Placements.Follow(Marker(MarkerIdTestWorld.WhistlePaths[2]), FollowAnchor.Endpoint("N1")), group),
        }) AssertRefused(w, attempt(), before, file, name, holders);

        var whistleErr = w.Session.Placements.Edit(Marker(MarkerIdTestWorld.WhistlePaths[1]), null, false).Error;
        Assert(!whistleErr.Contains(MarkerIdTestWorld.SpeedPath) && !whistleErr.Contains("Mg6m"), "Refusal names only holders of its own ID");
        Assert(w.Session.Settings.Bind(Marker(MarkerIdTestWorld.UnrelatedPath), MarkerBinding.At(new TrackLocation("Nnew", "b", 7))).Applied && w.Unrelated.End == "b", "Unique marker binds");

        var f = new MarkerIdTestWorld();
        f.Markers.Groups["Sb"] = "bryson"; f.Markers.EnabledGroups.Add("bryson"); f.Markers.LoadFollower(f.Whistles[1]);
        AssertRefused(f, f.Session.Placements.Edit(Marker(MarkerIdTestWorld.WhistlePaths[1]), null, false), f.Registrations(), f.Session.ScenePatchFileText, "group follower disable", group);
        Assert(!f.Whistles[1].Held && f.Whistles[1].Active && f.Whistles[1].Subscriptions == 1, "Group subscription preserved");
    }

    static void AnotherHoldersRegistrationNeverCountsAsThisMarkers() {
        var w = new MarkerIdTestWorld(); var regs = w.Markers.Registrations(w.Yard);
        Assert(regs.Count == 1 && !regs[0].HoldsMarker && ReferenceEquals(regs[0].Owner, w.Speed), "Graph entry under Mg6m owned by speed sign");
        Assert(w.Session.Placements.Edit(Marker(MarkerIdTestWorld.YardPath), MarkerIdTestWorld.Place(1045), null).Applied, "Coherent registration allows placement");
    }

    static void PlacementOfAHolderKeepsEveryRegistration() {
        var w = new MarkerIdTestWorld(); var before = w.Registrations();
        Assert(w.Session.Placements.Edit(Marker(MarkerIdTestWorld.WhistlePaths[0]), MarkerIdTestWorld.Place(1090), null).Applied && w.Whistles[0].Position[0] == 90 && w.Registrations() == before, "Fixed placement keeps registrations");
        w.MapEditor.Undo();
        Assert(w.Whistles[0].Position[0] == 80 && w.Registrations() == before, "Undo keeps registrations");

        var failPlacement = true;
        var failed = new MarkerIdTestWorld(markers: new FakeMarkerWorld { OnSetPlacement = _ => { if (failPlacement) { failPlacement = false; throw new InvalidOperationException("placement injected"); } } });
        var prior = failed.Registrations();
        var placed = failed.Session.Placements.Edit(Marker(MarkerIdTestWorld.WhistlePaths[1]), MarkerIdTestWorld.Place(1041), null);
        Assert(!placed.Applied && placed.Failure == FailureKind.Restored && failed.Whistles[1].Position[0] == 81 && failed.Registrations() == prior, "Failed edit restores position and registrations");
        failPlacement = true;
        var load = new PatchEngine(failed.Capabilities).Apply(Doc(Item("move-yard", MarkerIdTestWorld.YardPath, MarkerIdTestWorld.Fix(1041))));
        Assert(!load.Outcomes["move-yard"].Applied && load.Outcomes["move-yard"].Failure == FailureKind.Restored && failed.Yard.Position[0] == 40 && failed.Registrations() == prior, "Failed load restores position and registrations");
    }

    static IReadOnlyList<string> Lines(MarkerIdTestWorld w, FakeMarker m) => w.Markers.IdHolders(m).With(w.Markers.Registrations(m)).Dependencies(m);

    static void InspectorListsHoldersAndForeignRegistrations() {
        var w = new MarkerIdTestWorld();
        var pair = Lines(w, w.Yard);
        Assert(pair.Count == 3 && pair[0].Contains("Mg6m") && pair[2].Contains(MarkerIdTestWorld.SpeedPath) && pair[2].Contains("Sjdl"), "Pair dependency lines");
        var group = Lines(w, w.Whistles[2]);
        Assert(group.Count == 4 && group[0].Contains("Mkft") && group[1].Contains("Sc") && group[2].Contains(MarkerIdTestWorld.WhistlePaths[0]) && group[3].Contains(MarkerIdTestWorld.WhistlePaths[1]), "Group dependency lines");
        Assert(Lines(w, w.Unrelated).Count == 0, "Unique ID has no dependency lines");
        w.Markers.Buckets["Nnew"]["Mkft"] = ("b", 1, new object());
        var foreign = Lines(w, w.Whistles[0]);
        Assert(foreign.Count == 5 && foreign.Last().Contains("Mkft") && foreign.Last().Contains("Nnew"), "Foreign registration listed");
    }

    static void LoadFailsChangingModificationsOfHoldersAndKeepsTheRest() {
        var w = new MarkerIdTestWorld(); var messages = new TestDiagnostics(); var before = w.Registrations();
        var json = Doc(String.Join(",",
            Item("enable-yard", MarkerIdTestWorld.YardPath, "\"active\":true"),
            Item("rebind-yard", MarkerIdTestWorld.YardPath, "\"relationships\":{\"trackMarker\":{\"segment\":\"pi3pzp\",\"end\":\"a\",\"distance\":3}}"),
            Item("disable-whistle", MarkerIdTestWorld.WhistlePaths[0], "\"active\":false"),
            Item("follow-whistle", MarkerIdTestWorld.WhistlePaths[1], FollowingPlacementJson(TrackNodeAnchor("N1"))),
            Item("same-activity", MarkerIdTestWorld.WhistlePaths[2], "\"active\":true"),
            Item("move-speed", MarkerIdTestWorld.SpeedPath, MarkerIdTestWorld.Fix(1030)),
            Item("rebind-unrelated", MarkerIdTestWorld.UnrelatedPath, "\"relationships\":{\"trackMarker\":{\"segment\":\"Nnew\",\"end\":\"b\",\"distance\":9}}")));
        var outcomes = new PatchRuntime(new PatchEngine(w.Capabilities), messages, "0.5.0", "game-build").Apply(json, new PatchSource("example/mod", "Example Mod", "1.0")).Outcomes;
        foreach (var key in new[] { "rebind-yard", "disable-whistle", "follow-whistle" }) {
            var holders = key.EndsWith("yard", StringComparison.Ordinal) ? new[] { "Mg6m", MarkerIdTestWorld.SpeedPath, MarkerIdTestWorld.YardPath } : new[] { "Mkft" }.Concat(MarkerIdTestWorld.WhistlePaths).ToArray();
            Assert(!outcomes[key].Applied && outcomes[key].Cause == FailureCause.InvalidDefinition && holders.All(outcomes[key].Error.Contains), key + " fails with holders");
            Assert(holders.All(messages.Rows.Single(r => r.Operation == key).Message.Contains), key + " diagnostic names holders");
        }
        Assert(!outcomes["enable-yard"].Applied && outcomes["enable-yard"].Error.Contains("Mg6m"), "Enable yard fails");
        Assert(outcomes["same-activity"].Applied && outcomes["move-speed"].Applied && w.Speed.Position[0] == 30 && outcomes["rebind-unrelated"].Applied && w.Unrelated.End == "b", "Safe edits apply");
        Assert(w.Registrations() == before.Replace("Mown:True:Nnew:Nnew|a|5", "Mown:True:Nnew:Nnew|b|9"), "Holders keep registrations");
    }

    static void PadHoldersRefuseActivityBindingAndFollowing() {
        var (world, pad, other, caps, editor, session) = MarkerIdTestWorld.PadWorld(padActive: true);
        string Registered() => String.Join(" ", new[] { pad, other }.Select(m => m.Active + ":" + String.Join(",", world.Registrations(m).Select(r => r.Bucket + "|" + r.Location.Distance))));
        var before = Registered();
        var load = new PatchEngine(caps).Apply(Doc(String.Join(",",
            MarkerIdTestWorld.PadItem("disable-pad", MarkerIdTestWorld.PadPath, "\"active\":false"),
            MarkerIdTestWorld.PadItem("rebind-pad", MarkerIdTestWorld.PadPath, "\"relationships\":{\"trackMarker\":{\"segment\":\"Sj7c\",\"end\":\"a\",\"distance\":186}}"),
            MarkerIdTestWorld.PadItem("detach-pad", MarkerIdTestWorld.PadPath, "\"relationships\":{\"trackMarker\":{\"detach\":true}}"))));
        foreach (var key in new[] { "disable-pad", "rebind-pad", "detach-pad" })
            Assert(!load.Outcomes[key].Applied && load.Outcomes[key].Error.Contains("Mpad") && load.Outcomes[key].Error.Contains(MarkerIdTestWorld.PadPath) && load.Outcomes[key].Error.Contains(MarkerIdTestWorld.OtherPadPath), key + " fails");
        var id = MarkerIdTestWorld.PadMarker(MarkerIdTestWorld.PadPath);
        Assert(!session.Placements.Edit(id, null, false).Applied && !session.Settings.Bind(id, MarkerBinding.At(new TrackLocation("Sj7c", "a", 186))).Applied && world.Mutations == 0 && Registered() == before && !editor.CanUndo, "Pad edits refused without mutation");

        var inactive = MarkerIdTestWorld.PadWorld(padActive: false);
        var enable = inactive.Session.Placements.Edit(id, null, true);
        Assert(!enable.Applied && enable.Error.Contains("Mpad") && enable.Error.Contains(MarkerIdTestWorld.OtherPadPath) && !inactive.Pad.Active, "Inactive pad refuses enable");
        var follow = new PatchEngine(inactive.Capabilities).Apply(Doc(MarkerIdTestWorld.PadItem("follow-pad", MarkerIdTestWorld.PadPath, FollowingPlacementJson(TrackNodeAnchor("N1")))));
        var refusal = follow.Outcomes["follow-pad"];
        Assert(!refusal.Applied && refusal.RefusalCode == RefusalCode.PadFollowsTrack && inactive.World.Mutations == 0 && !inactive.Editor.CanUndo, "Pad refuses following placement even when the marker ID is duplicated");
    }

    static void RegistrationOwnerOutsideTheLoadedMarkersIsAHolder() {
        var w = new MarkerIdTestWorld();
        var elsewhere = new FakeMarker { Id = "Mown", Segment = "Sjdl", End = "b", Distance = 30 };
        w.Markers.Unloaded[elsewhere] = "OtherScene/World/Signs/Elsewhere"; w.Markers.Buckets["Sjdl"]["Mown"] = ("b", 30, elsewhere);
        AssertRefused(w, w.Session.Settings.Bind(Marker(MarkerIdTestWorld.UnrelatedPath), MarkerBinding.At(new TrackLocation("Nnew", "b", 7))), w.Registrations(), w.Session.ScenePatchFileText,
            "unloaded owner", "Mown", MarkerIdTestWorld.UnrelatedPath, "OtherScene/World/Signs/Elsewhere");
        Assert(ReferenceEquals(w.Markers.Buckets["Sjdl"]["Mown"].owner, elsewhere) && Lines(w, w.Unrelated).Any(l => l.Contains("OtherScene/World/Signs/Elsewhere") && l.Contains("Sjdl")), "Unloaded owner keeps registration and appears in inspector");
    }

    static void OneObjectWithTwoMarkersIsOneHolder() {
        var handle = new object();
        var one = new MarkerIdHolders("Mtwo", new[] { new MarkerIdHolder(handle, "Scene/Sign", true), new MarkerIdHolder(handle, "Scene/Sign", true) });
        Assert(!one.Duplicate && one.Holders.Count == 1 && one.Dependencies(handle).Count == 0, "One object is one holder");
        var two = new MarkerIdHolders("Mtwo", new[] { new MarkerIdHolder(handle, "Scene/Sign", true), new MarkerIdHolder(handle, "Scene/Sign", false), new MarkerIdHolder(new object(), "Scene/Other", false) });
        Assert(two.Duplicate && two.Holders.Count == 2 && two.Dependencies(handle).Count == 3, "Two objects count as duplicate");
    }

    static void StaleDependentCacheOfAHolderIsRefusedBeforeMutation() {
        var w = new MarkerIdTestWorld(); w.Whistles[0].CachedGroup = "stale";
        var before = w.Registrations(); var file = w.Session.ScenePatchFileText;
        var moved = w.Session.Placements.Edit(Marker(MarkerIdTestWorld.WhistlePaths[0]), MarkerIdTestWorld.Place(1090), null);
        Assert(!moved.Applied && moved.Error.Contains("stale") && moved.Error.Contains("Mkft") && MarkerIdTestWorld.WhistlePaths.All(moved.Error.Contains), "Stale cache placement refused");
        Assert(w.Registrations() == before && w.Markers.Mutations == 0 && w.Session.ScenePatchFileText == file && w.Whistles[0].Position[0] == 80, "Nothing changed");
        var unrelated = new MarkerIdTestWorld(); unrelated.Unrelated.CachedGroup = "stale";
        Assert(unrelated.Session.Placements.Edit(Marker(MarkerIdTestWorld.UnrelatedPath), MarkerIdTestWorld.Place(1061), null).Applied && unrelated.Unrelated.CachedGroup == "extension", "Unique marker corrects cache");
    }

    static void WriteRefusesARestoreThatWouldReRegisterAHolder() {
        FakeMarkerWorld Breaking(bool dropReg) {
            bool drop = dropReg, stale = !dropReg; FakeMarkerWorld created = null;
            return created = new FakeMarkerWorld {
                OnSetPlacement = m => {
                    if (drop) { drop = false; foreach (var b in created.Buckets.Values.Where(b => b.TryGetValue(m.Id, out var e) && ReferenceEquals(e.owner, m)).ToList()) b.Remove(m.Id); throw new InvalidOperationException("registration lost"); }
                    if (stale) { stale = false; m.CachedGroup = "stale"; throw new InvalidOperationException("cache lost"); }
                }
            };
        }
        foreach (var registration in new[] { true, false }) {
            string Others(MarkerIdTestWorld t) => String.Join(" ", t.Whistles.Skip(1).Select(m => String.Join(",", t.Markers.Registrations(m).Where(r => r.HoldsMarker).Select(r => r.Bucket))));
            var w = new MarkerIdTestWorld(markers: Breaking(registration)); var others = Others(w);
            Assert(w.Session.Placements.Edit(Marker(MarkerIdTestWorld.WhistlePaths[0]), MarkerIdTestWorld.Place(1090), null).Failure == FailureKind.IncompleteCleanup && Others(w) == others, "Edit leaves other holders registered");
            var load = new MarkerIdTestWorld(markers: Breaking(registration)); others = Others(load);
            var result = new PatchEngine(load.Capabilities).Apply(Doc(Item("move", MarkerIdTestWorld.WhistlePaths[0], MarkerIdTestWorld.Fix(1090))));
            Assert(result.Outcomes["move"].Failure == FailureKind.IncompleteCleanup && Others(load) == others, "Load leaves other holders registered");
        }
    }
}
