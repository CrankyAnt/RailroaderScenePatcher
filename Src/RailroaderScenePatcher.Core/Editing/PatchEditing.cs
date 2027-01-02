// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using static RailroaderScenePatcher.Core.PatchFiles.ModificationJson;

namespace RailroaderScenePatcher.Core.Editing;

public interface IStorage
{
    string? ReadScenePatchFile();
    void WriteScenePatchFile(string text);
    void DeleteScenePatchFile();
    string? ReadModInfo();
    void WriteModInfo(string text);
}

public interface INativeHistory
{
    IReadOnlyList<object> UndoGroups { get; }
    IReadOnlyList<object> RedoGroups { get; }
    void Register(Action inverse, string name);
    void Group(string name, Action edit);
}

public sealed class CoveragePreview
{
    internal CoveragePreview(
        IReadOnlyList<string> lines,
        string? error,
        bool unchanged = false,
        IReadOnlyList<SpanRange>? ranges = null
    )
    {
        Lines = lines;
        Error = error;
        Unchanged = unchanged;
        Ranges = ranges;
    }

    public IReadOnlyList<SpanRange>? Ranges { get; }
    public IReadOnlyList<string> Lines { get; }
    public string? Error { get; }
    public bool Unchanged { get; }
}

public readonly record struct SaveItem
{
    enum Part
    {
        MapData,
        PatchFile,
        PatcherDependency,
        ModDependencies,
        Terrain,
    }

    public static readonly SaveItem MapData = new(Part.MapData),
        PatchFile = new(Part.PatchFile),
        PatcherDependency = new(Part.PatcherDependency),
        ModDependencies = new(Part.ModDependencies),
        Terrain = new(Part.Terrain);

    readonly Part part;
    readonly int? tiles;

    SaveItem(Part part, int? tiles = null)
    {
        this.part = part;
        this.tiles = tiles;
    }

    public static SaveItem TerrainTiles(int count) => new(Part.Terrain, count);

    public string Name =>
        part switch
        {
            Part.MapData => "map data",
            Part.PatchFile => "scene patch file",
            Part.PatcherDependency => "patcher dependency",
            Part.ModDependencies => "mod dependencies",
            Part.Terrain when tiles is { } count => count.ToString(CultureInfo.InvariantCulture)
                + (count == 1 ? " terrain tile" : " terrain tiles"),
            Part.Terrain => "terrain data",
            _ => throw new ArgumentOutOfRangeException(nameof(part)),
        };

    public static string Names(IEnumerable<SaveItem> items) => String.Join(", ", items.Select(item => item.Name));

    public static string Sentence(IEnumerable<SaveItem> items) => DisplayText.List(items.Select(item => item.Name));
}

public sealed class SaveReport
{
    internal SaveReport(
        IEnumerable<SaveItem> completed,
        IEnumerable<SaveItem> outstanding,
        string? error,
        IEnumerable<SaveItem>? uncertain = null,
        bool correctable = false
    )
    {
        Correctable = correctable;
        Completed = completed.ToArray();
        Outstanding = outstanding.ToArray();
        Uncertain = uncertain?.ToArray() ?? Array.Empty<SaveItem>();
        Error = error;
    }

    public IReadOnlyList<SaveItem> Completed { get; }
    public IReadOnlyList<SaveItem> Outstanding { get; }
    public IReadOnlyList<SaveItem> Uncertain { get; }
    public string? Error { get; }
    public bool Correctable { get; }
    public string WriteStatus =>
        (
            Completed.Count != 0 ? "Completed writes: " + SaveItem.Names(Completed) + ". "
            : Uncertain.Count == 0 ? "Completed writes: none. "
            : ""
        )
        + (Outstanding.Count == 0 ? "" : "Still to save: " + SaveItem.Names(Outstanding) + ". ")
        + (
            Uncertain.Count == 0
                ? ""
                : "The patcher couldn't verify whether the "
                    + SaveItem.Sentence(Uncertain)
                    + " was saved. Some of it may already be on disk. "
        )
        + "Edits remain in memory.";
}

internal sealed class HistoryIdentity
{
    sealed class Token
    {
        internal long Value;
    }

    readonly ConditionalWeakTable<object, Token> tokens = new ConditionalWeakTable<object, Token>();
    readonly INativeHistory history;
    List<long> last = new List<long>();
    long next,
        floor,
        pendingUndo,
        pendingRedo;
    int undoCount,
        redoCount;
    bool executing;

    internal HistoryIdentity(INativeHistory history)
    {
        this.history = history;
        floor = ++next;
        Observe();
    }

    long TokenFor(object group) => tokens.GetValue(group, _ => new Token { Value = ++next }).Value;

    long TopToken(IReadOnlyList<object> groups) => groups.Count == 0 ? 0 : TokenFor(groups[groups.Count - 1]);

    internal long Current
    {
        get
        {
            Observe();
            return last.Count == 0 ? floor : last[last.Count - 1];
        }
    }

    internal void Observe()
    {
        if (executing)
            return;
        var now = history.UndoGroups.Select(TokenFor).ToList();
        if (last.Count > 0)
        {
            if (now.Count == 0)
            {
                if (last.Count != 1 || !history.RedoGroups.Any(g => TokenFor(g) == last[0]))
                    floor = ++next;
            }
            else if (now[0] != last[0])
            {
                var kept = last.IndexOf(now[0]);
                floor = kept > 0 ? last[kept - 1] : ++next;
            }
        }
        last = now;
    }

    internal void Begin()
    {
        Observe();
        executing = true;
        undoCount = history.UndoGroups.Count;
        redoCount = history.RedoGroups.Count;
        pendingUndo = TopToken(history.UndoGroups);
        pendingRedo = TopToken(history.RedoGroups);
    }

    internal void End(bool failed)
    {
        if (!executing)
            return;
        executing = false;
        if (!failed)
        {
            var undo = history.UndoGroups;
            var redo = history.RedoGroups;
            if (undo.Count < undoCount && redo.Count > redoCount)
                Assign(redo[redo.Count - 1], pendingUndo);
            else if (redo.Count < redoCount && undo.Count > undoCount)
                Assign(undo[undo.Count - 1], pendingRedo);
        }
        Observe();
    }

    void Assign(object group, long value)
    {
        tokens.Remove(group);
        tokens.Add(group, new Token { Value = value });
    }
}

internal static class DependencyMetadata
{
    static readonly Regex Version = new Regex("^(\\d+)\\.(\\d+)\\.(\\d+)([a-z]?)$");
    static readonly string[] Operators = { ">=", "<=", "==", ">", "<", "~", "^" };
    static readonly char[] SpaceSeparator = { ' ' };

    internal static int Number(string? version) =>
        TryNumber(version, out var number)
            ? number
            : throw new InvalidOperationException("'" + version + "' is not a mod version");

    internal static bool TryNumber(string? version, out int number)
    {
        number = 0;
        var match = Version.Match(version ?? "");
        if (
            !match.Success
            || !Int32.TryParse(match.Groups[1].Value, out var major)
            || !Int32.TryParse(match.Groups[2].Value, out var minor)
            || !Int32.TryParse(match.Groups[3].Value, out var patch)
            || major > 2146
            || minor > 99
            || patch > 99
        )
            return false;
        number =
            major * 1000000
            + minor * 10000
            + patch * 100
            + (match.Groups[4].Value.Length == 0 ? 0 : match.Groups[4].Value[0] - 'a' + 1);
        return true;
    }

    static bool Satisfies(int version, string op, int bound)
    {
        switch (op)
        {
            case ">=":
                return version >= bound;
            case ">":
                return version > bound;
            case "<=":
                return version <= bound;
            case "<":
                return version < bound;
            case "~":
                return version >= bound && version < (bound / 10000 + 1) * 10000;
            case "^":
                return version >= bound
                    && version < (bound / 1000000 == 0 ? (bound / 10000 + 1) * 10000 : (bound / 1000000 + 1) * 1000000);
            default:
                return version == bound;
        }
    }

    internal static bool Lists(string? info, string modId)
    {
        if (info == null)
            throw new SaveRefusalException(MissingInfo);
        JObject root;
        try
        {
            root = JObject.Parse(info);
        }
        catch (JsonException e)
        {
            throw new SaveRefusalException(UnreadableInfo + e.Message);
        }
        return RequiredEntries(root).Any(entry => IsFor(entry.Text, modId));
    }

    internal static string? ModId(string? entry) =>
        entry?.Split(SpaceSeparator, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();

    internal static bool IsFor(string? entry, string modId) => ModId(entry) == modId;

    internal static IEnumerable<(JToken Token, string Text)> RequiredEntries(JObject info)
    {
        if ((info["dependencies"] as JObject)?["required"] is not JArray required)
            yield break;
        foreach (var token in required)
            if (token is JValue { Value: string text })
                yield return (token, text);
    }

    const string MissingInfo = "The mod's Info.json is missing",
        UnreadableInfo = "The mod's Info.json is unreadable: ";

    static PreservingJson Read(string? info)
    {
        if (info == null)
            throw new SaveRefusalException(MissingInfo);
        PreservingJson json;
        try
        {
            json = PreservingJson.Parse(info);
        }
        catch (Exception e) when (e is JsonException || e is ArgumentException)
        {
            throw new SaveRefusalException(UnreadableInfo + e.Message);
        }
        if (!(json.Root is JObject) || !json.Exact)
            throw new SaveRefusalException("The mod's Info.json cannot be rewritten without changing its content");
        return json;
    }

    static JArray Required(PreservingJson json)
    {
        var root = (JObject)json.Root;
        if (root["dependencies"] == null)
            root["dependencies"] = new JObject();
        if (!(root["dependencies"] is JObject dependencies))
            throw new SaveRefusalException("The dependencies field in Info.json is not an object");
        if (dependencies["required"] == null)
            dependencies["required"] = new JArray();
        if (!(dependencies["required"] is JArray required) || required.Any(x => x.Type != JTokenType.String))
            throw new SaveRefusalException(
                "The required field under dependencies in Info.json is not a list of strings"
            );
        return required;
    }

    static (JToken Token, string Text)? Find(PreservingJson json, string modId)
    {
        var found = RequiredEntries((JObject)json.Root).Where(entry => IsFor(entry.Text, modId)).ToArray();
        if (found.Length > 1)
            throw new SaveRefusalException("Info.json lists " + modId + " more than once");
        return found.Length == 0 ? null : found[0];
    }

    internal static string? Remove(string? info, string modId, out string? removed)
    {
        removed = null;
        var json = Read(info);
        Required(json);
        if (Find(json, modId) is not { } entry)
            return null;
        removed = entry.Text;
        entry.Token.Remove();
        return json.Write();
    }

    internal static string? Restore(string? info, string modId, string entry)
    {
        var json = Read(info);
        var required = Required(json);
        if (Find(json, modId) != null)
            return null;
        required.Add(entry);
        return json.Write();
    }

    internal static string? Raise(string? info, string modId, string minimum)
    {
        var json = Read(info);
        var required = Required(json);
        var existing = Find(json, modId);
        var need = Number(minimum);
        var entry = modId + " >=" + minimum;
        if (existing is not { } found)
            required.Add(entry);
        else
        {
            var parts = found.Text.Split(SpaceSeparator, StringSplitOptions.RemoveEmptyEntries);
            var constraints = new List<KeyValuePair<string, string>>();
            for (var i = 1; i < parts.Length; i++)
            {
                var text = parts[i];
                if (Operators.Contains(text) && i + 1 < parts.Length)
                    text += parts[++i];
                var op = Operators.FirstOrDefault(o => text.StartsWith(o, StringComparison.Ordinal)) ?? "";
                constraints.Add(new KeyValuePair<string, string>(op, text.Substring(op.Length).Trim()));
            }
            int Bound(string value) =>
                TryNumber(value, out var bound)
                    ? bound
                    : throw new SaveRefusalException(
                        "Info.json constrains " + modId + " to '" + value + "', which is not a mod version"
                    );
            if (constraints.Any(c => c.Key != "<" && c.Key != "<=" && Bound(c.Value) >= need))
                return null;
            var kept = constraints.Where(c => c.Key != ">=" && c.Key != ">").ToList();
            var excluding = kept.FirstOrDefault(c => !Satisfies(need, c.Key, Bound(c.Value)));
            if (excluding.Value != null)
                throw new SaveRefusalException(
                    "Info.json constrains "
                        + modId
                        + " to "
                        + excluding.Key
                        + excluding.Value
                        + ", which excludes the required minimum "
                        + minimum
                        + ". Correct that constraint and save again."
                );
            found.Token.Replace(
                String.Join(" ", new[] { entry }.Concat(kept.Select(c => (c.Key.Length == 0 ? "==" : c.Key) + c.Value)))
            );
        }
        return json.Write();
    }
}

public sealed class PatchEditingSession : IPlacementEditor, IModificationReadout, IMilestoneEntries
{
    public const string ImportSaveRefusal = "An import is open in Scene Patcher. Click Import or Cancel first.";
    public const string FollowingPlacementVersion = "0.5.0";
    public const string DetectionIdCodeLetter = "P";
    public const string SeveralModifications =
        "This scene patch file has more than one modification for this object. Combine them into one modification in the file.";
    const string EditName = "Edit scene object",
        EditSeveralName = "Edit scene objects",
        RemoveAllName = "Remove all modifications",
        DiscardedStep = "This Undo or Redo step has no effect because you discarded the edit.";

    readonly PatchEngine engine;
    readonly OtherPlacesReader otherPlaces;
    readonly SceneTargetHandler scene;
    readonly INativeHistory history;
    readonly IStorage storage;
    readonly string scenePatchFileKey;
    readonly HistoryIdentity identity;
    readonly HistoryIdentity? nativeIdentity;
    readonly PatchFileVersionAndRecovery versionRecovery;
    readonly PatchImportCoordinator imports;
    readonly EditBatch batch = new EditBatch();
    readonly EmptyFileCleanupCoordinator cleanup;
    readonly InfoDependencies dependency;
    bool historyExecuting,
        alignNativeCleanPending;
    readonly ConditionalWeakTable<Action, Action<StepEffect>> patchActions =
        new ConditionalWeakTable<Action, Action<StepEffect>>();
    long savedNativeIdentity;
    ScenePatchFile? scenePatchFile;
    readonly List<SaveItem> written = new List<SaveItem>();
    string? diskText;
    JToken? saved;
    (ScenePatchFile File, int Version)? compared;
    bool differs;
    long savedIdentity;
    bool uncertain;
    string? unrecovered;

    public MilestoneEditing Milestones { get; }

    public string ModId => scenePatchFileKey;
    public string ScenePatchFileKey => scenePatchFileKey;
    public Action? ModObjectsChanged { get; set; }
    public Action<TargetIdentity>? Replayed { get; set; }
    public Func<TargetIdentity, string?>? ListedName { get; set; }
    internal Action<string, StatusTone>? HistoryNotice { get; set; }
    public Action? OutstandingMayHaveChanged { get; set; }

    sealed class StepEffect
    {
        internal readonly HashSet<string> Removed = new HashSet<string>(StringComparer.Ordinal);
        internal readonly List<(string Key, JObject Value)> Written = new List<(string Key, JObject Value)>();
    }

    void RegisterPatchAction(Action action, string name, Action<StepEffect> effect)
    {
        patchActions.Add(action, effect);
        if (batch.TryCapture(action))
            return;
        history.Register(action, name);
    }

    void RegisterPatchBatch(Action action, string name, IReadOnlyList<Action> parts) =>
        RegisterPatchAction(action, name, step =>
        {
            foreach (var part in parts)
                if (patchActions.TryGetValue(part, out var effect))
                    effect(step);
        });

    Outcome RunTogether(string name, Func<Outcome> edits)
    {
        var priorSteps = imports.SnapshotStepKeys();
        var (outcome, steps) = KeepingTargets(() => batch.Run(edits, () => imports.RestoreStepKeys(priorSteps)));
        if (steps.Count != 0)
            RegisterTogether(name, steps);
        return outcome;
    }

    T KeepingTargets<T>(Func<T> edits)
    {
        var resolving = engine.ResolveOverride;
        engine.ResolveOverride = ReconcileTarget;
        try
        {
            return edits();
        }
        finally
        {
            engine.ResolveOverride = resolving;
        }
    }

    void RegisterTogether(string name, IReadOnlyList<Action> steps) =>
        RegisterPatchBatch(() => RegisterTogether(name, KeepingTargets(() => batch.Reverse(steps))), name, steps);

    void RecordStep(string name, string key, Action<int, int> replay, Action<StepEffect, int, int> effect)
    {
        var generation = versionRecovery.VersionGeneration;
        var keyGeneration = imports.KeyGeneration(key);
        imports.RecordStepKey(key);
        RegisterPatchAction(
            () => replay(generation, keyGeneration),
            name,
            step => effect(step, generation, keyGeneration)
        );
    }

    bool StepIsCurrent(string key, int generation, int keyGeneration) =>
        generation == versionRecovery.VersionGeneration && keyGeneration == imports.KeyGeneration(key);

    void AdoptSavedText(string? text)
    {
        diskText = text;
        saved = text == null ? null : PreservingJson.Parse(text).Root;
        compared = null;
    }

    void NotifyModObjectsChanged() => Notify("mod object change", () => ModObjectsChanged?.Invoke());

    void NotifyHistory(string message, StatusTone tone) =>
        Notify("history notice", () => HistoryNotice?.Invoke(message, tone));

    void NotifyReplayed(TargetIdentity target) => Notify("replay", () => Replayed?.Invoke(target));

    static void Notify(string what, Action notify)
    {
        try
        {
            notify();
        }
        catch (Exception e)
        {
            PatcherLog.Debug("A listener for " + what + " failed: " + PatcherLog.Reason(e, useBaseException: true));
        }
    }

    public FileVersionState VersionState => versionRecovery.VersionState;
    public string? ObservedVersion => versionRecovery.ObservedVersion;
    public string? VersionMessage => versionRecovery.VersionMessage;
    public bool VersionFileMissing => versionRecovery.VersionFileMissing;
    public ScenePatchFileResult? LastVersionApplication => versionRecovery.LastVersionApplication;
    public bool CanSaveForReload => versionRecovery.CanSaveForReload && DependencyProblem == DependencyProblem.None;
    public string? SaveRefusal => versionRecovery.SaveRefusal ?? DependencyRefusal;
    public string? BackupPreview => versionRecovery.BackupPreview;
    public bool CanStartFresh => versionRecovery.CanStartFresh(Blocked != null, scenePatchFile != null);
    public IReadOnlyList<ScenePatchFileDiagnostic> ScenePatchFileDiagnostics =>
        versionRecovery.ScenePatchFileDiagnostics.Any(d => Outdated(d.Modification))
            ? versionRecovery.ScenePatchFileDiagnostics.Where(d => !Outdated(d.Modification)).ToArray()
            : versionRecovery.ScenePatchFileDiagnostics;

    public bool Outdated(ModificationEntry? refused) =>
        refused != null
        && scenePatchFile != null
        && Blocked == null
        && VersionState == FileVersionState.None
        && !refused.HeldBy(scenePatchFile);

    public ScenePatchFileResult? LastReread => versionRecovery.LastReread;
    public string? LastBackup => versionRecovery.LastBackup;
    public bool FreshStartPending => versionRecovery.FreshStartPending;

    public DependencyProblem DependencyProblem =>
        versionRecovery.CanSaveForReload && Import == null ? dependency.Problem : DependencyProblem.None;

    string? DependencyRefusal =>
        DependencyProblem switch
        {
            DependencyProblem.Missing => "Info.json no longer lists Scene Patcher as a required mod. Click "
                + FilePanelState.RestoreDependency
                + " in Scene Patcher.",
            DependencyProblem.Unreadable => ScenePatchFile.WithoutFinalPeriod(dependency.UnreadableReason)
                + ". Correct Info.json outside Scene Patcher.",
            _ => null,
        };
    internal string? InfoUnreadableReason => dependency.UnreadableReason;

    public Outcome RestoreDependency()
    {
        var outcome = new Outcome();
        try
        {
            dependency.Raise(MinimumPatcherVersion);
            outcome.Applied = true;
        }
        catch (Exception e)
        {
            outcome.Error = PatcherLog.Reason(e);
        }
        CheckFileVersion();
        return outcome;
    }

    static bool HasContent(JToken? root) =>
        (root as JObject)?["modifications"] is JObject { Count: > 0 } || ScenePatchFile.EntryCount(root) != 0;

    static bool HasContent(string? text)
    {
        try
        {
            return text != null && HasContent(PreservingJson.Parse(text).Root);
        }
        catch (Exception e) when (e is JsonException || e is ArgumentException)
        {
            return false;
        }
    }

    public void CheckFileVersion()
    {
        var (outcome, readFile, readText) = versionRecovery.CheckFileVersion(scenePatchFile != null, ChangedOutside);
        if (readFile)
            cleanup.CancelIfFileChanged(ContentCount, readText, ChangedOutside);
        if (outcome == FileVersionCheckOutcome.Failed)
        {
            cleanup.CancelPending(ContentCount);
            imports.CancelImport();
            versionRecovery.ReserveVersionBackupIfNeeded();
        }
        else if (outcome == FileVersionCheckOutcome.Clean || outcome == FileVersionCheckOutcome.Repair)
        {
            imports.CancelImport();
        }
        else if (outcome == FileVersionCheckOutcome.Changed)
        {
            imports.ExpireIfStale(ObservedVersion);
        }
        dependency.Check(
            readFile
                && !HasPendingEmptyFileCleanup
                && (outcome == FileVersionCheckOutcome.Clean ? HasContent(saved) : HasContent(readText))
        );
    }

    public Outcome KeepEditorVersion(string? shownVersion)
    {
        var outcome = versionRecovery.KeepEditorVersion(shownVersion, CheckFileVersion);
        if (outcome.Applied)
            imports.CancelImport();
        return outcome;
    }

    public Outcome UseFileVersion(string? shownVersion)
    {
        var replaced = new HashSet<string>(
            scenePatchFile?.Objects.Select(held => held.Key) ?? Enumerable.Empty<string>(),
            StringComparer.Ordinal
        );
        var outcome = versionRecovery.UseFileVersion(
            shownVersion,
            scenePatchFile,
            CheckFileVersion,
            key => NotAppliedOf(key) != null,
            (target, resolved, key, item) =>
                Commit(target, resolved, null, key, item, Editable.Of(key).None, removedTogether: replaced),
            (loaded, text) =>
            {
                scenePatchFile = loaded;
                AdoptSavedText(text);
                imports.ResetStartState(loaded);
                imports.ClearStepKeys();
                imports.CancelImport();
                ResetApplied(loaded.Modifications);
            },
            original => scenePatchFile = original,
            NotifyModObjectsChanged
        );
        KeepEditorToolsParts();
        return outcome;
    }

    bool HasMapEdits(bool nativeDirty) =>
        nativeDirty || identity.Current != savedIdentity || unrecovered != null || uncertain;

    public Outcome Reread(bool confirmed, bool nativeDirty = false) =>
        versionRecovery.Reread(
            confirmed,
            Blocked != null,
            scenePatchFile != null,
            HasMapEdits(nativeDirty),
            (loaded, text) =>
            {
                scenePatchFile = loaded;
                AdoptSavedText(text);
                imports.ResetStartState(loaded);
                dependency.Check(HasContent(saved));
                blockedState = null;
                ResetApplied(loaded.Modifications);
            }
        );

    public Outcome FreshStart(bool confirmed, bool nativeDirty = false) =>
        versionRecovery.FreshStart(
            confirmed,
            Blocked != null,
            scenePatchFile != null,
            HasMapEdits(nativeDirty),
            fresh =>
            {
                scenePatchFile = fresh;
                imports.ResetStartState(fresh);
                ResetApplied(fresh.Modifications);
                saved = null;
                compared = null;
                blockedState = null;
            }
        );

    public ImportOverview? Import => imports.Import;
    public bool ImportOutdated
    {
        get => imports.ImportOutdated;
        set => imports.ImportOutdated = value;
    }
    public ImportResult? LastImport => imports.LastImport;

    public Outcome OpenImport() => imports.OpenImport(Blocked, scenePatchFile, saved, CheckFileVersion);

    public void CancelImport() => imports.CancelImport();

    public void ChooseImportVersion(int conflict, bool useFile) => imports.ChooseImportVersion(conflict, useFile);

    public Outcome ApplyImport()
    {
        var outcome = imports.ApplyImport(
            Blocked,
            scenePatchFile,
            doc => scenePatchFile = doc,
            AdoptSavedText,
            Reapplied,
            Refuse,
            NotifyModObjectsChanged
        );
        KeepEditorToolsParts();
        if (outcome.Applied)
        {
            try
            {
                OutstandingMayHaveChanged?.Invoke();
            }
            catch { }
        }
        return outcome;
    }

    const string CleanupReviewChanged = "The scene patch file changed. Review the removal again.";

    bool ChangedSinceShown(string? shownVersion)
    {
        CheckFileVersion();
        return !String.Equals(ObservedVersion, shownVersion, StringComparison.Ordinal);
    }

    bool CanChooseCleanup =>
        scenePatchFile != null
        && Blocked == null
        && SaveRefusal == null
        && !FreshStartPending
        && !versionRecovery.AcceptedVersion;
    public int ModificationCount => scenePatchFile?.Objects.Count() ?? 0;
    int ContentCount => ModificationCount + ScenePatchFile.EntryCount(scenePatchFile?.Root);
    public bool CanOfferEmptyFileCleanup => cleanup.CanOffer(CanChooseCleanup, ContentCount, diskText != null);
    public bool HasPendingEmptyFileCleanup => cleanup.HasPending(ContentCount);
    public IReadOnlyList<string> CleanupUnknownContent => EmptyFileCleanupCoordinator.UnknownContent(scenePatchFile);

