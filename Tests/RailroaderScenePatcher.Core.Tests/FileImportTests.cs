// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

// Import of outside changes into a running session: classification against the session's start state and the text last
// read or written, conflict recognition, atomic application with restoration, Cancel, Save refusal and invalid files.
static class FileImportTests {
    sealed class History : NativeMapEditor, INativeHistoryActions { }
    static void Assert(bool value, string message) { if (!value) throw new Exception(message); }
    static string Doc(string items, string extra = "") => "{\"formatVersion\":1,\"sourceMap\":{\"mapId\":\"map\"}," + extra + "\"modifications\":{" + items + "}}";
    static string Item(string id, string path, double x, string more = "") =>
        "\"" + id + "\":{\"target\":{\"scene\":\"s\",\"path\":\"" + path + "\",\"component\":\"c\"},\"placement\":{\"mode\":\"fixed\",\"position\":[" + x + ",0,0],\"rotation\":[0,0,0,1]}" + more + ",\"dependsOn\":[]}";
    // Neither the native title nor the patch status shows unsaved work; dependency metadata is a separate participant.
    static bool Clean(PatchEditingSession session) { var outstanding = session.Outstanding(false); return !outstanding.Contains(PatchEditingSession.NativeData) && !outstanding.Contains(PatchEditingSession.PatchData); }
    static Placement At(double x) => new Placement(new[] { x, 0.0, 0.0 }, new[] { 0.0, 0.0, 0.0, 1.0 });
    static TargetIdentity Target(string path) => new TargetIdentity("s", path, "c");
    sealed class World {
        public readonly Scene Scene = new Scene();
        public readonly Dictionary<string, Box> Boxes = new Dictionary<string, Box>();
        public readonly History History = new History();
        public readonly Store Store = new Store();
        public PatchEditingSession Session;
        public readonly List<string> Notices = new List<string>();
        public World(string patch, params string[] paths) {
            foreach (var path in paths) { var box = new Box { Rotation = new[] { 0.0, 0.0, 0.0, 1.0 } }; Boxes[path] = box; Scene.Objects[path] = new List<object> { box }; }
            Store.Patch = patch;
            var engine = new PatchEngine(Scene);
            if (patch != null) engine.Apply(patch);
            Session = new PatchEditingSession(engine, History, Store); History.Session = Session;
            Session.HistoryNotice = Notices.Add;
        }
        public double X(string path) => Boxes[path].X + Scene.Origin;
        public void Outside(string patch) { Store.Patch = patch; Session.CheckFileVersion(); }
    }
    public static void Run() {
        ReformattingTriggersNothing();
        ConflictFreeImportAppliesAsUnsavedWork();
        ImportEqualToFileIsSaved();
        EditedInBothNeedsAChoice();
        FileChoiceDiscardsSteps();
        SameObjectUnderAnotherKeyConflicts();
        NewKeyOnBothSidesConflicts();
        CancelKeepsTheChoicePending();
        SaveIsRefusedWhileImportIsOpen();
        FailedImportRestoresEverything();
        IncompleteImportGuardsTheAffectedObjects();
        InvalidOrNewerFileOffersNoImport();
        FormatVersionIsCheckedFirst();
        UnknownContentSurvivesImportAndSave();
        SaveDuringSessionCreatesNoConflict();
        SavedEntryChangedOutsideIsAConflict();
        RemovedEntriesAreClassified();
        FilePanelFollowsTheSession();
        UnavailableTargetIsIsolated();
        DependentsAreAppliedAgain();
        OutdatedOverviewCloses();
        FileChangedAgainRefusesApply();
        TargetMovedAwayFromEditedObjectConflicts();
        TopLevelChangesAreListed();
    }
    static void FileChangedAgainRefusesApply() {
        var world = new World(Doc(Item("a", "p", 110)), "p");
        var session = world.Session;
        world.Outside(Doc(Item("a", "p", 117)));
        Assert(session.OpenImport().Applied, "Overview opens");
        var before = session.ScenePatchFileText;
        world.Store.Patch = Doc(Item("a", "p", 118));
        var refused = session.ApplyImport();
        Assert(!refused.Applied && refused.Error.Contains("The file changed after the version choice was shown") && session.Import == null, "A file changed again refuses Import and closes the overview: " + refused.Error);
        Assert(world.X("p") == 110 && session.ScenePatchFileText == before, "The refused Import changes nothing");
    }
    static void TargetMovedAwayFromEditedObjectConflicts() {
        var world = new World(Doc(""), "p", "r");
        var session = world.Session;
        Assert(session.Edit(Target("p"), At(125), null).Applied && session.HasSteps("place-p"), "Fixture edit adds place-p with steps");
        // A first Import keeps the editor version against the file's entry b for p, so b for p is the text last read.
        world.Outside(Doc(Item("b", "p", 150)));
        Assert(session.OpenImport().Applied, "First overview opens");
        session.ChooseImportVersion(1, false);
        Assert(session.ApplyImport().Applied && world.X("p") == 125, "First Import keeps the editor version");
        // The file then moves b away from p, the object the session edited.
        world.Outside(Doc(Item("b", "r", 150)));
        Assert(session.OpenImport().Applied, "Second overview opens");
        var moved = session.Import.Conflicts.SingleOrDefault();
        Assert(moved != null && moved.Case == ImportConflictCase.SameObject && moved.Keys.Contains("b") && moved.Keys.Contains("place-p"), "An entry whose target moves away from an object the session edited is a conflict");
    }
    static void TopLevelChangesAreListed() {
        var world = new World(Doc(Item("a", "p", 110)), "p");
        world.Outside(Doc(Item("a", "p", 110), "\"futureTop\":{\"x\":3},"));
        Assert(world.Session.OpenImport().Applied, "Overview opens");
        var change = world.Session.Import.Changes.Single();
        Assert(change.Kind == ImportChangeKind.New, "A top-level change is listed");
        Assert(world.Session.ApplyImport().Applied && world.Session.LastImport.Changes == 1, "The top-level change counts as applied");
    }
    static void UnavailableTargetIsIsolated() {
        var world = new World(Doc(Item("a", "p", 110)), "p");
        world.Outside(Doc(Item("a", "p", 117) + "," + Item("gone", "missing", 140)));
        Assert(world.Session.OpenImport().Applied, "Overview opens");
        var applied = world.Session.ApplyImport();
        Assert(applied.Applied && world.X("p") == 117 && world.Session.LastImport.NotApplied.Single().StartsWith("gone"), "An unavailable target is an isolated failure: " + applied.Error);
        Assert(world.Session.ScenePatchFileText.Contains("\"gone\""), "The entry stays in the scene patch file");
    }
    static void DependentsAreAppliedAgain() {
        var world = new World(Doc(Item("base", "p", 110) + "," + Item("dependent", "r", 140).Replace("\"dependsOn\":[]", "\"dependsOn\":[\"base\"]")), "p", "r");
        Assert(world.X("r") == 140, "Fixture dependent applies");
        world.Outside(Doc(Item("dependent", "r", 140).Replace("\"dependsOn\":[]", "\"dependsOn\":[\"base\"]")));
        Assert(world.Session.OpenImport().Applied && world.Session.ApplyImport().Applied, "Import applies");
        Assert(world.Boxes["r"].X == 0, "An entry whose dependency left stops taking effect in the scene too");
    }
    static void OutdatedOverviewCloses() {
        var world = new World(Doc(Item("a", "p", 110)), "p");
        world.Outside(Doc(Item("a", "p", 117)));
        Assert(world.Session.OpenImport().Applied, "Overview opens");
        world.Outside(Doc(Item("a", "p", 118)));
        Assert(world.Session.Import == null && world.Session.ImportOutdated && world.Session.VersionState == FileVersionState.Changed, "A file changed again closes the outdated overview");
    }
    static void ReformattingTriggersNothing() {
        var world = new World(Doc(Item("a", "p", 110)), "p");
        world.Outside("{ \"modifications\": { \"a\": { \"dependsOn\": [], \"placement\": { \"rotation\": [0,0,0,1], \"position\": [110.0,0,0], \"mode\": \"fixed\" }, \"target\": { \"component\": \"c\", \"path\": \"p\", \"scene\": \"s\" } } },\n  \"sourceMap\": { \"mapId\": \"map\" }, \"formatVersion\": 1 }");
        Assert(world.Session.VersionState == FileVersionState.None, "Reformatting alone is no outside change");
        Assert(!world.Session.OpenImport().Applied, "Import needs a pending version choice");
    }
    static void ConflictFreeImportAppliesAsUnsavedWork() {
        var world = new World(Doc(Item("a", "p", 110)), "p", "q", "r");
        var session = world.Session;
        Assert(session.Edit(Target("q"), At(130), null).Applied, "Fixture edit of q");
        var undoBefore = world.History.UndoGroups.Count;
        var file = Doc(Item("a", "p", 115) + "," + Item("b", "r", 140));
        world.Outside(file);
        Assert(session.VersionState == FileVersionState.Changed, "A changed file needs a choice");
        var open = session.OpenImport();
        Assert(open.Applied && session.Import != null, "Import opens an overview: " + open.Error);
        var changes = session.Import.Changes;
        Assert(session.Import.Conflicts.Count == 0, "Entries without steps in this session are no conflict");
        Assert(changes.Count == 2 && changes.Single(c => c.Key == "a").Kind == ImportChangeKind.Changed && changes.Single(c => c.Key == "b").Kind == ImportChangeKind.New, "Changes are classified as new and changed");
        Assert(changes.Single(c => c.Key == "a").Description.Contains("placement"), "A change says what it does: " + changes.Single(c => c.Key == "a").Description);
        Assert(world.X("p") == 110 && world.Boxes["r"].X == 0, "Opening the overview changes nothing");
        var applied = session.ApplyImport();
        Assert(applied.Applied, "Import applies: " + applied.Error);
        Assert(world.X("p") == 115 && world.X("r") == 140 && world.X("q") == 130, "Imported changes apply and the session's own work keeps its value");
        Assert(world.Store.Patch == file && world.Store.PatchWrites == 0, "Import writes nothing; Save stays the only write");
        Assert(session.VersionState == FileVersionState.None && session.Import == null, "Import completes the version choice");
        Assert(session.Outstanding(false).Contains(PatchEditingSession.PatchData), "Work that differs from the file stays unsaved");
        Assert(world.History.UndoGroups.Count == undoBefore, "Import adds no native history step");
        world.History.Undo();
        Assert(world.X("q") != 130 && world.X("p") == 115 && world.X("r") == 140, "One Undo reverses the modder's own last action and leaves imported values");
        world.History.Redo();
        Assert(world.X("q") == 130, "Redo reapplies the modder's own action");
        Assert(session.SaveRefusalBeforeWrite() == null, "Save is available after Import");
        world.History.Save();
        Assert(world.Store.Patch.Contains("\"b\"") && world.Store.Patch.Contains("place-q"), "Save writes the imported and the session's own work");
        Assert(!session.Outstanding(false).Contains(PatchEditingSession.PatchData), "Save leaves no unsaved patch work");
    }
    static void ImportEqualToFileIsSaved() {
        var world = new World(Doc(Item("a", "p", 110)), "p");
        world.Outside(Doc(Item("a", "p", 118)));
        Assert(world.Session.OpenImport().Applied && world.Session.ApplyImport().Applied, "Fixture import");
        Assert(Clean(world.Session), "Patch content equal to the file on disk is Saved and leaves the native title clean");
    }
    static void EditedInBothNeedsAChoice() {
        var world = new World(Doc(Item("a", "p", 110)), "p");
        var session = world.Session;
        Assert(session.Edit(Target("p"), At(125), null).Applied && session.HasSteps("a"), "Fixture edit records a step on the entry");
        world.Outside(Doc(Item("a", "p", 119)));
        Assert(session.OpenImport().Applied, "Overview opens");
        var conflict = session.Import.Conflicts.Single();
        Assert(conflict.Case == ImportConflictCase.EditedInBoth && conflict.Keys.SequenceEqual(new[] { "a" }) && session.Import.Changes.Count == 0, "An entry with steps that changed in the file is a conflict");
        var refused = session.ApplyImport();
        Assert(!refused.Applied && refused.Error == session.Import.ApplyRefusal && world.X("p") == 125, "Each conflict needs a choice before Import applies");
        session.ChooseImportVersion(conflict.Number, false);
        Assert(session.ApplyImport().Applied, "Import applies with the editor version chosen");
        Assert(world.X("p") == 125 && session.HasSteps("a"), "The editor version keeps its value and its steps");
        Assert(session.Outstanding(false).Contains(PatchEditingSession.PatchData), "The kept editor version differs from the file and is unsaved");
        world.History.Undo();
        Assert(world.X("p") == 110, "A kept entry's step still undoes");
    }
    static void FileChoiceDiscardsSteps() {
        var world = new World(Doc(Item("a", "p", 110)), "p");
        var session = world.Session;
        Assert(session.Edit(Target("p"), At(125), null).Applied, "Fixture edit");
        world.Outside(Doc(Item("a", "p", 119)));
        Assert(session.OpenImport().Applied, "Overview opens");
        session.ChooseImportVersion(session.Import.Conflicts.Single().Number, true);
        Assert(session.ApplyImport().Applied, "Import applies with the file version chosen");
        Assert(world.X("p") == 119 && !session.HasSteps("a"), "The file version replaces the entry and discards its work");
        Assert(Clean(session), "After a file choice equal to the file, patch and native work are saved");
        var undo = world.History.UndoGroups.Count;
        world.History.Undo();
        Assert(world.X("p") == 119 && world.History.CanRedo && world.Notices.Count == 1, "Undo of a discarded step changes nothing, stays redoable and shows a message");
        Assert(Clean(session), "Undo of a discarded step leaves the native title clean");
        world.History.Redo();
        Assert(world.X("p") == 119 && world.History.UndoGroups.Count == undo && world.Notices.Count == 2, "Redo of a discarded step changes nothing, stays undoable and shows a message");
    }
    static void SameObjectUnderAnotherKeyConflicts() {
        var world = new World(Doc(""), "p");
        var session = world.Session;
        Assert(session.Edit(Target("p"), At(125), null).Applied && session.HasSteps("place-p"), "Fixture edit adds an entry with steps");
        world.Outside(Doc(Item("other", "p", 150)));
        Assert(session.OpenImport().Applied, "Overview opens");
        var conflict = session.Import.Conflicts.Single();
        Assert(conflict.Case == ImportConflictCase.SameObject && conflict.Keys.Contains("other") && conflict.Keys.Contains("place-p"), "One object changed under different keys on both sides is a conflict");
        session.ChooseImportVersion(conflict.Number, true);
        Assert(session.ApplyImport().Applied, "Import applies");
        Assert(world.X("p") == 150 && !session.ScenePatchFileText.Contains("place-p") && Clean(session), "The file version replaces the editor's entry for that object");
        world.History.Undo();
        Assert(world.X("p") == 150, "Undo of the discarded step never overwrites the imported value");
    }
    static void NewKeyOnBothSidesConflicts() {
        var world = new World(Doc(""), "p");
        var session = world.Session;
        Assert(session.Edit(Target("p"), At(125), null).Applied, "Fixture edit");
        world.Outside(Doc(Item("place-p", "p", 160)));
        Assert(session.OpenImport().Applied && session.Import.Conflicts.Count == 1 && session.Import.Conflicts[0].Case == ImportConflictCase.NewOnBothSides && session.Import.Changes.Count == 0, "A new key with different content on both sides is a conflict");
        session.ChooseImportVersion(1, false);
        Assert(session.ApplyImport().Applied && world.X("p") == 125, "The editor version keeps its content");
    }
    static void CancelKeepsTheChoicePending() {
        var world = new World(Doc(Item("a", "p", 110)), "p");
        var session = world.Session;
        Assert(session.Edit(Target("p"), At(125), null).Applied, "Fixture edit");
        var file = Doc(Item("a", "p", 119));
        world.Outside(file);
        Assert(session.OpenImport().Applied, "Overview opens");
        session.ChooseImportVersion(1, true);
        session.CancelImport();
        Assert(session.Import == null && session.VersionState == FileVersionState.Changed && world.X("p") == 125 && world.Store.Patch == file, "Cancel discards the choices, changes nothing and leaves the version choice pending");
        Assert(session.SaveRefusalBeforeWrite() == session.VersionMessage, "After Cancel, Save is refused for the pending choice");
        Assert(session.OpenImport().Applied && session.Import.Conflicts.Single().UseFile == null, "A new overview starts without the cancelled choices");
    }
    static void SaveIsRefusedWhileImportIsOpen() {
        var world = new World(Doc(Item("a", "p", 110)), "p");
        world.Outside(Doc(Item("a", "p", 119)));
        Assert(world.Session.OpenImport().Applied, "Overview opens");
        var patch = world.Store.Patch; var nativeWrites = world.History.NativeWrites;
        Assert(world.Session.SaveRefusalBeforeWrite() == "An import is open in Scene Patcher. Click Import or Cancel first.",
            "Save is refused with the visible actions while the Import panel is open");
        var result = world.History.Save();
        Assert(result != null && world.Store.Patch == patch && world.Store.PatchWrites == 0 && world.History.NativeWrites == nativeWrites, "The refused Save writes nothing");
    }
    static void FailedImportRestoresEverything() {
        var world = new World(Doc(Item("a", "p", 110)), "p", "r");
        var session = world.Session;
        var before = session.ScenePatchFileText;
        world.Outside(Doc(Item("a", "p", 117) + "," + Item("b", "r", 140)));
        Assert(session.OpenImport().Applied, "Overview opens");
        world.Scene.FailingTarget = world.Boxes["r"];
        var failed = session.ApplyImport();
        world.Scene.FailingTarget = null;
        Assert(!failed.Applied, "A failed change isn't applied: " + failed.Error);
        Assert(world.X("p") == 110 && world.Boxes["r"].X == 0 && session.ScenePatchFileText == before, "A failed Import restores every object and the scene patch file");
        Assert(session.Import != null && session.VersionState == FileVersionState.Changed, "The overview stays open after a failure");
    }
    static void IncompleteImportGuardsTheAffectedObjects() {
        var world = new World(Doc(Item("a", "p", 110)), "p");
        var session = world.Session;
        var before = session.ScenePatchFileText;
        world.Outside(Doc(Item("a", "p", 117)));
        Assert(session.OpenImport().Applied, "Overview opens");
        world.Scene.FailApply = world.Scene.FailRestore = true;

        var failed = session.ApplyImport();

        Assert(!failed.Applied && failed.Failure == FailureKind.IncompleteCleanup && world.X("p") == 117 && session.ScenePatchFileText == before,
            "Import keeps the prior document and reports incomplete cleanup when the changed object cannot be restored: " + failed.Error);
        Assert(session.GuardOutcome(Target("p"))?.Failure == FailureKind.Blocked && session.RemainingState(Target("p")).Count > 0,
            "The changed object stays guarded and exposes its remaining state");
        world.Scene.FailApply = world.Scene.FailRestore = false;
        session.CancelImport();
        Assert(session.Recheck(Target("p")).Applied && world.X("p") == 110 && session.GuardOutcome(Target("p")) == null,
            "Recheck restores the state from the editor version and clears the guard");
    }
#if SCENE_PATCHER_FAULTS
    internal static void InjectedImportFaultIsHandledOnce() {
        foreach (var (point, failure, position) in new[] {
            (FaultInjection.AfterMutation, FailureKind.Restored, 110),
            (FaultInjection.DuringRestoration, FailureKind.IncompleteCleanup, 117)
        }) {
            var world = new World(Doc(Item("a", "p", 110)), "p");
            var session = world.Session;
            world.Outside(Doc(Item("a", "p", 117)));
            Assert(session.OpenImport().Applied, "Overview opens");
            FaultInjection.Arm(point);
            var failed = session.ApplyImport();
            Assert(!failed.Applied && failed.Failure == failure && world.X("p") == position && FaultInjection.Armed == null,
                "The injected Import fault is handled once at " + point + ": " + failed.Error);
            if (failure == FailureKind.IncompleteCleanup) {
                session.CancelImport();
                Assert(session.Recheck(Target("p")).Applied && world.X("p") == 110 && session.OpenImport().Applied,
                    "Recheck releases the guard, then Import can reopen");
            }
            world.Scene.FailApply = true;
            Assert(session.ApplyImport().Failure == FailureKind.Restored && world.X("p") == 110,
                "The next attempt can restore after the injected fault");
        }
    }
#endif
    static void InvalidOrNewerFileOffersNoImport() {
        var world = new World(Doc(Item("a", "p", 110)), "p");
        world.Outside("{broken");
        Assert(world.Session.VersionState == FileVersionState.Repair && !world.Session.OpenImport().Applied && world.Session.Import == null, "An invalid file needs repair and offers no Import");
        world.Outside(Doc(Item("a", "p", 119)).Replace("\"formatVersion\":1", "\"formatVersion\":2"));
        Assert(world.Session.VersionState == FileVersionState.Repair && !world.Session.OpenImport().Applied, "A newer format version needs repair and offers no Import");
        world.Outside(Doc(Item("a", "p", 119)));
        Assert(world.Session.OpenImport().Applied, "A readable file offers Import again");
        world.Outside("{broken");
        Assert(world.Session.Import == null, "A file that needs repair closes the open overview");
    }
    // Import checks the declared format version before any other content: a changed file whose version is missing,
    // unrecognized or newer, with other invalid content as well, needs repair for its version and offers no Import.
    static void FormatVersionIsCheckedFirst() {
        var cases = new[] {
            Tuple.Create("{\"sourceMap\":{\"mapId\":5},\"modifications\":[1]}", "Missing format version"),
            Tuple.Create("{\"formatVersion\":\"one\",\"sourceMap\":{\"mapId\":5},\"modifications\":[1]}", "Unrecognized format version"),
            Tuple.Create("{\"formatVersion\":2,\"sourceMap\":{\"mapId\":5},\"modifications\":[1", "Newer format version 2") };
        foreach (var item in cases) {
            var world = new World(Doc(Item("a", "p", 110)), "p");
            world.Outside(item.Item1);
            var session = world.Session;
            Assert(session.VersionState == FileVersionState.Repair && session.VersionMessage.StartsWith("File needs repair: " + item.Item2), "The version decides the repair: " + session.VersionMessage);
            Assert(session.ScenePatchFileDiagnostics.Count == 1 && session.ScenePatchFileDiagnostics[0].Path == "formatVersion" && session.ScenePatchFileDiagnostics[0].Message.StartsWith(item.Item2), "The diagnosis is the version's, not the other content's: " + String.Join(" | ", session.ScenePatchFileDiagnostics.Select(d => d.Path + ": " + d.Message)));
            Assert(!session.OpenImport().Applied && session.Import == null, "A file that needs repair for its version offers no Import");
        }
    }
    static void UnknownContentSurvivesImportAndSave() {
        var world = new World(Doc(Item("a", "p", 110)), "p");
        world.Outside(Doc(Item("a", "p", 110) + "," + Item("future", "p", 120, ",\"futureOperation\":true"), "\"futureTop\":{\"x\":3},"));
        Assert(world.Session.OpenImport().Applied, "Overview opens");
        Assert(world.Session.Import.Changes.Any(c => c.Key == "future" && c.Description.Contains("does not apply")), "Unknown content is named as not applied");
        var applied = world.Session.ApplyImport();
        Assert(applied.Applied && world.X("p") == 110, "Unknown content is kept without execution: " + applied.Error);
        world.Session.Edit(Target("p"), At(111), null);
        world.History.Save();
        Assert(world.Store.Patch.Contains("futureTop") && world.Store.Patch.Contains("futureOperation"), "Unknown content survives Import and a later Save");
    }
    static void SaveDuringSessionCreatesNoConflict() {
        var world = new World(Doc(Item("a", "p", 110)), "p", "r");
        var session = world.Session;
        Assert(session.Edit(Target("p"), At(125), null).Applied, "Fixture edit");
        world.History.Save();
        world.Outside(Doc(Item("a", "p", 125) + "," + Item("b", "r", 140)));
        Assert(session.VersionState == FileVersionState.Changed && session.OpenImport().Applied, "Overview opens: " + session.VersionMessage);
        Assert(session.Import.Conflicts.Count == 0 && session.Import.Changes.Single().Key == "b", "A Save during the session creates no conflict by itself");
    }
    // An outside change to an entry whose session edits were all saved is a conflict: the entry was edited in this session
    // and also changed in the file. The description says that, without suggesting unsaved edits.
    static void SavedEntryChangedOutsideIsAConflict() {
        var world = new World(Doc(Item("a", "p", 110)), "p");
        var session = world.Session;
        Assert(session.Edit(Target("p"), At(125), null).Applied, "Fixture edit");
        world.History.Save();
        Assert(!session.Outstanding(false).Contains(PatchEditingSession.PatchData), "Every session edit is saved");
        world.Outside(Doc(Item("a", "p", 126)));
        Assert(session.OpenImport().Applied, "Overview opens");
        var conflict = session.Import.Conflicts.Single();
        Assert(conflict.Case == ImportConflictCase.EditedInBoth && conflict.Description == "Modification ID a for p was edited in this session and also changed in the file.", "The saved entry's outside change is a conflict with a true description: " + conflict.Description);
        Assert(!conflict.Description.Contains("your edits"), "The description does not suggest unsaved edits");
    }
    static void RemovedEntriesAreClassified() {
        var world = new World(Doc(Item("a", "p", 110) + "," + Item("b", "r", 140)), "p", "r");
        world.Outside(Doc(Item("a", "p", 110)));
        Assert(world.Session.OpenImport().Applied, "Overview opens");
        var removed = world.Session.Import.Changes.Single();
        Assert(removed.Key == "b" && removed.Kind == ImportChangeKind.Removed, "A removal is a change");
        Assert(world.Session.ApplyImport().Applied && world.Boxes["r"].X == 0 && Clean(world.Session), "Import removes the entry and the object returns to its state without it");
    }
    static void FilePanelFollowsTheSession() {
        var world = new World(Doc(Item("a", "p", 110)), "p");
        var session = world.Session;
        Assert(FilePanelState.Of(session) == FilePanelState.Kind.None && FilePanelState.Reason(FilePanelState.Kind.None) == null, "No panel without a pending choice");
        world.Outside(Doc(Item("a", "p", 119)));
        Assert(FilePanelState.Of(session) == FilePanelState.Kind.VersionChoice && FilePanelState.Reason(FilePanelState.Kind.VersionChoice) != null, "A pending choice opens the Version choice panel");
        Assert(EditFeedback.Primary(session, false, false) == EditFeedback.PrimaryMessage.None, "The message area holds no version choice");
        Assert(session.OpenImport().Applied && FilePanelState.Of(session) == FilePanelState.Kind.Import, "Import replaces the choice in the same panel");
        session.CancelImport();
        world.Outside("{broken");
        Assert(FilePanelState.Of(session) == FilePanelState.Kind.Repair && FilePanelState.Reason(FilePanelState.Kind.Repair) != null, "A file that needs repair opens the Repair panel");
    }
}
