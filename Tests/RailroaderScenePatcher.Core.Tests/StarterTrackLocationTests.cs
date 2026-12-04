// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

class FakeStarterWorld : FakeMarkerWorld, IStarterPlacementWorld {
    public readonly Dictionary<string, double> Starts = new Dictionary<string, double>();
    public readonly HashSet<string> Unavailable = new HashSet<string>();
    public readonly HashSet<double> Against = new HashSet<double>();
    public readonly List<StarterCarPlacement> Placements = new List<StarterCarPlacement>();
    public readonly Dictionary<string, double> CarLengths = new Dictionary<string, double> { ["rr/ls-262-g16"] = 18, ["rr/ls-460-t17"] = 14, ["rr/gb-gondola3"] = 12, ["rr/gb-gondola02"] = 12 };
    public bool FailSetups, ThrowAfterWreck, FailWreckWrites, FailMarker;
    public double? NoPositionAt;
    public int WreckWrites;
    public Action AfterWreckWrite;
    public void Line(string segment, double start, double length) { Segments[segment] = new List<double> { length }; Starts[segment] = start; }
    public override IReadOnlyList<object> Resolve(TargetIdentity identity) =>
        identity.Component == "Track.TrackMarker" && identity.Structure == StarterPlacementScene.Structure && Objects.TryGetValue(identity.Path, out var found) ? found : Array.Empty<object>();
    public StarterSetups Setups() => FailSetups ? StarterSetups.Unreadable("placements unavailable") : new StarterSetups(Placements.ToList());
    public TrackLocation PlacementLocation(object marker) => Location(marker);
    public object Marker(object target) => FailMarker ? throw new InvalidOperationException("marker unreadable") : target;
    public void SetWreck(StarterCarPlacement placement, bool wreck) {
        if (FailWreckWrites) throw new InvalidOperationException("injected: the wreck cannot be written");
        var index = Placements.FindIndex(p => ReferenceEquals(p, placement) || (p.Setup == placement.Setup && p.Index == placement.Index && ReferenceEquals(p.Marker, placement.Marker)));
        if (index < 0) throw new InvalidOperationException("No such car placement");
        var p0 = Placements[index];
        Placements[index] = new StarterCarPlacement(p0.Setup, p0.SetupActive, p0.Index, p0.Count, p0.Marker, p0.Cars, wreck);
        WreckWrites++; Mutations++; AfterWreckWrite?.Invoke();
        if (ThrowAfterWreck) { ThrowAfterWreck = false; throw new InvalidOperationException("injected after the wreck write"); }
    }
    public bool WreckOf(object marker) => Placements.Single(p => ReferenceEquals(p.Marker, marker)).Wreck;
    public double CutLength(IReadOnlyList<string> cars) =>
        cars.Count == 0 ? 0 : cars.Select(c => CarLengths.TryGetValue(c, out var l) ? l : throw new InvalidOperationException("No car for identifier: " + c)).Sum() + (cars.Count - 1);
    double X(TrackLocation at) => Starts[at.Segment] + (at.End == "a" ? at.Distance : Segments[at.Segment][0] - at.Distance);
    string SegmentAt(double x, double direction) =>
        Starts.Where(s => direction >= 0 ? x >= s.Value - 1e-9 && x < s.Value + Segments[s.Key][0] - 1e-9 : x > s.Value + 1e-9 && x <= s.Value + Segments[s.Key][0] + 1e-9).Select(s => s.Key).FirstOrDefault();
    public TrackLocation Move(TrackLocation from, double distance) {
        var direction = (from.End == "a" ? 1 : -1) * Math.Sign(distance);
        var x = X(from); var target = x + (from.End == "a" ? distance : -distance);
        var step = direction > 0 ? 0.25 : -0.25; var segment = from.Segment;
        for (var at = x; direction > 0 ? at < target : at > target; at = direction > 0 ? Math.Min(at + Math.Abs(step), target) : Math.Max(at + step, target)) {
            var next = direction > 0 ? Math.Min(at + Math.Abs(step), target) : Math.Max(at + step, target);
            var found = SegmentAt(next, direction);
            if (found == null) throw new StarterTrackException("Not enough track.");
            if (found != segment) {
                var node = direction > 0 ? Starts[found] : Starts[found] + Segments[found][0];
                if (Against.Any(n => Math.Abs(n - node) < 1e-6)) throw new StarterTrackException("Switch lined against.");
                segment = found;
            }
        }
        var start = Starts[segment]; var length = Segments[segment][0];
        return from.End == "a" ? new TrackLocation(segment, "a", Math.Round(target - start, 6)) : new TrackLocation(segment, "b", Math.Round(start + length - target, 6));
    }
    public string Unplaceable(TrackLocation at) => !Segments.ContainsKey(at.Segment) ? "No track there." : Unavailable.Contains(at.Segment) ? "Track not available." : null;
    public double[] Position(TrackLocation at) {
        if (NoPositionAt != null && Math.Abs(X(at) - NoPositionAt.Value) < 1e-6) throw new StarterTrackException("The track could not be walked: position injected");
        return new[] { X(at), 0.0, 0.0 };
    }
}
static class StarterTrackLocationTests {
    const string WreckPath = "Setups/Starter Equipment Setup/starter-ewh-wreck", ShedPath = "Setups/Starter Equipment Setup/starter-ewh-shed1", HopperPath = "Setups/Starter Equipment Setup/starter-ewh-int2";
    static readonly TargetIdentity Wreck = new TargetIdentity("level4", WreckPath, "Track.TrackMarker", StarterPlacementScene.Structure),
        Shed = new TargetIdentity("level4", ShedPath, "Track.TrackMarker", StarterPlacementScene.Structure),
        Hopper = new TargetIdentity("level4", HopperPath, "Track.TrackMarker", StarterPlacementScene.Structure);
    internal static string At(string segment, string end, double distance) => "{\"segment\":\"" + segment + "\",\"end\":\"" + end + "\",\"distance\":" + distance.ToString(CultureInfo.InvariantCulture) + "}";
    static string Starter(string id, string path, string track, string setup = "ewh-steam", string extra = "") =>
        "\"" + id + "\":{\"target\":{\"scene\":\"level4\",\"path\":\"" + path + "\",\"component\":\"Track.TrackMarker\",\"structure\":\"starter-placement-v1\"},\"starterPlacement\":{\"setup\":\"" + setup + "\",\"track\":" + track + "}" + extra + ",\"dependsOn\":[]}";
    internal static string Entry(FakeMarkerWorld world, FakeMarker marker) {
        var entries = world.Registrations(marker);
        if (entries.Count != 1) return entries.Count + " entries";
        var e = entries[0];
        return e.Bucket + "|" + e.Location.End + "|" + e.Location.Distance.ToString(CultureInfo.InvariantCulture) + (e.HoldsMarker ? "" : "|foreign");
    }
    internal static (FakeStarterWorld world, FakeMarker wreck, FakeMarker shed, FakeMarker hopper, StarterPlacementScene scene) Setup() {
        var world = new FakeStarterWorld(); world.Segments.Clear();
        world.Line("S1", 0, 100); world.Line("S2", 100, 100); world.Line("Sclosed", 200, 60); world.Line("Sshort", 500, 10);
        world.Unavailable.Add("Sclosed");
        world.Segments["Sdup"] = new List<double> { 40, 40 }; world.Starts["Sdup"] = 900;
        var wreck = new FakeMarker { Id = "Mwreck", Segment = "S1", End = "a", Distance = 50, Position = new double[] { 12450, 560, 4700 } };
        var shed = new FakeMarker { Id = "Mshed", Segment = "S2", End = "a", Distance = 50, Active = false };
        var hopper = new FakeMarker { Id = "Mhop", Segment = "S2", End = "a", Distance = 90 };
        world.Objects[WreckPath] = new List<object> { wreck }; world.Objects[ShedPath] = new List<object> { shed }; world.Objects[HopperPath] = new List<object> { hopper };
        foreach (var m in new[] { wreck, shed, hopper }) world.Load(m);
        world.Placements.Add(new StarterCarPlacement("ewh-steam", true, 0, 3, wreck, new[] { "rr/ls-262-g16" }, true));
        world.Placements.Add(new StarterCarPlacement("ewh-steam", true, 1, 3, shed, new[] { "rr/ls-460-t17" }, false));
        world.Placements.Add(new StarterCarPlacement("ewh-steam", true, 2, 3, hopper, new[] { "rr/gb-gondola3", "rr/gb-gondola02" }, false));
        world.Mutations = 0;
        return (world, wreck, shed, hopper, new StarterPlacementScene(world, Capability.Unchecked));
    }
    internal static (FakeStarterWorld world, FakeMarker hopper, PatchEditingSession session, NativeMapEditor mapEditor, Store store) Session(string patch = null, bool apply = false) {
        var (world, _, _, hopper, scene) = Setup();
        var store = new Store { Patch = patch }; var mapEditor = new NativeMapEditor();
        var engine = new PatchEngine(scene);
        if (apply && patch != null) engine.Apply(patch, "author/pack");
        var session = new PatchEditingSession(engine, mapEditor, store); mapEditor.Session = session;
        return (world, hopper, session, mapEditor, store);
    }
    internal static JObject Only(PatchEditingSession session) => (JObject)JObject.Parse(session.ScenePatchFileText)["modifications"].Single().First;

