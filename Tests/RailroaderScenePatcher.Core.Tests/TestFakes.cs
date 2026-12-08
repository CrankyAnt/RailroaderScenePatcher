// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

sealed class TestDiagnostics : IPatchDiagnostics {
    public readonly List<PatchFailure> Rows = new List<PatchFailure>();
    public List<PatchFailure> Failures => Rows;
    public void Warning(PatchFailure failure) => Rows.Add(failure);
}

sealed class ActionMapEditor : NativeMapEditor, INativeHistoryActions { }

sealed class MemoryFiles : IModFiles {
    public readonly Dictionary<string, byte[]> Data = new Dictionary<string, byte[]>();
    public Action<string> AfterWrite, BeforeRead;
    public int BackupReads, Writes;
    public bool Exists(string path) => Data.ContainsKey(path);
    public byte[] Read(string path) { BeforeRead?.Invoke(path); return Data[path].ToArray(); }
    public void Write(string path, byte[] bytes) { Writes++; Data[path] = bytes.ToArray(); AfterWrite?.Invoke(path); }
    public void Replace(string source, string destination) { Writes++; Data[destination] = Data[source]; Data.Remove(source); }
    public void Move(string source, string destination) => Replace(source, destination);
    public void Delete(string path) { Writes++; Data.Remove(path); }
    public void CreateDirectory(string path) { }
}

sealed class BackupStore : Store, IVersionBackupStorage {
    public string Backup;
    public Action BeforeBackup;
    public string ReserveVersionBackup() => "Data/scene-patches.json.backup-test";
    public string RelativeVersionBackup(string path) => path;
    public string VersionFingerprint() => Patch;
    public string BackupScenePatchFile() => BackupScenePatchFile(ReserveVersionBackup());
    public string BackupScenePatchFile(string path) { BeforeBackup?.Invoke(); Backup = Patch; return path; }
    public void RemoveVersionBackupIfUnchanged(string path) { Backup = null; }
    public bool MatchesPatchBackup(string path) => Backup != null && Backup == Patch;
    public bool VersionBackupExists(string path) => Backup != null;
}

sealed class FakePlacingPointer : IPlacingPointer {
    readonly double[] pointer, click, point;
    public FakePlacingPointer(double[] point, double[] click = null, double[] pointer = null) {
        this.point = point; this.click = click; this.pointer = pointer ?? click ?? new double[2];
    }
    public double[] Pointer => pointer;
    public double[] WorldClick => click;
    public double[] MapPoint(double[] screen) => point;
}

sealed class EditSessionWorld {
    public Scene Scene = new Scene();
    public Box Box = new Box { Position = new[] { -93.0, 8.0, 9.0 }, Rotation = new[] { 0.0, 1.0, 0.0, 0.0 } };
    public Box Other = new Box { Position = new[] { -50.0, 0.0, 0.0 }, Rotation = new[] { 0.0, 0.0, 0.0, 1.0 } };
    public Store Store = new Store();
    public NativeMapEditor MapEditor = new NativeMapEditor();
    public PatchEngine Engine;
    public PatchEditingSession Session;
    public bool AtUnderlying => Box.X == -93 && Box.Position[1] == 8 && Box.Position[2] == 9 && Box.Rotation.SequenceEqual(new[] { 0.0, 1.0, 0.0, 0.0 }) && Box.Active;
    public EditSessionWorld(string patch = null, string info = null, IStorage files = null, string[] maps = null, string[] mapPatches = null, string scenePatchFileKey = "") {
        if (maps != null) Scene.Maps = maps;
        if (mapPatches != null) Scene.MapPatches = mapPatches;
        Scene.Objects["p"] = new List<object> { Box };
        Scene.Objects["q"] = new List<object> { Other };
        Store.Patch = patch;
        if (info != null) Store.Info = info;
        else if (patch != null) Store.Info = Store.Info.Replace("\"rr/game >=0.6.2\"", "\"rr/game >=0.6.2\",\"crankyant/scene-patcher >=0.5.0\"");
        Engine = new PatchEngine(Scene);
        if (patch != null) Engine.Apply(patch, "author/pack");
        Session = new PatchEditingSession(Engine, MapEditor, files ?? Store, scenePatchFileKey: scenePatchFileKey);
        MapEditor.Session = Session;
    }
    public JObject Saved => JObject.Parse(Store.Patch);
    public JObject ScenePatchFile => JObject.Parse(Session.ScenePatchFileText!);
}
