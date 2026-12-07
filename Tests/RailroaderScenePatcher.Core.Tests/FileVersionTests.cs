// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

static class FileVersionTests {
    static readonly TargetIdentity P = new TargetIdentity("s", "p", "c");
    static readonly Placement At120 = new Placement(new[] { 120.0, 0.0, 0.0 }, new[] { 0.0, 0.0, 0.0, 1.0 });
    static string ModDoc(string path, string id = "same-id") =>
        Doc("\"" + id + "\":{\"target\":{\"scene\":\"s\",\"path\":\"" + path + "\",\"component\":\"c\"},\"active\":false,\"dependsOn\":[]}");
    static (Scene scene, Box box, ActionMapEditor history, PatchEditingSession session) Session(IStorage store, bool withBox = false) {
        var scene = new Scene(); var box = new Box { Position = new[] { 0.0, 0.0, 0.0 }, Rotation = new[] { 0.0, 0.0, 0.0, 1.0 } };
        if (withBox) scene.Objects["p"] = new List<object> { box };
        var history = new ActionMapEditor();
        var session = new PatchEditingSession(new PatchEngine(scene), history, store); history.Session = session;
        return (scene, box, history, session);
    }
    static (MemoryFiles files, ModStorage storage, PatchEditingSession session) MemorySession(string initial) {
        var files = new MemoryFiles(); var storage = new ModStorage("test", files);
        files.Data[storage.PatchPath] = Encoding.UTF8.GetBytes(initial);
        return (files, storage, new PatchEditingSession(new PatchEngine(new Scene()), new NativeMapEditor(), storage));
    }

