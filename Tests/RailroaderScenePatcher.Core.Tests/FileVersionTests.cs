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

static class FileVersionTests
{
    static readonly TargetIdentity P = new TargetIdentity("s", "p", "c");
    static readonly double[] Identity = { 0.0, 0.0, 0.0, 1.0 };
    static readonly Placement At120 = new Placement(new[] { 120.0, 0.0, 0.0 }, new[] { 0.0, 0.0, 0.0, 1.0 });

    static string ModDoc(string path, string id = "same-id") =>
        Doc(
            "\""
                + id
                + "\":{\"target\":{\"scene\":\"s\",\"path\":\""
                + path
                + "\",\"component\":\"c\"},\"active\":false,\"dependsOn\":[]}"
        );

    const string WithPatcher =
        "{\"identifier\":\"author/pack\",\"version\":\"1.0.0\",\"dependencies\":{\"required\":[\"rr/game >=0.6.3\",\"crankyant/scene-patcher >=0.5.0\"]}}";

    static (Scene scene, Box box, ActionMapEditor history, PatchEditingSession session) Session(
        IStorage store,
        bool withBox = false
    )
    {
        var scene = new Scene();
        var box = new Box { Position = new[] { 0.0, 0.0, 0.0 }, Rotation = new[] { 0.0, 0.0, 0.0, 1.0 } };
        if (withBox)
            scene.Objects["p"] = new List<object> { box };
        var history = new ActionMapEditor();
        var session = new PatchEditingSession(new PatchEngine(scene), history, store);
        history.Session = session;
        return (scene, box, history, session);
    }

    static (MemoryFiles files, ModStorage storage, PatchEditingSession session) MemorySession(string initial)
    {
        var files = new MemoryFiles();
        var storage = new ModStorage("test", files);
        files.Data[storage.PatchPath] = Encoding.UTF8.GetBytes(initial);
        return (files, storage, new PatchEditingSession(new PatchEngine(new Scene()), new NativeMapEditor(), storage));
    }

    public static void Run()
    {
        DeletedFileCanBeRestored();
        RepairCanBecomeReadableOrAbsent();
        RemovalKeepsPendingChoice();
        RepairBackupsKeepTheBytesOfEveryWriter();
        FailedBackupsIdentifyTheFileLeftBehind();
        VersionChoiceAndBackupLifecycle();
        UseFileAppliesValidEntryBesideMissing();
        CorrectedFailedEntryRetries();
        FailedReadWithThrowingReserveCancelsCleanupAndImport();
        FilePanelActionsRefuseAFileChangedSinceShown();
        AReviewAfterThePatchersOwnSaveIsAccepted();
        UseFileIgnoresTheOrderOfDependentEntries();
        SaveWritesEditsAfterARefusedFileVersion();
    }

    static void SaveWritesEditsAfterARefusedFileVersion()
    {
        var scene = new Scene();
        scene.Objects["p"] = new List<object> { new Box { Rotation = Identity } };
        var store = new Store();
        var history = new NativeMapEditor();
        var session = new PatchEditingSession(new PatchEngine(scene), history, store);
        history.Session = session;
        Assert(session.Edit(P, null, false).Applied && history.Save() == null, "The first edit is saved");
        Assert(session.Outstanding(false).Count == 0, "Nothing is outstanding after the save");
        var saved = store.Patch;
        store.Patch = Doc();
        session.CheckFileVersion();
        scene.FailNextApplies = 1;
        Assert(!session.UseFileVersion(session.ObservedVersion).Applied, "The file version is refused");
        store.Patch = saved;
        session.CheckFileVersion();
        Assert(session.Edit(P, At120, null).Applied, "The object moves");
        Assert(session.IsDirty(false), "The edit is outstanding");
        Assert(
            history.Save() == null && ScenePatchFile.SameContent(store.Patch, session.ScenePatchFileText),
            "The save writes the edit"
        );
    }

