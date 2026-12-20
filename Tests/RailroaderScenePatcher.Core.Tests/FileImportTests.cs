// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

static class FileImportTests
{
    static string Item(string id, string path, double x, string more = "") =>
        "\""
        + id
        + "\":{\"target\":{\"scene\":\"s\",\"path\":\""
        + path
        + "\",\"component\":\"c\"},\"placement\":{\"mode\":\"fixed\",\"position\":["
        + x
        + ",0,0],\"rotation\":[0,0,0,1]}"
        + more
        + ",\"dependsOn\":[]}";

    static bool Clean(PatchEditingSession session)
    {
        var o = session.Outstanding(false);
        return !o.Contains(PatchEditingSession.NativeData) && !o.Contains(PatchEditingSession.PatchData);
    }

    static readonly double[] Identity = { 0.0, 0.0, 0.0, 1.0 };

    static Placement At(double x) => new Placement(new[] { x, 0.0, 0.0 }, Identity);

    static TargetIdentity Target(string path) => new TargetIdentity("s", path, "c");

    sealed class World
    {
        public readonly Scene Scene = new Scene();
        public readonly Dictionary<string, Box> Boxes = new Dictionary<string, Box>();
        public readonly ActionMapEditor History = new ActionMapEditor();
        public readonly Store Store = new Store();
        public readonly PatchEditingSession Session;

        public World(string patch, params string[] paths)
        {
            foreach (var path in paths)
            {
                var box = new Box { Rotation = new[] { 0.0, 0.0, 0.0, 1.0 } };
                Boxes[path] = box;
                Scene.Objects[path] = new List<object> { box };
            }
            Store.Patch = patch;
            var engine = new PatchEngine(Scene);
            if (patch != null)
                engine.Apply(patch);
            Session = new PatchEditingSession(engine, History, Store);
            History.Session = Session;
        }

        public double X(string path) => Boxes[path].X + Scene.Origin;

        public void Outside(string patch)
        {
            Store.Patch = patch;
            Session.CheckFileVersion();
        }
    }

    public static void Run()
    {
        ReformattingTriggersNothing();
        ConflictFreeImportAppliesAsUnsavedWork();
        ImportEqualToFileIsSaved();
        ConflictCasesRequireAChoice();
        FileChoiceDiscardsSteps();
        CancelKeepsTheChoicePending();
        SaveIsRefusedWhileImportIsOpen();
        FailedImportRestoresEverything();
        IncompleteImportGuardsTheAffectedObjects();
        InvalidOrNewerFileOffersNoImport();
        UnknownContentSurvivesImportAndSave();
        SaveDuringSessionCreatesNoConflict();
        SavedEntryChangedOutsideIsAConflict();
        RemovedEntriesAreClassified();
        WhatImportCannotApplyIsReported();
        DependentsAreAppliedAgain();
        OutdatedOverviewCloses();
        FileChangedAgainRefusesApply();
        TargetMovedAwayFromEditedObjectConflicts();
        TopLevelChangesAreListed();
        RemoveAllTakesWhatImportCouldNotApply();
        ImportKeepsTheNumbersOfOtherEdits();
    }

    static void RemoveAllTakesWhatImportCouldNotApply()
    {
        var w = new World(Doc(Item("a", "p", 110)), "p");
        w.Outside(Doc(Item("a", "p", 110) + "," + Item("left", "missing", 140)));
        Assert(w.Session.OpenImport().Applied && w.Session.ApplyImport().Applied, "Fixture import");
        Assert(
            w.Session.RemoveAll(EmptyFileChoice.Keep, w.Session.ObservedVersion).Applied
                && w.Session.ModificationCount == 0
                && w.Boxes["p"].X == 0,
            "Remove all also removes an imported modification without an object"
        );
        w.History.Undo();
        Assert(w.Session.ModificationCount == 2 && w.X("p") == 110, "Undo returns both modifications");
        w.History.Redo();
        Assert(w.Session.ModificationCount == 0 && w.Boxes["p"].X == 0, "Redo removes both again");
    }

