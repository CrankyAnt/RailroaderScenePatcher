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

sealed class TestDiagnostics : IPatchDiagnostics
{
    public readonly List<PatchFailure> Rows = new List<PatchFailure>();
    public List<PatchFailure> Failures => Rows;

    public void Warning(PatchFailure failure) => Rows.Add(failure);
}

static class RuntimeRuns
{
    static readonly string[] PatcherDependency = { LoadedMod.PatcherId };

    internal static LoadedMod Mod(PatchSource source, string json) => new LoadedMod(source, json, PatcherDependency);

    internal static ScenePatchFileResult Load(PatchRuntime runtime, string json, PatchSource source)
    {
        var loaded = runtime.ApplyLoaded(new[] { Mod(source, json) }, null).Single();
        return loaded.Result
            ?? throw new TestFailureException("The load skipped the scene patch file: " + loaded.Skipped);
    }

    internal static ScenePatchFileResult InPlay(PatchEngine engine, string? json, params ModFeature[] on) =>
        NotNull(
            new PatchRuntime(engine, new TestDiagnostics(), ModFeature.RequiredVersion, "game-build")
                .ApplyLoaded(
                    new[]
                    {
                        Mod(new PatchSource("author/pack", null, "1.0"), NotNull(json))
                            .Following(() => ModFeaturesOn.Of(on)),
                    },
                    null
                )
                .Single()
                .Result
        );

    internal static ScenePatchFileResult? Early(
        PatchEngine engine,
        string json,
        string identifier,
        TargetIdentity target,
        object nativeTarget,
        IPatchDiagnostics? diagnostics = null
    ) =>
        new PatchRuntime(engine, diagnostics ?? new TestDiagnostics(), "0.5.0", "game-build").BeforeNativeCheck(
            () => new[] { Mod(new PatchSource(identifier, identifier, "1.0"), json) },
            target,
            nativeTarget
        );
}

sealed class ActionMapEditor : NativeMapEditor, INativeHistoryActions
{
    public IReadOnlyList<Action> GroupActions(object group) => ActionsOf(group);
}

sealed class MemoryFiles : IModFiles
{
    public readonly Dictionary<string, byte[]> Data = new Dictionary<string, byte[]>();
    public Action<string>? AfterWrite,
        BeforeRead;
    public int BackupReads,
        Writes;

    public bool Exists(string path) => Data.ContainsKey(path);

    public byte[] Read(string path)
    {
        BeforeRead?.Invoke(path);
        return Data[path].ToArray();
    }

    public void Write(string path, byte[] bytes)
    {
        Writes++;
        Data[path] = bytes.ToArray();
        AfterWrite?.Invoke(path);
    }

    public void Replace(string source, string destination)
    {
        Writes++;
        Data[destination] = Data[source];
        Data.Remove(source);
    }

    public void Move(string source, string destination) => Replace(source, destination);

    public void Delete(string path)
    {
        Writes++;
        Data.Remove(path);
    }

    public void CreateDirectory(string path) { }
}

sealed class BackupStore : Store, IVersionBackupStorage
{
    public string? Backup;
    public Action? BeforeBackup;
    public bool FailReserve;

    public string ReserveVersionBackup() =>
        FailReserve ? throw new IOException("reserve failed") : "Data/scene-patches.json.backup-test";

    public string RelativeVersionBackup(string path) => path;

    public string? VersionFingerprint() => Patch;

    public void BackupScenePatchFile(string path)
    {
        BeforeBackup?.Invoke();
        Backup = Patch;
    }

    public bool MatchesPatchBackup(string path) => Backup != null && Backup == Patch;

    public bool VersionBackupExists(string path) => Backup != null;
}

sealed class EditSessionWorld
{
    public Scene Scene = new Scene();
    public Box Box = new Box { Position = new[] { -93.0, 8.0, 9.0 }, Rotation = new[] { 0.0, 1.0, 0.0, 0.0 } };
    public Box Other = new Box { Position = new[] { -50.0, 0.0, 0.0 }, Rotation = new[] { 0.0, 0.0, 0.0, 1.0 } };
    public Store Store = new Store();
    public NativeMapEditor MapEditor = new NativeMapEditor();
    public PatchEngine Engine;
    public PatchEditingSession Session;
    public bool AtUnderlying =>
        Box.X == -93
        && Box.Position[1] == 8
        && Box.Position[2] == 9
        && Box.Rotation.SequenceEqual(new[] { 0.0, 1.0, 0.0, 0.0 })
        && Box.Active;