    static void UseFileIgnoresTheOrderOfDependentEntries()
    {
        const string Alpha =
            "\"alpha\":{\"target\":{\"scene\":\"s\",\"path\":\"p\",\"component\":\"c\"},\"active\":false,\"dependsOn\":[]}";
        const string Beta =
            "\"beta\":{\"target\":{\"scene\":\"s\",\"path\":\"q\",\"component\":\"c\"},\"active\":false,\"dependsOn\":[\"alpha\"]}";
        foreach (
            var (line, current) in new[]
            {
                ("dependency first", Doc(Alpha, Beta)),
                ("dependent first", Doc(Beta, Alpha)),
            }
        )
        {
            var scene = new Scene();
            var p = new Box { Rotation = new[] { 0.0, 0, 0, 1 } };
            var q = new Box { Rotation = new[] { 0.0, 0, 0, 1 } };
            scene.Objects["p"] = new List<object> { p };
            scene.Objects["q"] = new List<object> { q };
            var engine = new PatchEngine(scene);
            Assert(
                engine.Apply(current, "author/pack").Outcomes.Values.All(o => o.Applied) && !p.Active && !q.Active,
                line + ": both entries apply"
            );
            var store = new Store { Patch = current };
            var history = new ActionMapEditor();
            var session = new PatchEditingSession(engine, history, store, LoadedMod.PatcherId, "author/pack");
            history.Session = session;
            store.Patch = Doc();
            session.CheckFileVersion();
            var used = session.UseFileVersion(session.ObservedVersion);
            Assert(
                used.Applied
                    && session.ModificationCount == 0
                    && ScenePatchFile.SameContent(session.ScenePatchFileText, Doc()),
                line + ": the empty file version is adopted: " + used.Error
            );
            Assert(
                p.Active && q.Active && !history.CanUndo && !history.CanRedo && session.IncompleteOperation == null,
                line + ": both objects return to their own state and no step is added"
            );
        }
    }

    static void FilePanelActionsRefuseAFileChangedSinceShown()
    {
        var shownFile = DocWith("", "\"shown\":true,");
        var laterFile = DocWith("", "\"later\":true,");
        Func<PatchEditingSession, string?, Outcome> useFile = (session, shown) => session.UseFileVersion(shown),
            keepEditor = (session, shown) => session.KeepEditorVersion(shown),
            removeAll = (session, shown) => session.RemoveAll(EmptyFileChoice.Remove, shown),
            removeEmpty = (session, shown) => session.ChooseEmptyFileCleanup(EmptyFileChoice.Remove, shown),
            keepEmpty = (session, shown) => session.ChooseEmptyFileCleanup(EmptyFileChoice.Keep, shown);
        foreach (
            var (name, shows, emptyFile, checkedSince, readFails, act) in new (
                string,
                FileVersionState,
                bool,
                bool,
                bool,
                Func<PatchEditingSession, string?, Outcome>
            )[]
            {
                ("Use file version", FileVersionState.Changed, false, true, false, useFile),
                ("Use file version", FileVersionState.Changed, false, false, false, useFile),
                ("Keep editor version", FileVersionState.Changed, false, true, false, keepEditor),
                ("Keep editor version", FileVersionState.Changed, false, false, false, keepEditor),
                ("Remove all", FileVersionState.None, false, false, false, removeAll),
                ("Remove all", FileVersionState.None, false, true, false, removeAll),
                ("Remove empty file on Save", FileVersionState.None, true, false, false, removeEmpty),
                ("Remove empty file on Save", FileVersionState.None, true, true, false, removeEmpty),
                ("Remove empty file on Save", FileVersionState.None, true, false, true, removeEmpty),
                ("Keep empty file", FileVersionState.None, true, false, false, keepEmpty),
                ("Keep empty file", FileVersionState.None, true, true, false, keepEmpty),
                ("Keep empty file", FileVersionState.None, true, false, true, keepEmpty),
            }
        )
        {
            var label =
                name
                + (checkedSince ? ", file checked again since it was shown" : ", file not checked since it was shown")
                + (readFails ? ", its read fails" : "");
            var store = new Store { Patch = Doc() };
            var (_, box, history, session) = Session(store, withBox: true);
            if (!emptyFile)
                Assert(session.Edit(P, At120, null).Applied, label + ": fixture edit");
            if (shows == FileVersionState.Changed)
            {
                store.Patch = shownFile;
                session.CheckFileVersion();
            }
            var shown = ShownFile.Version(session);
            Assert(session.VersionState == shows, label + ": fixture shows the choice");
            store.Patch = laterFile;
            store.FailRead = readFails;
            if (checkedSince)
                session.CheckFileVersion();
            var text = session.ScenePatchFileText;
            var count = session.ModificationCount;
            var at = box.X;
            var undo = history.CanUndo;
            var outcome = act(session, shown);
            Assert(
                !outcome.Applied
                    && outcome.Error != null
                    && session.ScenePatchFileText == text
                    && session.ModificationCount == count
                    && box.X == at
                    && history.CanUndo == undo
                    && !session.HasPendingEmptyFileCleanup
                    && store.Patch == laterFile
                    && session.VersionState == (readFails ? FileVersionState.Repair : FileVersionState.Changed)
                    && !session.CanSaveForReload,
                label + ": refused without any change: " + outcome.Error
            );
        }
    }

