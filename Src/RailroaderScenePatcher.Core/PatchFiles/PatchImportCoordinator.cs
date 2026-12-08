// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.PatchFiles {
    public enum ImportChangeKind { New, Changed, Removed }
    public enum ImportConflictCase { EditedInBoth, SameObject, NewOnBothSides }
    public sealed class ImportChange {
        internal ImportChange(string key, ImportChangeKind kind, string target, string description, bool outside = false) =>
            (Key, Kind, Target, Description, OutsideModifications) = (key, kind, target, description, outside);
        public string Key { get; }
        public bool OutsideModifications { get; }
        public ImportChangeKind Kind { get; }
        public string Target { get; }
        public string Description { get; }
    }
    public sealed class ImportConflict {
        internal ImportConflict(int number, ImportConflictCase kind, IReadOnlyList<string> keys, string target, string description,
            string editorSide, string fileSide) =>
            (Number, Case, Keys, Target, Description, EditorSide, FileSide) =
                (number, kind, keys, target, description, editorSide, fileSide);
        public int Number { get; }
        public ImportConflictCase Case { get; }
        public IReadOnlyList<string> Keys { get; }
        public string Target { get; }
        public string Description { get; }
        public string EditorSide { get; }
        public string FileSide { get; }
        public bool? UseFile { get; internal set; }
    }
    public sealed class ImportOverview {
        internal ImportOverview(
            IReadOnlyList<ImportChange> changes, IReadOnlyList<ImportConflict> conflicts, string fingerprint, string text) =>
            (Changes, Conflicts, Fingerprint, Text) = (changes, conflicts, fingerprint, text);
        public IReadOnlyList<ImportChange> Changes { get; }
        public IReadOnlyList<ImportConflict> Conflicts { get; }
        internal string Fingerprint { get; }
        internal string Text { get; }
        public bool Ready => Conflicts.All(c => c.UseFile.HasValue);
        public string ApplyRefusal => Ready ? null : "Choose the editor version or the file version for each conflict before importing.";
    }
    public sealed class ImportResult {
        public ImportResult(int changes, int fileChoices, int editorChoices, IReadOnlyList<string> notApplied = null) =>
            (Changes, FileChoices, EditorChoices, NotApplied) = (changes, fileChoices, editorChoices, notApplied ?? Array.Empty<string>());
        // Lists entries left unapplied after Import due to missing or unexecutable targets.
        public IReadOnlyList<string> NotApplied { get; }
        public int Changes { get; }
        public int FileChoices { get; }
        public int EditorChoices { get; }
    }

    internal sealed class PatchImportCoordinator {
        sealed class ConflictGroup {
            internal ImportConflictCase Case;
            internal List<string> Keys;
        }
        static readonly Dictionary<string, string> SettingLabels = new Dictionary<string, string>(StringComparer.Ordinal) {
            ["target"] = "target", ["placement"] = "placement", ["active"] = "activity", ["dependsOn"] = "dependencies",
            ["starterPlacement"] = "starter placement", [CrossingPadScene.LengthMember] = "pad length", ["markerId"] = "replacement ID",
            [ModObjects.PartMarkerIdsMember] = "pad marker IDs", [ModObjects.PartTrackLocationsMember] = "pad track bindings",
            ["trackMarker"] = "track binding", ["crossingCoverage"] = "crossing coverage",
            ["constructionSegments"] = "construction segments"
        };
        readonly PatchEditingSession session;
        readonly HashSet<string> stepKeys = new HashSet<string>(StringComparer.Ordinal);
        // Per-key generation invalidates older Undo/Redo steps after a file version replaces an entry.
        readonly Dictionary<string, int> keyGenerations = new Dictionary<string, int>(StringComparer.Ordinal);
        // Baseline content from session start or last Use file version, kept separate from SavedRoot.
        JToken startContent;
        internal PatchImportCoordinator(PatchEditingSession session) { this.session = session; }
        internal ImportOverview Import { get; set; }
        internal bool ImportOutdated { get; set; }
        internal ImportResult LastImport { get; private set; }
        internal int KeyGeneration(string key) => keyGenerations.TryGetValue(key, out var value) ? value : 0;
        internal bool HasSteps(string key) => stepKeys.Contains(key);
        internal void RecordStepKey(string key) => stepKeys.Add(key);
        internal void ClearStepKeys() => stepKeys.Clear();
        internal string[] SnapshotStepKeys() => stepKeys.ToArray();
        internal void RestoreStepKeys(string[] snapshot) {
            stepKeys.Clear();
            stepKeys.UnionWith(snapshot);
        }
        internal void ResetStartState() { startContent = session.Document?.Root.DeepClone(); }
        static JObject ModificationsOf(JToken root) => (root as JObject)?["modifications"] as JObject ?? new JObject();
        static JObject Entry(JObject modifications, string key) => modifications[key] as JObject;
        static bool SameEntry(JObject a, JObject b) => a == null ? b == null : b != null && PreservingJson.SameModification(a, b);
        static IEnumerable<string> UnionKeys(JObject a, JObject b) =>
            (a?.Properties().Select(p => p.Name) ?? Enumerable.Empty<string>())
                .Concat(b?.Properties().Select(p => p.Name) ?? Enumerable.Empty<string>())
                .Distinct(StringComparer.Ordinal);

        // Verifies shown fingerprint hasn't changed before parsing external edits into ImportOverview.
        internal Outcome OpenImport() {
            var outcome = new Outcome();
            try {
                if (session.Blocked != null) throw new InvalidOperationException(session.Blocked);
                if (session.Document == null) throw new InvalidOperationException("The scene patch file is unavailable");
                var versions = session.VersionRecovery;
                var shown = versions.VerifyShownVersion();
                if (versions.VersionState != FileVersionState.Changed)
                    throw new InvalidOperationException("There is no readable file version to import");
                var text = versions.ReadVerifiedFile(shown) ?? throw new InvalidOperationException("The file no longer exists");
                // Check formatVersion before reading any other file content.
                var format = ScenePatchFile.FormatProblem(text);
                if (format != null) throw new InvalidOperationException(format);
                var loaded = ScenePatchFile.Load(text);
                var refusal = versions.Refusal(loaded, text);
                if (refusal != null) throw new InvalidOperationException(refusal);
                Import = Classify(loaded, text, shown);
                outcome.Applied = true;
            } catch (Exception e) { outcome.Error = PatcherLog.Reason(e); }
            return outcome;
        }

        internal void CancelImport() { Import = null; }

        internal void ChooseImportVersion(int conflict, bool useFile) {
            var found = Import?.Conflicts.FirstOrDefault(c => c.Number == conflict);
            if (found == null) throw new InvalidOperationException("This conflict is no longer in the import preview");
            found.UseFile = useFile;
        }

        // Groups overlapping conflicts so shared entries or targets are decided together.
        ImportOverview Classify(ScenePatchFile loaded, string text, string fingerprint) {
            var file = loaded.Modifications;
            var read = ModificationsOf(session.Saving.SavedRoot);
            var start = ModificationsOf(startContent);
            var editor = session.Document.Modifications;
            JObject CurrentTarget(string key) => (Entry(editor, key) ?? Entry(start, key) ?? Entry(read, key))?["target"] as JObject;
            ConflictGroup ConflictFor(string key, JObject before, JObject after, JObject mine) {
                if (before == null && Entry(start, key) == null && mine != null)
                    return new ConflictGroup { Case = ImportConflictCase.NewOnBothSides, Keys = new List<string> { key } };
                if (stepKeys.Contains(key))
                    return new ConflictGroup { Case = ImportConflictCase.EditedInBoth, Keys = new List<string> { key } };
                // Check both new and previous targets so a retargeted file entry still conflicts with edits on the old object.
                var targets = new[] { after?["target"] as JObject, before?["target"] as JObject };
                var others = stepKeys
                    .Where(other => other != key && targets.Any(target => SameObject(target, CurrentTarget(other))))
                    .OrderBy(k => k, StringComparer.Ordinal)
                    .ToList();
                if (others.Count == 0) return null;
                return new ConflictGroup { Case = ImportConflictCase.SameObject, Keys = others.Prepend(key).ToList() };
            }
            var changes = new List<ImportChange>();
            var groups = new List<ConflictGroup>();
            foreach (var key in UnionKeys(file, read)) {
                var after = Entry(file, key);
                var before = Entry(read, key);
                var mine = Entry(editor, key);
                if (SameEntry(before, after) || SameEntry(mine, after)) continue;
                var conflict = ConflictFor(key, before, after, mine);
                if (conflict != null) {
                    Join(groups, conflict);
                    continue;
                }
                var name = TargetName(after, before);
                changes.Add(new ImportChange(key, KindOf(before, after), name, DescribeEntry(key, name, before, after)));
            }
            var conflicts = groups.Select((group, i) => Conflict(i + 1, group, file, read, start, editor)).ToList();
            changes.RemoveAll(c => conflicts.Any(conflict => conflict.Keys.Contains(c.Key)));
            // Non-modification root members come only from the file; fall back to Document.Root when SavedRoot is absent.
            var fileRoot = loaded.Root;
            var readRoot = session.Saving.SavedRoot as JObject ?? session.Document.Root;
            foreach (var member in UnionKeys(fileRoot, readRoot)) {
                if (member == "modifications") continue;
                var fileValue = fileRoot[member];
                var readValue = readRoot?[member];
                if (fileValue != null && readValue != null && PreservingJson.SameContent(fileValue, readValue)) continue;
                changes.Add(new ImportChange(member, KindOf(readValue, fileValue), null,
                    "Changes outside the modifications: " + member + ".", true));
            }
            return new ImportOverview(changes, conflicts, fingerprint, text);
        }

        // Falls back to unique scene resolution so differing JSON keys targeting the same live object still conflict.
        bool SameObject(JObject a, JObject b) {
            if (a == null || b == null) return false;
            if (PreservingJson.SameContent(a, b)) return true;
            try {
                var engine = session.Engine;
                return ReferenceEquals(engine.ResolveUnique(TargetIdentity.Parse(a)), engine.ResolveUnique(TargetIdentity.Parse(b)));
            } catch (InvalidOperationException) { return false; }
        }

        // A conflict that shares an ID with earlier groups merges them into the first, which keeps its case.
        static void Join(List<ConflictGroup> groups, ConflictGroup conflict) {
            var joined = groups.Where(group => group.Keys.Intersect(conflict.Keys).Any()).ToList();
            if (joined.Count == 0) {
                groups.Add(conflict);
                return;
            }
            var into = joined[0];
            foreach (var other in joined.Skip(1).Reverse()) {
                into.Keys.AddRange(other.Keys);
                groups.Remove(other);
            }
            into.Keys = into.Keys.Concat(conflict.Keys).Distinct(StringComparer.Ordinal).ToList();
        }

        static ImportConflict Conflict(int number, ConflictGroup group, JObject file, JObject read, JObject start, JObject editor) {
            var keys = group.Keys;
            var name = keys
                .Select(k => TargetName(Entry(file, k), Entry(editor, k), Entry(read, k), Entry(start, k)))
                .FirstOrDefault(n => n != null);
            var reason = group.Case switch {
                ImportConflictCase.SameObject => ": same object changed under different IDs.",
                ImportConflictCase.NewOnBothSides => ": added in both the editor and the file.",
                _ => ": edited in this session and changed in the file."
            };
            return new ImportConflict(number, group.Case, keys, name,
                $"Modification {Subject(String.Join(", ", keys), name)}{reason}",
                ("Editor version: keeps your current edits. " + SideChanges(keys, name, start, editor)).TrimEnd(),
                ("File version: uses the file's changes. Undo and Redo steps for the edits you give up have no effect. "
                    + SideChanges(keys, name, editor, file)).TrimEnd());
        }

        static string SideChanges(IEnumerable<string> keys, string name, JObject from, JObject to) => String.Join(" ", keys
            .Where(k => !SameEntry(Entry(from, k), Entry(to, k)))
            .Select(k => DescribeEntry(k, name, Entry(from, k), Entry(to, k))));

        static string Subject(string keys, string name) => name == null ? keys : $"{keys} ({name})";

        static string TargetName(params JObject[] entries) {
            foreach (var entry in entries) {
                var path = (entry?["target"] as JObject)?["path"];
                if (path?.Type != JTokenType.String) continue;
                var text = (string)path;
                return text.Substring(text.LastIndexOf('/') + 1);
            }
            return null;
        }

        static ImportChangeKind KindOf(JToken before, JToken after) =>
            before == null ? ImportChangeKind.New : after == null ? ImportChangeKind.Removed : ImportChangeKind.Changed;

        static string DescribeEntry(string key, string name, JObject before, JObject after) {
            var subject = Subject(key, name);
            if (before == null && after == null) return subject + ": unchanged (absent).";
            if (after == null) return subject + ": removed.";
            var fields = ChangedFields(after, before);
            var detail = fields.Count == 0 ? "content" : String.Join(", ", fields);
            return before == null ? $"{subject}: added ({detail})." : $"{subject}: changed ({detail}).";
        }

        // Labels each changed setting once; relationships are labelled per relationship.
        static List<string> ChangedFields(JObject entry, JObject against) {
            var labels = new List<string>();
            var added = against == null;
            bool Same(JToken a, JToken b) => a == null ? b == null : b != null && PreservingJson.SameContent(a, b);
            void Compare(string member, JToken value, JToken old) {
                if (added ? value == null : Same(value, old)) return;
                var label = SettingLabels.TryGetValue(member, out var known)
                    ? known
                    : $"content this patcher version can't apply ({member})";
                if (!labels.Contains(label)) labels.Add(label);
            }
            foreach (var member in UnionKeys(entry, against)) {
                if (member == "relationships") {
                    var mine = entry["relationships"] as JObject;
                    var theirs = against?["relationships"] as JObject;
                    foreach (var relation in UnionKeys(mine, theirs))
                        Compare(relation, mine?[relation], theirs?[relation]);
                    continue;
                }
                // An added entry always names a target, and an empty dependsOn adds nothing worth naming.
                if (added && (member == "target" || (member == "dependsOn" && entry[member] is JArray none && none.Count == 0))) continue;
                Compare(member, entry[member], against?[member]);
            }
            return labels;
        }

        // Captures pre-import snapshots and restores them if any target fails mid-Import.
        internal Outcome ApplyImport() {
            var overview = Import;
            if (overview == null) return new Outcome { Error = "Open Import first" };
            if (!overview.Ready) return new Outcome { Error = overview.ApplyRefusal };
            var outcome = new Outcome();
            var original = session.Document;
            var snapshots = new List<(object Target, object Snapshot, ObjectState Before)>();
            var mutationStarted = false;
            var scene = session.Scene;
            var engine = session.Engine;
            var commits = session.Commits;
            var versions = session.VersionRecovery;
            try {
                if (session.Blocked != null) throw new InvalidOperationException(session.Blocked);
                var text = versions.ReadVerifiedFile(overview.Fingerprint, () => Import = null);
                var merged = ScenePatchFile.Load(text);
                var refusal = versions.Refusal(merged, text);
                if (refusal != null) {
                    Import = null;
                    throw new InvalidOperationException(refusal);
                }
                var editor = original.Modifications;
                var modifications = merged.Modifications;
                // Plain changes and conflicts decided for the file come from the file; every other entry keeps the editor's version.
                var fileKeys = new HashSet<string>(StringComparer.Ordinal);
                fileKeys.UnionWith(overview.Changes.Where(c => !c.OutsideModifications).Select(c => c.Key));
                foreach (var conflict in overview.Conflicts.Where(c => c.UseFile == true)) fileKeys.UnionWith(conflict.Keys);
                foreach (var key in UnionKeys(editor, modifications).ToList()) {
                    if (fileKeys.Contains(key)) continue;
                    var mine = Entry(editor, key);
                    if (!SameEntry(mine, Entry(modifications, key))) merged.Replace(key, (JObject)mine?.DeepClone());
                }
                var changed = UnionKeys(editor, modifications)
                    .Where(key => !SameEntry(Entry(editor, key), Entry(modifications, key)))
                    .ToList();
                var context = scene.MapIds.ToArray();
                var targets = new List<(TargetIdentity Identity, object Resolved)>();
                var notApplied = new List<string>();
                // Unapplied file entries keep their existing refusal/failure state after Import.
                var unapplied = new HashSet<string>(StringComparer.Ordinal);
                foreach (var key in AffectedKeys(changed, editor, modifications)) {
                    foreach (var (item, fromFile) in new[] { (Entry(editor, key), false), (Entry(modifications, key), true) }) {
                        if (item == null) continue;
                        var executable = true;
                        try { ModificationParser.Parse(item, session.ScenePatchFileKey, key); }
                        catch (InvalidOperationException) { executable = false; }
                        if (fromFile && !executable) unapplied.Add(key);
                        TargetIdentity identity;
                        object resolved;
                        try {
                            identity = TargetIdentity.Parse(item["target"] as JObject);
                            resolved = engine.ResolveUnique(identity);
                        } catch (InvalidOperationException e) {
                            if (fromFile && executable && changed.Contains(key))
                                notApplied.Add(key + ": " + ScenePatchFile.Sentence(PatcherLog.Reason(e)));
                            if (fromFile) unapplied.Add(key);
                            continue;
                        }
                        if (targets.Any(t => ReferenceEquals(t.Resolved, resolved))) continue;
                        if (engine.Guards.IsUnsafe(resolved)) {
                            throw new InvalidOperationException($"Cleanup for the object of modification {key} could not be verified. "
                                + "Click Recheck or reload the Map Editor before importing.");
                        }
                        scene.Preflight(resolved);
                        targets.Add((identity, resolved));
                    }
                }
                foreach (var target in targets) {
                    engine.Underlying(target.Resolved);
                    ObjectState before;
                    try { before = scene.Read(target.Resolved); } catch { before = null; }
                    snapshots.Add((target.Resolved, scene.Capture(target.Resolved), before));
                }
                CheckRelationships(modifications, changed);
                session.Document = merged;
                foreach (var target in targets) {
                    var desired = engine.Desired(modifications, target.Resolved, session.ScenePatchFileKey);
                    commits.CheckEffectiveCoverage(target.Resolved, desired.Coverage);
                    engine.GuardMutation(target.Identity, target.Resolved, context, null);
                    mutationStarted = true;
                    commits.ApplyAndVerify(target.Resolved, desired, tripFault: true,
                        failureMessage: $"The patcher couldn't verify the changes to {target.Identity.Path}.");
                }
                session.Saving.AdoptSavedText(text);
                var fileChoices = overview.Conflicts.Where(c => c.UseFile == true).ToList();
                foreach (var key in fileKeys) keyGenerations[key] = KeyGeneration(key) + 1;
                foreach (var conflict in fileChoices) stepKeys.ExceptWith(conflict.Keys);
                versions.ClearAfterImport();
                Import = null;
                LastImport = new ImportResult(
                    overview.Changes.Count, fileChoices.Count, overview.Conflicts.Count - fileChoices.Count, notApplied);
                foreach (var key in changed.Where(key => !unapplied.Contains(key))) session.NotAppliedEntries.Reapplied(key);
                outcome.Applied = true;
            } catch (Exception e) {
                session.Document = original;
                var incomplete = new List<string>();
                if (mutationStarted) {
                    foreach (var snapshot in snapshots) {
                        bool Restore() => scene.Restore(snapshot.Target, snapshot.Snapshot);
                        if (!commits.TryRestoreAndDescribe(snapshot.Target, snapshot.Before, Restore, out var left, tripFault: true))
                            incomplete.AddRange(left);
                    }
                }
                var reason = ScenePatchFile.Sentence(PatcherLog.Reason(e)) + ".";
                if (incomplete.Count > 0) {
                    outcome.Failure = FailureKind.IncompleteCleanup;
                    outcome.Remaining = incomplete;
                    outcome.Error = "Cleanup is incomplete. Some objects may still have changes from Import. "
                        + $"{reason} {WindowGuidance.Recheck}";
                } else {
                    outcome.Failure = mutationStarted ? FailureKind.Restored : FailureKind.Refused;
                    outcome.Error = "The patcher restored your edits to their state before Import. " + reason;
                }
            }
#if SCENE_PATCHER_FAULTS
            finally { FaultInjection.EndAttempt(); }
#endif
            if (outcome.Applied) {
                try { session.OutstandingMayHaveChanged?.Invoke(); } catch { }
            }
            return outcome;
        }

        // Re-apply dependents of changed entries since their effective state may change.
        static HashSet<string> AffectedKeys(List<string> changed, JObject editor, JObject modifications) {
            var affected = new HashSet<string>(changed, StringComparer.Ordinal);
            for (var grown = true; grown;) {
                grown = false;
                foreach (var property in editor.Properties().Concat(modifications.Properties())) {
                    if (affected.Contains(property.Name) || !((property.Value as JObject)?["dependsOn"] is JArray dependencies)) continue;
                    if (!dependencies.Any(d => d.Type == JTokenType.String && affected.Contains((string)d))) continue;
                    affected.Add(property.Name);
                    grown = true;
                }
            }
            return affected;
        }

        // Entries that cannot be parsed or resolved were already accounted for when the targets were collected.
        void CheckRelationships(JObject modifications, List<string> changed) {
            var engine = session.Engine;
            engine.Plan(modifications, session.ScenePatchFileKey);
            try {
                foreach (var key in changed) {
                    var item = Entry(modifications, key);
                    if (item == null) continue;
                    ObjectState state;
                    object owner;
                    try {
                        state = ModificationParser.Parse(item, session.ScenePatchFileKey, key).State;
                        owner = engine.ResolveUnique(TargetIdentity.Parse(item["target"] as JObject));
                    } catch (InvalidOperationException) { continue; }
                    try { engine.CheckRelationships(owner, state); }
                    catch (InvalidOperationException e) {
                        throw new InvalidOperationException(
                            $"Modification {key} cannot be applied: {ScenePatchFile.Sentence(PatcherLog.Reason(e))}");
                    }
                }
            } finally { engine.Unplan(); }
        }
    }
}
