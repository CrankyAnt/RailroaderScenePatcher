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

static class PatchEditingTests
{
    static readonly TargetIdentity P = new TargetIdentity("s", "p", "c"),
        Q = new TargetIdentity("s", "q", "c");
    static readonly double[] Identity =  { 0.0, 0.0, 0.0, 1.0 },
        HalfTurn =  { 0.0, 1.0, 0.0, 0.0 },
        ZeroRotation =  { 0.0, 0.0, 0.0, 0.0 };
    static readonly double[] WithinTolerance =  { 7.0002, 8, 9 },
        BeyondTolerance =  { 7.002, 8, 9 },
        NotANumber =  { 1.0, 2.0, Double.NaN },
        Valid =  { 1.0, 2.0, 3.0 };
    static readonly double[] Origin123 =  { 1.0, 2, 3 },
        HalfMillimetre =  { 1.0005, 2, 3 },
        PastHalfMillimetre =  { 1.0006, 2, 3 },
        OneValue =  { 1.0 };
    static readonly double[] TurnedX =  { 0.0, 1, 0, 0 },
        TurnedXNegated =  { 0.0, -1, 0, 0 },
        TurnedXSlightly =  { 0.0, 0.9999, 0, 0.01414 };
    static readonly string[] UpperLayerOverBushnell =  { "other/upper-layer", "rr/bushnell-whittier" },
        StationPatch =  { "author/station-patch" };
    static readonly int[] FirstTwoPauses =  { 50, 100 },
        AllFourPauses =  { 50, 100, 150, 200 };

    static Placement PlacementAt(double x, double y = 2, double z = 3) => new Placement(new[] { x, y, z }, Identity);

    static JToken Modifications(JObject file) => NotNull(file["modifications"]);

    static JToken Modification(JObject file, string id) => NotNull(Modifications(file)[id]);

    static JToken FirstModification(JObject file) => NotNull(NotNull(Modifications(file).First).First);

    static double PositionX(JToken modification) =>
        (double)NotNull(NotNull(NotNull(modification["placement"])["position"])[0]);

    static string? MapId(JObject file) => (string?)NotNull(file["sourceMap"])["mapId"];

    static JToken RequiredOf(JObject info) => NotNull(NotNull(info["dependencies"])["required"]);

    static string Mod(string id, string path, string body) =>
        "\""
        + id
        + "\":{\"target\":{\"scene\":\"s\",\"path\":\""
        + path
        + "\",\"component\":\"c\"},"
        + body
        + ",\"dependsOn\":[]}";

    static string Fixed(double x) =>
        "\"placement\":{\"mode\":\"fixed\",\"position\":["
        + x.ToString(System.Globalization.CultureInfo.InvariantCulture)
        + ",2,3],\"rotation\":[0,0,0,1]}";

    static EditSessionWorld NewWorld(
        string? patch = null,
        string? info = null,
        IStorage? files = null,
        string[]? maps = null,
        string[]? mapPatches = null,
        string scenePatchFileKey = ""
    ) => new EditSessionWorld(patch, info, files, maps, mapPatches, scenePatchFileKey);

    static string?[] Required(EditSessionWorld w) =>
        RequiredOf(JObject.Parse(w.Store.Info)).Select(x => (string?)x).ToArray();

    static readonly string[] NoLayers =  { "author/own-map" },
        OneLayer =  { "author/own-map", "rr/bushnell-whittier" },
        TwoLayers =  { "author/own-map", "other/upper-layer", "rr/bushnell-whittier" };

    internal static void Run()
    {
        NumericEditReachesWorldAndScenePatchFile();
        ActivityFollowsTheSameRoute();
        UndoAndRedoAreOneCoherentChange();
        SeveralObjectsChangeInOneStep();
        ARefusalForOneObjectChangesNone();
        SeveralObjectsMoveTheSameDistanceInOneStep();
        ARefusedMoveOfOneObjectMovesNone();
        MixedHistoryKeepsSavedIdentity();
        RemovalRecomputesUnderlyingState();
        SaveWritesEveryParticipant();
        PartialWritesStayIdentifiedAndRetryable();
        InterruptedFileWritesKeepThePreviousFile();
        AnUnrecordedOwnSaveIsLoggedAndAnnouncedAgain();
        AnUnrecordedOwnSaveStaysTheEditorsOwn();
        AnInfoWriteIsAnnouncedAndCannotFailTheSave();
        ReplacementIsRetriedOnlyWhileTheFileIsHeld();
        DependencyMinimumRisesOnlyWhenRequired();
        PruningAndHistoryErrorsStayTruthful();
        FailedEditsRestoreAndGuardRetry();
        UnexpectedWriteFailuresRestoreFromTheCapturedState();
        UnknownContentAndProtectedScenePatchFilesSurvive();
        ExitIdentifiesOutstandingWork();
        InspectedEditsBindToTheirObservation();
        EqualValuesAreNotStored();
        NewScenePatchFilesNameTheBottomMapLayer();
        CopyIdNamesTheScenePatchFilesSceneTargetMap();
        ExistingSceneTargetMapsAreKept();
        AScenePatchFileNamingAMapPatchIsRefusedInTheEditor();
        RefusedSaveWritesNothing();
        DependencyRefusalsComeBeforeTheClickWrites();
        SaveWritesTheScenePatchFileOnlyWhenItsContentChanged();
        SeveralModificationsBlockEveryEditOfAnyObject();
        PlacementPreviewNeverWritesAHelperMarker();
    }

    static void SeveralModificationsBlockEveryEditOfAnyObject()
    {
        var w = NewWorld(
            Doc(
                Mod("move-p", "p", Fixed(112))
                    + ","
                    + Mod("move-p-again", "p", Fixed(120))
                    + ","
                    + Mod("move-q", "q", Fixed(5))
            )
        );
        var text = w.Store.Patch;
        Assert(
            w.Session.SeveralModificationsBlock(P) == PatchEditingSession.SeveralModifications
                && w.Session.SeveralModificationsBlock(Q) == null,
            "Multi-entry object blocked"
        );
        foreach (var outcome in new[] { w.Session.Remove(P), w.Session.Edit(P, PlacementAt(130), null) })
            Assert(
                !outcome.Applied && NotNull(outcome.Error).Contains(PatchEditingSession.SeveralModifications),
                "Controls refuse with shared reason"
            );
        Assert(w.Store.Patch == text, "Refusals leave file unchanged");
    }

    static void RefusedSaveWritesNothing()
    {
        var w = NewWorld(Doc(Mod("move-p", "p", Fixed(112))));
        w.MapEditor.NativeEdit(1);
        w.Session.Edit(P, PlacementAt(120), null);
        var external = Doc(Mod("move-p", "p", Fixed(150)));
        foreach (var bad in new[] { external, "{ not json" })
        {
            w.Store.Patch = bad;
            Assert(
                w.MapEditor.ClickSave() != null
                    && w.MapEditor.TerrainWrites == 0
                    && w.MapEditor.NativeWrites == 0
                    && w.MapEditor.Alerts == 0
                    && w.Store.Patch == bad
                    && w.Store.InfoWrites == 0
                    && w.MapEditor.IsDirty,
                "Refused Save writes nothing"
            );
        }
        w.Store.Patch = external;
        w.Session.CheckFileVersion();
        Assert(
            w.Session.KeepEditorVersion(w.Session.ObservedVersion).Applied
                && w.MapEditor.ClickSave() == null
                && w.MapEditor.TerrainWrites == 1
                && w.MapEditor.NativeWrites == 1
                && !w.MapEditor.IsDirty
                && PositionX(Modification(w.Saved, "move-p")) == 120,
            "After choice, Save writes all"
        );
        Assert(
            NewWorld(Doc(Mod("move-p", "p", Fixed(112)))).Session.CheckBeforeSave().Allowed,
            "Clean world has no refusal"
        );
        var none = NewWorld();
        none.MapEditor.NativeEdit(1);
        Assert(
            none.MapEditor.ClickSave() == null && none.MapEditor.NativeWrites == 1,
            "Native-only editor saves natively"
        );
    }

    static void DependencyRefusalsComeBeforeTheClickWrites()
    {
        string Info(string deps) =>
            "{\"identifier\":\"author/pack\",\"version\":\"1.0.0\",\"dependencies\":" + deps + "}";
        foreach (
            var info in new[]
            {
                Info("{\"required\":[\"rr/game >=0.6.3\",\"crankyant/scene-patcher <0.1.0\"]}"),
                "{ not json",
                Info("{\"required\":[\"crankyant/scene-patcher >=0.1.0\",\"crankyant/scene-patcher >=0.2.0\"]}"),
                Info("[]"),
            }
        )
        {
            var w = NewWorld(Doc(Mod("move-p", "p", Fixed(112))), info: info);
            w.MapEditor.NativeEdit(1);
            w.Session.Edit(P, PlacementAt(120), null);
            var refusal = w.MapEditor.ClickSave();
            Assert(
                refusal != null
                    && w.MapEditor.TerrainWrites == 0
                    && w.MapEditor.NativeWrites == 0
                    && w.MapEditor.Alerts == 0
                    && w.Store.InfoWrites == 0
                    && w.Store.PatchWrites == 0
                    && w.Store.Info == info
                    && w.MapEditor.IsDirty,
                "Dependency refusal precedes writes"
            );
        }
        var missing = NewWorld(info: Info("{\"required\":[\"rr/game >=0.6.3\"]}"));
        Assert(
            missing.Session.Edit(P, PlacementAt(120), null).Applied
                && missing.Session.CheckBeforeSave().Allowed
                && missing.MapEditor.ClickSave() == null
                && missing.Store.InfoWrites == 1,
            "Missing dependency added on Save"
        );
        var none = NewWorld(info: "{ not json");
        none.MapEditor.NativeEdit(1);
        Assert(
            none.MapEditor.ClickSave() == null && none.MapEditor.NativeWrites == 1,
            "Without modifications Info.json is unread"
        );
    }