    static void AReviewAfterThePatchersOwnSaveIsAccepted()
    {
        foreach (
            var (name, emptyFile, act) in new (string, bool, Func<PatchEditingSession, string?, Outcome>)[]
            {
                ("Remove all", false, (session, shown) => session.RemoveAll(EmptyFileChoice.Remove, shown)),
                ("Remove empty file on Save", true, (session, shown) =>
                    session.ChooseEmptyFileCleanup(EmptyFileChoice.Remove, shown)
                ),
            }
        )
        {
            var store = new Store { Patch = Doc() };
            var (_, _, history, session) = Session(store, withBox: true);
            Assert(session.Edit(P, At120, null).Applied, name + ": fixture edit");
            session.BeginSave();
            if (emptyFile)
            {
                history.Undo();
                session.BeginSave();
            }
            Assert(
                store.PatchWrites == (emptyFile ? 2 : 1) && session.ModificationCount == (emptyFile ? 0 : 1),
                name + ": the patcher's own Save wrote the file"
            );
            var outcome = act(session, session.ObservedVersion);
            Assert(outcome.Applied, name + ": a review opened right after Save is accepted: " + outcome.Error);
        }
    }

    static void VersionChoiceAndBackupLifecycle()
    {
        var store = new Store { Patch = Doc() };
        var (_, _, _, session) = Session(store);
        store.Patch = "{\"modifications\":{},\"sourceMap\":{\"mapId\":\"map\"},\"formatVersion\":1}";
        session.CheckFileVersion();
        Assert(session.VersionState == FileVersionState.None, "Reordering is not an external change");
        store.Patch = DocWith("", "\"extra\":true,");
        session.CheckFileVersion();
        Assert(
            session.VersionState == FileVersionState.Changed
                && !session.CanSaveForReload
                && session.KeepEditorVersion(session.ObservedVersion).Applied,
            "Changed content requires and applies choice"
        );
        session.BeginSave();
        Assert(!store.Patch.Contains("extra"), "Keeping editor version overwrites changed file on Save");

        var s2Store = new Store { Patch = Doc() };
        var (_, box, history, s2) = Session(s2Store, withBox: true);
        Assert(s2.Edit(P, At120, null).Applied, "Edit applies");
        s2Store.Patch = DocWith("", "\"extra\":true,");
        s2.CheckFileVersion();
        Assert(
            s2.UseFileVersion(s2.ObservedVersion).Applied
                && box.X == 0
                && !s2.Outstanding(false).Contains(PatchEditingSession.NativeData),
            "Using file restores edits and keeps native clean"
        );
        history.Undo();
        Assert(
            box.X == 0 && history.CanRedo && !s2.Outstanding(false).Contains(PatchEditingSession.NativeData),
            "Discarded undo is redoable no-op"
        );
        history.Redo();
        Assert(
            box.X == 0 && history.CanUndo && !s2.Outstanding(false).Contains(PatchEditingSession.NativeData),
            "Discarded redo is undoable no-op"
        );
        history.NativeEdit(1);
        Assert(s2.Outstanding(false).Contains(PatchEditingSession.NativeData), "Native edit is outstanding");
        s2.CompleteNativeSave();
        history.NativeEdit(2);
        history.Undo();
        Assert(!s2.Outstanding(false).Contains(PatchEditingSession.NativeData), "Native undo returns to saved state");
        history.Undo();
        history.NativeEdit(3);
        Assert(
            s2.Outstanding(false).Contains(PatchEditingSession.NativeData),
            "Divergent native work stays outstanding"
        );

        var backup = new BackupStore { Patch = DocWith("", "\"future\":42,") };
        var (_, _, _, bs) = Session(backup);
        backup.Patch = "{\n\"formatVersion\": 99,\n\"modifications\": {}\n}";
        bs.CheckFileVersion();
        var invalid = backup.Patch;
        Assert(
            bs.VersionState == FileVersionState.Repair
                && bs.ScenePatchFileDiagnostics[0].StartLine == 2
                && bs.BackupPreview != null
                && bs.KeepEditorVersion(bs.ObservedVersion).Applied
                && backup.Backup == invalid,
            "Repair exposes diagnosis and backs up exact changed file"
        );
        backup.Backup = null;
        bs.CheckFileVersion();
        Assert(
            bs.VersionMessage == null
                && bs.VersionState == FileVersionState.None
                && bs.ScenePatchFileDiagnostics[0].StartLine == 2,
            "Deleting backup clears message without re-entering repair"
        );
        bs.BeginSave();
        Assert(
            (backup.Patch.Contains("\"future\": 42") || backup.Patch.Contains("\"future\":42"))
                && bs.VersionMessage == null
                && bs.ScenePatchFileDiagnostics[0].StartLine == 2,
            "Save retains unknown content and diagnosis"
        );

        var changedBackup = new BackupStore { Patch = Doc() };
        var (_, _, _, cs) = Session(changedBackup);
        changedBackup.Patch = "{\n\"formatVersion\":99}";
        cs.CheckFileVersion();
        Assert(cs.KeepEditorVersion(cs.ObservedVersion).Applied, "Invalid version backed up");
        changedBackup.Backup = "changed backup";
        cs.CheckFileVersion();
        Assert(cs.VersionState == FileVersionState.None, "Changing backup does not re-enter repair");
        changedBackup.Patch = "{\n\"formatVersion\":98}";
        cs.CheckFileVersion();
        Assert(
            cs.VersionState == FileVersionState.Repair && !cs.CanSaveForReload,
            "Changing original requires new choice"
        );

        backup.Patch = "{\n\"formatVersion\":99}";
        bs.CheckFileVersion();
        backup.BeforeBackup = () => backup.Patch = "{\n\n\"formatVersion\":98}";
        Assert(
            !bs.KeepEditorVersion(bs.ObservedVersion).Applied && bs.VersionState == FileVersionState.Repair,
            "Changed file cannot use previous diagnosis for backup"
        );
    }