    bool NothingToCleanUp()
    {
        if (!CanChooseCleanup || diskText != null || cleanup.RestoreDeletedFile(ContentCount))
            return false;
        try
        {
            return storage.ReadScenePatchFile() == null && !dependency.CanRemove();
        }
        catch (Exception e)
        {
            PatcherLog.Debug(() => "Checking for an empty scene patch file: " + PatcherLog.Reason(e));
            return false;
        }
    }

    IReadOnlyList<string>? CleanupQuestion() =>
        ContentCount != ModificationCount || NothingToCleanUp() ? null : CleanupUnknownContent;

    public IReadOnlyList<string>? CleanupForRemoveAll() =>
        ModificationCount == 0 || ManagedEntries().Count != 0 ? null : CleanupQuestion();

    public IReadOnlyList<string>? CleanupForRemoval(TargetIdentity? target)
    {
        if (!CanChooseCleanup || target == null || ModificationCount == 0 || scenePatchFile == null)
            return null;
        if (ModObjectOperations.ModObject(scenePatchFile, target) is { } modObject)
            return
                ModObjectOperations.ModObjectChildKeys(scenePatchFile, modObject.Key, modObject.Path).Count + 1
                == ModificationCount
                ? CleanupQuestion()
                : null;
        return ModificationCount == 1 && IsChanged(target) ? CleanupQuestion() : null;
    }

    public IReadOnlyList<string>? CleanupForRemoval(IReadOnlyList<TargetIdentity>? targets)
    {
        if (targets == null || targets.Count == 0)
            return null;
        if (targets.Count == 1)
            return CleanupForRemoval(targets[0]);
        if (
            !CanChooseCleanup
            || ModificationCount == 0
            || targets.Any(target => ModObjectOperations.ModObjectKey(scenePatchFile, target) != null)
        )
            return null;
        return targets.Count(target => IsChanged(target) && !IsManaged(target)) == ModificationCount
            ? CleanupQuestion()
            : null;
    }

    public Outcome Remove(TargetIdentity target, InspectedTarget? inspected, EmptyFileChoice? choice)
    {
        if (choice is not { } chosen)
            return Remove(target, inspected);
        if (chosen == EmptyFileChoice.Cancel)
            return new Outcome();
        if (CleanupForRemoval(target) == null)
            return new Outcome { Error = CleanupReviewChanged };
        return cleanup.ApplyRemoval(
            chosen,
            "Remove scene modification",
            () => Remove(target, inspected),
            () => versionRecovery.VersionGeneration,
            RegisterPatchBatch
        );
    }

    public Outcome RemoveTogether(
        IReadOnlyList<TargetIdentity> targets,
        InspectedTarget? inspected,
        EmptyFileChoice? choice = null
    )
    {
        if (choice == EmptyFileChoice.Cancel)
            return new Outcome();
        Outcome RemoveEach()
        {
            var outcome = new Outcome { Applied = true, Unchanged = true };
            var kept = new List<TargetIdentity>();
            for (var i = 0; i < targets.Count; i++)
            {
                if (!IsChanged(targets[i]))
                    continue;
                if (IsManaged(targets[i]))
                {
                    kept.Add(targets[i]);
                    continue;
                }
                outcome = Remove(targets[i], i == 0 ? inspected : null);
                if (!outcome.Applied)
                    return outcome;
            }
            outcome.Notice = KeptNotice(kept) ?? outcome.Notice;
            return outcome;
        }
        if (choice.HasValue)
        {
            if (CleanupForRemoval(targets) == null)
                return new Outcome { Error = CleanupReviewChanged };
            var priorSteps = imports.SnapshotStepKeys();
            return cleanup.ApplyRemoval(
                choice.Value,
                "Remove scene modification",
                RemoveEach,
                () => versionRecovery.VersionGeneration,
                RegisterPatchBatch,
                () => imports.RestoreStepKeys(priorSteps)
            );
        }
        return RunTogether("Remove scene modification", RemoveEach);
    }

    public Outcome ChooseEmptyFileCleanup(EmptyFileChoice choice, string? shownVersion)
    {
        if (choice == EmptyFileChoice.Cancel)
            return new Outcome { Applied = true, Unchanged = true };
        if (ChangedSinceShown(shownVersion) || !CanOfferEmptyFileCleanup)
            return new Outcome { Error = CleanupReviewChanged };
        if (choice == EmptyFileChoice.Keep)
            return new Outcome { Applied = true, Unchanged = true };
        return cleanup.ApplyRemoval(
            choice,
            "Remove empty scene patch file on Save",
            () => new Outcome { Applied = true },
            () => versionRecovery.VersionGeneration,
            RegisterPatchBatch
        );
    }

    public Outcome RemoveAll(EmptyFileChoice? choice, string? shownVersion)
    {
        if (choice == EmptyFileChoice.Cancel)
            return new Outcome();
        if (
            ChangedSinceShown(shownVersion)
            || !CanChooseCleanup
            || ModificationCount == 0
            || choice != null && (ManagedEntries().Count != 0 || ContentCount != ModificationCount)
        )
            return new Outcome { Error = CleanupReviewChanged };
        if (choice is not { } chosen)
            return RunTogether(RemoveAllName, RemoveAllEntries);
        var priorSteps = imports.SnapshotStepKeys();
        return cleanup.ApplyRemoval(
            chosen,
            RemoveAllName,
            RemoveAllEntries,
            () => versionRecovery.VersionGeneration,
            RegisterPatchBatch,
            () => imports.RestoreStepKeys(priorSteps)
        );
    }

    Dictionary<string, TargetIdentity> ManagedEntries()
    {
        var managed = new Dictionary<string, TargetIdentity>(StringComparer.Ordinal);
        if (engine.EditorTools != null && scenePatchFile != null)
            foreach (var item in scenePatchFile.Items)
                if (TryParseTarget(item) is { } target && IsManaged(target))
                    managed[ScenePatchFile.Key(item)] = target;
        return managed;
    }

    Outcome RemoveAllEntries()
    {
        var outcome = new Outcome();
        try
        {
            var file = Editable;
            var kept = ManagedEntries();
            while (ModificationCount != kept.Count)
            {
                var entries = file
                    .Objects.Where(held => !kept.ContainsKey(held.Key))
                    .OrderBy(held => held.Key, StringComparer.Ordinal)
                    .ToDictionary(held => held.Key, held => held.Shown ?? held.Values.First(), StringComparer.Ordinal);
                var key = entries.Keys.FirstOrDefault(k => RemainingDependents(k, Array.Empty<string>()).Count == 0)
                    ?? entries.Keys.FirstOrDefault(k => NotAppliedOf(k) != null);
                if (key == null && kept.Count != 0)
                    break;
                if (key == null)
                    throw new InvalidOperationException(
                        "The patcher couldn't remove the modifications in dependency order."
                    );
                var value = entries[key];
                var notApplied = NotAppliedOf(key);
                if (notApplied != null)
                {
                    if (TryParseTarget(value) is { } refused && CleanupUnverified(refused, Resolve(refused)))
                        throw CleanupUnverifiedRefusal();
                    ReplayUnappliedRemoval(
                        file.Of(key).None,
                        notApplied.Reason,
                        versionRecovery.VersionGeneration,
                        imports.KeyGeneration(key)
                    );
                    imports.RecordStepKey(key);
                    continue;
                }
                var target = PatchEngine.ParseTarget(value["target"] as JObject);
                var resolved = Resolve(target);
                if (CleanupUnverified(target, resolved))
                    throw CleanupUnverifiedRefusal();
                if (value[ModObjects.SourceMember] != null)
                {
                    var withdrawn = WithdrawModObject(key, target, null);
                    RecordStep(
                        RemoveAllName,
                        key,
                        (g, kg) => ReplayModObject(RemoveAllName, key, target, withdrawn, NoParts, g, kg),
                        (step, g, kg) => ModObjectEffect(step, key, withdrawn, NoParts, g, kg)
                    );
                }
                else
                {
                    if (resolved == null)
                        throw new InvalidOperationException(
                            "The patcher couldn't find the object for modification " + key + "."
                        );
                    scene.Preflight(resolved);
                    var before = Commit(
                        target,
                        resolved,
                        null,
                        key,
                        file.Modifications[key] as JObject,
                        file.Of(key).None
                    );
                    RecordStep(
                        RemoveAllName,
                        key,
                        (g, kg) => Replay(RemoveAllName, key, target, before, g, kg),
                        (step, g, kg) => ReplayEffect(step, key, before, g, kg)
                    );
                }
            }
            outcome.Notice = KeptNotice(kept.Values);
            outcome.Applied = true;
        }
        catch (Exception e)
        {
            Fail(outcome, e);
        }
        return outcome;
    }

    bool CleanupUnverified(TargetIdentity target, object? resolved) =>
        CleanupUnverified(target) || resolved != null && engine.IsUnsafe(resolved);

    static InvalidOperationException CleanupUnverifiedRefusal() =>
        new InvalidOperationException(
            "Cleanup for this object couldn't be verified. " + WindowGuidance.RecheckBeforeEditing
        );

