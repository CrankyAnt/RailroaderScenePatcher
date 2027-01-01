// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

static class CanonicalSaveTests
{
    static readonly TargetIdentity P = new TargetIdentity("s", "p", "c"),
        Q = new TargetIdentity("s", "q", "c");
    static readonly double[] Identity =  { 0.0, 0.0, 0.0, 1.0 },
        FinerPosition =  { 25702.98, 2.0, 13.0 };
    static readonly string[] GameOnlyDependency =  { "rr/game >=0.6.3" },
        UnknownContentPaths =  { "futureRoot", "sourceMap.futureMap" },
        RotationLiteral =  { "0.7071068" };
    static readonly string[] SortedRootMembers =
    {
        "formatVersion",
        "sourceMap",
        "modifications",
        "B",
        "Z",
        "_",
        "a",
        "ab",
        "\uD83D\uDE00",
        "\uE000",
        "\uFFFD",
    };
    static readonly bool[] CanonicalThenReordered = { false, true };

    static Placement PlacementAt(double x, double y = 2, double z = 3) => new Placement(new[] { x, y, z }, Identity);

    static string Mod(string id, string path, string position, string deps = "[]") =>
        "\""
        + id
        + "\":{\"target\":{\"scene\":\"s\",\"path\":\""
        + path
        + "\",\"component\":\"c\"},\"placement\":{\"mode\":\"fixed\",\"position\":"
        + position
        + ",\"rotation\":[0,0,0,1]},\"dependsOn\":"
        + deps
        + "}";

    sealed class World
    {
        public Scene Scene = new Scene();
        public Box Box = new Box { Position = new[] { -93.0, 8.0, 9.0 }, Rotation = new[] { 0.0, 1.0, 0.0, 0.0 } };
        public Box Other = new Box { Position = new[] { -50.0, 0.0, 0.0 }, Rotation = new[] { 0.0, 0.0, 0.0, 1.0 } };
        public Box Third = new Box { Position = new[] { -20.0, 0.0, 0.0 }, Rotation = new[] { 0.0, 0.0, 0.0, 1.0 } };
        public Store Store = new Store();
        public NativeMapEditor MapEditor;
        public PatchEditingSession Session;
        ScenePatchFileResult? applied;
        public ScenePatchFileResult Applied =>
            applied ?? throw new MissingValueException("No scene patch file was applied");

        public World(string? patch, bool? dependency = null, NativeMapEditor? editor = null)
        {
            MapEditor = editor ?? new NativeMapEditor();
            Scene.Objects["p"] = new List<object> { Box };
            Scene.Objects["q"] = new List<object> { Other };
            Scene.Objects["r"] = new List<object> { Third };
            Store.Patch = patch;
            Store.Info = dependency ?? patch != null ? Store.ListedInfo : Store.UnlistedInfo;
            var engine = new PatchEngine(Scene);
            if (patch != null)
                applied = engine.Apply(patch, "author/pack");
            Session = new PatchEditingSession(engine, MapEditor, Store);
            MapEditor.Session = Session;
        }

        public bool PatchOutstanding => Session.Outstanding(MapEditor.NativeDirty).Contains(SaveItem.PatchFile);
    }

    public static void Run()
    {
        ReadWithoutEditIsSaved();
        NumberLiteralsSurviveSave();
        EditAndInverseAreSavedAndAnEditIsOutstanding();
        WithoutScenePatchFileSavedWhileEmpty();
        CanonicalOrderRoundTrips();
        EngineOrderIsIndependentOfTextOrder();
        RecheckRestoresTheDependencyOrderOfOneTarget();
        ExternalChangeGuard();
        RemoveLastWithCleanup();
        RemoveAllAndKeepEmptyFile();
        RedoOfRemoveAllBesideAMalformedEntryRefusesBeforeAnyChange();
        EmptyFileCleanupNamesUnknownContent();
        OutsideChangesProtectEachFile();
        CleanupChecksDocumentAgainOnSave();
        CleanupFailureChangesNothingAndCanRetry();
        CleanupIsRefusedWhenInfoCannotChange();
        TheCheckLocksWhenTheDependencyIsGone();
        RestoreDependencyWritesTheEntryAtOnce();
        CleanupIsOnlyForWhatIsOnDisk();
        DependenciesCompareAsSortedLists();
        EqualContentOfTexts();
        SurrogatePairsSortByTheirCodeUnits();
        Console.WriteLine(
            "PASS: Saved rule, canonical Save byte for byte, order-independent application and the external-change guard"
        );
    }

    static void RemoveLastWithCleanup()
    {
        var text = Doc(Mod("move-p", "p", "[112,2,3]"));
        var w = new World(text);
        Assert(w.Session.CleanupForRemoval(P) != null, "Removing last entry offers cleanup");
        w.Session.Remove(P, null, EmptyFileChoice.Cancel);
        Assert(w.Box.X == 12 && !w.MapEditor.CanUndo && !w.PatchOutstanding, "Cancel keeps scene and saved state");
        Assert(
            w.Session.Remove(P, null, EmptyFileChoice.Remove).Applied
                && w.PatchOutstanding
                && w.Box.X == -93
                && w.Store.Patch == text
                && w.Store.Info.Contains("crankyant/scene-patcher"),
            "Confirmed removal stages cleanup"
        );
        w.MapEditor.Undo();
        Assert(!w.PatchOutstanding && w.Box.X == 12, "Undo cancels cleanup");
        w.MapEditor.Redo();
        Assert(
            w.MapEditor.Save() == null
                && w.Store.Patch == null
                && JArray
                    .Parse(NotNull(NotNull(JObject.Parse(w.Store.Info)["dependencies"])["required"]).ToString())
                    .Values<string>()
                    .SequenceEqual(GameOnlyDependency),
            "Save deletes file and dependency"
        );
        w.MapEditor.Undo();
        Assert(
            w.MapEditor.Save() == null
                && NotNull(JObject.Parse(NotNull(w.Store.Patch))["modifications"])["move-p"] != null
                && w.Store.Info.Contains("crankyant/scene-patcher"),
            "Undo after Save restores entry and dependency"
        );
    }

    static void RemoveAllAndKeepEmptyFile()
    {
        var w = new World(Doc(Mod("move-p", "p", "[112,2,3]") + "," + Mod("move-q", "q", "[160,2,3]", "[\"move-p\"]")));
        var info = w.Store.Info;
        Assert(
            w.Session.ModificationCount == 2 && w.Session.CleanupForRemoval(P) == null,
            "Single removal leaving another entry offers no cleanup"
        );
        Assert(
            w.Session.RemoveAll(EmptyFileChoice.Keep, ShownFile.Version(w.Session)).Applied
                && w.Session.ModificationCount == 0
                && w.Box.X == -93
                && w.Other.X == -50,
            "RemoveAll restores dependent and prerequisite"
        );
        Assert(
            w.MapEditor.Save() == null
                && NotNull((JObject?)JObject.Parse(NotNull(w.Store.Patch))["modifications"]).Count == 0
                && w.Store.Info == info,
            "Keep writes empty file and keeps dependency"
        );
        w.MapEditor.Undo();
        Assert(
            w.Session.ModificationCount == 2 && w.Box.X == 12 && w.Other.X == 60 && !w.MapEditor.CanUndo,
            "One Undo restores all"
        );
        w.MapEditor.Redo();
        Assert(w.Session.ModificationCount == 0 && w.Box.X == -93 && w.Other.X == -50, "One Redo removes all");
    }