    static void UseFileAppliesValidEntryBesideMissing()
    {
        var store = new Store { Patch = Doc() };
        var (_, box, _, session) = Session(store, withBox: true);
        store.Patch = Doc(
            "\"missing\":{\"target\":{\"scene\":\"s\",\"path\":\"missing\",\"component\":\"c\"},\"active\":false,\"dependsOn\":[]},\"valid\":{\"target\":{\"scene\":\"s\",\"path\":\"p\",\"component\":\"c\"},\"active\":false,\"dependsOn\":[]}"
        );
        session.CheckFileVersion();
        Assert(
            session.UseFileVersion(session.ObservedVersion).Applied
                && !box.Active
                && !NotNull(session.LastVersionApplication).Outcomes["missing"].Applied
                && NotNull(session.LastVersionApplication).Outcomes["valid"].Applied,
            "Unavailable target does not block valid entry"
        );
    }

    static void RepairCanBecomeReadableOrAbsent()
    {
        var store = new BackupStore { Patch = Doc() };
        var (_, _, _, session) = Session(store);
        store.Patch = "{broken";
        session.CheckFileVersion();
        store.Patch = DocWith("", "\"extra\":true,");
        session.CheckFileVersion();
        Assert(session.VersionState == FileVersionState.Changed, "Readable change offers normal choice");
        store.Patch = null;
        session.CheckFileVersion();
        Assert(
            session.VersionState == FileVersionState.Repair
                && session.KeepEditorVersion(session.ObservedVersion).Applied,
            "Deletion enters repair and accepts Keep"
        );
    }