    static void ImportKeepsTheNumbersOfOtherEdits()
    {
        const string literal = "110.01234567890123456789";
        var first = Item("a", "p", 110).Replace("[110,", "[" + literal + ",");
        var w = new World(Doc(first), "p", "r");
        Assert(w.Session.Edit(Target("p"), null, false).Applied, "Fixture edit");
        w.Outside(Doc(first + "," + Item("b", "r", 140)));
        Assert(
            w.Session.OpenImport().Applied
                && w.Session.ApplyImport().Applied
                && w.History.Save() == null
                && NotNull(w.Store.Patch).Contains(literal)
                && NotNull(w.Store.Patch).Contains("\"active\": false"),
            "Import keeps the text of a number that the modder didn't change"
        );
    }

    static void FileChangedAgainRefusesApply()
    {
        var w = new World(Doc(Item("a", "p", 110)), "p");
        w.Outside(Doc(Item("a", "p", 117)));
        Assert(w.Session.OpenImport().Applied, "Overview opens");
        var before = w.Session.ScenePatchFileText;
        w.Store.Patch = Doc(Item("a", "p", 118));
        var refused = w.Session.ApplyImport();
        Assert(
            !refused.Applied
                && refused.Error != null
                && w.Session.Import == null
                && w.X("p") == 110
                && w.Session.ScenePatchFileText == before,
            "File changed again refuses Import without changes"
        );
    }

    static void TargetMovedAwayFromEditedObjectConflicts()
    {
        var w = new World(Doc(), "p", "r");
        Assert(
            w.Session.Edit(Target("p"), At(125), null).Applied
                && NotNull(w.Session.ScenePatchFileText).Contains("\"place-p\""),
            "Fixture edit adds place-p"
        );
        w.Outside(Doc(Item("b", "p", 150)));
        Assert(w.Session.OpenImport().Applied, "First overview opens");
        w.Session.ChooseImportVersion(1, false);
        Assert(w.Session.ApplyImport().Applied && w.X("p") == 125, "First Import keeps editor version");
        w.Outside(Doc(Item("b", "r", 150)));
        Assert(w.Session.OpenImport().Applied, "Second overview opens");
        var moved = NotNull(w.Session.Import).Conflicts.SingleOrDefault();
        Assert(
            moved != null
                && moved.Case == ImportConflictCase.SameObject
                && moved.Keys.Contains("b")
                && moved.Keys.Contains("place-p"),
            "Target moving away from edited object conflicts"
        );
    }

    static void TopLevelChangesAreListed()
    {
        var w = new World(Doc(Item("a", "p", 110)), "p");
        w.Outside(DocWith(Item("a", "p", 110), "\"futureTop\":{\"x\":3},"));
        Assert(
            w.Session.OpenImport().Applied
                && NotNull(w.Session.Import).Changes.Single().Kind == ImportChangeKind.New
                && w.Session.ApplyImport().Applied
                && NotNull(w.Session.LastImport).Changes == 1,
            "Top-level change listed and applied"
        );
    }

    static void WhatImportCannotApplyIsReported()
    {
        foreach (
            var (name, added) in new[]
            {
                ("a missing target", Item("left", "missing", 140)),
                ("unsupported content", Item("left", "r", 140, ",\"futureOperation\":true")),
                (
                    "a missing dependency",
                    Item("left", "r", 140).Replace("\"dependsOn\":[]", "\"dependsOn\":[\"nowhere\"]")
                ),
            }
        )
        {
            var w = new World(Doc(Item("a", "p", 110)), "p", "r");
            w.Outside(Doc(Item("a", "p", 117) + "," + added));
            Assert(
                w.Session.OpenImport().Applied
                    && w.Session.ApplyImport().Applied
                    && w.X("p") == 117
                    && w.Boxes["r"].X == 0,
                name + ": the other change applies"
            );
            var result = NotNull(w.Session.LastImport);
            Assert(
                result.Changes == 1
                    && result.NotApplied.Single().Key == "left"
                    && NotNull(w.Session.ScenePatchFileText).Contains("\"left\""),
                name + ": the modification is kept, reported and not counted as applied"
            );
        }
    }

