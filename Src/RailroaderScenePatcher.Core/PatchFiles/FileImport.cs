// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.PatchFiles;

public enum ImportChangeKind
{
    New,
    Changed,
    Removed,
}

public enum ImportConflictCase
{
    EditedInBoth,
    SameObject,
    NewOnBothSides,
}

public sealed class ImportChange
{
    internal ImportChange(string key, ImportChangeKind kind, string? target, string description, bool outside = false)
    {
        Key = key;
        Kind = kind;
        Target = target;
        Description = description;
        OutsideModifications = outside;
    }

    public string Key { get; }
    public bool OutsideModifications { get; }
    public ImportChangeKind Kind { get; }
    public string? Target { get; }
    public string Description { get; }
}

public sealed class ImportConflict
{
    internal ImportConflict(
        int number,
        ImportConflictCase kind,
        IReadOnlyList<string> keys,
        string? target,
        string description,
        string editorSide,
        string fileSide
    )
    {
        Number = number;
        Case = kind;
        Keys = keys;
        Target = target;
        Description = description;
        EditorSide = editorSide;
        FileSide = fileSide;
    }

    public int Number { get; }
    public ImportConflictCase Case { get; }
    public IReadOnlyList<string> Keys { get; }
    public string? Target { get; }
    public string Description { get; }
    public string EditorSide { get; }
    public string FileSide { get; }
    public bool? UseFile { get; internal set; }
}

public sealed class ImportOverview
{
    internal ImportOverview(
        IReadOnlyList<ImportChange> changes,
        IReadOnlyList<ImportConflict> conflicts,
        string? fingerprint,
        string text
    )
    {
        Changes = changes;
        Conflicts = conflicts;
        Fingerprint = fingerprint;
        Text = text;
    }

    public IReadOnlyList<ImportChange> Changes { get; }
    public IReadOnlyList<ImportConflict> Conflicts { get; }
    internal string? Fingerprint { get; }
    internal string Text { get; }
    public bool Ready => Conflicts.All(c => c.UseFile.HasValue);
    public string? ApplyRefusal =>
        Ready ? null : "Choose the editor version or the file version for each conflict before importing.";
}

public sealed class ImportResult(
    int changes,
    int fileChoices,
    int editorChoices,
    IReadOnlyList<KeyValuePair<string, string?>> notApplied
)
{
    public IReadOnlyList<KeyValuePair<string, string?>> NotApplied => notApplied;
    public int Changes => changes;
    public int FileChoices => fileChoices;
    public int EditorChoices => editorChoices;
}