    static void RemovalKeepsPendingChoice()
    {
        var store = new Store { Patch = Doc() };
        var (_, box, history, session) = Session(store, withBox: true);
        Assert(session.Edit(P, null, false).Applied, "Fixture edit failed");
        store.Patch = store.Patch.Replace("\"modifications\"", "\"outside\":true,\"modifications\"");
        session.CheckFileVersion();
        var outside = store.Patch;
        Assert(
            session.Remove(P).Applied
                && box.Active
                && session.VersionState == FileVersionState.Changed
                && !session.CanSaveForReload
                && store.Patch == outside,
            "Removal keeps pending choice and protects file"
        );
        history.Undo();
        history.Redo();
        Assert(
            box.Active
                && session.VersionState == FileVersionState.Changed
                && !session.CanSaveForReload
                && store.Patch == outside,
            "Undo and Redo keep pending choice"
        );
    }

    static bool IsBackup(string path) => path.Contains(".backup-");

    static string[] Backups(MemoryFiles files) =>
        files.Data.Where(p => IsBackup(p.Key)).Select(p => Encoding.UTF8.GetString(p.Value)).ToArray();

    static void RepairBackupsKeepTheBytesOfEveryWriter()
    {
        var byteOrderMark = new byte[] { 0xef, 0xbb, 0xbf, 0x7b, 0x78 };
        var utf16 = new byte[] { 0xff, 0xfe, 0x7b };
        var broken = Encoding.UTF8.GetBytes("{broken");
        foreach (
            var (name, bytes, arm, applies, check) in new (
                string,
                byte[],
                Action<MemoryFiles, ModStorage>,
                bool,
                Func<MemoryFiles, PatchEditingSession, string?, bool>
            )[]
            {
                (
                    "byte order mark",
                    byteOrderMark,
                    (_, _) => { },
                    true,
                    (files, session, _) => files.Read(NotNull(session.LastBackup)).SequenceEqual(byteOrderMark)
                ),
                (
                    "UTF-16",
                    utf16,
                    (_, _) => { },
                    true,
                    (files, session, _) => files.Read(NotNull(session.LastBackup)).SequenceEqual(utf16)
                ),
                (
                    "another writer replaces the backup and the write fails",
                    broken,
                    (files, _) =>
                        files.AfterWrite = path =>
                        {
                            if (IsBackup(path))
                            {
                                files.Data[path] = Encoding.UTF8.GetBytes("another writer");
                                throw new InvalidOperationException("write failed");
                            }
                        },
                    false,
                    (files, session, first) =>
                        Backups(files).Contains("another writer") && session.BackupPreview != first
                ),
                (
                    "the backup changes before it is checked",
                    broken,
                    (files, storage) =>
                    {
                        files.AfterWrite = path =>
                        {
                            if (IsBackup(path))
                            {
                                files.Data[storage.PatchPath] = Encoding.UTF8.GetBytes("{changed");
                                files.AfterWrite = null;
                            }
                        };
                        files.BeforeRead = path =>
                        {
                            if (IsBackup(path) && files.BackupReads++ == 1)
                                files.Data[path] = Encoding.UTF8.GetBytes("someone else's bytes");
                        };
                    },
                    false,
                    (files, _, _) => Backups(files).Count(b => b == "someone else's bytes") == 1
                ),
                (
                    "the original changes during the backup",
                    broken,
                    (files, storage) =>
                        files.AfterWrite = path =>
                        {
                            if (IsBackup(path))
                            {
                                files.Data[storage.PatchPath] = Encoding.UTF8.GetBytes("{changed");
                                files.AfterWrite = null;
                            }
                        },
                    false,
                    (files, session, first) =>
                        Backups(files).Single() == "{broken"
                        && session.BackupPreview != first
                        && Retried(files, session)
                ),
            }
        )
        {
            var (files, storage, session) = MemorySession(Doc());
            files.Data[storage.PatchPath] = bytes;
            session.CheckFileVersion();
            var first = session.BackupPreview;
            arm(files, storage);
            var result = session.KeepEditorVersion(session.ObservedVersion);
            if (!result.Applied && files.Data.Keys.SingleOrDefault(IsBackup) is { } retained)
                Assert(
                    NotNull(result.Notice).Contains(storage.RelativeVersionBackup(retained)),
                    name + ": the notice identifies the remaining backup"
                );
            Assert(
                result.Applied == applies && check(files, session, first),
                name + ": the backup keeps the bytes of every writer"
            );
        }
    }