    static void DependentsAreAppliedAgain()
    {
        var w = new World(
            Doc(
                Item("base", "p", 110)
                    + ","
                    + Item("dependent", "r", 140).Replace("\"dependsOn\":[]", "\"dependsOn\":[\"base\"]")
            ),
            "p",
            "r"
        );
        Assert(w.X("r") == 140, "Fixture dependent applies");
        w.Outside(Doc(Item("dependent", "r", 140).Replace("\"dependsOn\":[]", "\"dependsOn\":[\"base\"]")));
        Assert(
            w.Session.OpenImport().Applied
                && w.Session.ApplyImport().Applied
                && w.Boxes["r"].X == 0
                && NotNull(w.Session.LastImport).NotApplied.Single().Key == "dependent",
            "Dependent whose prerequisite left stops applying and is reported"
        );
    }

    static void OutdatedOverviewCloses()
    {
        var w = new World(Doc(Item("a", "p", 110)), "p");
        w.Outside(Doc(Item("a", "p", 117)));
        Assert(w.Session.OpenImport().Applied, "Overview opens");
        w.Outside(Doc(Item("a", "p", 118)));
        Assert(
            w.Session.Import == null && w.Session.ImportOutdated && w.Session.VersionState == FileVersionState.Changed,
            "File change closes outdated overview"
        );
    }

    static void ReformattingTriggersNothing()
    {
        var w = new World(Doc(Item("a", "p", 110)), "p");
        w.Outside(
            "{ \"modifications\": { \"a\": { \"dependsOn\": [], \"placement\": { \"rotation\": [0,0,0,1], \"position\": [110.0,0,0], \"mode\": \"fixed\" }, \"target\": { \"component\": \"c\", \"path\": \"p\", \"scene\": \"s\" } } },\n  \"sourceMap\": { \"mapId\": \"map\" }, \"formatVersion\": 1 }"
        );
        Assert(
            w.Session.VersionState == FileVersionState.None && !w.Session.OpenImport().Applied,
            "Reformatting triggers no change or import"
        );
    }

    static void ConflictFreeImportAppliesAsUnsavedWork()
    {
        var w = new World(Doc(Item("a", "p", 110)), "p", "q", "r");
        var s = w.Session;
        Assert(s.Edit(Target("q"), At(130), null).Applied, "Fixture edit of q");
        var undoBefore = w.History.UndoGroups.Count;
        var file = Doc(Item("a", "p", 115) + "," + Item("b", "r", 140));
        w.Outside(file);
        Assert(
            s.VersionState == FileVersionState.Changed
                && s.OpenImport().Applied
                && s.Import != null
                && s.Import.Conflicts.Count == 0
                && s.Import.Changes.Single(c => c.Key == "a").Kind == ImportChangeKind.Changed
                && s.Import.Changes.Single(c => c.Key == "b").Kind == ImportChangeKind.New
                && w.X("p") == 110
                && w.Boxes["r"].X == 0,
            "Overview opens without mutating"
        );
        Assert(
            s.ApplyImport().Applied
                && w.X("p") == 115
                && w.X("r") == 140
                && w.X("q") == 130
                && w.Store.Patch == file
                && w.Store.PatchWrites == 0
                && s.VersionState == FileVersionState.None
                && s.Import == null
                && s.Outstanding(false).Contains(PatchEditingSession.PatchData)
                && w.History.UndoGroups.Count == undoBefore,
            "Import applies without write or history step"
        );
        w.History.Undo();
        Assert(w.X("q") != 130 && w.X("p") == 115 && w.X("r") == 140, "Undo reverses only session edit");
        w.History.Redo();
        Assert(w.X("q") == 130 && s.CheckBeforeSave().Allowed, "Redo reapplies session edit");
        w.History.Save();
        Assert(
            NotNull(w.Store.Patch).Contains("\"b\"")
                && NotNull(w.Store.Patch).Contains("place-q")
                && !s.Outstanding(false).Contains(PatchEditingSession.PatchData),
            "Save writes imported and session work"
        );
    }

    static void ImportEqualToFileIsSaved()
    {
        var w = new World(Doc(Item("a", "p", 110)), "p");
        w.Outside(Doc(Item("a", "p", 118)));
        Assert(
            w.Session.OpenImport().Applied && w.Session.ApplyImport().Applied && Clean(w.Session),
            "Import matching file is Saved"
        );
    }