    public EditSessionWorld(
        string? patch = null,
        string? info = null,
        IStorage? files = null,
        string[]? maps = null,
        string[]? mapPatches = null,
        string scenePatchFileKey = ""
    )
    {
        if (maps != null)
            Scene.Maps = maps;
        if (mapPatches != null)
            Scene.MapPatches = mapPatches;
        Scene.Objects["p"] = new List<object> { Box };
        Scene.Objects["q"] = new List<object> { Other };
        Store.Patch = patch;
        if (info != null)
            Store.Info = info;
        else
            Store.Info = patch == null ? Store.UnlistedInfo : Store.ListedInfo;
        Engine = new PatchEngine(Scene);
        if (patch != null)
            Engine.Apply(patch, "author/pack");
        Session = new PatchEditingSession(Engine, MapEditor, files ?? Store, scenePatchFileKey: scenePatchFileKey);
        MapEditor.Session = Session;
    }

    public JObject Saved => JObject.Parse(NotNull(Store.Patch));
    public JObject ScenePatchFile => JObject.Parse(NotNull(Session.ScenePatchFileText));
}

class Store : IStorage
{
    public string? Patch;
    public const string UnlistedInfo =
        "{\"identifier\":\"author/pack\",\"version\":\"1.0.0\",\"dependencies\":{\"required\":[\"rr/game >=0.6.3\"]}}";
    public static readonly string ListedInfo = UnlistedInfo.Replace(
        "\"rr/game >=0.6.3\"",
        "\"rr/game >=0.6.3\",\"crankyant/scene-patcher >=0.5.0\""
    );
    public string Info = ListedInfo;
    public bool FailPatch,
        FailInfo,
        FailRead,
        FailInfoRead,
        NoInfo;
    public int PatchWrites,
        InfoWrites,
        MaxInfoWrites = Int32.MaxValue;

    public string? ReadScenePatchFile() => FailRead ? throw new IOException("read failed") : Patch;

    public void WriteScenePatchFile(string? text)
    {
        if (FailPatch)
            throw new IOException("patch write injected");
        Patch = text;
        PatchWrites++;
    }

    public void DeleteScenePatchFile() => WriteScenePatchFile(null);

    public string? ReadModInfo() =>
        FailInfoRead ? throw new IOException("metadata read injected")
        : NoInfo ? null
        : Info;

    public void WriteModInfo(string text)
    {
        if (FailInfo || InfoWrites == MaxInfoWrites)
            throw new IOException("metadata write injected");
        Info = text;
        InfoWrites++;
    }
}

sealed class FaultyFiles : DiskFiles
{
    public string? FailWrite,
        FailReplace;
    public int? ReplaceFailures;
    public bool RefuseReplace;
    public readonly List<string> Log = new List<string>();

    static bool Hit(string? prefix, string path) =>
        prefix != null && Path.GetFileName(path).StartsWith(prefix, StringComparison.Ordinal);

    public override void Write(string path, byte[] bytes)
    {
        if (!Hit(FailWrite, path))
        {
            base.Write(path, bytes);
            return;
        }
        File.WriteAllBytes(path, bytes.Take(bytes.Length / 2).ToArray());
        throw new IOException("write interrupted midway");
    }

    public override void Replace(string source, string destination)
    {
        Fail(destination);
        base.Replace(source, destination);
    }

    public override void Move(string source, string destination)
    {
        Fail(destination);
        base.Move(source, destination);
    }

    void Fail(string destination)
    {
        Log.Add("place " + Path.GetFileName(destination));
        if (!Hit(FailReplace, destination))
            return;
        if (RefuseReplace)
            throw new UnauthorizedAccessException("access to the path is denied");
        if (ReplaceFailures == null || ReplaceFailures-- > 0)
            throw new IOException("replace failed");
    }
}

class NativeMapEditor : INativeHistory
{
    sealed class Steps
    {
        public required string Name;
        public List<Action> Actions = new List<Action>();
    }

    readonly List<Steps> undo = new List<Steps>(),
        redo = new List<Steps>();
    Steps? current;
    bool undoing,
        redoing;
    PatchEditingSession? session;
    public int ChangeCount,
        CleanCount,
        MaxLevels = 50,
        NativeValue,
        NativeWrites,
        TerrainWrites,
        Alerts;
    public bool FailNative,
        ThrowInNativeAction;
    public string? Refusal { get; private set; }
    public PatchEditingSession Session
    {
        get => session ?? throw new MissingValueException();
        set => session = value;
    }
    public Action? HistoryStarted { get; set; }
    public Action? HistoryFinished { get; set; }
    public IReadOnlyList<object> UndoGroups => undo;
    public IReadOnlyList<object> RedoGroups => redo;