    static void RedoOfRemoveAllBesideAMalformedEntryRefusesBeforeAnyChange()
    {
        const string Needs = "needs-z";
        foreach (
            var (shape, malformed) in new[]
            {
                ("target is a string", "{\"source\":{},\"target\":\"bad\",\"dependsOn\":[]}"),
                ("target is an array", "{\"source\":{},\"target\":[1],\"dependsOn\":[]}"),
                (
                    "target path is a number",
                    "{\"source\":{},\"target\":{\"scene\":\"s\",\"path\":5,\"component\":\"c\"},\"dependsOn\":[]}"
                ),
                ("dependsOn is a string", "{\"source\":{},\"target\":\"bad\",\"dependsOn\":\"z\"}"),
                ("dependsOn holds a number", "{\"source\":{},\"target\":\"bad\",\"dependsOn\":[1]}"),
            }
        )
        {
            var scene = new Scene();
            var box = new Box { Position = new[] { -93.0, 8.0, 9.0 }, Rotation = new[] { 0.0, 0, 0, 1 } };
            var other = new Box { Position = new[] { -50.0, 0, 0 }, Rotation = new[] { 0.0, 0, 0, 1 } };
            scene.Objects["p"] = new List<object> { box };
            scene.Objects["q"] = new List<object> { other };
            var text0 = Doc("\"a\":" + malformed, Mod("z", "p", "[112,2,3]"));
            var engine = new PatchEngine(scene);
            var applied = engine.Apply(text0, "author/pack");
            var store = new Store { Patch = text0 };
            var history = new NativeMapEditor();
            var session = new PatchEditingSession(engine, history, store, LoadedMod.PatcherId, "author/pack");
            history.Session = session;
            Assert(
                applied.Outcomes["z"].Applied && box.X == 12 && session.ModificationCount == 2,
                shape + ": the malformed entry stays in the file and z applies"
            );
            var removed = session.RemoveAll(EmptyFileChoice.Keep, ShownFile.Version(session));
            Assert(
                removed.Applied && session.ModificationCount == 0 && box.X == -93,
                shape + ": Remove all removes both entries: " + removed.Error
            );
            history.Undo();
            Assert(session.ModificationCount == 2 && box.X == 12, shape + ": Undo restores both entries");
            void Import(string what, string dependsOn)
            {
                var outside = JObject.Parse(NotNull(store.Patch));
                NotNull((JObject?)outside["modifications"])[Needs] = NotNull(
                    JObject.Parse("{" + Mod(Needs, "q", "[160,2,3]", dependsOn) + "}")[Needs]
                );
                store.Patch = outside.ToString();
                session.CheckFileVersion();
                Assert(
                    session.OpenImport().Applied
                        && NotNull(session.Import).Conflicts.Count == 0
                        && session.ApplyImport().Applied
                        && other.X == 60,
                    shape + ": " + what
                );
            }
            Import("Import adds a modification that names z", "[\"z\"]");
            var text = session.ScenePatchFileText;
            var undoSteps = history.UndoGroups.Count;
            var redoSteps = history.RedoGroups.Count;
            history.Redo();
            Assert(
                history.Refusal != null
                    && history.Refusal.Contains(Needs)
                    && history.UndoGroups.Count == undoSteps
                    && history.RedoGroups.Count == redoSteps,
                shape + ": Redo is refused, names the dependent and stays in place"
            );
            Assert(
                ScenePatchFile.SameContent(session.ScenePatchFileText, text)
                    && session.ModificationCount == 3
                    && box.X == 12
                    && session.IncompleteOperation == null,
                shape + ": the refused Redo changes neither the file nor the world"
            );
            Import("Import drops the dependency", "[]");
            history.Redo();
            Assert(
                history.Refusal == null
                    && session.ModificationCount == 1
                    && box.X == -93
                    && other.X == 60
                    && session.IncompleteOperation == null,
                shape + ": Redo removes both entries once nothing names z"
            );
        }
    }

    static void EmptyFileCleanupNamesUnknownContent()
    {
        var text =
            "{\"formatVersion\":1,\"sourceMap\":{\"mapId\":\"map\",\"futureMap\":true},\"modifications\":{},\"futureRoot\":7}";
        var w = new World(text);
        var info = JObject.Parse(w.Store.Info);
        Assert(
            w.Session.CanOfferEmptyFileCleanup
                && w.Session.ModificationCount == 0
                && !w.MapEditor.IsDirty
                && w.Session.CleanupUnknownContent.SequenceEqual(UnknownContentPaths),
            "Empty file offers cleanup naming unknown fields"
        );
        Assert(
            w.Session.ChooseEmptyFileCleanup(EmptyFileChoice.Keep, ShownFile.Version(w.Session)).Applied
                && !w.MapEditor.CanUndo
                && w.Store.Patch == text,
            "Keep leaves empty file untouched"
        );
        Assert(
            w.Session.ChooseEmptyFileCleanup(EmptyFileChoice.Remove, ShownFile.Version(w.Session)).Applied
                && w.Session.HasPendingEmptyFileCleanup
                && w.PatchOutstanding,
            "Standalone cleanup is unsaved"
        );
        w.MapEditor.Undo();
        Assert(
            w.Store.Patch == text && !w.Session.HasPendingEmptyFileCleanup && !w.PatchOutstanding,
            "Undo cancels standalone cleanup"
        );
        w.MapEditor.Redo();
        Assert(w.MapEditor.Save() == null && w.Store.Patch == null, "Redo and Save delete empty file");
        w.MapEditor.Undo();
        Assert(
            w.MapEditor.Save() == null
                && ScenePatchFile.SameContent(w.Store.Patch, text)
                && JToken.DeepEquals(JObject.Parse(w.Store.Info), info),
            "Undo after Save restores empty file and unknown fields"
        );
    }

    static void OutsideChangesProtectEachFile()
    {
        var text = Doc(Mod("move-p", "p", "[112,2,3]"));
        var patchChanged = new World(text);
        Assert(patchChanged.Session.Remove(P, null, EmptyFileChoice.Remove).Applied, "Queues cleanup");
        var otherPatch = text.Replace("112", "120");
        var info = patchChanged.Store.Info;
        patchChanged.Store.Patch = otherPatch;
        Assert(
            patchChanged.MapEditor.ClickSave() != null
                && !patchChanged.Session.HasPendingEmptyFileCleanup
                && patchChanged.Store.Patch == otherPatch
                && patchChanged.Store.Info == info,
            "Outside patch change cancels cleanup and keeps files"
        );
        Assert(
            patchChanged.Session.KeepEditorVersion(patchChanged.Session.ObservedVersion).Applied
                && patchChanged.MapEditor.Save() == null
                && patchChanged.Store.Patch != null
                && patchChanged.Store.Info == info,
            "Explicit keep writes empty file"
        );

        var infoChanged = new World(text);
        Assert(infoChanged.Session.Remove(P, null, EmptyFileChoice.Remove).Applied, "Queues cleanup");
        infoChanged.Store.Info = infoChanged.Store.Info.Replace("0.5.0", "0.5.1").Replace("1.0.0", "1.2.0");
        Assert(
            infoChanged.MapEditor.Save() == null
                && infoChanged.Store.Patch == null
                && JToken.DeepEquals(
                    JObject.Parse(infoChanged.Store.Info),
                    JObject.Parse(Store.UnlistedInfo.Replace("1.0.0", "1.2.0"))
                ),
            "Cleanup keeps the outside Info.json change and removes only the dependency"
        );

        var reformatted = new World(text);
        Assert(reformatted.Session.Remove(P, null, EmptyFileChoice.Remove).Applied, "Queues cleanup");
        reformatted.Store.Patch = JObject.Parse(text).ToString();
        Assert(
            reformatted.MapEditor.Save() == null && reformatted.Store.Patch == null,
            "Equal-content reformatting does not cancel cleanup"
        );
    }