    static void SaveWritesTheScenePatchFileOnlyWhenItsContentChanged()
    {
        var text = Doc(Mod("move-p", "p", Fixed(112)) + "," + Mod("move-q", "q", Fixed(160)));
        var w = NewWorld(text);
        Assert(
            !w.MapEditor.IsDirty
                && w.MapEditor.ClickSave() == null
                && w.Store.PatchWrites == 0
                && w.Store.InfoWrites == 0
                && w.Store.Patch == text,
            "Unchanged patch skipped"
        );
        w.MapEditor.NativeEdit(1);
        Assert(
            w.MapEditor.ClickSave() == null && w.MapEditor.NativeWrites == 2 && w.Store.PatchWrites == 0,
            "Native-only Save skips patch"
        );
        w.Session.Edit(P, PlacementAt(130), null);
        w.MapEditor.Undo();
        Assert(
            !w.MapEditor.IsDirty && w.MapEditor.ClickSave() == null && w.Store.PatchWrites == 0,
            "Edit + Undo skips patch"
        );
        var spaced = JObject.Parse(text).ToString(Newtonsoft.Json.Formatting.Indented);
        var reordered = NewWorld(spaced);
        Assert(
            reordered.MapEditor.ClickSave() == null
                && reordered.Store.PatchWrites == 0
                && reordered.Store.Patch == spaced,
            "Spacing difference skips patch"
        );
        w.Session.Edit(P, PlacementAt(140), null);
        Assert(
            w.MapEditor.IsDirty
                && w.MapEditor.ClickSave() == null
                && w.Store.PatchWrites == 1
                && PositionX(Modification(w.Saved, "move-p")) == 140
                && w.MapEditor.ClickSave() == null
                && w.Store.PatchWrites == 1,
            "Changed content writes once"
        );
    }

    static void NewScenePatchFilesNameTheBottomMapLayer()
    {
        foreach (
            var (maps, expected) in new[]
            {
                (NoLayers, "author/own-map"),
                (OneLayer, "rr/bushnell-whittier"),
                (TwoLayers, "rr/bushnell-whittier"),
            }
        )
        {
            var w = NewWorld(maps: maps);
            Assert(
                w.Session.Blocked == null
                    && MapId(w.ScenePatchFile) == expected
                    && w.Session.Edit(P, PlacementAt(112), null).Applied
                    && w.MapEditor.Save() == null
                    && MapId(w.Saved) == expected,
                "New file writes " + expected
            );
            var reopened = NewWorld(w.Store.Patch, w.Store.Info, maps: maps);
            Assert(
                reopened.Session.Blocked == null && reopened.Box.X == 12 && !reopened.MapEditor.IsDirty,
                "Saved file reopens cleanly"
            );
        }
        Assert(
            MapId(NewWorld(maps: UpperLayerOverBushnell).ScenePatchFile) == "rr/bushnell-whittier",
            "Editing layer names bottom layer"
        );
    }

    static void CopyIdNamesTheScenePatchFilesSceneTargetMap()
    {
        var entry = new SceneObservation(
            new Box(),
            P,
            FamilyId.LocationSign,
            true,
            new[] { 112.0, 2, 3 },
            new[] { 0.0, 0, 0, 1 },
            Array.Empty<ObservedBinding>(),
            Array.Empty<string>(),
            Array.Empty<string>(),
            "Fixed placement"
        );
        foreach (var (maps, expected) in new[] { (NoLayers, "author/own-map"), (TwoLayers, "rr/bushnell-whittier") })
        {
            var copied = JObject.Parse(NewWorld(maps: maps).Session.CopyId(entry));
            Assert(
                MapId(copied) == expected
                    && (string?)NotNull(copied["target"])["path"] == "p"
                    && PositionX(copied) == 112,
                "Copy ID names " + expected
            );
        }
        var existing = NewWorld(
            Doc(Mod("move-p", "p", Fixed(112))).Replace("\"mapId\":\"map\"", "\"mapId\":\"author/own-map\""),
            maps: TwoLayers
        );
        Assert(
            existing.Session.Blocked == null
                && MapId(JObject.Parse(existing.Session.CopyId(entry))) == "author/own-map"
                && MapId(JObject.Parse(PatchEditingSession.CopyId(TwoLayers, entry))) == "rr/bushnell-whittier"
                && NewWorld(maps: TwoLayers).Session.CopyIdRefusal == null
                && existing.Session.CopyIdRefusal == null,
            "Copy ID resolves mapId"
        );
        foreach (
            var text in new[]
            {
                "{broken",
                "{\"formatVersion\":1,\"sourceMap\":{},\"modifications\":{}}",
                "{\"formatVersion\":1,\"sourceMap\":{\"mapId\":3},\"modifications\":{}}",
            }
        )
        {
            var blocked = NewWorld(text, maps: TwoLayers);
            Assert(
                blocked.Session.Blocked != null && blocked.Session.CopyIdRefusal == blocked.Session.Blocked,
                "Blocked file refuses Copy ID"
            );
            try
            {
                blocked.Session.CopyId(entry);
                throw new TestFailureException("CopyId did not throw");
            }
            catch (InvalidOperationException e)
            {
                Assert(e.Message == blocked.Session.Blocked, "Copy ID throws session refusal");
            }
        }
    }

    static bool MapPatchRefusal(string? message) =>
        message != null
        && message.Contains("author/station-patch")
        && !message.StartsWith(SceneTargetMapCheck.Mismatch, StringComparison.Ordinal);

    static void AScenePatchFileNamingAMapPatchIsRefusedInTheEditor()
    {
        var maps = new[] { "author/station-patch", "rr/bushnell-whittier" };
        EditSessionWorld InPatch(string? patch) => NewWorld(patch, maps: maps, mapPatches: StationPatch);
        var naming = Doc(Mod("move-p", "p", Fixed(112)))
            .Replace("\"mapId\":\"map\"", "\"mapId\":\"author/station-patch\"");
        var refused = InPatch(naming);
        Assert(
            MapPatchRefusal(refused.Session.Blocked)
                && refused.Session.SeveralModificationsBlock(P) == null
                && refused.Box.X == -93
                && !refused.Session.Edit(P, PlacementAt(130), null).Applied
                && refused.Store.PatchWrites == 0,
            "Map patch file refused"
        );
        var engine = new PatchEngine(refused.Scene).Apply(naming, "author/pack");
        var diagnosis = refused.Session.ScenePatchFileDiagnostics.Single(d => d.Path == "sourceMap.mapId");
        Assert(
            engine.Error != null
                && MapPatchRefusal(engine.Error)
                && engine.MapEditorOnly
                && diagnosis.Expected == null
                && MapPatchRefusal(diagnosis.Message)
                && diagnosis.Message.Contains("rr/bushnell-whittier"),
            "Engine and diagnosis flag map patch"
        );
        var accepted = InPatch(
            Doc(Mod("move-p", "p", Fixed(112))).Replace("\"mapId\":\"map\"", "\"mapId\":\"rr/bushnell-whittier\"")
        );
        Assert(
            accepted.Session.Blocked == null
                && accepted.Box.X == 12
                && accepted.Session.Edit(P, PlacementAt(130), null).Applied
                && accepted.MapEditor.Save() == null
                && MapId(accepted.Saved) == "rr/bushnell-whittier",
            "Bottom layer accepted"
        );
        var other = InPatch(
            Doc(Mod("move-p", "p", Fixed(112))).Replace("\"mapId\":\"map\"", "\"mapId\":\"other/map\"")
        );
        var otherHint = NotNull(
            other.Session.ScenePatchFileDiagnostics.Single(d => d.Path == "sourceMap.mapId").Expected
        );
        Assert(
            NotNull(other.Session.Blocked).StartsWith(SceneTargetMapCheck.Mismatch, StringComparison.Ordinal)
                && otherHint.Contains("rr/bushnell-whittier")
                && !otherHint.Contains("author/station-patch"),
            "Known maps exclude map patches"
        );
        var caps = new SceneCapabilities(() => maps) { MapPatches = () => new[] { "author/station-patch" } };
        Assert(
            caps.MapPatchIds.SequenceEqual(StationPatch)
                && MapPatchRefusal(SceneTargetMapCheck.Problem(caps, "author/station-patch"))
                && SceneTargetMapCheck.Problem(caps, "rr/bushnell-whittier") == null,
            "SceneCapabilities enforces map patch check"
        );
        var throughEngine = new PatchEngine(caps).Apply(naming, "author/pack");
        Assert(
            throughEngine.Error != null && MapPatchRefusal(throughEngine.Error) && throughEngine.MapEditorOnly,
            "Engine over SceneCapabilities refuses map patch"
        );
        var withoutHost = new SceneCapabilities(() => maps);
        Assert(
            !withoutHost.MapPatchIds.Any() && SceneTargetMapCheck.Problem(withoutHost, "author/station-patch") == null,
            "Without host list no map patch is known"
        );
        var fresh = InPatch(null);
        Assert(
            fresh.Session.Blocked == null
                && fresh.Session.Edit(P, PlacementAt(112), null).Applied
                && fresh.MapEditor.Save() == null
                && MapId(fresh.Saved) == "rr/bushnell-whittier",
            "New file in map patch names bottom layer"
        );
    }