    public static void Run() {
        RestoredFileDropsTheRepairDiagnosis(); PollDetectsInvalidUtf8AndDeletedBackup();
        DeletedFileCanBeRestored(); FailedBackupCanBeRetried(); RepairCanBecomeReadableOrAbsent();
        RemovalKeepsPendingChoice(); RepairBackupPreservesBytes(); ChangedBackupIsNotRemoved();
        ChangedBackupSurvivesWriteFailure(); LateClickDoesNothing(); VersionChoiceAndBackupLifecycle();
        UseFileAppliesValidEntryBesideMissing(); CorrectedFailedEntryRetries();
    }
    static void VersionChoiceAndBackupLifecycle() {
        var store = new Store { Patch = Doc() }; var (_, _, _, session) = Session(store);
        store.Patch = "{\"modifications\":{},\"sourceMap\":{\"mapId\":\"map\"},\"formatVersion\":1}"; session.VersionRecovery.CheckFileVersion();
        Assert(session.VersionRecovery.VersionState == FileVersionState.None, "Reordering is not an external change");
        store.Patch = DocWith("", "\"extra\":true,"); session.VersionRecovery.CheckFileVersion();
        Assert(session.VersionRecovery.VersionState == FileVersionState.Changed && !session.VersionRecovery.CanSaveForReload && session.VersionRecovery.KeepEditorVersion().Applied, "Changed content requires and applies choice");
        session.Saving.Begin(); Assert(!store.Patch.Contains("extra"), "Keeping editor version overwrites changed file on Save");

        var s2Store = new Store { Patch = Doc() };
        var (_, box, history, s2) = Session(s2Store, withBox: true);
        Assert(s2.Placements.Edit(P, At120, null).Applied, "Edit applies");
        s2Store.Patch = DocWith("", "\"extra\":true,"); s2.VersionRecovery.CheckFileVersion();
        Assert(s2.VersionRecovery.UseFileVersion().Applied && box.X == 0 && !s2.Saving.Outstanding(false).Contains(PatchEditingSession.NativeData), "Using file restores edits and keeps native clean");
        history.Undo(); Assert(box.X == 0 && history.CanRedo && !s2.Saving.Outstanding(false).Contains(PatchEditingSession.NativeData), "Discarded undo is redoable no-op");
        history.Redo(); Assert(box.X == 0 && history.CanUndo && !s2.Saving.Outstanding(false).Contains(PatchEditingSession.NativeData), "Discarded redo is undoable no-op");
        history.NativeEdit(1); Assert(s2.Saving.Outstanding(false).Contains(PatchEditingSession.NativeData), "Native edit is outstanding");
        s2.Saving.CompleteNativeSave(); history.NativeEdit(2); history.Undo();
        Assert(!s2.Saving.Outstanding(false).Contains(PatchEditingSession.NativeData), "Native undo returns to saved state");
        history.Undo(); history.NativeEdit(3);
        Assert(s2.Saving.Outstanding(false).Contains(PatchEditingSession.NativeData), "Divergent native work stays outstanding");

        var backup = new BackupStore { Patch = DocWith("", "\"future\":42,") }; var (_, _, _, bs) = Session(backup);
        backup.Patch = "{\n\"formatVersion\": 99,\n\"modifications\": {}\n}"; bs.VersionRecovery.CheckFileVersion();
        var invalid = backup.Patch;
        Assert(bs.VersionRecovery.VersionState == FileVersionState.Repair && bs.VersionRecovery.ScenePatchFileDiagnostics[0].StartLine == 2 && bs.VersionRecovery.BackupPreview != null
            && bs.VersionRecovery.KeepEditorVersion().Applied && backup.Backup == invalid, "Repair exposes diagnosis and backs up exact changed file");
        backup.Backup = null; bs.VersionRecovery.CheckFileVersion();
        Assert(bs.VersionRecovery.VersionMessage == null && bs.VersionRecovery.VersionState == FileVersionState.None && bs.VersionRecovery.ScenePatchFileDiagnostics[0].StartLine == 2, "Deleting backup clears message without re-entering repair");
        bs.Saving.Begin();
        Assert((backup.Patch.Contains("\"future\": 42") || backup.Patch.Contains("\"future\":42")) && bs.VersionRecovery.VersionMessage == null && bs.VersionRecovery.ScenePatchFileDiagnostics[0].StartLine == 2, "Save retains unknown content and diagnosis");

        var changedBackup = new BackupStore { Patch = Doc() }; var (_, _, _, cs) = Session(changedBackup);
        changedBackup.Patch = "{\n\"formatVersion\":99}"; cs.VersionRecovery.CheckFileVersion(); Assert(cs.VersionRecovery.KeepEditorVersion().Applied, "Invalid version backed up");
        changedBackup.Backup = "changed backup"; cs.VersionRecovery.CheckFileVersion(); Assert(cs.VersionRecovery.VersionState == FileVersionState.None, "Changing backup does not re-enter repair");
        changedBackup.Patch = "{\n\"formatVersion\":98}"; cs.VersionRecovery.CheckFileVersion(); Assert(cs.VersionRecovery.VersionState == FileVersionState.Repair && !cs.VersionRecovery.CanSaveForReload, "Changing original requires new choice");

        backup.Patch = "{\n\"formatVersion\":99}"; bs.VersionRecovery.CheckFileVersion();
        backup.BeforeBackup = () => backup.Patch = "{\n\n\"formatVersion\":98}";
        Assert(!bs.VersionRecovery.KeepEditorVersion().Applied && bs.VersionRecovery.VersionState == FileVersionState.Repair, "Changed file cannot use previous diagnosis for backup");
    }
    static void UseFileAppliesValidEntryBesideMissing() {
        var store = new Store { Patch = Doc() }; var (_, box, _, session) = Session(store, withBox: true);
        store.Patch = Doc("\"missing\":{\"target\":{\"scene\":\"s\",\"path\":\"missing\",\"component\":\"c\"},\"active\":false,\"dependsOn\":[]},\"valid\":{\"target\":{\"scene\":\"s\",\"path\":\"p\",\"component\":\"c\"},\"active\":false,\"dependsOn\":[]}");
        session.VersionRecovery.CheckFileVersion();
        Assert(session.VersionRecovery.UseFileVersion().Applied && !box.Active && !session.VersionRecovery.LastVersionApplication.Outcomes["missing"].Applied && session.VersionRecovery.LastVersionApplication.Outcomes["valid"].Applied, "Unavailable target does not block valid entry");
    }
    static void RestoredFileDropsTheRepairDiagnosis() {
        var original = Doc(); var store = new BackupStore { Patch = original }; var (_, _, _, session) = Session(store);
        store.Patch = "{ \"formatVersion\": 1,\n \"modifications\": { broken"; session.VersionRecovery.CheckFileVersion();
        Assert(session.VersionRecovery.VersionState == FileVersionState.Repair && session.VersionRecovery.ScenePatchFileDiagnostics[0].StartLine == 2, "Unreadable file reports repair line");
        store.Patch = original; session.VersionRecovery.CheckFileVersion();
        Assert(session.VersionRecovery.VersionState == FileVersionState.None && session.VersionRecovery.VersionMessage == null && session.VersionRecovery.ScenePatchFileDiagnostics.Count == 0, "Restored file clears stale diagnosis");
    }
    static void PollDetectsInvalidUtf8AndDeletedBackup() {
        var (files, storage, session) = MemorySession(Doc()); var feedback = new EditFeedback();
        files.Data[storage.PatchPath] = Encoding.UTF8.GetBytes(DocWith("", "\"extra\":true,"));
        feedback.CheckFileVersion(session, "Scene patch file"); Assert(session.VersionRecovery.KeepEditorVersion().Applied, "Fixture choice failed");
        session.Saving.Begin(); feedback.Report("Scene patch file", "Placeholder");
        files.Data[storage.PatchPath] = new byte[] { 0xff }; feedback.CheckFileVersion(session, "Scene patch file");
        var encoding = session.VersionRecovery.ScenePatchFileDiagnostics.Single();
        Assert(session.VersionRecovery.VersionState == FileVersionState.Repair && feedback.Messages.Count == 0 && encoding.StartLine == 0 && encoding.Fragment.Length == 0
            && !String.IsNullOrEmpty(encoding.TechnicalDetail) && !session.VersionRecovery.VersionMessage.Contains(encoding.TechnicalDetail), "Invalid UTF-8 isolates technical detail");
        Assert(session.VersionRecovery.KeepEditorVersion().Applied && session.VersionRecovery.LastBackup != null, "Fixture backup failed");
        feedback.ObserveFileVersion(session, "Scene patch file"); feedback.Report("Scene patch file", "Backup retained.");
        files.Delete(session.VersionRecovery.LastBackup); feedback.CheckFileVersion(session, "Scene patch file");
        Assert(session.VersionRecovery.LastBackup == null && feedback.Messages.Count == 0, "Polling clears deleted backup feedback");
    }
    static void ChangedBackupSurvivesWriteFailure() {
        var (files, storage, session) = MemorySession(Doc());
        files.Data[storage.PatchPath] = Encoding.UTF8.GetBytes("{broken"); session.VersionRecovery.CheckFileVersion();
        var first = session.VersionRecovery.BackupPreview;
        files.AfterWrite = path => { if (path.Contains(".backup-")) { files.Data[path] = Encoding.UTF8.GetBytes("another writer"); throw new InvalidOperationException("write failed"); } };
        var failed = session.VersionRecovery.KeepEditorVersion();
        Assert(!failed.Applied && failed.Error.Contains(first.Replace("/", Path.DirectorySeparatorChar.ToString()))
            && files.Data.Any(p => p.Key.Contains(".backup-") && Encoding.UTF8.GetString(p.Value) == "another writer") && session.VersionRecovery.BackupPreview != first, "Write failure retains other backup and rotates preview");
    }
    static void RepairCanBecomeReadableOrAbsent() {
        var store = new BackupStore { Patch = Doc() }; var (_, _, _, session) = Session(store);
        store.Patch = "{broken"; session.VersionRecovery.CheckFileVersion();
        store.Patch = DocWith("", "\"extra\":true,"); session.VersionRecovery.CheckFileVersion(); Assert(session.VersionRecovery.VersionState == FileVersionState.Changed, "Readable change offers normal choice");
        store.Patch = null; session.VersionRecovery.CheckFileVersion(); Assert(session.VersionRecovery.VersionState == FileVersionState.Repair && session.VersionRecovery.KeepEditorVersion().Applied, "Deletion enters repair and accepts Keep");
    }
    static void RemovalKeepsPendingChoice() {
        var store = new Store { Patch = Doc() }; var (_, box, history, session) = Session(store, withBox: true);
        Assert(session.Placements.Edit(P, null, false).Applied, "Fixture edit failed");
        store.Patch = store.Patch.Replace("\"modifications\"", "\"outside\":true,\"modifications\"");
        session.VersionRecovery.CheckFileVersion(); var outside = store.Patch;
        Assert(session.Settings.Remove(P).Applied && box.Active && session.VersionRecovery.VersionState == FileVersionState.Changed && !session.VersionRecovery.CanSaveForReload && store.Patch == outside, "Removal keeps pending choice and protects file");
        history.Undo(); history.Redo();
        Assert(box.Active && session.VersionRecovery.VersionState == FileVersionState.Changed && !session.VersionRecovery.CanSaveForReload && store.Patch == outside, "Undo and Redo keep pending choice");
    }
    static void RepairBackupPreservesBytes() {
        foreach (var bytes in new[] { new byte[] { 0xef, 0xbb, 0xbf, 0x7b, 0x78 }, new byte[] { 0xff, 0xfe, 0x7b } }) {
            var (files, storage, session) = MemorySession(Doc());
            files.Data[storage.PatchPath] = bytes; session.VersionRecovery.CheckFileVersion();
            Assert(session.VersionRecovery.KeepEditorVersion().Applied && files.Read(session.VersionRecovery.LastBackup).SequenceEqual(bytes), "Repair backup preserves exact bytes");
        }
    }
    static void ChangedBackupIsNotRemoved() {
        var (files, storage, session) = MemorySession(Doc());
        files.Data[storage.PatchPath] = Encoding.UTF8.GetBytes("{broken"); session.VersionRecovery.CheckFileVersion();
        files.AfterWrite = path => { if (path.Contains(".backup-")) { files.Data[storage.PatchPath] = Encoding.UTF8.GetBytes("{changed"); files.AfterWrite = null; } };
        files.BeforeRead = path => { if (path.Contains(".backup-") && files.BackupReads++ == 1) files.Data[path] = Encoding.UTF8.GetBytes("someone else's bytes"); };
        var failed = session.VersionRecovery.KeepEditorVersion();
        var retained = files.Data.Single(p => p.Key.Contains(".backup-") && Encoding.UTF8.GetString(p.Value) == "someone else's bytes").Key;
        Assert(!failed.Applied && failed.Error.Contains(retained), "Changed backup retained and path reported");
    }
    static void FailedBackupCanBeRetried() {
        var (files, storage, session) = MemorySession(Doc());
        files.Data[storage.PatchPath] = Encoding.UTF8.GetBytes("{broken"); session.VersionRecovery.CheckFileVersion();
        var first = session.VersionRecovery.BackupPreview;
        files.AfterWrite = path => { if (path.Contains(".backup-")) { files.Data[storage.PatchPath] = Encoding.UTF8.GetBytes("{changed"); files.AfterWrite = null; } };
        var failed = session.VersionRecovery.KeepEditorVersion();
        Assert(!failed.Applied && !failed.Error.Contains(first.Replace("/", Path.DirectorySeparatorChar.ToString()))
            && !files.Data.Keys.Any(p => p.Contains(".backup-")) && session.VersionRecovery.BackupPreview != first, "Changed original removes failed backup and rotates preview");
        session.VersionRecovery.CheckFileVersion();
        Assert(session.VersionRecovery.KeepEditorVersion().Applied && files.Read(session.VersionRecovery.LastBackup).SequenceEqual(Encoding.UTF8.GetBytes("{changed")), "Retry secures current bytes");
    }
    static void DeletedFileCanBeRestored() {
        var store = new BackupStore { Patch = Doc() }; var (_, _, _, session) = Session(store);
        store.Patch = null; session.VersionRecovery.CheckFileVersion();
        Assert(session.VersionRecovery.VersionState == FileVersionState.Repair && session.VersionRecovery.KeepEditorVersion().Applied && store.Backup == null && session.VersionRecovery.CanSaveForReload, "Keep deleted file needs no backup");
        session.Saving.Begin(); Assert(store.Patch != null, "Save restores deleted file");
    }
    static void LateClickDoesNothing() {
        var store = new Store { Patch = Doc() }; var (_, _, _, session) = Session(store);
        store.Patch = DocWith("", "\"extra\":1,"); session.VersionRecovery.CheckFileVersion();
        var drawn = FilePanelState.Of(session); var version = session.VersionRecovery.ObservedVersion;
        Assert(drawn == FilePanelState.Kind.VersionChoice && !FilePanelState.Late(drawn, version, session)
            && session.VersionRecovery.UseFileVersion().Applied && FilePanelState.Late(drawn, version, session), "Second click after close is late");
        store.Patch = DocWith("", "\"extra\":2,"); session.VersionRecovery.CheckFileVersion();
        Assert(FilePanelState.Of(session) == FilePanelState.Kind.VersionChoice && FilePanelState.Late(drawn, version, session)
            && !FilePanelState.Late(FilePanelState.Of(session), session.VersionRecovery.ObservedVersion, session)
            && FilePanelState.Late(FilePanelState.Kind.VersionChoice, session.VersionRecovery.ObservedVersion, null), "Older version or null session clicks are late");
    }
    static void CorrectedFailedEntryRetries() {
        var scene = new Scene(); var box = new Box { Rotation = new[] { 0.0, 0.0, 0.0, 1.0 } };
        scene.Objects["p"] = new List<object> { box };
        var engine = new PatchEngine(scene); var store = new Store { Patch = ModDoc("missing") };
        Assert(!engine.Apply(store.Patch, "author/mod").Outcomes["same-id"].Applied && !engine.Apply(ModDoc("p"), "author/mod").Outcomes["same-id"].Applied, "Runtime does not auto-retry failed ID");
        var session = new PatchEditingSession(engine, new NativeMapEditor(), store, scenePatchFileKey: "author/mod");
        store.Patch = ModDoc("p"); session.VersionRecovery.CheckFileVersion();
        Assert(session.VersionRecovery.UseFileVersion().Applied && session.VersionRecovery.LastVersionApplication.Outcomes["same-id"].Applied && !box.Active, "Chosen correction retries failed entry");

        scene = new Scene { FailNextApplies = 1, FailRestore = true };
        scene.Objects["p"] = new List<object> { new Box { Rotation = new[] { 0.0, 0.0, 0.0, 1.0 } } };
        var other = new Box { Rotation = new[] { 0.0, 0.0, 0.0, 1.0 } }; scene.Objects["q"] = new List<object> { other };
        engine = new PatchEngine(scene);
        Assert(!engine.Apply(ModDoc("p"), "author/mod").Outcomes["same-id"].Applied, "Injected cleanup failure fails");
        scene.FailRestore = false; store = new Store { Patch = ModDoc("missing") };
        session = new PatchEditingSession(engine, new NativeMapEditor(), store, scenePatchFileKey: "author/mod");
        store.Patch = ModDoc("q"); session.VersionRecovery.CheckFileVersion();
        Assert(session.VersionRecovery.UseFileVersion().Applied && !session.VersionRecovery.LastVersionApplication.Outcomes["same-id"].Applied && other.Active, "Explicit retry stays blocked while earlier cleanup is unverified");
    }
}