    static void FailedBackupsIdentifyTheFileLeftBehind()
    {
        foreach (var fresh in new[] { false, true })
        {
            var (files, storage, session) = MemorySession(fresh ? "{broken" : Doc());
            files.Data[storage.PatchPath] = Encoding.UTF8.GetBytes("{broken");
            if (!fresh)
                session.CheckFileVersion();
            files.AfterWrite = path =>
            {
                files.Data[path] = Encoding.UTF8.GetBytes("another writer");
                throw new IOException("injected write failure");
            };
            var result = fresh ? session.FreshStart(true) : session.KeepEditorVersion(session.ObservedVersion);
            var path = files.Data.Keys.Single(IsBackup);
            Assert(
                !result.Applied
                    && result.Notice != null
                    && result.Notice.Contains(storage.RelativeVersionBackup(path))
                    && !result.Notice.Contains("injected write failure")
                    && Backups(files).Single() == "another writer"
                    && storage.ReadScenePatchFile() == "{broken"
                    && session.LastBackup == null,
                (fresh ? "Start fresh" : "Keep editor version")
                    + " identifies the retained file and protects both writers"
            );
            files.AfterWrite = null;
            var retry = fresh ? session.FreshStart(true) : session.KeepEditorVersion(session.ObservedVersion);
            Assert(
                retry.Applied
                    && session.LastBackup != path
                    && storage.MatchesPatchBackup(NotNull(session.LastBackup))
                    && Encoding.UTF8.GetString(files.Read(path)) == "another writer",
                "Retry creates a verified backup without replacing the other writer's file"
            );
        }
    }

    static bool Retried(MemoryFiles files, PatchEditingSession session)
    {
        session.CheckFileVersion();
        return session.KeepEditorVersion(session.ObservedVersion).Applied
            && files.Read(NotNull(session.LastBackup)).SequenceEqual(Encoding.UTF8.GetBytes("{changed"));
    }

    static void DeletedFileCanBeRestored()
    {
        var store = new BackupStore { Patch = Doc() };
        var (_, _, _, session) = Session(store);
        store.Patch = null;
        session.CheckFileVersion();
        Assert(
            session.VersionState == FileVersionState.Repair
                && session.KeepEditorVersion(session.ObservedVersion).Applied
                && store.Backup == null
                && session.CanSaveForReload,
            "Keep deleted file needs no backup"
        );
        session.BeginSave();
        Assert(store.Patch != null, "Save restores deleted file");
    }