    static void ExistingSceneTargetMapsAreKept()
    {
        foreach (
            var (maps, named) in new[]
            {
                (TwoLayers, "author/own-map"),
                (TwoLayers, "other/upper-layer"),
                (TwoLayers, "rr/bushnell-whittier"),
                (NoLayers, "author/own-map"),
            }
        )
        {
            var w = NewWorld(
                Doc(Mod("move-p", "p", Fixed(112))).Replace("\"mapId\":\"map\"", "\"mapId\":\"" + named + "\""),
                maps: maps
            );
            Assert(
                w.Session.Blocked == null
                    && MapId(w.ScenePatchFile) == named
                    && w.Session.Edit(P, PlacementAt(130), null).Applied
                    && MapId(w.ScenePatchFile) == named
                    && w.MapEditor.Save() == null
                    && MapId(w.Saved) == named,
                "Edit and Save keep " + named
            );
            var reread = NewWorld(w.Store.Patch, w.Store.Info, maps: maps);
            Assert(
                reread.Session.Blocked == null && MapId(reread.ScenePatchFile) == named && reread.Box.X == 30,
                "Reread keeps " + named
            );
        }
        var written = NewWorld(
            Doc(Mod("move-p", "p", Fixed(112))).Replace("\"mapId\":\"map\"", "\"mapId\":\"rr/bushnell-whittier\""),
            maps: OneLayer
        );
        written.Session.Edit(P, PlacementAt(130), null);
        written.MapEditor.Save();
        var before = written.Store.Patch;
        var layered = NewWorld(before, written.Store.Info, maps: OneLayer);
        Assert(
            layered.Session.Blocked == null
                && layered.Session.Edit(P, PlacementAt(150), null).Applied
                && layered.MapEditor.Save() == null
                && layered.Session.Edit(P, PlacementAt(130), null).Applied
                && layered.MapEditor.Save() == null
                && layered.Store.Patch == before,
            "Layer round-trip keeps exact text"
        );
        var readBack = NewWorld(layered.Store.Patch, layered.Store.Info, maps: OneLayer);
        Assert(
            readBack.Session.Blocked == null && readBack.Session.ScenePatchFileText == before && readBack.Box.X == 30,
            "Layer file reads back unchanged"
        );
    }

    static void EqualValuesAreNotStored()
    {
        var w = NewWorld();
        var enable = w.Session.Edit(P, null, true);
        Assert(
            enable.Applied
                && enable.Unchanged
                && !enable.Reverted
                && !Modifications(w.ScenePatchFile).Any()
                && !w.MapEditor.CanUndo
                && !w.Session.IsChanged(P),
            "Underlying equal stores nothing"
        );
        Assert(w.Session.Edit(P, null, false).Applied && !w.Box.Active && w.Session.IsChanged(P), "Disable stored");
        var groups = w.MapEditor.UndoGroups.Count;
        var again = w.Session.Edit(P, null, false);
        Assert(
            again.Applied && again.Unchanged && w.MapEditor.UndoGroups.Count == groups,
            "Repeated equal stores nothing"
        );
        var back = w.Session.Edit(P, null, true);
        Assert(
            back.Applied
                && back.Reverted
                && !back.Unchanged
                && w.Box.Active
                && !Modifications(w.ScenePatchFile).Any()
                && !w.Session.IsChanged(P)
                && w.MapEditor.UndoGroups.Count == groups + 1,
            "Revert removes modification"
        );
        w.MapEditor.Undo();
        Assert(!w.Box.Active && w.Session.IsChanged(P), "Undo restores disable");
        w.MapEditor.Redo();
        Assert(w.Box.Active && !w.Session.IsChanged(P), "Redo reverts again");

        Assert(
            w.Session.Edit(P, PlacementAt(112), null).Applied && w.Session.Edit(P, null, false).Applied,
            "Placement and disable"
        );
        var kept = w.Session.Edit(P, null, true);
        var item = NotNull((JObject?)FirstModification(w.ScenePatchFile));
        Assert(
            kept.Reverted && item["active"] == null && item["placement"] != null && w.Box.Active && w.Box.X == 12,
            "Reverting one setting keeps the other"
        );
        var returned = w.Session.Edit(P, new Placement(WithinTolerance, HalfTurn), null);
        Assert(
            returned.Applied
                && returned.Reverted
                && !Modifications(w.ScenePatchFile).Any()
                && Math.Abs(w.Box.X + 93) < .001,
            "Placement within tolerance reverts"
        );
        var moved = w.Session.Edit(P, new Placement(BeyondTolerance, HalfTurn), null);
        Assert(moved.Applied && !moved.Reverted && Modifications(w.ScenePatchFile).Count() == 1, "2mm change stored");

        Assert(
            PatchEditingSession.SameRotation(TurnedX, TurnedXNegated)
                && !PatchEditingSession.SameRotation(TurnedX, TurnedXSlightly)
                && PatchEditingSession.SamePosition(Origin123, HalfMillimetre)
                && !PatchEditingSession.SamePosition(Origin123, PastHalfMillimetre)
                && !PatchEditingSession.SamePosition(OneValue, null),
            "Tolerances"
        );

        var hand = NewWorld(Doc(Mod("m", "p", "\"active\":true")));
        Assert(
            hand.Session.IsChanged(P)
                && hand.Box.Active
                && hand.Session.Edit(P, PlacementAt(112), null).Applied
                && (bool)NotNull(FirstModification(hand.ScenePatchFile)["active"])
                && hand.Session.Edit(P, null, true).Unchanged
                && (bool)NotNull(FirstModification(hand.ScenePatchFile)["active"]),
            "Hand-written equal value kept"
        );
    }

    static void ActivityFollowsTheSameRoute()
    {
        var w = NewWorld();
        Assert(
            w.Session.Edit(P, null, false).Applied && !w.Box.Active && w.Box.X == -93,
            "Disable applies without moving"
        );
        var item = NotNull((JObject?)FirstModification(w.ScenePatchFile));
        Assert(
            NotNull(item["active"]).Type == JTokenType.Boolean
                && !(bool)NotNull(item["active"])
                && item["placement"] == null,
            "Activity-only change stored"
        );
        var replay = new Scene();
        var fresh = new Box();
        replay.Objects["p"] = new List<object> { fresh };
        var engine = new PatchEngine(replay);
        Assert(
            engine.Apply(NotNull(w.Session.ScenePatchFileText)).Outcomes.Values.Single().Applied && !fresh.Active,
            "Runtime applies disable"
        );
        fresh.Active = true;
        Assert(
            engine.Apply(NotNull(w.Session.ScenePatchFileText)).Outcomes.Values.Single().Applied && !fresh.Active,
            "Reapply keeps disable"
        );
        w.MapEditor.Undo();
        Assert(w.Box.Active && !Modifications(w.ScenePatchFile).Any(), "Undo restores activity");
        w.MapEditor.Redo();
        Assert(
            !w.Box.Active
                && w.Session.Edit(P, PlacementAt(112), null).Applied
                && !w.Box.Active
                && w.Box.X == 12
                && Modifications(w.ScenePatchFile).Count() == 1,
            "Redo and placement combine"
        );
        Assert(
            w.MapEditor.Save() == null && !w.MapEditor.IsDirty && !(bool)NotNull(FirstModification(w.Saved)["active"]),
            "Save persists activity"
        );
        foreach (var value in new[] { "\"no\"", "1" })
        {
            var target = new Scene();
            var off = new Box { Active = false };
            target.Objects["p"] = new List<object> { off };
            var rejected = new PatchEngine(target).Apply(Doc(Mod("a", "p", "\"active\":" + value))).Outcomes["a"];
            Assert(
                !rejected.Applied
                    && rejected.Cause == FailureCause.InvalidDefinition
                    && !off.Active
                    && target.MutationCalls == 0,
                "Non-boolean activity rejected"
            );
        }
    }

    static void UndoAndRedoAreOneCoherentChange()
    {
        var w = NewWorld();
        w.Session.Edit(P, PlacementAt(112), false);
        Assert(w.MapEditor.UndoGroups.Count == 1 && w.MapEditor.IsDirty, "One edit is one undo group");
        w.MapEditor.Undo();
        Assert(w.AtUnderlying && !Modifications(w.ScenePatchFile).Any() && !w.MapEditor.IsDirty, "Undo reverts all");
        w.MapEditor.Redo();
        Assert(
            w.Box.X == 12 && !w.Box.Active && Modifications(w.ScenePatchFile).Count() == 1 && w.MapEditor.IsDirty,
            "Redo reapplies"
        );
        w.Session.Edit(P, PlacementAt(140), null);
        w.MapEditor.Undo();
        Assert(
            w.Box.X == 12 && PositionX(FirstModification(w.ScenePatchFile)) == 112,
            "Second undo returns to first edit"
        );
        w.Scene.Origin = 110;
        w.MapEditor.Redo();
        Assert(w.Box.X == 30, "Redo uses current origin");
        w.Scene.Origin = 100;
    }

    static readonly (TargetIdentity Target, InspectedTarget? Inspected)[] Both = { (P, null), (Q, null) };

    static void SeveralObjectsChangeInOneStep()
    {
        var w = NewWorld(Doc(Mod("kept", "q", "\"active\":false")));
        var original = NotNull(w.Session.ScenePatchFileText);
        Assert(
            w.Session.SetActivity(Both, false).Applied
                && !w.Box.Active
                && !w.Other.Active
                && Modifications(w.ScenePatchFile).Count() == 2
                && w.MapEditor.UndoGroups.Count == 1,
            "Disabling several objects is one Undo step"
        );
        var disabled = NotNull(w.Session.ScenePatchFileText);
        Assert(
            w.Session.SetActivity(Both, true).Applied
                && w.Box.Active
                && w.Other.Active
                && !Modifications(w.ScenePatchFile).Any()
                && w.MapEditor.UndoGroups.Count == 2,
            "Enabling several objects is one Undo step"
        );
        w.MapEditor.Undo();
        Assert(
            !w.Box.Active && !w.Other.Active && w.Session.ScenePatchFileText == disabled,
            "Undo disables all of them again"
        );
        w.MapEditor.Undo();
        Assert(
            w.Box.Active && !w.Other.Active && w.Session.ScenePatchFileText == original,
            "Undo returns each object to its own earlier state"
        );
        w.MapEditor.Redo();
        Assert(
            !w.Box.Active && !w.Other.Active && w.Session.ScenePatchFileText == disabled,
            "Redo disables all of them"
        );
    }

