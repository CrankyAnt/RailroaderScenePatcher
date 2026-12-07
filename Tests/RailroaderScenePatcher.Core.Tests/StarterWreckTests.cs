// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

static class StarterWreckTests {
    const string WreckPath = "Setups/Starter Equipment Setup/starter-ewh-wreck", HopperPath = "Setups/Starter Equipment Setup/starter-ewh-int2";
    static readonly TargetIdentity Wreck = new TargetIdentity("level4", WreckPath, "Track.TrackMarker", StarterPlacementScene.Structure),
        Hopper = new TargetIdentity("level4", HopperPath, "Track.TrackMarker", StarterPlacementScene.Structure);
    static string At(string s, string e, double d) => StarterTrackLocationTests.At(s, e, d);
    static string Starter(string id, string path, string members, string setup = "ewh-steam") =>
        "\"" + id + "\":{\"target\":{\"scene\":\"level4\",\"path\":\"" + path + "\",\"component\":\"Track.TrackMarker\",\"structure\":\"starter-placement-v1\"},\"starterPlacement\":{\"setup\":\"" + setup + "\"" + (members.Length == 0 ? "" : "," + members) + "},\"dependsOn\":[]}";
    static string Entry(FakeStarterWorld w, FakeMarker m) => StarterTrackLocationTests.Entry(w, m);
    static (FakeStarterWorld world, FakeMarker hopper, PatchEditingSession session, NativeMapEditor mapEditor, Store store) Session(string patch = null) =>
        StarterTrackLocationTests.Session(patch, apply: true);
    static JObject Only(PatchEditingSession session) => StarterTrackLocationTests.Only(session);

    internal static void Run() {
        OmittedOnOffAndTrackLocation();
        InvalidWrecksAndReaderMismatchesAreRefused();
        RepeatedApplicationAndRollback();
        UnverifiedWreckRestorationBlocksTheRetry();
        ACaptureWithoutReadableSetupsKeepsTheMarkerSnapshot();
        EditingShowsSetsUndoesAndRedoes();
        EditingRefusesBeforeAnythingChanges();
        RemovalReturnsTheUnderlyingWreck();
        ARevertedWreckLeavesTheSessionClean();
        SaveWritesTheCanonicalMemberAndRaisesTheMinimum();
        Console.WriteLine("Starter wreck tests passed");
    }