    static void CleanupChecksDocumentAgainOnSave()
    {
        var w = new World(Doc(""));
        Assert(
            w.Session.ChooseEmptyFileCleanup(EmptyFileChoice.Remove, ShownFile.Version(w.Session)).Applied
                && w.Session.HasPendingEmptyFileCleanup
                && w.Session.Edit(P, PlacementAt(112), null).Applied,
            "New edit makes file nonempty"
        );
        Assert(
            w.MapEditor.Save() == null
                && NotNull(JObject.Parse(NotNull(w.Store.Patch))["modifications"]).HasValues
                && w.Store.Info.Contains("crankyant/scene-patcher"),
            "Save writes nonempty file and keeps dependency"
        );
        w.MapEditor.Undo();
        Assert(
            !w.Session.HasPendingEmptyFileCleanup && w.MapEditor.Save() == null && w.Store.Patch != null,
            "Undo after Save does not revive older deletion"
        );
    }

    static void CleanupFailureChangesNothingAndCanRetry()
    {
        var w = new World(Doc(""));
        Assert(
            w.Session.ChooseEmptyFileCleanup(EmptyFileChoice.Remove, ShownFile.Version(w.Session)).Applied,
            "Confirm cleanup"
        );
        var info = w.Store.Info;
        w.Store.FailInfo = true;
        Assert(
            w.MapEditor.Save() != null
                && w.Store.Patch != null
                && w.Store.Info == info
                && w.Session.HasPendingEmptyFileCleanup
                && NotNull(w.Session.LastSave).Completed.Count == 0,
            "A failed Info.json write deletes nothing"
        );
        w.Store.FailInfo = false;
        w.Store.FailPatch = true;
        Assert(
            w.MapEditor.Save() != null
                && w.Store.Patch != null
                && JToken.DeepEquals(JObject.Parse(w.Store.Info), JObject.Parse(info))
                && w.Session.HasPendingEmptyFileCleanup
                && NotNull(w.Session.LastSave).Completed.Count == 0,
            "A failed deletion puts the dependency back"
        );
        w.Store.MaxInfoWrites = w.Store.InfoWrites + 1;
        var failure = w.MapEditor.Save();
        Assert(
            failure != null
                && failure.Contains("Info.json no longer lists Scene Patcher as a required mod")
                && w.Store.Patch != null
                && !w.Store.Info.Contains("crankyant/scene-patcher")
                && w.Session.HasPendingEmptyFileCleanup
                && NotNull(w.Session.LastSave).Completed.SequenceEqual(new[] { SaveItem.PatcherDependency })
                && !NotNull(w.Session.LastSave).Outstanding.Contains(SaveItem.PatcherDependency),
            "A failed deletion without the dependency put back reports the dependency as gone: " + failure
        );
        w.Store.FailPatch = false;
        Assert(
            w.MapEditor.Save() == null
                && w.Store.Patch == null
                && !w.Store.Info.Contains("crankyant/scene-patcher")
                && !w.Session.HasPendingEmptyFileCleanup,
            "Retry completes the cleanup"
        );
    }

    static void CleanupIsRefusedWhenInfoCannotChange()
    {
        const string twice =
            "{\"dependencies\":{\"required\":[\"crankyant/scene-patcher >=0.5.0\",\"crankyant/scene-patcher\"]}}";
        foreach (
            var (scenario, info, failRead) in new (string, string?, bool)[]
            {
                ("missing", null, false),
                ("unreadable", Store.ListedInfo, true),
                ("not JSON", "{ not json", false),
                ("listed twice", twice, false),
            }
        )
        {
            var text = Doc(Mod("move-p", "p", "[112,2,3]"));
            var w = new World(text);
            Assert(w.Session.Remove(P, null, EmptyFileChoice.Remove).Applied, scenario + ": cleanup queued");
            w.Store.Info = info ?? "";
            w.Store.NoInfo = info == null;
            w.Store.FailInfoRead = failRead;
            Assert(
                w.MapEditor.ClickSave() != null
                    && w.MapEditor.TerrainWrites == 0
                    && w.Store.Patch == text
                    && w.Store.InfoWrites == 0
                    && w.Session.HasPendingEmptyFileCleanup
                    && w.Session.DependencyProblem == DependencyProblem.None,
                scenario + ": Save refuses the cleanup before it deletes anything"
            );
        }
    }

    static void TheCheckLocksWhenTheDependencyIsGone()
    {
        const DependencyProblem none = DependencyProblem.None,
            missing = DependencyProblem.Missing,
            unreadable = DependencyProblem.Unreadable;
        const string patcher = "crankyant/scene-patcher";
        static string Info(string dependencies) => "{\"version\":\"1.0.0\",\"dependencies\":" + dependencies + "}";
        var changed = Doc(Mod("move-p", "p", "[112,2,3]"));
        var listed = Info("{\"required\":[\"" + patcher + " >=0.5.0\"]}");
        foreach (
            var (scenario, patch, info, failRead, expected) in new (string, string?, string?, bool, DependencyProblem)[]
            {
                ("listed", changed, listed, false, none),
                ("listed without a version", changed, Info("{\"required\":[\"" + patcher + "\"]}"), false, none),
                ("another Info.json change", changed, listed.Replace("1.0.0", "2.0.0"), false, none),
                ("removed", changed, Info("{\"required\":[]}"), false, missing),
                ("no dependencies", changed, "{}", false, missing),
                ("mistyped", changed, Info("{\"required\":[\"crankyant/scene-patchr\"]}"), false, missing),
                ("only optional", changed, Info("{\"optional\":[\"" + patcher + "\"]}"), false, missing),
                ("no Info.json", changed, null, false, unreadable),
                ("not JSON", changed, "{ not json", false, unreadable),
                ("read failure", changed, listed, true, unreadable),
                ("new mod", null, "{}", false, none),
                ("empty scene patch file", Doc(""), "{}", false, none),
                ("empty scene patch file and no Info.json", Doc(""), null, false, none),
            }
        )
        foreach (var opening in new[] { false, true })
        {
            var w = new World(patch);
            Assert(w.Session.Edit(Q, PlacementAt(130), null).Applied, scenario + ": unsaved edit");
            w.Store.Info = info ?? "";
            w.Store.NoInfo = info == null;
            w.Store.FailInfoRead = failRead;
            var session = w.Session;
            if (opening)
                session = new PatchEditingSession(new PatchEngine(w.Scene), new NativeMapEditor(), w.Store);
            else
                session.CheckFileVersion();
            Assert(
                session.Blocked == null
                    && session.DependencyProblem == expected
                    && session.CanSaveForReload == (expected == none)
                    && session.VersionState == FileVersionState.None,
                scenario + ": lock, opening " + opening + ": " + session.DependencyProblem
            );
            if (opening || expected == none)
                continue;
            Assert(
                w.MapEditor.ClickSave() != null
                    && w.Store.InfoWrites == 0
                    && w.Store.PatchWrites == 0
                    && w.Other.X == 30
                    && w.MapEditor.CanUndo,
                scenario + ": Save refuses and the edit stays"
            );
            w.Store.Info = listed;
            w.Store.FailInfoRead = w.Store.NoInfo = false;
            session.CheckFileVersion();
            Assert(
                session.DependencyProblem == none && w.MapEditor.ClickSave() == null && w.Store.InfoWrites == 0,
                scenario + ": the lock ends when the file is right again"
            );
        }

        var both = new World(changed);
        both.Store.Info = "{}";
        both.Store.Patch = changed.Replace("112", "120");
        both.Session.CheckFileVersion();
        Assert(
            both.Session.VersionState == FileVersionState.Changed
                && both.Session.DependencyProblem == none
                && both.Session.KeepEditorVersion(both.Session.ObservedVersion).Applied
                && both.Session.DependencyProblem == missing,
            "The version choice comes before the missing dependency"
        );

        var pending = new World(changed);
        Assert(pending.Session.Remove(P, null, EmptyFileChoice.Remove).Applied, "Queues cleanup");
        pending.Store.Info = "{}";
        Assert(
            pending.MapEditor.ClickSave() == null && pending.Store.Patch == null && pending.Store.Info == "{}",
            "Pending cleanup doesn't lock"
        );
    }