    static void ConflictCasesRequireAChoice()
    {
        foreach (
            var (initial, outside, keys, expectedCase, useFile, expectedX) in new[]
            {
                (
                    Doc(Item("a", "p", 110)),
                    Doc(Item("a", "p", 119)),
                    new[] { "a" },
                    ImportConflictCase.EditedInBoth,
                    false,
                    125.0
                ),
                (
                    Doc(),
                    Doc(Item("other", "p", 150)),
                    new[] { "other", "place-p" },
                    ImportConflictCase.SameObject,
                    true,
                    150.0
                ),
                (
                    Doc(),
                    Doc(Item("place-p", "p", 160)),
                    new[] { "place-p" },
                    ImportConflictCase.NewOnBothSides,
                    false,
                    125.0
                ),
            }
        )
        {
            var w = new World(initial, "p");
            var s = w.Session;
            Assert(s.Edit(Target("p"), At(125), null).Applied, "Fixture edit");
            w.Outside(outside);
            Assert(s.OpenImport().Applied && NotNull(s.Import).Changes.Count == 0, "Overview opens with conflict");
            var conflict = NotNull(s.Import).Conflicts.Single();
            Assert(
                conflict.Case == expectedCase && keys.All(k => conflict.Keys.Contains(k)),
                "Conflict matches " + expectedCase
            );
            var refused = s.ApplyImport();
            Assert(
                !refused.Applied && refused.Error == NotNull(s.Import).ApplyRefusal && w.X("p") == 125,
                "Unresolved conflict refuses ApplyImport"
            );
            s.ChooseImportVersion(conflict.Number, useFile);
            Assert(s.ApplyImport().Applied && w.X("p") == expectedX, "Chosen version applies");
            if (useFile)
            {
                Assert(
                    !NotNull(s.ScenePatchFileText).Contains("place-p") && Clean(s),
                    "File choice replaces editor entry and cleans"
                );
                w.History.Undo();
                Assert(w.X("p") == expectedX, "Discarded undo never overwrites imported value");
            }
            else if (expectedCase == ImportConflictCase.EditedInBoth)
            {
                Assert(
                    s.Outstanding(false).Contains(PatchEditingSession.PatchData),
                    "Editor choice keeps unsaved status"
                );
                w.Outside(Doc(Item("a", "p", 121)));
                Assert(
                    s.OpenImport().Applied
                        && NotNull(s.Import).Conflicts.SingleOrDefault()?.Case == ImportConflictCase.EditedInBoth,
                    "Editor choice keeps steps, so a later file change conflicts again"
                );
                s.CancelImport();
                w.History.Undo();
                Assert(w.X("p") == 110, "Kept entry step still undoes");
            }
        }
    }

    static void FileChoiceDiscardsSteps()
    {
        var w = new World(Doc(Item("a", "p", 110)), "p");
        var s = w.Session;
        Assert(s.Edit(Target("p"), At(125), null).Applied, "Fixture edit");
        w.Outside(Doc(Item("a", "p", 119)));
        Assert(s.OpenImport().Applied, "Overview opens");
        s.ChooseImportVersion(NotNull(s.Import).Conflicts.Single().Number, true);
        Assert(s.ApplyImport().Applied && w.X("p") == 119 && Clean(s), "File choice cleans");
        var undo = w.History.UndoGroups.Count;
        w.History.Undo();
        Assert(w.X("p") == 119 && w.History.CanRedo && Clean(s), "Undo of discarded step is no-op");
        w.History.Redo();
        Assert(w.X("p") == 119 && w.History.UndoGroups.Count == undo && Clean(s), "Redo of discarded step is no-op");
        w.Outside(Doc(Item("a", "p", 121)));
        Assert(
            s.OpenImport().Applied && NotNull(s.Import).Conflicts.Count == 0,
            "File choice discards steps, so a later file change imports without a conflict"
        );
    }

    static void CancelKeepsTheChoicePending()
    {
        var w = new World(Doc(Item("a", "p", 110)), "p");
        Assert(w.Session.Edit(Target("p"), At(125), null).Applied, "Fixture edit");
        var file = Doc(Item("a", "p", 119));
        w.Outside(file);
        Assert(w.Session.OpenImport().Applied, "Overview opens");
        w.Session.ChooseImportVersion(1, true);
        w.Session.CancelImport();
        Assert(
            w.Session.Import == null
                && w.Session.VersionState == FileVersionState.Changed
                && w.X("p") == 125
                && w.Store.Patch == file
                && w.Session.CheckBeforeSave() is { Allowed: false } refused
                && refused.Reason == w.Session.VersionMessage,
            "Cancel keeps pending choice and refuses Save"
        );
        Assert(
            w.Session.OpenImport().Applied && NotNull(w.Session.Import).Conflicts.Single().UseFile == null,
            "Reopened overview starts without cancelled choices"
        );
    }