    protected static IReadOnlyList<Action> ActionsOf(object group) => ((Steps)group).Actions.ToArray();

    public bool CanUndo => undo.Count > 0;
    public bool CanRedo => redo.Count > 0;

    public void Register(Action inverse, string name)
    {
        var own = current == null;
        var group = current ?? new Steps { Name = name };
        current = group;
        group.Actions.Add(inverse);
        if (own)
            End();
    }

    public void Group(string name, Action edit)
    {
        current = new Steps { Name = name };
        try
        {
            edit();
        }
        catch
        {
            current.Actions.Clear();
            throw;
        }
        finally
        {
            End();
        }
    }

    void End()
    {
        var group = NotNull(current);
        if (group.Actions.Count > 0)
        {
            if (undoing)
                redo.Add(group);
            else if (redoing)
                undo.Add(group);
            else
            {
                undo.Add(group);
                redo.Clear();
                ChangeCount++;
                if (undo.Count > MaxLevels)
                    undo.RemoveAt(0);
            }
            session?.HistoryChanged();
        }
        current = null;
    }

    void Execute(List<Steps> source, ref bool flag, int delta)
    {
        if (source.Count == 0)
            return;
        Refusal = Session.RefuseHistoryStep(source[source.Count - 1].Actions);
        if (Refusal != null)
            return;
        Session.BeginHistoryExecution();
        HistoryStarted?.Invoke();
        Exception? error = null;
        flag = true;
        try
        {
            var group = source[source.Count - 1];
            source.RemoveAt(source.Count - 1);
            current = new Steps { Name = group.Name };
            for (var i = group.Actions.Count - 1; i >= 0; i--)
                group.Actions[i]();
            ChangeCount += delta;
            End();
        }
        catch (Exception e)
        {
            error = e;
        }
        finally
        {
            flag = false;
        }
        Session.EndHistoryExecution(error);
        HistoryFinished?.Invoke();
    }

    public void Undo() => Execute(undo, ref undoing, -1);

    public void Redo() => Execute(redo, ref redoing, 1);

    public void NativeEdit(int value)
    {
        var old = NativeValue;
        NativeValue = value;
        Register(
            () =>
            {
                if (ThrowInNativeAction)
                    throw new InvalidOperationException("native action injected");
                NativeEdit(old);
            },
            "Native edit"
        );
    }

    public bool NativeDirty => ChangeCount != CleanCount;
    public bool IsDirty => Session.IsDirty(NativeDirty);

    public string? Save()
    {
        try
        {
            Session.BeginSave();
            if (FailNative)
                throw new IOException("native write injected");
            NativeWrites++;
            CleanCount = ChangeCount;
            Session.CompleteNativeSave();
            return null;
        }
        catch (Exception e)
        {
            return Session.FailSave(e);
        }
    }

    public string? ClickSave()
    {
        var check = Session.CheckBeforeSave();
        if (!check.Allowed)
            return check.Reason;
        TerrainWrites++;
        var failure = Save();
        if (failure != null)
            Alerts++;
        return failure;
    }
}

sealed class SettingsFile : ISettingsStore
{
    internal string? Text;
    internal int Writes;
    internal bool FailRead,
        FailWrite;

    public string? Read() => FailRead ? throw new IOException("locked") : Text;

    public void Write(string text)
    {
        if (FailWrite)
            throw new IOException("read-only");
        Text = text;
        Writes++;
    }
}

sealed class RecordingLog : ILogOutput
{
    internal readonly List<KeyValuePair<LogLevel, string>> Lines = new List<KeyValuePair<LogLevel, string>>();

    public void Write(LogLevel level, string text)
    {
        Lines.Add(new KeyValuePair<LogLevel, string>(level, text));
    }

    internal IEnumerable<string> At(LogLevel level) => Lines.Where(l => l.Key == level).Select(l => l.Value);

    internal IEnumerable<string> PlayerLines =>
        Lines.Where(l => l.Key != LogLevel.Debug).Select(l => l.Key + " " + l.Value);

    internal static RecordingLog Capture(bool debug, Action run)
    {
        var log = new RecordingLog();
        var output = PatcherLog.Output;
        var enabled = PatcherLog.DebugEnabled;
        PatcherLog.Output = log;
        PatcherLog.DebugEnabled = debug;
        try
        {
            run();
        }
        finally
        {
            PatcherLog.Output = output;
            PatcherLog.DebugEnabled = enabled;
        }
        return log;
    }
}