    static TargetIdentity? TryParseTarget(JObject item)
    {
        try
        {
            return PatchEngine.ParseTarget(item["target"] as JObject);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    void ReplayUnappliedRemoval(ObjectVariants next, string reason, int generation, int keyGeneration)
    {
        var key = next.Key;
        var current = next;
        if (StepIsCurrent(key, generation, keyGeneration))
        {
            var file = Editable;
            current = file.Of(key);
            if (!next.Any && engine.StandingModObject(scenePatchFileKey, key) is { } standing)
            {
                engine.RemoveModObject(scenePatchFileKey, key, standing);
                NotifyModObjectsChanged();
            }
            file.Hold(next);
            Refuse(key, next.Shown, reason);
        }
        RegisterPatchAction(
            () => ReplayUnappliedRemoval(current, reason, generation, keyGeneration),
            RemoveAllName,
            step =>
            {
                if (
                    !current.Any
                    && StepIsCurrent(key, generation, keyGeneration)
                    && scenePatchFile?.Of(key).Any == true
                )
                    step.Removed.Add(key);
            }
        );
    }

    public bool IsModObject(TargetIdentity? target) => ModObjectOperations.ModObjectKey(scenePatchFile, target) != null;

    public PatchSource? CreatedBy(TargetIdentity? target) =>
        target == null ? null : engine.UnderlyingCreation(target)?.Supplier;

    public PatchSource? RootCreatedBy(TargetIdentity target) => engine.UnderlyingRootCreator(target);

    public IReadOnlyList<PatchSource> ChangedBy(TargetIdentity target) =>
        Resolve(target) is { } resolved
            ? engine.UnderlyingSuppliers(resolved).Distinct().ToList()
            : Array.Empty<PatchSource>();

    internal PatchSource? KeptInactiveBy(TargetIdentity target) =>
        !HasActivityValue(target) && Resolve(target) is { } resolved ? engine.UnderlyingDeactivation(resolved) : null;

    public TargetIdentity? DuplicateSource(TargetIdentity? target) =>
        ModObjectOperations.DuplicateSource(scenePatchFile, engine, scenePatchFileKey, target);

    public IReadOnlyList<TargetIdentity> MastControllersAt(Placement? placement) =>
        ModObjectOperations.MastControllersAt(scene, placement);

    public DuplicatePlacement DuplicatePlacementFrom(TargetIdentity source, Placement sourcePlacement) =>
        DuplicatePlacement.For(engine, DuplicateSource(source) ?? source, sourcePlacement);

    public Outcome PlaceModObject(
        TargetIdentity inspectedObject,
        Placement? placement,
        InspectedTarget? inspected = null,
        string? group = null,
        Func<int, int>? next = null,
        TargetIdentity? mastController = null
    )
    {
        const string name = "Place mod object";
        var outcome = new Outcome();
        try
        {
            if (engine.EditorTools != null)
                RefuseManaged(inspectedObject, Resolve(inspectedObject));
            var (key, identity, value, padsOnTakenTrack) = ModObjectOperations.PreparePlacement(
                Editable,
                engine,
                scenePatchFileKey,
                inspectedObject,
                placement,
                inspected,
                group,
                next,
                mastController,
                NewId,
                () => FileMarkerIds()
            );
            outcome.Target = identity;
            var built = EstablishModObject(key, identity, value);
            var owned = DisablePadsOnTakenTrack(key, identity, built, padsOnTakenTrack);
            outcome.ResolvedTarget = built;
            RecordStep(
                name,
                key,
                (g, kg) => ReplayModObject(name, key, identity, null, owned, g, kg),
                (step, g, kg) => ModObjectEffect(step, key, null, owned, g, kg)
            );
            outcome.Applied = true;
        }
        catch (Exception e)
        {
            Fail(outcome, e);
        }
        if (outcome.Applied || outcome.Failure == FailureKind.IncompleteCleanup)
            NotifyModObjectsChanged();
        return outcome;
    }

    IReadOnlyList<(string Key, int Generation)> DisablePadsOnTakenTrack(
        string key,
        TargetIdentity identity,
        object built,
        IReadOnlyList<int> pads
    )
    {
        if (pads.Count == 0)
            return NoParts;
        var owned = new List<(string Key, int Generation)>();
        try
        {
            var host = ModObjects.Host(scene) ?? throw new InvalidOperationException(ModObjects.Unavailable);
            var parts = host.PartMarkers(built);
            foreach (var index in pads)
            {
                var relative = host.PartPath(built, parts[index])
                    ?? throw new InvalidOperationException(ModObjects.Unavailable);
                var pad = ModObjects.PadOf(identity, relative);
                if (
                    CommitChange(
                        new Outcome(),
                        pad,
                        null,
                        existing => Edited(pad, null, false, existing),
                        null,
                        "place-",
                        null
                    ) is
                    { } committed
                )
                    owned.Add((committed.Slot, imports.KeyGeneration(committed.Slot)));
            }
            return owned;
        }
        catch (Exception failure)
        {
            foreach (var part in owned)
                Editable.Replace(part.Key, null);
            Editable.Replace(key, null);
            var cause = failure is AttemptFailure { Reason: { } reason }
                ? new InvalidOperationException(reason)
                : failure;
            throw engine.CleanupFailedModObject(scenePatchFileKey, key, built, cause)
                ?? new AttemptFailure(
                    FailureKind.Restored,
                    "The placement failed. Nothing was placed. Reason: ",
                    cause
                );
        }
    }

    object EstablishModObject(string key, TargetIdentity identity, JObject value)
    {
        var file = Editable;
        CheckMarkerIdDeclarations(file.Of(key), value);
        file.Replace(key, value);
        object? built = null;
        try
        {
            var parsed = PatchEngine.Parse(value, scenePatchFileKey, key);
            built = engine.BuildAsInPlay(parsed, scenePatchFileKey, file.Modifications);
            var resolved = engine.ResolveUnique(identity);
            if (!ReferenceEquals(resolved, built))
                throw new InvalidOperationException(ModObjects.Taken);
            scene.Preflight(resolved);
            engine.Underlying(resolved);
            engine.KeepLostCircuits(resolved, engine.CheckedState(resolved, parsed));
            var desired = engine.Desired(
                file.Modifications,
                resolved,
                scenePatchFileKey,
                scene.Read(resolved).Placement
            );
            ApplyAndVerify(engine, resolved, desired);
            Reapplied(key);
            return resolved;
        }
        catch (Exception failure)
        {
            file.Replace(key, null);
            if (
                built != null
                && engine.CleanupFailedModObject(scenePatchFileKey, key, built, failure) is AttemptFailure incomplete
            )
                throw incomplete;
            throw;
        }
    }

    Outcome RemoveModObject(TargetIdentity target, string key, InspectedTarget? inspected)
    {
        const string name = "Remove mod object";
        var outcome = new Outcome();
        try
        {
            var identity = PatchEngine.Parse(Entry(Editable, key), scenePatchFileKey, key).Identity;
            var resolved = Resolve(identity);
            if (resolved != null)
                inspected?.Validate(scene, target, resolved);
            RefuseManaged(identity, resolved);
            foreach (var variant in Editable.Of(key).Values)
                PatchEngine.Parse(variant);
            var entries = WithdrawModObject(key, identity, null);
            RecordStep(
                name,
                key,
                (g, kg) => ReplayModObject(name, key, identity, entries, NoParts, g, kg),
                (step, g, kg) => ModObjectEffect(step, key, entries, NoParts, g, kg)
            );
            outcome.Applied = true;
            NotifyModObjectsChanged();
        }
        catch (Exception e)
        {
            Fail(outcome, e);
        }
        return outcome;
    }

    static readonly IReadOnlyList<(string Key, int Generation)> NoParts = Array.Empty<(string Key, int Generation)>();

    List<string> OwnedParts(IReadOnlyList<(string Key, int Generation)> owned) =>
        owned
            .Where(part =>
                part.Generation == imports.KeyGeneration(part.Key) && scenePatchFile?.Modifications[part.Key] != null
            )
            .Select(part => part.Key)
            .ToList();

    List<ObjectVariants> WithdrawModObject(
        string key,
        TargetIdentity identity,
        IReadOnlyList<(string Key, int Generation)>? owned
    )
    {
        var file = Editable;
        var inside = ModObjectOperations.ModObjectChildKeys(file, key, identity.Path);
        if (owned != null)
            inside = inside.Intersect(OwnedParts(owned), StringComparer.Ordinal).ToList();
        var withdrawn = new HashSet<string>(inside, StringComparer.Ordinal) { key };
        if (RemovalRefusal(withdrawn) is { } refusal)
            throw new InvalidOperationException(refusal);
        StoreLastPlaces(withdrawn);
        var resolved = Resolve(identity);
        if (resolved != null)
            engine.RemoveModObject(scenePatchFileKey, key, resolved);
        var entries = new List<ObjectVariants>();
        foreach (var slot in new[] { key }.Concat(inside))
        {
            var held = file.Of(slot);
            entries.Add(held);
            file.Hold(held.None);
            RemoveRefusal(slot);
        }
        return entries;
    }

    void ReinstateModObject(string key, TargetIdentity identity, List<ObjectVariants> entries)
    {
        EstablishModObject(
            key,
            identity,
            entries[0].Shown ?? throw new InvalidOperationException(ModObjects.TargetShape)
        );
        Editable.Hold(entries[0]);
        foreach (var entry in entries.Skip(1))
        {
            try
            {
                var target = PatchEngine.ParseTarget(entry.Values.First()["target"] as JObject);
                Commit(target, engine.ResolveUnique(target), null, entry.Key, null, entry);
            }
            catch (Exception e)
            {
                Editable.Hold(entry);
                var reason = PatcherLog.Reason(e) ?? "";
                Refuse(entry.Key, entry.Shown, reason);
                NotifyHistory(
                    "Modification "
                        + entry.Key
                        + " is back in the scene patch file but is not applied: "
                        + reason
                        + ".",
                    StatusTone.Bad
                );
            }
        }
    }

    void ModObjectEffect(
        StepEffect step,
        string key,
        List<ObjectVariants>? entries,
        IReadOnlyList<(string Key, int Generation)> owned,
        int generation,
        int keyGeneration
    )
    {
        if (
            entries != null
            || !StepIsCurrent(key, generation, keyGeneration)
            || scenePatchFile?.Modifications[key] == null
        )
            return;
        step.Removed.Add(key);
        step.Removed.UnionWith(OwnedParts(owned));
    }

    void ReplayModObject(
        string name,
        string key,
        TargetIdentity identity,
        List<ObjectVariants>? entries,
        IReadOnlyList<(string Key, int Generation)> owned,
        int generation,
        int keyGeneration
    )
    {
        if (!StepIsCurrent(key, generation, keyGeneration))
        {
            RegisterPatchAction(
                () => ReplayModObject(name, key, identity, entries, owned, generation, keyGeneration),
                name,
                step => ModObjectEffect(step, key, entries, owned, generation, keyGeneration)
            );
            NotifyHistory(DiscardedStep, StatusTone.Plain);
            return;
        }
        List<ObjectVariants>? inverse;
        var inverseOwned = NoParts;
        try
        {
            if (entries == null)
                inverse = WithdrawModObject(key, identity, owned);
            else
            {
                ReinstateModObject(key, identity, entries);
                inverse = null;
                inverseOwned = entries.Skip(1).Select(entry => (entry.Key, imports.KeyGeneration(entry.Key))).ToList();
            }
            NotifyModObjectsChanged();
        }
        catch (Exception e)
        {
            inverse = entries;
            inverseOwned = owned;
            uncertain = true;
            IncompleteOperation =
                name
                + " couldn't be reversed or reapplied: "
                + PatcherLog.Reason(e)
                + ". The scene patch file keeps the state shown. "
                + WindowGuidance.SaveStillAvailable;
            if (e is AttemptFailure attempt && attempt.Kind == FailureKind.IncompleteCleanup)
            {
                IncompleteOperation += " " + WindowGuidance.ReloadMapEditor;
                NotifyModObjectsChanged();
            }
        }
        RegisterPatchAction(
            () => ReplayModObject(name, key, identity, inverse, inverseOwned, generation, keyGeneration),
            name,
            step => ModObjectEffect(step, key, inverse, inverseOwned, generation, keyGeneration)
        );
    }

    internal FileVersionSnapshot FileVersionSnapshot =>
        new FileVersionSnapshot(
            this,
            VersionState,
            VersionMessage,
            LastBackup,
            ScenePatchFileDiagnostics.Count != 0,
            DependencyRefusal
        );
    internal FilePanelSnapshot FilePanelSnapshot =>
        new FilePanelSnapshot(
            Import != null,
            VersionState,
            ObservedVersion,
            VersionFileMissing,
            BackupPreview,
            DependencyProblem
        );

    ReloadState ReloadStateFor(bool nativeDirty) =>
        new ReloadState(
            Outstanding(nativeDirty),
            CanSaveForReload,
            SaveRefusal,
            IncompleteOperation,
            VersionState,
            unrecovered != null
        );

    public bool CanSaveAndReload => CanSaveForReload && unrecovered == null;

    public string ReloadPrompt(bool nativeDirty) => ReloadAdvisor.ReloadPrompt(ReloadStateFor(nativeDirty));

    public bool ReloadDiscardsWork(bool nativeDirty) => Outstanding(nativeDirty).Count != 0;

    public ExitCheck CheckExit(bool nativeDirty) => ReloadAdvisor.CheckExit(ReloadStateFor(nativeDirty));

    public string? ReloadRequirement => unrecovered;

    ReloadStop? SaveForReload(Func<bool> nativeDirty, ITerrainEdits terrain, Action save)
    {
        var check = CheckBeforeSave();
        if (!check.Allowed)
            return new ReloadStop(check.Reason, correctable: true);
        if (!CanSaveForReload)
            return new ReloadStop(SaveRefusal, correctable: true);
        if (unrecovered != null)
            return new ReloadStop(unrecovered + " " + ReloadAdvisor.SaveThenDiscard, correctable: true);
        var completed = new List<SaveItem>();
        var outstanding = new List<SaveItem>();
        var unknown = new List<SaveItem>();
        ReloadStop Stopped(string? problem, bool correctable) =>
            new ReloadStop(
                new SaveReport(completed, outstanding.Concat(Outstanding(nativeDirty())), problem, unknown, correctable)
            );
        var edited = terrain.UnsavedTiles;
        try
        {
            if (edited != 0)
            {
                terrain.Save();
                completed.Add(SaveItem.Terrain);
            }
        }
        catch (Exception e)
        {
            int? left = null;
            try
            {
                left = terrain.UnsavedTiles;
            }
            catch { }
            if (left is { } unwritten && unwritten < edited)
            {
                completed.Add(SaveItem.TerrainTiles(edited - unwritten));
                if (unwritten > 0)
                    outstanding.Add(SaveItem.TerrainTiles(unwritten));
            }
            else
                unknown.Add(SaveItem.Terrain);
            return Stopped(PatcherLog.Reason(e, useBaseException: true), SaveFailures.Correctable(e));
        }
        var earlier = LastSave;
        string? problem = null;
        var correctable = false;
        try
        {
            save();
        }
        catch (Exception e)
        {
            problem = PatcherLog.Reason(e, useBaseException: true);
            correctable = SaveFailures.Correctable(e);
        }
        if (LastSave is { } last && !ReferenceEquals(last, earlier))
        {
            completed.AddRange(last.Completed);
            if (last.Error != null)
            {
                problem = last.Error;
                correctable = last.Correctable;
            }
        }
        if (problem == null && ExitWarning(nativeDirty()) is { } unsaved)
            return Stopped(unsaved, correctable: false);
        return problem == null ? null : Stopped(problem, correctable);
    }

    public ReloadStop? Reload(
        ReloadChoice choice,
        Func<bool> nativeDirty,
        ITerrainEdits terrain,
        Action save,
        Action reload
    )
    {
        if (choice == ReloadChoice.Cancel)
            return null;
        try
        {
            if (choice == ReloadChoice.Save)
            {
                if (SaveForReload(nativeDirty, terrain, save) is { } stop)
                    return stop;
            }
            else if (choice != ReloadChoice.Discard)
                return new ReloadStop("The decision was not recognized.", correctable: false);
            reload();
            return null;
        }
        catch (Exception e)
        {
            return new ReloadStop(PatcherLog.Cause(e), SaveFailures.Correctable(e));
        }
    }

    public static string SceneTargetMapFor(IEnumerable<string> mapIds) => SceneTargetMapCheck.BottomLayer(mapIds);

    public string? SceneTargetMap => scenePatchFile?.MapId;
    public string? CopyIdRefusal => scenePatchFile == null ? Blocked ?? "The scene patch file is unavailable" : null;

    public string CopyId(SceneObservation entry) =>
        scenePatchFile is { } file
            ? CopyId(file.MapId, entry)
            : throw new InvalidOperationException(Blocked ?? "The scene patch file is unavailable");

    public static string CopyId(IEnumerable<string> mapIds, SceneObservation entry) =>
        CopyId(SceneTargetMapFor(mapIds), entry);

    static string CopyId(string sceneTargetMap, SceneObservation entry)
    {
        if (entry == null)
            throw new ArgumentNullException(nameof(entry));
        return new JObject
        {
            ["sourceMap"] = new JObject { ["mapId"] = sceneTargetMap },
            ["target"] = entry.Identity.ToJson(),
            ["placement"] = FixedJson(entry.Position, entry.Rotation),
        }.ToString();
    }

    public PatchEditingSession(
        PatchEngine engine,
        INativeHistory history,
        IStorage storage,
        string patcherId = LoadedMod.PatcherId,
        string scenePatchFileKey = ""
    )
    {
        this.engine = engine ?? throw new ArgumentNullException(nameof(engine));
        this.history = history ?? throw new ArgumentNullException(nameof(history));
        this.storage = storage ?? throw new ArgumentNullException(nameof(storage));
        this.scenePatchFileKey = scenePatchFileKey ?? "";
        scene = engine.Scene;
        otherPlaces = new OtherPlacesReader(engine, this.scenePatchFileKey);
        engine.UseEdited(
            new EditedModifications(this.scenePatchFileKey, () => scenePatchFile, id => NotAppliedOf(id) == null)
        );
        Milestones = new MilestoneEditing(engine, this);
        versionRecovery = new PatchFileVersionAndRecovery(engine, storage, this.scenePatchFileKey);
        imports = new PatchImportCoordinator(engine, this.scenePatchFileKey, versionRecovery);
        dependency = new InfoDependencies(storage, patcherId);
        cleanup = new EmptyFileCleanupCoordinator(storage, dependency, batch);
        identity = new HistoryIdentity(history);
        savedIdentity = identity.Current;
        if (history is INativeHistoryActions)
        {
            nativeIdentity = new HistoryIdentity(
                new NativeOnlyHistory(history, action => patchActions.TryGetValue(action, out _))
            );
            savedNativeIdentity = nativeIdentity.Current;
        }
        string? scenePatchFileError = null;
        try
        {
            diskText = storage.ReadScenePatchFile();
        }
        catch (System.Text.DecoderFallbackException e)
        {
            scenePatchFileError = PatchFileVersionAndRecovery.InvalidUtf8Message;
            versionRecovery.SetInvalidUtf8(e);
        }
        catch (Exception e)
        {
            PatcherLog.Debug(() => "Reading the scene patch file: " + PatcherLog.Reason(e));
            scenePatchFileError = "Check that the edited mod's scene patch file is readable.";
        }
        dependency.Check(false);
        var refused = scenePatchFileError;
        if (refused == null)
            try
            {
                if (diskText == null)
                {
                    scenePatchFile = ScenePatchFile.Create(SceneTargetMapFor(scene.MapIds));
                    imports.ResetStartState(scenePatchFile);
                    return;
                }
                if (versionRecovery.Accepts(ScenePatchFile.Load(diskText), diskText, out var loaded, out var refusal))
                {
                    scenePatchFile = loaded;
                    AdoptSavedText(diskText);
                    dependency.Check(HasContent(saved));
                    imports.ResetStartState(loaded);
                    ResetApplied(loaded.Modifications);
                }
                else
                    refused = refusal;
            }
            catch (Exception e)
            {
                PatcherLog.Debug(() => "Loading the scene patch file: " + PatcherLog.Reason(e));
                refused = "Check that the edited mod's scene patch file is readable.";
            }
        if (refused != null)
        {
            scenePatchFile = null;
            blockedState = ScenePatchFile.WithoutFinalPeriod(refused) + PatchFileVersionAndRecovery.ProtectedState;
        }
    }

    string? blockedState;
    public string? Blocked =>
        blockedState == null ? null : blockedState + PatchFileVersionAndRecovery.ProtectedGuidance;
    public string? BlockedState => blockedState;

    RefusalKindException BlockedRefusal() =>
        new RefusalKindException(RefusalKind.ProtectedFile, Blocked ?? "Editing is unavailable");

    ScenePatchFile Editable => scenePatchFile ?? throw BlockedRefusal();

    static JObject Entry(ScenePatchFile file, string key) =>
        file.Modifications[key] as JObject
        ?? throw new InvalidOperationException("The scene patch file has no modification " + key + ".");

    public string? IncompleteOperation { get; private set; }
    public SaveReport? LastSave { get; private set; }
    public string? ScenePatchFileText => scenePatchFile == null ? diskText : scenePatchFile.Serialize();

    public string MinimumPatcherVersion
    {
        get
        {
            var minimum = "0.1.0";
            if (scenePatchFile == null)
                return minimum;
            if (ScenePatchFile.EntryCount(scenePatchFile.Root) != 0)
                minimum = MilestoneLink.RequiredVersion;
            if (scenePatchFile.Entries.Any(entry => entry.NamesModFeatures))
                minimum = Max(minimum, ModFeature.RequiredVersion);
            foreach (var (_, item) in scenePatchFile.Variants)
            {
                var targetObj = item["target"] as JObject;
                var structure =
                    targetObj?["structure"]?.Type == JTokenType.String ? (string?)targetObj["structure"] : null;
                var component =
                    targetObj?["component"]?.Type == JTokenType.String ? (string?)targetObj["component"] : null;
                var rels = item["relationships"] as JObject;
                if (item["active"] != null)
                    minimum = Max(minimum, "0.2.0");
                if (item[ModObjects.SourceMember] != null)
                    minimum = Max(minimum, ModObjects.RequiredVersion);
                if (targetObj?[TargetIdentity.PadMarkerMember] != null)
                    minimum = Max(minimum, SceneObjects.RequiredVersion);
                if (
                    targetObj?[TargetIdentity.MarkerIdMember] != null
                    || targetObj?[TargetIdentity.MapPositionMember] != null
                )
                    minimum = Max(minimum, TargetKeys.RequiredVersion);
                if ((item["placement"] as JObject)?[OverriddenEdit.Member] != null)
                    minimum = Max(minimum, OverriddenEdit.RequiredVersion);
                if (RecordsFollowingPlacement(item))
                    minimum = Max(minimum, FollowingPlacementVersion);
                if (rels != null)
                    minimum = Max(minimum, TrackMarkerScene.RequiredVersion);
                if (rels?["crossingCoverage"] != null)
                    minimum = Max(minimum, CrossingCoverageScene.RequiredVersion);
                if (rels?["constructionSegments"] != null)
                    minimum = Max(minimum, ConstructionSegmentRule.RequiredVersion);
                if (rels?[MilestoneLink.Member] != null)
                    minimum = Max(minimum, MilestoneLink.RequiredVersion);
                if (item[ReplacementMarkerIds.Member] != null)
                    minimum = Max(minimum, ReplacementMarkerIds.RequiredVersion);
                if (item["starterPlacement"] != null)
                    minimum = Max(minimum, StarterPlacementScene.RequiredVersion);
                if (item[ModFeature.Member] != null)
                    minimum = Max(minimum, ModFeature.RequiredVersion);
                if (item[CrossingPadScene.LengthMember] != null)
                    minimum = Max(minimum, CrossingPadScene.RequiredVersion);
                var familyVersion = FamilyDescriptors.MinimumVersionFor(structure, component);
                if (familyVersion != null)
                    minimum = Max(minimum, familyVersion);
                TargetIdentity target;
                try
                {
                    target = PatchEngine.ParseTarget(targetObj);
                }
                catch (InvalidOperationException)
                {
                    continue;
                }
                var board = LocationSigns.RequiredVersion(target);
                if (board != null)
                    minimum = Max(minimum, board);
                var required = scene.MinimumPatcherVersion(target);
                if (required != null)
                    minimum = Max(minimum, required);
                if (
                    item["active"] is { Type: JTokenType.Boolean } active
                    && (bool)active
                    && engine.ResolveOrNull(target) is { } resolved
                    && scene.FollowsTrackGroup(resolved)
                )
                    minimum = Max(minimum, TrackMarkerScene.EnabledFollowerVersion);
            }
            return minimum;
        }
    }

    static string Max(string a, string b) => DependencyMetadata.Number(b) > DependencyMetadata.Number(a) ? b : a;

    public DependentOutput Output(TargetIdentity target) => OutputOf(Resolve(target));

    ScenePatchFile? indexedFile;
    int indexedVersion = -1;
    Dictionary<(string Scene, string CanonicalPath), List<JObject>>? targetIndex;

    Dictionary<(string Scene, string CanonicalPath), List<JObject>> TargetIndex(ScenePatchFile file)
    {
        if (ReferenceEquals(indexedFile, file) && indexedVersion == file.Version && targetIndex != null)
            return targetIndex;
        var index = new Dictionary<(string, string), List<JObject>>();
        foreach (var item in file.Items)
        {
            if (!(item["target"] is JObject obj))
                continue;
            TargetIdentity parsed;
            try
            {
                parsed = PatchEngine.ParseTarget(obj);
            }
            catch (InvalidOperationException)
            {
                continue;
            }
            var key = (parsed.Scene ?? "", ModObjects.Canonical(parsed.Path) ?? "");
            if (!index.TryGetValue(key, out var list))
                index[key] = list = new List<JObject>(1);
            list.Add(item);
        }
        indexedFile = file;
        indexedVersion = file.Version;
        return targetIndex = index;
    }

    IReadOnlyList<JObject> EntriesAt(TargetIdentity target) =>
        scenePatchFile != null
        && TargetIndex(scenePatchFile)
            .TryGetValue((target.Scene ?? "", ModObjects.Canonical(target.Path) ?? ""), out var items)
            ? items
            : Array.Empty<JObject>();

    bool AnyEntryFor(TargetIdentity? target, Func<JObject, bool> predicate, bool matchStructure = false)
    {
        if (target == null)
            return false;
        var items = EntriesAt(target);
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var matched = matchStructure
                ? Targets(item, target)
                : item["target"] is JObject other && TargetIdentity.SameObject(other, target);
            if (matched && predicate(item))
                return true;
        }
        return false;
    }

    bool HasActivityValue(TargetIdentity target) =>
        AnyEntryFor(target, item => item["active"] is { Type: not JTokenType.Null }, matchStructure: true);

    public bool HoldsInactive(TargetIdentity target) =>
        AnyEntryFor(
            target,
            item =>
                item["active"] is { Type: JTokenType.Boolean } active
                && !(bool)active
                && NotAppliedOf(ScenePatchFile.Key(item)) == null,
            matchStructure: true
        );

    public bool IsChanged(TargetIdentity target) =>
        AnyEntryFor(target, _ => true, matchStructure: true)
        || scenePatchFile?.Hidden.Any(held => Targets(held.Values.First(), target)) == true;

    internal Refusal? ActivityRefusal(TargetIdentity target) =>
        Resolve(target) is { } resolved ? scene.ActivityRefusal(resolved) : null;

    public object? Resolve(TargetIdentity target) => engine.ResolveOrNull(target);

    internal PatchEngine Engine => engine;

    public DependentOutput OutputOf(object? resolved) => engine.Output(resolved);

    (SceneObservation? Observation, object? Target) inspectedOutput,
        inspectedGroupOutput;

    internal DependentOutput InspectedOutput(SceneObservation inspected, out string? problem, bool group = false)
    {
        problem = null;
        try
        {
            ref var slot = ref (group ? ref inspectedGroupOutput : ref inspectedOutput);
            if (!ReferenceEquals(slot.Observation, inspected))
            {
                slot = (null, null);
                var target = Resolve(inspected.Identity);
                slot = (inspected, target);
            }
            return OutputOf(slot.Target);
        }
        catch (Exception e)
        {
            problem = PatcherLog.Reason(e, useBaseException: true);
            return DependentOutput.None;
        }
    }

    public Outcome RetryOutput(TargetIdentity target, InspectedTarget? inspected = null)
    {
        var outcome = new Outcome();
        try
        {
            var resolved = engine.ResolveUnique(target);
            inspected?.Validate(scene, target, resolved);
            outcome.ResolvedTarget = resolved;
            if (engine.Output(resolved).Outstanding.Count == 0)
                throw new InvalidOperationException("There is no pending output to retry");
            scene.RetryOutput(resolved);
            var output = engine.Output(resolved);
            if (output.Error != null)
                throw new InvalidOperationException(output.Error);
            outcome.Applied = true;
        }
        catch (Exception e)
        {
            Fail(outcome, e);
        }
        return outcome;
    }

    void IPlacementEditor.PreflightPlacement(object target)
    {
        var own = Own(target);
        if (own.Count > 1)
            throw new InvalidOperationException(SeveralModifications);
        foreach (var item in own)
            PatchEngine.Parse(item);
    }

    Outcome IPlacementEditor.EditPlacement(
        TargetIdentity target,
        Placement placement,
        InspectedTarget inspected,
        Action? validateBeforeMutation
    ) => Edit(target, placement, null, inspected, validateBeforeMutation);

    public Outcome Edit(
        TargetIdentity target,
        Placement? placement,
        bool? active,
        InspectedTarget? inspected = null,
        Action? validateBeforeMutation = null
    ) =>
        Change(
            EditName,
            target,
            inspected,
            existing => Edited(target, placement, active, existing),
            validateBeforeMutation
        );

    public Outcome SetActivity(IReadOnlyList<(TargetIdentity Target, InspectedTarget? Inspected)> objects, bool active)
    {
        var ordered = active
            ? objects.OrderBy(entry => entry.Target.Depth)
            : objects.OrderByDescending(entry => entry.Target.Depth);
        return EditTogether(objects.Count == 1 ? EditName : EditSeveralName, ordered.ToArray(), target =>
            Edit(target, null, active)
        );
    }

    public Outcome EditPlacements(
        IReadOnlyList<(TargetIdentity Target, Placement Placement, InspectedTarget Inspected)> objects
    )
    {
        if (objects.Count == 1)
            return Edit(objects[0].Target, objects[0].Placement, null, objects[0].Inspected);
        var placements = objects.ToDictionary(entry => entry.Target, entry => entry.Placement);
        bool MovedAlong(TargetIdentity target) =>
            objects.Any(other => target.IsBelow(other.Target))
            && PlacementMath.SamePlacement(CurrentInMap(target), placements[target]);
        return EditTogether(
            EditSeveralName,
            objects
                .OrderBy(entry => entry.Target.Depth)
                .Select(entry => (entry.Target, (InspectedTarget?)entry.Inspected))
                .ToArray(),
            target =>
                Change(EditName, target, null, existing =>
                    MovedAlong(target) ? existing : Edited(target, placements[target], null, existing)
                )
        );
    }

    public Outcome EditTogether(
        string name,
        IReadOnlyList<(TargetIdentity Target, InspectedTarget? Inspected)> objects,
        Func<TargetIdentity, Outcome> edit
    )
    {
        var incomplete = IncompleteOperation;
        var outcome = RunTogether(name, () =>
        {
            foreach (var (target, inspected) in objects)
                if (CheckInspected(target, inspected) is { } changed)
                    return changed;
            return EditEach(objects, entry =>
            {
                var edited = edit(entry.Target);
                if (!edited.Applied)
                    edited.Target = entry.Target;
                return edited;
            });
        });
        if (!outcome.Applied && !ReferenceEquals(incomplete, IncompleteOperation))
            outcome.Incomplete = IncompleteOperation;
        return outcome;
    }

    static Outcome EditEach<T>(IReadOnlyList<T> objects, Func<T, Outcome> edit)
    {
        var together = new Outcome
        {
            Applied = true,
            Unchanged = true,
            Reverted = objects.Count == 1,
        };
        foreach (var item in objects)
        {
            var edited = edit(item);
            if (!edited.Applied)
                return edited;
            together.Unchanged &= edited.Unchanged;
            together.Reverted &= edited.Reverted;
            together.Notice ??= edited.Notice;
        }
        return together;
    }

    Outcome? CheckInspected(TargetIdentity target, InspectedTarget? inspected)
    {
        if (inspected == null)
            return null;
        try
        {
            inspected.Validate(scene, target, engine.ResolveUnique(target));
            return null;
        }
        catch (Exception e)
        {
            var refused = new Outcome { Target = target };
            Fail(refused, e);
            return refused;
        }
    }

    JObject Edited(TargetIdentity target, Placement? placement, bool? active, JObject? existing)
    {
        if (placement == null && active == null)
            throw new InvalidOperationException("Nothing to change");
        if (placement != null)
            PatchEngine.CheckPlacement(placement.Position, placement.Rotation);
        if (existing != null)
            PatchEngine.Parse(existing);
        var following = existing == null ? null : PatchEngine.Parse(existing).State.Following;
        if (placement != null && FollowingUnder(target, existing) is { } under && engine.FollowProblem(under) == null)
            following = under;
        var nextPlacement =
            placement != null
                ? (
                    following != null
                        ? PlacementJson(
                            FollowingPlacement.Relative(
                                following.Anchor,
                                engine.TrackPose(following.Anchor),
                                placement.Position,
                                placement.Rotation
                            )
                        )
                        : FixedJson(Recorded(target, placement))
                )
                : (JObject?)existing?["placement"]?.DeepClone();
        return WithPlacement(target, existing, nextPlacement, active);
    }

    Placement Recorded(TargetIdentity target, Placement inMap) => scene.Recorded(engine.ResolveUnique(target), inMap);

    Placement CurrentInMap(TargetIdentity target)
    {
        var resolved = engine.ResolveUnique(target);
        return scene.InMap(
            resolved,
            scene.Read(resolved).Placement
                ?? throw new InvalidOperationException("The object's map coordinates are unavailable")
        );
    }

    public Outcome Follow(
        TargetIdentity target,
        FollowAnchor? anchor,
        InspectedTarget? inspected = null,
        Action? validateBeforeMutation = null
    ) =>
        Change(
            anchor?.Node != null ? "Follow track node" : "Follow track",
            target,
            inspected,
            existing =>
            {
                if (anchor == null)
                    throw new InvalidOperationException("Select a track or endpoint to follow.");
                if (existing != null)
                    PatchEngine.Parse(existing);
                var current = CurrentInMap(target);
                PatchEngine.CheckPlacement(current.Position, current.Rotation);
                var following = FollowingPlacement.Relative(
                    anchor,
                    engine.TrackPose(anchor),
                    current.Position,
                    current.Rotation
                );
                return WithPlacement(target, existing, PlacementJson(following));
            },
            validateBeforeMutation
        );

    public IReadOnlyList<string> Changes(TargetIdentity target, PositionName position = PositionName.Position)
    {
        if (scenePatchFile == null || target == null)
            return Array.Empty<string>();
        try
        {
            var resolved = engine.ResolveUnique(target);
            var own = Own(resolved);
            if (own.Count != 1)
                return Array.Empty<string>();
            var failure = NotAppliedOf(ScenePatchFile.Key(own[0]));
            if (failure != null)
                return new[]
                {
                    FailureLabels.Of(failure.Kind) + ". " + ScenePatchFile.WithoutFinalPeriod(failure.Reason) + ".",
                };
            var state = engine.RecordedState(resolved, PatchEngine.Parse(own[0]).State);
            var createsObject = own[0][ModObjects.SourceMember] != null;
            var added = createsObject || ModObjects.MadeBy(target.Path, ModId);
            var placement = createsObject || state.Placement == null ? null : scene.InMap(resolved, state.Placement);
            var before = engine.Underlying(resolved);
            if (engine.HasUnderlying(resolved) && before.Placement is { Following: null, Frame: null } under)
                before = before.At(scene.InMap(resolved, under));
            var lines = ObjectStateFormatter.ChangeLines(
                state,
                before,
                placement,
                createsObject ? null : state.Following,
                added,
                position,
                Milestones.NameOf
            );
            if (state.CrossingBell != null)
            {
                var choice = scene
                    .BellOptions(resolved)
                    .FirstOrDefault(option => option.Identifier == state.CrossingBell);
                lines.Add("Bell sound: " + (choice?.Name ?? CrossingBellChoice.Label(state.CrossingBell)));
            }
            return lines;
        }
        catch (InvalidOperationException)
        {
            return Array.Empty<string>();
        }
    }

    public FollowingPlacement? FollowingOf(TargetIdentity target)
    {
        try
        {
            var resolved = engine.ResolveUnique(target);
            var own = scenePatchFile == null ? new List<JObject>() : Own(resolved);
            if (own.Count > 1)
                return null;
            var state =
                own.Count == 0 || engine.UnderlyingMarkerIdRefusal(own[0], scenePatchFileKey) != null
                    ? null
                    : PatchEngine.Parse(own[0]).State;
            var underlying = engine.UnderlyingFollowing(resolved);
            return
                state?.HasPlacement == true && (underlying == null || NotAppliedOf(ScenePatchFile.Key(own[0])) == null)
                ? state.Following
                : underlying;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    FollowingPlacement? FollowingUnder(TargetIdentity target, JObject? existing) =>
        existing?["placement"] == null ? engine.UnderlyingFollowing(engine.ResolveUnique(target)) : null;

    public bool HasTrackUpdates =>
        engine.UnderlyingTrackUsers.Count != 0
        || engine.UnderlyingFollowers.Any()
        || engine.UnderlyingLinks.Count != 0
        || padFaults.Length != 0
        || scene.WaitingForTrack.Count != 0
        || scenePatchFile != null
            && Blocked == null
            && scenePatchFile.Items.Any(m =>
                RecordsFollowingPlacement(m)
                || MilestoneLink.IsIn(m)
                || MayTargetPad(m["target"] as JObject)
                || BindsPads(m)
            )
        || engine.UnderlyingNativeLinks.Count != 0
        || Blocked == null && ScenePatchFile.EntriesIn(scenePatchFile?.Root, EntrySection.NativeObjects).Count != 0;

    static bool BindsPads(JObject item) => item[ModObjects.PartTrackLocationsMember] != null;

    static bool RecordsFollowingPlacement(JObject item) =>
        (item["placement"] as JObject)?["mode"] is { Type: JTokenType.String } mode
        && (string?)mode == PatchEngine.FollowingPlacementMode;

    static bool MayTargetPad(JObject? target) =>
        target != null
        && (
            target["structure"]?.Type == JTokenType.String
                ? (string?)target["structure"] == CrossingPadScene.Structure
                : target["structure"] == null
                    && target["component"]?.Type == JTokenType.String
                    && (string?)target["component"] == SceneObjectRules.Marker
        );

    public Outcome StopFollowing(TargetIdentity target, InspectedTarget? inspected = null) =>
        Change("Stop following track", target, inspected, existing =>
        {
            if (
                (existing == null || PatchEngine.Parse(existing).State.Following == null)
                && FollowingUnder(target, existing) == null
            )
                throw new InvalidOperationException("The edited mod doesn't set a following placement for this object");
            var current = CurrentInMap(target);
            return WithPlacement(
                target,
                existing,
                FixedJson(Recorded(target, PatchEngine.CheckPlacement(current.Position, current.Rotation)))
            );
        });

    static JObject WithPlacement(TargetIdentity target, JObject? existing, JObject? placement, bool? active = null)
    {
        var value = new JObject { ["target"] = existing?["target"] ?? TargetJson(target) };
        if (existing?[ModFeature.Member] is { } features)
            value[ModFeature.Member] = features.DeepClone();
        if (existing?[ReplacementMarkerIds.Member] is { } markerId)
            value[ReplacementMarkerIds.Member] = markerId.DeepClone();
        if (placement != null)
            value["placement"] = placement;
        if (active != null)
            value["active"] = active.Value;
        else if (existing?["active"] is { } activity)
            value["active"] = activity.DeepClone();
        if (existing?["relationships"] is { } relationships)
            value["relationships"] = relationships.DeepClone();
        if (existing?[CrossingPadScene.LengthMember] is { } length)
            value[CrossingPadScene.LengthMember] = length.DeepClone();
        if (existing?["starterPlacement"] is { } starter)
            value["starterPlacement"] = starter.DeepClone();
        value["dependsOn"] = existing?["dependsOn"]?.DeepClone() ?? new JArray();
        return value;
    }

    static JObject PlacementJson(FollowingPlacement following)
    {
        PatchEngine.CheckPlacement(following.Offset, following.Rotation);
        var anchor = following.Anchor;
        var json = new JObject { ["type"] = PatchEngine.TrackAnchorType };
        if (anchor.Location is { } location)
        {
            json["segment"] = location.Segment;
            json["end"] = location.End;
            json["distance"] = location.Distance;
        }
        else
            json["node"] = anchor.Node;
        var value = new JObject
        {
            ["mode"] = PatchEngine.FollowingPlacementMode,
            ["anchor"] = json,
            ["offset"] = new JArray(following.Offset.Cast<object>().ToArray()),
            ["rotation"] = new JArray(following.Rotation.Cast<object>().ToArray()),
        };
        if (following.LastPlace is { } place)
            value[FollowingPlacement.LastPlaceMember] = LastPlaceJson(place);
        return value;
    }

    static JObject LastPlaceJson(Placement place) =>
        new JObject
        {
            ["position"] = new JArray(place.Position.Cast<object>().ToArray()),
            ["rotation"] = new JArray(place.Rotation.Cast<object>().ToArray()),
        };

    readonly Dictionary<string, KeyValuePair<object, int>> reconciled = new Dictionary<
        string,
        KeyValuePair<object, int>
    >(StringComparer.Ordinal);
    const int ReconcileResolveInterval = 40;
    int reconciliations;

    object ReconcileTarget(TargetIdentity identity)
    {
        var key = identity.Text;
        if (
            scene.HasLiveness
            && reconciled.TryGetValue(key, out var known)
            && reconciliations - known.Value < ReconcileResolveInterval
            && scene.IsLive(known.Key, identity)
        )
            return known.Key;
        reconciled.Remove(key);
        var resolved = engine.ResolveFresh(identity);
        reconciled[key] = new KeyValuePair<object, int>(resolved, reconciliations);
        return resolved;
    }

    public static string FollowLogLine(string key, Outcome outcome) =>
        "Modification "
        + key
        + (outcome.Supplier == null ? "" : " of " + outcome.Supplier.DisplayName)
        + " at "
        + (outcome.Target?.Path ?? "an unresolved target")
        + (
            outcome.UpdatesPadGeometry
                ? (
                    outcome.Applied
                        ? " updated its crossing pad geometry"
                        : " could not update its crossing pad geometry: " + outcome.Error
                )
            : outcome.RegistersMarker ? " registered its marker on its track again"
            : outcome.Applied ? " followed its track"
            : (
                outcome.PreventsFollowing
                    ? " prevents the object from following its track: "
                    : " could not follow its track: "
            ) + outcome.Error
        );

    public IReadOnlyList<KeyValuePair<string, Outcome>> ReconcileFollowingAndPads()
    {
        reconciliations++;
        engine.ResolveOverride = ReconcileTarget;
        try
        {
            var results = ReconcileFollowing();
            AddPadsOffTrack(results);
            ReconcileCopiedPads(results);
            ReconcileUnderlying(results);
            RegisterReturnedMarkers(results);
            if (results.Any(result => result.Value.Applied))
                KeepEditorToolsParts();
            padFaults = results
                .Select(result => result.Value)
                .Where(outcome => outcome is { UpdatesPadGeometry: true, Applied: false })
                .GroupBy(outcome => outcome.ResolvedTarget)
                .Select(ofPad => ofPad.First())
                .ToArray();
            return results;
        }
        finally
        {
            engine.ResolveOverride = null;
        }
    }

    List<KeyValuePair<string, Outcome>> ReconcileFollowing()
    {
        var results = new List<KeyValuePair<string, Outcome>>();
        if (scenePatchFile == null || Blocked != null)
            return results;
        var items = scenePatchFile.Items.ToList();
        foreach (
            var stale in heldTargets.Keys.Where(k => !items.Any(i => ReferenceEquals(i, heldTargets[k].Item))).ToList()
        )
            heldTargets.Remove(stale);
        foreach (var item in items)
        {
            if (!RecordsFollowingPlacement(item) && !MayTargetPad(item["target"] as JObject))
                continue;
            PatchEngine.Modification parsed;
            try
            {
                parsed = PatchEngine.Parse(item);
            }
            catch (InvalidOperationException)
            {
                continue;
            }
            var following = parsed.State.Following != null;
            if (
                following
                && (
                    !PrerequisitesInEffect(scenePatchFile, parsed)
                    || engine.UnderlyingMarkerIdRefusal(item, scenePatchFileKey) != null
                )
            )
            {
                heldTargets.Remove(parsed.Id);
                continue;
            }
            var recovering = following && NotAppliedOf(parsed.Id) != null;
            if (PreviewedByEditorTools(parsed.Identity) || !recovering && Current(item, parsed, items))
                continue;
            var held = recovering ? null : HeldUpdate(item, parsed, items);
            if (held != null)
            {
                results.Add(new KeyValuePair<string, Outcome>(parsed.Id, held));
                continue;
            }
            object resolved;
            try
            {
                resolved = engine.ResolveUnique(parsed.Identity);
            }
            catch (InvalidOperationException)
            {
                heldTargets.Remove(parsed.Id);
                continue;
            }
            try
            {
                engine.CheckModificationPlacement(resolved, parsed);
            }
            catch (InvalidPatchDefinitionException)
            {
                continue;
            }
            if (!following && !scene.IsCrossingPad(resolved))
            {
                heldTargets.Remove(parsed.Id);
                continue;
            }
            heldTargets[parsed.Id] = (item, resolved);
            var outcome = new Outcome
            {
                ResolvedTarget = resolved,
                Target = parsed.Identity,
                UpdatesPadGeometry = !following,
            };
            var report = true;
            try
            {
                if (engine.IsUnsafe(resolved))
                    throw engine.Guarded(
                        resolved,
                        "Cleanup for this object couldn't be verified. "
                            + (
                                following
                                    ? "Click Recheck or reload the Map Editor before following the track again."
                                    : WindowGuidance.RecheckBeforeEditing
                            )
                    );
                var mapContext = scene.MapIds.ToArray();
                scene.Preflight(resolved);
                var prior = scene.Read(resolved);
                var desired = prior;
                if (following)
                {
                    var own = InEffect(
                        engine.EffectiveFor(scenePatchFile.Modifications, resolved, scenePatchFileKey),
                        parsed.Id
                    );
                    if (recovering && TrackIsBack(parsed) && !AppliesAsAWhole(resolved, parsed, own))
                    {
                        report = false;
                        continue;
                    }
                    desired = engine.Desired(own, resolved);
                }
                if (ObjectState.Same(prior, desired) && scene.DerivedProblem(resolved, desired) == null)
                    report = false;
                else
                {
                    engine.GuardMutation(parsed.Identity, resolved, mapContext, null);
                    ApplyTrackUpdate(resolved, prior, desired, following);
                    outcome.Applied = true;
                }
                if (recovering)
                    Reapplied(parsed.Id);
            }
            catch (Exception e)
            {
                Fail(outcome, e);
                if (recovering && outcome.Failure == FailureKind.Restored)
                    Refuse(parsed.Id, item, new NotAppliedModification(outcome.Failure, outcome.Error ?? ""));
            }
            finally
            {
                if (report)
                    results.Add(new KeyValuePair<string, Outcome>(parsed.Id, outcome));
            }
        }
        return results;
    }

    void AddPadsOffTrack(List<KeyValuePair<string, Outcome>> results)
    {
        foreach (var held in heldTargets)
        {
            var target = held.Value.Target;
            if (
                !scene.IsCrossingPad(target)
                || results.Any(result => !result.Value.Applied && ReferenceEquals(result.Value.ResolvedTarget, target))
                || scene.Read(target).Marker is not { Location: { } location } binding
                || scene.Reading(target, location).Problem is not { } gone
                || engine.MissingUnderlyingTrack(target, binding) != null
            )
                continue;
            var outcome = new Outcome
            {
                ResolvedTarget = target,
                Target = PatchEngine.TryParseTarget(held.Value.Item["target"] as JObject),
                UpdatesPadGeometry = true,
            };
            Fail(outcome, new InvalidOperationException(gone));
            results.Add(new KeyValuePair<string, Outcome>(held.Key, outcome));
        }
    }

    void ReconcileCopiedPads(List<KeyValuePair<string, Outcome>> results)
    {
        if (scenePatchFile == null || Blocked != null)
            return;
        foreach (var key in scenePatchFile.Items.Where(BindsPads).Select(ScenePatchFile.Key).ToList())
        {
            if (engine.StandingModObject(scenePatchFileKey, key) is not { } crossing)
                continue;
            foreach (var (pad, identity, _) in engine.PadsOf(crossing))
                if (!UpdatesOwnPad(pad) && Identifies(pad, identity) && UpdateCopiedPad(pad, identity) is { } outcome)
                    results.Add(new KeyValuePair<string, Outcome>(key, outcome));
        }
    }

    Outcome? UpdateCopiedPad(object pad, TargetIdentity identity)
    {
        var outcome = new Outcome
        {
            ResolvedTarget = pad,
            Target = identity,
            UpdatesPadGeometry = true,
        };
        try
        {
            var state = scene.Read(pad);
            if (scene.DerivedProblem(pad, state) == null)
            {
                if (state.Marker?.Location is not { } location || scene.Reading(pad, location).Problem is not { } gone)
                    return null;
                Fail(outcome, new InvalidOperationException(gone));
                return outcome;
            }
            if (engine.IsUnsafe(pad))
                throw engine.Guarded(
                    pad,
                    "Cleanup for this object couldn't be verified. " + WindowGuidance.RecheckBeforeEditing
                );
            engine.GuardMutation(identity, pad, scene.MapIds.ToArray(), null);
            ApplyTrackUpdate(pad, state, state, false);
            outcome.Applied = true;
        }
        catch (Exception e)
        {
            Fail(outcome, e);
        }
        return outcome;
    }

    void ReconcileUnderlying(List<KeyValuePair<string, Outcome>> results)
    {
        PatchEngine.EffectiveModifications? edited = null;
        foreach (var (target, modification) in engine.UnderlyingTrackUsers)
        {
            var parsed = modification.Modification;
            var following = parsed.State.Following;
            if (!Identifies(target, parsed.Identity) || engine.EditorTools?.Previews(target) == true)
                continue;
            var id = parsed.Id;
            var outcome = new Outcome
            {
                ResolvedTarget = target,
                Target = parsed.Identity,
                UpdatesPadGeometry = following == null,
                Supplier = modification.Supplier,
            };
            ObjectState? prior = null,
                desired = null;
            IReadOnlyList<PatchEngine.Modification> own = Array.Empty<PatchEngine.Modification>();
            try
            {
                prior = scene.Read(target);
                if (following == null)
                    desired = prior;
                else
                {
                    own = AppliedAt(parsed.Identity, target, ref edited);
                    if (own.Any(modification => modification.State.HasPlacement))
                        continue;
                    if (engine.FollowProblem(following) is { } lost)
                    {
                        Fail(outcome, new InvalidPatchDefinitionException(lost, RefusalCode.FollowAnchor));
                        results.Add(new KeyValuePair<string, Outcome>(id, outcome));
                        continue;
                    }
                    desired = engine.Desired(own, target);
                }
                if (
                    following == null && UpdatesOwnPad(target)
                    || ObjectState.Same(prior, desired) && scene.DerivedProblem(target, desired) == null
                )
                {
                    if (following != null || engine.MissingUnderlyingTrack(target, prior.Marker) is not { } gone)
                        continue;
                    Fail(outcome, new InvalidOperationException(gone));
                }
                else
                {
                    if (engine.IsUnsafe(target))
                        throw engine.Guarded(
                            target,
                            "Cleanup for this object couldn't be verified. " + WindowGuidance.RecheckBeforeEditing
                        );
                    engine.GuardMutation(parsed.Identity, target, scene.MapIds.ToArray(), null);
                    ApplyTrackUpdate(target, prior, desired, following != null);
                    outcome.Applied = true;
                }
            }
            catch (Exception e)
            {
                Fail(outcome, e);
                if (
                    following != null
                    && prior != null
                    && desired != null
                    && engine.Lacking(target, prior, desired, own) is { } lacking
                )
                {
                    outcome.PreventsFollowing = lacking.Modification != parsed;
                    outcome.Supplier = lacking.Supplier;
                    id = lacking.Modification.Id;
                }
            }
            results.Add(new KeyValuePair<string, Outcome>(id, outcome));
        }
    }

    void RegisterReturnedMarkers(List<KeyValuePair<string, Outcome>> results)
    {
        foreach (var target in scene.WaitingForTrack.ToList())
            try
            {
                if (scene.AwaitedTrack(target) is not { } bound)
                {
                    scene.StopWaiting(target);
                    continue;
                }
                if (
                    engine.IsUnsafe(target)
                    || scene.Reading(target, bound, TrackMargin.Game).OffTrack
                    || scene.WaitsForOtherHolder(target)
                )
                    continue;
                scene.Preflight(target);
                var state = scene.Read(target);
                ApplyTrackUpdate(target, state, state, false);
                if (scene.AwaitedTrack(target) != null)
                    continue;
                var identity = engine.BuiltAs(target);
                results.Add(
                    new KeyValuePair<string, Outcome>(
                        Own(target).Select(ScenePatchFile.Key).FirstOrDefault() ?? identity?.Path ?? bound.Display,
                        new Outcome
                        {
                            Applied = true,
                            ResolvedTarget = target,
                            Target = identity,
                            RegistersMarker = true,
                        }
                    )
                );
            }
            catch (Exception e)
            {
                scene.StopWaiting(target);
                PatcherLog.Debug(
                    "Registering a marker whose track is back failed: "
                        + (engine.BuiltAs(target) is { } identity ? identity.Path + ": " : "")
                        + PatcherLog.Reason(e)
                );
            }
    }

    bool Identifies(object target, TargetIdentity identity)
    {
        try
        {
            return scene.StillIdentifies(target, identity) || ReferenceEquals(engine.ResolveUnique(identity), target);
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    bool UpdatesOwnPad(object target) =>
        scenePatchFile != null
        && Blocked == null
        && heldTargets.Values.Any(held => ReferenceEquals(held.Target, target));

    IReadOnlyList<PatchEngine.Modification> AppliedAt(
        TargetIdentity identity,
        object target,
        ref PatchEngine.EffectiveModifications? edited
    )
    {
        var keys = EntriesAt(identity).Select(ScenePatchFile.Key).OrderBy(key => key, StringComparer.Ordinal).ToList();
        if (scenePatchFile == null || keys.Count == 0)
            return Array.Empty<PatchEngine.Modification>();
        if (keys.Count > 1)
            return InEffect(engine.EffectiveFor(scenePatchFile.Modifications, target, scenePatchFileKey));
        edited ??= new PatchEngine.EffectiveModifications(engine, scenePatchFile.Modifications, scenePatchFileKey);
        return InEffect(edited.On(target, keys));
    }

    IReadOnlyList<PatchEngine.Modification> EffectiveAt(TargetIdentity identity, object target) =>
        new PatchEngine.EffectiveModifications(engine, Editable.Modifications, scenePatchFileKey).On(
            target,
            EntriesAt(identity).Select(ScenePatchFile.Key).OrderBy(key => key, StringComparer.Ordinal)
        );

    List<PatchEngine.Modification> InEffect(
        IReadOnlyList<PatchEngine.Modification> modifications,
        string? recovering = null
    ) =>
        modifications
            .Where(own =>
                own.Id == recovering
                || NotAppliedOf(own.Id) == null
                    && own.Dependencies.All(prerequisite => NotAppliedOf(prerequisite) == null)
            )
            .ToList();

    public IReadOnlyList<object> EditorToolsActed(EditorToolsKind kind)
    {
        IReadOnlyList<object> changed = Array.Empty<object>();
        BesideEditorTools(edited => changed = engine.SettleEditorTools(kind, edited));
        return changed;
    }

    public ManagedObject? Managed(SceneObservation entry)
    {
        if (HoldOn(entry.Identity, entry.Handle) is not { } hold)
            return null;
        var disableProblem = DisableProblem(hold, entry.Handle);
        return new ManagedObject(
            hold,
            entry.Active,
            hold.Edit is { } edit ? engine.EditorTools?.ListedName(edit.Kind, entry.Handle) : null,
            disableProblem ?? TakeOverBlock(hold),
            disableProblem == null
        );
    }

    public bool IsManaged(SceneObservation entry) => IsManaged(entry.Identity, entry.Handle);

    public bool IsManaged(TargetIdentity target) => engine.EditorTools != null && IsManaged(target, Resolve(target));

    bool IsManaged(TargetIdentity identity, object? target) => HoldOn(identity, target) != null;

    bool IsPlacedByEditorTools(TargetIdentity target) =>
        engine.EditorTools != null && ManagingEdit(target, Resolve(target)) != null;

    EditorToolsHold? HoldOn(TargetIdentity identity, object? target) =>
        target == null
            ? null
            : EditorToolsHold.Of(ManagingEdit(identity, target), engine.EditorTools?.RemovalOf(target));

    string? DisableProblem(EditorToolsHold hold, object target)
    {
        if (hold.Removal == null)
            return null;
        try
        {
            engine.CheckRelationships(target, new ObjectState(null, false));
            return null;
        }
        catch (InvalidOperationException e)
        {
            return e.Message;
        }
    }

    EditorToolsEdit? ManagingEdit(TargetIdentity identity, object? target) =>
        target != null
        && engine.PlacedBy(target).Edit is { } edit
        && (edit.Overrides(scenePatchFileKey) || !EntriesAt(identity).Any(item => PlacesInstead(item, identity)))
            ? edit
            : null;

    string? TakeOverBlock(EditorToolsHold hold) =>
        engine.EditorTools is not { } tools ? ManagedObject.NotManaged
        : tools.HasPreview ? ManagedObject.OpenPreview
        : !tools.KnowsPreview
        || hold.Edit is { Underlying: false } edit && !tools.CanRemove(edit)
        || hold.Removal != null && !tools.CanEndRemovals
            ? ManagedObject.UnknownStore
        : null;

    public Outcome TakeOver(TargetIdentity target, InspectedTarget? inspected = null)
    {
        var outcome = new Outcome();
        try
        {
            _ = Editable;
            var resolved = engine.ResolveUnique(target);
            if (HoldOn(target, resolved) is not { } hold)
                throw new InvalidOperationException(ManagedObject.NotManaged);
            if ((DisableProblem(hold, resolved) ?? TakeOverBlock(hold)) is { } block)
                throw new InvalidOperationException(block);
            history.Group(ManagedObject.TakeOverStep, () => TakeOver(outcome, target, resolved, inspected, hold));
            outcome.Reverted = outcome.Unchanged = false;
            outcome.Applied = true;
        }
        catch (Exception e)
        {
            Fail(outcome, e);
        }
        return outcome;
    }

    void TakeOver(
        Outcome outcome,
        TargetIdentity target,
        object resolved,
        InspectedTarget? inspected,
        EditorToolsHold hold
    )
    {
        var (edit, removal) = (hold.Edit, hold.Removal);
        var active =
            removal != null ? false
            : edit?.Active == null ? null
            : engine
                .Desired(InEffect(engine.EffectiveFor(Editable.Modifications, resolved, scenePatchFileKey)), resolved)
                .Active;
        var committed = CommitChange(
            outcome,
            target,
            inspected,
            existing =>
                WithPlacement(
                    target,
                    existing,
                    edit == null
                        ? (JObject?)existing?["placement"]?.DeepClone()
                        : FixedJson(Recorded(target, edit.Placement)),
                    active
                ),
            null,
            "place-",
            null,
            takingOver: true
        );
        var putBack = new Stack<Action>();
        try
        {
            if (engine.EditorTools is { } tools)
            {
                if (edit is { Underlying: false })
                    putBack.Push(tools.Remove(edit));
                if (removal != null)
                    putBack.Push(tools.End(removal));
            }
#if SCENE_PATCHER_FAULTS
            FaultInjection.TripAfterTakingOver();
#endif
            CheckTakenOver(target, resolved, removal != null);
        }
        catch (Exception e)
        {
            PatcherLog.Unexpected("taking over " + target.Path, e);
            ReverseTakeOver(target, resolved, committed, putBack);
            throw new AttemptFailure(
                FailureKind.Restored,
                "The edit failed. The object is back as it was. Reason: ",
                e.GetBaseException()
            );
        }
        if (committed is { } change)
            RecordChange(ManagedObject.TakeOverStep, target, change);
    }

    void CheckTakenOver(TargetIdentity target, object resolved, bool removed)
    {
        if (
            IsManaged(target, resolved)
            || removed && scene.Read(resolved).Active != false
            || EntriesAt(target).Any(item => PlacesInstead(item, target))
                && !ObjectState.Same(
                    scene.Read(resolved),
                    engine.Desired(Editable.Modifications, resolved, scenePatchFileKey)
                )
        )
            throw new InvalidOperationException("RR Editor Tools still manages the object");
    }

    void ReverseTakeOver(
        TargetIdentity target,
        object resolved,
        (string Slot, BeforeCommit Before)? committed,
        IEnumerable<Action> putBack
    )
    {
        try
        {
            foreach (var step in putBack)
                step();
            if (committed is { } change)
                Commit(
                    target,
                    resolved,
                    null,
                    change.Slot,
                    Editable.Modifications[change.Slot] as JObject,
                    change.Before.State,
                    before: change.Before
                );
        }
        catch (Exception e)
        {
            uncertain = true;
            IncompleteOperation =
                "Taking over an object couldn't be reversed: "
                + ScenePatchFile.WithoutFinalPeriod(PatcherLog.Reason(e, useBaseException: true) ?? "")
                + ". The scene patch file keeps the state shown. "
                + WindowGuidance.SaveStillAvailable;
            throw new AttemptFailure(
                FailureKind.IncompleteCleanup,
                "The edit failed. Cleanup couldn't be verified. Reason: ",
                e
            );
        }
    }

    string? KeptNotice(IReadOnlyCollection<TargetIdentity> kept) =>
        ManagedObject.KeptNotice(
            kept.Select(target => ListedName?.Invoke(target) ?? target.Path.Substring(target.Path.LastIndexOf('/') + 1))
                .ToArray()
        );

    void RefuseManaged(TargetIdentity identity, object? target)
    {
        if (IsManaged(identity, target))
            throw new InvalidOperationException(ManagedObject.Refusal);
    }

    void KeepEditorToolsParts()
    {
        try
        {
            BesideEditorTools(engine.KeepEditorToolsParts);
        }
        catch (Exception e)
        {
            PatcherLog.Warning(
                "The patcher couldn't check the objects that RR Editor Tools placed: "
                    + (PatcherLog.Reason(e, useBaseException: true) ?? "").TrimEnd('.')
                    + ".",
                ReportTo.PatcherAuthor
            );
        }
    }

    void BesideEditorTools(Action<Func<object, IReadOnlyList<PatchEngine.Modification>>> settle)
    {
        if (engine.EditorTools == null)
            return;
        ILookup<object, PatchEngine.Modification>? effective = null;
        var resolving = engine.ResolveOverride;
        engine.ResolveOverride = ReconcileTarget;
        try
        {
            settle(target =>
                scenePatchFile == null
                    ? Array.Empty<PatchEngine.Modification>()
                    : InEffect(
                        (
                            effective ??= new PatchEngine.EffectiveModifications(
                                engine,
                                scenePatchFile.Modifications,
                                scenePatchFileKey
                            ).ByTarget()
                        )[target]
                            .ToArray()
                    )
            );
        }
        finally
        {
            engine.ResolveOverride = resolving;
        }
    }

    bool TrackIsBack(PatchEngine.Modification modification) =>
        modification.State.Following is { } following && engine.FollowProblem(following) == null;

    bool AppliesAsAWhole(
        object target,
        PatchEngine.Modification modification,
        IReadOnlyList<PatchEngine.Modification> own
    )
    {
        if (
            NotAppliedOf(modification.Id)?.Kind is not (FailureKind.Refused or FailureKind.DependencyFailed)
            || own.All(applied => applied.Id != modification.Id)
        )
            return false;
        try
        {
            engine.CheckedState(target, modification);
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    bool PrerequisitesInEffect(ScenePatchFile file, PatchEngine.Modification modification) =>
        modification.Dependencies.Length == 0
        || (
            modification.Dependencies.All(prerequisite => NotAppliedOf(prerequisite) == null)
            && engine.IneffectiveReason(file.Modifications, modification.Id, scenePatchFileKey) == null
        );

    readonly Dictionary<string, (JObject Item, object Target)> heldTargets = new Dictionary<string, (JObject, object)>(
        StringComparer.Ordinal
    );

    bool Current(JObject item, PatchEngine.Modification parsed, List<JObject> items)
    {
        if (!heldTargets.TryGetValue(parsed.Id, out var held) || !ReferenceEquals(held.Item, item))
            return false;
        try
        {
            if (!scene.StillIdentifies(held.Target, parsed.Identity) || engine.IsUnsafe(held.Target))
                return false;
            var key = TargetKey(item);
            if (items.Any(i => !ReferenceEquals(i, item) && TargetKey(i) == key))
                return false;
            var prior = scene.Read(held.Target);
            var desired = parsed.State.Following != null ? FollowDesired(held.Target, parsed) : prior;
            return ObjectState.Same(prior, desired) && scene.DerivedProblem(held.Target, desired) == null;
        }
        catch (Exception)
        {
            return false;
        }
    }

    Outcome? HeldUpdate(JObject item, PatchEngine.Modification parsed, List<JObject> items)
    {
        if (!heldTargets.TryGetValue(parsed.Id, out var held) || !ReferenceEquals(held.Item, item))
            return null;
        if (!scene.HasPlacementPreflight)
            return null;
        var target = held.Target;
        ObjectState desired,
            prior;
        var following = parsed.State.Following != null;
        try
        {
            if (!scene.StillIdentifies(target, parsed.Identity) || engine.IsUnsafe(target))
                return null;
            var key = TargetKey(item);
            if (items.Any(i => !ReferenceEquals(i, item) && TargetKey(i) == key))
                return null;
            prior = scene.Read(target);
            desired = following ? FollowDesired(target, parsed) : prior;
            if (
                prior.Active != desired.Active
                || prior.MarkerId != desired.MarkerId
                || prior.CrossingBell != desired.CrossingBell
                || !MarkerBinding.Same(prior.Marker, desired.Marker)
                || !CrossingCoverage.Same(prior.Coverage, desired.Coverage)
                || !StarterSetting.Same(prior.Starter, desired.Starter)
            )
                return null;
            scene.PreflightPlacement(target);
        }
        catch (Exception)
        {
            return null;
        }
        var outcome = new Outcome
        {
            ResolvedTarget = target,
            Target = parsed.Identity,
            UpdatesPadGeometry = !following,
        };
        try
        {
            ApplyTrackUpdate(target, prior, desired, following);
            outcome.Applied = true;
        }
        catch (Exception e)
        {
            Fail(outcome, e);
        }
        return outcome;
    }

    void ApplyTrackUpdate(object target, ObjectState prior, ObjectState desired, bool following)
    {
        Func<bool> restorePrior;
        if (following)
            restorePrior = () =>
            {
                scene.ApplyFollowUpdate(target, prior);
                return true;
            };
        else
        {
            var snapshot = scene.Capture(target);
            restorePrior = () => scene.Restore(target, snapshot);
        }
        try
        {
            ApplyAndVerify(engine, target, desired, (t, d) => scene.ApplyFollowUpdate(t, following ? d : d.At(null)));
        }
        catch (Exception e)
        {
            var failure =
                following ? "Following the track failed. "
                : scene.IsCrossingPad(target) ? "Rebuilding the crossing pad failed. "
                : "Registering the track marker failed. ";
            if (
                TryRestoreAndDescribe(
                    engine,
                    scene,
                    target,
                    prior,
                    () => restorePrior() && ObjectState.Same(scene.Read(target), prior),
                    out var left
                )
            )
                throw new AttemptFailure(FailureKind.Restored, failure + "The object is back as it was. Reason: ", e);
            throw new AttemptFailure(
                FailureKind.IncompleteCleanup,
                failure + "Cleanup couldn't be verified. Reason: ",
                e,
                left
            );
        }
    }

    ObjectState FollowDesired(object target, PatchEngine.Modification parsed)
    {
        var underlying = engine.Underlying(target);
        var own = engine.RecordedState(target, parsed.State);
        var desired = new ObjectState(
            null,
            own.Active ?? underlying.Active,
            own.Marker ?? underlying.Marker,
            CrossingCoverage.Overlay(underlying.Coverage, own.Coverage),
            StarterSetting.Overlay(underlying.Starter, own.Starter)
        )
            .WithPlacementOf(own)
            .WithMarkerId(own.MarkerId ?? underlying.MarkerId)
            .WithPadLength(own.PadLength ?? underlying.PadLength);
        return engine.Evaluate(engine.WithEditOnTop(target, desired));
    }

    static string? TargetKey(JObject item)
    {
        if (!(item["target"] is JObject target))
            return null;
        return (string?)target["scene"]
            + "\n"
            + (string?)target["path"]
            + "\n"
            + (string?)target["component"]
            + "\n"
            + (string?)target[TargetIdentity.PadMarkerMember]
            + "\n"
            + target[TargetIdentity.MarkerIdMember]?.ToString(Formatting.None)
            + "\n"
            + target[TargetIdentity.MapPositionMember]?.ToString(Formatting.None);
    }

    static JObject CloneOrCreate(TargetIdentity target, JObject? existing)
    {
        var value = existing == null ? new JObject { ["target"] = TargetJson(target) } : (JObject)existing.DeepClone();
        if (value["dependsOn"] == null)
            value["dependsOn"] = new JArray();
        return value;
    }

    static JObject? SetRelationship(
        TargetIdentity target,
        JObject? existing,
        string relation,
        JToken? content,
        string missingMessage
    )
    {
        if (existing != null)
            PatchEngine.Parse(existing);
        var value = existing == null ? new JObject { ["target"] = TargetJson(target) } : (JObject)existing.DeepClone();
        var relationships = value["relationships"] as JObject;
        if (content == null)
        {
            if (relationships?[relation] == null)
                throw new InvalidOperationException(missingMessage);
            relationships.Remove(relation);
            if (!relationships.HasValues)
                value.Remove("relationships");
            return Empty(value) ? null : value;
        }
        if (relationships == null)
            value["relationships"] = relationships = new JObject();
        relationships[relation] = content;
        if (value["dependsOn"] == null)
            value["dependsOn"] = new JArray();
        return value;
    }

    public Outcome Bind(TargetIdentity target, MarkerBinding? binding, InspectedTarget? inspected = null)
    {
        binding = StoredBinding(target, binding);
        return Change(binding == null ? "Clear track binding" : "Edit track binding", target, inspected, existing =>
            SetRelationship(
                target,
                existing,
                "trackMarker",
                binding == null ? null
                    : binding.Location is { } location ? LocationJson(location)
                    : new JObject { ["detach"] = true },
                "This mod doesn't set a track binding for this object"
            )
        );
    }

    public Outcome SetPadLength(TargetIdentity target, double? length, InspectedTarget? inspected = null) =>
        Change(
            length.HasValue ? "Edit pad length" : "Clear pad length",
            target,
            inspected,
            existing =>
            {
                if (existing != null)
                    PatchEngine.Parse(existing);
                var value = CloneOrCreate(target, existing);
                if (!length.HasValue)
                {
                    if (!value.Remove(CrossingPadScene.LengthMember))
                        throw new InvalidOperationException("This mod doesn't set a length for this pad.");
                    return Empty(value) ? null : value;
                }
                CrossingPadScene.CheckedLength(length.Value);
                value[CrossingPadScene.LengthMember] = length.Value;
                return value;
            },
            null,
            "pad-length-"
        );

    public bool HasPadLength(TargetIdentity target) =>
        Own(engine.ResolveUnique(target)).Any(item => item[CrossingPadScene.LengthMember] != null);

    MarkerBinding? StoredBinding(TargetIdentity target, MarkerBinding? binding)
    {
        if (binding?.Location?.End != "b" || target?.Structure != CrossingPadScene.Structure)
            return binding;
        try
        {
            return engine.StoredBinding(engine.ResolveUnique(target), binding);
        }
        catch (Exception)
        {
            return binding;
        }
    }

    readonly ConditionalWeakTable<object, string> generatedMarkerIds = new ConditionalWeakTable<object, string>();

    public Outcome SetMarkerId(TargetIdentity target, string? id, InspectedTarget? inspected)
    {
        object? marker = null;
        try
        {
            marker = id == null ? null : engine.ResolveUnique(target);
        }
        catch (Exception) { }
        var generated =
            marker != null && generatedMarkerIds.TryGetValue(marker, out var drawn) ? drawn
            : id == null ? null
            : MarkerIdOf(target);
        var outcome = ChangeMarkerId(target, id, inspected);
        if (outcome.Applied && id != null)
        {
            if (marker != null)
                generatedMarkerIds.Remove(marker);
            outcome.Notice = IdPrefix.Learn(generated, id);
        }
        return outcome;
    }

    Outcome ChangeMarkerId(TargetIdentity target, string? id, InspectedTarget? inspected) =>
        Change(
            id == null ? ReplacementMarkerIdState.ClearMarkerId : ReplacementMarkerIdState.SetMarkerId,
            target,
            inspected,
            existing =>
            {
                if (existing != null)
                    PatchEngine.Parse(existing);
                var modObject = existing?[ModObjects.SourceMember] != null;
                if (id == null)
                    return modObject
                        ? throw new InvalidOperationException(ModObjects.KeepsMarkerId)
                        : WithoutMarkerId(target, existing);
                if (
                    !modObject
                    && existing?[ReplacementMarkerIds.Member] != null
                    && id == engine.Underlying(engine.ResolveUnique(target))?.MarkerId
                )
                    return WithoutMarkerId(target, existing);
                var problem = ReplacementMarkerIds.Problem(id);
                if (problem != null)
                    throw new InvalidPatchDefinitionException(problem, kind: RefusalKind.InvalidId);
                var value =
                    existing == null ? new JObject { ["target"] = TargetJson(target) } : (JObject)existing.DeepClone();
                value[ReplacementMarkerIds.Member] = id;
                if (value["dependsOn"] == null)
                    value["dependsOn"] = new JArray();
                return value;
            },
            replacementId: id
        );

    JObject? WithoutMarkerId(TargetIdentity target, JObject? existing)
    {
        if (existing == null || existing[ReplacementMarkerIds.Member] == null)
            throw new InvalidOperationException("This mod doesn't set a replacement ID for this marker.");
        var rest = (JObject)existing.DeepClone();
        rest.Remove(ReplacementMarkerIds.Member);
        if (Empty(rest))
            return null;
        var dependents = Dependents(ScenePatchFile.Key(existing));
        if (dependents.Count != 0)
            throw new InvalidPatchDefinitionException(ReplacementMarkerIds.DependentRefusal(dependents));
        var state = PatchEngine.Parse(rest).State;
        if (state.Active.HasValue || state.Marker != null || state.Starter?.Track != null || state.Following != null)
        {
            var resolved = engine.ResolveUnique(target);
            if (
                engine.Underlying(resolved).MarkerId is { } underlying
                && scene.SupportsMarkerId
                && scene.MarkerIdUsers(resolved, underlying) is { Count: > 0 } users
            )
                throw new InvalidPatchDefinitionException(
                    ReplacementMarkerIds.ClearRefusal(underlying, users[0], state)
                );
        }
        return rest;
    }

    public Outcome SetTeleportName(TargetIdentity target, string? name, InspectedTarget? inspected)
    {
        name = name?.Trim();
        if (name?.Length == 0)
            name = null;
        return Change(
            name == null ? "Clear teleport name" : "Set teleport name",
            target,
            inspected,
            existing =>
            {
                if (existing?[ModObjects.SourceMember] == null || !ModObjects.TakesTeleportName(target.Structure))
                    throw new InvalidPatchDefinitionException(ModObjects.TeleportNameOnlySpawnPoints);
                var problem = ModObjects.TeleportNameProblem(name);
                if (problem != null)
                    throw new InvalidPatchDefinitionException(problem);
                var value = (JObject)existing.DeepClone();
                if (name == null)
                    value.Remove(ModObjects.TeleportNameMember);
                else
                    value[ModObjects.TeleportNameMember] = name;
                return value;
            },
            null,
            "teleport-name-"
        );
    }

    void NameModObject(object target, JObject? entry)
    {
        if (
            entry?[ModObjects.SourceMember] == null
            || !(entry["target"] is JObject made)
            || made["structure"]?.Type != JTokenType.String
            || !ModObjects.TakesTeleportName((string?)made["structure"])
        )
            return;
        var token = entry[ModObjects.TeleportNameMember];
        engine.Name(target, token?.Type == JTokenType.String ? (string?)token : null);
    }

    public string? MarkerIdOf(TargetIdentity target)
    {
        try
        {
            return scene.Read(engine.ResolveUnique(target))?.MarkerId;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public bool HasMarkerId(TargetIdentity target) =>
        AnyEntryFor(target, item => item[ReplacementMarkerIds.Member] != null);

    public string? UnderlyingMarkerId(TargetIdentity target)
    {
        try
        {
            return engine.Underlying(engine.ResolveUnique(target))?.MarkerId;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public string? RepairedMarkerId(TargetIdentity target)
    {
        var underlying = UnderlyingMarkerId(target);
        var current = MarkerIdOf(target);
        return
            underlying != null
            && current != null
            && underlying != current
            && MarkerIdUsers(target, underlying).Any(user => user.IsMarker)
            ? underlying
            : null;
    }

    public IReadOnlyList<MarkerIdUser> MarkerIdUsers(TargetIdentity target, string? id)
    {
        try
        {
            return scene.SupportsMarkerId && id != null
                ? scene.MarkerIdUsers(engine.ResolveUnique(target), id)
                : Array.Empty<MarkerIdUser>();
        }
        catch (Exception)
        {
            return Array.Empty<MarkerIdUser>();
        }
    }

    public string? GenerateMarkerId(TargetIdentity target, Func<int, int> next, out string? reason)
    {
        if (!scene.SupportsMarkerId)
        {
            reason = ReplacementMarkerIds.NotSupported;
            return null;
        }
        object resolved;
        string? underlying;
        Dictionary<string, List<PatchSource>> other;
        try
        {
            resolved = engine.ResolveUnique(target);
            underlying = engine.Underlying(resolved)?.MarkerId;
            other = engine.OtherMarkerIdClaims(scenePatchFileKey);
        }
        catch (Exception e)
        {
            reason = PatcherLog.Reason(e);
            return null;
        }
        var file = FileMarkerIds();
        var generated = ReplacementMarkerIds.Generate(
            next,
            id =>
                id == underlying
                    ? ReplacementMarkerIds.UsedBy(id, new MarkerIdUser(id))
                    : MarkerIdClaims.Refusal(id, file, other) ?? ReplacementMarkerIds.CheckUse(scene, resolved, id),
            out reason
        );
        if (generated != null)
        {
            generatedMarkerIds.Remove(resolved);
            generatedMarkerIds.Add(resolved, generated);
        }
        return generated;
    }

    HashSet<string> FileMarkerIds(string? except = null) =>
        new HashSet<string>(
            (scenePatchFile?.Variants ?? Enumerable.Empty<(string Key, JObject Item)>())
                .Where(held => held.Key != except)
                .SelectMany(held => MarkerIdClaims.Declarations(held.Item)),
            StringComparer.Ordinal
        );

    void CheckMarkerIdDeclarations(ObjectVariants current, JObject? value)
    {
        if (value == null)
            return;
        if (engine.UnderlyingMarkerIdRefusal(value, scenePatchFileKey) is { } taken)
        {
            contentRefusal = new NotAppliedModification(FailureKind.Refused, taken);
            throw new InvalidPatchDefinitionException(taken, kind: RefusalKind.InvalidId);
        }
        var ids = MarkerIdClaims
            .Declarations(value)
            .Except(current.Values.SelectMany(MarkerIdClaims.Declarations), StringComparer.Ordinal)
            .ToArray();
        if (ids.Length == 0)
            return;
        var file = FileMarkerIds(current.Key);
        var other = engine.OtherMarkerIdClaims(scenePatchFileKey);
        foreach (var id in ids)
        {
            var refusal = MarkerIdClaims.Refusal(id, file, other);
            if (refusal != null)
                throw new InvalidPatchDefinitionException(refusal.Text, kind: RefusalKind.InvalidId);
        }
    }

    public Outcome SetConstructionSegments(
        TargetIdentity target,
        IReadOnlyList<string>? ids,
        InspectedTarget? inspected,
        bool detach = false
    ) =>
        Change(
            ids == null && !detach ? "Clear construction segments" : "Edit construction segments",
            target,
            inspected,
            existing =>
                SetRelationship(
                    target,
                    existing,
                    "constructionSegments",
                    detach ? new JObject { ["detach"] = true }
                        : ids == null ? null
                        : new JObject
                        {
                            ["segments"] = new JArray(
                                ConstructionSegments.Of(ids).Sorted.Select(id => (JToken)id).ToArray()
                            ),
                        },
                    "This mod doesn't set construction segments for this object."
                ),
            null,
            "segments-"
        );

    public Outcome SetMilestoneLink(TargetIdentity target, MilestoneLink? link, InspectedTarget? inspected = null) =>
        engine.RefusalOf(link)
        ?? Change(LinkStep(link), target, inspected, existing =>
            SetRelationship(
                target,
                existing,
                MilestoneLink.Member,
                link == null ? null : link.ToJson(),
                "This mod sets no milestone link for this object."
            )
        );

    public Outcome SetMilestoneLink(
        IReadOnlyList<(TargetIdentity Target, InspectedTarget? Inspected)> objects,
        MilestoneLink? link
    ) =>
        EditTogether(
            LinkStep(link),
            link != null ? objects : objects.Where(entry => HasMilestoneLink(entry.Target)).ToArray(),
            target => SetMilestoneLink(target, link)
        );

    internal static string LinkStep(MilestoneLink? link) => link == null ? ClearLinkStep : EditLinkStep;

    internal IReadOnlyList<OtherPlaces> OtherPlaces(string? surroundings, ViewedFeatures? view) =>
        scenePatchFile == null
            ? Array.Empty<OtherPlaces>()
            : otherPlaces.Read(scenePatchFile, surroundings, view, Milestones.Catalogue);

    public ObjectModFeatures ModFeaturesOf(TargetIdentity target) =>
        scenePatchFile != null
        && Resolve(target) is { } resolved
        && HeldAt(target, resolved, OwnAt(target, resolved)) is { } held
            ? held.ModFeatures
            : ObjectModFeatures.None;

    public SelectedModFeatures ModFeaturesOf(IReadOnlyList<TargetIdentity> targets) =>
        new(KeepingTargets(() => targets.Select(ModFeaturesOf).ToArray()));

    public IReadOnlyList<MilestoneLink?> MilestoneLinksOf(IReadOnlyList<TargetIdentity> targets) =>
        KeepingTargets(() => targets.Select(MilestoneLinkOf).ToArray());

    public Outcome AddModFeature(
        IReadOnlyList<(TargetIdentity Target, InspectedTarget? Inspected)> objects,
        ModFeature feature
    ) => EditTogether(AddFeatureStep, objects, target => AddModFeature(target, feature));

    public Outcome RemoveModFeatures(
        IReadOnlyList<(TargetIdentity Target, InspectedTarget? Inspected)> objects,
        IReadOnlyList<ModFeature> features
    ) => EditTogether(RemoveFeatureStep, objects, target => RemoveModFeatures(target, features));

    public Outcome RepairModFeature(
        IReadOnlyList<(TargetIdentity Target, InspectedTarget? Inspected)> objects,
        ModFeature missing,
        ModFeature? by
    ) => EditTogether(RepairStep(by), objects, target => RepairModFeature(target, missing, by));

    public Outcome ChooseModFeatures(
        IReadOnlyList<(TargetIdentity Target, InspectedTarget? Inspected)> objects,
        IReadOnlyList<ModFeature> features
    ) =>
        EditTogether(
            ChooseFeatureStep,
            objects.Where(entry => ModFeaturesOf(entry.Target).Variants.Count != 0).ToArray(),
            target =>
                ChooseModFeatures(
                    target,
                    ModFeaturesOf(target).GoesWith(features) ? features : Array.Empty<ModFeature>()
                )
        );

    internal const string EditLinkStep = "Edit milestone link",
        ClearLinkStep = "Clear milestone link",
        AddFeatureStep = "Add mod feature",
        RemoveFeatureStep = "Remove mod feature",
        ReplaceFeatureStep = "Replace mod feature",
        ChooseFeatureStep = "Choose mod feature";

    internal static string RepairStep(ModFeature? by) => by == null ? RemoveFeatureStep : ReplaceFeatureStep;

    public Outcome AddModFeature(TargetIdentity target, ModFeature feature) =>
        ChangeVariants(AddFeatureStep, target, null, held =>
        {
            var resolved = engine.ResolveUnique(target);
            var untouched = CloneOrCreate(target, null);
            var added = held.Adding(feature, WithDependencies(untouched, target, resolved, null) ?? untouched);
            return engine.Underlying(resolved).Coverage is { } underlying
                ? VariantDetection.AfterAdding(held, added, underlying)
                : added;
        });

    public Outcome RemoveModFeatures(TargetIdentity target, IReadOnlyList<ModFeature> features) =>
        ChangeVariants(RemoveFeatureStep, target, null, held => held.Removing(features));

    public Outcome RepairModFeature(TargetIdentity target, ModFeature missing, ModFeature? by) =>
        ChangeVariants(RepairStep(by), target, null, held => held.Repaired(missing, by));

    public Outcome ChooseModFeatures(TargetIdentity target, IReadOnlyList<ModFeature> features)
    {
        var outcome = new Outcome();
        try
        {
            var (resolved, existing, held) = PrepareEdit(outcome, target, null, managed: true);
            var chosen = held.Choosing(features);
            outcome.Unchanged = ModFeature.SameSet(chosen.Chosen, held.Chosen);
            if (!ReferenceEquals(chosen.Shown, held.Shown))
                Commit(target, resolved, null, held.Key, existing, chosen);
            else if (held.Any)
                Editable.Hold(chosen);
            KeepsChoiceWhenRefused(target, held);
            outcome.Applied = true;
        }
        catch (Exception e)
        {
            Fail(outcome, e);
        }
        return outcome;
    }

    void KeepsChoiceWhenRefused(TargetIdentity target, ObjectVariants held) =>
        batch.WhenRefused(() => ChooseModFeatures(target, held.Chosen));

    public bool HasMilestoneLink(TargetIdentity target) => AnyEntryFor(target, MilestoneLink.IsIn);

    public MilestoneLink? MilestoneLinkOf(TargetIdentity target)
    {
        if (Resolve(target) is not { } resolved)
            return null;
        var own = OwnAt(target, resolved).FirstOrDefault(MilestoneLink.IsIn);
        return own == null ? engine.UnderlyingSettings(resolved)?.Link : PatchEngine.Parse(own).State.Link;
    }

    IReadOnlyList<SectionEntry> IMilestoneEntries.Own =>
        Blocked == null && scenePatchFile != null ? scenePatchFile.Entries : Array.Empty<SectionEntry>();

    Outcome IMilestoneEntries.Change(string action, EntrySection section, string name, string member, JToken? value) =>
        ChangeEntry(action, section, name, value == null, (_, entry) =>
        {
            if (value == null)
                entry.Remove(member);
            else
                entry[member] = value;
            return null;
        });

    Outcome IMilestoneEntries.ChangeLinks(
        string action,
        string native,
        Func<ObjectVariants, ObjectVariants> change,
        bool clears
    ) => ChangeEntry(action, EntrySection.NativeObjects, native, clears, (links, entry) =>
        {
            var next = change(links);
            LinkVariants.Write(entry, next);
            return next.Chosen;
        });

    Outcome IMilestoneEntries.ChangeTogether(
        string action,
        IReadOnlyList<string> natives,
        Func<string, Outcome> change
    ) => RunTogether(action, () => EditEach(natives, change));

    Outcome ChangeEntry(
        string action,
        EntrySection section,
        string name,
        bool clears,
        Func<ObjectVariants, JObject, IReadOnlyList<ModFeature>?> change
    )
    {
        var outcome = new Outcome();
        try
        {
            Editable.RequireReadable(section);
            var before = Editable.Entry(section, name);
            var known = Editable.Entries.FirstOrDefault(entry => entry.Key == section.Key(name));
            var error = known?.Error;
            if (error != null && !clears)
                throw new InvalidOperationException(error);
            var after = error == null && before is JObject held ? PreservingJson.Copy(held) : new JObject();
            var links = known?.Links ?? LinkVariants.None(name);
            var chosen = change(links, after);
            var next = after.Count == 0 ? null : after;
            outcome.Unchanged = PreservingJson.SameValue(before, next);
            if (!outcome.Unchanged)
            {
                Editable.ReplaceEntry(section, name, next);
                RecordStep(
                    action,
                    section.Key(name),
                    (generation, keyGeneration) =>
                        ReplayEntry(
                            action,
                            section,
                            name,
                            before,
                            chosen == null ? null : links.Chosen,
                            generation,
                            keyGeneration
                        ),
                    (_, _, _) => { }
                );
            }
            if (chosen != null)
                Editable.ChooseLink(section.Key(name), chosen);
            if (chosen != null && outcome.Unchanged)
                batch.WhenRefused(() => Editable.ChooseLink(section.Key(name), links.Chosen));
            outcome.Applied = true;
        }
        catch (Exception e)
        {
            Fail(outcome, e);
        }
        return outcome;
    }

    void ReplayEntry(
        string action,
        EntrySection section,
        string name,
        JToken? value,
        IReadOnlyList<ModFeature>? chosen,
        int generation,
        int keyGeneration
    )
    {
        var inverse = value;
        var inverseChosen = chosen;
        if (StepIsCurrent(section.Key(name), generation, keyGeneration))
        {
            inverse = Editable.Entry(section, name);
            if (chosen != null)
                inverseChosen = Editable.Entries.FirstOrDefault(entry => entry.Key == section.Key(name))?.Links.Chosen
                    ?? Array.Empty<ModFeature>();
            Editable.ReplaceEntry(section, name, value);
            if (chosen != null)
                Editable.ChooseLink(section.Key(name), chosen);
        }
        else
            NotifyHistory(DiscardedStep, StatusTone.Plain);
        RegisterPatchAction(
            () => ReplayEntry(action, section, name, inverse, inverseChosen, generation, keyGeneration),
            action,
            _ => { }
        );
    }

    public void FollowRename(string from, string to)
    {
        if (!historyExecuting)
            Milestones.FollowRename(from, to);
    }

    public Outcome Cover(
        TargetIdentity target,
        string circuit,
        CircuitCoverage? coverage,
        InspectedTarget? inspected = null
    ) =>
        Change(coverage == null ? "Clear crossing coverage" : "Edit crossing coverage", target, inspected, existing =>
            CoverageValue(target, existing, circuit, coverage, false)
        );

    public Outcome AddDetection(
        TargetIdentity target,
        string id,
        CircuitCoverage? tracks,
        InspectedTarget? inspected = null
    ) => Change("Add crossing detection", target, inspected, existing =>
        {
            if (tracks == null || tracks.Kind != CircuitKind.Added)
                throw new InvalidOperationException(
                    "The detection addition needs an approach A span, an island span, and an approach B span. "
                        + WindowGuidance.SelectSpanTracks
                );
            return CoverageValue(target, existing, id, tracks, true);
        });

    public Outcome DeleteDetection(TargetIdentity target, string id, InspectedTarget? inspected = null) =>
        Change("Delete crossing detection", target, inspected, existing =>
            CoverageValue(target, existing, id, null, true)
        );

    public CoveragePreview PreviewAddition(
        TargetIdentity target,
        string id,
        CircuitCoverage? tracks,
        InspectedTarget? inspected = null
    )
    {
        if (tracks != null && tracks.Kind != CircuitKind.Added)
            return new CoveragePreview(
                Array.Empty<string>(),
                "The detection addition needs an approach A span, an island span, and an approach B span. "
                    + WindowGuidance.SelectSpanTracks
            );
        return Preview(target, id, tracks, inspected, true);
    }

    public ConstructionSegments? ConstructionSegmentsOf(TargetIdentity target) =>
        scene.Read(engine.ResolveUnique(target)).Segments;

    public bool HasTrackBinding(TargetIdentity target) =>
        AnyEntryFor(target, item => item["relationships"]?["trackMarker"] != null);

    public Refusal? ClearBindingRefusal(TargetIdentity target) =>
        Editing.Refusal.Of(
            !HasTrackBinding(target)
                ? target.Structure == CrossingPadScene.Structure && ModObjects.MadeBy(target.Path, ModId)
                    ? RefusalCode.AddedPadBinding
                    : RefusalCode.NoBindingToClear
                : !AnyEntryFor(target, item => item[ModObjects.SourceMember] != null, matchStructure: true)
                    ? RefusalCode.None
                    : target.Structure == CrossingPadScene.Structure
                        ? RefusalCode.AddedPadBinding
                        : RefusalCode.AddedMarkerBinding
        );

    public bool SetsTrackLocation(object target) =>
        engine.UnderlyingSettings(target) is { } underlying && (underlying.Marker ?? underlying.Starter?.Track) != null
        || scenePatchFile != null
            && Blocked == null
            && Own(target)
                .Any(item =>
                    (
                        (item["relationships"] as JObject)?["trackMarker"]
                        ?? (item["starterPlacement"] as JObject)?["track"]
                    ) != null
                    && NotAppliedOf(ScenePatchFile.Key(item)) == null
                );

    public bool HasConstructionSegments(TargetIdentity target) =>
        AnyEntryFor(target, item => item["relationships"]?["constructionSegments"] != null);

    public CrossingCoverage Coverage(TargetIdentity target)
    {
        var resolved = engine.ResolveUnique(target);
        scene.Preflight(resolved);
        return scene.Read(resolved).Coverage
            ?? throw new InvalidOperationException("This object has no crossing coverage");
    }

    public CircuitCoverage? WithSpansToRestore(TargetIdentity target, CircuitKey circuit, CircuitCoverage? value) =>
        value?.Kind == CircuitKind.Detached
        && Resolve(target) is { } resolved
        && engine.UnderlyingSettings(resolved)?.Coverage?[circuit]?.Ranges is { } ranges
            ? CircuitCoverage.DetachedFrom(ranges)
            : value;

    static readonly Random DetectionIdRandom = new Random();

    public string? NewDetectionId(Func<int, int>? next = null)
    {
        var used = new HashSet<string>(
            scenePatchFile?.Variants.SelectMany(held => PatchEngine.AdditionIds(held.Item))
                ?? Enumerable.Empty<string>(),
            StringComparer.Ordinal
        );
        return ReplacementMarkerIds.Generate(
            next ?? DetectionIdRandom.Next,
            id =>
                used.Contains(id)
                    ? new MarkerIdProblem(MarkerIdProblemKind.Taken, "Detection addition " + id + " already exists.")
                    : null,
            DetectionIdCodeLetter,
            out _
        );
    }

    public CircuitPreview PreviewCircuit(
        TargetIdentity target,
        CircuitForm form,
        Func<ICircuitRoutes> routes,
        string? surroundings
    )
    {
        var circuit = form.Circuit is { IsAddition: false } native
            ? native
            : CircuitKey.Addition(scenePatchFileKey, form.Circuit?.Id ?? form.AdditionId.Trim());
        CircuitCoverage? value = form.Intent == CircuitIntent.Detach ? CircuitCoverage.Detached : null;
        CoveragePreview? coverage = null;
        CircuitFault? fault = null;
        try
        {
            if (form.Intent == CircuitIntent.Cover)
                form.Draft.TryValue(circuit.IsAddition, routes(), out value, out fault);
            if (fault == null && form.Circuit == null)
                fault =
                    circuit.Id.Length == 0 ? CircuitDraft.MissingAdditionId
                    : Coverage(target).Circuits.Any(c => OwnsAddition(c.Key) && c.Key.Id == circuit.Id)
                        ? CircuitDraft.AdditionExists
                    : null;
            if (fault == null)
            {
                coverage = circuit.IsAddition
                    ? PreviewAddition(target, circuit.Id, value)
                    : PreviewCoverage(target, circuit.Id, value);
                if (coverage.Error is { } error)
                    fault = CircuitDraft.PreviewFailed(error);
            }
        }
        catch (Exception e)
        {
            fault = CircuitDraft.PreviewFailed(PatcherLog.Reason(e, useBaseException: true));
        }
        return new CircuitPreview(target, circuit, value, fault, coverage, form.Stamp(surroundings));
    }

    public Outcome ApplyCircuit(
        CircuitPreview preview,
        CircuitForm form,
        string? surroundings,
        InspectedTarget? inspected = null
    )
    {
        if (!preview.Applies || !preview.Shows(form, surroundings))
            throw new EditRefusalException(
                "The preview is out of date, so the patcher didn't apply the change. The track, circuit route, or island span may have changed, or another edit ran. Check the preview once it updates automatically, then click Apply again."
            );
        var (target, id, value) = (preview.Crossing, preview.Circuit.Id, preview.Value);
        return !preview.Circuit.IsAddition ? Cover(target, id, value, inspected)
            : value == null ? DeleteDetection(target, id, inspected)
            : AddDetection(target, id, value, inspected);
    }

    internal bool OwnsAddition(CircuitKey circuit) =>
        circuit.Owner is { } owner && (owner.Length == 0 || owner == scenePatchFileKey);

    public CoveragePreview PreviewCoverage(
        TargetIdentity target,
        string circuit,
        CircuitCoverage? coverage,
        InspectedTarget? inspected = null
    ) => Preview(target, circuit, coverage, inspected, false);

    CoveragePreview Preview(
        TargetIdentity target,
        string circuit,
        CircuitCoverage? coverage,
        InspectedTarget? inspected,
        bool addition
    )
    {
        try
        {
            var file = Editable;
            var resolved = engine.ResolveUnique(target);
            inspected?.Validate(scene, target, resolved);
            if (engine.IsUnsafe(resolved))
                throw engine.Guarded(
                    resolved,
                    "Cleanup for this object couldn't be verified. " + WindowGuidance.RecheckBeforeEditing
                );
            scene.Preflight(resolved);
            var own = Own(resolved);
            if (own.Count > 1)
                throw new InvalidOperationException(SeveralModifications);
            var existing = own.Count == 0 ? null : own[0];
            var current = scene.Read(resolved).Coverage;
            var circuitKey = addition ? CircuitKey.Addition(scenePatchFileKey, circuit) : CircuitKey.Native(circuit);
            if (!addition && coverage == null && current?[circuitKey] is { Kind: not CircuitKind.Added })
            {
                if (existing != null)
                    PatchEngine.Parse(existing);
                var circuits = existing?["relationships"]?["crossingCoverage"]?["circuits"] as JObject;
                if (circuits?.Property(circuit) == null)
                    return new CoveragePreview(CrossingCoverage.Describe(current, current), null, unchanged: true);
            }
            var value = Normalised(
                existing,
                CoverageValue(target, existing, circuit, coverage, addition),
                engine.UnderlyingInGame(resolved),
                engine.UnderlyingSettings(resolved)
            );
            if (value != null)
                engine.CheckRelationships(
                    resolved,
                    PatchEngine
                        .Parse(value, scenePatchFileKey, existing == null ? null : ScenePatchFile.Key(existing))
                        .State
                );
            if (value != null && existing != null)
            {
                if (value.Parent != null)
                    value = (JObject)value.DeepClone();
                PreservingJson.KeepStoredPrecision(existing, value);
            }
            var unchanged =
                value == null ? existing == null : existing != null && PreservingJson.SameModification(existing, value);
            var key = existing == null ? NewId(target) : ScenePatchFile.Key(existing);
            var candidate = (JObject)file.Modifications.DeepClone();
            if (value == null)
                candidate.Remove(key);
            else
                candidate[key] = value;
            var desired = engine.Desired(candidate, resolved, scenePatchFileKey).Coverage;
            CheckEffectiveCoverage(engine, resolved, desired);
            if (current == null || desired == null)
                throw new InvalidOperationException("This object has no crossing coverage");
            return new CoveragePreview(
                CrossingCoverage.Describe(current, desired),
                null,
                unchanged,
                ranges: unchanged ? null : desired[circuitKey]?.CurrentRanges
            );
        }
        catch (Exception e)
        {
            return new CoveragePreview(Array.Empty<string>(), PatcherLog.Reason(e));
        }
    }

    internal static void CheckEffectiveCoverage(PatchEngine engine, object target, CrossingCoverage? desired)
    {
        if (desired != null)
            engine.CheckRelationships(target, new ObjectState(null, null, null, desired));
    }

    JObject? CoverageValue(
        TargetIdentity target,
        JObject? existing,
        string circuit,
        CircuitCoverage? coverage,
        bool addition
    )
    {
        if (String.IsNullOrWhiteSpace(circuit))
            throw addition
                ? new RefusalKindException(RefusalKind.InvalidId, "Enter an ID for the detection addition.")
                : new InvalidOperationException("Select a circuit for this crossing.");
        if (coverage != null && coverage.Kind == CircuitKind.Native)
            throw new InvalidOperationException(
                "To restore the circuit's original detection spans, clear the coverage set by this mod."
            );
        if (coverage != null && (coverage.Kind == CircuitKind.Added) != addition)
            throw new InvalidOperationException(
                addition
                    ? "Select the tracks for the detection addition"
                    : "For a native circuit, select tracks or detach the circuit. To cover extra tracks, create a detection addition."
            );
        if (existing != null)
            PatchEngine.Parse(existing);
        if (
            addition
            && coverage != null
            && Editable.Variants.Any(held =>
                !Targets(held.Item, target)
                && PatchEngine.AdditionIds(held.Item).Contains(circuit, StringComparer.Ordinal)
            )
        )
            throw new RefusalKindException(
                RefusalKind.InvalidId,
                "Addition ID "
                    + circuit
                    + " is already used by another modification in this scene patch file. "
                    + WindowGuidance.ChooseAnotherId
            );
        scene.CheckNewCoverage(
            engine.ResolveUnique(target),
            addition ? CircuitKey.Addition(scenePatchFileKey, circuit) : CircuitKey.Native(circuit),
            coverage
        );
        var name = addition ? "additions" : "circuits";
        var value = existing == null ? new JObject { ["target"] = TargetJson(target) } : (JObject)existing.DeepClone();
        var relationships = value["relationships"] as JObject ?? new JObject();
        var crossing = relationships["crossingCoverage"] as JObject ?? new JObject();
        var entries = crossing[name] as JObject ?? new JObject();
        if (coverage == null && entries.Property(circuit) == null)
            throw new InvalidOperationException(
                addition
                    ? "Addition " + circuit + " isn't set by this mod for this crossing"
                    : "Circuit " + circuit + " has no coverage set by this mod"
            );
        if (coverage == null)
            entries.Remove(circuit);
        else
            entries[circuit] = CircuitJson(coverage);
        if (entries.Count == 0)
            crossing.Remove(name);
        else if (entries.Parent == null)
            crossing[name] = entries;
        if (crossing.Count == 0)
            relationships.Remove("crossingCoverage");
        else if (crossing.Parent == null)
            relationships["crossingCoverage"] = crossing;
        if (!relationships.HasValues)
            value.Remove("relationships");
        else if (relationships.Parent == null)
            value["relationships"] = relationships;
        if (value["dependsOn"] == null)
            value["dependsOn"] = new JArray();
        return Empty(value) ? null : value;
    }

    ObjectVariants Edited(ObjectVariants held, JObject? value, object target)
    {
        var edited = held.Edited(value);
        return edited.NamesModFeatures && engine.Underlying(target).Coverage is { } underlying
            ? VariantDetection.AfterMove(held, edited, underlying)
            : edited;
    }

    public string? CrossingBell(TargetIdentity target) => scene.Read(engine.ResolveUnique(target)).CrossingBell;

    public string? RecordedCrossingBell(TargetIdentity target)
    {
        if (scenePatchFile == null)
            return null;
        var own = Own(engine.ResolveUnique(target));
        return
            own.Count == 1
            && own[0]["relationships"] is JObject relationships
            && relationships[CrossingBellChoice.Member] is JValue choice
            && choice.Type == JTokenType.String
            ? (string?)choice
            : null;
    }

    public IReadOnlyList<CrossingBellOption> CrossingBellOptions(TargetIdentity target)
    {
        var resolved = engine.ResolveUnique(target);
        if (!scene.SupportsCrossingBellChoice || scene.Read(resolved).CrossingBell == null)
            return Array.Empty<CrossingBellOption>();
        return new[]
        {
            new CrossingBellOption(CrossingBellChoice.None, "None"),
            new CrossingBellOption(CrossingBellChoice.Default, "Default"),
        }
            .Concat(scene.BellOptions(resolved))
            .ToArray();
    }

    public Outcome SetCrossingBell(TargetIdentity target, string identifier, InspectedTarget? inspected = null) =>
        Change("Set crossing bell sound", target, inspected, existing =>
        {
            var value =
                existing == null
                    ? new JObject { ["target"] = TargetJson(target), ["dependsOn"] = new JArray() }
                    : (JObject)existing.DeepClone();
            var relationships = value["relationships"] as JObject ?? new JObject();
            relationships[CrossingBellChoice.Member] = identifier;
            if (relationships.Parent == null)
                value["relationships"] = relationships;
            return value;
        });

    JObject SetStarterField(TargetIdentity target, JObject? existing, string field, JToken content)
    {
        if (existing != null)
            PatchEngine.Parse(existing);
        var setup = StarterSetup(target);
        var value = CloneOrCreate(target, existing);
        var starter = value["starterPlacement"] as JObject ?? new JObject();
        starter["setup"] = setup;
        starter[field] = content;
        if (starter.Parent == null)
            value["starterPlacement"] = starter;
        return value;
    }

    public Outcome PlaceStarter(TargetIdentity target, TrackLocation? location, InspectedTarget? inspected = null) =>
        Change(
            "Place starter marker",
            target,
            inspected,
            existing =>
            {
                if (location == null)
                    throw new InvalidOperationException("Select a location on the track.");
                return SetStarterField(target, existing, "track", LocationJson(location));
            },
            null,
            "starter-"
        );

    public Outcome ClearStarterTrack(TargetIdentity target, InspectedTarget? inspected = null) =>
        Change("Clear starter track location", target, inspected, existing =>
        {
            if (existing?["starterPlacement"]?["track"] == null)
                throw new InvalidOperationException("This mod doesn't set a track location for this marker");
            PatchEngine.Parse(existing);
            var rest = (JObject)existing.DeepClone();
            if (rest["starterPlacement"] is JObject starter)
            {
                starter.Remove("track");
                if (!starter.Properties().Any(p => p.Name != "setup"))
                    rest.Remove("starterPlacement");
            }
            return Empty(rest) ? null : rest;
        });

    public Outcome SetStarterWreck(TargetIdentity target, bool wreck, InspectedTarget? inspected = null) =>
        Change(
            "Set starter wreck",
            target,
            inspected,
            existing => SetStarterField(target, existing, "wreck", wreck),
            null,
            "starter-"
        );

    string StarterSetup(TargetIdentity target)
    {
        var setup = scene.Read(engine.ResolveUnique(target)).Starter?.Setup;
        if (setup != null)
            return setup;
        engine.CheckRelationships(
            engine.ResolveUnique(target),
            new ObjectState(null, null, null, null, new StarterSetting("", null))
        );
        throw new InvalidOperationException(StarterPlacements.NoReader);
    }

    public bool? StarterWreck(TargetIdentity target)
    {
        try
        {
            return scene.Read(engine.ResolveUnique(target)).Starter?.Wreck;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public bool HasStarterTrack(TargetIdentity target) =>
        AnyEntryFor(target, item => item["starterPlacement"]?["track"] != null);

    public IReadOnlyList<double[]> StarterCut(TargetIdentity target, TrackLocation? location)
    {
        try
        {
            var resolved = engine.ResolveUnique(target);
            location = location ?? scene.Read(resolved).Starter?.Track?.Location;
            return location == null ? Array.Empty<double[]>() : scene.StarterCut(resolved, location);
        }
        catch (Exception)
        {
            return Array.Empty<double[]>();
        }
    }

    public Outcome Remove(TargetIdentity target, InspectedTarget? inspected = null)
    {
        var modObject = ModObjectOperations.ModObjectKey(scenePatchFile, target);
        if (modObject != null)
            return RemoveModObject(target, modObject, inspected);
        return ChangeVariants("Remove scene modification", target, inspected, held =>
            held.Any
                ? held.None
                : throw new InvalidOperationException("The edited mod has no modification for this object")
        );
    }

    static readonly string[] RebuiltModObjectMembers =
    {
        ModObjects.SourceMember,
        ModObjects.DestinationControllerMember,
        ModObjects.TeleportNameMember,
    };
    static readonly string[] PartModObjectMembers =
    {
        ModObjects.PartMarkerIdsMember,
        ModObjects.PartTrackLocationsMember,
    };

    Outcome Change(
        string name,
        TargetIdentity target,
        InspectedTarget? inspected,
        Func<JObject?, JObject?> next,
        Action? validateBeforeMutation = null,
        string prefix = "place-",
        string? replacementId = null
    )
    {
        var outcome = new Outcome();
        try
        {
            if (
                CommitChange(outcome, target, inspected, next, validateBeforeMutation, prefix, replacementId) is
                { } committed
            )
                RecordChange(name, target, committed);
            outcome.Applied = true;
        }
        catch (Exception e)
        {
            Fail(outcome, e);
        }
        return outcome;
    }

    void RecordChange(string name, TargetIdentity target, (string Slot, BeforeCommit Before) change) =>
        RecordStep(
            name,
            change.Slot,
            (g, kg) => Replay(name, change.Slot, target, change.Before, g, kg),
            (step, g, kg) => ReplayEffect(step, change.Slot, change.Before, g, kg)
        );

    (object Resolved, JObject? Existing, ObjectVariants Held) PrepareEdit(
        Outcome outcome,
        TargetIdentity target,
        InspectedTarget? inspected,
        string prefix = "place-",
        string? replacementId = null,
        bool managed = false
    )
    {
        var file = Editable;
        var resolved = engine.ResolveUnique(target);
        inspected?.Validate(scene, target, resolved);
        outcome.ResolvedTarget = resolved;
        if (!managed)
            RefuseManaged(target, resolved);
        if (engine.IsUnsafe(resolved))
            throw engine.Guarded(
                resolved,
                "Cleanup for this object couldn't be verified. " + WindowGuidance.RecheckBeforeEditing
            );
        engine.Preflight(resolved, replacementId);
        var own = Own(resolved);
        if (own.Count > 1)
            throw new InvalidOperationException(SeveralModifications);
        return (
            resolved,
            own.Count == 0 ? null : own[0],
            HeldAt(target, resolved, own) ?? file.Of(NewId(target, prefix))
        );
    }

    ObjectVariants? HeldAt(TargetIdentity target, object resolved, List<JObject> own) =>
        own.Count switch
        {
            0 => Editable.Hidden.FirstOrDefault(held =>
                held.Target is { } hidden
                && hidden.Scene == target.Scene
                && ModObjects.SamePath(hidden.Path, target.Path)
                && IsAt(held.Values.First(), resolved)
            ),
            1 => Editable.Of(ScenePatchFile.Key(own[0])),
            _ => null,
        };

    static InvalidOperationException Unrecognized() =>
        new InvalidOperationException(
            "This version of Scene Patcher doesn't recognize some content in the modification. It keeps the modification intact and blocks editing and removal"
        );

    Outcome ChangeVariants(
        string name,
        TargetIdentity target,
        InspectedTarget? inspected,
        Func<ObjectVariants, ObjectVariants> next
    )
    {
        var outcome = new Outcome();
        try
        {
            var (resolved, existing, held) = PrepareEdit(outcome, target, inspected);
            foreach (var variant in held.Values)
                try
                {
                    PatchEngine.Parse(variant);
                }
                catch (InvalidPatchDefinitionException e) when (e.IsUnsupportedContent)
                {
                    throw Unrecognized();
                }
            var changed = next(held);
            if (
                held.NamesModFeatures
                && !changed.NamesModFeatures
                && engine.Underlying(resolved).Coverage is { } underlying
            )
                VariantDetection.CheckAlwaysApplying(changed, underlying);
            outcome.Unchanged = changed.SameVariants(held);
            var before = Commit(target, resolved, inspected, held.Key, existing, changed);
            if (!outcome.Unchanged)
                RecordChange(name, target, (held.Key, before));
            else
                KeepsChoiceWhenRefused(target, held);
            outcome.Applied = true;
        }
        catch (Exception e)
        {
            Fail(outcome, e);
        }
        return outcome;
    }

    (string Slot, BeforeCommit Before)? CommitChange(
        Outcome outcome,
        TargetIdentity target,
        InspectedTarget? inspected,
        Func<JObject?, JObject?> next,
        Action? validateBeforeMutation,
        string prefix,
        string? replacementId,
        bool takingOver = false
    )
    {
        var file = Editable;
        var (resolved, existing, held) = PrepareEdit(outcome, target, inspected, prefix, replacementId, takingOver);
        (string Key, string? Reason)? ineffective =
            existing == null
                ? null
                : (
                    Key: ScenePatchFile.Key(existing),
                    Reason: engine.IneffectiveReason(
                        file.Modifications,
                        ScenePatchFile.Key(existing),
                        scenePatchFileKey
                    )
                );
        JObject? value;
        try
        {
            value = next(existing);
        }
        catch (InvalidPatchDefinitionException e) when (existing != null && e.IsUnsupportedContent)
        {
            throw Unrecognized();
        }
        if (value != null && existing?[ModObjects.SourceMember] != null)
        {
            if (value[ModObjects.SourceMember] == null)
            {
                foreach (var member in RebuiltModObjectMembers)
                {
                    if (existing[member] is not { } kept)
                        continue;
                    if (value.Parent != null)
                        value = (JObject)value.DeepClone();
                    value[member] = kept.DeepClone();
                }
            }
            if (value[ModObjects.SourceMember] != null)
            {
                foreach (var member in PartModObjectMembers)
                {
                    if (existing[member] is not { } kept || value[member] != null)
                        continue;
                    if (value.Parent != null)
                        value = (JObject)value.DeepClone();
                    value[member] = kept.DeepClone();
                }
            }
        }
        var overridden = OverriddenEditOf(resolved);
        value = WithOverriddenEdit(existing, value, overridden);
        var under = engine.UnderlyingInGame(resolved);
        if (under?.Placement?.Frame != null && scene.MarkerGroup(resolved) != null)
            under = under.At(scene.Recorded(resolved, under.Placement));
        var normal = Normalised(existing, value, under, engine.UnderlyingSettings(resolved), overridden, takingOver);
        outcome.Reverted =
            !ReferenceEquals(normal, value)
            || (value != null && normal != null && !PreservingJson.SameModification(normal, value));
        value = WithDependencies(normal, target, resolved, existing);
        if (value != null && ineffective is { Reason: { } reason } blocked)
            throw new InvalidOperationException(
                "Modification " + blocked.Key + " is not effective because " + reason + ". Correct that first"
            );
        if (value != null && existing != null)
        {
            if (value.Parent != null)
                value = (JObject)value.DeepClone();
            PreservingJson.KeepStoredPrecision(existing, value);
        }
        if (value == null ? existing == null : existing != null && PreservingJson.SameModification(existing, value))
        {
            outcome.Reverted = false;
            outcome.Unchanged = true;
            return null;
        }
        if (value != null)
        {
            if (value.Parent != null)
                value = (JObject)value.DeepClone();
            PreservingJson.KeepLiterals(existing, value);
        }
        return (
            held.Key,
            Commit(
                target,
                resolved,
                inspected,
                held.Key,
                existing,
                Edited(held, value, resolved),
                validateBeforeMutation
            )
        );
    }

    EditorToolsEdit? OverriddenEditOf(object target) =>
        engine.EditOf(target) is { } edit && !edit.Overrides(scenePatchFileKey) ? edit : null;

    static JObject? WithOverriddenEdit(JObject? existing, JObject? value, EditorToolsEdit? edit)
    {
        var before = existing?["placement"] as JObject;
        var known = before?[OverriddenEdit.Member];
        if (value?["placement"] is not JObject || edit == null && known == null)
            return value;
        var result = PreservingJson.Copy(value);
        PreservingJson.KeepStoredPrecision(existing, result);
        if (result["placement"] is not JObject placement)
            return value;
        placement.Remove(OverriddenEdit.Member);
        var unchanged = before == null ? null : PreservingJson.Copy(before);
        unchanged?.Remove(OverriddenEdit.Member);
        var record = edit == null || PreservingJson.SameValue(unchanged, placement) ? known : OverriddenEdit.Json(edit);
        if (record != null)
            placement[OverriddenEdit.Member] = record.DeepClone();
        return result;
    }

    readonly HashSet<object> staleCaches = new HashSet<object>(ByIdentity.Instance);

    JObject? WithDependencies(JObject? value, TargetIdentity target, object resolved, JObject? existing) =>
        WithMarkerGroupDependency(
            ModObjectOperations.WithModObjectDependency(
                Editable,
                WithIdDependencies(value, resolved, existing),
                target
            ),
            resolved,
            existing
        );

    JObject? WithIdDependencies(JObject? value, object resolved, JObject? existing)
    {
        if (value == null || !scene.SupportsMarkerId)
            return value;
        ObjectState state;
        try
        {
            state = PatchEngine.Parse(value).State;
        }
        catch (InvalidOperationException)
        {
            return value;
        }
        var settings = state.Active.HasValue || state.Marker != null || state.Following != null;
        if (!settings && scene.RewritesRegistration(resolved, state))
            staleCaches.Add(resolved);
        var needs = state.MarkerId == null && (settings || staleCaches.Contains(resolved));
        var underlying = engine.Underlying(resolved)?.MarkerId;
        if (underlying == null)
            return value;
        var needed = new List<string>();
        foreach (var (key, item) in Editable.Variants)
        {
            if (ReferenceEquals(item, existing) || item[ReplacementMarkerIds.Member] == null)
                continue;
            try
            {
                var other = engine.ResolveUnique(PatchEngine.ParseTarget(item["target"] as JObject));
                if (!ReferenceEquals(other, resolved) && engine.Underlying(other)?.MarkerId == underlying)
                    needed.Add(key);
            }
            catch (InvalidOperationException) { }
        }
        return needs ? UpdateDependencies(value, needed) : UpdateDependencies(value, null, needed);
    }

    static bool HasFixedPlacement(JObject? item) =>
        item?["placement"] is JObject placement
        && placement["mode"]?.Type == JTokenType.String
        && (string?)placement["mode"] == "fixed";

    JObject? WithMarkerGroupDependency(JObject? value, object target, JObject? existing)
    {
        if (value == null || (!HasFixedPlacement(value) && !HasFixedPlacement(existing)))
            return value;
        var group = scene.MarkerGroup(target);
        if (group == null)
            return value;
        var key = existing == null ? null : ScenePatchFile.Key(existing);
        foreach (
            var groupKey in Editable
                .Variants.Where(held => held.Item["placement"] != null && IsAt(held.Item, group))
                .Select(held => held.Key)
                .Distinct(StringComparer.Ordinal)
                .ToArray()
        )
        {
            if (key == null || !OrdersAfter(groupKey, key))
                value = WithDependency(value, groupKey, HasFixedPlacement(value));
        }
        return value;
    }

    bool OrdersAfter(string key, string prerequisite)
    {
        var pending = new Stack<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        pending.Push(key);
        while (pending.Count != 0)
        {
            var next = pending.Pop();
            if (next == prerequisite)
                return true;
            if (seen.Add(next) && (Editable.Modifications[next] as JObject)?["dependsOn"] is JArray dependencies)
                foreach (var dependency in StringItems(dependencies))
                    pending.Push(dependency);
        }
        return false;
    }

    static JObject WithDependency(JObject item, string key, bool required)
    {
        if (!(item["dependsOn"] is JArray list) || list.Any(d => d.Type != JTokenType.String))
            return item;
        var present = list.Values<string>().Contains(key, StringComparer.Ordinal);
        if (present == required)
            return item;
        var changed = PreservingJson.Copy(item);
        var dependencies = list.Values<string>();
        changed["dependsOn"] = new JArray(
            required
                ? dependencies.Append(key).OrderBy(d => d, StringComparer.Ordinal)
                : dependencies.Where(d => d != key)
        );
        return changed;
    }

    IEnumerable<(string Key, JObject Value)> DependentsToWrite(
        TargetIdentity identity,
        object target,
        string key,
        ObjectVariants current,
        ObjectVariants next,
        IReadOnlyList<RecordedEntry>? recorded
    ) =>
        recorded == null
            ? MarkerGroupDependents(identity, target, key, current, next)
            : RecordedDependentsToWrite(key, next.Any, recorded, () =>
                MarkerGroupDependents(identity, target, key, current, next)
            );

    IEnumerable<(string Key, JObject Value)> RecordedDependentsToWrite(
        string key,
        bool stays,
        IReadOnlyList<RecordedEntry> recorded,
        Func<IEnumerable<(string Key, JObject Value)>> markerGroupDependents
    )
    {
        var superseded = new HashSet<string>(
            recorded.Where(entry => entry.Generation != imports.KeyGeneration(entry.Key)).Select(entry => entry.Key),
            StringComparer.Ordinal
        );
        var exact = recorded.Where(entry => !superseded.Contains(entry.Key)).Select(entry => (entry.Key, entry.Value));
        if (superseded.Count == 0)
            return exact;
        if (stays)
            return exact.Concat(markerGroupDependents().Where(entry => superseded.Contains(entry.Key)));
        var released = new List<(string Key, JObject Value)>();
        foreach (var entry in recorded)
        {
            if (!superseded.Contains(entry.Key) || Editable.Modifications[entry.Key] is not JObject imported)
                continue;
            var next = WithDependency(imported, key, required: false);
            if (!ReferenceEquals(next, imported))
                released.Add((entry.Key, next));
        }
        return exact.Concat(released);
    }

    List<(string Key, JObject Value)> MarkerGroupDependents(
        TargetIdentity identity,
        object group,
        string key,
        ObjectVariants current,
        ObjectVariants next
    )
    {
        static bool Places(ObjectVariants held) => held.Values.Any(item => item["placement"] != null);
        var changed = new List<(string, JObject)>();
        var placed = Places(next);
        if (identity.Structure != SceneObjects.Structure || placed == Places(current))
            return changed;
        foreach (var (markerKey, item) in Editable.Variants.Where(held => HasFixedPlacement(held.Item)))
        {
            if (markerKey == key)
                continue;
            if (
                placed
                && next.Shown?["dependsOn"] is JArray dependencies
                && StringItems(dependencies).Any(d => OrdersAfter(d, markerKey))
            )
                continue;
            object target;
            try
            {
                target = engine.ResolveUnique(PatchEngine.Parse(item).Identity);
            }
            catch (InvalidOperationException)
            {
                continue;
            }
            if (!ReferenceEquals(scene.MarkerGroup(target), group))
                continue;
            var ordered = WithDependency(item, key, placed);
            if (!ReferenceEquals(ordered, item))
                changed.Add((markerKey, ordered));
        }
        return changed;
    }

    internal static void Fail(Outcome outcome, Exception e)
    {
#if SCENE_PATCHER_FAULTS
        FaultInjection.EndAttempt();
#endif
        outcome.Problem = PatcherLog.Cause(e);
        var attempt = e as AttemptFailure;
        outcome.Failure = attempt?.Kind ?? FailureKind.Refused;
        outcome.RefusalKind = RefusalKindException.Of(e);
        if (attempt != null)
        {
            outcome.Remaining = attempt.Remaining;
            outcome.WasGuarded = attempt.WasGuarded;
            outcome.Reason = attempt.Reason;
        }
    }

    public bool CleanupUnverified(TargetIdentity target) => engine.UnverifiedCleanup(target) != null;

    public bool CleanupNeedsReload(TargetIdentity target) => engine.CleanupNeedsReload(target);

    public IReadOnlyList<string> RemainingState(TargetIdentity target) =>
        engine.UnverifiedCleanup(target) ?? Array.Empty<string>();

    public Outcome? GuardOutcome(TargetIdentity target)
    {
        var guard = engine.GuardFor(target, "Cleanup is unverified");
        if (guard == null)
            return null;
        var outcome = new Outcome();
        Fail(outcome, guard);
        return outcome;
    }

    static bool StoresActivity(bool active, bool? withoutThisMod, bool overridesEdit, bool takingOver) =>
        withoutThisMod != active || overridesEdit && (takingOver || !active);

    static JObject? Normalised(
        JObject? existing,
        JObject? value,
        ObjectState? under,
        ObjectState? underlyingMods,
        EditorToolsEdit? overridden = null,
        bool takingOver = false
    )
    {
        if (value == null || under == null)
            return value;
        ObjectState state;
        try
        {
            state = PatchEngine.Parse(value).State;
        }
        catch (InvalidOperationException)
        {
            return value;
        }
        var result = (JObject)value.DeepClone();
        bool Changed(JToken? was, JToken? now) => now != null && !PreservingJson.SameValue(was, now);
        if (
            Changed(existing?["active"], value["active"])
            && state.Active is { } active
            && !StoresActivity(active, under.Active, overridden?.Active != null, takingOver)
        )
            result.Remove("active");
        if (
            Changed(existing?[ReplacementMarkerIds.Member], value[ReplacementMarkerIds.Member])
            && state.MarkerId != null
            && under.MarkerId == state.MarkerId
        )
            result.Remove(ReplacementMarkerIds.Member);
        if (
            overridden == null
            && value[ModObjects.SourceMember] == null
            && Changed(existing?["placement"], value["placement"])
            && (
                under.Placement?.Following is { } followed
                    ? state.Following is { } following && SameFollowing(following, followed)
                    : state.Placement != null && SamePlacement(state.Placement, under.Placement)
            )
        )
            result.Remove("placement");
        if (
            Changed(existing?[CrossingPadScene.LengthMember], value[CrossingPadScene.LengthMember])
            && state.PadLength != null
            && state.PadLength == under.PadLength
        )
            result.Remove(CrossingPadScene.LengthMember);
        void DropRelationship(string relation, bool matchesUnderlying)
        {
            if (
                !matchesUnderlying
                || result["relationships"] is not JObject relationships
                || !Changed(existing?["relationships"]?[relation], relationships[relation])
            )
                return;
            relationships.Remove(relation);
            if (!relationships.HasValues)
                result.Remove("relationships");
        }
        DropRelationship("trackMarker", under.Marker != null && MarkerBinding.Same(state.Marker, under.Marker));
        var starter = result["starterPlacement"] as JObject;
        if (
            starter != null
            && Changed(existing?["starterPlacement"]?["track"], starter["track"])
            && state.Starter?.Track != null
            && under.Starter?.Track != null
            && MarkerBinding.Same(state.Starter.Track, under.Starter.Track)
        )
            starter.Remove("track");
        if (
            starter != null
            && Changed(existing?["starterPlacement"]?["wreck"], starter["wreck"])
            && state.Starter?.Wreck != null
            && under.Starter?.Wreck == state.Starter.Wreck
        )
            starter.Remove("wreck");
        if (starter != null && !starter.Properties().Any(p => p.Name != "setup"))
            result.Remove("starterPlacement");
        DropRelationship(
            "constructionSegments",
            under.Segments != null && ConstructionSegments.Same(state.Segments, under.Segments)
        );
        DropRelationship(
            CrossingBellChoice.Member,
            underlyingMods?.CrossingBell != null && state.CrossingBell == under.CrossingBell
        );
        DropRelationship(
            MilestoneLink.Member,
            underlyingMods?.Link != null && MilestoneLink.Same(state.Link, underlyingMods.Link)
        );
        if (
            result["relationships"] is JObject linked
            && linked["crossingCoverage"] is JObject coverage
            && coverage["circuits"] is JObject circuits
            && state.Coverage != null
            && under.Coverage != null
        )
        {
            foreach (var circuit in circuits.Properties().ToList())
            {
                var was = existing?["relationships"]?["crossingCoverage"]?["circuits"]?[circuit.Name];
                var key = CircuitKey.Native(circuit.Name);
                if (
                    Changed(was, circuit.Value)
                    && (
                        underlyingMods?.Coverage?[key] != null
                            && CircuitCoverage.Same(state.Coverage[key], under.Coverage[key])
                        || !PreservingJson.SameValue((was as JObject)?["detach"], true)
                            && CircuitCoverage.CoversNativeTrack(state.Coverage[key], under.Coverage[key])
                    )
                )
                    circuit.Remove();
            }
            if (!circuits.HasValues)
                coverage.Remove("circuits");
            if (!coverage.HasValues)
                linked.Remove("crossingCoverage");
            if (!linked.HasValues)
                result.Remove("relationships");
        }
        if (PreservingJson.SameModification(result, value))
            return value;
        return Empty(result) ? null : result;
    }

    static bool SameFollowing(FollowingPlacement a, FollowingPlacement b) =>
        FollowAnchor.Same(a.Anchor, b.Anchor)
        && SamePosition(a.Offset, b.Offset)
        && SameRotation(a.Rotation, b.Rotation);

    static bool SamePlacement(Placement? a, Placement? b)
    {
        if (a == null || b == null)
            return false;
        return (!a.SeparatePart.HasValue || a.SeparatePart == b.SeparatePart)
            && SamePosition(a.Position, b.Position)
            && SameRotation(a.Rotation, b.Rotation);
    }

    public static bool SamePosition(IReadOnlyList<double> a, IReadOnlyList<double>? b) =>
        PlacementMath.Near(a, b, .0005);

    public static bool SameRotation(IReadOnlyList<double>? a, IReadOnlyList<double>? b)
    {
        if (a == null || b == null || a.Count != 4 || b.Count != 4)
            return false;
        double dot = 0,
            la = 0,
            lb = 0;
        for (var i = 0; i < 4; i++)
        {
            dot += a[i] * b[i];
            la += a[i] * a[i];
            lb += b[i] * b[i];
        }
        return la > 0 && lb > 0 && Math.Abs(dot) / Math.Sqrt(la * lb) >= 1 - 1e-8;
    }

    readonly struct RecordedEntry(string key, JObject value, int generation)
    {
        internal string Key => key;
        internal JObject Value => value;
        internal int Generation => generation;
    }

    sealed class BeforeCommit(
        ObjectVariants state,
        ObjectVariants after,
        IReadOnlyList<RecordedEntry> dependents,
        ObjectState? offTrack = null
    )
    {
        internal ObjectVariants State => state;
        internal ObjectVariants After => after;
        internal IReadOnlyList<RecordedEntry> Dependents => dependents;
        internal ObjectState? OffTrack => offTrack;
    }

    void ReplayEffect(StepEffect step, string slot, BeforeCommit before, int generation, int keyGeneration)
    {
        if (before.State.Any || !StepIsCurrent(slot, generation, keyGeneration) || scenePatchFile?.Of(slot).Any != true)
            return;
        step.Removed.Add(slot);
        foreach (
            var (key, written) in RecordedDependentsToWrite(
                slot,
                false,
                before.Dependents,
                Enumerable.Empty<(string Key, JObject Value)>
            )
        )
            step.Written.Add((key, written));
    }

    void Replay(string name, string slot, TargetIdentity target, BeforeCommit before, int generation, int keyGeneration)
    {
        if (!StepIsCurrent(slot, generation, keyGeneration))
        {
            RegisterPatchAction(
                () => Replay(name, slot, target, before, generation, keyGeneration),
                name,
                step => ReplayEffect(step, slot, before, generation, keyGeneration)
            );
            NotifyHistory(DiscardedStep, StatusTone.Plain);
            return;
        }
        var file = Editable;
        var held = file.Of(slot).ShowingAs(before.After);
        var value = before.State.Shown;
        var current = file.Modifications[slot] as JObject;
        var currentRefused = current != null && NotAppliedOf(slot) != null;
        var sceneHoldsNothing = current == null || currentRefused;
        var inverse = new BeforeCommit(held, before.State, Array.Empty<RecordedEntry>());
        try
        {
            contentRefusal = null;
            var resolved = engine.ResolveUnique(target);
            if (engine.IsUnsafe(resolved))
                throw new InvalidOperationException("Cleanup for this object couldn't be verified");
            var replaced = Commit(target, resolved, null, slot, current, before.State, before: before);
            inverse = new BeforeCommit(held, before.State, replaced.Dependents, replaced.OffTrack);
            NotifyReplayed(target);
        }
        catch (Exception) when (value != null && contentRefusal != null && sceneHoldsNothing)
        {
            file.Hold(before.State);
            Refuse(slot, value, contentRefusal);
            NotifyReplayed(target);
            NotifyHistory(
                "Modification "
                    + slot
                    + " is back in the scene patch file but is not applied: "
                    + ScenePatchFile.WithoutFinalPeriod(contentRefusal.Reason)
                    + ".",
                StatusTone.Bad
            );
        }
        catch (Exception e)
        {
            uncertain = true;
            IncompleteOperation =
                name
                + " couldn't be reversed or reapplied: "
                + ScenePatchFile.WithoutFinalPeriod(PatcherLog.Reason(e) ?? "")
                + ". The scene patch file keeps the state shown. "
                + WindowGuidance.SaveStillAvailable;
        }
        RegisterPatchAction(
            () => Replay(name, slot, target, inverse, generation, keyGeneration),
            name,
            step => ReplayEffect(step, slot, inverse, generation, keyGeneration)
        );
    }

    NotAppliedModification? contentRefusal;
    readonly Dictionary<string, KeyValuePair<JObject, NotAppliedModification>> refusedEntries = new Dictionary<
        string,
        KeyValuePair<JObject, NotAppliedModification>
    >(StringComparer.Ordinal);

    void Refuse(string key, JObject? entry, string reason) =>
        Refuse(key, entry, new NotAppliedModification(FailureKind.Refused, reason));

    void Refuse(string key, JObject? entry, NotAppliedModification refusal)
    {
        if (entry != null)
            refusedEntries[key] = new KeyValuePair<JObject, NotAppliedModification>(
                (JObject)entry.DeepClone(),
                refusal
            );
    }

    void RemoveRefusal(string key) => refusedEntries.Remove(key);

    JObject? applied;
    readonly HashSet<string> superseded = new HashSet<string>(StringComparer.Ordinal);

    void ResetApplied(JObject? modifications)
    {
        applied = modifications == null ? null : (JObject)modifications.DeepClone();
        refusedEntries.Clear();
        superseded.Clear();
    }

    void Reapplied(string? key)
    {
        if (key == null)
            return;
        refusedEntries.Remove(key);
        superseded.Add(key);
        if (engine.StandingModObject(scenePatchFileKey, key) is { } standing)
            engine.SetStandsAs(standing, null);
    }

    NotAppliedModification? NotAppliedOf(string? key)
    {
        if (key == null)
            return null;
        var failure = engine.Failure(scenePatchFileKey, key);
        if (failure == null && !refusedEntries.ContainsKey(key))
            return null;
        if (!(scenePatchFile?.Modifications[key] is JObject now))
            return null;
        if (refusedEntries.TryGetValue(key, out var refused) && PreservingJson.SameModification(now, refused.Key))
            return refused.Value;
        if (
            superseded.Contains(key)
            || !(applied?[key] is JObject loaded)
            || !PreservingJson.SameModification(now, loaded)
        )
            return null;
        return failure is { Applied: false, Error: { } reason } && FailureLabels.ShowsAsNotApplied(failure.Failure)
            ? new NotAppliedModification(failure.Failure, reason)
            : null;
    }

    Outcome[] padFaults = Array.Empty<Outcome>();
    ModFeatureProblems? modFeatureProblems;

    public void UseModFeatures(ModFeatureCatalogue catalogue) =>
        (modFeatureProblems, Milestones.Catalogue) = (
            new ModFeatureProblems(engine, scenePatchFileKey, catalogue),
            catalogue
        );

    IEnumerable<InspectionProblem> ModFeatureProblemsOf(
        Func<ModFeatureProblems, ScenePatchFile, IEnumerable<InspectionProblem>> read
    ) =>
        Blocked == null && modFeatureProblems is { } problems && scenePatchFile is { } file
            ? read(problems, file)
            : Array.Empty<InspectionProblem>();

    public IReadOnlyList<InspectionProblem> Problems(SceneObservation entry, TargetIdentity? group = null)
    {
        var inFiles = ProblemsAt(entry.Identity);
        if (group != null)
            inFiles.AddRange(ProblemsAt(group));
        inFiles.RemoveAll(problem => !entry.Enabled && !problem.ReadsWhenDisabled);
        if (inFiles.Count == 0)
            return entry.ProblemDetails;
        var offTrack = entry.ProblemDetails.Any(problem =>
            problem.Kind is InspectionProblemKind.MarkerBinding or InspectionProblemKind.MarkerDistance
        );
        return entry
            .ProblemDetails.Concat(
                inFiles.Where(problem => !offTrack || problem.Kind != InspectionProblemKind.PadGeometry)
            )
            .ToArray();
    }

    List<InspectionProblem> ProblemsAt(TargetIdentity target) =>
        ProblemsOf(EntriesAt(target).Where(item => Targets(item, target)), found =>
                TargetIdentity.SameTarget(found, target)
            )
            .Concat(ModFeatureProblemsOf((problems, file) => problems.At(file, target)))
            .ToList();

    public string ProblemStamp() =>
        String.Join(
            "\n",
            ProblemsOf(scenePatchFile == null ? Array.Empty<JObject>() : scenePatchFile.Items, _ => true)
                .Concat(ModFeatureProblemsOf((problems, file) => problems.All(file)))
                .Select(problem => problem.Text)
                .Concat(MilestoneProblemTexts())
        );

    string[] MilestoneProblemTexts()
    {
        try
        {
            return Milestones.Problems().Select(problem => problem.Text).ToArray();
        }
        catch (Exception e)
        {
            return new[] { PatcherLog.Reason(e, useBaseException: true) };
        }
    }

    bool PlacesInstead(JObject item, TargetIdentity identity) =>
        item["placement"] != null
        && item["target"] is JObject target
        && TargetIdentity.SameObject(target, identity)
        && NotAppliedOf(ScenePatchFile.Key(item)) == null;

    bool PreviewedByEditorTools(TargetIdentity target) =>
        engine.EditorTools is { HasPreview: true } tools && Resolve(target) is { } resolved && tools.Previews(resolved);

    bool Replaced(PatchEngine.Modification follower)
    {
        if (IsPlacedByEditorTools(follower.Identity))
            return true;
        if (EntriesAt(follower.Identity).Count < 2)
            return false;
        try
        {
            PatchEngine.EffectiveModifications? edited = null;
            return AppliedAt(follower.Identity, engine.ResolveUnique(follower.Identity), ref edited)
                    .LastOrDefault(own => own.State.HasPlacement)
                    is { } placing
                && placing.Id != follower.Id;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    List<InspectionProblem> ProblemsOf(IEnumerable<JObject> items, Func<TargetIdentity?, bool> at)
    {
        var found = new List<InspectionProblem>();
        void Add(InspectionProblemKind kind, string text, PatchSource? supplier = null) =>
            found.Add(
                new InspectionProblem(text, kind, readsWhenDisabled: kind != InspectionProblemKind.PadGeometry)
                {
                    Supplier = supplier,
                }
            );
        string? Lost(FollowingPlacement? following) => following == null ? null : engine.FollowProblem(following);
        var own = Blocked == null ? items : Array.Empty<JObject>();
        foreach (var item in own)
        {
            if (NotAppliedOf(ScenePatchFile.Key(item)) is { } failure)
                Add(
                    InspectionProblemKind.Modification,
                    FailureLabels.Of(failure.Kind) + ". " + ScenePatchFile.WithoutFinalPeriod(failure.Reason) + "."
                );
            else if (RecordsFollowingPlacement(item))
            {
                PatchEngine.Modification parsed;
                try
                {
                    parsed = PatchEngine.Parse(item);
                }
                catch (InvalidOperationException)
                {
                    continue;
                }
                if (Lost(parsed.State.Following) is { } reason && !Replaced(parsed))
                    Add(InspectionProblemKind.FollowAnchor, "This mod's placement can't follow its track: " + reason);
            }
        }
        foreach (var follower in engine.UnderlyingFollowers)
        {
            var identity = follower.Modification.Identity;
            if (
                at(identity)
                && Lost(follower.Modification.State.Following) is { } reason
                && !own.Any(item => PlacesInstead(item, identity))
            )
                Add(
                    InspectionProblemKind.FollowAnchor,
                    "The placement from " + follower.Supplier.DisplayName + " can't follow its track: " + reason,
                    follower.Supplier
                );
        }
        foreach (var pad in padFaults)
            if (at(pad.Target))
                Add(
                    InspectionProblemKind.PadGeometry,
                    "The crossing pad"
                        + (pad.Supplier == null ? "" : " that " + pad.Supplier.DisplayName + " changes")
                        + " can't be rebuilt at its bound track location: "
                        + pad.Error,
                    pad.Supplier
                );
        return found;
    }

    public NotAppliedModification? NotApplied(TargetIdentity target)
    {
        if (scenePatchFile == null || target == null)
            return null;
        NotAppliedModification? found = null;
        var count = 0;
        foreach (var item in scenePatchFile.Items)
        {
            if (!Targets(item, target))
                continue;
            count++;
            found = NotAppliedOf(ScenePatchFile.Key(item));
        }
        return count == 1 ? found : null;
    }

    public string? Refusal(TargetIdentity target)
    {
        var failure = NotApplied(target);
        return failure?.Kind == FailureKind.Refused ? failure.Reason : null;
    }

    internal static bool Targets(JObject item, TargetIdentity target) =>
        TargetIdentity.SameTarget(PatchEngine.TryParseTarget(item["target"] as JObject), target);

    internal static void ApplyAndVerify(
        PatchEngine engine,
        object target,
        ObjectState desired,
        Action<object, ObjectState>? apply = null,
        bool tripFault = false,
        string failureMessage = "The object's state after the change doesn't match the requested state"
    )
    {
        if (apply != null)
            apply(target, desired);
        else
            engine.Scene.Apply(target, desired);
#if SCENE_PATCHER_FAULTS
        if (tripFault)
            FaultInjection.TripAfterMutation();
#endif
        if (!ObjectState.Same(engine.Scene.Read(target), desired))
            throw new InvalidOperationException(failureMessage);
        engine.RecordPlaced(target, desired);
    }

    internal static bool RestorePrior(SceneTargetHandler scene, object target, ObjectState prior, object? snapshot)
    {
        try
        {
            scene.Apply(target, prior);
        }
        catch (Exception a)
        {
            if (snapshot == null)
                throw;
            PatcherLog.Unexpected("writing the prior state back", a);
            bool restored;
            try
            {
                restored = scene.Restore(target, snapshot);
            }
            catch (Exception r)
            {
                PatcherLog.Unexpected("restoring the captured state", r);
                throw a;
            }
            if (!restored)
                throw;
        }
        return ObjectState.Same(scene.Read(target), prior);
    }

    internal static bool TryRestoreAndDescribe(
        PatchEngine engine,
        SceneTargetHandler scene,
        object target,
        ObjectState? prior,
        Func<bool> restore,
        out IReadOnlyList<string>? left,
        bool tripFault = false
    )
    {
        var restored = false;
        Exception? restoreError = null;
        try
        {
#if SCENE_PATCHER_FAULTS
            if (tripFault)
                FaultInjection.TripRestoration();
#endif
            restored = restore();
        }
        catch (Exception r)
        {
            restoreError = r;
            PatcherLog.Unexpected("restoring an object after a failed edit", r);
        }
        if (restored)
        {
            left = null;
            return true;
        }
        left = PatchFiles.RemainingState.Describe(
            prior,
            () => scene.Read(target),
            restoreError == null ? null : PatcherLog.Reason(restoreError) ?? ""
        );
        engine.SetUnsafe(target, true, left);
        return false;
    }

    BeforeCommit Commit(
        TargetIdentity identity,
        object target,
        InspectedTarget? inspected,
        string key,
        JObject? current,
        ObjectVariants next,
        Action? validateBeforeMutation = null,
        BeforeCommit? before = null,
        ICollection<string>? removedTogether = null
    )
    {
        var file = Editable;
        var held = file.Of(key);
        var value = next.Shown;
        CheckMarkerIdDeclarations(held, value);
        var mapContext = scene.MapIds.ToArray();
        var prior = scene.Read(target);
        engine.Underlying(target);
        var markerDependents = new List<(string Key, JObject Value)>();
        var priorDependents = new List<RecordedEntry>();
        foreach (var dependent in DependentsToWrite(identity, target, key, held, next, before?.Dependents))
        {
            if (file.Of(dependent.Key).Like(dependent.Value) is not { } unchanged)
                continue;
            markerDependents.Add(dependent);
            priorDependents.Add(new RecordedEntry(dependent.Key, unchanged, imports.KeyGeneration(dependent.Key)));
        }
        if (held.Any && !next.Any)
        {
            var remaining = RemainingDependents(key, removedTogether ?? Array.Empty<string>(), markerDependents);
            if (remaining.Count != 0)
                throw new InvalidOperationException(DependentRefusal(new[] { (key, remaining) }));
        }
        var offTrack = current != null && NotAppliedOf(key) == null && IsOffTrack(target, key, current) ? prior : null;
        file.Hold(next);
        var mutating = false;
        var contentChecked = false;
        object? snapshot = null;
        contentRefusal = null;
        try
        {
            var restored = value != null && IsOffTrack(target, key, value) ? before?.OffTrack : null;
            var desired = restored ?? engine.Desired(EffectiveAt(identity, target), target, prior.Placement);
            if (value != null)
            {
                var modification = PatchEngine.Parse(value, scenePatchFileKey, key);
                engine.CheckModificationPlacement(target, modification);
                if (restored == null)
                    CheckPlannedRelationships(target, engine.WithoutLostTrack(target, modification.State, prior));
            }
            CheckEffectiveCoverage(engine, target, desired.Coverage);
            contentChecked = true;
            engine.GuardMutation(identity, target, mapContext, inspected, desired.MarkerId);
            validateBeforeMutation?.Invoke();
            if (validateBeforeMutation != null)
                engine.GuardMutation(identity, target, mapContext, inspected, desired.MarkerId);
            try
            {
                snapshot = scene.Capture(target);
            }
            catch (Exception c)
            {
                PatcherLog.Unexpected("capturing the object before an edit", c);
            }
            mutating = true;
            ApplyAndVerify(engine, target, desired, tripFault: true);
            BindPads(target, current, value);
            NameModObject(target, value);
            foreach (var dependent in markerDependents)
                file.Rewrite(dependent.Key, dependent.Value);
        }
        catch (Exception e)
        {
            file.Hold(held);
            if (mutating)
                PatcherLog.Unexpected("editing " + identity.Path, e);
            if (mutating)
                try
                {
                    NameModObject(target, current);
                }
                catch (Exception naming)
                {
                    PatcherLog.Debug(
                        "Restoring the mod object name of "
                            + identity.Path
                            + " failed: "
                            + PatcherLog.Reason(naming, useBaseException: true)
                    );
                }
            if (!mutating && !contentChecked)
                contentRefusal = new NotAppliedModification(FailureKind.Refused, PatcherLog.Reason(e) ?? "");
            if (!mutating)
                throw;
            if (
                !TryRestoreAndDescribe(
                    engine,
                    scene,
                    target,
                    prior,
                    () =>
                    {
                        var restored = RestorePrior(scene, target, prior, snapshot);
                        BindPads(target, value, current);
                        return restored;
                    },
                    out var left,
                    tripFault: true
                )
            )
                throw new AttemptFailure(
                    FailureKind.IncompleteCleanup,
                    "The edit failed. Cleanup couldn't be verified. Reason: ",
                    e,
                    left
                );
            if (engine.AwaitOutput(target))
                throw new AttemptFailure(
                    FailureKind.AwaitingOutput,
                    "The edit failed and the object is back as it was. The game is still updating the output affected by this edit. Wait for Scene Patcher to verify it before editing again. Reason: ",
                    e
                );
            throw new AttemptFailure(
                FailureKind.Restored,
                "The edit failed. The object is back as it was. Reason: ",
                e
            );
        }
        Reapplied(key);
        if (removedTogether == null)
            KeepEditorToolsParts();
        padFaults = padFaults.Where(fault => !ReferenceEquals(fault.ResolvedTarget, target)).ToArray();
        return new BeforeCommit(held, file.Of(key), priorDependents, offTrack);
    }

    void BindPads(object crossing, JObject? before, JObject? now)
    {
        if (
            now?[ModObjects.PartTrackLocationsMember] is not { } tracks
            || PreservingJson.SameValue(before?[ModObjects.PartTrackLocationsMember], tracks)
            || PatchEngine.Parse(now).PartTrackLocations is not { } locations
        )
            return;
        foreach (var (pad, identity, index) in engine.PadsOf(crossing))
        {
            engine.GuardMutation(identity, pad, scene.MapIds.ToArray(), null);
            engine.BuiltOnTrack(pad, locations[index]);
            ApplyAndVerify(engine, pad, engine.Desired(EffectiveAt(identity, pad), pad));
        }
    }

    void CheckPlannedRelationships(object target, ObjectState state)
    {
        Planned(() =>
        {
            engine.CheckRelationships(target, state);
            return true;
        });
    }

    T Planned<T>(Func<T> read)
    {
        engine.Plan(Editable.Modifications, scenePatchFileKey);
        try
        {
            return read();
        }
        finally
        {
            engine.Unplan();
        }
    }

    bool IsOffTrack(object target, string key, JObject entry)
    {
        PatchEngine.Modification modification;
        try
        {
            modification = PatchEngine.Parse(entry, scenePatchFileKey, key);
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        return Planned(() => engine.LostSettings(target, modification.State)) != PatchEngine.TrackSettings.None;
    }

    public Outcome Recheck(TargetIdentity target, InspectedTarget? inspected = null)
    {
        var outcome = new Outcome();
        try
        {
            var file = Editable;
            var resolved = engine.ResolveUnique(target);
            if (engine.CleanupNeedsReload(resolved))
                throw new RefusalKindException(
                    RefusalKind.ReloadRequired,
                    ModObjects.UnfinishedRemoval + " " + WindowGuidance.ReloadMapEditorBeforeEditing
                );
            inspected?.Validate(scene, target, resolved);
            outcome.ResolvedTarget = resolved;
            RefuseManaged(target, resolved);
            var mapContext = scene.MapIds.ToArray();
            scene.Preflight(resolved);
            foreach (var item in Own(resolved))
            {
                PatchEngine.Modification modification;
                try
                {
                    modification = PatchEngine.Parse(item, scenePatchFileKey, ScenePatchFile.Key(item));
                }
                catch (InvalidOperationException)
                {
                    continue;
                }
                engine.CheckModificationPlacement(resolved, modification);
            }
            var effective = engine.EffectiveFor(file.Modifications, resolved, scenePatchFileKey);
            var desired = engine.Desired(effective, resolved);
            foreach (var own in effective)
                engine.CheckLoaded(resolved, engine.Evaluate(own.State.LeavingActivity()));
            if (!ObjectState.Same(scene.Read(resolved), desired))
            {
                engine.GuardMutation(target, resolved, mapContext, inspected);
                try
                {
                    ApplyAndVerify(engine, resolved, desired);
                }
                catch (Exception e)
                {
                    var left = PatchFiles.RemainingState.Describe(
                        desired,
                        () => scene.Read(resolved),
                        PatcherLog.Reason(e) ?? ""
                    );
                    engine.SetUnsafe(resolved, true, left);
                    throw new AttemptFailure(
                        FailureKind.IncompleteCleanup,
                        "The object still does not match the scene patch file. Reason: ",
                        e,
                        left
                    );
                }
            }
            engine.SetUnsafe(resolved, false);
            var output = engine.Output(resolved);
            if (output.Error != null)
                scene.RetryOutput(resolved);
            engine.AwaitOutput(resolved);
            foreach (var own in effective)
                Reapplied(own.Id);
            KeepEditorToolsParts();
            outcome.Applied = true;
        }
        catch (Exception e)
        {
            Fail(outcome, e);
        }
        return outcome;
    }

    static bool Names(JObject? entry, string key) =>
        entry?["dependsOn"] is JArray dependencies
        && dependencies.Any(d => d.Type == JTokenType.String && (string?)d == key);

    List<string> Dependents(string key) =>
        Editable
            .Modifications.Properties()
            .Where(p => p.Name != key && Names(p.Value as JObject, key))
            .Select(p => p.Name)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToList();

    static string DependentRefusal(
        IReadOnlyList<(string Key, List<(string Key, bool Names)> Dependents)> blocked,
        bool historyStep = false
    )
    {
        static string Reasons(List<(string Key, bool Names)> dependents)
        {
            var naming = dependents.Where(d => d.Names).Select(d => d.Key).ToList();
            var targeting = dependents.Where(d => !d.Names).Select(d => d.Key).ToList();
            var reasons = new List<string>();
            if (naming.Count != 0)
                reasons.Add(String.Join(", ", naming) + (naming.Count == 1 ? " names" : " name") + " it in dependsOn");
            var target = targeting.Count == 1 ? " still targets a part of it" : " still target parts of it";
            if (targeting.Count != 0)
                reasons.Add(String.Join(", ", targeting) + target);
            return String.Join(" and ", reasons);
        }
        var clauses = blocked.Select(
            (b, i) =>
                (i == 0 ? "Modification " : "modification ")
                + b.Key
                + " can't be removed because "
                + Reasons(b.Dependents)
        );
        var count = blocked.SelectMany(b => b.Dependents).Select(d => d.Key).Distinct(StringComparer.Ordinal).Count();
        var guidance =
            historyStep ? (count == 1 ? WindowGuidance.ImportDependentFirst : WindowGuidance.ImportDependentsFirst)
            : count == 1 ? WindowGuidance.ChangeDependentFirst
            : WindowGuidance.ChangeDependentsFirst;
        return String.Join(", and ", clauses) + ". " + guidance + (historyStep ? " Nothing was changed" : "");
    }

    List<(string Key, bool Names)> RemainingDependents(
        string key,
        ICollection<string> removed,
        IReadOnlyList<(string Key, JObject Value)>? written = null
    )
    {
        var file = Editable;
        var below =
            file.Modifications[key] is JObject entry
            && entry[ModObjects.SourceMember] != null
            && entry["target"] is JObject target
            && target["path"] is JValue { Value: string path }
                ? ModObjectOperations.ModObjectChildKeys(file, key, path)
                : new List<string>();
        JObject Next(ObjectVariants held, JObject item) =>
            written?.LastOrDefault(next => next.Key == held.Key && ReferenceEquals(held.Like(next.Value), item)).Value
            ?? item;
        return file
            .Objects.Where(held => held.Key != key && !removed.Contains(held.Key))
            .Select(held => (held.Key, Names: held.Values.Any(item => Names(Next(held, item), key))))
            .Where(d => d.Names || below.Contains(d.Key))
            .OrderBy(d => d.Key, StringComparer.Ordinal)
            .ToList();
    }

    string? RemovalRefusal(
        HashSet<string> removed,
        IReadOnlyList<(string Key, JObject Value)>? written = null,
        bool historyStep = false
    )
    {
        var blocked = removed
            .OrderBy(k => k, StringComparer.Ordinal)
            .Select(key => (Key: key, Dependents: RemainingDependents(key, removed, written)))
            .Where(b => b.Dependents.Count != 0)
            .ToList();
        return blocked.Count == 0 ? null : DependentRefusal(blocked, historyStep);
    }

    public string? SeveralModificationsBlock(TargetIdentity target) =>
        scenePatchFile != null
        && Blocked == null
        && KeepingTargets(() => OwnAt(target, engine.ResolveUnique(target)).Count > 1)
            ? SeveralModifications
            : null;

    List<JObject> OwnAt(TargetIdentity identity, object target) =>
        EntriesAt(identity).Where(item => IsAt(item, target)).ToList();

    List<JObject> Own(object target)
    {
        var own = new List<JObject>();
        foreach (var item in Editable.Items)
            if (IsAt(item, target))
                own.Add(item);
        return own;
    }

    bool IsAt(JObject item, object target)
    {
        try
        {
            return ReferenceEquals(engine.ResolveUnique(PatchEngine.ParseTarget(item["target"] as JObject)), target);
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    string NewId(TargetIdentity target, string prefix = "place-")
    {
        var name = new string(
            target
                .Path.Substring(target.Path.LastIndexOf('/') + 1)
                .ToLowerInvariant()
                .Select(c => Char.IsLetterOrDigit(c) ? c : '-')
                .ToArray()
        ).Trim('-');
        var stem =
            name.Length == 0 ? prefix + "object"
            : name.StartsWith(prefix, StringComparison.Ordinal) ? name
            : prefix + name;
        var used = new HashSet<string>(
            new[] { Editable.Modifications, Editable.Stored }.SelectMany(held => held.Properties().Select(m => m.Name)),
            StringComparer.Ordinal
        );
        if (prefix == ModObjects.KeyPrefix)
            return ModObjects.NextKey(stem, used);
        var id = stem;
        for (var n = 2; used.Contains(id); n++)
            id = stem + "-" + n;
        return id;
    }

    static JObject TargetJson(TargetIdentity target) => target.ToJson();

    public long HistoryState => identity.Current;

    public string? RefuseHistoryStep(IReadOnlyList<Action> actions)
    {
        if (scenePatchFile == null)
            return null;
        var step = new StepEffect();
        foreach (var action in actions)
            if (patchActions.TryGetValue(action, out var effect))
                effect(step);
        if (step.Removed.Count == 0 || !(RemovalRefusal(step.Removed, step.Written, historyStep: true) is { } refusal))
            return null;
        refusal = "Undo or Redo is refused. " + refusal + ".";
        NotifyHistory(refusal, StatusTone.Bad);
        return refusal;
    }

    public void BeginHistoryExecution()
    {
        historyExecuting = true;
        identity.Begin();
        nativeIdentity?.Begin();
    }

    public void EndHistoryExecution(Exception? error)
    {
        identity.End(error != null);
        nativeIdentity?.End(error != null);
        historyExecuting = false;
        if (alignNativeCleanPending && error == null && nativeIdentity != null)
            savedNativeIdentity = nativeIdentity.Current;
        alignNativeCleanPending = false;
        if (error == null)
            return;
        unrecovered =
            "Undo or Redo stopped because of an error: "
            + PatcherLog.Reason(error)
            + ". Undo history couldn't be recovered. Further edits might not be recorded. Save still writes the current changes. Reload the Map Editor to clear its unsaved status.";
        IncompleteOperation = unrecovered;
    }

    public void HistoryChanged()
    {
        identity.Observe();
        nativeIdentity?.Observe();
        if (!historyExecuting)
            OutstandingMayHaveChanged?.Invoke();
    }

    public void AlignNativeCleanHistory()
    {
        if (historyExecuting)
            alignNativeCleanPending = true;
        else if (nativeIdentity != null)
            savedNativeIdentity = nativeIdentity.Current;
    }

    bool PatchOutstanding
    {
        get
        {
            if (scenePatchFile == null)
                return false;
            if (HasPendingEmptyFileCleanup)
                return cleanup.PendingFileDeletion(ContentCount, diskText != null);
            if (cleanup.RestoreDeletedFile(ContentCount) || cleanup.KeepNewEmptyFile(ContentCount, diskText != null))
                return true;
            if (FreshStartPending || versionRecovery.AcceptedVersion)
                return true;
            if (saved == null)
                return ContentCount != 0;
            if (compared != (scenePatchFile, scenePatchFile.Version))
            {
                differs =
                    !PreservingJson.SameContent(scenePatchFile.Root, saved)
                    && !ScenePatchFile.SameContent(scenePatchFile.Serialize(), diskText);
                compared = (scenePatchFile, scenePatchFile.Version);
            }
            return differs;
        }
    }

    bool ChangedOutside(string? current)
    {
        if (saved == null || current == null)
            return saved != null || current != null;
        try
        {
            return !PreservingJson.SameContent(PreservingJson.Parse(current).Root, saved);
        }
        catch (Exception e)
            when (e is JsonException
                || e is ArgumentException
                || e is InvalidOperationException
                || e is OverflowException
            )
        {
            return true;
        }
    }

    bool MetadataOutstanding
    {
        get
        {
            if (
                HasPendingEmptyFileCleanup
                || cleanup.RestoreDeletedFile(ContentCount) && cleanup.RemovedDependency != null
            )
                return true;
            return scenePatchFile != null
                && ContentCount != 0
                && DependencyProblem == DependencyProblem.None
                && dependency.Outstanding(MinimumPatcherVersion);
        }
    }

    public IReadOnlyList<SaveItem> Outstanding(bool nativeDirty)
    {
        var result = new List<SaveItem>();
        if (
            nativeDirty
            || uncertain
            || unrecovered != null
            || (
                nativeIdentity == null
                    ? identity.Current != savedIdentity
                    : nativeIdentity.Current != savedNativeIdentity
            )
        )
            result.Add(SaveItem.MapData);
        if (PatchOutstanding)
            result.Add(SaveItem.PatchFile);
        if (MetadataOutstanding)
            result.Add(SaveItem.PatcherDependency);
        return result;
    }

    public bool IsDirty(bool nativeDirty) => Outstanding(nativeDirty).Count != 0;

    public string? ExitWarning(bool nativeDirty)
    {
        var outstanding = Outstanding(nativeDirty);
        if (outstanding.Count == 0)
            return null;
        return "Changes to the "
            + SaveItem.Sentence(outstanding)
            + " are still unsaved."
            + (IncompleteOperation == null ? "" : " " + IncompleteOperation);
    }

    public SaveCheck CheckBeforeSave()
    {
        if (scenePatchFile == null)
            return SaveCheck.Allow;
        if (Import != null)
            return SaveCheck.Refuse(ImportSaveRefusal);
        CheckFileVersion();
        if (!CanSaveForReload)
            return SaveCheck.RefuseFileVersion(SaveRefusal ?? "");
        if (FreshStartPending)
        {
            try
            {
                versionRecovery.CheckReplacement();
            }
            catch (Exception e) when (SaveFailures.Correctable(e))
            {
                var reason = PatcherLog.Reason(e) ?? "";
                return SaveCheck.Refuse(
                    reason.Length == 0 ? reason : Char.ToUpperInvariant(reason[0]) + reason.Substring(1)
                );
            }
        }
        return DependencyCheck();
    }

    SaveCheck DependencyCheck()
    {
        if (HasPendingEmptyFileCleanup)
            try
            {
                dependency.CanRemove();
                return SaveCheck.Allow;
            }
            catch (Exception e) when (SaveFailures.Correctable(e))
            {
                return SaveCheck.Refuse(EmptyFileCleanupCoordinator.DependencyNotRemoved + PatcherLog.Reason(e));
            }
        if (ContentCount == 0)
            return SaveCheck.Allow;
        try
        {
            dependency.CheckRaise(MinimumPatcherVersion);
            return SaveCheck.Allow;
        }
        catch (Exception e) when (SaveFailures.Correctable(e))
        {
            return SaveCheck.Refuse("The patcher dependency was not written: " + PatcherLog.Reason(e));
        }
    }

    public void BeginSave()
    {
        written.Clear();
        var check = CheckBeforeSave();
        if (!check.Allowed)
            throw new SaveRefusalException(check.Reason);
        if (scenePatchFile == null)
            return;
        if (HasPendingEmptyFileCleanup)
        {
            SaveEmptyFileCleanup();
            return;
        }
        cleanup.CancelIfModificationsPresent(ContentCount);
        StoreLastPlaces();
        StoreOverriddenEdits();
        if (cleanup.RestoreDeletedFile(ContentCount) && cleanup.RemovedDependency is { } removed)
        {
            if (cleanup.RestoreDependency(removed))
                written.Add(SaveItem.PatcherDependency);
        }
        if (ContentCount != 0)
        {
            try
            {
                if (dependency.Raise(MinimumPatcherVersion))
                    written.Add(SaveItem.PatcherDependency);
            }
            catch (Exception e)
            {
                throw new InvalidOperationException("The patcher dependency was not written: " + e.Message, e);
            }
            RequirePropMods(scenePatchFile);
        }
        if (!PatchOutstanding)
            return;
        try
        {
            if (FreshStartPending)
                versionRecovery.CheckReplacement();
            else
            {
                CheckFileVersion();
                if (!CanSaveForReload)
                    throw new SaveRefusalException(SaveRefusal ?? "");
            }
            var text = scenePatchFile.Serialize();
            storage.WriteScenePatchFile(text);
            AdoptSavedText(text);
            versionRecovery.ClearAfterSave();
            written.Add(SaveItem.PatchFile);
            cleanup.ResetAfterSave();
        }
        catch (Exception e)
        {
            throw new InvalidOperationException("The scene patch file was not written: " + e.Message, e);
        }
        CheckFileVersion();
    }

    void RequirePropMods(ScenePatchFile file)
    {
        var required = new HashSet<(string Id, string Version)>();
        var raised = false;
        foreach (var entry in file.Entries.Where(entry => entry.HasLink))
            try
            {
                if (engine.NativeObjects?.PropModOf(entry.Name) is { } mod && required.Add(mod))
                    raised |= dependency.RaiseMod(mod.Id, mod.Version);
            }
            catch (Exception e)
            {
                PatcherLog.Warning(
                    "Save couldn't record the mod that supplies the linked Prop "
                        + entry.Name
                        + " as a required mod in Info.json",
                    e
                );
            }
        if (raised)
            written.Add(SaveItem.ModDependencies);
    }

    void StoreLastPlaces(HashSet<string>? keys = null)
    {
        if (scenePatchFile is not { } file || Blocked != null)
            return;
        foreach (var item in file.Items.Where(RecordsFollowingPlacement).ToList())
            try
            {
                var key = ScenePatchFile.Key(item);
                if (keys?.Contains(key) == false)
                    continue;
                var parsed = PatchEngine.Parse(item, scenePatchFileKey, key);
                if (parsed.State.Following is not { } following || NotAppliedOf(key) != null || Replaced(parsed))
                    continue;
                var place =
                    engine.FollowProblem(following) == null
                        ? engine.Evaluate(following)
                        : CurrentInMap(parsed.Identity);
                if (
                    following.LastPlace is { } stored
                    && SamePosition(place.Position, stored.Position)
                    && SameRotation(place.Rotation, stored.Rotation)
                )
                    continue;
                var kept = PreservingJson.Copy(item);
                if (kept["placement"] is JObject placement)
                    placement[FollowingPlacement.LastPlaceMember] = LastPlaceJson(place);
                file.Rewrite(key, kept);
            }
            catch (InvalidOperationException e)
            {
                PatcherLog.Debug("Storing the last place of a following object failed: " + PatcherLog.Reason(e));
            }
    }

    void StoreOverriddenEdits()
    {
        if (engine.EditorTools == null || Blocked != null || scenePatchFile is not { } file)
            return;
        foreach (var item in file.Items.Where(item => item["placement"] is JObject).ToList())
        {
            var key = ScenePatchFile.Key(item);
            if (
                TryParseTarget(item) is not { } target
                || NotAppliedOf(key) != null
                || Resolve(target) is not { } resolved
                || OverriddenEditOf(resolved) is not { } edit
                || OverriddenEdit.IsIn(item, edit)
            )
                continue;
            var kept = PreservingJson.Copy(item);
            if (kept["placement"] is JObject placement)
                placement[OverriddenEdit.Member] = OverriddenEdit.Json(edit);
            file.Rewrite(key, kept);
        }
    }

    void SaveEmptyFileCleanup()
    {
        try
        {
            cleanup.CancelIfFileChanged(ContentCount, storage.ReadScenePatchFile(), ChangedOutside);
            if (!HasPendingEmptyFileCleanup)
            {
                CheckFileVersion();
                throw new InvalidOperationException(
                    "The patcher canceled removal because the scene patch file changed outside Scene Patcher."
                );
            }
        }
        catch (Exception e)
        {
            throw new InvalidOperationException(
                "The patcher couldn't remove the scene patch file. " + PatcherLog.Reason(e),
                e
            );
        }
        var hasDiskFile = diskText != null;
        cleanup.RemoveFileAndDependency(hasDiskFile, () => written.Add(SaveItem.PatcherDependency));
        AdoptSavedText(null);
        if (!hasDiskFile)
            return;
        written.Add(SaveItem.PatchFile);
        CheckFileVersion();
    }

    public void CompleteNativeSave()
    {
        savedIdentity = identity.Current;
        if (nativeIdentity != null)
            savedNativeIdentity = nativeIdentity.Current;
        uncertain = false;
        IncompleteOperation = unrecovered;
        written.Add(SaveItem.MapData);
        LastSave = new SaveReport(written, Outstanding(false), null);
    }

    public string FailSave(Exception error)
    {
        LastSave = new SaveReport(
            written,
            Outstanding(true).Except(written),
            PatcherLog.Reason(error),
            correctable: SaveFailures.Correctable(error)
        );
        return (PatcherLog.Reason(error) ?? "").TrimEnd('.')
            + ". "
            + LastSave.WriteStatus
            + " "
            + WindowGuidance.FixAndSaveAgain;
    }
}