internal sealed class PatchImportCoordinator(
    PatchEngine engine,
    string scenePatchFileKey,
    PatchFileVersionAndRecovery versionRecovery
)
{
    JToken? startContent;
    readonly HashSet<string> stepKeys = new HashSet<string>(StringComparer.Ordinal);
    readonly Dictionary<string, int> keyGenerations = new Dictionary<string, int>(StringComparer.Ordinal);

    internal ImportOverview? Import { get; set; }
    internal bool ImportOutdated { get; set; }
    internal ImportResult? LastImport { get; private set; }

    internal int KeyGeneration(string key) => keyGenerations.TryGetValue(key, out var value) ? value : 0;

    internal bool HasSteps(string key) => stepKeys.Contains(key);

    internal void RecordStepKey(string key) => stepKeys.Add(key);

    internal void ClearStepKeys() => stepKeys.Clear();

    internal string[] SnapshotStepKeys() => stepKeys.ToArray();

    internal void RestoreStepKeys(string[] snapshot)
    {
        stepKeys.Clear();
        stepKeys.UnionWith(snapshot);
    }

    internal void ResetStartState(ScenePatchFile? document)
    {
        startContent = document?.Root.DeepClone();
    }

    internal void ExpireIfStale(string? observedVersion)
    {
        if (Import != null && observedVersion != Import.Fingerprint)
        {
            Import = null;
            ImportOutdated = true;
        }
    }

    static JObject ModificationsOf(JToken? root) => (root as JObject)?["modifications"] as JObject ?? new JObject();

    static JObject? Entry(JObject modifications, string key) => modifications[key] as JObject;

    static bool SameEntry(JObject? a, JObject? b) =>
        a == null ? b == null : b != null && PreservingJson.SameModification(a, b);

    static IEnumerable<string> UnionKeys(JObject? a, JObject? b) =>
        (a?.Properties().Select(p => p.Name) ?? Enumerable.Empty<string>())
            .Concat(b?.Properties().Select(p => p.Name) ?? Enumerable.Empty<string>())
            .Distinct(StringComparer.Ordinal);

    internal Outcome OpenImport(string? blocked, ScenePatchFile? document, JToken? savedRoot, Action checkFileVersion)
    {
        var outcome = new Outcome();
        try
        {
            if (blocked != null)
                throw new InvalidOperationException(blocked);
            if (document == null)
                throw new InvalidOperationException("The scene patch file is unavailable");
            var shown = versionRecovery.VerifyShownVersion(checkFileVersion);
            if (versionRecovery.VersionState != FileVersionState.Changed)
                throw new InvalidOperationException("There is no readable file version to import");
            var text = versionRecovery.ReadVerifiedFile(shown);
            if (text == null)
                throw new InvalidOperationException("The file no longer exists");
            var format = ScenePatchFile.FormatProblem(text);
            if (format != null)
                throw new InvalidOperationException(format);
            if (!versionRecovery.Accepts(ScenePatchFile.Load(text), text, out var loaded, out var refusal))
                throw new InvalidOperationException(refusal);
            Import = Classify(loaded, text, shown, document, savedRoot);
            outcome.Applied = true;
        }
        catch (Exception e)
        {
            outcome.Error = PatcherLog.Reason(e) ?? "";
        }
        return outcome;
    }

    internal void CancelImport()
    {
        Import = null;
    }

    internal void ChooseImportVersion(int conflict, bool useFile)
    {
        var found = Import?.Conflicts.FirstOrDefault(c => c.Number == conflict);
        if (found == null)
            throw new InvalidOperationException("This conflict is no longer in the import preview");
        found.UseFile = useFile;
    }

    ImportOverview Classify(
        ScenePatchFile loaded,
        string text,
        string? fingerprint,
        ScenePatchFile document,
        JToken? savedRoot
    )
    {
        var file = loaded.Stored;
        var read = ModificationsOf(savedRoot);
        var start = ModificationsOf(startContent);
        var editor = document.Stored;
        var changes = new List<ImportChange>();
        var groups = new List<List<string>>();
        var cases = new List<ImportConflictCase>();
        foreach (var key in UnionKeys(file, read))
        {
            var after = Entry(file, key);
            var before = Entry(read, key);
            var mine = Entry(editor, key);
            if (SameEntry(before, after) || SameEntry(mine, after))
                continue;
            ImportConflictCase? kind = null;
            var involved = new List<string> { key };
            if (before == null && Entry(start, key) == null && mine != null)
                kind = ImportConflictCase.NewOnBothSides;
            else if (HasSteps(key))
                kind = ImportConflictCase.EditedInBoth;
            else
            {
                var targets = new[] { after?["target"] as JObject, before?["target"] as JObject };
                var others = stepKeys
                    .Where(other =>
                        other != key
                        && targets.Any(target =>
                            SameObject(
                                target,
                                (Entry(editor, other) ?? Entry(start, other) ?? Entry(read, other))?["target"]
                                    as JObject
                            )
                        )
                    )
                    .OrderBy(k => k, StringComparer.Ordinal)
                    .ToList();
                if (others.Count != 0)
                {
                    kind = ImportConflictCase.SameObject;
                    involved.AddRange(others);
                }
            }
            if (kind == null)
            {
                changes.Add(Change(key, before, after));
                continue;
            }
            var joined = groups.Select((g, i) => i).Where(i => groups[i].Intersect(involved).Any()).ToList();
            if (joined.Count == 0)
            {
                groups.Add(involved);
                cases.Add(kind.Value);
                continue;
            }
            var into = joined[0];
            foreach (var i in joined.Skip(1).Reverse())
            {
                groups[into].AddRange(groups[i]);
                groups.RemoveAt(i);
                cases.RemoveAt(i);
            }
            groups[into] = groups[into].Concat(involved).Distinct(StringComparer.Ordinal).ToList();
        }
        var conflicts = groups
            .Select((g, i) => Conflict(i + 1, cases[i], "Modification", g, file, read, start, editor))
            .ToList();
        changes.RemoveAll(c => conflicts.Any(conflict => conflict.Keys.Contains(c.Key)));
        ClassifyEntries(loaded, document, savedRoot, changes, conflicts);
        var fileRoot = loaded.Root;
        var readRoot = savedRoot as JObject ?? document.Root;
        foreach (var member in UnionKeys(fileRoot, readRoot))
        {
            if (
                member == "modifications"
                || EntrySection.All.Any(section => section.Name == member)
                    && fileRoot[member] is null or JObject
                    && readRoot?[member] is null or JObject
            )
                continue;
            var mine = fileRoot[member];
            var theirs = readRoot?[member];
            if (mine != null && theirs != null && PreservingJson.SameContent(mine, theirs))
                continue;
            changes.Add(
                new ImportChange(
                    member,
                    theirs == null ? ImportChangeKind.New
                        : mine == null ? ImportChangeKind.Removed
                        : ImportChangeKind.Changed,
                    null,
                    "Changes outside the modifications: " + member + ".",
                    true
                )
            );
        }
        return new ImportOverview(changes, conflicts, fingerprint, text);
    }

    void ClassifyEntries(
        ScenePatchFile loaded,
        ScenePatchFile document,
        JToken? savedRoot,
        List<ImportChange> changes,
        List<ImportConflict> conflicts
    )
    {
        var file = ByKey(loaded.Root);
        var read = ByKey(savedRoot);
        var start = ByKey(startContent);
        var editor = ByKey(document.Root);
        foreach (var key in UnionKeys(file, read))
        {
            if (PreservingJson.SameValue(read[key], file[key]) || PreservingJson.SameValue(editor[key], file[key]))
                continue;
            var added = read[key] == null && start[key] == null && editor[key] != null;
            if (added || HasSteps(key))
                conflicts.Add(
                    Conflict(
                        conflicts.Count + 1,
                        added ? ImportConflictCase.NewOnBothSides : ImportConflictCase.EditedInBoth,
                        "Entry",
                        new List<string> { key },
                        file,
                        read,
                        start,
                        editor
                    )
                );
            else
                changes.Add(Change(key, Entry(read, key), Entry(file, key)));
        }
    }

    static JObject ByKey(JToken? root) =>
        new(
            EntrySection.All.SelectMany(section =>
                ScenePatchFile
                    .EntriesIn(root, section)
                    .Properties()
                    .Select(entry => new JProperty(section.Key(entry.Name), entry.Value))
            )
        );

    bool SameObject(JObject? a, JObject? b)
    {
        if (a == null || b == null)
            return false;
        if (PreservingJson.SameContent(a, b))
            return true;
        try
        {
            return ReferenceEquals(
                engine.ResolveUnique(PatchEngine.ParseTarget(a)),
                engine.ResolveUnique(PatchEngine.ParseTarget(b))
            );
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    static string? TargetName(params JObject?[] entries)
    {
        foreach (var entry in entries)
        {
            var path = (entry?["target"] as JObject)?["path"];
            if (path?.Type != JTokenType.String || (string?)path is not string text)
                continue;
            return text.Substring(text.LastIndexOf('/') + 1);
        }
        return null;
    }

    static ImportChangeKind KindOf(JObject? before, JObject? after) =>
        before == null ? ImportChangeKind.New
        : after == null ? ImportChangeKind.Removed
        : ImportChangeKind.Changed;

    static readonly Dictionary<string, string> SettingLabels = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["target"] = "target",
        [ModFeature.Member] = "mod features",
        [ModObjects.SourceMember] = "source",
        [ModObjects.DestinationControllerMember] = "crossing controller",
        [ModObjects.TeleportNameMember] = "teleport name",
        ["placement"] = "placement",
        ["active"] = "activity",
        ["dependsOn"] = "dependencies",
        ["starterPlacement"] = "starter placement",
        [CrossingPadScene.LengthMember] = "pad length",
        ["markerId"] = "replacement ID",
        [ModObjects.PartMarkerIdsMember] = "pad marker IDs",
        [ModObjects.PartTrackLocationsMember] = "pad track bindings",
        ["trackMarker"] = "track binding",
        ["crossingCoverage"] = "crossing coverage",
        [CrossingBellChoice.Member] = "bell sound",
        ["constructionSegments"] = "construction segments",
        [MilestoneLink.Member] = "milestone link",
        [LinkVariants.Member] = "milestone links tied to mod features",
        [EntrySection.NativeObjects.Mark] = "removed mark",
        [EntrySection.Milestones.Mark] = "completed mark",
    };

    static ImportChange Change(string key, JObject? before, JObject? after)
    {
        var name = TargetName(after, before);
        return new ImportChange(key, KindOf(before, after), name, DescribeEntry(key, name, before, after));
    }

    static string DescribeEntry(string key, string? name, JObject? before, JObject? after)
    {
        var subject = key + (name == null ? "" : " (" + name + ")");
        if (before == null && after == null)
            return subject + ": unchanged (absent).";
        if (after == null)
            return subject + ": removed.";
        var fields = ChangedFields(after, before);
        var detail = fields.Count == 0 ? "content" : String.Join(", ", fields);
        return subject + (before == null ? ": added (" + detail + ")." : ": changed (" + detail + ").");
    }

    static List<string> ChangedFields(JObject entry, JObject? against)
    {
        var names = new List<string>();
        bool Differs(JToken? a, JToken? b) =>
            against == null ? a != null : !(a == null ? b == null : b != null && PreservingJson.SameContent(a, b));
        void Add(string member)
        {
            var label = SettingLabels.TryGetValue(member, out var known)
                ? known
                : "content this patcher version can't apply (" + member + ")";
            if (!names.Contains(label))
                names.Add(label);
        }
        foreach (var member in UnionKeys(entry, against))
        {
            if (member == "relationships")
            {
                var mine = entry["relationships"] as JObject;
                var theirs = against?["relationships"] as JObject;
                foreach (var relation in UnionKeys(mine, theirs))
                    if (Differs(mine?[relation], theirs?[relation]))
                        Add(relation);
                continue;
            }
            if (
                against == null
                && (member == "target" || (member == "dependsOn" && entry[member] is JArray none && none.Count == 0))
            )
                continue;
            if (Differs(entry[member], against?[member]))
                Add(member);
        }
        return names;
    }

    static ImportConflict Conflict(
        int number,
        ImportConflictCase kind,
        string noun,
        List<string> keys,
        JObject file,
        JObject read,
        JObject start,
        JObject editor
    )
    {
        var name = keys.Select(k => TargetName(Entry(file, k), Entry(editor, k), Entry(read, k), Entry(start, k)))
            .FirstOrDefault(n => n != null);
        var subject = String.Join(", ", keys) + (name == null ? "" : " (" + name + ")");
        var reason =
            kind == ImportConflictCase.SameObject ? ": same object changed under different IDs."
            : kind == ImportConflictCase.NewOnBothSides ? ": added in both the editor and the file."
            : ": edited in this session and changed in the file.";
        var editorSide = String.Join(
            " ",
            keys.Where(k => !SameEntry(Entry(start, k), Entry(editor, k)))
                .Select(k => DescribeEntry(k, name, Entry(start, k), Entry(editor, k)))
        );
        var fileSide = String.Join(
            " ",
            keys.Where(k => !SameEntry(Entry(editor, k), Entry(file, k)))
                .Select(k => DescribeEntry(k, name, Entry(editor, k), Entry(file, k)))
        );
        return new ImportConflict(
            number,
            kind,
            keys,
            name,
            (keys.Count == 1 ? noun + " " : noun + "s ") + subject + reason,
            ("Editor version: keeps your current edits. " + editorSide).TrimEnd(),
            (
                "File version: uses the file's changes. Undo and Redo steps for discarded edits have no effect. "
                + fileSide
            ).TrimEnd()
        );
    }

    internal Outcome ApplyImport(
        string? blocked,
        ScenePatchFile? original,
        Action<ScenePatchFile?> setDocument,
        Action<string> adoptSavedText,
        Action<string> markReapplied,
        Action<string, JObject?, string> markRefused,
        Action modObjectsChanged
    )
    {
        var outcome = new Outcome();
        var overview = Import;
        if (overview == null)
        {
            outcome.Error = "Open Import first";
            return outcome;
        }
        if (!overview.Ready)
        {
            outcome.Error = overview.ApplyRefusal;
            return outcome;
        }
        var snapshots = new List<(TargetIdentity Identity, object Target, object Snapshot, ObjectState? Before)>();
        var mutationStarted = false;
        ModObjectChanges? modObjects = null;
        var scene = engine.Scene;
        try
        {
            if (blocked != null)
                throw new InvalidOperationException(blocked);
            var text = versionRecovery.ReadVerifiedFile(overview.Fingerprint, () => Import = null);
            if (text == null)
            {
                Import = null;
                throw new InvalidOperationException("The file no longer exists");
            }
            if (!versionRecovery.Accepts(ScenePatchFile.Load(text), text, out var merged, out var refusal))
            {
                Import = null;
                throw new InvalidOperationException(refusal);
            }
            var kept = original ?? throw new InvalidOperationException("The scene patch file is unavailable");
            var editor = kept.Modifications;
            var fileKeys = new HashSet<string>(
                overview.Changes.Where(c => !c.OutsideModifications).Select(c => c.Key),
                StringComparer.Ordinal
            );
            foreach (var conflict in overview.Conflicts.Where(c => c.UseFile == true))
                fileKeys.UnionWith(conflict.Keys);
            merged.ReplaceStored(
                UnionKeys(kept.Stored, merged.Stored)
                    .Where(key =>
                        !fileKeys.Contains(key) && !SameEntry(Entry(kept.Stored, key), Entry(merged.Stored, key))
                    )
                    .Select(key => (key, PreservingJson.Copy(Entry(kept.Stored, key))))
            );
            merged.ShownAs(kept);
            foreach (var section in EntrySection.All)
            foreach (
                var name in UnionKeys(
                        ScenePatchFile.EntriesIn(kept.Root, section),
                        ScenePatchFile.EntriesIn(merged.Root, section)
                    )
                    .ToList()
            )
                if (
                    !fileKeys.Contains(section.Key(name))
                    && !PreservingJson.SameValue(kept.Entry(section, name), merged.Entry(section, name))
                )
                    merged.ReplaceEntry(section, name, PreservingJson.Copy(kept.Entry(section, name)));
            var changed = UnionKeys(editor, merged.Modifications)
                .Where(key => !SameEntry(Entry(editor, key), Entry(merged.Modifications, key)))
                .ToList();
            var context = scene.MapIds.ToArray();
            var targets = new List<(TargetIdentity Identity, object Resolved)>();
            var affected = new HashSet<string>(changed, StringComparer.Ordinal);
            for (var grown = true; grown; )
            {
                grown = false;
                foreach (var source in new[] { editor, merged.Modifications })
                foreach (var property in source.Properties())
                    if (
                        !affected.Contains(property.Name)
                        && (property.Value as JObject)?["dependsOn"] is JArray dependencies
                        && dependencies.Any(d =>
                            d.Type == JTokenType.String
                            && (string?)d is string dependency
                            && affected.Contains(dependency)
                        )
                    )
                    {
                        affected.Add(property.Name);
                        grown = true;
                    }
            }
            foreach (var key in affected)
            {
                foreach (var item in new[] { Entry(editor, key), Entry(merged.Modifications, key) })
                {
                    if (item == null)
                        continue;
                    TargetIdentity identity;
                    object resolved;
                    try
                    {
                        identity = PatchEngine.ParseTarget(item["target"] as JObject);
                        resolved = engine.ResolveUnique(identity);
                    }
                    catch (InvalidOperationException)
                    {
                        continue;
                    }
                    if (targets.Any(t => ReferenceEquals(t.Resolved, resolved)))
                        continue;
                    if (engine.IsUnsafe(resolved))
                        throw new InvalidOperationException(
                            "The patcher couldn't verify cleanup for the object targeted by modification "
                                + key
                                + ". Click Recheck or reload the Map Editor before importing."
                        );
                    scene.Preflight(resolved);
                    targets.Add((identity, resolved));
                }
            }
            foreach (var target in targets)
            {
                engine.Underlying(target.Resolved);
                ObjectState? before;
                try
                {
                    before = scene.Read(target.Resolved);
                }
                catch
                {
                    before = null;
                }
                snapshots.Add((target.Identity, target.Resolved, scene.Capture(target.Resolved), before));
            }
            var modifications = merged.Modifications;
            var changes = modObjects = new ModObjectChanges(engine, scenePatchFileKey, editor, modifications, false);
            CheckNewMarkerIds(editor, modifications, changed);
            engine.Plan(modifications, scenePatchFileKey, retried: affected);
            try
            {
                foreach (var key in changed)
                {
                    var item = Entry(modifications, key);
                    if (item == null)
                        continue;
                    ObjectState state;
                    try
                    {
                        state = PatchEngine.Parse(item, scenePatchFileKey, key).State;
                    }
                    catch (InvalidOperationException)
                    {
                        continue;
                    }
                    object owner;
                    try
                    {
                        var identity = PatchEngine.ParseTarget(item["target"] as JObject);
                        if (changes.Leaves(identity) || changes.Keeps(identity))
                            continue;
                        owner = engine.ResolveUnique(identity);
                    }
                    catch (InvalidOperationException)
                    {
                        continue;
                    }
                    CheckRelationships(key, owner, state);
                }
            }
            finally
            {
                engine.Unplan();
            }
            setDocument(merged);
            void Apply(TargetIdentity identity, object resolved, ObjectState desired)
            {
                PatchEditingSession.CheckEffectiveCoverage(engine, resolved, desired.Coverage);
                engine.GuardMutation(identity, resolved, context, null);
                mutationStarted = true;
                PatchEditingSession.ApplyAndVerify(
                    engine,
                    resolved,
                    desired,
                    tripFault: true,
                    failureMessage: "The patcher couldn't verify the changes to " + identity.Path + "."
                );
            }
            ObjectState Desired(object resolved) => engine.Desired(modifications, resolved, scenePatchFileKey);
            mutationStarted = changes.Removes;
            changes.RemoveLeaving();
            foreach (
                var target in targets.Where(target =>
                    !changes.Leaves(target.Identity) && !changes.Keeps(target.Identity)
                )
            )
                Apply(target.Identity, target.Resolved, Desired(target.Resolved));
            changes.Rename();
            var notApplied = changes.Build(affected, (modification, built) =>
            {
                mutationStarted = true;
                scene.Preflight(built);
                engine.Underlying(built);
                CheckRelationships(modification.Id, built, modification.State);
                Apply(modification.Identity, built, Desired(built));
            });
            if (changes.Added().Any())
                foreach (var key in affected)
                {
                    PatchEngine.Modification modification;
                    object resolved;
                    try
                    {
                        if (Entry(modifications, key) is not { } item)
                            continue;
                        modification = PatchEngine.Parse(item, scenePatchFileKey, key);
                        if (changes.Keeps(modification.Identity))
                            continue;
                        resolved = engine.ResolveUnique(modification.Identity);
                    }
                    catch (InvalidOperationException)
                    {
                        continue;
                    }
                    scene.Preflight(resolved);
                    engine.Underlying(resolved);
                    var desired = Desired(resolved);
                    if (ObjectState.Same(scene.Read(resolved), desired))
                        continue;
                    CheckRelationships(key, resolved, modification.State);
                    Apply(modification.Identity, resolved, desired);
                }
            foreach (var key in affected)
                if (
                    !notApplied.ContainsKey(key)
                    && engine.NotAppliedReason(modifications, key, scenePatchFileKey) is { } reason
                )
                    notApplied[key] = reason;
            changes.Confirm();
            adoptSavedText(text);
            var fileChoices = overview.Conflicts.Where(c => c.UseFile == true).ToList();
            foreach (var key in fileKeys)
                keyGenerations[key] = KeyGeneration(key) + 1;
            foreach (var conflict in fileChoices)
                stepKeys.ExceptWith(conflict.Keys);
            versionRecovery.ClearAfterImport();
            Import = null;
            LastImport = new ImportResult(
                overview.Changes.Count(c => c.OutsideModifications || !notApplied.ContainsKey(c.Key)),
                fileChoices.Count(c => !c.Keys.Any(notApplied.ContainsKey)),
                overview.Conflicts.Count - fileChoices.Count,
                notApplied.Select(entry => new KeyValuePair<string, string?>(entry.Key, entry.Value)).ToArray()
            );
            foreach (var key in affected)
                if (notApplied.TryGetValue(key, out var reason))
                    markRefused(key, Entry(modifications, key), reason);
                else
                    markReapplied(key);
            outcome.Applied = true;
        }
        catch (Exception e)
        {
            setDocument(original);
            var incomplete = new List<string>();
            if (e is AttemptFailure { Kind: FailureKind.IncompleteCleanup } attempt)
                incomplete.AddRange(attempt.Remaining);
            if (mutationStarted)
            {
                modObjects?.RemoveAdded(e, incomplete);
                foreach (var snapshot in snapshots)
                {
                    if (modObjects?.Removed(snapshot.Identity) == true)
                        continue;
                    if (
                        !PatchEditingSession.TryRestoreAndDescribe(
                            engine,
                            scene,
                            snapshot.Target,
                            snapshot.Before,
                            () => scene.Restore(snapshot.Target, snapshot.Snapshot),
                            out var left,
                            tripFault: true
                        )
                        && left != null
                    )
                        incomplete.AddRange(left);
                }
                modObjects?.RebuildRemoved(incomplete);
            }
            var reason = ScenePatchFile.WithoutFinalPeriod(PatcherLog.Reason(e) ?? "") + ".";
            if (incomplete.Count > 0)
            {
                outcome.Failure = FailureKind.IncompleteCleanup;
                outcome.Remaining = incomplete;
                outcome.Error =
                    "Cleanup is incomplete. Some objects may still have changes from Import. "
                    + reason
                    + " "
                    + WindowGuidance.Recheck;
            }
            else
            {
                outcome.Failure = mutationStarted ? FailureKind.Restored : FailureKind.Refused;
                outcome.Error = "The patcher restored your edits to their state before Import. " + reason;
            }
        }
#if SCENE_PATCHER_FAULTS
        finally
        {
            FaultInjection.EndAttempt();
        }
#endif
        if (mutationStarted && modObjects?.Any == true)
            modObjectsChanged();
        return outcome;
    }

    void CheckRelationships(string key, object target, ObjectState state)
    {
        try
        {
            engine.CheckRelationships(target, state);
        }
        catch (InvalidOperationException e)
        {
            throw NotApplicable(key, PatcherLog.Reason(e));
        }
    }

    void CheckNewMarkerIds(JObject editor, JObject merged, IEnumerable<string> changed)
    {
        Dictionary<string, List<PatchSource>>? other = null;
        foreach (var key in changed)
        {
            if (Entry(merged, key) is not { } item)
                continue;
            var known = Entry(editor, key) is { } mine ? MarkerIdClaims.Declarations(mine) : Enumerable.Empty<string>();
            foreach (var id in MarkerIdClaims.Declarations(item).Except(known, StringComparer.Ordinal))
            {
                other ??= engine.OtherMarkerIdClaims(scenePatchFileKey);
                if (other.TryGetValue(id, out var sources))
                    throw NotApplicable(key, MarkerIdClaims.OtherFile(id, sources));
            }
        }
    }

    static InvalidOperationException NotApplicable(string key, string? reason) =>
        new InvalidOperationException(CannotApply(key, reason));

    internal static string CannotApply(string key, string? reason) =>
        "Modification " + key + " cannot be applied: " + ScenePatchFile.WithoutFinalPeriod(reason ?? "");
}