    static void RestoreDependencyWritesTheEntryAtOnce()
    {
        var w = new World(Doc(Mod("move-p", "p", "[112,2,3]")));
        w.Store.Info = "{\"version\":\"3.0.0\",\"future\":[1.50]}";
        w.Session.CheckFileVersion();
        Assert(!w.MapEditor.IsDirty, "A missing dependency is no unsaved change");
        w.Store.FailInfo = true;
        Assert(
            !w.Session.RestoreDependency().Applied && w.Session.DependencyProblem == DependencyProblem.Missing,
            "A failed write keeps the lock"
        );
        w.Store.FailInfo = false;
        Assert(
            w.Session.RestoreDependency().Applied
                && w.Session.DependencyProblem == DependencyProblem.None
                && JToken.DeepEquals(
                    JObject.Parse(w.Store.Info),
                    JObject.Parse(
                        "{\"version\":\"3.0.0\",\"future\":[1.5],\"dependencies\":{\"required\":[\"crankyant/scene-patcher >=0.1.0\"]}}"
                    )
                )
                && !w.MapEditor.CanUndo
                && !w.MapEditor.IsDirty,
            "Restore dependency writes only the entry, without an Undo step or unsaved work"
        );
    }

    static void ReadWithoutEditIsSaved()
    {
        var text =
            "{ \"modifications\" : {\n\t\"z\":{\"dependsOn\":[],  \"placement\":{\"rotation\":[0,0,0,1],\"position\":[160,2,3],\"mode\":\"fixed\"},\"target\":{\"component\":\"c\",\"path\":\"q\",\"scene\":\"s\"}},\n"
            + "\t\"a\":{\"placement\":{\"mode\":\"fixed\",\"position\":[112,2,3],\"rotation\":[0,0,0,1]},\"dependsOn\":[],\"target\":{\"scene\":\"s\",\"path\":\"p\",\"component\":\"c\"}} },\n \"sourceMap\":{\"mapId\":\"map\"}, \"formatVersion\":1 }";
        var w = new World(text);
        Assert(
            w.Session.Blocked == null
                && w.Box.X == 12
                && w.Other.X == 60
                && !w.PatchOutstanding
                && !w.MapEditor.IsDirty
                && w.MapEditor.Save() == null
                && w.Store.PatchWrites == 0
                && ReferenceEquals(w.Store.Patch, text),
            "Reordered file applies, is Saved, and writes nothing"
        );
    }

    static void NumberLiteralsSurviveSave()
    {
        var floatPlacement =
            "\"placement\":{\"mode\":\"fixed\",\"position\":[25702.977,2,3],\"rotation\":[0,0.7071068,0,0.7071068]}";
        var floatSource = Doc(
            "\"move-p\":{\"target\":{\"scene\":\"s\",\"path\":\"p\",\"component\":\"c\"},"
                + floatPlacement
                + ",\"dependsOn\":[]}"
        );
        var readBack = new Placement(
            new[] { (double)(float)25702.977, 2.0, 13.0 },
            new[] { 0.0, (double)(float)0.7071068, 0.0, (double)(float)0.7071068 }
        );
        Assert(
            readBack.Position[0] != 25702.977 && readBack.Rotation[1] != 0.7071068,
            "Read-back values differ from the stored literals"
        );
        var equal = Doc(Mod("move-p", "p", "[112,12,3]"));
        foreach (
            var (name, source, edit, check) in new (string, string, Placement, Func<World, bool>)[]
            {
                ("an equal value in another literal stays Saved", equal, PlacementAt(112.0, 12.0, 3.0), w =>
                    !w.PatchOutstanding
                    && w.Box.Position[1] == 12
                    && w.Store.PatchWrites == 0
                    && ReferenceEquals(w.Store.Patch, equal)
                ),
                (
                    "untouched coordinates keep their source literals",
                    Doc(Mod("move-p", "p", "[112,1.20E1,3.0]")),
                    PlacementAt(130, 12, 3),
                    w =>
                        w.Store.PatchWrites == 1
                        && NotNull(w.Store.Patch)
                            .Substring(NotNull(w.Store.Patch).IndexOf("\"position\"", StringComparison.Ordinal))
                            .StartsWith(
                                "\"position\": [\n          130.0,\n          1.20E1,\n          3.0\n        ]",
                                StringComparison.Ordinal
                            )
                ),
                (
                    "an untouched member keeps its literal and keys sort ordinally",
                    Doc(Mod("b", "q", "[1.600E2,2,3]") + "," + Mod("a", "p", "[112,2,3]", "[\"b\"]")),
                    PlacementAt(112, 2, 5),
                    w =>
                        NotNull(w.Store.Patch).Contains("1.600E2")
                        && NotNull(w.Store.Patch).IndexOf("\"a\":", StringComparison.Ordinal)
                            < NotNull(w.Store.Patch).IndexOf("\"b\":", StringComparison.Ordinal)
                ),
                ("unchanged float-precision axes keep their literals", floatSource, readBack, w =>
                    NotNull(w.Store.Patch).Contains("25702.977")
                    && !NotNull(w.Store.Patch).Contains("25702.9765625")
                    && NotNull(w.Store.Patch).Split(RotationLiteral, StringSplitOptions.None).Length == 3
                    && !NotNull(w.Store.Patch).Contains("0.70710676")
                    && (double)NotNull(
                        NotNull(
                            NotNull(
                                NotNull(NotNull(JObject.Parse(NotNull(w.Store.Patch))["modifications"])["move-p"])[
                                    "placement"
                                ]
                            )["position"]
                        )[2]
                    ) == 13
                ),
            }
        )
        {
            var w = new World(source);
            Assert(w.Session.Edit(P, edit, null).Applied && w.MapEditor.Save() == null && check(w), name);
        }
        var saved = new World(floatSource);
        saved.Session.Edit(P, readBack, null);
        saved.MapEditor.Save();
        var finer = new World(saved.Store.Patch);
        Assert(
            finer.Session.Edit(P, new Placement(FinerPosition, readBack.Rotation), null).Applied
                && finer.MapEditor.Save() == null
                && NotNull(finer.Store.Patch).Contains("25702.98")
                && !NotNull(finer.Store.Patch).Contains("25702.977"),
            "A changed float-precision value writes"
        );
        var same = new World(saved.Store.Patch);
        var outcome = same.Session.Edit(P, readBack, null);
        Assert(
            outcome.Applied && outcome.Unchanged && !same.MapEditor.CanUndo && !same.MapEditor.IsDirty,
            "A sub-precision difference is unchanged"
        );
    }

