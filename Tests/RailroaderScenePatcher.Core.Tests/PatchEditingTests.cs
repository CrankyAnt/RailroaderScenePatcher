// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

class Store : IStorage {
    public string Patch, Info = "{\"identifier\":\"author/pack\",\"version\":\"1.0.0\",\"dependencies\":{\"required\":[\"rr/game >=0.6.2\"]}}";
    public bool FailPatch, FailInfo;
    public int PatchWrites, InfoWrites;
    public string ReadScenePatchFile() => Patch;
    public void WriteScenePatchFile(string text) { if (FailPatch) throw new IOException("patch write injected"); Patch = text; PatchWrites++; }
    public void DeleteScenePatchFile() => WriteScenePatchFile(null);
    public string ReadModInfo() => Info;
    public void WriteModInfo(string text) { if (FailInfo) throw new IOException("metadata write injected"); Info = text; InfoWrites++; }
}

class FaultyFiles : DiskFiles {
    public string FailWrite, FailReplace;
    public int? ReplaceFailures;
    public bool RefuseReplace;
    public readonly List<string> Log = new List<string>();
    static bool Hit(string prefix, string path) => prefix != null && Path.GetFileName(path).StartsWith(prefix, StringComparison.Ordinal);
    public override void Write(string path, byte[] bytes) {
        if (!Hit(FailWrite, path)) { base.Write(path, bytes); return; }
        File.WriteAllBytes(path, bytes.Take(bytes.Length / 2).ToArray());
        throw new IOException("write interrupted midway");
    }
    public override void Replace(string source, string destination) { Fail(destination); base.Replace(source, destination); }
    public override void Move(string source, string destination) { Fail(destination); base.Move(source, destination); }
    void Fail(string destination) {
        Log.Add("place " + Path.GetFileName(destination));
        if (!Hit(FailReplace, destination)) return;
        if (RefuseReplace) throw new UnauthorizedAccessException("access to the path is denied");
        if (ReplaceFailures == null || ReplaceFailures-- > 0) throw new IOException("replace failed");
    }
}

class NativeMapEditor : INativeHistory {
    sealed class Group { public string Name; public List<Action> Actions = new List<Action>(); }
    readonly List<Group> undo = new List<Group>(), redo = new List<Group>();
    Group current; bool undoing, redoing;
    public int ChangeCount, CleanCount, MaxLevels = 50, NativeValue, NativeWrites, TerrainWrites, Alerts;
    public bool FailNative, ThrowInNativeAction;
    public PatchEditingSession Session;
    public Action HistoryStarted { get; set; }
    public Action HistoryFinished { get; set; }
    public IReadOnlyList<object> UndoGroups => undo;
    public IReadOnlyList<object> RedoGroups => redo;
    public IReadOnlyList<Action> GroupActions(object group) => ((Group)group).Actions.ToArray();
    public bool CanUndo => undo.Count > 0;
    public bool CanRedo => redo.Count > 0;
    public void Register(Action inverse, string name) {
        var own = current == null;
        if (own) current = new Group { Name = name };
        current.Actions.Add(inverse);
        if (own) End();
    }
    void End() {
        if (current.Actions.Count > 0) {
            if (undoing) redo.Add(current);
            else if (redoing) undo.Add(current);
            else { undo.Add(current); redo.Clear(); ChangeCount++; if (undo.Count > MaxLevels) undo.RemoveAt(0); }
            Session?.History.Changed();
        }
        current = null;
    }
    void Execute(List<Group> source, ref bool flag, int delta) {
        if (source.Count == 0) return;
        Session.History.BeginExecution(); HistoryStarted?.Invoke();
        Exception error = null; flag = true;
        try {
            var group = source[source.Count - 1]; source.RemoveAt(source.Count - 1);
            current = new Group { Name = group.Name };
            for (var i = group.Actions.Count - 1; i >= 0; i--) group.Actions[i]();
            ChangeCount += delta; End();
        } catch (Exception e) { error = e; }
        finally { flag = false; }
        Session.History.EndExecution(error); HistoryFinished?.Invoke();
    }
    public void Undo() => Execute(undo, ref undoing, -1);
    public void Redo() => Execute(redo, ref redoing, 1);
    public void NativeEdit(int value) {
        var old = NativeValue; NativeValue = value;
        Register(() => { if (ThrowInNativeAction) throw new Exception("native action injected"); NativeEdit(old); }, "Native edit");
    }
    public bool NativeDirty => ChangeCount != CleanCount;
    public bool IsDirty => Session.Saving.IsDirty(NativeDirty);
    public string Save() {
        try {
            Session.Saving.Begin();
            if (FailNative) throw new IOException("native write injected");
            NativeWrites++; CleanCount = ChangeCount; Session.Saving.CompleteNativeSave(); return null;
        } catch (Exception e) { return Session.Saving.Fail(e); }
    }
    public string ClickSave() {
        var refusal = Session.Saving.RefusalBeforeWrite();
        if (refusal != null) return refusal;
        TerrainWrites++;
        var failure = Save();
        if (failure != null) Alerts++;
        return failure;
    }
}

static class PatchEditingTests {
    static readonly TargetIdentity P = new TargetIdentity("s", "p", "c"), Q = new TargetIdentity("s", "q", "c");
    static Placement PlacementAt(double x, double y = 2, double z = 3) => new Placement(new[] { x, y, z }, new[] { 0.0, 0.0, 0.0, 1.0 });
    static string Mod(string id, string path, string body) => "\"" + id + "\":{\"target\":{\"scene\":\"s\",\"path\":\"" + path + "\",\"component\":\"c\"}," + body + ",\"dependsOn\":[]}";
    static string Fixed(double x) => "\"placement\":{\"mode\":\"fixed\",\"position\":[" + x.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",2,3],\"rotation\":[0,0,0,1]}";
    static EditSessionWorld NewWorld(string patch = null, string info = null, IStorage files = null, string[] maps = null, string[] mapPatches = null, string scenePatchFileKey = "") =>
        new EditSessionWorld(patch, info, files, maps, mapPatches, scenePatchFileKey);
    static string[] Required(EditSessionWorld w) => JObject.Parse(w.Store.Info)["dependencies"]["required"].Select(x => (string)x).ToArray();
    static readonly string[] NoLayers = { "author/own-map" }, OneLayer = { "author/own-map", "rr/bushnell-whittier" }, TwoLayers = { "author/own-map", "other/upper-layer", "rr/bushnell-whittier" };

    internal static void Run() {
        NumericEditReachesWorldAndScenePatchFile(); ActivityFollowsTheSameRoute(); UndoAndRedoAreOneCoherentChange();
        MixedHistoryKeepsSavedIdentity(); RemovalRecomputesUnderlyingState(); SessionDetailsFollowUnsavedRemovalAndUndo();
        SaveWritesEveryParticipant(); PartialWritesStayIdentifiedAndRetryable(); InterruptedFileWritesKeepThePreviousFile(); AnUnrecordedOwnSaveIsLoggedAndAnnouncedAgain(); AnUnrecordedOwnSaveStaysTheEditorsOwn();
        ReplacementIsRetriedOnlyWhileTheFileIsHeld(); DependencyMinimumRisesOnlyWhenRequired(); PruningAndHistoryErrorsStayTruthful();
        FailedEditsRestoreAndGuardRetry(); UnexpectedWriteFailuresRestoreFromTheCapturedState(); UnknownContentAndProtectedScenePatchFilesSurvive(); ExitIdentifiesOutstandingWork();
        InspectedEditsBindToTheirObservation(); EqualValuesAreNotStored(); NewScenePatchFilesNameTheBottomMapLayer();
        CopyIdNamesTheScenePatchFilesSceneTargetMap(); ExistingSceneTargetMapsAreKept(); AScenePatchFileNamingAMapPatchIsRefusedInTheEditor();
        AxesAtStoredPrecisionKeepTheirLiteral(); RefusedSaveWritesNothing(); DependencyRefusalsComeBeforeTheClickWrites();
        SaveWritesTheScenePatchFileOnlyWhenItsContentChanged(); PatchOnlyEditsAnnounceTheirOutstandingWork(); SeveralModificationsBlockEveryEditOfAnyObject();
        HelperMarkerFollowsPlacementPreviewAndIsNeverWritten();
    }