    static void CorrectedFailedEntryRetries()
    {
        var scene = new Scene();
        var box = new Box { Rotation = new[] { 0.0, 0.0, 0.0, 1.0 } };
        scene.Objects["p"] = new List<object> { box };
        var engine = new PatchEngine(scene);
        var store = new Store { Patch = ModDoc("missing") };
        Assert(
            !engine.Apply(store.Patch, "author/mod").Outcomes["same-id"].Applied
                && !engine.Apply(ModDoc("p"), "author/mod").Outcomes["same-id"].Applied,
            "Runtime does not auto-retry failed ID"
        );
        var session = new PatchEditingSession(engine, new NativeMapEditor(), store, scenePatchFileKey: "author/mod");
        store.Patch = ModDoc("p");
        session.CheckFileVersion();
        Assert(
            session.UseFileVersion(session.ObservedVersion).Applied
                && NotNull(session.LastVersionApplication).Outcomes["same-id"].Applied
                && !box.Active,
            "Chosen correction retries failed entry"
        );

        scene = new Scene { FailNextApplies = 1, FailRestore = true };
        scene.Objects["p"] = new List<object> { new Box { Rotation = Identity } };
        var other = new Box { Rotation = new[] { 0.0, 0.0, 0.0, 1.0 } };
        scene.Objects["q"] = new List<object> { other };
        engine = new PatchEngine(scene);
        Assert(!engine.Apply(ModDoc("p"), "author/mod").Outcomes["same-id"].Applied, "Injected cleanup failure fails");
        scene.FailRestore = false;
        store = new Store { Patch = ModDoc("missing") };
        session = new PatchEditingSession(engine, new NativeMapEditor(), store, scenePatchFileKey: "author/mod");
        store.Patch = ModDoc("q");
        session.CheckFileVersion();
        Assert(
            session.UseFileVersion(session.ObservedVersion).Applied
                && !NotNull(session.LastVersionApplication).Outcomes["same-id"].Applied
                && other.Active,
            "Explicit retry stays blocked while earlier cleanup is unverified"
        );
    }

    static void FailedReadWithThrowingReserveCancelsCleanupAndImport()
    {
        var store = new BackupStore { Patch = Doc(), Info = WithPatcher };
        var (_, _, _, session) = Session(store);
        Assert(
            session.ChooseEmptyFileCleanup(EmptyFileChoice.Remove, ShownFile.Version(session)).Applied
                && session.HasPendingEmptyFileCleanup,
            "Cleanup consent staged"
        );
        store.FailRead = true;
        store.FailReserve = true;
        var threw = false;
        try
        {
            session.CheckFileVersion();
        }
        catch (IOException e)
        {
            threw = e.Message == "reserve failed";
        }
        Assert(
            threw
                && !session.HasPendingEmptyFileCleanup
                && session.VersionState == FileVersionState.Repair
                && session.ScenePatchFileDiagnostics.Count == 1
                && session.BackupPreview == null,
            "Failed read with throwing reserve cancels deletion consent before propagating"
        );
        store.FailRead = false;
        store.FailReserve = false;
        store.Patch = "{broken";
        session.CheckFileVersion();
        Assert(
            session.BackupPreview != null && session.KeepEditorVersion(session.ObservedVersion).Applied,
            "Recovery reserves backup and accepts editor version once storage works"
        );
        session.BeginSave();
        Assert(
            store.Patch != null && !session.HasPendingEmptyFileCleanup,
            "Save writes editor version without reviving cancelled deletion"
        );

        var importStore = new BackupStore { Patch = Doc(), Info = WithPatcher };
        var (_, _, _, importSession) = Session(importStore, withBox: true);
        importStore.Patch = ModDoc("p");
        importSession.CheckFileVersion();
        Assert(importSession.OpenImport().Applied && importSession.Import != null, "Import opened");
        importStore.FailRead = true;
        importStore.FailReserve = true;
        threw = false;
        try
        {
            importSession.CheckFileVersion();
        }
        catch (IOException e)
        {
            threw = e.Message == "reserve failed";
        }
        Assert(
            threw && importSession.Import == null && importSession.VersionState == FileVersionState.Repair,
            "Failed read with throwing reserve cancels Import before propagating"
        );
        importStore.FailRead = false;
        importStore.FailReserve = false;
        importSession.CheckFileVersion();
        Assert(
            importSession.VersionState == FileVersionState.Changed
                && importSession.OpenImport().Applied
                && importSession.Import != null,
            "Import recovers once storage becomes readable again"
        );
    }
}