    static void EditAndInverseAreSavedAndAnEditIsOutstanding()
    {
        var text = Doc(Mod("move-p", "p", "[112,2,3]"));
        var w = new World(text);
        Assert(
            w.Session.Edit(P, PlacementAt(130), null).Applied && w.PatchOutstanding && w.MapEditor.IsDirty,
            "Edit is outstanding"
        );
        Assert(
            w.Session.Edit(P, PlacementAt(112), null).Applied
                && !w.PatchOutstanding
                && w.MapEditor.Save() == null
                && w.Store.PatchWrites == 0
                && ReferenceEquals(w.Store.Patch, text)
                && !w.MapEditor.IsDirty,
            "Edit and inverse stay Saved"
        );
        Assert(
            w.Session.Edit(P, PlacementAt(140), null).Applied
                && w.PatchOutstanding
                && w.MapEditor.Save() == null
                && w.Store.PatchWrites == 1
                && !w.PatchOutstanding
                && !w.MapEditor.IsDirty,
            "Outstanding edit saves and clears dirty"
        );
        var two = new World(Doc(Mod("move-p", "p", "[112,2,3]") + "," + Mod("move-q", "q", "[160,2,3]")));
        Assert(two.Session.Remove(P).Applied && two.PatchOutstanding, "Removal is outstanding");
        two.MapEditor.Undo();
        Assert(!two.PatchOutstanding && two.Box.X == 12, "Undo of removal is Saved");
    }

    static void WithoutScenePatchFileSavedWhileEmpty()
    {
        var w = new World(null);
        Assert(
            !w.PatchOutstanding
                && !w.MapEditor.IsDirty
                && w.Session.Edit(P, PlacementAt(112), null).Applied
                && w.PatchOutstanding,
            "First edit on empty session is outstanding"
        );
        Assert(
            w.Session.Remove(P).Applied && !w.PatchOutstanding && w.MapEditor.Save() == null && w.Store.Patch == null,
            "Removing back to empty writes no file"
        );
    }

    static string JsonArr(int indent, params string[] items) =>
        items.Length == 0
            ? "[]"
            : "[\n"
                + String.Join(",\n", items.Select(i => new string(' ', indent + 2) + i))
                + "\n"
                + new string(' ', indent)
                + "]";

    static string CanonTarget(string path, string? structure = null) =>
        "      \"target\": {\n        \"scene\": \"s\",\n        \"path\": \""
        + path
        + "\",\n        \"component\": \"c\""
        + (structure == null ? "" : ",\n        \"structure\": \"" + structure + "\"")
        + "\n      }";

    static string CanonFixed(string x, string y, string z) =>
        "      \"placement\": {\n        \"mode\": \"fixed\",\n        \"position\": "
        + JsonArr(8, x, y, z)
        + ",\n        \"rotation\": "
        + JsonArr(8, "0", "0", "0", "1")
        + "\n      }";

    static string CanonFollowing(string anchorMembers, params string[] offsetItems) =>
        "      \"placement\": {\n        \"mode\": \"following\",\n        \"anchor\": {\n"
        + anchorMembers
        + "\n        },\n        \"offset\": "
        + JsonArr(8, offsetItems)
        + ",\n        \"rotation\": "
        + JsonArr(8, "0", "0", "0", "1")
        + "\n      }";

    static string Members(params string[] lines) => String.Join(",\n", lines.Select(l => "          " + l));