    internal static void Run() {
        TrackWalkAndCutRule();
        OmittedAndSetTrackLocations();
        InvalidPlacementsAndReaderMismatchesAreRefused();
        CutsAreJudgedWithTheScenePatchFilesOtherStarterPlacements();
        DuplicateIdsAndNativeFailures();
        ConvergenceRollbackAndCleanupBlock();
        EditingHistoryRemovalAndSave();
        Console.WriteLine("Starter track location tests passed");
    }

    static void TrackWalkAndCutRule() {
        var (world, _, _, _, _) = Setup();
        var back = world.Move(new TrackLocation("S2", "a", 10), -30);
        var fromB = world.Move(new TrackLocation("S1", "b", 10), -5);
        Check(back.Segment == "S1" && Math.Abs(world.Position(back)[0] - 80) < 1e-6 && fromB.Segment == "S1" && Math.Abs(world.Position(fromB)[0] - 95) < 1e-6, "Track walk crosses nodes and handles end b");
        var stopped = false; try { world.Move(new TrackLocation("S1", "a", 5), -10); } catch (StarterTrackException) { stopped = true; }
        Check(stopped, "Moving past track start stops");
        world.Against.Add(100); stopped = false; try { world.Move(new TrackLocation("S2", "a", 5), -10); } catch (StarterTrackException) { stopped = true; }
        Check(stopped, "Switch lined against stops");
        // Whole-step cuts match TrainController.CanPlaceAt: last step checked twice instead of back end.
        Check(StarterCutRule.Checked(world, new TrackLocation("S1", "a", 50), 4).Select(l => world.Position(l)[0]).SequenceEqual(new[] { 50.0, 48.5, 47, 46 })
            && StarterCutRule.Checked(world, new TrackLocation("S1", "a", 50), 3).Select(l => world.Position(l)[0]).SequenceEqual(new[] { 50.0, 48.5, 48.5 })
            && StarterCutRule.Body(world, new TrackLocation("S1", "a", 50), 2).Select(p => p[0]).SequenceEqual(new[] { 50.0, 49.5, 49, 48.5, 48 }),
            "Cut walk and body geometry match game rule");
    }
    static void OmittedAndSetTrackLocations() {
        var (world, wreck, shed, hopper, scene) = Setup();
        var engine = new PatchEngine(scene);
        var result = engine.Apply(Doc(Starter("move-hopper", HopperPath, At("S2", "a", 80))));
        var shedResult = engine.Apply(Doc(Starter("move-shed", ShedPath, At("S2", "b", 60)))).Outcomes["move-shed"];
        var read = scene.Read(hopper);
        Check(result.Error == null && result.Outcomes["move-hopper"].Applied && Entry(world, hopper) == "S2|a|80" && hopper.Position[0] == 20 && hopper.Active
            && Entry(world, wreck) == "S1|a|50" && shedResult.Applied && shed.Segment == "S2" && shed.End == "b" && shed.Distance == 60
            && world.Registrations(shed).Count == 0 && !shed.Active && read.Starter.Setup == "ewh-steam" && read.Starter.Track.Location.Display == "S2 / a / 80",
            "Starter placements apply, preserve omitted markers and object state, keep disabled unregistered, and read back");
    }
    static void InvalidPlacementsAndReaderMismatchesAreRefused() {
        var cases = new (string Id, string Json, Action<FakeStarterWorld, FakeMarker> Prep)[] {
            ("detach", Starter("detach", HopperPath, "{\"detach\":true}"), null), ("gone", Starter("gone", HopperPath, At("Sgone", "a", 5)), null),
            ("dup", Starter("dup", HopperPath, At("Sdup", "a", 5)), null), ("far", Starter("far", HopperPath, At("S1", "a", 150)), null),
            ("short", Starter("short", HopperPath, At("S1", "a", 10)), null), ("closed", Starter("closed", HopperPath, At("Sclosed", "a", 40)), null),
            ("blocked", Starter("blocked", HopperPath, At("S1", "a", 45)), null), ("blocks", Starter("blocks", WreckPath, At("S2", "a", 60)), null),
            ("placed", Starter("placed", HopperPath, At("S2", "a", 80), extra: ",\"active\":false"), null),
            ("rel", "\"rel\":{\"target\":{\"scene\":\"level4\",\"path\":\"" + HopperPath + "\",\"component\":\"Track.TrackMarker\",\"structure\":\"starter-placement-v1\"},\"relationships\":{\"trackMarker\":" + At("S2", "a", 80) + "},\"dependsOn\":[]}", null),
            ("bad", "\"bad\":{\"target\":{\"scene\":\"level4\",\"path\":\"" + HopperPath + "\",\"component\":\"Track.TrackMarker\",\"structure\":\"starter-placement-v1\"},\"starterPlacement\":{\"track\":" + At("S2", "a", 80) + "},\"dependsOn\":[]}", null),
            ("none", Starter("none", HopperPath, At("S2", "a", 80)), (w, _) => w.Placements.RemoveAt(2)),
            ("several", Starter("several", HopperPath, At("S2", "a", 80)), (w, h) => w.Placements.Add(new StarterCarPlacement("ewh-diesel", true, 0, 1, h, new[] { "rr/gb-gondola3" }, false))),
            ("other", Starter("other", HopperPath, At("S2", "a", 80), "ewh-diesel"), null), ("unreadable", Starter("unreadable", HopperPath, At("S2", "a", 80)), (w, _) => w.FailSetups = true),
            ("against", Starter("against", HopperPath, At("S2", "a", 10)), (w, _) => w.Against.Add(100)), ("unknown", Starter("unknown", HopperPath, At("S1", "a", 80)), (w, _) => w.CarLengths.Remove("rr/gb-gondola02")),
        };
        foreach (var c in cases) {
            var (world, wreck, _, hopper, scene) = Setup();
            c.Prep?.Invoke(world, hopper); world.Mutations = 0;
            var outcome = new PatchEngine(scene).Apply(Doc(c.Json)).Outcomes[c.Id];
            Check(!outcome.Applied && outcome.Cause == FailureCause.InvalidDefinition && outcome.Failure == FailureKind.Refused
                && world.Mutations == 0 && Entry(world, hopper) == "S2|a|90" && Entry(world, wreck) == "S1|a|50", $"{c.Id} refused without mutation");
        }
        var (w1, _, _, h1, sc1) = Setup();
        Check(new PatchEngine(sc1).Apply(Doc(Starter("fits", HopperPath, At("S1", "a", 28)))).Outcomes["fits"].Applied && Entry(w1, h1) == "S1|a|28", "Cut clearing earlier cut fits");
        (w1, _, _, h1, sc1) = Setup(); ((FakeMarker)w1.Objects[WreckPath][0]).Distance = 5;
        Check(new PatchEngine(sc1).Apply(Doc(Starter("independent", HopperPath, At("S2", "a", 80)))).Outcomes["independent"].Applied, "Unrelated failing cut does not refuse valid cut");
    }
    static void CutsAreJudgedWithTheScenePatchFilesOtherStarterPlacements() {
        foreach (var keys in new[] { new[] { "a-hopper", "b-shed" }, new[] { "b-hopper", "a-shed" } }) {
            var (world, _, shed, hopper, scene) = Setup();
            var result = new PatchEngine(scene).Apply(Doc(Starter(keys[0], HopperPath, At("S2", "a", 50)) + "," + Starter(keys[1], ShedPath, At("S2", "a", 90))));
            Check(result.Outcomes[keys[0]].Applied && result.Outcomes[keys[1]].Applied && Entry(world, hopper) == "S2|a|50" && shed.Distance == 90, "Swapped cuts apply in either key order");
        }
        var (_, _, session, mapEditor, store) = Session();
        Check(session.PlaceStarter(Shed, new TrackLocation("S1", "a", 80)).Applied && session.PlaceStarter(Hopper, new TrackLocation("S2", "a", 50)).Applied
            && session.Recheck(Shed).Applied && session.Recheck(Hopper).Applied && mapEditor.Save() == null, "Sequential swapped moves save and pass Recheck");
        var (world2, _, shed2, hopper2, scene2) = Setup();
        Check(new PatchEngine(scene2).Apply(store.Patch).Outcomes.Values.All(o => o.Applied) && Entry(world2, hopper2) == "S2|a|50" && shed2.Segment == "S1" && shed2.Distance == 80, "Saved swapped cuts reload cleanly");

        var (_, _, _, _, scene3) = Setup(); var engine3 = new PatchEngine(scene3);
        Check(engine3.Apply(Doc(Starter("away", ShedPath, At("S1", "a", 80)))).Outcomes["away"].Applied
            && !engine3.Apply(Doc(Starter("in", HopperPath, At("S1", "a", 78)))).Outcomes["in"].Applied, "Later patch judges against applied location");
    }
    static void DuplicateIdsAndNativeFailures() {
        var (world, wreck, shed, hopper, scene) = Setup();
        shed.Id = wreck.Id;
        var editor = new NativeMapEditor(); var session = new PatchEditingSession(new PatchEngine(scene), editor, new Store()); editor.Session = session;
        var repair = session.SetMarkerId(Shed, "Mstarter-repair", null);
        Check(repair.Applied && shed.Id == "Mstarter-repair" && !shed.Active && shed.Distance == 50 && !world.WreckOf(shed)
            && ReferenceEquals(world.Setups().Reader(shed, out _).Marker, shed) && Entry(world, wreck) == "S1|a|50", "Repair preserves inactive starter and other registration");
        editor.Undo(); Check(shed.Id == wreck.Id && !shed.Active && Entry(world, wreck) == "S1|a|50", "Undo preserves other starter registration");

        (world, _, _, hopper, scene) = Setup(); world.NoPositionAt = 25;
        var outcome = new PatchEngine(scene).Apply(Doc(Starter("fails", HopperPath, At("S1", "a", 28)))).Outcomes["fails"];
        var body = StarterCutRule.Body(world, new TrackLocation("S1", "a", 28), 10, out var error);
        Check(!outcome.Applied && outcome.Cause == FailureCause.InvalidDefinition && Entry(world, hopper) == "S2|a|90" && error != null && body.Count > 0, "Native walk failure refuses");

        (world, _, _, hopper, scene) = Setup();
        world.Objects["World/Twin"] = new List<object> { new FakeMarker { Id = "Mhop", Segment = "S1", End = "a", Distance = 5, Active = false } };
        world.Mutations = 0;
        var dup = new PatchEngine(scene).Apply(Doc(Starter("dup-id", HopperPath, At("S2", "a", 80)))).Outcomes["dup-id"];
        Check(!dup.Applied && dup.Failure == FailureKind.Refused && world.Mutations == 0 && Entry(world, hopper) == "S2|a|90", "Duplicate marker ID refused before mutation");

        var mw = new FakeMarkerWorld(); var sign = new FakeMarker { Id = "Mi4f", Segment = "S9sc", End = "a", Distance = 2 };
        mw.Objects["Sign"] = new List<object> { sign }; mw.Load(sign);
        var generic = new PatchEngine(new TrackMarkerScene(mw, Capability.Unchecked)).Apply(Doc("\"s\":{\"target\":{\"scene\":\"level4\",\"path\":\"Sign\",\"component\":\"Track.TrackMarker\",\"structure\":\"track-marker-v1\"},\"starterPlacement\":{\"setup\":\"ewh-steam\",\"track\":" + At("Nnew", "a", 3) + "},\"dependsOn\":[]}")).Outcomes["s"];
        Check(!generic.Applied && generic.Failure == FailureKind.Refused && sign.Segment == "S9sc", "Generic marker refuses starter placement");
    }
    static void ConvergenceRollbackAndCleanupBlock() {
        var (world, _, _, hopper, scene) = Setup(); var engine = new PatchEngine(scene);
        var file = Doc(Starter("move-hopper", HopperPath, At("S2", "a", 80)));
        engine.Apply(file); var mutations = world.Mutations;
        Check(engine.Apply(file).Outcomes["move-hopper"].Applied && Entry(world, hopper) == "S2|a|80" && world.Mutations == mutations, "Converged marker skips redundant write");
        hopper.Distance = 30; foreach (var b in world.Buckets.Values) b.Remove("Mhop"); world.Load(hopper);
        Check(engine.Apply(file).Outcomes["move-hopper"].Applied && Entry(world, hopper) == "S2|a|80", "Drifted marker reapplies");

        foreach (var inject in new Action<FakeMarkerWorld>[] { w => w.ThrowAfterLocation = true, w => w.SkipRegister = true }) {
            (world, _, _, hopper, scene) = Setup(); inject(world); engine = new PatchEngine(scene);
            var outcome = engine.Apply(file).Outcomes["move-hopper"]; var retry = engine.Apply(file).Outcomes["move-hopper"];
            Check(!outcome.Applied && outcome.Failure == FailureKind.Restored && hopper.Segment == "S2" && hopper.Distance == 90 && Entry(world, hopper) == "S2|a|90"
                && !retry.Applied && retry.Failure == FailureKind.AlreadyFailed, "Failed write restores location and skips retry");
        }

        (world, _, _, _, scene) = Setup(); world.StickyRegistration = true; engine = new PatchEngine(scene);
        var sticky = engine.Apply(Doc(Starter("move-hopper", HopperPath, At("S1", "a", 80)))).Outcomes["move-hopper"];
        world.StickyRegistration = false; mutations = world.Mutations;
        var blockedApply = engine.Apply(Doc(Starter("other", HopperPath, At("S2", "a", 95)))).Outcomes["other"];
        Check(!sticky.Applied && sticky.Failure == FailureKind.IncompleteCleanup && !blockedApply.Applied && blockedApply.Failure == FailureKind.Blocked && world.Mutations == mutations,
            "Unverified cleanup blocks subsequent apply");

        var (w2, h2, session, _, _) = Session(); w2.StickyRegistration = true;
        var failed = session.PlaceStarter(Hopper, new TrackLocation("S1", "a", 80));
        w2.StickyRegistration = false;
        var blockedEdit = session.PlaceStarter(Hopper, new TrackLocation("S2", "a", 95));
        Check(!failed.Applied && failed.Failure == FailureKind.IncompleteCleanup && !blockedEdit.Applied && blockedEdit.Failure == FailureKind.Blocked && !session.Recheck(Hopper).Applied,
            "Edit blocks retry and Recheck while stray registration remains");
        w2.Buckets["S1"].Remove("Mhop");
        Check(session.Recheck(Hopper).Applied && Entry(w2, h2) == "S2|a|90" && session.PlaceStarter(Hopper, new TrackLocation("S2", "a", 95)).Applied && Entry(w2, h2) == "S2|a|95",
            "Recheck lifts block once stray registration is gone");
    }
    static void EditingHistoryRemovalAndSave() {
        var (world, hopper, session, mapEditor, store) = Session();
        Check(!mapEditor.IsDirty, "Fresh session is clean");
        var placed = session.PlaceStarter(Hopper, new TrackLocation("S2", "a", 80));
        var item = Only(session);
        Check(placed.Applied && Entry(world, hopper) == "S2|a|80" && hopper.Position[0] == 20
            && ((JProperty)item.Parent).Name == "starter-ewh-int2" && (string)item["starterPlacement"]["setup"] == "ewh-steam"
            && (string)item["starterPlacement"]["track"]["segment"] == "S2" && (double)item["starterPlacement"]["track"]["distance"] == 80
            && item["placement"] == null && item["active"] == null && item["relationships"] == null && (string)item["target"]["structure"] == StarterPlacementScene.Structure
            && session.HasStarterTrack(Hopper) && session.Changes(Hopper).Count == 1
            && mapEditor.IsDirty && session.Outstanding(mapEditor.NativeDirty).Contains(PatchEditingSession.PatchData), "Place writes canonical entry");
        Check(session.PlaceStarter(Hopper, new TrackLocation("S2", "a", 85)).Applied && Entry(world, hopper) == "S2|a|85", "Second placement replaces location");
        mapEditor.Undo(); Check(Entry(world, hopper) == "S2|a|80" && (double)Only(session)["starterPlacement"]["track"]["distance"] == 80, "Undo restores previous edit");
        mapEditor.Undo(); Check(Entry(world, hopper) == "S2|a|90" && session.ScenePatchFileText.Contains("\"modifications\": {}") && !mapEditor.IsDirty, "Undo returns map location and clean state");
        mapEditor.Redo(); Check(Entry(world, hopper) == "S2|a|80" && mapEditor.IsDirty, "Redo reapplies first edit");
        mapEditor.Redo(); Check(Entry(world, hopper) == "S2|a|85" && mapEditor.Save() == null && !mapEditor.IsDirty && store.Patch.Contains("starterPlacement"), "Redo and Save persist");
        mapEditor.Undo(); Check(mapEditor.IsDirty && session.Outstanding(mapEditor.NativeDirty).Contains(PatchEditingSession.PatchData) && Entry(world, hopper) == "S2|a|80", "Undo after Save is dirty");
        mapEditor.Redo(); Check(!mapEditor.IsDirty, "Redo back to saved state is clean");
        Check(session.PlaceStarter(Hopper, new TrackLocation("S2", "a", 90)).Reverted && session.ScenePatchFileText.Contains("\"modifications\": {}") && Entry(world, hopper) == "S2|a|90", "Underlying location reverts");

        (world, hopper, session, mapEditor, store) = Session();
        var before = session.ScenePatchFileText;
        foreach (var bad in new[] { new TrackLocation("Sgone", "a", 1), new TrackLocation("S1", "a", 999), new TrackLocation("S1", "a", 10), new TrackLocation("S1", "a", 45) }) {
            var refused = session.PlaceStarter(Hopper, bad);
            Check(!refused.Applied && refused.Error != null && session.ScenePatchFileText == before && Entry(world, hopper) == "S2|a|90" && !mapEditor.CanUndo, $"Invalid location refused: {bad.Display}");
        }
        Check(session.PlaceStarter(Hopper, new TrackLocation("S2", "a", 90)).Unchanged && !mapEditor.CanUndo
            && !session.ClearStarterTrack(Hopper).Applied && !session.Edit(Hopper, new Placement(new[] { 1.0, 2, 3 }, new[] { 0.0, 0, 0, 1 }), null).Applied && hopper.Position[0] == 20, "No-op edits record nothing");

        session.PlaceStarter(Hopper, new TrackLocation("S2", "a", 80));
        Check(session.ClearStarterTrack(Hopper).Applied && Entry(world, hopper) == "S2|a|90" && session.ScenePatchFileText.Contains("\"modifications\": {}"), "Clear returns underlying location");
        mapEditor.Undo(); Check(Entry(world, hopper) == "S2|a|80", "Undo restores cleared location");
        Check(session.Remove(Hopper).Applied && Entry(world, hopper) == "S2|a|90" && hopper.Position[0] == 20 && hopper.Active, "Remove restores underlying location");
        mapEditor.Undo(); Check(Entry(world, hopper) == "S2|a|80", "Undo restores removed location");
        (world, hopper, session, mapEditor, _) = Session(Doc(Starter("starter-hopper", HopperPath, At("S2", "a", 95))));
        Check(session.Remove(Hopper).Applied && Entry(world, hopper) == "S2|a|90", "Removing loaded modification restores map location");

        void AssertMin(string info, string expectedDep, string forbidden = null) {
            var (_, _, s, m, st) = Session(); st.Info = info; s.PlaceStarter(Hopper, new TrackLocation("S2", "a", 80));
            Check(s.MinimumPatcherVersion == StarterPlacementScene.RequiredVersion && m.Save() == null && st.Info.Contains(expectedDep) && (forbidden == null || !st.Info.Contains(forbidden)), "Dependency constraint matches");
            var saved = JObject.Parse(st.Patch); var savedItem = (JObject)saved["modifications"].Single().First;
            Check((int)saved["formatVersion"] == 1 && String.Join(",", savedItem.Properties().Select(p => p.Name)) == "target,starterPlacement,dependsOn"
                && String.Join(",", ((JObject)savedItem["starterPlacement"]).Properties().Select(p => p.Name)) == "setup,track"
                && String.Join(",", ((JObject)savedItem["starterPlacement"]["track"]).Properties().Select(p => p.Name)) == "segment,end,distance", "Canonical member order written");
        }
        AssertMin("{\"identifier\":\"author/pack\",\"version\":\"1.0.0\",\"dependencies\":{\"required\":[\"rr/game >=0.6.2\"]}}", "crankyant/scene-patcher >=" + StarterPlacementScene.RequiredVersion);
        AssertMin("{\"identifier\":\"author/pack\",\"version\":\"1.0.0\",\"dependencies\":{\"required\":[\"rr/game >=0.6.2\",\"crankyant/scene-patcher >=0.9.0\"]}}", "crankyant/scene-patcher >=0.9.0", ">=" + StarterPlacementScene.RequiredVersion + "\"");

        var reordered = "{\"modifications\":{\"starter-int2\":{\"dependsOn\":[],\"starterPlacement\":{\"track\":{\"distance\":80,\"end\":\"a\",\"segment\":\"S2\"},\"setup\":\"ewh-steam\"},\"target\":{\"structure\":\"starter-placement-v1\",\"component\":\"Track.TrackMarker\",\"path\":\"" + HopperPath + "\",\"scene\":\"level4\"}}},\"sourceMap\":{\"mapId\":\"map\"},\"formatVersion\":1}";
        var (w3, h3, s2, m2, st2) = Session(reordered);
        Check(Entry(w3, h3) == "S2|a|90" && !s2.Outstanding(m2.NativeDirty).Contains(PatchEditingSession.PatchData) && s2.PlaceStarter(Hopper, new TrackLocation("S2", "a", 85)).Applied && m2.Save() == null, "Reordered file loads clean and saves");
        var written = (JObject)JObject.Parse(st2.Patch)["modifications"]["starter-int2"];
        Check(String.Join(",", written.Properties().Select(p => p.Name)) == "target,starterPlacement,dependsOn" && String.Join(",", ((JObject)written["starterPlacement"]).Properties().Select(p => p.Name)) == "setup,track", "Saved reordered file uses canonical order");
    }
}