    static void ARefusalForOneObjectChangesNone()
    {
        var w = NewWorld();
        w.Session.Edit(P, PlacementAt(112), null);
        w.MapEditor.Undo();
        var text = w.Session.ScenePatchFileText;
        w.Scene.Objects.Remove("q");
        var outcome = w.Session.SetActivity(Both, false);
        Assert(
            !outcome.Applied && outcome.Error != null && ReferenceEquals(outcome.Target, Q),
            "The refusal names the object that caused it"
        );
        Assert(
            w.AtUnderlying
                && w.Session.ScenePatchFileText == text
                && w.MapEditor.UndoGroups.Count == 0
                && w.MapEditor.RedoGroups.Count == 1,
            "No object, file content or history step changes"
        );
    }

    static (EditSessionWorld World, (TargetIdentity Target, InspectedTarget Inspected)[] Objects) TwoToMove(
        string? patch = null
    )
    {
        var w = NewWorld(patch);
        SceneObservation Of(Box box, TargetIdentity target) =>
            new(
                box,
                target,
                FamilyId.LocationSign,
                box.Active,
                NotNull(w.Scene.Read(box).Placement).Position,
                box.Rotation,
                Array.Empty<ObservedBinding>(),
                Array.Empty<string>(),
                Array.Empty<string>(),
                "placement"
            );
        w.Scene.Observations = () => new[] { Of(w.Box, P), Of(w.Other, Q) };
        var inventory = new SceneInventory(w.Scene);
        inventory.Refresh();
        return (w, inventory.Entries.Select(entry => (entry.Identity, inventory.Pin(entry))).ToArray());
    }

    static void SeveralObjectsMoveTheSameDistanceInOneStep()
    {
        var (w, objects) = TwoToMove();
        ModFeature yard = new("yard"),
            depot = new("depot");
        Assert(
            w.Session.AddModFeature(Q, yard).Applied
                && w.Session.AddModFeature(Q, depot).Applied
                && w.Session.ChooseModFeatures(Q, new[] { depot }).Applied,
            "One object goes with two mod features and is shown for one"
        );
        var steps = w.MapEditor.UndoGroups.Count;
        var gesture = new PlacementGesture(w.Engine, w.Session, objects);
        foreach (var distance in new[] { 3.0, 5 })
            Assert(
                gesture.Preview(start => GizmoDrag.Moved(start, new[] { distance, 0, 2 })).Applied
                    && w.Box.X == -93 + distance
                    && w.Other.X == -50 + distance
                    && w.MapEditor.UndoGroups.Count == steps,
                "The preview shifts both objects"
            );
        Assert(
            gesture.Complete().Applied
                && w.Box.X == -88
                && w.Box.Position[2] == 11
                && w.Other.X == -45
                && w.Other.Position[2] == 2
                && w.MapEditor.UndoGroups.Count == steps + 1
                && w.Session.ModFeaturesOf(P).Variants.Count == 0
                && w.Session.ModFeaturesOf(Q).Variants.Count == 2,
            "One step moves both objects the same distance, and each keeps its own mod features"
        );
        Assert(
            w.Session.ChooseModFeatures(Q, new[] { yard }).Applied
                && w.Other.X == -50
                && w.Session.ChooseModFeatures(Q, new[] { depot }).Applied
                && w.Other.X == -45,
            "Only the shown variant moved"
        );
        w.MapEditor.Undo();
        Assert(
            w.AtUnderlying && w.Other.X == -50 && Modifications(w.ScenePatchFile).Count() == 1,
            "One Undo returns both objects"
        );
    }

    static void ARefusedMoveOfOneObjectMovesNone()
    {
        var twice = Doc(Mod("first", "q", "\"active\":true"), Mod("second", "q", "\"active\":true"));
        var (w, objects) = TwoToMove(twice);
        var text = w.Session.ScenePatchFileText;
        var refused = w.Session.EditPlacements(
            objects.Select(item => (item.Target, PlacementAt(112), item.Inspected)).ToArray()
        );
        Assert(
            !refused.Applied
                && ReferenceEquals(refused.Target, objects[1].Target)
                && w.AtUnderlying
                && w.Other.X == -50
                && w.Session.ScenePatchFileText == text
                && w.MapEditor.UndoGroups.Count == 0,
            "A refused edit moves no object and names the one that caused it"
        );

        (w, objects) = TwoToMove();
        var gesture = new PlacementGesture(w.Engine, w.Session, objects);
        Assert(gesture.Preview(start => GizmoDrag.Moved(start, new[] { 5.0, 0, 0 })).Applied, "Drag starts");
        w.Other.X = 7;
        var stopped = gesture.Preview(start => GizmoDrag.Moved(start, new[] { 6.0, 0, 0 }));
        Assert(
            !stopped.Applied
                && ReferenceEquals(stopped.Target, objects[1].Target)
                && w.AtUnderlying
                && w.Other.X == 7
                && w.MapEditor.UndoGroups.Count == 0,
            "A drag that is refused for one object returns the others and keeps the change made to it elsewhere"
        );
    }

    static void MixedHistoryKeepsSavedIdentity()
    {
        var w = NewWorld();
        w.MapEditor.NativeEdit(1);
        w.Session.Edit(P, PlacementAt(112), null);
        w.MapEditor.NativeEdit(2);
        Assert(w.MapEditor.Save() == null && !w.MapEditor.IsDirty, "Save of mixed edits cleans");
        w.MapEditor.Undo();
        w.MapEditor.Undo();
        Assert(
            w.AtUnderlying && w.MapEditor.NativeValue == 1 && w.MapEditor.IsDirty,
            "Undo crosses native and patcher"
        );
        w.MapEditor.Redo();
        w.MapEditor.Redo();
        Assert(w.Box.X == 12 && w.MapEditor.NativeValue == 2 && !w.MapEditor.IsDirty, "Redo back to saved cleans");
        w.MapEditor.Undo();
        w.MapEditor.NativeEdit(7);
        Assert(
            !w.MapEditor.NativeDirty
                && w.MapEditor.IsDirty
                && !w.MapEditor.CanRedo
                && w.Session.Outstanding(w.MapEditor.NativeDirty).SequenceEqual(new[] { SaveItem.MapData }),
            "Branched native stays dirty"
        );
        w.MapEditor.Undo();
        w.Session.Edit(P, PlacementAt(150), null);
        Assert(
            !w.MapEditor.NativeDirty
                && w.MapEditor.IsDirty
                && w.Session.Outstanding(false).Contains(SaveItem.PatchFile)
                && w.MapEditor.Save() == null
                && !w.MapEditor.IsDirty
                && PositionX(FirstModification(w.Saved)) == 150,
            "Saving branch records new identity"
        );
    }

    static void RemovalRecomputesUnderlyingState()
    {
        var w = NewWorld(
            DocWith(
                Mod("move-p", "p", Fixed(112)) + "," + Mod("move-q", "q", Fixed(160)),
                "\"future\":{\"keep\":true},"
            )
        );
        Assert(w.Box.X == 12 && w.Other.X == 60 && !w.MapEditor.IsDirty, "Loaded file is clean");
        w.Session.Edit(Q, PlacementAt(170), null);
        w.Session.Edit(P, PlacementAt(130), null);
        Assert(
            w.Session.Remove(P).Applied
                && w.AtUnderlying
                && w.Other.X == 70
                && Modifications(w.ScenePatchFile).Count() == 1
                && Modifications(w.ScenePatchFile)["move-q"] != null
                && (bool)NotNull(NotNull(w.ScenePatchFile["future"])["keep"]),
            "Removal restores underlying state"
        );
        w.MapEditor.Undo();
        Assert(
            w.Box.X == 30
                && Modifications(w.ScenePatchFile).Count() == 2
                && PositionX(Modification(w.ScenePatchFile, "move-p")) == 130,
            "Undo restores removed entry"
        );
        w.MapEditor.Redo();
        Assert(
            w.AtUnderlying
                && w.MapEditor.Save() == null
                && Modifications(w.Saved).Count() == 1
                && !w.Session.Remove(P).Applied,
            "Saved removal persists"
        );
        var two = NewWorld(Doc(Mod("pose", "p", Fixed(112)) + "," + Mod("off", "p", "\"active\":false")));
        Assert(
            two.Box.X == 12 && !two.Box.Active && !two.Session.Remove(P).Applied && two.Box.X == 12,
            "Multiple manual entries block removal"
        );
    }