    static void CanonicalOrderRoundTrips()
    {
        var fixedSource =
            "{\n  \"zeta\": { \"b\": 1, \"a\": { \"y\": 2.0, \"x\": [ 3, { \"q\": 1e0, \"p\": 2 } ] } },\n  \"modifications\": {\n"
            + "    \"move-q\": { \"dependsOn\": [], \"placement\": { \"rotation\": [0, 0, 0, 1], \"position\": [160, 2, 3], \"mode\": \"fixed\" }, \"target\": { \"component\": \"c\", \"path\": \"q\", \"scene\": \"s\" } },\n"
            + "    \"move-p\": { \"active\": true, \"dependsOn\": [\"move-q\", \"Base\"], \"placement\": { \"rotation\": [0, 0, 0, 1], \"position\": [112, 12.50, 3], \"mode\": \"fixed\" }, \"target\": { \"component\": \"c\", \"path\": \"p\", \"scene\": \"s\" } },\n"
            + "    \"Base\": { \"placement\": { \"position\": [80, 0, 0], \"mode\": \"fixed\", \"rotation\": [0, 0, 0, 1] }, \"dependsOn\": [], \"target\": { \"path\": \"r\", \"scene\": \"s\", \"component\": \"c\" } }\n"
            + "  },\n  \"sourceMap\": { \"futureMap\": true, \"mapId\": \"map\" },\n  \"formatVersion\": 1\n}";
        var fixedExpected =
            "{\n  \"formatVersion\": 1,\n  \"sourceMap\": {\n    \"mapId\": \"map\",\n    \"futureMap\": true\n  },\n  \"modifications\": {\n"
            + "    \"Base\": {\n"
            + CanonTarget("r")
            + ",\n"
            + CanonFixed("80", "0", "0")
            + ",\n      \"dependsOn\": []\n    },\n"
            + "    \"move-p\": {\n"
            + CanonTarget("p")
            + ",\n"
            + CanonFixed("112", "12.50", "3")
            + ",\n      \"dependsOn\": "
            + JsonArr(6, "\"Base\"", "\"move-q\"")
            + ",\n      \"active\": false\n    },\n"
            + "    \"move-q\": {\n"
            + CanonTarget("q")
            + ",\n"
            + CanonFixed("160", "2", "3")
            + ",\n      \"dependsOn\": []\n    }\n"
            + "  },\n  \"zeta\": {\n    \"a\": {\n      \"x\": [\n        3,\n        {\n          \"p\": 2,\n          \"q\": 1e0\n        }\n      ],\n      \"y\": 2.0\n    },\n    \"b\": 1\n  }\n}\n";

        var allObjectsSource =
            "{\n  \"modifications\": {\n"
            + "    \"wide\": {\n      \"active\": false,\n      \"dependsOn\": [\"move-p\"],\n      \"placement\": { \"rotation\": [0, 0, 0, 1], \"offset\": [1, 2, 3], \"anchor\": { \"distance\": 5.0, \"end\": \"a\", \"segment\": \"S1\", \"type\": \"track\" }, \"mode\": \"following\" },\n"
            + "      \"relationships\": {\n        \"crossingSignal\": { \"z\": 1 },\n        \"crossingCoverage\": {\n"
            + "          \"additions\": { \"siding\": { \"island\": {}, \"approachB\": {}, \"approachA\": { \"to\": { \"distance\": 2, \"end\": \"a\", \"segment\": \"S\" }, \"from\": { \"distance\": 1, \"end\": \"a\", \"segment\": \"S\" } } } },\n"
            + "          \"circuits\": { \"Pzz\": { \"detach\": true }, \"Paa\": { \"detach\": true, \"island\": {}, \"bell\": { \"to\": 1, \"from\": 2, \"a\": 3 } } }\n        },\n"
            + "        \"trackMarker\": { \"distance\": 1, \"end\": \"b\", \"segment\": \"S2\" }\n      },\n"
            + "      \"target\": { \"structure\": \"x-v1\", \"component\": \"c\", \"path\": \"absent\", \"scene\": \"s\" }\n    },\n"
            + "    \"future\": { \"dependsOn\": [], \"placement\": { \"rotation\": [0, 0, 0, 1], \"offset\": [0, 0, 0], \"anchor\": { \"zeta\": 1, \"segment\": \"S9\", \"type\": \"prop\", \"alpha\": true }, \"mode\": \"following\" }, \"target\": { \"component\": \"c\", \"path\": \"absent\", \"scene\": \"s\" } },\n"
            + "    \"follow-node\": { \"dependsOn\": [], \"placement\": { \"rotation\": [0, 0, 0, 1], \"offset\": [0, 0, 0], \"anchor\": { \"node\": \"N1\", \"type\": \"track\" }, \"mode\": \"following\" }, \"target\": { \"component\": \"c\", \"path\": \"absent\", \"scene\": \"s\" } },\n"
            + "    \"odd\": { \"dependsOn\": [{ \"z\": 1, \"a\": 2 }, \"wide\", \"move-p\"], \"target\": { \"scene\": \"s\", \"path\": \"absent\", \"component\": \"c\" }, \"active\": true },\n"
            + "    \"move-p\": { \"dependsOn\": [], \"placement\": { \"rotation\": [0, 0, 0, 1], \"position\": [112, 2, 3], \"mode\": \"fixed\" }, \"target\": { \"component\": \"c\", \"path\": \"p\", \"scene\": \"s\" } }\n"
            + "  },\n  \"sourceMap\": { \"mapId\": \"map\" },\n  \"formatVersion\": 1\n}";
        var allObjectsExpected =
            "{\n  \"formatVersion\": 1,\n  \"sourceMap\": {\n    \"mapId\": \"map\"\n  },\n  \"modifications\": {\n"
            + "    \"follow-node\": {\n"
            + CanonTarget("absent")
            + ",\n"
            + CanonFollowing(Members("\"type\": \"track\"", "\"node\": \"N1\""), "0", "0", "0")
            + ",\n      \"dependsOn\": []\n    },\n"
            + "    \"future\": {\n"
            + CanonTarget("absent")
            + ",\n"
            + CanonFollowing(
                Members("\"type\": \"prop\"", "\"alpha\": true", "\"segment\": \"S9\"", "\"zeta\": 1"),
                "0",
                "0",
                "0"
            )
            + ",\n      \"dependsOn\": []\n    },\n"
            + "    \"move-p\": {\n"
            + CanonTarget("p")
            + ",\n"
            + CanonFixed("130.0", "2", "3")
            + ",\n      \"dependsOn\": []\n    },\n"
            + "    \"odd\": {\n"
            + CanonTarget("absent")
            + ",\n      \"dependsOn\": "
            + JsonArr(6, "{\n          \"z\": 1,\n          \"a\": 2\n        }", "\"wide\"", "\"move-p\"")
            + ",\n      \"active\": true\n    },\n"
            + "    \"wide\": {\n"
            + CanonTarget("absent", "x-v1")
            + ",\n      \"relationships\": {\n"
            + "        \"trackMarker\": {\n          \"segment\": \"S2\",\n          \"end\": \"b\",\n          \"distance\": 1\n        },\n"
            + "        \"crossingCoverage\": {\n          \"circuits\": {\n            \"Paa\": {\n              \"island\": {},\n              \"detach\": true,\n              \"bell\": {\n                \"a\": 3,\n                \"from\": 2,\n                \"to\": 1\n              }\n            },\n            \"Pzz\": {\n              \"detach\": true\n            }\n          },\n          \"additions\": {\n            \"siding\": {\n              \"approachA\": {\n                \"from\": {\n                  \"segment\": \"S\",\n                  \"end\": \"a\",\n                  \"distance\": 1\n                },\n                \"to\": {\n                  \"segment\": \"S\",\n                  \"end\": \"a\",\n                  \"distance\": 2\n                }\n              },\n              \"island\": {},\n              \"approachB\": {}\n            }\n          }\n        },\n        \"crossingSignal\": {\n          \"z\": 1\n        }\n      },\n"
            + CanonFollowing(
                Members("\"type\": \"track\"", "\"segment\": \"S1\"", "\"end\": \"a\"", "\"distance\": 5.0"),
                "1",
                "2",
                "3"
            )
            + ",\n      \"dependsOn\": "
            + JsonArr(6, "\"move-p\"")
            + ",\n      \"active\": false\n    }\n  }\n}\n";

        var cases = new (string name, string source, string expected, Action<World> check)[]
        {
            ("reverse-order", fixedSource, fixedExpected, w =>
            {
                Assert(
                    w.Session.Blocked == null
                        && w.Applied.Outcomes.Values.All(o => o.Applied)
                        && w.Box.X == 12
                        && w.Other.X == 60
                        && w.Third.X == -20
                        && !w.PatchOutstanding
                        && w.MapEditor.Save() == null
                        && ReferenceEquals(w.Store.Patch, fixedSource),
                    "Reverse order applies without rewrite"
                );
                Assert(
                    w.Session.Edit(P, null, false).Applied
                        && !w.Box.Active
                        && w.PatchOutstanding
                        && w.MapEditor.Save() == null
                        && w.Store.PatchWrites == 1,
                    "Edit and Save write file"
                );
            }),
            ("every-known-object", allObjectsSource, allObjectsExpected, w =>
            {
                Assert(
                    w.Session.Blocked == null
                        && w.Applied.Outcomes["move-p"].Applied
                        && !w.Applied.Outcomes["wide"].Applied
                        && w.Applied.Outcomes["wide"].MapEditorOnly
                        && !w.Applied.Outcomes["future"].Applied
                        && w.Applied.Outcomes["future"].MapEditorOnly,
                    "Unsupported entries are not executed"
                );
                Assert(
                    w.Session.Edit(P, PlacementAt(130), null).Applied
                        && w.MapEditor.Save() == null
                        && w.Store.PatchWrites == 1,
                    "Neighbor edit saves"
                );
            }),
        };
        foreach (var (name, source, expected, check) in cases)
        {
            var w = new World(source);
            check(w);
            Assert(
                w.Store.Patch == expected
                    && Encoding.UTF8.GetBytes(w.Store.Patch).SequenceEqual(Encoding.UTF8.GetBytes(expected)),
                name + ": canonical byte-for-byte match"
            );
        }
        var again = new World(fixedExpected);
        Assert(
            again.Session.Edit(P, null, true).Applied
                && again.Session.Edit(P, null, false).Applied
                && !again.PatchOutstanding,
            "Canonical fixed point stays Saved"
        );
        Assert(
            again.Session.Edit(Q, PlacementAt(160, 2, 4), null).Applied
                && again.Session.Edit(Q, PlacementAt(160, 2, 3), null).Applied
                && again.MapEditor.Save() == null
                && again.Store.PatchWrites == 0,
            "No further write follows"
        );
    }