    static void SaveIsRefusedWhileImportIsOpen()
    {
        var w = new World(Doc(Item("a", "p", 110)), "p");
        w.Outside(Doc(Item("a", "p", 119)));
        Assert(w.Session.OpenImport().Applied, "Overview opens");
        var patch = w.Store.Patch;
        var nativeWrites = w.History.NativeWrites;
        Assert(
            !w.Session.CheckBeforeSave().Allowed
                && w.History.Save() != null
                && w.Store.Patch == patch
                && w.Store.PatchWrites == 0
                && w.History.NativeWrites == nativeWrites,
            "Open Import refuses Save without writes"
        );
    }

    static void FailedImportRestoresEverything()
    {
        var w = new World(Doc(Item("a", "p", 110)), "p", "r");
        var before = w.Session.ScenePatchFileText;
        w.Outside(Doc(Item("a", "p", 117) + "," + Item("b", "r", 140)));
        Assert(w.Session.OpenImport().Applied, "Overview opens");
        w.Scene.FailingTarget = w.Boxes["r"];
        var failed = w.Session.ApplyImport();
        w.Scene.FailingTarget = null;
        Assert(
            !failed.Applied
                && w.X("p") == 110
                && w.Boxes["r"].X == 0
                && w.Session.ScenePatchFileText == before
                && w.Session.Import != null
                && w.Session.VersionState == FileVersionState.Changed,
            "Failed Import restores scene, file, and keeps overview open"
        );
    }

    static void IncompleteImportGuardsTheAffectedObjects()
    {
        var w = new World(Doc(Item("a", "p", 110)), "p");
        var before = w.Session.ScenePatchFileText;
        w.Outside(Doc(Item("a", "p", 117)));
        Assert(w.Session.OpenImport().Applied, "Overview opens");
        w.Scene.FailApply = w.Scene.FailRestore = true;
        var failed = w.Session.ApplyImport();
        Assert(
            !failed.Applied
                && failed.Failure == FailureKind.IncompleteCleanup
                && w.X("p") == 117
                && w.Session.ScenePatchFileText == before
                && w.Session.GuardOutcome(Target("p"))?.Failure == FailureKind.Blocked
                && w.Session.RemainingState(Target("p")).Count > 0,
            "Incomplete Import guards target"
        );
        w.Scene.FailApply = w.Scene.FailRestore = false;
        w.Session.CancelImport();
        Assert(
            w.Session.Recheck(Target("p")).Applied && w.X("p") == 110 && w.Session.GuardOutcome(Target("p")) == null,
            "Recheck restores editor state and clears guard"
        );
    }

#if SCENE_PATCHER_FAULTS
    internal static void InjectedImportFaultIsHandledOnce()
    {
        foreach (
            var (point, failure, position) in new[]
            {
                (FaultInjection.AfterMutation, FailureKind.Restored, 110),
                (FaultInjection.DuringRestoration, FailureKind.IncompleteCleanup, 117),
            }
        )
        {
            var w = new World(Doc(Item("a", "p", 110)), "p");
            w.Outside(Doc(Item("a", "p", 117)));
            Assert(w.Session.OpenImport().Applied, "Overview opens");
            FaultInjection.Arm(point);
            var failed = w.Session.ApplyImport();
            Assert(
                !failed.Applied && failed.Failure == failure && w.X("p") == position && FaultInjection.Armed == null,
                "Injected fault handled once at " + point
            );
            if (failure == FailureKind.IncompleteCleanup)
            {
                w.Session.CancelImport();
                Assert(
                    w.Session.Recheck(Target("p")).Applied && w.X("p") == 110 && w.Session.OpenImport().Applied,
                    "Recheck releases guard so Import reopens"
                );
            }
            w.Scene.FailApply = true;
            Assert(
                w.Session.ApplyImport().Failure == FailureKind.Restored && w.X("p") == 110,
                "Next attempt restores after injected fault"
            );
        }
    }
#endif