    static void SessionDetailsFollowUnsavedRemovalAndUndo() {
        const string mod = "author/pack"; var json = Doc(Mod("move-p", "p", Fixed(112)));
        var w = NewWorld(json, scenePatchFileKey: mod); var none = Array.Empty<string>();
        w.Scene.Observations = () => new[] { new SceneObservation(w.Box, P, "Board", true, w.Box.Position, w.Box.Rotation, none, none, none, null) };
        var inventory = new SceneInventory(w.Scene); inventory.Refresh();
        var definitions = new SuppliedDefinitions(); var disk = new LoadedMod(new PatchSource(mod, mod, "1.0"), json, null, true);
        definitions.Read(new[] { disk });
        string Details() => definitions.SessionDetails(inventory, w.Session);
        Assert(Details() == "author/pack/move-p: matches 1 object", "Session details lists supplied definition");
        Assert(w.Session.Settings.Remove(P).Applied && w.Store.Patch == json && Details() == "", "Removal updates session details before Save");
        definitions.Compare(new[] { disk }); Assert(!definitions.Stale, "Disk file stays Current");
        w.MapEditor.Undo(); Assert(Details() == "author/pack/move-p: matches 1 object", "Undo restores definition");
        w.MapEditor.Redo(); Assert(Details() == "", "Redo removes definition again");
    }
    static void SeveralModificationsBlockEveryEditOfAnyObject() {
        var w = NewWorld(Doc(Mod("move-p", "p", Fixed(112)) + "," + Mod("move-p-again", "p", Fixed(120)) + "," + Mod("move-q", "q", Fixed(5))));
        var text = w.Store.Patch;
        Assert(w.Session.SeveralModificationsBlock(P) == PatchEditingSession.SeveralModifications && w.Session.SeveralModificationsBlock(Q) == null, "Multi-entry object blocked");
        foreach (var outcome in new[] { w.Session.Settings.Remove(P), w.Session.Placements.Edit(P, PlacementAt(130), null) })
            Assert(!outcome.Applied && outcome.Error.Contains(PatchEditingSession.SeveralModifications), "Controls refuse with shared reason");
        Assert(w.Store.Patch == text, "Refusals leave file unchanged");
    }
    static void PatchOnlyEditsAnnounceTheirOutstandingWork() {
        var w = NewWorld(Doc(Mod("move-p", "p", Fixed(112)))); var seen = new List<bool>();
        w.Session.OutstandingMayHaveChanged = () => seen.Add(w.MapEditor.IsDirty);
        Assert(w.Session.Placements.Edit(P, PlacementAt(130), null).Applied && seen.SequenceEqual(new[] { true }), "Patch edit announces dirty");
        w.MapEditor.Undo(); Assert(seen.Count == 1 && !w.MapEditor.IsDirty, "Undo raises no notification during replay");
        w.MapEditor.NativeEdit(5); Assert(seen.Count == 2 && seen[1], "Native edit announces dirty");
    }
    static void RefusedSaveWritesNothing() {
        var w = NewWorld(Doc(Mod("move-p", "p", Fixed(112))));
        w.MapEditor.NativeEdit(1); w.Session.Placements.Edit(P, PlacementAt(120), null);
        var external = Doc(Mod("move-p", "p", Fixed(150)));
        foreach (var bad in new[] { external, "{ not json" }) {
            w.Store.Patch = bad;
            Assert(w.MapEditor.ClickSave() != null && w.MapEditor.TerrainWrites == 0 && w.MapEditor.NativeWrites == 0
                && w.MapEditor.Alerts == 0 && w.Store.Patch == bad && w.Store.InfoWrites == 0 && w.MapEditor.IsDirty, "Refused Save writes nothing");
        }
        w.Store.Patch = external; w.Session.VersionRecovery.CheckFileVersion();
        Assert(w.Session.VersionRecovery.KeepEditorVersion().Applied && w.MapEditor.ClickSave() == null && w.MapEditor.TerrainWrites == 1 && w.MapEditor.NativeWrites == 1
            && !w.MapEditor.IsDirty && (double)w.Saved["modifications"]["move-p"]["placement"]["position"][0] == 120, "After choice, Save writes all");
        Assert(NewWorld(Doc(Mod("move-p", "p", Fixed(112)))).Session.Saving.RefusalBeforeWrite() == null, "Clean world has no refusal");
        var none = NewWorld(); none.MapEditor.NativeEdit(1); Assert(none.MapEditor.ClickSave() == null && none.MapEditor.NativeWrites == 1, "Native-only editor saves natively");
    }
    static void DependencyRefusalsComeBeforeTheClickWrites() {
        string Info(string deps) => "{\"identifier\":\"author/pack\",\"version\":\"1.0.0\",\"dependencies\":" + deps + "}";
        foreach (var (info, expect) in new[] {
            (Info("{\"required\":[\"rr/game >=0.6.2\",\"crankyant/scene-patcher <0.1.0\"]}"), "excludes the required minimum"),
            ("{ not json", "unreadable"),
            (Info("{\"required\":[\"crankyant/scene-patcher >=0.1.0\",\"crankyant/scene-patcher >=0.2.0\"]}"), "more than once"),
            (Info("[]"), "not an object"),
        }) {
            var w = NewWorld(Doc(Mod("move-p", "p", Fixed(112))), info: info);
            w.MapEditor.NativeEdit(1); w.Session.Placements.Edit(P, PlacementAt(120), null);
            var refusal = w.MapEditor.ClickSave();
            Assert(refusal != null && refusal.Contains(expect) && w.MapEditor.TerrainWrites == 0 && w.MapEditor.NativeWrites == 0
                && w.MapEditor.Alerts == 0 && w.Store.InfoWrites == 0 && w.Store.PatchWrites == 0 && w.Store.Info == info && w.MapEditor.IsDirty, "Dependency refusal precedes writes");
        }
        var missing = NewWorld(Doc(Mod("move-p", "p", Fixed(112))), info: Info("{\"required\":[\"rr/game >=0.6.2\"]}"));
        Assert(missing.Session.Saving.RefusalBeforeWrite() == null && missing.MapEditor.ClickSave() == null && missing.Store.InfoWrites == 1, "Missing dependency added on Save");
        var none = NewWorld(info: "{ not json"); none.MapEditor.NativeEdit(1); Assert(none.MapEditor.ClickSave() == null && none.MapEditor.NativeWrites == 1, "Without modifications Info.json is unread");
    }
    static void SaveWritesTheScenePatchFileOnlyWhenItsContentChanged() {
        var text = Doc(Mod("move-p", "p", Fixed(112)) + "," + Mod("move-q", "q", Fixed(160)));
        var w = NewWorld(text);
        Assert(!w.MapEditor.IsDirty && w.MapEditor.ClickSave() == null && w.Store.PatchWrites == 0 && w.Store.InfoWrites == 0 && w.Store.Patch == text, "Unchanged patch skipped");
        w.MapEditor.NativeEdit(1); Assert(w.MapEditor.ClickSave() == null && w.MapEditor.NativeWrites == 2 && w.Store.PatchWrites == 0, "Native-only Save skips patch");
        w.Session.Placements.Edit(P, PlacementAt(130), null); w.MapEditor.Undo(); Assert(!w.MapEditor.IsDirty && w.MapEditor.ClickSave() == null && w.Store.PatchWrites == 0, "Edit + Undo skips patch");
        var spaced = JObject.Parse(text).ToString(Newtonsoft.Json.Formatting.Indented);
        var reordered = NewWorld(spaced); Assert(reordered.MapEditor.ClickSave() == null && reordered.Store.PatchWrites == 0 && reordered.Store.Patch == spaced, "Spacing difference skips patch");
        w.Session.Placements.Edit(P, PlacementAt(140), null);
        Assert(w.MapEditor.IsDirty && w.MapEditor.ClickSave() == null && w.Store.PatchWrites == 1 && (double)w.Saved["modifications"]["move-p"]["placement"]["position"][0] == 140
            && w.MapEditor.ClickSave() == null && w.Store.PatchWrites == 1, "Changed content writes once");
    }
    static void NewScenePatchFilesNameTheBottomMapLayer() {
        foreach (var (maps, expected) in new[] { (NoLayers, "author/own-map"), (OneLayer, "rr/bushnell-whittier"), (TwoLayers, "rr/bushnell-whittier") }) {
            var w = NewWorld(maps: maps);
            Assert(w.Session.Blocked == null && (string)w.ScenePatchFile["sourceMap"]["mapId"] == expected
                && w.Session.Placements.Edit(P, PlacementAt(112), null).Applied && w.MapEditor.Save() == null && (string)w.Saved["sourceMap"]["mapId"] == expected, "New file writes " + expected);
            var reopened = NewWorld(w.Store.Patch, w.Store.Info, maps: maps);
            Assert(reopened.Session.Blocked == null && reopened.Box.X == 12 && !reopened.MapEditor.IsDirty, "Saved file reopens cleanly");
        }
        Assert((string)NewWorld(maps: new[] { "other/upper-layer", "rr/bushnell-whittier" }).ScenePatchFile["sourceMap"]["mapId"] == "rr/bushnell-whittier", "Editing layer names bottom layer");
    }
    static void CopyIdNamesTheScenePatchFilesSceneTargetMap() {
        var entry = new SceneObservation(new Box(), P, "Board", true, new[] { 112.0, 2, 3 }, new[] { 0.0, 0, 0, 1 }, new string[0], new string[0], new string[0], "Fixed placement");
        foreach (var (maps, expected) in new[] { (NoLayers, "author/own-map"), (TwoLayers, "rr/bushnell-whittier") }) {
            var copied = JObject.Parse(NewWorld(maps: maps).Session.CopyId(entry));
            Assert((string)copied["sourceMap"]["mapId"] == expected && (string)copied["target"]["path"] == "p" && (double)copied["placement"]["position"][0] == 112, "Copy ID names " + expected);
        }
        var existing = NewWorld(Doc(Mod("move-p", "p", Fixed(112))).Replace("\"mapId\":\"map\"", "\"mapId\":\"author/own-map\""), maps: TwoLayers);
        Assert(existing.Session.Blocked == null && (string)JObject.Parse(existing.Session.CopyId(entry))["sourceMap"]["mapId"] == "author/own-map"
            && (string)JObject.Parse(PatchEditingSession.CopyId(TwoLayers, entry))["sourceMap"]["mapId"] == "rr/bushnell-whittier"
            && NewWorld(maps: TwoLayers).Session.CopyIdRefusal == null && existing.Session.CopyIdRefusal == null, "Copy ID resolves mapId");
        foreach (var text in new[] { "{broken", "{\"formatVersion\":1,\"sourceMap\":{},\"modifications\":{}}", "{\"formatVersion\":1,\"sourceMap\":{\"mapId\":3},\"modifications\":{}}" }) {
            var blocked = NewWorld(text, maps: TwoLayers);
            Assert(blocked.Session.Blocked != null && blocked.Session.CopyIdRefusal == blocked.Session.Blocked, "Blocked file refuses Copy ID");
            try { blocked.Session.CopyId(entry); throw new Exception("CopyId did not throw"); }
            catch (InvalidOperationException e) { Assert(e.Message == blocked.Session.Blocked, "Copy ID throws session refusal"); }
        }
    }
    static void AxesAtStoredPrecisionKeepTheirLiteral() {
        var w = NewWorld(Doc(Mod("move-p", "p", "\"placement\":{\"mode\":\"fixed\",\"position\":[25702.977,2,3],\"rotation\":[0,0.7071068,0,0.7071068]}")));
        var readBack = new Placement(new[] { (double)(float)25702.977, 2.0, 13.0 }, new[] { 0.0, (double)(float)0.7071068, 0.0, (double)(float)0.7071068 });
        Assert(readBack.Position[0] != 25702.977 && readBack.Rotation[1] != 0.7071068 && w.Session.Placements.Edit(P, readBack, null).Applied && w.MapEditor.Save() == null, "Z-only edit saves");
        Assert(w.Store.Patch.Contains("25702.977") && !w.Store.Patch.Contains("25702.9765625") && w.Store.Patch.Split(new[] { "0.7071068" }, StringSplitOptions.None).Length == 3
            && !w.Store.Patch.Contains("0.70710676") && (double)w.Saved["modifications"]["move-p"]["placement"]["position"][2] == 13, "Unchanged float-precision axes keep literals");
        var finer = NewWorld(w.Store.Patch, w.Store.Info);
        Assert(finer.Session.Placements.Edit(P, new Placement(new[] { 25702.98, 2.0, 13.0 }, readBack.Rotation), null).Applied && finer.MapEditor.Save() == null
            && finer.Store.Patch.Contains("25702.98") && !finer.Store.Patch.Contains("25702.977"), "Changed float-precision value writes");
        var same = NewWorld(w.Store.Patch, w.Store.Info); var outcome = same.Session.Placements.Edit(P, readBack, null);
        Assert(outcome.Applied && outcome.Unchanged && !same.MapEditor.CanUndo && !same.MapEditor.IsDirty, "Sub-precision difference is unchanged");
    }
    // A map patch is refused as such, naming the map patch, not as a map that matches no layer.
    static bool MapPatchRefusal(string message) => message != null && message.Contains("author/station-patch") && !message.StartsWith(SceneTargetMapCheck.Mismatch, StringComparison.Ordinal);
    static void AScenePatchFileNamingAMapPatchIsRefusedInTheEditor() {
        var maps = new[] { "author/station-patch", "rr/bushnell-whittier" };
        EditSessionWorld InPatch(string patch) => NewWorld(patch, maps: maps, mapPatches: new[] { "author/station-patch" });
        var naming = Doc(Mod("move-p", "p", Fixed(112))).Replace("\"mapId\":\"map\"", "\"mapId\":\"author/station-patch\"");
        var refused = InPatch(naming);
        Assert(refused.Session.Blocked != null && refused.Session.Blocked.Contains("author/station-patch is a map patch") && refused.Session.Blocked.Contains("rr/bushnell-whittier")
            && refused.Session.SeveralModificationsBlock(P) == null && refused.Box.X == -93 && !refused.Session.Placements.Edit(P, PlacementAt(130), null).Applied && refused.Store.PatchWrites == 0, "Map patch file refused");
        var engine = new PatchEngine(refused.Scene).Apply(naming, "author/pack");
        var diagnosis = refused.Session.VersionRecovery.ScenePatchFileDiagnostics.Single(d => d.Path == "sourceMap.mapId");
        Assert(engine.Error != null && MapPatchRefusal(engine.Error) && engine.MapEditorOnly
            && diagnosis.Expected == null && MapPatchRefusal(diagnosis.Message) && diagnosis.Message.Contains("rr/bushnell-whittier"), "Engine and diagnosis flag map patch");
        var accepted = InPatch(Doc(Mod("move-p", "p", Fixed(112))).Replace("\"mapId\":\"map\"", "\"mapId\":\"rr/bushnell-whittier\""));
        Assert(accepted.Session.Blocked == null && accepted.Box.X == 12 && accepted.Session.Placements.Edit(P, PlacementAt(130), null).Applied && accepted.MapEditor.Save() == null
            && (string)accepted.Saved["sourceMap"]["mapId"] == "rr/bushnell-whittier", "Bottom layer accepted");
        var other = InPatch(Doc(Mod("move-p", "p", Fixed(112))).Replace("\"mapId\":\"map\"", "\"mapId\":\"other/map\""));
        var otherHint = other.Session.VersionRecovery.ScenePatchFileDiagnostics.Single(d => d.Path == "sourceMap.mapId").Expected;
        Assert(other.Session.Blocked.StartsWith(SceneTargetMapCheck.Mismatch, StringComparison.Ordinal) && otherHint.Contains("rr/bushnell-whittier") && !otherHint.Contains("author/station-patch"), "Known maps exclude map patches");
        var caps = new SceneCapabilities(() => maps) { MapPatches = () => new[] { "author/station-patch" } };
        Assert(caps.MapPatchIds.SequenceEqual(new[] { "author/station-patch" }) && MapPatchRefusal(SceneTargetMapCheck.Problem(caps, "author/station-patch"))
            && SceneTargetMapCheck.Problem(caps, "rr/bushnell-whittier") == null, "SceneCapabilities enforces map patch check");
        var throughEngine = new PatchEngine(caps).Apply(naming, "author/pack");
        Assert(throughEngine.Error != null && MapPatchRefusal(throughEngine.Error) && throughEngine.MapEditorOnly, "Engine over SceneCapabilities refuses map patch");
        var withoutHost = new SceneCapabilities(() => maps);
        Assert(!withoutHost.MapPatchIds.Any() && SceneTargetMapCheck.Problem(withoutHost, "author/station-patch") == null, "Without host list no map patch is known");
        var fresh = InPatch(null);
        Assert(fresh.Session.Blocked == null && fresh.Session.Placements.Edit(P, PlacementAt(112), null).Applied && fresh.MapEditor.Save() == null && (string)fresh.Saved["sourceMap"]["mapId"] == "rr/bushnell-whittier", "New file in map patch names bottom layer");
    }
    static void ExistingSceneTargetMapsAreKept() {
        foreach (var (maps, named) in new[] { (TwoLayers, "author/own-map"), (TwoLayers, "other/upper-layer"), (TwoLayers, "rr/bushnell-whittier"), (NoLayers, "author/own-map") }) {
            var w = NewWorld(Doc(Mod("move-p", "p", Fixed(112))).Replace("\"mapId\":\"map\"", "\"mapId\":\"" + named + "\""), maps: maps);
            Assert(w.Session.Blocked == null && (string)w.ScenePatchFile["sourceMap"]["mapId"] == named && w.Session.Placements.Edit(P, PlacementAt(130), null).Applied
                && (string)w.ScenePatchFile["sourceMap"]["mapId"] == named && w.MapEditor.Save() == null && (string)w.Saved["sourceMap"]["mapId"] == named, "Edit and Save keep " + named);
            var reread = NewWorld(w.Store.Patch, w.Store.Info, maps: maps);
            Assert(reread.Session.Blocked == null && (string)reread.ScenePatchFile["sourceMap"]["mapId"] == named && reread.Box.X == 30, "Reread keeps " + named);
        }
        var written = NewWorld(Doc(Mod("move-p", "p", Fixed(112))).Replace("\"mapId\":\"map\"", "\"mapId\":\"rr/bushnell-whittier\""), maps: OneLayer);
        written.Session.Placements.Edit(P, PlacementAt(130), null); written.MapEditor.Save();
        var before = written.Store.Patch; var layered = NewWorld(before, written.Store.Info, maps: OneLayer);
        Assert(layered.Session.Blocked == null && layered.Session.Placements.Edit(P, PlacementAt(150), null).Applied && layered.MapEditor.Save() == null
            && layered.Session.Placements.Edit(P, PlacementAt(130), null).Applied && layered.MapEditor.Save() == null && layered.Store.Patch == before, "Layer round-trip keeps exact text");
        var readBack = NewWorld(layered.Store.Patch, layered.Store.Info, maps: OneLayer);
        Assert(readBack.Session.Blocked == null && readBack.Session.ScenePatchFileText == before && readBack.Box.X == 30, "Layer file reads back unchanged");
    }
    static void EqualValuesAreNotStored() {
        var w = NewWorld();
        var enable = w.Session.Placements.Edit(P, null, true);
        Assert(enable.Applied && enable.Unchanged && !enable.Reverted && w.ScenePatchFile["modifications"].Count() == 0 && !w.MapEditor.CanUndo && !w.Session.IsChanged(P), "Underlying equal stores nothing");
        Assert(w.Session.Placements.Edit(P, null, false).Applied && !w.Box.Active && w.Session.IsChanged(P), "Disable stored");
        var groups = w.MapEditor.UndoGroups.Count;
        var again = w.Session.Placements.Edit(P, null, false); Assert(again.Applied && again.Unchanged && w.MapEditor.UndoGroups.Count == groups, "Repeated equal stores nothing");
        var back = w.Session.Placements.Edit(P, null, true);
        Assert(back.Applied && back.Reverted && !back.Unchanged && w.Box.Active && w.ScenePatchFile["modifications"].Count() == 0 && !w.Session.IsChanged(P) && w.MapEditor.UndoGroups.Count == groups + 1, "Revert removes modification");
        w.MapEditor.Undo(); Assert(!w.Box.Active && w.Session.IsChanged(P), "Undo restores disable");
        w.MapEditor.Redo(); Assert(w.Box.Active && !w.Session.IsChanged(P), "Redo reverts again");

        Assert(w.Session.Placements.Edit(P, PlacementAt(112), null).Applied && w.Session.Placements.Edit(P, null, false).Applied, "Placement and disable");
        var kept = w.Session.Placements.Edit(P, null, true); var item = (JObject)w.ScenePatchFile["modifications"].First.First;
        Assert(kept.Reverted && item["active"] == null && item["placement"] != null && w.Box.Active && w.Box.X == 12, "Reverting one setting keeps the other");
        var returned = w.Session.Placements.Edit(P, new Placement(new[] { 7.0002, 8, 9 }, new[] { 0.0, 1.0, 0.0, 0.0 }), null);
        Assert(returned.Applied && returned.Reverted && w.ScenePatchFile["modifications"].Count() == 0 && Math.Abs(w.Box.X + 93) < .001, "Placement within tolerance reverts");
        var moved = w.Session.Placements.Edit(P, new Placement(new[] { 7.002, 8, 9 }, new[] { 0.0, 1.0, 0.0, 0.0 }), null);
        Assert(moved.Applied && !moved.Reverted && w.ScenePatchFile["modifications"].Count() == 1, "2mm change stored");

        var before = new ObjectState(new Placement(new[] { 1.0, 2, 3 }, new[] { 0.0, 0.7071068, 0, 0.7071068 }), true);
        var rotOnly = PatchEditingSession.ChangeLines(new ObjectState(new Placement(new[] { 5.0, 2, 3 }, new[] { 0.0, 0.70710677, 0, 0.70710679 }), null), before);
        var posTol = PatchEditingSession.ChangeLines(new ObjectState(new Placement(new[] { 1.0003, 2, 3 }, new[] { 0.0, 1.0, 0, 0 }), null), before);
        Assert(rotOnly.Count == 1 && !rotOnly[0].Contains("Rotation") && posTol.Count == 1 && !posTol[0].Contains("Position")
            && PatchEditingSession.ChangeLines(new ObjectState(new Placement(new[] { 1.0, 2, 3 }, new[] { 0.0, 0.7071068, 0, 0.7071068 }), null), before).Count == 1
            && PlacementTolerance.SameRotation(new[] { 0.0, 1, 0, 0 }, new[] { 0.0, -1, 0, 0 }) && !PlacementTolerance.SameRotation(new[] { 0.0, 1, 0, 0 }, new[] { 0.0, 0.9999, 0, 0.01414 })
            && PlacementTolerance.SamePosition(new[] { 1.0, 2, 3 }, new[] { 1.0005, 2, 3 }) && !PlacementTolerance.SamePosition(new[] { 1.0, 2, 3 }, new[] { 1.0006, 2, 3 }) && !PlacementTolerance.SamePosition(new[] { 1.0 }, null), "Tolerances");

        var hand = NewWorld(Doc(Mod("m", "p", "\"active\":true")));
        Assert(hand.Session.IsChanged(P) && hand.Box.Active && hand.Session.Placements.Edit(P, PlacementAt(112), null).Applied && (bool)hand.ScenePatchFile["modifications"].First.First["active"]
            && hand.Session.Placements.Edit(P, null, true).Unchanged && (bool)hand.ScenePatchFile["modifications"].First.First["active"], "Hand-written equal value kept");
    }
    static void ActivityFollowsTheSameRoute() {
        var w = NewWorld();
        Assert(w.Session.Placements.Edit(P, null, false).Applied && !w.Box.Active && w.Box.X == -93, "Disable applies without moving");
        var item = (JObject)w.ScenePatchFile["modifications"].First.First;
        Assert(item["active"].Type == JTokenType.Boolean && !(bool)item["active"] && item["placement"] == null, "Activity-only change stored");
        var replay = new Scene(); var fresh = new Box(); replay.Objects["p"] = new List<object> { fresh };
        var engine = new PatchEngine(replay);
        Assert(engine.Apply(w.Session.ScenePatchFileText).Outcomes.Values.Single().Applied && !fresh.Active, "Runtime applies disable");
        fresh.Active = true; Assert(engine.Apply(w.Session.ScenePatchFileText).Outcomes.Values.Single().Applied && !fresh.Active, "Reapply keeps disable");
        w.MapEditor.Undo(); Assert(w.Box.Active && w.ScenePatchFile["modifications"].Count() == 0, "Undo restores activity");
        w.MapEditor.Redo(); Assert(!w.Box.Active && w.Session.Placements.Edit(P, PlacementAt(112), null).Applied && !w.Box.Active && w.Box.X == 12 && w.ScenePatchFile["modifications"].Count() == 1, "Redo and placement combine");
        Assert(w.MapEditor.Save() == null && !w.MapEditor.IsDirty && !(bool)w.Saved["modifications"].First.First["active"], "Save persists activity");
        foreach (var value in new[] { "\"no\"", "1" }) {
            var target = new Scene(); var off = new Box { Active = false }; target.Objects["p"] = new List<object> { off };
            var rejected = new PatchEngine(target).Apply(Doc(Mod("a", "p", "\"active\":" + value))).Outcomes["a"];
            Assert(!rejected.Applied && rejected.Cause == FailureCause.InvalidDefinition && !off.Active && target.MutationCalls == 0, "Non-boolean activity rejected");
        }
    }
    static void UndoAndRedoAreOneCoherentChange() {
        var w = NewWorld(); w.Session.Placements.Edit(P, PlacementAt(112), false); Assert(w.MapEditor.UndoGroups.Count == 1 && w.MapEditor.IsDirty, "One edit is one undo group");
        w.MapEditor.Undo(); Assert(w.AtUnderlying && w.ScenePatchFile["modifications"].Count() == 0 && !w.MapEditor.IsDirty, "Undo reverts all");
        w.MapEditor.Redo(); Assert(w.Box.X == 12 && !w.Box.Active && w.ScenePatchFile["modifications"].Count() == 1 && w.MapEditor.IsDirty, "Redo reapplies");
        w.Session.Placements.Edit(P, PlacementAt(140), null); w.MapEditor.Undo(); Assert(w.Box.X == 12 && (double)w.ScenePatchFile["modifications"].First.First["placement"]["position"][0] == 112, "Second undo returns to first edit");
        w.Scene.Origin = 110; w.MapEditor.Redo(); Assert(w.Box.X == 30, "Redo uses current origin"); w.Scene.Origin = 100;
    }
    static void MixedHistoryKeepsSavedIdentity() {
        var w = NewWorld(); w.MapEditor.NativeEdit(1); w.Session.Placements.Edit(P, PlacementAt(112), null); w.MapEditor.NativeEdit(2);
        Assert(w.MapEditor.Save() == null && !w.MapEditor.IsDirty, "Save of mixed edits cleans");
        w.MapEditor.Undo(); w.MapEditor.Undo(); Assert(w.AtUnderlying && w.MapEditor.NativeValue == 1 && w.MapEditor.IsDirty, "Undo crosses native and patcher");
        w.MapEditor.Redo(); w.MapEditor.Redo(); Assert(w.Box.X == 12 && w.MapEditor.NativeValue == 2 && !w.MapEditor.IsDirty, "Redo back to saved cleans");
        w.MapEditor.Undo(); w.MapEditor.NativeEdit(7);
        Assert(!w.MapEditor.NativeDirty && w.MapEditor.IsDirty && !w.MapEditor.CanRedo && w.Session.Saving.Outstanding(w.MapEditor.NativeDirty).SequenceEqual(new[] { PatchEditingSession.NativeData }), "Branched native stays dirty");
        w.MapEditor.Undo(); w.Session.Placements.Edit(P, PlacementAt(150), null);
        Assert(!w.MapEditor.NativeDirty && w.MapEditor.IsDirty && w.Session.Saving.Outstanding(false).Contains(PatchEditingSession.PatchData)
            && w.MapEditor.Save() == null && !w.MapEditor.IsDirty && (double)w.Saved["modifications"].First.First["placement"]["position"][0] == 150, "Saving branch records new identity");
    }
    static void RemovalRecomputesUnderlyingState() {
        var w = NewWorld(DocWith(Mod("move-p", "p", Fixed(112)) + "," + Mod("move-q", "q", Fixed(160)), "\"future\":{\"keep\":true},"));
        Assert(w.Box.X == 12 && w.Other.X == 60 && !w.MapEditor.IsDirty, "Loaded file is clean");
        w.Session.Placements.Edit(Q, PlacementAt(170), null); w.Session.Placements.Edit(P, PlacementAt(130), null);
        Assert(w.Session.Settings.Remove(P).Applied && w.AtUnderlying && w.Other.X == 70 && w.ScenePatchFile["modifications"].Count() == 1
            && w.ScenePatchFile["modifications"]["move-q"] != null && (bool)w.ScenePatchFile["future"]["keep"], "Removal restores underlying state");
        w.MapEditor.Undo(); Assert(w.Box.X == 30 && w.ScenePatchFile["modifications"].Count() == 2 && (double)w.ScenePatchFile["modifications"]["move-p"]["placement"]["position"][0] == 130, "Undo restores removed entry");
        w.MapEditor.Redo(); Assert(w.AtUnderlying && w.MapEditor.Save() == null && w.Saved["modifications"].Count() == 1 && !w.Session.Settings.Remove(P).Applied, "Saved removal persists");
        var two = NewWorld(Doc(Mod("pose", "p", Fixed(112)) + "," + Mod("off", "p", "\"active\":false")));
        Assert(two.Box.X == 12 && !two.Box.Active && !two.Session.Settings.Remove(P).Applied && two.Box.X == 12, "Multiple manual entries block removal");
    }
    static void SaveWritesEveryParticipant() {
        var w = NewWorld(); w.MapEditor.NativeEdit(1); w.Session.Placements.Edit(P, PlacementAt(112), null);
        Assert(w.Session.Saving.Outstanding(w.MapEditor.NativeDirty).SequenceEqual(new[] { PatchEditingSession.NativeData, PatchEditingSession.PatchData, PatchEditingSession.Metadata })
            && w.MapEditor.Save() == null && w.MapEditor.NativeWrites == 1 && w.Store.PatchWrites == 1 && w.Store.InfoWrites == 1, "Save writes all three participants");
        Assert(Required(w).SequenceEqual(new[] { "rr/game >=0.6.2", "crankyant/scene-patcher >=0.1.0" }) && (string)JObject.Parse(w.Store.Info)["version"] == "1.0.0"
            && w.Session.Saving.LastSave.Outstanding.Count == 0 && w.Session.Saving.LastSave.Completed.Count == 3 && !w.MapEditor.IsDirty && w.Box.X == 12, "Dependency added and Save cleans");
        w.MapEditor.NativeEdit(2); Assert(w.MapEditor.Save() == null && w.Store.PatchWrites == 1 && w.Store.InfoWrites == 1 && w.MapEditor.NativeWrites == 2, "Unchanged participants skipped");
        var empty = NewWorld(); empty.MapEditor.NativeEdit(1); Assert(empty.MapEditor.Save() == null && empty.Store.Patch == null && empty.Store.InfoWrites == 0, "Empty mod writes no patch or metadata");
    }
    static void PartialWritesStayIdentifiedAndRetryable() {
        var w = NewWorld(); w.Session.Placements.Edit(P, PlacementAt(112), null);
        w.Store.FailInfo = true;
        Assert(w.MapEditor.Save().Contains("metadata write injected") && w.MapEditor.IsDirty && w.Box.X == 12 && w.ScenePatchFile["modifications"].Count() == 1 && w.Store.Patch == null && w.MapEditor.NativeWrites == 0, "Metadata failure keeps edit");
        w.Store.FailInfo = false; w.Store.FailPatch = true;
        Assert(w.MapEditor.Save().Contains("patch write injected") && w.MapEditor.IsDirty && w.Session.Saving.LastSave.Completed.SequenceEqual(new[] { PatchEditingSession.Metadata }) && w.Store.InfoWrites == 1, "Patch failure reports metadata");
        w.Store.FailPatch = false; w.MapEditor.FailNative = true;
        Assert(w.MapEditor.Save().Contains("native write injected") && w.Session.Saving.LastSave.Completed.SequenceEqual(new[] { PatchEditingSession.PatchData }) && w.MapEditor.IsDirty && w.Store.PatchWrites == 1 && w.Box.X == 12, "Native failure reports patch");
        w.MapEditor.FailNative = false; Assert(w.MapEditor.Save() == null && !w.MapEditor.IsDirty && w.Store.PatchWrites == 1 && w.Store.InfoWrites == 1 && w.MapEditor.NativeWrites == 1, "Retry writes only native");
        w.Session.Placements.Edit(P, PlacementAt(120), null); var external = w.Store.Patch.Replace("112", "999"); w.Store.Patch = external;
        Assert(w.MapEditor.Save() != null && w.Session.VersionRecovery.VersionState == FileVersionState.Changed && w.Store.Patch == external && w.MapEditor.IsDirty, "Retry refuses external change");
        var first = NewWorld(Doc(Mod("move-p", "p", Fixed(112))));
        first.MapEditor.NativeEdit(1); first.MapEditor.FailNative = true; first.MapEditor.Save(); first.MapEditor.FailNative = false;
        first.MapEditor.Undo(); first.MapEditor.NativeEdit(2); Assert(first.MapEditor.IsDirty, "Failed Save records no saved identity");
    }
    static void WithFolder(string patch, string info, Action<string> run) {
        var root = Path.Combine(Path.GetTempPath(), "RailroaderScenePatcherTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "Data"));
        if (patch != null) File.WriteAllText(Path.Combine(root, "Data", "scene-patches.json"), patch);
        if (info != null) File.WriteAllText(Path.Combine(root, "Info.json"), info);
        try { run(root); } finally {
            var patchFile = Path.Combine(root, "Data", "scene-patches.json");
            if (File.Exists(patchFile)) File.SetAttributes(patchFile, FileAttributes.Normal);
            Directory.Delete(root, true);
        }
    }
    static string Listing(string root) => String.Join(",", Directory.GetFiles(root, "*", SearchOption.AllDirectories).Select(f => f.Substring(root.Length + 1).Replace('\\', '/')).OrderBy(f => f, StringComparer.Ordinal));
    // Damage: a failing save-written callback must not fail the Save, must leave a trace, and must not let the patcher's own
    // save count as an outside change: the write is announced again before the next read or version check.
    static void AnUnrecordedOwnSaveIsLoggedAndAnnouncedAgain() {
        var saved = Doc(Mod("move-p", "p", Fixed(112)));
        WithFolder(saved, new Store().Info, root => {
            var announced = new List<string>(); var failures = 2;
            var storage = new ModStorage(root, new FaultyFiles(), text => { if (failures-- > 0) throw new InvalidOperationException("recorder unavailable"); announced.Add(text); });
            var log = new CapturedLog(); var previous = PatcherLog.Output; PatcherLog.Output = log;
            try {
                storage.WriteScenePatchFile(saved);
                Assert(File.ReadAllText(storage.PatchPath) == saved && announced.Count == 0 && storage.WritePending
                    && log.Lines.Count(line => line.Level == LogLevel.Warning && line.Text.Contains(ModStorage.UnrecordedSave.TrimEnd('.'))) == 1,
                    "A failing callback leaves the file written, pending and logged");
                storage.VersionFingerprint();
                Assert(announced.Count == 0 && storage.WritePending && log.Lines.Count(line => line.Level == LogLevel.Warning) == 2, "A second failure stays pending and is logged again");
                Assert(storage.ReadScenePatchFile() == saved && announced.Count == 1 && announced[0] == saved && !storage.WritePending, "The next read announces the own write");
                storage.ReadScenePatchFile();
                Assert(announced.Count == 1, "An announced write is not announced twice");
                storage.DeleteScenePatchFile();
                Assert(announced.Count == 2 && announced[1] == null && !storage.WritePending, "A delete is announced as no text");
            } finally { PatcherLog.Output = previous; }
        });
    }
    // Damage, at the editor seam: after a Save whose save-written callback failed, the editor's check for outside changes still
    // takes the file as its own save: no outside-change state, no protected file, and the owner learns of the write.
    static void AnUnrecordedOwnSaveStaysTheEditorsOwn() {
        var saved = Doc(Mod("move-p", "p", Fixed(112)));
        WithFolder(saved, new Store().Info, root => {
            var announced = new List<string>(); var failures = 1;
            var storage = new ModStorage(root, new FaultyFiles(), text => { if (failures-- > 0) throw new InvalidOperationException("recorder unavailable"); announced.Add(text); });
            var previous = PatcherLog.Output; PatcherLog.Output = new CapturedLog();
            try {
                var w = NewWorld(saved, new Store().Info, storage);
                Assert(w.Session.Placements.Edit(P, PlacementAt(130), null).Applied && w.MapEditor.Save() == null && announced.Count == 0 && storage.WritePending, "The Save succeeds while its callback fails");
                w.Session.VersionRecovery.CheckFileVersion();
                Assert(w.Session.VersionRecovery.VersionState == FileVersionState.None && w.Session.Blocked == null && w.Session.VersionRecovery.VersionMessage == null && !w.MapEditor.IsDirty,
                    "The outside-change check takes the save as the editor's own: " + w.Session.VersionRecovery.VersionState + " " + w.Session.Blocked + " " + w.Session.VersionRecovery.VersionMessage);
                Assert(announced.Count == 1 && announced[0] == File.ReadAllText(storage.PatchPath) && !storage.WritePending, "The check announced the own write");
                Assert(w.Session.Placements.Edit(P, PlacementAt(150), null).Applied && w.MapEditor.Save() == null && announced.Count == 2, "Later edits save as usual");
            } finally { PatcherLog.Output = previous; }
        });
    }
    sealed class CapturedLog : ILogOutput {
        internal readonly List<(LogLevel Level, string Text)> Lines = new List<(LogLevel Level, string Text)>();
        public void Write(LogLevel level, string text) => Lines.Add((level, text));
    }

    static void InterruptedFileWritesKeepThePreviousFile() {
        string Info(string minimum) => new Store().Info.Replace("\"rr/game >=0.6.2\"", "\"rr/game >=0.6.2\",\"crankyant/scene-patcher >=" + minimum + "\"");
        var saved = Doc(Mod("move-p", "p", Fixed(112)));
        foreach (var (name, patch, fault, replace) in new[] {
            (PatchEditingSession.PatchData, saved, "scene-patches.json", false), (PatchEditingSession.PatchData, saved, "scene-patches.json", true),
            (PatchEditingSession.PatchData, (string)null, "scene-patches.json", false), (PatchEditingSession.PatchData, (string)null, "scene-patches.json", true),
            (PatchEditingSession.Metadata, saved, "Info.json", false), (PatchEditingSession.Metadata, saved, "Info.json", true),
        }) {
            var metadata = name == PatchEditingSession.Metadata; var info = Info(metadata ? "0.0.1" : "0.5.0");
            WithFolder(patch, info, root => {
                var files = new FaultyFiles(); var announced = new List<string>(); var storage = new ModStorage(root, files, announced.Add);
                var w = NewWorld(patch, info, storage); var before = Listing(root);
                var patchBytes = patch == null ? null : File.ReadAllBytes(storage.PatchPath); var infoBytes = File.ReadAllBytes(storage.InfoPath);
                w.Session.Placements.Edit(P, PlacementAt(130), null);
                if (replace) files.FailReplace = fault; else files.FailWrite = fault;
                var message = w.MapEditor.Save();
                Assert(message != null && message.Contains(replace ? "replace failed" : "write interrupted midway") && w.Session.Saving.LastSave.Outstanding.Contains(name)
                    && (patch == null ? !File.Exists(storage.PatchPath) : File.ReadAllBytes(storage.PatchPath).SequenceEqual(patchBytes))
                    && File.ReadAllBytes(storage.InfoPath).SequenceEqual(infoBytes) && Listing(root) == before && announced.Count == 0
                    && w.MapEditor.IsDirty && w.Box.X == 30 && (double)w.ScenePatchFile["modifications"].First.First["placement"]["position"][0] == 130, name + ": interrupted write preserves files");
                files.FailWrite = files.FailReplace = null;
                Assert(w.MapEditor.Save() == null && !w.MapEditor.IsDirty && (double)JObject.Parse(File.ReadAllText(storage.PatchPath))["modifications"].First.First["placement"]["position"][0] == 130
                    && (metadata ? JObject.Parse(File.ReadAllText(storage.InfoPath))["dependencies"]["required"].Any(d => (string)d == "crankyant/scene-patcher >=0.1.0") : File.ReadAllBytes(storage.InfoPath).SequenceEqual(infoBytes))
                    && announced.Count == 1 && announced[0] == File.ReadAllText(storage.PatchPath) && Listing(root) == "Data/scene-patches.json,Info.json", name + ": retry writes clean files");
            });
        }
        WithFolder(saved, Info("0.0.1"), stale => {
            var storage = new ModStorage(stale);
            foreach (var leftover in new[] { storage.PatchPath, storage.InfoPath }) File.WriteAllText(leftover + ".saving", "{\"partial");
            var w = NewWorld(saved, Info("0.0.1"), storage); w.Session.Placements.Edit(P, PlacementAt(140), null);
            Assert(w.MapEditor.Save() == null && Listing(stale) == "Data/scene-patches.json,Info.json"
                && (double)JObject.Parse(File.ReadAllText(storage.PatchPath))["modifications"].First.First["placement"]["position"][0] == 140, "Save cleans interrupted leftovers");
        });
    }
    static Action<int> Waited(List<string> log) => ms => { log.Add("pause " + ms); System.Threading.Thread.Sleep(ms); };
    static int[] Pauses(List<string> log, string file, out int attempts) {
        var first = log.IndexOf("place " + file); var last = log.LastIndexOf("place " + file);
        var span = first < 0 ? new List<string>() : log.GetRange(first, last - first + 1);
        attempts = span.Count(e => e == "place " + file);
        Assert(span.Count == 2 * attempts - 1 && span.Where((e, i) => i % 2 == 0).All(e => e == "place " + file), "Attempts alternate with pauses");
        return span.Where(e => e.StartsWith("pause ", StringComparison.Ordinal)).Select(e => int.Parse(e.Substring(6))).ToArray();
    }
    static void ReplacementIsRetriedOnlyWhileTheFileIsHeld() {
        var saved = Doc(Mod("move-p", "p", Fixed(112)));
        var info = new Store().Info.Replace("\"rr/game >=0.6.2\"", "\"rr/game >=0.6.2\",\"crankyant/scene-patcher >=0.0.1\"");
        foreach (var target in new[] { "scene-patches.json", "Info.json" }) {
            WithFolder(saved, info, root => {
                var files = new FaultyFiles { FailReplace = target, ReplaceFailures = 2 }; var storage = new ModStorage(root, files, null, Waited(files.Log));
                var w = NewWorld(saved, info, storage); w.Session.Placements.Edit(P, PlacementAt(130), null);
                Assert(w.MapEditor.Save() == null && !w.MapEditor.IsDirty, target + ": transient hold succeeds");
                var pauses = Pauses(files.Log, target, out var attempts);
                Assert(attempts >= 3 && pauses.Take(2).SequenceEqual(new[] { 50, 100 })
                    && (double)JObject.Parse(File.ReadAllText(storage.PatchPath))["modifications"].First.First["placement"]["position"][0] == 130
                    && JObject.Parse(File.ReadAllText(storage.InfoPath))["dependencies"]["required"].Any(d => (string)d == "crankyant/scene-patcher >=0.1.0")
                    && Listing(root) == "Data/scene-patches.json,Info.json", target + ": retries with backoff");
            });
            WithFolder(saved, info, root => {
                var files = new FaultyFiles { FailReplace = target }; var storage = new ModStorage(root, files, null, Waited(files.Log));
                var w = NewWorld(saved, info, storage); var patchBytes = File.ReadAllBytes(storage.PatchPath); var infoBytes = File.ReadAllBytes(storage.InfoPath);
                w.Session.Placements.Edit(P, PlacementAt(130), null); var message = w.MapEditor.Save();
                var participant = target == "Info.json" ? PatchEditingSession.Metadata : PatchEditingSession.PatchData;
                var held = Pauses(files.Log, target, out var tries);
                Assert(message != null && message.Contains("replace failed") && w.Session.Saving.LastSave.Outstanding.Contains(participant)
                    && tries == ModStorage.ReplaceAttempts && held.SequenceEqual(new[] { 50, 100, 150, 200 })
                    && File.ReadAllBytes(storage.PatchPath).SequenceEqual(patchBytes) && (target == "scene-patches.json" || File.ReadAllBytes(storage.InfoPath).SequenceEqual(infoBytes))
                    && Listing(root) == "Data/scene-patches.json,Info.json" && w.MapEditor.IsDirty && w.Box.X == 30, target + ": bounded retry fails cleanly");
                files.FailReplace = null; Assert(w.MapEditor.Save() == null && !w.MapEditor.IsDirty, target + ": retry after release succeeds");
            });
        }
        void CheckImmediate(Action<FaultyFiles, ModStorage> arm, Action<FaultyFiles, ModStorage> release, string label) =>
            WithFolder(saved, info, root => {
                var files = new FaultyFiles(); var storage = new ModStorage(root, files, null, Waited(files.Log)); arm(files, storage);
                var w = NewWorld(saved, info, storage); w.Session.Placements.Edit(P, PlacementAt(130), null);
                Assert(w.MapEditor.Save() != null && Pauses(files.Log, "scene-patches.json", out var once).Length == 0 && once == 1 && w.MapEditor.IsDirty && Listing(root) == "Data/scene-patches.json,Info.json", label + ": fails without retry");
                release(files, storage); Assert(w.MapEditor.Save() == null && !w.MapEditor.IsDirty, label + ": retry succeeds");
            });
        CheckImmediate((f, _) => { f.FailReplace = "scene-patches.json"; f.RefuseReplace = true; }, (f, _) => f.FailReplace = null, "Refused");
        if (OperatingSystem.IsWindows()) CheckImmediate((_, s) => File.SetAttributes(s.PatchPath, FileAttributes.ReadOnly), (_, s) => File.SetAttributes(s.PatchPath, FileAttributes.Normal), "Read-only");
    }
    static void DependencyMinimumRisesOnlyWhenRequired() {
        var legacy = NewWorld();
        Assert(legacy.Session.MinimumPatcherVersion == "0.1.0", "Empty starts at 0.1.0");
        legacy.Session.Placements.Edit(P, PlacementAt(112), null); Assert(legacy.Session.MinimumPatcherVersion == "0.1.0", "Fixed placement keeps 0.1.0");
        legacy.Session.Placements.Edit(P, null, false); Assert(legacy.Session.MinimumPatcherVersion == "0.2.0", "Activity requires 0.2.0");

        string Info(string entry) => "{\"version\":\"1.0.0\",\"build\":0.10,\"dependencies\":{\"required\":[" + entry + "]}}";
        var w = NewWorld(null, Info("\"crankyant/scene-patcher >=0.5.0\""));
        w.Session.Placements.Edit(P, PlacementAt(112), null); Assert(w.MapEditor.Save() == null && w.Store.InfoWrites == 0, "Satisfied minimum not rewritten");
        w.Session.Placements.Edit(P, null, false);
        Assert(w.Session.MinimumPatcherVersion == "0.2.0" && !w.Session.Saving.Outstanding(false).Contains(PatchEditingSession.Metadata)
            && w.MapEditor.Save() == null && Required(w).SequenceEqual(new[] { "crankyant/scene-patcher >=0.5.0" }) && w.Store.Info.Contains("0.10"), "Higher constraint preserved");
        w.MapEditor.Undo(); Assert(w.MapEditor.Save() == null && Required(w).Single() == "crankyant/scene-patcher >=0.5.0" && w.Store.InfoWrites == 0, "Satisfied constraint kept after Undo");

        foreach (var (entry, placement, active, expected, writes, failText) in new (string, Placement, bool?, string, int, string)[] {
            ("\"crankyant/scene-patcher >= 0.5.0 <2.0.0\"", PlacementAt(112), false, null, 0, null),
            ("\"crankyant/scene-patcher >=0.1.0 <1.0.0\"", null, false, "crankyant/scene-patcher >=0.2.0 <1.0.0", 1, null),
            ("\"crankyant/scene-patcher ^0.1.0\"", null, false, null, 0, "excludes the required minimum 0.2.0"),
            ("\"crankyant/scene-patcher\"", PlacementAt(112), null, "crankyant/scene-patcher >=0.1.0", 1, null),
            ("\"crankyant/scene-patcher >=0.1.0\"", PlacementAt(112), null, "crankyant/scene-patcher >=0.1.0", 0, null),
        }) {
            var cw = NewWorld(null, Info(entry)); cw.Session.Placements.Edit(P, placement, active); var msg = cw.MapEditor.Save();
            if (failText != null) Assert(msg != null && msg.Contains(failText) && cw.Store.InfoWrites == 0 && cw.Store.Patch == null && cw.MapEditor.IsDirty, "Excluded constraint blocks Save");
            else Assert(msg == null && cw.Store.InfoWrites == writes && (expected == null || Required(cw).Single() == expected), "Dependency update for " + entry);
        }
    }
    static void PruningAndHistoryErrorsStayTruthful() {
        var w = NewWorld(); w.MapEditor.MaxLevels = 2; w.MapEditor.NativeEdit(1); w.Session.Placements.Edit(P, PlacementAt(112), null);
        Assert(w.MapEditor.Save() == null && !w.MapEditor.IsDirty, "Saved at full history");
        w.MapEditor.NativeEdit(2); w.MapEditor.NativeEdit(3); Assert(w.MapEditor.UndoGroups.Count == 2, "Oldest groups pruned");
        w.MapEditor.Undo(); w.MapEditor.Undo(); Assert(!w.MapEditor.CanUndo && !w.Session.Saving.IsDirty(false) && w.Box.X == 12, "Saved state below pruned history recognized");

        var lost = NewWorld(); lost.MapEditor.MaxLevels = 2;
        lost.MapEditor.NativeEdit(1); lost.MapEditor.NativeEdit(2); lost.MapEditor.NativeEdit(3); lost.MapEditor.Undo(); lost.MapEditor.Undo();
        Assert(!lost.MapEditor.CanUndo && lost.Session.Saving.IsDirty(false), "Emptied pruned history is not initial state");

        var error = NewWorld(); error.MapEditor.NativeEdit(1); error.MapEditor.Save(); error.MapEditor.NativeEdit(2);
        error.MapEditor.ThrowInNativeAction = true; error.MapEditor.Undo(); error.MapEditor.ThrowInNativeAction = false;
        var writes = error.MapEditor.NativeWrites;
        Assert(error.Session.IncompleteOperation.Contains("native action injected") && error.Session.Saving.IsDirty(false)
            && error.MapEditor.Save() == null && error.MapEditor.NativeWrites == writes + 1 && !error.MapEditor.NativeDirty && error.MapEditor.IsDirty
            && error.Session.Saving.Outstanding(false).SequenceEqual(new[] { PatchEditingSession.NativeData })
            && error.Session.Saving.LastSave.Outstanding.SequenceEqual(new[] { PatchEditingSession.NativeData }), "Unrecovered native history remains dirty after Save");
        var count = error.MapEditor.ChangeCount; error.MapEditor.NativeEdit(5);
        Assert(error.MapEditor.NativeValue == 5 && error.MapEditor.ChangeCount == count && !error.MapEditor.NativeDirty && error.MapEditor.UndoGroups.Count == 1
            && error.MapEditor.IsDirty && error.Session.ExitWarning(false).Contains("native action injected") && error.MapEditor.Save() == null && error.MapEditor.IsDirty, "Open partial group stays dirty");

        var own = NewWorld(); own.Session.Placements.Edit(P, PlacementAt(112), null); own.MapEditor.Save(); own.Session.Placements.Edit(P, PlacementAt(130), null);
        own.Scene.FailApply = true; own.MapEditor.Undo(); own.Scene.FailApply = false;
        Assert(own.Session.IncompleteOperation != null && (double)own.ScenePatchFile["modifications"].First.First["placement"]["position"][0] == 130
            && own.MapEditor.IsDirty && own.MapEditor.CanRedo && own.MapEditor.UndoGroups.Count == 1, "Unreversed patch edit preserves grouping");
        own.MapEditor.Redo();
        Assert((double)own.ScenePatchFile["modifications"].First.First["placement"]["position"][0] == 130 && own.MapEditor.Save() == null
            && !own.MapEditor.IsDirty && own.Session.IncompleteOperation == null && (double)own.Saved["modifications"].First.First["placement"]["position"][0] == 130, "Redo and Save recover clean state");
    }
    static void FailedEditsRestoreAndGuardRetry() {
        var w = NewWorld(); w.Scene.FailNextApplies = 1;
        var outcome = w.Session.Placements.Edit(P, PlacementAt(112), null);
        Assert(!outcome.Applied && outcome.Failure == FailureKind.Restored && w.AtUnderlying && w.ScenePatchFile["modifications"].Count() == 0 && w.MapEditor.UndoGroups.Count == 0 && !w.MapEditor.IsDirty, "Restored edit clears state and history");
        Assert(w.Session.Placements.Edit(P, PlacementAt(112), null).Applied, "Retry after restoration succeeds");
        w.Scene.FailApply = w.Scene.FailRestore = true; outcome = w.Session.Placements.Edit(P, PlacementAt(140), null); w.Scene.FailApply = w.Scene.FailRestore = false;
        Assert(!outcome.Applied && outcome.Failure == FailureKind.IncompleteCleanup && (double)w.ScenePatchFile["modifications"].First.First["placement"]["position"][0] == 112
            && !w.Session.Placements.Edit(P, PlacementAt(150), null).Applied && !w.Session.Settings.Remove(P).Applied && w.Session.Placements.Edit(Q, PlacementAt(160), null).Applied && w.Other.X == 60, "Incomplete cleanup blocks target only");
        Assert(w.Session.Commits.Recheck(P).Applied && w.Box.X == 12 && w.Session.Placements.Edit(P, PlacementAt(150), null).Applied && w.Box.X == 50, "Recheck lifts guard");
        w.Scene.Objects["twins"] = new List<object> { new Box(), new Box() };
        Assert(!w.Session.Placements.Edit(new TargetIdentity("s", "missing", "c"), PlacementAt(1), null).Applied
            && !w.Session.Placements.Edit(new TargetIdentity("s", "twins", "c"), PlacementAt(1), null).Applied
            && !w.Session.Placements.Edit(P, new Placement(new[] { 1.0, 2.0, Double.NaN }, new[] { 0.0, 0.0, 0.0, 1.0 }), null).Applied
            && !w.Session.Placements.Edit(P, new Placement(new[] { 1.0, 2.0, 3.0 }, new[] { 0.0, 0.0, 0.0, 0.0 }), null).Applied && w.Box.X == 50, "Invalid target and numeric input refused");
    }
    // Damage tier: a write that throws a NullReferenceException before it changes anything, as the Numeric placement of a
    // same-named speed sign did, and throws the same way when the prior state is written back. The state captured before
    // the edit then restores the object; only when that fails too is cleanup incomplete and the object guarded. Either way
    // the scene patch file keeps its content and the debug log holds the exception's stack.
    static void UnexpectedWriteFailuresRestoreFromTheCapturedState() {
        foreach (var (name, restores, expected) in new[] { ("captured state restores", true, FailureKind.Restored), ("captured state refused", false, FailureKind.IncompleteCleanup) }) {
            var w = NewWorld(); var file = w.Session.ScenePatchFileText;
            w.Scene.RefuseState = _ => throw new NullReferenceException("Object reference not set to an instance of an object.");
            w.Scene.FailRestore = !restores;
            Outcome outcome = null;
            var log = RecordingLog.Capture(true, () => outcome = w.Session.Placements.Edit(P, PlacementAt(112), null));
            w.Scene.RefuseState = null; w.Scene.FailRestore = false;
            Assert(!outcome.Applied && outcome.Failure == expected && w.AtUnderlying && w.Session.ScenePatchFileText == file && w.MapEditor.UndoGroups.Count == 0 && !w.MapEditor.IsDirty,
                name + ": the object and the file stay as they were, reported as " + expected + ": " + outcome.Failure + " " + outcome.Error);
            Assert(log.At(LogLevel.Debug).Any(line => line.StartsWith(PatcherLog.UnexpectedDetail, StringComparison.Ordinal) && line.Contains(nameof(NullReferenceException)) && line.Contains(" at ")),
                name + ": the debug log holds the exception's stack");
            Assert(w.Session.Placements.Edit(P, PlacementAt(112), null).Applied == restores, name + (restores ? ": a retry applies" : ": the object stays guarded"));
        }
    }
    static void UnknownContentAndProtectedScenePatchFilesSurvive() {
        var future = "\"later\":{\"target\":{\"scene\":\"s\",\"path\":\"q\",\"component\":\"c\"},\"futureOperation\":{\"ratio\":1.50},\"dependsOn\":[]}";
        var w = NewWorld(DocWith(future + "," + Mod("move-p", "p", Fixed(112)), "\"futureNumber\":0.123456789012345678901234567890123456789,\"stamp\":\"2020-01-01T00:00:00Z\","));
        Assert(w.Other.X == -50 && w.Session.Blocked == null && !w.MapEditor.IsDirty && w.Session.Placements.Edit(P, PlacementAt(130), null).Applied && w.MapEditor.Save() == null
            && w.Store.Patch.Contains("0.123456789012345678901234567890123456789") && w.Store.Patch.Contains("2020-01-01T00:00:00Z") && w.Store.Patch.Contains("1.50")
            && JToken.DeepEquals(w.Saved["modifications"]["later"], JObject.Parse("{" + future + "}")["later"]) && (double)w.Saved["modifications"]["move-p"]["placement"]["position"][0] == 130, "Unknown content survives intact");
        var reread = NewWorld(w.Store.Patch);
        Assert(reread.Session.Blocked == null && !reread.MapEditor.IsDirty && reread.Box.X == 30 && !w.Session.Placements.Edit(Q, PlacementAt(1), null).Applied && !w.Session.Settings.Remove(Q).Applied && w.Other.X == -50, "Unknown modification protected");
        foreach (var text in new[] { "{broken", DocWith("", version: "2"), DocFor("elsewhere", Mod("a", "p", Fixed(112))) }) {
            var guarded = NewWorld(text);
            Assert(guarded.Session.Blocked != null && !guarded.Session.Placements.Edit(P, PlacementAt(112), null).Applied && guarded.AtUnderlying, "Protected file blocks editing");
            guarded.MapEditor.NativeEdit(1); Assert(guarded.MapEditor.Save() == null && guarded.Store.Patch == text && guarded.Store.PatchWrites == 0 && !guarded.MapEditor.IsDirty, "Native Save preserves protected file");
        }
    }
    static void InspectedEditsBindToTheirObservation() {
        var w = NewWorld();
        w.Scene.Observations = () => new[] { new SceneObservation(w.Box, P, "Board", w.Box.Active, new[] { w.Box.Position[0] + w.Scene.Origin, w.Box.Position[1], w.Box.Position[2] },
            w.Box.Rotation, new string[0], new string[0], new string[0], "Fixed placement") };
        var inventory = new SceneInventory(w.Scene); inventory.Refresh(); var inspected = inventory.Pin(inventory.Entries.Single());
        Assert(w.Session.Placements.Edit(P, PlacementAt(112), null, inspected).Applied && w.Box.X == 12, "Bound edit applies");
        var mutations = w.Scene.MutationCalls; var outcome = w.Session.Placements.Edit(P, PlacementAt(130), null, inspected);
        Assert(!outcome.Applied && outcome.Error.Contains("Inspected target changed") && w.Box.X == 12 && w.Scene.MutationCalls == mutations
            && w.MapEditor.UndoGroups.Count == 1 && (double)w.ScenePatchFile["modifications"].First.First["placement"]["position"][0] == 112
            && !w.Session.Settings.Remove(P, inspected).Applied && !w.Session.Commits.Recheck(P, inspected).Applied && w.Box.X == 12, "Stale inspection refuses edit, remove, and recheck");
        try { inventory.Pin(inventory.Entries.Single()); throw new Exception("Stale inventory issued token"); } catch (InvalidOperationException) { }
        inventory.Refresh(); inspected = inventory.Pin(inventory.Entries.Single()); Assert(w.Session.Placements.Edit(P, PlacementAt(130), null, inspected).Applied && w.Box.X == 30, "Refreshed inspection applies");
        inventory.Refresh(); inspected = inventory.Pin(inventory.Entries.Single());
        var replacement = new Box(); mutations = w.Scene.MutationCalls; w.Scene.BeforeRead = () => w.Scene.Objects["p"] = new List<object> { replacement };
        outcome = w.Session.Placements.Edit(P, PlacementAt(150), null, inspected);
        Assert(!outcome.Applied && outcome.Error != null && w.Box.X == 30 && replacement.X == 0
            && w.Scene.MutationCalls == mutations && (double)w.ScenePatchFile["modifications"].First.First["placement"]["position"][0] == 130 && w.MapEditor.UndoGroups.Count == 2, "Replaced target rejected before mutation");
        w.Scene.Objects["p"] = new List<object> { w.Box }; Assert(w.Session.Placements.Edit(P, PlacementAt(150), null, inspected).Applied, "Pre-mutation rejection does not block");
        w.Scene.BeforeRead = () => w.Scene.Maps = new[] { "elsewhere" }; Assert(!w.Session.Placements.Edit(P, PlacementAt(170), null).Applied && w.Box.X == 50, "Map context guard holds");
        w.Scene.Maps = new[] { "map", "layer" }; w.MapEditor.Undo(); Assert(w.Box.X == 30 && w.Session.IncompleteOperation == null, "History replay passes guard");
        w.Scene.BeforeRead = () => w.Scene.Objects["p"] = new List<object> { replacement }; w.MapEditor.Undo();
        Assert(w.Box.X == 30 && replacement.X == 0 && w.Session.IncompleteOperation != null && w.MapEditor.IsDirty, "Replaced target during Undo is incomplete");
    }
    static void ExitIdentifiesOutstandingWork() {
        var w = NewWorld();
        Assert(w.Session.ExitWarning(w.MapEditor.NativeDirty) == null && w.Session.ReloadAdvisor.ExitPrompt(w.MapEditor.NativeDirty) == null, "Clean editor has no exit prompt");
        w.Session.Placements.Edit(P, PlacementAt(112), null); w.MapEditor.FailNative = true; w.MapEditor.Save();
        Assert(w.Session.ExitWarning(w.MapEditor.NativeDirty) != null && w.Session.ReloadAdvisor.ExitPrompt(w.MapEditor.NativeDirty) != null, "Partial Save leaves exit prompt active");
        w.MapEditor.FailNative = false; w.MapEditor.Save(); w.Session.Placements.Edit(P, PlacementAt(120), null);
        Assert(w.Session.ExitWarning(w.MapEditor.NativeDirty) != null && w.Session.ReloadAdvisor.ExitPrompt(w.MapEditor.NativeDirty) != null, "Outstanding work keeps exit prompt active");
    }
    static void NumericEditReachesWorldAndScenePatchFile() {
        var w = NewWorld(); Assert(w.Session.Blocked == null && !w.MapEditor.IsDirty, "Starts clean");
        var outcome = w.Session.Placements.Edit(P, PlacementAt(112), null); var item = (JObject)w.ScenePatchFile["modifications"].First.First;
        Assert(outcome.Applied && outcome.Error == null && w.Box.X == 12 && w.Box.Position[1] == 2 && w.Box.Position[2] == 3 && w.Box.Rotation.SequenceEqual(new[] { 0.0, 0.0, 0.0, 1.0 })
            && (int)w.ScenePatchFile["formatVersion"] == 1 && (string)w.ScenePatchFile["sourceMap"]["mapId"] == "layer" && (string)item["target"]["path"] == "p"
            && (string)item["placement"]["mode"] == "fixed" && (double)item["placement"]["position"][0] == 112 && (double)item["placement"]["rotation"][3] == 1, "Numeric edit updates world and canonical file");
        var replay = new Scene(); var fresh = new Box(); replay.Objects["p"] = new List<object> { fresh };
        Assert(new PatchEngine(replay).Apply(w.Session.ScenePatchFileText).Outcomes.Values.Single().Applied && fresh.X == 12, "Runtime applies saved file");
    }
    static void HelperMarkerFollowsPlacementPreviewAndIsNeverWritten() {
        var view = new ScreenRect(0, 0, 2560, 1440);
        const double near = .3, far = 20000;
        ClipPoint Camera(WorldPoint p) =>
            new ClipPoint(p.X * view.Height / view.Width, p.Y, (far + near) / (far - near) * p.Z - 2 * far * near / (far - near), p.Z);
        var eye = new WorldPoint(0, 0, 0);
        bool Near1(double a, double b) => Math.Abs(a - b) < .01;
        var w = NewWorld();
        w.Box.Position = new[] { 7.0, 2.0, 3.0 };
        w.Scene.Observations = () => new[] { new SceneObservation(w.Box, P, "board", w.Box.Active, w.Scene.Read(w.Box).Placement.Position,
            w.Box.Rotation, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), "placement") };
        var inventory = new SceneInventory(w.Scene); inventory.Refresh();
        HelperMarking Mark() => HelperMarkers.Mark(new WorldPoint(w.Box.Position[0], w.Box.Position[1], w.Box.Position[2] + 50), eye, Array.Empty<ObjectMarkingBox>(), Camera, view);
        double ScreenX(double x) => 1280 * (1 + x * .5625 / 53);
        Assert(Near1(Mark().Marker.Value.X, ScreenX(7)), "Helper marker starts at initial placement");
        var gesture = new PlacementGesture(w.Engine, w.Session, P, inventory.Pin(inventory.Entries[0]));
        Assert(gesture.Preview(PlacementAt(112)).Applied && Near1(Mark().Marker.Value.X, ScreenX(12)), "Helper marker follows preview");
        Assert(gesture.Complete().Applied && Near1(Mark().Marker.Value.X, ScreenX(12)), "Helper marker stays on complete");
        var modification = (JObject)w.ScenePatchFile["modifications"].First.First;
        Assert(modification.Properties().All(p => p.Name == "target" || p.Name == "placement" || p.Name == "dependsOn")
            && w.Session.ScenePatchFileText.IndexOf("helper", StringComparison.OrdinalIgnoreCase) < 0, "Helper marker is never written to scene patch file");
        w.MapEditor.Undo(); Assert(Near1(Mark().Marker.Value.X, ScreenX(7)), "Helper marker returns on Undo");
        w.MapEditor.Redo(); Assert(Near1(Mark().Marker.Value.X, ScreenX(12)), "Helper marker moves on Redo");
    }
}