    static void EngineOrderIsIndependentOfTextOrder()
    {
        string Item(string id, string path, double x, string deps, bool reversed)
        {
            var members = new[]
            {
                "\"target\":"
                    + (
                        reversed
                            ? "{\"component\":\"c\",\"path\":\"" + path + "\",\"scene\":\"s\"}"
                            : "{\"scene\":\"s\",\"path\":\"" + path + "\",\"component\":\"c\"}"
                    ),
                "\"placement\":"
                    + (
                        reversed
                            ? "{\"rotation\":[0,0,0,1],\"position\":[" + x + ",2,3],\"mode\":\"fixed\"}"
                            : "{\"mode\":\"fixed\",\"position\":[" + x + ",2,3],\"rotation\":[0,0,0,1]}"
                    ),
                "\"dependsOn\":" + deps,
            };
            return "\"" + id + "\":{" + String.Join(",", reversed ? members.Reverse() : members) + "}";
        }
        string FileText(bool reversed)
        {
            var items = new[]
            {
                Item("B-upper", "r", 190, "[]", reversed),
                Item("a-pose", "p", 112, "[]", reversed),
                Item("b-pose", "p", 150, "[]", reversed),
                Item(
                    "c-dependent",
                    "q",
                    160,
                    reversed ? "[\"z-base\",\"a-pose\"]" : "[\"a-pose\",\"z-base\"]",
                    reversed
                ),
                Item("z-base", "r", 180, "[]", reversed),
            };
            var mods = "\"modifications\":{" + String.Join(",", reversed ? items.Reverse() : items) + "}";
            return reversed
                ? "{" + mods + ",\"sourceMap\":{\"mapId\":\"map\"},\"formatVersion\":1}"
                : "{\"formatVersion\":1,\"sourceMap\":{\"mapId\":\"map\"}," + mods + "}";
        }
        var runs = CanonicalThenReordered
            .Select(reversed =>
            {
                var w = new World(null);
                var res = new PatchEngine(w.Scene).Apply(FileText(reversed));
                Assert(
                    res.Error == null && res.Outcomes.Count == 5 && res.Outcomes.Values.All(o => o.Applied),
                    "All modifications apply"
                );
                return (
                    String.Join(
                        ",",
                        w.Scene.MutationLog.Select(t =>
                            ReferenceEquals(t, w.Box) ? "p"
                            : ReferenceEquals(t, w.Other) ? "q"
                            : "r"
                        )
                    ),
                    w.Box.X + "|" + w.Other.X + "|" + w.Third.X
                );
            })
            .ToArray();
        Assert(
            runs[0] == ("r,p,p,r,q", "50|60|80") && runs[1] == runs[0],
            "Canonical and reordered files apply in same ordinal+dependency order"
        );
    }

    static void RecheckRestoresTheDependencyOrderOfOneTarget()
    {
        var w = new World(Doc(Mod("a", "p", "[130,2,3]", "[\"b\"]") + "," + Mod("b", "p", "[120,2,3]")));
        Assert(
            w.Applied.Outcomes.Values.All(o => o.Applied) && w.Box.X == 30,
            "The dependent's placement applies last: " + w.Box.X
        );
        w.Box.Position = new[] { 77.0, 2, 3 };
        var recheck = w.Session.Recheck(P);
        Assert(
            recheck.Applied && w.Box.X == 30,
            "Recheck restores the dependent's placement, not its prerequisite's: " + w.Box.X
        );

        const string Shared =
            "\"target\":{\"scene\":\"s\",\"path\":\"p\",\"component\":\"c\"},\"markerId\":\"DUP\",\"dependsOn\":[]";
        var claimed = new World(
            Doc(
                "\"first\":{" + Shared + "}",
                "\"second\":{" + Shared + "}",
                Mod("third", "p", "[120,2,3]", "[\"first\"]")
            )
        );
        Assert(
            claimed.Applied.Outcomes["third"].Failure == FailureKind.DependencyFailed && claimed.Box.X == -93,
            "A dependent of a shared marker ID claim does not apply: " + claimed.Box.X
        );
        claimed.Box.Position = new[] { 77.0, 2, 3 };
        Assert(
            claimed.Session.Recheck(P).Applied && claimed.Box.X == 77,
            "Recheck takes nothing from the dependent of a shared marker ID claim: " + claimed.Box.X
        );
    }

    static void ExternalChangeGuard()
    {
        var canonical = Doc(Mod("a", "p", "[112,2,3]") + "," + Mod("z", "q", "[160,2,3]"));
        var w = new World(canonical);
        Assert(w.Session.Edit(P, PlacementAt(130), null).Applied, "Edit pending");
        w.Store.Patch =
            "{\n  \"modifications\": {\n    "
            + Mod("z", "q", "[1.6E2,2.0,3]")
            + ",\n    "
            + Mod("a", "p", "[112,2,3]")
            + "\n  },\n  \"formatVersion\": 1,\n  \"sourceMap\": { \"mapId\": \"map\" }\n}\n";
        Assert(
            w.MapEditor.Save() == null
                && w.Store.PatchWrites == 1
                && (double)NotNull(
                    NotNull(
                        NotNull(
                            NotNull(NotNull(JObject.Parse(NotNull(w.Store.Patch))["modifications"])["a"])["placement"]
                        )["position"]
                    )[0]
                ) == 130
                && !w.MapEditor.IsDirty,
            "Reordered file does not block Save"
        );
        foreach (
            var (scenario, load, outside, expectedState) in new (string, string?, string?, FileVersionState)[]
            {
                ("changed value", canonical, canonical.Replace("[160,2,3]", "[161,2,3]"), FileVersionState.Changed),
                ("removed entry", canonical, Doc(Mod("a", "p", "[112,2,3]")), FileVersionState.Changed),
                ("unparseable", canonical, canonical.Substring(0, canonical.Length - 3), FileVersionState.Repair),
                (
                    "repeated property",
                    canonical,
                    canonical.Replace("\"formatVersion\":1", "\"formatVersion\":1,\"formatVersion\":1"),
                    FileVersionState.Repair
                ),
                ("deleted", canonical, null, FileVersionState.Repair),
                ("created", null, canonical, FileVersionState.Changed),
            }
        )
        {
            var g = new World(load);
            Assert(g.Session.Edit(P, PlacementAt(130), null).Applied, scenario + ": edit pending");
            g.Store.Patch = outside;
            var message = g.MapEditor.Save();
            Assert(
                message != null
                    && g.Session.VersionState == expectedState
                    && message.Contains(SaveItem.PatchFile.Name)
                    && ReferenceEquals(g.Store.Patch, outside)
                    && g.Store.PatchWrites == 0
                    && g.MapEditor.IsDirty
                    && g.Box.X == 30,
                scenario + ": Save refuses without overwriting"
            );
        }
    }

    static void EqualContentOfTexts()
    {
        string Text(string members) =>
            "{\"formatVersion\":1,\"sourceMap\":{\"mapId\":\"map\"},\"modifications\":{}," + members + "}";
        bool Same(string a, string b) =>
            ScenePatchFile.SameContent(Text(a), Text(b)) && ScenePatchFile.SameContent(Text(b), Text(a));
        Assert(
            Same("\"n\":1e2", "\"n\":100")
                && Same("\"n\":1E+2", "\"n\":100.0")
                && Same("\"n\":-0", "\"n\":0")
                && Same("\"n\":-0.0", "\"n\":0"),
            "Equivalent numbers match"
        );
        Assert(
            Same("\"n\":9007199254740993", "\"n\":9007199254740992")
                && Same("\"n\":123456789012345678901234567890", "\"n\":123456789012345678901234567891")
                && Same("\"n\":123456789012345678901234567890", "\"n\":1.2345678901234568e29"),
            "Numbers compare at double precision"
        );
        Assert(
            !Same("\"n\":9007199254740992", "\"n\":9007199254740994")
                && !Same("\"n\":100", "\"n\":101")
                && !Same("\"n\":1", "\"n\":\"1\"")
                && !Same("\"n\":0", "\"n\":false")
                && !Same("\"n\":0", "\"n\":null"),
            "Distinct values or JSON types differ"
        );
        Assert(
            Same("\"\uD83D\uDE00\":1,\"\uE000\":2", "\"\uE000\":2,\"\uD83D\uDE00\":1")
                && !Same("\"\uD83D\uDE00\":1,\"\uE000\":2", "\"\uD83D\uDE00\":2,\"\uE000\":1"),
            "Member order ignored"
        );
        Assert(
            Same("\"list\":[1,2]", "\"list\":[1.0,2e0]")
                && !Same("\"list\":[1,2]", "\"list\":[2,1]")
                && !Same("\"dependsOn\":[\"a\",\"b\"]", "\"dependsOn\":[\"b\",\"a\"]"),
            "Arrays compare in order"
        );
        foreach (var comment in new[] { "\n// footer", "\n/* footer */ // end\n" })
            Assert(
                ScenePatchFile.SameContent(Text("\"n\":1"), Text("\"n\":1") + comment)
                    && ScenePatchFile.Load(Text("\"n\":1") + comment) is ScenePatchFile,
                "Comment after the closing brace ignored"
            );
        foreach (var second in new[] { "{}", "// footer\n1", "]" })
            Assert(
                ScenePatchFile.Load(Text("\"n\":1") + second) is UnreadableScenePatchFile,
                "Second value after the closing brace refused"
            );
        Assert(
            ScenePatchFile.SameContent(null, null)
                && !ScenePatchFile.SameContent(null, Text("\"n\":1"))
                && ScenePatchFile.SameContent("{broken", "{broken")
                && !ScenePatchFile.SameContent("{broken", "{ broken"),
            "Null and unparseable comparison"
        );
    }