    static void InvalidOrNewerFileOffersNoImport()
    {
        var w = new World(Doc(Item("a", "p", 110)), "p");
        foreach (
            var (patch, versionProblem) in new[]
            {
                ("{broken", false),
                (Doc(Item("a", "p", 119)).Replace("\"formatVersion\":1", "\"formatVersion\":2"), true),
                ("{\"sourceMap\":{\"mapId\":5},\"modifications\":[1]}", true),
                ("{\"formatVersion\":\"one\",\"sourceMap\":{\"mapId\":5},\"modifications\":[1]}", true),
                ("{\"formatVersion\":2,\"sourceMap\":{\"mapId\":5},\"modifications\":[1", true),
            }
        )
        {
            w.Outside(patch);
            Assert(
                w.Session.VersionState == FileVersionState.Repair
                    && !w.Session.OpenImport().Applied
                    && w.Session.Import == null,
                "Repair state offers no Import"
            );
            if (versionProblem)
                Assert(
                    w.Session.ScenePatchFileDiagnostics.Single().Path == "formatVersion",
                    "Format version checked first"
                );
        }
        w.Outside(Doc(Item("a", "p", 119)));
        Assert(w.Session.OpenImport().Applied, "Readable file offers Import again");
        w.Outside("{broken");
        Assert(w.Session.Import == null, "Repair state closes open overview");
    }

    static void UnknownContentSurvivesImportAndSave()
    {
        var w = new World(Doc(Item("a", "p", 110)), "p");
        w.Outside(
            DocWith(
                Item("a", "p", 110) + "," + Item("future", "p", 120, ",\"futureOperation\":true"),
                "\"futureTop\":{\"x\":3},"
            )
        );
        Assert(
            w.Session.OpenImport().Applied
                && NotNull(w.Session.Import).Changes.Any(c => c.Key == "future")
                && w.Session.ApplyImport().Applied
                && w.X("p") == 110,
            "Unknown content imported without execution"
        );
        w.Session.Edit(Target("p"), At(111), null);
        w.History.Save();
        Assert(
            NotNull(w.Store.Patch).Contains("futureTop") && NotNull(w.Store.Patch).Contains("futureOperation"),
            "Unknown content survives Import and Save"
        );
    }

    static void SaveDuringSessionCreatesNoConflict()
    {
        var w = new World(Doc(Item("a", "p", 110)), "p", "r");
        Assert(w.Session.Edit(Target("p"), At(125), null).Applied, "Fixture edit");
        w.History.Save();
        w.Outside(Doc(Item("a", "p", 125) + "," + Item("b", "r", 140)));
        Assert(
            w.Session.VersionState == FileVersionState.Changed
                && w.Session.OpenImport().Applied
                && NotNull(w.Session.Import).Conflicts.Count == 0
                && NotNull(w.Session.Import).Changes.Single().Key == "b",
            "Save creates no conflict"
        );
    }

    static void SavedEntryChangedOutsideIsAConflict()
    {
        var w = new World(Doc(Item("a", "p", 110)), "p");
        Assert(w.Session.Edit(Target("p"), At(125), null).Applied, "Fixture edit");
        w.History.Save();
        Assert(!w.Session.Outstanding(false).Contains(PatchEditingSession.PatchData), "Session edit is saved");
        w.Outside(Doc(Item("a", "p", 126)));
        Assert(
            w.Session.OpenImport().Applied
                && NotNull(w.Session.Import).Conflicts.Single().Case == ImportConflictCase.EditedInBoth,
            "Saved entry changed outside conflicts"
        );
    }

    static void RemovedEntriesAreClassified()
    {
        var w = new World(Doc(Item("a", "p", 110) + "," + Item("b", "r", 140)), "p", "r");
        w.Outside(Doc(Item("a", "p", 110)));
        Assert(
            w.Session.OpenImport().Applied
                && NotNull(w.Session.Import).Changes.Single().Kind == ImportChangeKind.Removed
                && w.Session.ApplyImport().Applied
                && w.Boxes["r"].X == 0
                && Clean(w.Session),
            "Removal classified, applied, and clean"
        );
    }
}