    static void SaveWritesEveryParticipant()
    {
        var w = NewWorld();
        w.MapEditor.NativeEdit(1);
        w.Session.Edit(P, PlacementAt(112), null);
        Assert(
            w.Session.Outstanding(w.MapEditor.NativeDirty)
                .SequenceEqual(new[] { SaveItem.MapData, SaveItem.PatchFile, SaveItem.PatcherDependency })
                && w.MapEditor.Save() == null
                && w.MapEditor.NativeWrites == 1
                && w.Store.PatchWrites == 1
                && w.Store.InfoWrites == 1,
            "Save writes all three participants"
        );
        Assert(
            Required(w).SequenceEqual(new[] { "rr/game >=0.6.3", "crankyant/scene-patcher >=0.1.0" })
                && (string?)JObject.Parse(w.Store.Info)["version"] == "1.0.0"
                && NotNull(w.Session.LastSave).Outstanding.Count == 0
                && NotNull(w.Session.LastSave).Completed.Count == 3
                && !w.MapEditor.IsDirty
                && w.Box.X == 12,
            "Dependency added and Save cleans"
        );
        w.MapEditor.NativeEdit(2);
        Assert(
            w.MapEditor.Save() == null
                && w.Store.PatchWrites == 1
                && w.Store.InfoWrites == 1
                && w.MapEditor.NativeWrites == 2,
            "Unchanged participants skipped"
        );
        var empty = NewWorld();
        empty.MapEditor.NativeEdit(1);
        Assert(
            empty.MapEditor.Save() == null && empty.Store.Patch == null && empty.Store.InfoWrites == 0,
            "Empty mod writes no patch or metadata"
        );
    }

    static void PartialWritesStayIdentifiedAndRetryable()
    {
        var w = NewWorld();
        w.Session.Edit(P, PlacementAt(112), null);
        w.Store.FailInfo = true;
        Assert(
            w.MapEditor.Save() != null
                && w.MapEditor.IsDirty
                && w.Box.X == 12
                && Modifications(w.ScenePatchFile).Count() == 1
                && w.Store.Patch == null
                && w.MapEditor.NativeWrites == 0,
            "Metadata failure keeps edit"
        );
        w.Store.FailInfo = false;
        w.Store.FailPatch = true;
        Assert(
            w.MapEditor.Save() != null
                && w.MapEditor.IsDirty
                && NotNull(w.Session.LastSave).Completed.SequenceEqual(new[] { SaveItem.PatcherDependency })
                && w.Store.InfoWrites == 1,
            "Patch failure reports metadata"
        );
        w.Store.FailPatch = false;
        w.MapEditor.FailNative = true;
        Assert(
            w.MapEditor.Save() != null
                && NotNull(w.Session.LastSave).Completed.SequenceEqual(new[] { SaveItem.PatchFile })
                && w.MapEditor.IsDirty
                && w.Store.PatchWrites == 1
                && w.Box.X == 12,
            "Native failure reports patch"
        );
        w.MapEditor.FailNative = false;
        Assert(
            w.MapEditor.Save() == null
                && !w.MapEditor.IsDirty
                && w.Store.PatchWrites == 1
                && w.Store.InfoWrites == 1
                && w.MapEditor.NativeWrites == 1,
            "Retry writes only native"
        );
        w.Session.Edit(P, PlacementAt(120), null);
        var external = NotNull(w.Store.Patch).Replace("112", "999");
        w.Store.Patch = external;
        Assert(
            w.MapEditor.Save() != null
                && w.Session.VersionState == FileVersionState.Changed
                && w.Store.Patch == external
                && w.MapEditor.IsDirty,
            "Retry refuses external change"
        );
        var first = NewWorld(Doc(Mod("move-p", "p", Fixed(112))));
        first.MapEditor.NativeEdit(1);
        first.MapEditor.FailNative = true;
        first.MapEditor.Save();
        first.MapEditor.FailNative = false;
        first.MapEditor.Undo();
        first.MapEditor.NativeEdit(2);
        Assert(first.MapEditor.IsDirty, "Failed Save records no saved identity");
    }