    static void OmittedOnOffAndTrackLocation() {
        var (world, wreck, shed, hopper, scene) = StarterTrackLocationTests.Setup();
        var result = new PatchEngine(scene).Apply(Doc(Starter("hopper-wreck", HopperPath, "\"wreck\":true") + "," + Starter("no-wreck", WreckPath, "\"wreck\":false")));
        Check(result.Error == null && result.Outcomes.Values.All(o => o.Applied) && world.WreckOf(hopper) && !world.WreckOf(wreck) && !world.WreckOf(shed)
            && Entry(world, hopper) == "S2|a|90" && Entry(world, wreck) == "S1|a|50" && hopper.Position[0] == 20 && hopper.Active
            && scene.Read(hopper).Starter.Wreck == true && scene.Read(hopper).Starter.Setup == "ewh-steam" && scene.Read(shed).Starter.Wreck == false,
            "On/off/omitted wreck values apply and read back without altering locations or objects");

        (world, _, _, hopper, scene) = StarterTrackLocationTests.Setup();
        var both = new PatchEngine(scene).Apply(Doc(Starter("both", HopperPath, "\"track\":" + At("S2", "a", 80) + ",\"wreck\":true"))).Outcomes["both"];
        Check(both.Applied && Entry(world, hopper) == "S2|a|80" && world.WreckOf(hopper), "Track location and wreck set together");
    }
    static void InvalidWrecksAndReaderMismatchesAreRefused() {
        var cases = new (string Id, string Members, string SetupName, Action<FakeStarterWorld> Prep)[] {
            ("text", "\"wreck\":\"yes\"", "ewh-steam", null), ("null", "\"wreck\":null", "ewh-steam", null), ("bare", "", "ewh-steam", null),
            ("none", "\"wreck\":true", "ewh-steam", w => w.Placements.RemoveAt(2)),
            ("several", "\"wreck\":true", "ewh-steam", w => w.Placements.Add(new StarterCarPlacement("ewh-diesel", true, 0, 1, w.Objects[HopperPath][0], new[] { "rr/gb-gondola3" }, false))),
            ("other", "\"wreck\":true", "ewh-diesel", null), ("unreadable", "\"wreck\":true", "ewh-steam", w => w.FailSetups = true),
        };
        foreach (var c in cases) {
            var (world, wreck, _, hopper, scene) = StarterTrackLocationTests.Setup();
            c.Prep?.Invoke(world); world.Mutations = 0;
            var outcome = new PatchEngine(scene).Apply(Doc(Starter(c.Id, HopperPath, c.Members, c.SetupName))).Outcomes[c.Id];
            Check(!outcome.Applied && outcome.Cause == FailureCause.InvalidDefinition && outcome.Failure == FailureKind.Refused
                && world.Mutations == 0 && world.WreckWrites == 0 && Entry(world, hopper) == "S2|a|90"
                && (!world.Placements.Any(p => ReferenceEquals(p.Marker, wreck)) || world.Placements.First(p => ReferenceEquals(p.Marker, wreck)).Wreck),
                $"{c.Id} refused without mutation");
        }
    }
    static void RepeatedApplicationAndRollback() {
        var (world, _, _, hopper, scene) = StarterTrackLocationTests.Setup(); var engine = new PatchEngine(scene);
        var file = Doc(Starter("hopper-wreck", HopperPath, "\"wreck\":true"));
        Check(engine.Apply(file).Outcomes["hopper-wreck"].Applied && world.WreckWrites == 1, "First apply writes once");
        var mutations = world.Mutations;
        Check(engine.Apply(file).Outcomes["hopper-wreck"].Applied && world.WreckOf(hopper) && world.Mutations == mutations, "Converged wreck skips write");
        world.SetWreck(world.Placements[2], false);
        Check(engine.Apply(file).Outcomes["hopper-wreck"].Applied && world.WreckOf(hopper), "Drifted wreck reapplies");

        (world, _, _, hopper, scene) = StarterTrackLocationTests.Setup(); world.ThrowAfterWreck = true; engine = new PatchEngine(scene);
        var outcome = engine.Apply(file).Outcomes["hopper-wreck"]; var retry = engine.Apply(file).Outcomes["hopper-wreck"];
        Check(!outcome.Applied && outcome.Failure == FailureKind.Restored && !retry.Applied && retry.Failure == FailureKind.AlreadyFailed && !world.WreckOf(hopper),
            "Failure after wreck write restores wreck and skips retry");

        (world, _, _, hopper, scene) = StarterTrackLocationTests.Setup(); world.ThrowAfterLocation = true;
        var both = new PatchEngine(scene).Apply(Doc(Starter("both", HopperPath, "\"track\":" + At("S2", "a", 80) + ",\"wreck\":true"))).Outcomes["both"];
        Check(!both.Applied && both.Failure == FailureKind.Restored && !world.WreckOf(hopper) && Entry(world, hopper) == "S2|a|90", "Failure after track write restores both");

        var (w2, h2, session, mapEditor, _) = Session(); w2.ThrowAfterWreck = true;
        var failed = session.Starters.SetWreck(Hopper, true);
        Check(!failed.Applied && failed.Failure == FailureKind.Restored && !w2.WreckOf(h2) && session.ScenePatchFileText.Contains("\"modifications\": {}") && !mapEditor.CanUndo,
            "Failed edit restores wreck and records nothing");
    }
    static void UnverifiedWreckRestorationBlocksTheRetry() {
        var (world, _, _, hopper, scene) = StarterTrackLocationTests.Setup();
        world.AfterWreckWrite = () => { world.AfterWreckWrite = null; world.FailWreckWrites = true; throw new InvalidOperationException("injected"); };
        var engine = new PatchEngine(scene);
        var outcome = engine.Apply(Doc(Starter("hopper-wreck", HopperPath, "\"wreck\":true"))).Outcomes["hopper-wreck"];
        world.FailWreckWrites = false; var writes = world.WreckWrites;
        var retry = engine.Apply(Doc(Starter("other", HopperPath, "\"wreck\":false"))).Outcomes["other"];
        Check(!outcome.Applied && outcome.Failure == FailureKind.IncompleteCleanup && world.WreckOf(hopper) && !retry.Applied && retry.Failure == FailureKind.Blocked && world.WreckWrites == writes,
            "Unverified restoration blocks retry");

        var (w2, h2, session, mapEditor, _) = Session();
        w2.AfterWreckWrite = () => { w2.AfterWreckWrite = null; w2.FailWreckWrites = true; throw new InvalidOperationException("injected"); };
        var failed = session.Starters.SetWreck(Hopper, true); var blocked = session.Starters.SetWreck(Hopper, false);
        Check(!failed.Applied && failed.Failure == FailureKind.IncompleteCleanup && w2.WreckOf(h2) && !mapEditor.CanUndo
            && !blocked.Applied && blocked.Failure == FailureKind.Blocked && !session.Commits.Recheck(Hopper).Applied && w2.WreckOf(h2),
            "Edit blocks retry and Recheck while write fails");
        w2.FailWreckWrites = false;
        Check(session.Commits.Recheck(Hopper).Applied && !w2.WreckOf(h2) && session.Starters.SetWreck(Hopper, true).Applied && w2.WreckOf(h2), "Recheck verifies restored state and permits edits");
    }
    static void ACaptureWithoutReadableSetupsKeepsTheMarkerSnapshot() {
        var (world, _, _, hopper, scene) = StarterTrackLocationTests.Setup();
        world.FailMarker = true; var snap = scene.Capture(hopper); world.FailMarker = false;
        hopper.Distance = 30; Check(scene.Restore(hopper, snap) && hopper.Distance == 90 && world.WreckWrites == 0, "Capture restores track when marker unreadable");
        world.FailSetups = true; snap = scene.Capture(hopper); world.FailSetups = false;
        hopper.Distance = 30; Check(scene.Restore(hopper, snap) && hopper.Distance == 90 && world.WreckWrites == 0, "Capture restores track when setups unreadable");
    }
    static void EditingShowsSetsUndoesAndRedoes() {
        var (world, hopper, session, mapEditor, store) = Session();
        Check(session.Starters.Wreck(Hopper) == false && session.Starters.Wreck(Wreck) == true && !session.HasStarterWreck(Hopper), "Native wreck settings shown");
        var set = session.Starters.SetWreck(Hopper, true); var item = Only(session);
        Check(set.Applied && !set.Reverted && world.WreckOf(hopper) && session.Starters.Wreck(Hopper) == true
            && ((JProperty)item.Parent).Name == "starter-ewh-int2" && (string)item["starterPlacement"]["setup"] == "ewh-steam"
            && item["starterPlacement"]["wreck"]?.Type == JTokenType.Boolean && (bool)item["starterPlacement"]["wreck"]
            && item["starterPlacement"]["track"] == null && item["placement"] == null && item["active"] == null && item["relationships"] == null
            && session.HasStarterWreck(Hopper) && session.Readout.Lines(Hopper).Count == 1
            && mapEditor.IsDirty && session.Saving.Outstanding(mapEditor.NativeDirty).Contains(PatchEditingSession.PatchData) && Entry(world, hopper) == "S2|a|90",
            "Wreck edit writes canonical entry without moving marker");
        Check(session.Starters.Place(Hopper, new TrackLocation("S2", "a", 80)).Applied && (bool)Only(session)["starterPlacement"]["wreck"] && session.Readout.Lines(Hopper).Count == 2, "Placing marker preserves wreck");
        mapEditor.Undo(); Check(Entry(world, hopper) == "S2|a|90" && world.WreckOf(hopper), "Undo placement keeps wreck");
        mapEditor.Undo(); Check(!world.WreckOf(hopper) && session.ScenePatchFileText.Contains("\"modifications\": {}") && !mapEditor.IsDirty && session.Starters.Wreck(Hopper) == false, "Undo restores native wreck and clean state");
        mapEditor.Redo(); Check(world.WreckOf(hopper) && mapEditor.IsDirty && session.Saving.Outstanding(mapEditor.NativeDirty).Contains(PatchEditingSession.PatchData), "Redo reapplies wreck");
        Check(mapEditor.Save() == null && !mapEditor.IsDirty && store.Patch.Contains("\"wreck\": true"), "Save persists wreck");
        mapEditor.Undo(); Check(!world.WreckOf(hopper) && mapEditor.IsDirty && session.Saving.Outstanding(mapEditor.NativeDirty).Contains(PatchEditingSession.PatchData), "Undo after Save is dirty");
        mapEditor.Redo(); Check(world.WreckOf(hopper) && !mapEditor.IsDirty, "Redo back to saved state is clean");
        var off = session.Starters.SetWreck(Wreck, false); var steps = mapEditor.UndoGroups.Count;
        Check(off.Applied && !world.WreckOf(world.Objects[WreckPath][0]) && session.Starters.Wreck(Wreck) == false && session.Readout.Lines(Wreck).Count == 1
            && session.Starters.SetWreck(Wreck, false).Unchanged && mapEditor.UndoGroups.Count == steps, "Clearing native wreck stores false and repeating is unchanged");
    }
    static void EditingRefusesBeforeAnythingChanges() {
        var (world, hopper, session, mapEditor, _) = Session(); var before = session.ScenePatchFileText;
        world.Placements.RemoveAt(2);
        var noReader = session.Starters.SetWreck(Hopper, true);
        Check(!noReader.Applied && noReader.Failure == FailureKind.Refused && session.ScenePatchFileText == before && world.WreckWrites == 0 && !mapEditor.CanUndo
            && session.Starters.Wreck(Hopper) == null && CommandBand.WreckRefusal(null, world.Setups().Readers(hopper))?.Code == RefusalCode.NoReader, "No-reader marker refused");

        (world, hopper, session, mapEditor, _) = Session();
        world.Placements.Add(new StarterCarPlacement("ewh-diesel", true, 0, 1, hopper, new[] { "rr/gb-gondola3" }, false));
        var multi = session.Starters.SetWreck(Hopper, true); var lines = world.Setups().Readers(hopper);
        world.FailSetups = true; var unreadable = session.Starters.SetWreck(Hopper, true);
        Check(!multi.Applied && multi.Failure == FailureKind.Refused && world.WreckWrites == 0 && !mapEditor.CanUndo && CommandBand.WreckRefusal(null, lines)?.Code == RefusalCode.SeveralReaders
            && !unreadable.Applied && unreadable.Failure == FailureKind.Refused && CommandBand.WreckRefusal("placements unavailable", lines)?.Code == RefusalCode.Setups, "Multi-reader and unreadable refusals match codes");
    }
    static void RemovalReturnsTheUnderlyingWreck() {
        var (world, hopper, session, mapEditor, _) = Session();
        session.Starters.SetWreck(Hopper, true); var back = session.Starters.SetWreck(Hopper, false);
        Check(back.Applied && back.Reverted && !world.WreckOf(hopper) && session.ScenePatchFileText.Contains("\"modifications\": {}") && !session.HasStarterWreck(Hopper), "Native value removes wreck");
        mapEditor.Undo(); Check(world.WreckOf(hopper), "Undo restores wreck");
        Check(session.Starters.Place(Hopper, new TrackLocation("S2", "a", 80)).Applied && session.Starters.SetWreck(Hopper, false).Reverted
            && !world.WreckOf(hopper) && Entry(world, hopper) == "S2|a|80" && Only(session)["starterPlacement"]["wreck"] == null && Only(session)["starterPlacement"]["track"] != null, "Reverting wreck keeps track");
        mapEditor.Undo(); Check(session.Starters.ClearTrack(Hopper).Applied && world.WreckOf(hopper) && Entry(world, hopper) == "S2|a|90" && (bool)Only(session)["starterPlacement"]["wreck"], "Clearing track keeps wreck");
        Check(session.Settings.Remove(Hopper).Applied && !world.WreckOf(hopper) && Entry(world, hopper) == "S2|a|90", "Remove returns native wreck");
        mapEditor.Undo(); Check(world.WreckOf(hopper), "Undo restores removed wreck");

        (world, hopper, session, mapEditor, _) = Session(Doc(Starter("starter-ewh-int2", HopperPath, "\"wreck\":true")));
        Check(world.WreckOf(hopper) && session.Starters.Wreck(Hopper) == true && session.Settings.Remove(Hopper).Applied && !world.WreckOf(hopper), "Removing loaded wreck returns native setting");
        (world, hopper, session, mapEditor, _) = Session(Doc(Starter("starter-ewh-int2", HopperPath, "\"wreck\":false")));
        Check(session.HasStarterWreck(Hopper) && session.Starters.Wreck(Hopper) == false, "Explicit false matching native setting preserved");
    }
    sealed class Editor {
        public FakeStarterWorld World; public FakeMarker Hopper; public PatchEditingSession Session; public ActionMapEditor History; public Store Store; NativeDirtyTracker tracker;
        public Editor(string patch = null, string info = null) {
            var (world, _, _, hopper, scene) = StarterTrackLocationTests.Setup(); World = world; Hopper = hopper;
            var engine = new PatchEngine(scene); if (patch != null) engine.Apply(patch, "author/pack");
            Store = new Store { Patch = patch }; if (info != null) Store.Info = info; History = new ActionMapEditor();
            Session = new PatchEditingSession(engine, History, Store, scenePatchFileKey: "author/pack"); History.Session = Session;
            tracker = new NativeDirtyTracker(History, History.ChangeCount, false, History.CleanCount);
        }
        public bool NativeDirty => tracker.Observe(History.ChangeCount, false);
        public IReadOnlyList<string> Outstanding => Session.Saving.Outstanding(NativeDirty);
        public bool Clean => !NativeDirty && Outstanding.Count == 0 && CommandBand.Save(Session.Saving.IsDirty(NativeDirty)).Good;
        public string Save() { var message = History.Save(); if (message == null) tracker.Saved(History.ChangeCount); return message; }
    }
    static void ARevertedWreckLeavesTheSessionClean() {
        var e = new Editor();
        Check(e.Clean && e.Session.Starters.SetWreck(Hopper, true).Applied && !e.Clean && e.Outstanding.Contains(PatchEditingSession.PatchData), "Tick leaves patch outstanding");
        var back = e.Session.Starters.SetWreck(Hopper, false);
        Check(back.Applied && back.Reverted && e.Session.ScenePatchFileText.Contains("\"modifications\": {}") && e.Clean, "Tick and untick leave session clean");
        e.History.Undo(); Check(e.World.WreckOf(e.Hopper) && !e.Clean, "Undo of untick is dirty");
        e.History.Undo(); Check(!e.World.WreckOf(e.Hopper) && e.Clean, "Undo of tick is clean");
        e.History.Redo(); e.History.Redo(); Check(!e.World.WreckOf(e.Hopper) && e.Clean, "Redo of both steps is clean");

        e.Session.Starters.SetWreck(Hopper, true); e.History.NativeEdit(5); e.Session.Starters.SetWreck(Hopper, false);
        Check(e.Outstanding.SequenceEqual(new[] { PatchEditingSession.NativeData }) && e.Save() == null && e.Clean, "Interleaved native edit remains outstanding until Save");
        Check(e.Session.Starters.SetWreck(Hopper, true).Applied && e.Save() == null && e.Clean && e.Session.Settings.Remove(Hopper).Applied && !e.World.WreckOf(e.Hopper) && !e.Clean, "Saved wreck removal is dirty");
        e.History.Undo(); Check(e.World.WreckOf(e.Hopper) && e.Clean && e.Session.Starters.SetWreck(Hopper, false).Applied && e.Session.Starters.SetWreck(Hopper, true).Applied && e.Clean, "Undo/re-toggle returns clean");

        var reopened = new Editor(e.Store.Patch, e.Store.Info);
        Check(reopened.World.WreckOf(reopened.Hopper) && reopened.Clean && reopened.Session.Settings.Remove(Hopper).Applied && !reopened.World.WreckOf(reopened.Hopper) && !reopened.Clean, "Reopened session tracks removal dirty state");
        reopened.History.Undo(); Check(reopened.World.WreckOf(reopened.Hopper) && reopened.Clean, "Reopened undo returns clean");
    }
    static void SaveWritesTheCanonicalMemberAndRaisesTheMinimum() {
        void AssertMin(string existingInfo, bool hasTrack, string expectedDep, string forbidden = null) {
            var (_, _, session, mapEditor, store) = Session();
            store.Info = existingInfo; session.Starters.SetWreck(Hopper, true);
            if (hasTrack) session.Starters.Place(Hopper, new TrackLocation("S2", "a", 80));
            Check(session.MinimumPatcherVersion == StarterPlacementScene.RequiredVersion && mapEditor.Save() == null
                && store.Info.Contains(expectedDep) && (forbidden == null || !store.Info.Contains(forbidden)), "Dependency constraint matches");
            var saved = JObject.Parse(store.Patch); var item = (JObject)saved["modifications"].Single().First;
            Check((int)saved["formatVersion"] == 1 && String.Join(",", item.Properties().Select(p => p.Name)) == "target,starterPlacement,dependsOn"
                && String.Join(",", ((JObject)item["starterPlacement"]).Properties().Select(p => p.Name)) == (hasTrack ? "setup,track,wreck" : "setup,wreck"), "Canonical member order written");
        }
        AssertMin("{\"identifier\":\"author/pack\",\"version\":\"1.0.0\",\"dependencies\":{\"required\":[\"rr/game >=0.6.2\"]}}", true, "crankyant/scene-patcher >=" + StarterPlacementScene.RequiredVersion);
        AssertMin("{\"identifier\":\"author/pack\",\"version\":\"1.0.0\",\"dependencies\":{\"required\":[\"rr/game >=0.6.2\"]}}", false, "crankyant/scene-patcher >=" + StarterPlacementScene.RequiredVersion);
        AssertMin("{\"identifier\":\"author/pack\",\"version\":\"1.0.0\",\"dependencies\":{\"required\":[\"rr/game >=0.6.2\",\"crankyant/scene-patcher >=0.9.0\"]}}", false, "crankyant/scene-patcher >=0.9.0", ">=" + StarterPlacementScene.RequiredVersion + "\"");

        var reordered = "{\"modifications\":{\"starter-int2\":{\"dependsOn\":[],\"starterPlacement\":{\"wreck\":true,\"track\":{\"distance\":80,\"end\":\"a\",\"segment\":\"S2\"},\"setup\":\"ewh-steam\"},\"target\":{\"structure\":\"starter-placement-v1\",\"component\":\"Track.TrackMarker\",\"path\":\"" + HopperPath + "\",\"scene\":\"level4\"}}},\"sourceMap\":{\"mapId\":\"map\"},\"formatVersion\":1}";
        var (_, _, s2, m2, st2) = Session(reordered);
        Check(!s2.Saving.Outstanding(m2.NativeDirty).Contains(PatchEditingSession.PatchData) && s2.Starters.Place(Hopper, new TrackLocation("S2", "a", 85)).Applied && m2.Save() == null, "Reordered file loads clean and saves");
        var written = (JObject)JObject.Parse(st2.Patch)["modifications"]["starter-int2"];
        Check(String.Join(",", ((JObject)written["starterPlacement"]).Properties().Select(p => p.Name)) == "setup,track,wreck", "Saved reordered file uses canonical order");

        var (_, _, s3, m3, st3) = Session();
        s3.Starters.SetWreck(Hopper, true); s3.Starters.SetWreck(Wreck, false); Check(m3.Save() == null, "Save succeeds");
        var (world, wreck, _, hopper, scene) = StarterTrackLocationTests.Setup();
        var reloaded = new PatchEngine(scene).Apply(st3.Patch);
        Check(reloaded.Outcomes.Values.All(o => o.Applied) && world.WreckOf(hopper) && !world.WreckOf(wreck), "Reloaded world applies saved wreck settings");
    }
}
