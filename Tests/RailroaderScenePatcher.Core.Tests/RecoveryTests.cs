// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

static class RecoveryTests
{
    static readonly TargetIdentity P = new TargetIdentity("s", "p", "c"),
        Q = new TargetIdentity("s", "q", "c");

    static string Mod(string id, string path, string body, string deps = "[]") =>
        "\""
        + id
        + "\":{\"target\":{\"scene\":\"s\",\"path\":\""
        + path
        + "\",\"component\":\"c\"},"
        + body
        + ",\"dependsOn\":"
        + deps
        + "}";

    static string Fixed(double x) =>
        "\"placement\":{\"mode\":\"fixed\",\"position\":["
        + x.ToString(System.Globalization.CultureInfo.InvariantCulture)
        + ",2,3],\"rotation\":[0,0,0,1]}";

    static string Info(params string[] required) =>
        "{\"name\":\"Mod\",\"version\":\"1.0.0\",\"dependencies\":{\"required\":["
        + String.Join(",", required.Select(r => "\"" + r + "\""))
        + "]}}";

    const string Patcher = "crankyant/scene-patcher >=0.5.0";
    static readonly string[] UnwritableTexts =
    {
        "{\"formatVersion\":1,\"formatVersion\":1,\"sourceMap\":{\"mapId\":\"map\"},\"modifications\":{}}",
        "[1]",
        "{broken",
    };
    static readonly string[] CyclicIds = { "self", "a", "b" };

    static Placement At(double x) => new Placement(new[] { x, 2, 3 }, new[] { 0.0, 0, 0, 1 });

    static byte[] Utf8(string text) => new UTF8Encoding(false).GetBytes(text);

    sealed class World
    {
        public Scene Scene = new Scene();
        public Box Box = new Box { Position = new[] { -93.0, 8, 9 }, Rotation = new[] { 0.0, 0, 0, 1 } };
        public Box Other = new Box { Position = new[] { -50.0, 0, 0 }, Rotation = new[] { 0.0, 0, 0, 1 } };
        public NativeMapEditor MapEditor = new NativeMapEditor();
        public PatchEditingSession Session;
        public IStorage Storage;

        public World(IStorage storage)
        {
            Scene.Objects["p"] = new List<object> { Box };
            Scene.Objects["q"] = new List<object> { Other };
            Storage = storage;
            var engine = new PatchEngine(Scene);
            string? text = null;
            try
            {
                text = storage.ReadScenePatchFile();
            }
            catch (ArgumentException) { }
            if (text != null)
                engine.Apply(text, "author/mod");
            Session = new PatchEditingSession(engine, MapEditor, storage, scenePatchFileKey: "author/mod");
            MapEditor.Session = Session;
        }

        public World(string patch)
            : this(new Store { Patch = patch, Info = Info("rr/game >=0.6.3", Patcher) }) { }

        public Store Store => (Store)Storage;
    }

    sealed class Folder : IDisposable
    {
        public readonly string Root = Path.Combine(
            Path.GetTempPath(),
            "scene-patcher-recovery-" + Guid.NewGuid().ToString("N")
        );

        public Folder(byte[] patch, string? info = null)
        {
            Directory.CreateDirectory(Path.Combine(Root, "Data"));
            if (patch != null)
                File.WriteAllBytes(PatchPath, patch);
            File.WriteAllText(Path.Combine(Root, "Info.json"), info ?? Info("rr/game >=0.6.3", Patcher));
        }