    static void SurrogatePairsSortByTheirCodeUnits()
    {
        var w = new World(
            "{\"formatVersion\":1,\"sourceMap\":{\"mapId\":\"map\"},\"\uFFFD\":3,\"\uE000\":2,\"\uD83D\uDE00\":1,\"_\":0,\"Z\":0,\"a\":0,\"B\":0,\"ab\":0,\"modifications\":{"
                + Mod("move-p", "p", "[112,2,3]")
                + "}}"
        );
        Assert(
            w.Session.Blocked == null
                && w.Session.Edit(P, PlacementAt(130), null).Applied
                && w.MapEditor.Save() == null
                && w.Store.PatchWrites == 1,
            "Unknown root members save"
        );
        Assert(
            JObject.Parse(NotNull(w.Store.Patch)).Properties().Select(p => p.Name).SequenceEqual(SortedRootMembers),
            "Unknown members sort by UTF-16 ordinal order"
        );
    }

    static World OnDisk(bool file, bool dependency) =>
        new World(file ? Doc("") : null, dependency, new ActionMapEditor());

    static SaveItem[] Unsaved(World w) => w.Session.Outstanding(false).ToArray();

    static void CleanupIsOnlyForWhatIsOnDisk()
    {
        const string removal = "Remove modification",
            together = "Remove together",
            all = "Remove all";
        foreach (var file in new[] { true, false })
        foreach (var dependency in new[] { true, false })
        foreach (var way in new[] { removal, together, all })
        foreach (var choice in new[] { EmptyFileChoice.Remove, EmptyFileChoice.Keep })
        {
            var w = OnDisk(file, dependency);
            var line = way + ", file " + file + ", dependency " + dependency + ", " + choice;
            var (patch, info) = (w.Store.Patch, w.Store.Info);
            var targets = way == removal ? new[] { P } : new[] { P, Q };
            Assert(Unsaved(w).Length == 0, line + ": saved before the first change");
            foreach (var target in targets)
                Assert(w.Session.Edit(target, PlacementAt(112), null).Applied, line + ": edit");
            var asks = (way == all ? w.Session.CleanupForRemoveAll() : w.Session.CleanupForRemoval(targets)) != null;
            Assert(asks == (file || dependency), line + ": asks " + asks);
            EmptyFileChoice? answer = asks ? choice : null;
            var removed =
                way == removal ? w.Session.Remove(P, null, answer)
                : way == together ? w.Session.RemoveTogether(targets, null, answer)
                : w.Session.RemoveAll(answer, ShownFile.Version(w.Session));
            Assert(removed.Applied && w.Session.ModificationCount == 0, line + ": " + removed.Error);
            var expected =
                !asks || choice == EmptyFileChoice.Keep && file ? Array.Empty<SaveItem>()
                : choice == EmptyFileChoice.Keep ? new[] { SaveItem.PatchFile }
                : file ? new[] { SaveItem.PatchFile, SaveItem.PatcherDependency }
                : new[] { SaveItem.PatcherDependency };
            Assert(Unsaved(w).SequenceEqual(expected), line + ": unsaved " + String.Join(", ", Unsaved(w)));
            w.MapEditor.Undo();
            Assert(w.Session.ModificationCount == targets.Length && Unsaved(w).Length != 0, line + ": Undo");
            w.MapEditor.Redo();
            Assert(
                w.Session.ModificationCount == 0 && Unsaved(w).SequenceEqual(expected),
                line + ": Redo " + String.Join(", ", Unsaved(w))
            );
            Assert(w.MapEditor.Save() == null && Unsaved(w).Length == 0, line + ": Save");
            var kept = asks && choice == EmptyFileChoice.Keep;
            Assert(
                (w.Store.Patch != null) == kept
                    && w.Store.Info.Contains("crankyant/scene-patcher") == (kept && dependency),
                line + ": files after Save"
            );
            Assert(
                asks
                    || w.Store.PatchWrites == 0
                        && w.Store.InfoWrites == 0
                        && w.Store.Patch == patch
                        && w.Store.Info == info,
                line + ": Save writes neither file"
            );
            if (asks)
                continue;
            w.MapEditor.Undo();
            Assert(w.MapEditor.Save() == null && w.Store.Patch != null, line + ": Undo after Save writes the file");
            w.MapEditor.Redo();
            Assert(
                Unsaved(w).SequenceEqual(new[] { SaveItem.PatchFile }) && !w.Session.HasPendingEmptyFileCleanup,
                line + ": Redo with a file on disk only empties it"
            );
        }
    }

    static void DependenciesCompareAsSortedLists()
    {
        string With(string deps) =>
            Doc(Mod("a", "p", "[112,2,3]") + "," + Mod("b", "q", "[160,2,3]") + "," + Mod("c", "r", "[80,2,3]", deps));
        var w = new World(With("[\"a\",\"b\"]"));
        Assert(w.Session.Edit(P, PlacementAt(130), null).Applied, "Edit pending");
        w.Store.Patch = With("[\"b\",\"a\"]");
        Assert(w.MapEditor.Save() == null && w.Store.PatchWrites == 1, "Reordered dependencies equal");
        var g = new World(With("[\"a\",\"a\"]"));
        Assert(
            g.Third.X == -20 && g.Applied.Outcomes["c"].Applied && g.Session.Edit(P, PlacementAt(130), null).Applied,
            "Repeated dependency applies"
        );
        var single = With("[\"a\"]");
        g.Store.Patch = single;
        Assert(
            g.MapEditor.Save() != null
                && g.Session.VersionState == FileVersionState.Changed
                && ReferenceEquals(g.Store.Patch, single),
            "Missing duplicate dependency is external change"
        );
        var kept = new World(With("[\"b\",\"a\",\"b\"]"));
        Assert(
            kept.Session.Edit(P, PlacementAt(130), null).Applied
                && kept.MapEditor.Save() == null
                && String.Join(
                    ",",
                    NotNull(
                            NotNull(NotNull(JObject.Parse(NotNull(kept.Store.Patch))["modifications"])["c"])[
                                "dependsOn"
                            ]
                        )
                        .Select(d => (string?)d)
                ) == "a,b,b",
            "Save sorts dependencies and keeps duplicates"
        );
    }
}