    static void WithFolder(string? patch, string info, Action<string> run)
    {
        var root = Path.Combine(Path.GetTempPath(), "RailroaderScenePatcherTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "Data"));
        if (patch != null)
            File.WriteAllText(Path.Combine(root, "Data", "scene-patches.json"), patch);
        if (info != null)
            File.WriteAllText(Path.Combine(root, "Info.json"), info);
        try
        {
            run(root);
        }
        finally
        {
            var patchFile = Path.Combine(root, "Data", "scene-patches.json");
            if (File.Exists(patchFile))
                File.SetAttributes(patchFile, FileAttributes.Normal);
            Directory.Delete(root, true);
        }
    }

    static string Listing(string root) =>
        String.Join(
            ",",
            Directory
                .GetFiles(root, "*", SearchOption.AllDirectories)
                .Select(f => f.Substring(root.Length + 1).Replace('\\', '/'))
                .OrderBy(f => f, StringComparer.Ordinal)
        );

    static void AnUnrecordedOwnSaveIsLoggedAndAnnouncedAgain()
    {
        var saved = Doc(Mod("move-p", "p", Fixed(112)));
        WithFolder(saved, Store.ListedInfo, root =>
        {
            var announced = new List<string?>();
            var failures = 2;
            var storage = new ModStorage(root, new FaultyFiles(), text =>
            {
                if (failures-- > 0)
                    throw new InvalidOperationException("recorder unavailable");
                announced.Add(text);
            });
            var log = new RecordingLog();
            var previous = PatcherLog.Output;
            PatcherLog.Output = log;
            try
            {
                storage.WriteScenePatchFile(saved);
                Assert(
                    File.ReadAllText(storage.PatchPath) == saved
                        && announced.Count == 0
                        && log.At(LogLevel.Warning).Count() == 1,
                    "A failing callback leaves the file written and logged"
                );
                storage.VersionFingerprint();
                Assert(
                    announced.Count == 0 && log.At(LogLevel.Warning).Count() == 2,
                    "A second failure stays pending and is logged again"
                );
                Assert(
                    storage.ReadScenePatchFile() == saved && announced.Count == 1 && announced[0] == saved,
                    "The next read announces the own write"
                );
                storage.ReadScenePatchFile();
                Assert(announced.Count == 1, "An announced write is not announced twice");
                storage.DeleteScenePatchFile();
                Assert(announced.Count == 2 && announced[1] == null, "A delete is announced as no text");
            }
            finally
            {
                PatcherLog.Output = previous;
            }
        });
    }

    static void AnInfoWriteIsAnnouncedAndCannotFailTheSave()
    {
        WithFolder(Doc(), Store.UnlistedInfo, root =>
        {
            var announced = new List<string>();
            var storage = new ModStorage(root, infoWritten: text =>
            {
                announced.Add(text);
                throw new InvalidOperationException("the game's copy is unavailable");
            });
            var previous = PatcherLog.Output;
            PatcherLog.Output = new RecordingLog();
            try
            {
                var w = NewWorld(Doc(), Store.UnlistedInfo, storage);
                Assert(
                    w.Session.Edit(P, PlacementAt(130), null).Applied
                        && w.MapEditor.Save() == null
                        && !w.MapEditor.IsDirty
                        && announced.SequenceEqual(new[] { storage.ReadModInfo() }),
                    "Save announces the written Info.json once and succeeds while the announcement fails"
                );
            }
            finally
            {
                PatcherLog.Output = previous;
            }
        });
    }

    static void AnUnrecordedOwnSaveStaysTheEditorsOwn()
    {
        var saved = Doc(Mod("move-p", "p", Fixed(112)));
        WithFolder(saved, Store.ListedInfo, root =>
        {
            var announced = new List<string?>();
            var recorderAvailable = false;
            var storage = new ModStorage(root, new FaultyFiles(), text =>
            {
                if (!recorderAvailable)
                    throw new InvalidOperationException("recorder unavailable");
                announced.Add(text);
            });
            var previous = PatcherLog.Output;
            PatcherLog.Output = new RecordingLog();
            try
            {
                var w = NewWorld(saved, Store.ListedInfo, storage);
                Assert(
                    w.Session.Edit(P, PlacementAt(130), null).Applied
                        && w.MapEditor.Save() == null
                        && announced.Count == 0,
                    "The Save succeeds while its callback fails"
                );
                recorderAvailable = true;
                w.Session.CheckFileVersion();
                Assert(
                    w.Session.VersionState == FileVersionState.None
                        && w.Session.Blocked == null
                        && w.Session.VersionMessage == null
                        && !w.MapEditor.IsDirty,
                    "The outside-change check takes the save as the editor's own: "
                        + w.Session.VersionState
                        + " "
                        + w.Session.Blocked
                        + " "
                        + w.Session.VersionMessage
                );
                Assert(
                    announced.Count == 1 && announced[0] == File.ReadAllText(storage.PatchPath),
                    "The check announced the own write"
                );
                Assert(
                    w.Session.Edit(P, PlacementAt(150), null).Applied
                        && w.MapEditor.Save() == null
                        && announced.Count == 2,
                    "Later edits save as usual"
                );
            }
            finally
            {
                PatcherLog.Output = previous;
            }
        });
    }

    static void InterruptedFileWritesKeepThePreviousFile()
    {
        string Info(string minimum) =>
            Store.UnlistedInfo.Replace(
                "\"rr/game >=0.6.3\"",
                "\"rr/game >=0.6.3\",\"crankyant/scene-patcher >=" + minimum + "\""
            );
        var saved = Doc(Mod("move-p", "p", Fixed(112)));
        foreach (
            var (name, patch, fault, replace) in new[]
            {
                (SaveItem.PatchFile, saved, "scene-patches.json", false),
                (SaveItem.PatchFile, saved, "scene-patches.json", true),
                (SaveItem.PatchFile, (string?)null, "scene-patches.json", false),
                (SaveItem.PatchFile, (string?)null, "scene-patches.json", true),
                (SaveItem.PatcherDependency, saved, "Info.json", false),
                (SaveItem.PatcherDependency, saved, "Info.json", true),
            }
        )
        {
            var metadata = name == SaveItem.PatcherDependency;
            var info = Info(metadata ? "0.0.1" : "0.5.0");
            WithFolder(patch, info, root =>
            {
                var files = new FaultyFiles();
                var announced = new List<string?>();
                var storage = new ModStorage(root, files, announced.Add);
                var w = NewWorld(patch, info, storage);
                var before = Listing(root);
                var patchBytes = patch == null ? null : File.ReadAllBytes(storage.PatchPath);
                var infoBytes = File.ReadAllBytes(storage.InfoPath);
                w.Session.Edit(P, PlacementAt(130), null);
                if (replace)
                    files.FailReplace = fault;
                else
                    files.FailWrite = fault;
                var message = w.MapEditor.Save();
                Assert(
                    message != null
                        && NotNull(w.Session.LastSave).Outstanding.Contains(name)
                        && (
                            patch == null
                                ? !File.Exists(storage.PatchPath)
                                : File.ReadAllBytes(storage.PatchPath).SequenceEqual(patchBytes)
                        )
                        && File.ReadAllBytes(storage.InfoPath).SequenceEqual(infoBytes)
                        && Listing(root) == before
                        && announced.Count == 0
                        && w.MapEditor.IsDirty
                        && w.Box.X == 30
                        && PositionX(FirstModification(w.ScenePatchFile)) == 130,
                    name + ": interrupted write preserves files"
                );
                files.FailWrite = files.FailReplace = null;
                Assert(
                    w.MapEditor.Save() == null
                        && !w.MapEditor.IsDirty
                        && PositionX(FirstModification(JObject.Parse(File.ReadAllText(storage.PatchPath)))) == 130
                        && (
                            metadata
                                ? RequiredOf(JObject.Parse(File.ReadAllText(storage.InfoPath)))
                                    .Any(d => (string?)d == "crankyant/scene-patcher >=0.1.0")
                                : File.ReadAllBytes(storage.InfoPath).SequenceEqual(infoBytes)
                        )
                        && announced.Count == 1
                        && announced[0] == File.ReadAllText(storage.PatchPath)
                        && Listing(root) == "Data/scene-patches.json,Info.json",
                    name + ": retry writes clean files"
                );
            });
        }
        WithFolder(saved, Info("0.0.1"), stale =>
        {
            var storage = new ModStorage(stale);
            foreach (var leftover in new[] { storage.PatchPath, storage.InfoPath })
                File.WriteAllText(leftover + ".saving", "{\"partial");
            var w = NewWorld(saved, Info("0.0.1"), storage);
            w.Session.Edit(P, PlacementAt(140), null);
            Assert(
                w.MapEditor.Save() == null
                    && Listing(stale) == "Data/scene-patches.json,Info.json"
                    && PositionX(FirstModification(JObject.Parse(File.ReadAllText(storage.PatchPath)))) == 140,
                "Save cleans interrupted leftovers"
            );
        });
    }

    static Action<int> Waited(List<string> log) =>
        ms =>
        {
            log.Add("pause " + ms);
            System.Threading.Thread.Sleep(ms);
        };

    static int[] Pauses(List<string> log, string file, out int attempts)
    {
        var first = log.IndexOf("place " + file);
        var last = log.LastIndexOf("place " + file);
        var span = first < 0 ? new List<string>() : log.GetRange(first, last - first + 1);
        attempts = span.Count(e => e == "place " + file);
        Assert(
            span.Count == 2 * attempts - 1 && span.Where((e, i) => i % 2 == 0).All(e => e == "place " + file),
            "Attempts alternate with pauses"
        );
        return span.Where(e => e.StartsWith("pause ", StringComparison.Ordinal))
            .Select(e => int.Parse(e.AsSpan(6), System.Globalization.CultureInfo.InvariantCulture))
            .ToArray();
    }

    static void ReplacementIsRetriedOnlyWhileTheFileIsHeld()
    {
        var saved = Doc(Mod("move-p", "p", Fixed(112)));
        var info = Store.UnlistedInfo.Replace(
            "\"rr/game >=0.6.3\"",
            "\"rr/game >=0.6.3\",\"crankyant/scene-patcher >=0.0.1\""
        );
        foreach (var target in new[] { "scene-patches.json", "Info.json" })
        {
            WithFolder(saved, info, root =>
            {
                var files = new FaultyFiles { FailReplace = target, ReplaceFailures = 2 };
                var storage = new ModStorage(root, files, null, Waited(files.Log));
                var w = NewWorld(saved, info, storage);
                w.Session.Edit(P, PlacementAt(130), null);
                Assert(w.MapEditor.Save() == null && !w.MapEditor.IsDirty, target + ": transient hold succeeds");
                var pauses = Pauses(files.Log, target, out var attempts);
                Assert(
                    attempts >= 3
                        && pauses.Take(2).SequenceEqual(FirstTwoPauses)
                        && PositionX(FirstModification(JObject.Parse(File.ReadAllText(storage.PatchPath)))) == 130
                        && RequiredOf(JObject.Parse(File.ReadAllText(storage.InfoPath)))
                            .Any(d => (string?)d == "crankyant/scene-patcher >=0.1.0")
                        && Listing(root) == "Data/scene-patches.json,Info.json",
                    target + ": retries with backoff"
                );
            });
            WithFolder(saved, info, root =>
            {
                var files = new FaultyFiles { FailReplace = target };
                var storage = new ModStorage(root, files, null, Waited(files.Log));
                var w = NewWorld(saved, info, storage);
                var patchBytes = File.ReadAllBytes(storage.PatchPath);
                var infoBytes = File.ReadAllBytes(storage.InfoPath);
                w.Session.Edit(P, PlacementAt(130), null);
                var message = w.MapEditor.Save();
                var participant = target == "Info.json" ? SaveItem.PatcherDependency : SaveItem.PatchFile;
                var held = Pauses(files.Log, target, out var tries);
                Assert(
                    message != null
                        && NotNull(w.Session.LastSave).Outstanding.Contains(participant)
                        && tries == ModStorage.ReplaceAttempts
                        && held.SequenceEqual(AllFourPauses)
                        && File.ReadAllBytes(storage.PatchPath).SequenceEqual(patchBytes)
                        && (
                            target == "scene-patches.json"
                            || File.ReadAllBytes(storage.InfoPath).SequenceEqual(infoBytes)
                        )
                        && Listing(root) == "Data/scene-patches.json,Info.json"
                        && w.MapEditor.IsDirty
                        && w.Box.X == 30,
                    target + ": bounded retry fails cleanly"
                );
                files.FailReplace = null;
                Assert(w.MapEditor.Save() == null && !w.MapEditor.IsDirty, target + ": retry after release succeeds");
            });
        }
        void CheckImmediate(
            Action<FaultyFiles, ModStorage> arm,
            Action<FaultyFiles, ModStorage> release,
            string label
        ) => WithFolder(saved, info, root =>
            {
                var files = new FaultyFiles();
                var storage = new ModStorage(root, files, null, Waited(files.Log));
                arm(files, storage);
                var w = NewWorld(saved, info, storage);
                w.Session.Edit(P, PlacementAt(130), null);
                Assert(
                    w.MapEditor.Save() != null
                        && Pauses(files.Log, "scene-patches.json", out var once).Length == 0
                        && once == 1
                        && w.MapEditor.IsDirty
                        && Listing(root) == "Data/scene-patches.json,Info.json",
                    label + ": fails without retry"
                );
                release(files, storage);
                Assert(w.MapEditor.Save() == null && !w.MapEditor.IsDirty, label + ": retry succeeds");
            });
        CheckImmediate(
            (f, _) =>
            {
                f.FailReplace = "scene-patches.json";
                f.RefuseReplace = true;
            },
            (f, _) => f.FailReplace = null,
            "Refused"
        );
        if (OperatingSystem.IsWindows())
            CheckImmediate(
                (_, s) => File.SetAttributes(s.PatchPath, FileAttributes.ReadOnly),
                (_, s) => File.SetAttributes(s.PatchPath, FileAttributes.Normal),
                "Read-only"
            );
    }

    static void DependencyMinimumRisesOnlyWhenRequired()
    {
        var legacy = NewWorld();
        Assert(legacy.Session.MinimumPatcherVersion == "0.1.0", "Empty starts at 0.1.0");
        legacy.Session.Edit(P, PlacementAt(112), null);
        Assert(legacy.Session.MinimumPatcherVersion == "0.1.0", "Fixed placement keeps 0.1.0");
        legacy.Session.Edit(P, null, false);
        Assert(legacy.Session.MinimumPatcherVersion == "0.2.0", "Activity requires 0.2.0");

        string Info(string entry) =>
            "{\"version\":\"1.0.0\",\"build\":0.10,\"dependencies\":{\"required\":[" + entry + "]}}";
        var w = NewWorld(null, Info("\"crankyant/scene-patcher >=0.5.0\""));
        w.Session.Edit(P, PlacementAt(112), null);
        Assert(w.MapEditor.Save() == null && w.Store.InfoWrites == 0, "Satisfied minimum not rewritten");
        w.Session.Edit(P, null, false);
        Assert(
            w.Session.MinimumPatcherVersion == "0.2.0"
                && !w.Session.Outstanding(false).Contains(SaveItem.PatcherDependency)
                && w.MapEditor.Save() == null
                && Required(w).SequenceEqual(new[] { "crankyant/scene-patcher >=0.5.0" })
                && w.Store.Info.Contains("0.10"),
            "Higher constraint preserved"
        );
        w.MapEditor.Undo();
        Assert(
            w.MapEditor.Save() == null
                && Required(w).Single() == "crankyant/scene-patcher >=0.5.0"
                && w.Store.InfoWrites == 0,
            "Satisfied constraint kept after Undo"
        );

        foreach (
            var (entry, placement, active, expected, writes, failText) in new (
                string,
                Placement?,
                bool?,
                string?,
                int,
                string?
            )[]
            {
                ("\"crankyant/scene-patcher >= 0.5.0 <2.0.0\"", PlacementAt(112), false, null, 0, null),
                (
                    "\"crankyant/scene-patcher >=0.1.0 <1.0.0\"",
                    null,
                    false,
                    "crankyant/scene-patcher >=0.2.0 <1.0.0",
                    1,
                    null
                ),
                ("\"crankyant/scene-patcher ^0.1.0\"", null, false, null, 0, "excludes the required minimum 0.2.0"),
                ("\"crankyant/scene-patcher\"", PlacementAt(112), null, "crankyant/scene-patcher >=0.1.0", 1, null),
                (
                    "\"crankyant/scene-patcher >=0.1.0\"",
                    PlacementAt(112),
                    null,
                    "crankyant/scene-patcher >=0.1.0",
                    0,
                    null
                ),
            }
        )
        {
            var cw = NewWorld(null, Info(entry));
            cw.Session.Edit(P, placement, active);
            var msg = cw.MapEditor.Save();
            if (failText != null)
                Assert(
                    msg != null && cw.Store.InfoWrites == 0 && cw.Store.Patch == null && cw.MapEditor.IsDirty,
                    "Excluded constraint blocks Save"
                );
            else
                Assert(
                    msg == null
                        && cw.Store.InfoWrites == writes
                        && (expected == null || Required(cw).Single() == expected),
                    "Dependency update for " + entry
                );
        }
    }

    static void PruningAndHistoryErrorsStayTruthful()
    {
        var w = NewWorld();
        w.MapEditor.MaxLevels = 2;
        w.MapEditor.NativeEdit(1);
        w.Session.Edit(P, PlacementAt(112), null);
        Assert(w.MapEditor.Save() == null && !w.MapEditor.IsDirty, "Saved at full history");
        w.MapEditor.NativeEdit(2);
        w.MapEditor.NativeEdit(3);
        Assert(w.MapEditor.UndoGroups.Count == 2, "Oldest groups pruned");
        w.MapEditor.Undo();
        w.MapEditor.Undo();
        Assert(
            !w.MapEditor.CanUndo && !w.Session.IsDirty(false) && w.Box.X == 12,
            "Saved state below pruned history recognized"
        );

        var lost = NewWorld();
        lost.MapEditor.MaxLevels = 2;
        lost.MapEditor.NativeEdit(1);
        lost.MapEditor.NativeEdit(2);
        lost.MapEditor.NativeEdit(3);
        lost.MapEditor.Undo();
        lost.MapEditor.Undo();
        Assert(!lost.MapEditor.CanUndo && lost.Session.IsDirty(false), "Emptied pruned history is not initial state");

        var error = NewWorld();
        error.MapEditor.NativeEdit(1);
        error.MapEditor.Save();
        error.MapEditor.NativeEdit(2);
        error.MapEditor.ThrowInNativeAction = true;
        error.MapEditor.Undo();
        error.MapEditor.ThrowInNativeAction = false;
        var writes = error.MapEditor.NativeWrites;
        Assert(
            error.Session.IncompleteOperation != null
                && error.Session.IsDirty(false)
                && error.MapEditor.Save() == null
                && error.MapEditor.NativeWrites == writes + 1
                && !error.MapEditor.NativeDirty
                && error.MapEditor.IsDirty
                && error.Session.Outstanding(false).SequenceEqual(new[] { SaveItem.MapData })
                && NotNull(error.Session.LastSave).Outstanding.SequenceEqual(new[] { SaveItem.MapData }),
            "Unrecovered native history remains dirty after Save"
        );
        var count = error.MapEditor.ChangeCount;
        error.MapEditor.NativeEdit(5);
        Assert(
            error.MapEditor.NativeValue == 5
                && error.MapEditor.ChangeCount == count
                && !error.MapEditor.NativeDirty
                && error.MapEditor.UndoGroups.Count == 1
                && error.MapEditor.IsDirty
                && error.Session.ExitWarning(false) != null
                && error.MapEditor.Save() == null
                && error.MapEditor.IsDirty,
            "Open partial group stays dirty"
        );

        var own = NewWorld();
        own.Session.Edit(P, PlacementAt(112), null);
        own.MapEditor.Save();
        own.Session.Edit(P, PlacementAt(130), null);
        own.Scene.FailApply = true;
        own.MapEditor.Undo();
        own.Scene.FailApply = false;
        Assert(
            own.Session.IncompleteOperation != null
                && PositionX(FirstModification(own.ScenePatchFile)) == 130
                && own.MapEditor.IsDirty
                && own.MapEditor.CanRedo
                && own.MapEditor.UndoGroups.Count == 1,
            "Unreversed patch edit preserves grouping"
        );
        own.MapEditor.Redo();
        Assert(
            PositionX(FirstModification(own.ScenePatchFile)) == 130
                && own.MapEditor.Save() == null
                && !own.MapEditor.IsDirty
                && own.Session.IncompleteOperation == null
                && PositionX(FirstModification(own.Saved)) == 130,
            "Redo and Save recover clean state"
        );
    }

    static void FailedEditsRestoreAndGuardRetry()
    {
        var w = NewWorld();
        w.Scene.FailNextApplies = 1;
        var outcome = w.Session.Edit(P, PlacementAt(112), null);
        Assert(
            !outcome.Applied
                && outcome.Failure == FailureKind.Restored
                && w.AtUnderlying
                && !Modifications(w.ScenePatchFile).Any()
                && w.MapEditor.UndoGroups.Count == 0
                && !w.MapEditor.IsDirty,
            "Restored edit clears state and history"
        );
        Assert(w.Session.Edit(P, PlacementAt(112), null).Applied, "Retry after restoration succeeds");
        w.Scene.FailApply = w.Scene.FailRestore = true;
        outcome = w.Session.Edit(P, PlacementAt(140), null);
        w.Scene.FailApply = w.Scene.FailRestore = false;
        Assert(
            !outcome.Applied
                && outcome.Failure == FailureKind.IncompleteCleanup
                && PositionX(FirstModification(w.ScenePatchFile)) == 112
                && !w.Session.Edit(P, PlacementAt(150), null).Applied
                && !w.Session.Remove(P).Applied
                && w.Session.Edit(Q, PlacementAt(160), null).Applied
                && w.Other.X == 60,
            "Incomplete cleanup blocks target only"
        );
        Assert(
            w.Session.Recheck(P).Applied
                && w.Box.X == 12
                && w.Session.Edit(P, PlacementAt(150), null).Applied
                && w.Box.X == 50,
            "Recheck lifts guard"
        );
        w.Scene.Objects["twins"] = new List<object> { new Box(), new Box() };
        Assert(
            !w.Session.Edit(new TargetIdentity("s", "missing", "c"), PlacementAt(1), null).Applied
                && !w.Session.Edit(new TargetIdentity("s", "twins", "c"), PlacementAt(1), null).Applied
                && !w.Session.Edit(P, new Placement(NotANumber, Identity), null).Applied
                && !w.Session.Edit(P, new Placement(Valid, ZeroRotation), null).Applied
                && w.Box.X == 50,
            "Invalid target and numeric input refused"
        );
    }

    static void UnexpectedWriteFailuresRestoreFromTheCapturedState()
    {
        foreach (
            var (name, restores, expected) in new[]
            {
                ("captured state restores", true, FailureKind.Restored),
                ("captured state refused", false, FailureKind.IncompleteCleanup),
            }
        )
        {
            var w = NewWorld();
            var file = w.Session.ScenePatchFileText;
            w.Scene.RefuseState = _ =>
                throw new GameNullReferenceException("Object reference not set to an instance of an object.");
            w.Scene.FailRestore = !restores;
            Outcome? outcome = null;
            var log = RecordingLog.Capture(true, () => outcome = w.Session.Edit(P, PlacementAt(112), null));
            w.Scene.RefuseState = null;
            w.Scene.FailRestore = false;
            var edited = NotNull(outcome);
            Assert(
                !edited.Applied
                    && edited.Failure == expected
                    && w.AtUnderlying
                    && w.Session.ScenePatchFileText == file
                    && w.MapEditor.UndoGroups.Count == 0
                    && !w.MapEditor.IsDirty,
                name
                    + ": the object and the file stay as they were, reported as "
                    + expected
                    + ": "
                    + edited.Failure
                    + " "
                    + edited.Error
            );
            Assert(
                log.At(LogLevel.Debug)
                    .Any(line =>
                        line.StartsWith(PatcherLog.UnexpectedDetail, StringComparison.Ordinal)
                        && line.Contains(nameof(NullReferenceException))
                    ),
                name + ": the debug log holds the exception's stack"
            );
            Assert(
                w.Session.Edit(P, PlacementAt(112), null).Applied == restores,
                name + (restores ? ": a retry applies" : ": the object stays guarded")
            );
        }
    }

    static void UnknownContentAndProtectedScenePatchFilesSurvive()
    {
        var future =
            "\"later\":{\"target\":{\"scene\":\"s\",\"path\":\"q\",\"component\":\"c\"},\"futureOperation\":{\"ratio\":1.50},\"dependsOn\":[]}";
        var w = NewWorld(
            DocWith(
                future + "," + Mod("move-p", "p", Fixed(112)),
                "\"futureNumber\":0.123456789012345678901234567890123456789,\"stamp\":\"2020-01-01T00:00:00Z\","
            )
        );
        Assert(
            w.Other.X == -50
                && w.Session.Blocked == null
                && !w.MapEditor.IsDirty
                && w.Session.Edit(P, PlacementAt(130), null).Applied
                && w.MapEditor.Save() == null
                && NotNull(w.Store.Patch).Contains("0.123456789012345678901234567890123456789")
                && NotNull(w.Store.Patch).Contains("2020-01-01T00:00:00Z")
                && NotNull(w.Store.Patch).Contains("1.50")
                && JToken.DeepEquals(Modifications(w.Saved)["later"], JObject.Parse("{" + future + "}")["later"])
                && PositionX(Modification(w.Saved, "move-p")) == 130,
            "Unknown content survives intact"
        );
        var reread = NewWorld(w.Store.Patch);
        Assert(
            reread.Session.Blocked == null
                && !reread.MapEditor.IsDirty
                && reread.Box.X == 30
                && !w.Session.Edit(Q, PlacementAt(1), null).Applied
                && !w.Session.Remove(Q).Applied
                && w.Other.X == -50,
            "Unknown modification protected"
        );
        foreach (
            var text in new[] { "{broken", DocWith("", version: "2"), DocFor("elsewhere", Mod("a", "p", Fixed(112))) }
        )
        {
            var guarded = NewWorld(text);
            Assert(
                guarded.Session.Blocked != null
                    && !guarded.Session.Edit(P, PlacementAt(112), null).Applied
                    && guarded.AtUnderlying,
                "Protected file blocks editing"
            );
            guarded.MapEditor.NativeEdit(1);
            Assert(
                guarded.MapEditor.Save() == null
                    && guarded.Store.Patch == text
                    && guarded.Store.PatchWrites == 0
                    && !guarded.MapEditor.IsDirty,
                "Native Save preserves protected file"
            );
        }
    }

    static void InspectedEditsBindToTheirObservation()
    {
        var w = NewWorld();
        w.Scene.Observations = () =>
            new[]
            {
                new SceneObservation(
                    w.Box,
                    P,
                    FamilyId.LocationSign,
                    w.Box.Active,
                    new[] { w.Box.Position[0] + w.Scene.Origin, w.Box.Position[1], w.Box.Position[2] },
                    w.Box.Rotation,
                    Array.Empty<ObservedBinding>(),
                    Array.Empty<string>(),
                    Array.Empty<string>(),
                    "Fixed placement"
                ),
            };
        var inventory = new SceneInventory(w.Scene);
        inventory.Refresh();
        var inspected = inventory.Pin(inventory.Entries.Single());
        Assert(w.Session.Edit(P, PlacementAt(112), null, inspected).Applied && w.Box.X == 12, "Bound edit applies");
        var mutations = w.Scene.MutationCalls;
        var outcome = w.Session.Edit(P, PlacementAt(130), null, inspected);
        Assert(
            !outcome.Applied
                && outcome.Error != null
                && w.Box.X == 12
                && w.Scene.MutationCalls == mutations
                && w.MapEditor.UndoGroups.Count == 1
                && PositionX(FirstModification(w.ScenePatchFile)) == 112
                && !w.Session.Remove(P, inspected).Applied
                && !w.Session.Recheck(P, inspected).Applied
                && w.Box.X == 12,
            "Stale inspection refuses edit, remove, and recheck"
        );
        try
        {
            inventory.Pin(inventory.Entries.Single());
            throw new TestFailureException("Stale inventory issued token");
        }
        catch (InvalidOperationException) { }
        inventory.Refresh();
        inspected = inventory.Pin(inventory.Entries.Single());
        Assert(
            w.Session.Edit(P, PlacementAt(130), null, inspected).Applied && w.Box.X == 30,
            "Refreshed inspection applies"
        );
        inventory.Refresh();
        inspected = inventory.Pin(inventory.Entries.Single());
        var replacement = new Box();
        mutations = w.Scene.MutationCalls;
        w.Scene.BeforeRead = () => w.Scene.Objects["p"] = new List<object> { replacement };
        outcome = w.Session.Edit(P, PlacementAt(150), null, inspected);
        Assert(
            !outcome.Applied
                && outcome.Error != null
                && w.Box.X == 30
                && replacement.X == 0
                && w.Scene.MutationCalls == mutations
                && PositionX(FirstModification(w.ScenePatchFile)) == 130
                && w.MapEditor.UndoGroups.Count == 2,
            "Replaced target rejected before mutation"
        );
        w.Scene.Objects["p"] = new List<object> { w.Box };
        Assert(w.Session.Edit(P, PlacementAt(150), null, inspected).Applied, "Pre-mutation rejection does not block");
        w.Scene.BeforeRead = () => w.Scene.Maps = new[] { "elsewhere" };
        Assert(!w.Session.Edit(P, PlacementAt(170), null).Applied && w.Box.X == 50, "Map context guard holds");
        w.Scene.Maps = new[] { "map", "layer" };
        w.MapEditor.Undo();
        Assert(w.Box.X == 30 && w.Session.IncompleteOperation == null, "History replay passes guard");
        w.Scene.BeforeRead = () => w.Scene.Objects["p"] = new List<object> { replacement };
        w.MapEditor.Undo();
        Assert(
            w.Box.X == 30 && replacement.X == 0 && w.Session.IncompleteOperation != null && w.MapEditor.IsDirty,
            "Replaced target during Undo is incomplete"
        );
    }

    static void ExitIdentifiesOutstandingWork()
    {
        foreach (
            var (name, arrange, warns, prompts) in new (string, Action<EditSessionWorld>, bool, bool)[]
            {
                ("a clean editor", _ => { }, false, false),
                (
                    "a partial Save",
                    w =>
                    {
                        w.Session.Edit(P, PlacementAt(112), null);
                        w.MapEditor.FailNative = true;
                        w.MapEditor.Save();
                    },
                    true,
                    true
                ),
                (
                    "outstanding work after a Save",
                    w =>
                    {
                        w.Session.Edit(P, PlacementAt(112), null);
                        w.MapEditor.Save();
                        w.Session.Edit(P, PlacementAt(120), null);
                    },
                    true,
                    true
                ),
                (
                    "a pending version choice",
                    w =>
                    {
                        w.Store.Patch = DocWith("", "\"other\":true,");
                        w.Session.CheckFileVersion();
                    },
                    false,
                    true
                ),
                (
                    "a file in repair",
                    w =>
                    {
                        w.Store.Patch =
                            "{\"formatVersion\":1,\"sourceMap\":{\"mapId\":\"map\"},\"modifications\":{},\"extra\":\"unterminated";
                        w.Session.CheckFileVersion();
                    },
                    false,
                    true
                ),
                (
                    "Keep editor version after an outside change",
                    w =>
                    {
                        w.Store.Patch = DocWith("", "\"other\":true,");
                        w.Session.CheckFileVersion();
                        w.Session.KeepEditorVersion(w.Session.ObservedVersion);
                    },
                    true,
                    true
                ),
            }
        )
        {
            var w = NewWorld(Doc());
            arrange(w);
            Assert(
                (w.Session.ExitWarning(w.MapEditor.NativeDirty) != null) == warns
                    && w.Session.CheckExit(w.MapEditor.NativeDirty).Confirms == prompts,
                name + ": exit warning and prompt"
            );
        }
    }

    static void NumericEditReachesWorldAndScenePatchFile()
    {
        var w = NewWorld();
        Assert(w.Session.Blocked == null && !w.MapEditor.IsDirty, "Starts clean");
        var outcome = w.Session.Edit(P, PlacementAt(112), null);
        var item = NotNull((JObject?)FirstModification(w.ScenePatchFile));
        Assert(
            outcome.Applied
                && outcome.Error == null
                && w.Box.X == 12
                && w.Box.Position[1] == 2
                && w.Box.Position[2] == 3
                && w.Box.Rotation.SequenceEqual(new[] { 0.0, 0.0, 0.0, 1.0 })
                && (int)NotNull(w.ScenePatchFile["formatVersion"]) == 1
                && MapId(w.ScenePatchFile) == "layer"
                && (string?)NotNull(item["target"])["path"] == "p"
                && (string?)NotNull(item["placement"])["mode"] == "fixed"
                && PositionX(item) == 112
                && (double)NotNull(NotNull(NotNull(item["placement"])["rotation"])[3]) == 1,
            "Numeric edit updates world and canonical file"
        );
        var replay = new Scene();
        var fresh = new Box();
        replay.Objects["p"] = new List<object> { fresh };
        Assert(
            new PatchEngine(replay).Apply(NotNull(w.Session.ScenePatchFileText)).Outcomes.Values.Single().Applied
                && fresh.X == 12,
            "Runtime applies saved file"
        );
    }

    static void PlacementPreviewNeverWritesAHelperMarker()
    {
        var w = NewWorld();
        w.Scene.Observations = () =>
            new[]
            {
                new SceneObservation(
                    w.Box,
                    P,
                    FamilyId.LocationSign,
                    w.Box.Active,
                    NotNull(w.Scene.Read(w.Box).Placement).Position,
                    w.Box.Rotation,
                    Array.Empty<ObservedBinding>(),
                    Array.Empty<string>(),
                    Array.Empty<string>(),
                    "placement"
                ),
            };
        var inventory = new SceneInventory(w.Scene);
        inventory.Refresh();
        var gesture = OneObjectGesture.Begin(w.Engine, w.Session, P, inventory.Pin(inventory.Entries[0]));
        Assert(
            gesture.Preview(PlacementAt(112)).Applied && gesture.Complete().Applied && w.Box.X == 12,
            "The placement gesture applies"
        );
        var modification = NotNull((JObject?)FirstModification(w.ScenePatchFile));
        Assert(
            modification.Properties().All(p => p.Name == "target" || p.Name == "placement" || p.Name == "dependsOn")
                && NotNull(w.Session.ScenePatchFileText).IndexOf("helper", StringComparison.OrdinalIgnoreCase) < 0,
            "Helper marker is never written to scene patch file"
        );
    }
}