        public string PatchPath => Path.Combine(Root, "Data", "scene-patches.json");
        public byte[] Bytes => File.ReadAllBytes(PatchPath);
        public string[] Backups => Directory.GetFiles(Path.Combine(Root, "Data"), "scene-patches.json.backup-*");

        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, true);
            }
            catch { }
        }
    }

    sealed class RecoveryFiles : DiskFiles
    {
        public string? UnreadablePath;

        public override byte[] Read(string path) =>
            path == UnreadablePath
                ? throw new ArgumentException("The scene patch file path is invalid.")
                : base.Read(path);
    }

    enum BackupRace
    {
        OriginalRemoved,
        OriginalChanged,
        BackupReplaced,
        NameTaken,
    }

    sealed class RacingFiles(BackupRace race, string original, byte[] competing) : DiskFiles
    {
        public string? FirstPath { get; private set; }
        bool intervened;

        public override void Write(string path, byte[] bytes)
        {
            if (FirstPath == null)
            {
                FirstPath = path;
                if (race == BackupRace.NameTaken)
                    File.WriteAllBytes(path, competing);
            }
            base.Write(path, bytes);
        }

        public override byte[] Read(string path)
        {
            var bytes = base.Read(path);
            if (!intervened && path == FirstPath)
            {
                intervened = true;
                switch (race)
                {
                    case BackupRace.OriginalRemoved:
                        File.Delete(original);
                        break;
                    case BackupRace.OriginalChanged:
                        File.WriteAllBytes(original, competing);
                        break;
                    case BackupRace.BackupReplaced:
                        File.WriteAllBytes(path + ".other", competing);
                        File.Move(path + ".other", path, overwrite: true);
                        break;
                }
            }
            return bytes;
        }
    }

    public static void Run()
    {
        RuntimeAppliesKnownOperationsBesideUnknownContent();
        FormatVersionIsCheckedBeforeAnyOtherContent();
        RereadAdoptsAnOutsideCorrection();
        FreshStartSecuresAVerifiedBackup();
        BackupRacesPreserveBothWriters();
        FreshStartRefusesWhatItCannotSecure();
        DependedModificationsCannotLeaveTheScenePatchFile();
        EditsOfIneffectiveModificationsAreRefused();
        RetiredStructureIdsFailWithoutOverwritingFile();
        LegacyCrossingEquipmentIsRejectedWithoutBlockingOthers();
        Console.WriteLine(
            "PASS: unknown runtime content, format version first, diagnostics, confirmed re-reading, backup-protected fresh start and dependsOn refusals"
        );
    }

    static void RuntimeAppliesKnownOperationsBesideUnknownContent()
    {
        var text =
            "{\n  \"formatVersion\": 1,\n  \"futureRoot\": {\"mode\": \"later\", \"ratio\": 1.50},\n  \"sourceMap\": {\"mapId\": \"map\", \"futureMap\": true},\n  \"modifications\": {\n    "
            + Mod("known", "p", Fixed(112))
            + ",\n    "
            + Mod("future", "q", Fixed(170) + ",\"futureOperation\":{\"speed\":3}")
            + ",\n    "
            + Mod("nested", "q", Fixed(180).Replace("\"mode\":\"fixed\"", "\"mode\":\"fixed\",\"futureSnap\":true"))
            + "\n  }\n}\n";
        using (var folder = new Folder(Utf8(text)))
        {
            var before = folder.Bytes;
            var scene = new Scene();
            var box = new Box();
            var other = new Box { Position = new[] { -50.0, 0, 0 } };
            scene.Objects["p"] = new List<object> { box };
            scene.Objects["q"] = new List<object> { other };
            var storage = new ModStorage(folder.Root);
            var mod = LoadedMod.Read("author/mod", storage.ReadModInfo(), storage.ReadScenePatchFile());
            var result = NotNull(
                new PatchRuntime(new PatchEngine(scene), new TestDiagnostics(), "0.6.0", "game")
                    .ApplyLoaded(new[] { mod }, null)
                    .Single()
                    .Result
            );
            Assert(
                result.Error == null
                    && result.Outcomes["known"].Applied
                    && box.X == 12
                    && !result.Outcomes["future"].Applied
                    && !result.Outcomes["nested"].Applied
                    && other.X == -50
                    && folder.Bytes.SequenceEqual(before),
                "Known entry applies beside unexecuted unknown content"
            );
            var w = new World(storage);
            Assert(
                w.Session.Blocked == null
                    && w.Session.ScenePatchFileDiagnostics.Count == 2
                    && w.Session.ScenePatchFileDiagnostics.All(d =>
                        d.Path.StartsWith("modifications.", StringComparison.Ordinal)
                    ),
                "Editor diagnoses unexecuted entries"
            );
            w.MapEditor.NativeEdit(1);
            Assert(
                w.MapEditor.Save() == null && folder.Bytes.SequenceEqual(before),
                "Native-only Save leaves file unchanged"
            );
            Assert(
                w.Session.Edit(P, At(130), null).Applied && w.MapEditor.Save() == null,
                "Known entry edits and saves"
            );
            var saved = JObject.Parse(NotNull(storage.ReadScenePatchFile()));
            Assert(
                JToken.DeepEquals(saved["futureRoot"], JObject.Parse(text)["futureRoot"])
                    && (bool)NotNull(NotNull(saved["sourceMap"])["futureMap"])
                    && (int)NotNull(
                        NotNull(NotNull(NotNull(saved["modifications"])["future"])["futureOperation"])["speed"]
                    ) == 3
                    && (bool)NotNull(
                        NotNull(NotNull(NotNull(saved["modifications"])["nested"])["placement"])["futureSnap"]
                    )
                    && NotNull(storage.ReadScenePatchFile()).Contains("1.50"),
                "Save preserves every unknown field"
            );
        }
    }

    static void FormatVersionIsCheckedBeforeAnyOtherContent()
    {
        var valid = Mod("move", "p", Fixed(112));
        var cases = new[]
        {
            ("missing", "{\"sourceMap\":{\"mapId\":\"map\"},\"modifications\":{" + valid + "}}"),
            ("a string", DocWith(valid, version: "\"1\"")),
            ("a decimal", DocWith(valid, version: "1.0")),
            ("zero", DocWith(valid, version: "0")),
            ("negative", DocWith(valid, version: "-1")),
            ("an object", DocWith(valid, version: "{\"major\":1}")),
            ("newer", DocWith(valid, version: "2")),
            ("much newer", DocWith(valid, version: "10")),
            ("huge", DocWith(valid, version: "999999999999999999999999999")),
            (
                "newer, last",
                "{\"sourceMap\":{\"mapId\":\"map\"},\"modifications\":{" + valid + "},\"formatVersion\":2}"
            ),
            (
                "newer, other shape",
                "{\"formatVersion\":2,\"sourceMap\":\"map\",\"modifications\":[{\"id\":\"a\",\"x\":1,\"x\":2}]}"
            ),
            (
                "newer, truncated",
                "{\"formatVersion\":3,\"sourceMap\":{\"mapId\":\"map\"},\"modifications\":{" + valid + "}"
            ),
            (
                "newer beside current",
                "{\"formatVersion\":1,\"formatVersion\":2,\"sourceMap\":{\"mapId\":\"map\"},\"modifications\":{"
                    + valid
                    + "}}"
            ),
            (
                "newer behind comment",
                "/* later */ {\"formatVersion\":2, // why\n\"sourceMap\":{\"mapId\":\"map\"},\"modifications\":{"
                    + valid
                    + "}}"
            ),
            ("leading zero", DocWith(valid, version: "01")),
            ("hexadecimal", DocWith(valid, version: "0x1")),
            ("leading zero newer", DocWith(valid, version: "02")),
            (
                "leading zero multiline",
                "{\r\n  \"sourceMap\": {\"mapId\": \"map\"},\r\n  \"formatVersion\": 01,\r\n  \"modifications\": {"
                    + valid
                    + "}\r\n}\r\n"
            ),
        };
        foreach (var (name, text) in cases)
        {
            var file = ScenePatchFile.Load(text);
            Assert(
                file is UnreadableScenePatchFile && file.Diagnostics.Single().Path == "formatVersion",
                name + ": refused for formatVersion"
            );
            var scene = new Scene();
            var box = new Box();
            var other = new Box();
            scene.Objects["p"] = new List<object> { box };
            scene.Objects["other"] = new List<object> { other };
            var results = new PatchRuntime(new PatchEngine(scene), new TestDiagnostics(), "0.6.0", "game").ApplyLoaded(
                new[]
                {
                    LoadedMod.Read("author/versioned", Info(Patcher), text),
                    LoadedMod.Read("author/current", Info(Patcher), Doc(Mod("move", "other", Fixed(150)))),
                },
                null
            );
            var versioned = NotNull(results[0].Result);
            Assert(
                versioned.Error != null
                    && versioned.Outcomes.Count == 0
                    && box.X == 0
                    && scene.MutationCalls == 1
                    && NotNull(results[1].Result).Outcomes["move"].Applied
                    && other.X == 50,
                name + ": runtime isolates versioned file"
            );
            var w = new World(text);
            Assert(
                w.Session.Blocked != null
                    && !w.Session.Edit(P, At(112), null).Applied
                    && w.Session.ScenePatchFileDiagnostics.Single().Path == "formatVersion",
                name + ": editor protects file"
            );
            w.MapEditor.NativeEdit(1);
            Assert(
                w.MapEditor.Save() == null && w.Store.Patch == text && w.Store.PatchWrites == 0,
                name + ": Save does not overwrite"
            );
        }
        Assert(
            ScenePatchFile.Load(Doc(valid)) is ScenePatchFile
                && UnwritableTexts.All(text =>
                    ScenePatchFile.Load(text) is UnreadableScenePatchFile { Error.Length: > 0 }
                ),
            "Valid, duplicate, non-object, and broken JSON classification"
        );
    }

    static void RereadAdoptsAnOutsideCorrection()
    {
        using (var folder = new Folder(Utf8(DocWith(Mod("move", "p", Fixed(112)), version: "2"))))
        {
            var files = new RecoveryFiles();
            var w = new World(new ModStorage(folder.Root, files));
            Assert(
                w.Session.Blocked != null && !w.Session.Reread(false).Applied && w.Session.Blocked != null,
                "Reread requires confirmation"
            );
            var still = w.Session.Reread(true);
            Assert(
                !still.Applied
                    && still.Error != null
                    && w.Session.Blocked != null
                    && w.Session.ScenePatchFileDiagnostics.Single().Path == "formatVersion",
                "Uncorrected file stays protected"
            );
            files.UnreadablePath = folder.PatchPath;
            var pathError = w.Session.Reread(true);
            Assert(
                !pathError.Applied
                    && pathError.Error != null
                    && w.Session.Blocked != null
                    && w.Session.ScenePatchFileDiagnostics.Single().Path == "formatVersion",
                "ArgumentException keeps protection"
            );
            files.UnreadablePath = null;
            var corrected = DocWith(
                Mod("move", "p", Fixed(112)) + "," + Mod("later", "q", "\"futureOperation\":true"),
                "\"futureRoot\":7,"
            );
            File.WriteAllBytes(folder.PatchPath, Utf8(corrected));
            Assert(
                w.Session.Reread(true).Applied
                    && w.Session.Blocked == null
                    && folder.Bytes.SequenceEqual(Utf8(corrected))
                    && folder.Backups.Length == 0,
                "Corrected file adopted without write"
            );
            Assert(
                w.Box.X == 12
                    && NotNull(w.Session.LastReread).Outcomes["move"].Applied
                    && !NotNull(w.Session.LastReread).Outcomes["later"].Applied
                    && w.Other.X == -50
                    && w.Session.ScenePatchFileDiagnostics.Single().Path == "modifications.later"
                    && !w.MapEditor.IsDirty,
                "Adopted file applies known entries and stays clean"
            );
            Assert(
                w.Session.Edit(P, At(130), null).Applied && w.MapEditor.Save() == null,
                "Adopted file edits and saves"
            );
            var saved = JObject.Parse(File.ReadAllText(folder.PatchPath));
            Assert(
                (int)NotNull(saved["futureRoot"]) == 7
                    && (bool)NotNull(NotNull(NotNull(saved["modifications"])["later"])["futureOperation"])
                    && (double)NotNull(
                        NotNull(NotNull(NotNull(NotNull(saved["modifications"])["move"])["placement"])["position"])[0]
                    ) == 130
                    && !w.Session.Reread(true).Applied,
                "Unknown content survives Save"
            );
        }
        using (var folder = new Folder(Utf8(DocWith(Mod("move", "p", Fixed(112)), version: "2"))))
        {
            var w = new World(new ModStorage(folder.Root));
            File.WriteAllBytes(folder.PatchPath, Utf8(Doc(Mod("move", "p", Fixed(117.5)))));
            Assert(w.Session.Reread(true).Applied, "Corrected file read again");
            var shown = NotNull(w.Scene.Read(w.Box).Placement);
            Assert(
                shown.Position[0] == 117.5
                    && w.Session.Edit(
                        P,
                        new Placement(new[] { shown.Position[0], shown.Position[1], 13.0 }, shown.Rotation),
                        null
                    ).Applied
                    && w.MapEditor.Save() == null,
                "Single-axis edit after reread saves"
            );
            var saved = NotNull(
                (JArray?)
                    NotNull(
                        NotNull(NotNull(JObject.Parse(File.ReadAllText(folder.PatchPath))["modifications"])["move"])[
                            "placement"
                        ]
                    )["position"]
            );
            Assert((double)saved[0] == 117.5 && (double)saved[2] == 13, "Unedited axis preserved after reread");
        }
        var dirty = new World(DocWith("", version: "2"));
        dirty.MapEditor.NativeEdit(4);
        dirty.Store.Patch = Doc("");
        Assert(
            !dirty.Session.Reread(true, dirty.MapEditor.NativeDirty).Applied
                && !dirty.Session.Reread(true).Applied
                && dirty.Session.Blocked != null,
            "Reread refuses dirty native or changed history"
        );
        var gone = new World(DocWith("", version: "2"));
        gone.Store.Patch = null;
        Assert(
            !gone.Session.Reread(true).Applied && gone.Session.Reread(true).Error != null,
            "Deleted file is not read again"
        );
    }

    static void FreshStartSecuresAVerifiedBackup()
    {
        var original = new byte[] { 0x7b, 0x22, 0x66, 0xff, 0xfe, 0x22, 0x0a };
        using (var folder = new Folder(original))
        {
            var w = new World(new ModStorage(folder.Root));
            var encoding = w.Session.ScenePatchFileDiagnostics.Single();
            Assert(
                w.Session.Blocked != null
                    && !String.IsNullOrEmpty(encoding.TechnicalDetail)
                    && !w.Session.Blocked.Contains(encoding.TechnicalDetail)
                    && w.Session.CanStartFresh,
                "Invalid UTF-8 isolates decoder error"
            );
            Assert(
                !w.Session.FreshStart(false).Applied && folder.Backups.Length == 0 && w.Session.Blocked != null,
                "Fresh start requires confirmation"
            );
            Assert(
                w.Session.FreshStart(true).Applied
                    && w.Session.Blocked == null
                    && w.Session.FreshStartPending
                    && folder.Backups.Length == 1
                    && w.Session.LastBackup == folder.Backups[0]
                    && File.ReadAllBytes(w.Session.LastBackup).SequenceEqual(original)
                    && folder.Bytes.SequenceEqual(original)
                    && w.MapEditor.IsDirty
                    && w.Session.Outstanding(false).Contains(PatchEditingSession.PatchData),
                "Fresh start secures verified backup before Save"
            );
            Assert(
                w.MapEditor.Save() == null && !w.Session.FreshStartPending && !w.MapEditor.IsDirty,
                "Save replaces original"
            );
            var written = JObject.Parse(File.ReadAllText(folder.PatchPath));
            Assert(
                (int)NotNull(written["formatVersion"]) == 1
                    && (string?)NotNull(written["sourceMap"])["mapId"] == "layer"
                    && !NotNull((JObject?)written["modifications"]).HasValues
                    && File.ReadAllBytes(NotNull(w.Session.LastBackup)).SequenceEqual(original)
                    && w.Session.Edit(P, At(112), null).Applied
                    && w.MapEditor.Save() == null
                    && folder.Backups.Length == 1,
                "Save writes empty file and keeps single backup"
            );
        }
        using (var folder = new Folder(Utf8("{broken")))
        {
            var w = new World(new ModStorage(folder.Root));
            Assert(w.Session.FreshStart(true).Applied, "Fresh start succeeds");
            File.WriteAllBytes(folder.PatchPath, Utf8("{changed"));
            Assert(
                w.MapEditor.ClickSave() != null
                    && File.ReadAllText(folder.PatchPath) == "{changed"
                    && w.Session.FreshStartPending
                    && w.MapEditor.TerrainWrites == 0
                    && w.MapEditor.NativeWrites == 0
                    && w.MapEditor.Alerts == 0
                    && w.MapEditor.Save() != null
                    && File.ReadAllText(folder.PatchPath) == "{changed",
                "Changed original refuses Save before writes"
            );
            File.WriteAllBytes(folder.PatchPath, Utf8("{broken"));
            File.WriteAllBytes(NotNull(w.Session.LastBackup), Utf8("{tampered"));
            Assert(
                w.MapEditor.ClickSave() != null
                    && w.MapEditor.TerrainWrites == 0
                    && w.MapEditor.Alerts == 0
                    && File.ReadAllText(folder.PatchPath) == "{broken",
                "Changed backup blocks replacement before writes"
            );
        }
    }

    static void BackupRacesPreserveBothWriters()
    {
        var original = Utf8("{broken");
        var competing = Utf8("{other");
        foreach (var fresh in new[] { true, false })
        foreach (var race in Enum.GetValues<BackupRace>())
        {
            using var folder = new Folder(fresh ? original : Utf8(Doc("")));
            var files = new RacingFiles(race, folder.PatchPath, competing);
            var session = new World(new ModStorage(folder.Root, files)).Session;
            if (!fresh)
            {
                File.WriteAllBytes(folder.PatchPath, original);
                session.CheckFileVersion();
            }
            Outcome Attempt() => fresh ? session.FreshStart(true) : session.KeepEditorVersion(session.ObservedVersion);
            var name = (fresh ? "Start fresh" : "Keep editor version") + " / " + race;
            var failure = Attempt();
            var first = NotNull(files.FirstPath);
            var retained = race is BackupRace.BackupReplaced or BackupRace.NameTaken ? competing : original;
            Assert(
                !failure.Applied
                    && session.LastBackup == null
                    && !session.FreshStartPending
                    && (fresh ? session.Blocked != null : !session.CanSaveForReload),
                name + " refuses replacement"
            );
            Assert(
                File.Exists(first)
                    && File.ReadAllBytes(first).SequenceEqual(retained)
                    && NotNull(failure.Notice).Contains("Data/" + Path.GetFileName(first)),
                name + " keeps and identifies the retained file"
            );
            if (fresh)
                session.BeginSave();
            else
                Assert(!session.CheckBeforeSave().Allowed, name + " blocks Save");
            Assert(
                race == BackupRace.OriginalRemoved
                    ? !File.Exists(folder.PatchPath)
                    : folder.Bytes.SequenceEqual(race == BackupRace.OriginalChanged ? competing : original),
                name + " leaves the original alone"
            );

            if (race is BackupRace.OriginalRemoved or BackupRace.OriginalChanged)
                File.WriteAllBytes(folder.PatchPath, original);
            if (!fresh)
                session.CheckFileVersion();
            Assert(
                Attempt().Applied
                    && session.LastBackup is { } retry
                    && retry != first
                    && folder.Backups.Length == 2
                    && File.ReadAllBytes(retry).SequenceEqual(original)
                    && File.ReadAllBytes(first).SequenceEqual(retained)
                    && folder.Bytes.SequenceEqual(original),
                name + " retries at a new path and keeps both copies"
            );
        }
    }

    static void FreshStartRefusesWhatItCannotSecure()
    {
        var w = new World("{broken");
        Assert(
            !w.Session.FreshStart(true).Applied && w.Session.Blocked != null,
            "Storage without backup support refuses fresh start"
        );
        using (var folder = new Folder(Utf8("{broken")))
        {
            var f = new World(
                new ModStorage(folder.Root, new FaultyFiles { FailWrite = "scene-patches.json.backup-" })
            );
            var failed = f.Session.FreshStart(true);
            var partial = folder.Backups.Single();
            Assert(
                !failed.Applied
                    && f.Session.Blocked != null
                    && File.ReadAllText(folder.PatchPath) == "{broken"
                    && File.ReadAllText(partial) == "{br"
                    && NotNull(failed.Notice).Contains(Path.GetFileName(partial)),
                "An interrupted write leaves the original protected and identifies the unverified partial file"
            );
            f.MapEditor.NativeEdit(1);
            Assert(
                !f.Session.FreshStart(true, f.MapEditor.NativeDirty).Applied && folder.Backups.Single() == partial,
                "Fresh start refuses unsaved native work"
            );
        }
        Assert(
            !new World(Doc("")).Session.FreshStart(true).Applied && !new World(Doc("")).Session.CanStartFresh,
            "Fresh start refuses readable file"
        );
        using (var folder = new Folder(Utf8("{broken")))
        {
            File.WriteAllBytes(Path.Combine(folder.Root, "Info.json"), new byte[] { 0x7b, 0xff, 0x7d });
            var m = new World(new ModStorage(folder.Root));
            Assert(
                m.Session.Blocked != null && m.Session.CanStartFresh,
                "An unreadable Info.json leaves the recovery of the scene patch file available"
            );
            File.WriteAllText(folder.PatchPath, Doc(Mod("move", "p", Fixed(120))));
            Assert(
                m.Session.Reread(true).Applied
                    && m.Session.Blocked == null
                    && m.Session.DependencyProblem == DependencyProblem.Unreadable
                    && !m.Session.CheckBeforeSave().Allowed,
                "After Read again, the unreadable Info.json locks"
            );
            File.WriteAllText(Path.Combine(folder.Root, "Info.json"), Info(Patcher));
            m.Session.CheckFileVersion();
            Assert(
                m.Session.DependencyProblem == DependencyProblem.None && m.Session.CheckBeforeSave().Allowed,
                "The lock ends once Info.json reads"
            );
        }
        using (var folder = new Folder(Utf8("{broken")))
        {
            var infoPath = Path.Combine(folder.Root, "Info.json");
            File.WriteAllText(infoPath, "{ not json");
            var m = new World(new ModStorage(folder.Root));
            Assert(
                m.Session.FreshStart(true).Applied
                    && m.Session.DependencyProblem == DependencyProblem.None
                    && m.Session.Edit(P, new Placement(new[] { 120.0, 2, 3 }, new[] { 0.0, 0, 0, 1 }), null).Applied
                    && !m.Session.CheckBeforeSave().Allowed
                    && folder.Bytes.SequenceEqual(Utf8("{broken"))
                    && File.ReadAllText(infoPath) == "{ not json",
                "After Start fresh, Save refuses before it writes anything"
            );
        }
    }

    static void DependedModificationsCannotLeaveTheScenePatchFile()
    {
        var text = Doc(
            Mod("base", "p", "\"active\":false")
                + ","
                + Mod("follow", "q", Fixed(130), "[\"base\"]")
                + ","
                + Mod("also", "q", "\"active\":true", "[\"base\",\"follow\"]")
                    .Replace("\"path\":\"q\"", "\"path\":\"q2\"")
        );
        var w = new World(text);
        w.Scene.Objects["q2"] = new List<object> { new Box { Rotation = new[] { 0.0, 0, 0, 1 } } };
        Assert(w.Session.Blocked == null && !w.Box.Active, "File opens with base applied");
        foreach (
            var (name, attempt) in new (string, Func<Outcome>)[]
            {
                ("Remove", () => w.Session.Remove(P)),
                ("Clear activity", () => w.Session.ClearActivity(P)),
                ("underlying edit", () => w.Session.Edit(P, null, true)),
            }
        )
        {
            var groups = w.MapEditor.UndoGroups.Count;
            var mutations = w.Scene.MutationCalls;
            var outcome = attempt();
            Assert(
                !outcome.Applied
                    && NotNull(outcome.Error).Contains("also")
                    && NotNull(outcome.Error).Contains("follow")
                    && w.MapEditor.UndoGroups.Count == groups
                    && w.Scene.MutationCalls == mutations
                    && !w.Box.Active
                    && NotNull(JObject.Parse(NotNull(w.Session.ScenePatchFileText))["modifications"])["base"] != null,
                name + " refused without changes"
            );
        }
        var single = w.Session.Remove(Q);
        Assert(!single.Applied && NotNull(single.Error).Contains("also"), "Single dependent named");
        foreach (var target in new[] { new TargetIdentity("s", "q2", "c"), Q, P })
            Assert(w.Session.Remove(target).Applied, "Unblocked target " + target.Path + " can be removed");
        Assert(
            w.Box.Active && NotNull(w.Session.ScenePatchFileText).Contains("\"modifications\": {}"),
            "Removals restore underlying state"
        );
    }

    static void EditsOfIneffectiveModificationsAreRefused()
    {
        foreach (
            var (name, items, reason) in new[]
            {
                ("missing", Mod("move", "p", Fixed(112), "[\"gone\"]"), "gone"),
                (
                    "failed",
                    Mod("move", "p", Fixed(112), "[\"broken\"]") + "," + Mod("broken", "missing", Fixed(1)),
                    "broken"
                ),
                (
                    "failed deeper",
                    Mod("move", "p", Fixed(112), "[\"middle\"]")
                        + ","
                        + Mod("middle", "q", "\"active\":true", "[\"gone\"]"),
                    "gone"
                ),
                (
                    "cyclic",
                    Mod("move", "p", Fixed(112), "[\"loop\"]")
                        + ","
                        + Mod("loop", "q", "\"active\":false", "[\"move\"]"),
                    "move -> loop -> move"
                ),
                ("self", Mod("move", "p", Fixed(112), "[\"move\"]"), "move -> move"),
            }
        )
        {
            var w = new World(Doc(items));
            var x = w.Box.X;
            var groups = w.MapEditor.UndoGroups.Count;
            var edit = w.Session.Edit(P, At(150), null);
            Assert(
                !edit.Applied
                    && NotNull(edit.Error).Contains(reason)
                    && w.Box.X == x
                    && w.MapEditor.UndoGroups.Count == groups
                    && (double)NotNull(
                        NotNull(
                            NotNull(
                                NotNull(
                                    NotNull(JObject.Parse(NotNull(w.Session.ScenePatchFileText))["modifications"])[
                                        "move"
                                    ]
                                )["placement"]
                            )["position"]
                        )[0]
                    ) == 112
                    && !w.Session.Edit(P, null, false).Applied,
                name + ": edits refused without mutation"
            );
            var remove = w.Session.Remove(P);
            if (name != "cyclic")
                Assert(remove.Applied, name + ": ineffective entry can be removed");
            else
                Assert(
                    !remove.Applied
                        && NotNull(remove.Error).Contains("loop")
                        && NotNull(JObject.Parse(NotNull(w.Session.ScenePatchFileText))["modifications"])["move"]
                            != null
                        && w.MapEditor.UndoGroups.Count == groups,
                    "Cycle member cannot be removed"
                );
        }
        var runtime = new PatchEngine(new World(Doc("")).Scene).Apply(Doc(Mod("move", "p", Fixed(112), "[\"gone\"]")));
        Assert(
            !runtime.Outcomes["move"].Applied
                && NotNull(runtime.Outcomes["move"].Error).Contains("gone")
                && runtime.Outcomes["move"].Target?.Path == "p",
            "Runtime names missing dependency and target"
        );
        var effective = new World(
            Doc(Mod("move", "p", Fixed(112), "[\"base\"]") + "," + Mod("base", "q", "\"active\":false"))
        );
        Assert(
            effective.Session.Edit(P, At(150), null).Applied && effective.Box.X == 50,
            "Effective dependency allows edit"
        );
        var cycles = new Scene { Origin = 0 };
        Box p = new Box { X = 1 },
            q = new Box { X = 2 },
            r = new Box { X = 3 };
        cycles.Objects["p"] = new List<object> { p };
        cycles.Objects["q"] = new List<object> { q };
        cycles.Objects["r"] = new List<object> { r };
        var looped = new PatchEngine(cycles).Apply(
            Doc(
                Mod("self", "p", Fixed(50), "[\"self\"]")
                    + ","
                    + Mod("a", "p", Fixed(60), "[\"b\"]")
                    + ","
                    + Mod("b", "q", Fixed(70), "[\"a\"]")
                    + ","
                    + Mod("good", "r", Fixed(80))
            ),
            "pack"
        );
        Assert(
            looped.Error == null
                && looped.Outcomes.Count == 4
                && looped.Outcomes["self"].Failure == FailureKind.DependencyFailed
                && CyclicIds.All(id =>
                    !looped.Outcomes[id].Applied && looped.Outcomes[id].Cause == FailureCause.InvalidDefinition
                )
                && looped.Outcomes["good"].Applied
                && r.X == 80
                && p.X == 1
                && q.X == 2,
            "Runtime refuses cyclic dependencies without looping while independent work applies"
        );
    }

    static void RetiredStructureIdsFailWithoutOverwritingFile()
    {
        const string sceneName = "BushnellWhittier-MapManager",
            mill = "World/Large Scenery/Whittier/Whittier Saw Mill";
        var f = new ChildObjectTests.Fixture();
        var boards = new FakeBoardWorld();
        var board = boards.Add();
        boards.BuildTiles();
        f.Scene.Add(new LocationSigns(boards));
        string Entry(string id, string path, string comp, string structure, double x) =>
            "\""
            + id
            + "\":{\"target\":{\"scene\":\""
            + sceneName
            + "\",\"path\":\""
            + path
            + "\",\"component\":\""
            + comp
            + "\",\"structure\":\""
            + structure
            + "\"},"
            + "\"placement\":{\"mode\":\"fixed\",\"position\":["
            + x.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + ",10,20],\"rotation\":[0,0,0,1]},\"dependsOn\":[]}";
        var text =
            "{\n  \"formatVersion\": 1,\n  \"sourceMap\": {\"mapId\": \"map\"},\n  \"modifications\": {\n    "
            + String.Join(
                ",\n    ",
                new[]
                {
                    Entry(
                        "sign-old",
                        LocationSigns.SylvaPath,
                        LocationSigns.CullerType,
                        "independent-board-v1",
                        25772.99
                    ),
                    Entry("part-old", mill + "/Jetty", "UnityEngine.Transform", "baked-scenery-part-v1", 1130),
                    Entry("group-old", mill, "UnityEngine.Transform", "baked-scenery-group-v1", 1110),
                    Entry("sign", LocationSigns.SylvaPath, LocationSigns.CullerType, LocationSigns.Structure, 25772.99),
                    Entry("part", mill + "/Ramp", "UnityEngine.Transform", ChildObjects.Structure, 1130),
                    Entry("group", mill, "UnityEngine.Transform", SceneObjects.Structure, 1110),
                }
            )
            + "\n  }\n}\n";
        var files = new MemoryFiles();
        var storage = new ModStorage("C:/Mods/Pack", files);
        var written = ModStorage.Utf8.GetBytes(text);
        files.Data[storage.PatchPath] = written.ToArray();
        var result = f.Engine.Apply(NotNull(storage.ReadScenePatchFile()), "author/pack");
        Assert(result.Error == null, "Mixed retired/valid file loads");
        foreach (var id in new[] { "group-old", "part-old", "sign-old" })
            Assert(
                !result.Outcomes[id].Applied && result.Outcomes[id].Failure == FailureKind.Refused,
                id + " fails cleanly"
            );
        foreach (var id in new[] { "group", "part", "sign" })
            Assert(result.Outcomes[id].Applied, id + " applies");
        Assert(
            files.Writes == 0 && files.Data[storage.PatchPath].SequenceEqual(written),
            "Runtime leaves source bytes untouched"
        );
        foreach (var retired in new[] { "baked-scenery-group-v1", "baked-scenery-part-v1", "independent-board-v1" })
            Assert(
                f.Scene.Resolve(new TargetIdentity(sceneName, mill, "UnityEngine.Transform", retired)).Count == 0,
                retired + " resolves to no object"
            );
    }

    static void LegacyCrossingEquipmentIsRejectedWithoutBlockingOthers()
    {
        var scene = new Scene();
        Box legacy = new Box { X = 7 },
            dependent = new Box { X = 8 },
            independent = new Box { X = 9 };
        scene.Objects["crossing"] = new List<object> { legacy };
        scene.Objects["dependent"] = new List<object> { dependent };
        scene.Objects["independent"] = new List<object> { independent };
        var json = Doc(
            "\"legacy\":{\"target\":{\"scene\":\"s\",\"path\":\"crossing\",\"component\":\"Track.Crossings.GradeCrossingController\"},\"dependsOn\":[],"
                + "\"placement\":{\"mode\":\"fixed\",\"position\":[112,0,0],\"rotation\":[0,0,0,1]},"
                + "\"relationships\":{\"crossingEquipment\":{\"old-bell\":{\"pattern\":\"crossing-bell-v1\",\"source\":{\"definition\":\"sample/bell\"},\"placement\":{\"mode\":\"fixed\",\"position\":[112,0,0],\"rotation\":[0,0,0,1]}}}}},"
                + Mod("dependent", "dependent", Fixed(112), "[\"legacy\"]")
                + ","
                + Mod("independent", "independent", Fixed(112))
        );
        var result = new PatchEngine(scene).Apply(json);
        Assert(
            result.Error == null
                && !result.Outcomes["legacy"].Applied
                && NotNull(result.Outcomes["legacy"].Error).Contains("relationships.crossingEquipment")
                && legacy.X == 7
                && !result.Outcomes["dependent"].Applied
                && dependent.X == 8
                && result.Outcomes["independent"].Applied
                && independent.X == 12,
            "Legacy crossingEquipment rejected without affecting independent entries"
        );
    }
}
