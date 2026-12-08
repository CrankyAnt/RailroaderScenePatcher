// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing {
    public interface IStorage {
        string ReadScenePatchFile();
        void WriteScenePatchFile(string text);
        void DeleteScenePatchFile();
        string ReadModInfo();
        void WriteModInfo(string text);
    }
    public interface INativeHistory {
        IReadOnlyList<object> UndoGroups { get; }
        IReadOnlyList<object> RedoGroups { get; }
        void Register(Action inverse, string name);
    }
    public sealed class CoveragePreview {
        internal CoveragePreview(IReadOnlyList<string> lines, string error, bool unchanged = false, IReadOnlyList<SpanRange> ranges = null) { Lines = lines; Error = error; Unchanged = unchanged; Ranges = ranges; }
        public IReadOnlyList<SpanRange> Ranges { get; }
        public IReadOnlyList<string> Lines { get; }
        public string Error { get; }
        public bool Unchanged { get; }
    }
    public sealed class SaveReport {
        internal SaveReport(IEnumerable<string> completed, IEnumerable<string> outstanding, string error) {
            Completed = completed.ToArray(); Outstanding = outstanding.ToArray(); Error = error;
        }
        public IReadOnlyList<string> Completed { get; }
        public IReadOnlyList<string> Outstanding { get; }
        public string Error { get; }
        public string WriteStatus => "Completed writes: " + (Completed.Count == 0 ? "none" : String.Join(", ", Completed.Select(PatchEditingSession.DisplayItem)))
            + ". Outstanding: " + String.Join(", ", Outstanding.Select(PatchEditingSession.DisplayItem)) + ". Edits remain in memory.";
    }
    // Pruned past states still count as Stands.
    public enum HistoryStep { Stands, Undone, Discarded }
    // Distinguishes undo/redo states when native change counts alone cannot.
    internal sealed class HistoryIdentity {
        sealed class Token { internal long Value; }
        readonly ConditionalWeakTable<object, Token> tokens = new ConditionalWeakTable<object, Token>();
        readonly INativeHistory history;
        List<long> last = new List<long>(), lastRedo = new List<long>();
        readonly HashSet<long> discarded = new HashSet<long>();
        long next, floor, pendingUndo, pendingRedo;
        int undoCount, redoCount;
        bool executing;
        internal HistoryIdentity(INativeHistory history) { this.history = history; floor = ++next; Observe(); }
        long TokenFor(object group) { return tokens.GetValue(group, _ => new Token { Value = ++next }).Value; }
        static object Top(IReadOnlyList<object> groups) { return groups.Count == 0 ? null : groups[groups.Count - 1]; }
        internal long Current { get { Observe(); return last.Count == 0 ? floor : last[last.Count - 1]; } }
        internal void Observe() {
            if (executing) return;
            var now = history.UndoGroups.Select(TokenFor).ToList();
            if (last.Count > 0) {
                if (now.Count == 0) {
                    // Only an Undo of the single remaining group reaches the state below the stack.
                    if (last.Count != 1 || !history.RedoGroups.Any(g => TokenFor(g) == last[0])) floor = ++next;
                } else if (now[0] != last[0]) {
                    // Oldest groups were pruned; floor becomes the newest pruned state.
                    var kept = last.IndexOf(now[0]);
                    floor = kept > 0 ? last[kept - 1] : ++next;
                }
            }
            last = now;
            var redo = history.RedoGroups.Select(TokenFor).ToList();
            foreach (var gone in lastRedo) if (!redo.Contains(gone) && !now.Contains(gone)) discarded.Add(gone);
            lastRedo = redo;
        }
        internal HistoryStep StepOf(long state) {
            Observe();
            if (last.Contains(state)) return HistoryStep.Stands;
            if (lastRedo.Contains(state)) return HistoryStep.Undone;
            return discarded.Contains(state) ? HistoryStep.Discarded : HistoryStep.Stands;
        }
        internal void Begin() {
            Observe();
            executing = true;
            undoCount = history.UndoGroups.Count; redoCount = history.RedoGroups.Count;
            pendingUndo = undoCount == 0 ? 0 : TokenFor(Top(history.UndoGroups));
            pendingRedo = redoCount == 0 ? 0 : TokenFor(Top(history.RedoGroups));
        }
        internal void End(bool failed) {
            if (!executing) return;
            executing = false;
            if (!failed) {
                var undo = history.UndoGroups; var redo = history.RedoGroups;
                if (undo.Count < undoCount && redo.Count > redoCount) Assign(Top(redo), pendingUndo);
                else if (redo.Count < redoCount && undo.Count > undoCount) Assign(Top(undo), pendingRedo);
            }
            Observe();
        }
        void Assign(object group, long value) { tokens.Remove(group); tokens.Add(group, new Token { Value = value }); }
    }
    internal static class DependencyMetadata {
        static readonly Regex Version = new Regex("^(\\d+)\\.(\\d+)\\.(\\d+)([a-z]?)$");
        static readonly string[] Operators = { ">=", "<=", "==", ">", "<", "~", "^" };
        internal static int Number(string version) {
            var match = Version.Match(version ?? "");
            int major, minor, patch;
            if (!match.Success || !Int32.TryParse(match.Groups[1].Value, out major) || !Int32.TryParse(match.Groups[2].Value, out minor) || !Int32.TryParse(match.Groups[3].Value, out patch) || major > 2146 || minor > 99 || patch > 99)
                throw new InvalidOperationException("'" + version + "' is not a mod version");
            return major * 1000000 + minor * 10000 + patch * 100 + (match.Groups[4].Value.Length == 0 ? 0 : match.Groups[4].Value[0] - 'a' + 1);
        }
        static bool Satisfies(int version, string op, int bound) {
            switch (op) {
                case ">=": return version >= bound;
                case ">": return version > bound;
                case "<=": return version <= bound;
                case "<": return version < bound;
                case "~": return version >= bound && version < (bound / 10000 + 1) * 10000;
                case "^": return version >= bound && version < (bound / 1000000 == 0 ? (bound / 10000 + 1) * 10000 : (bound / 1000000 + 1) * 1000000);
                default: return version == bound;
            }
        }
        static PreservingJson Read(string info) {
            if (info == null) throw new InvalidOperationException("The mod's Info.json is missing");
            PreservingJson json;
            try { json = PreservingJson.Parse(info); }
            catch (Exception e) when (e is JsonException || e is ArgumentException) { throw new InvalidOperationException("The mod's Info.json is unreadable: " + e.Message); }
            var root = json.Root as JObject;
            if (root == null || !json.Exact) throw new InvalidOperationException("The mod's Info.json cannot be rewritten without changing its content");
            return json;
        }
        static JArray Required(PreservingJson json, bool create) {
            var root = (JObject)json.Root;
            if (root["dependencies"] == null) {
                if (!create) return null;
                root["dependencies"] = new JObject();
            }
            var dependencies = root["dependencies"] as JObject;
            if (dependencies == null) throw new InvalidOperationException("Info.json dependencies is not an object");
            if (dependencies["required"] == null) {
                if (!create) return null;
                dependencies["required"] = new JArray();
            }
            var required = dependencies["required"] as JArray;
            if (required == null || required.Any(x => x.Type != JTokenType.String)) throw new InvalidOperationException("Info.json required dependencies is not a list of strings");
            return required;
        }
        static JToken Find(JArray required, string modId) {
            if (required == null) return null;
            var entries = required.Where(x => ((string)x).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() == modId).ToList();
            if (entries.Count > 1) throw new InvalidOperationException("Info.json lists " + modId + " more than once");
            return entries.SingleOrDefault();
        }
        internal static string Remove(string info, string modId, out string removed) {
            removed = null;
            if (info == null) return null;
            var json = Read(info);
            var entry = Find(Required(json, false), modId);
            if (entry == null) return null;
            removed = (string)entry;
            entry.Remove();
            return json.Write();
        }
        internal static string Restore(string info, string modId, string entry) {
            var json = Read(info);
            var required = Required(json, true);
            if (Find(required, modId) != null) return null;
            required.Add(entry);
            return json.Write();
        }
        internal static string Raise(string info, string modId, string minimum) {
            var json = Read(info);
            var required = Required(json, true);
            var existing = Find(required, modId);
            var need = Number(minimum);
            var entry = modId + " >=" + minimum;
            if (existing == null) required.Add(entry);
            else {
                var parts = ((string)existing).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                var constraints = new List<KeyValuePair<string, string>>();
                for (var i = 1; i < parts.Length; i++) {
                    var text = parts[i];
                    if (Operators.Contains(text) && i + 1 < parts.Length) text += parts[++i];
                    var op = Operators.FirstOrDefault(o => text.StartsWith(o, StringComparison.Ordinal)) ?? "";
                    constraints.Add(new KeyValuePair<string, string>(op, text.Substring(op.Length).Trim()));
                }
                // Keep existing constraint that already excludes every lower version.
                if (constraints.Any(c => c.Key != "<" && c.Key != "<=" && Number(c.Value) >= need)) return null;
                var kept = constraints.Where(c => c.Key != ">=" && c.Key != ">").ToList();
                var excluding = kept.FirstOrDefault(c => !Satisfies(need, c.Key, Number(c.Value)));
                if (excluding.Value != null) throw new InvalidOperationException("Info.json constrains " + modId + " to " + excluding.Key + excluding.Value + ", which excludes the required minimum " + minimum + ". Correct that constraint and save again.");
                existing.Replace(String.Join(" ", new[] { entry }.Concat(kept.Select(c => (c.Key.Length == 0 ? "==" : c.Key) + c.Value))));
            }
            return json.Write();
        }
    }
    public sealed class PatchEditingSession : IPlacementEditor, IModificationReadout {
        public const string NativeData = "native map data", PatchData = "scene patch file", Metadata = "dependency metadata";
        public const string ImportSaveRefusal = "An import is open in Scene Patcher. Click Import or Cancel first.";

        public static string DisplayItem(string item) => item == NativeData ? "map data" : item == Metadata ? "patcher dependency" : item;
        public static string OutstandingWriteList(IReadOnlyList<string> outstanding) => Prose.Join(outstanding.Select(DisplayItem));

        readonly PatchEngine engine;
        readonly SceneTargetHandler scene;
        readonly INativeHistory history;
        readonly IStorage storage;
        readonly string patcherId;
        public string ModId => scenePatchFileKey;
        // Key under which the scene patch file was applied; scopes addition identities.
        readonly string scenePatchFileKey;
        public string ScenePatchFileKey => scenePatchFileKey;
        readonly HistoryIdentity identity;
        readonly HistoryIdentity nativeIdentity;
        readonly PatchFileVersionAndRecovery versionRecovery;
        readonly PatchImportCoordinator imports;
        readonly EmptyFileCleanupCoordinator cleanup;
        bool historyExecuting, alignNativeCleanPending;
        readonly ConditionalWeakTable<Action, object> patchActions = new ConditionalWeakTable<Action, object>();
        long savedNativeIdentity;

        internal PatchEngine Engine => engine;
        internal SceneTargetHandler Scene => scene;
        internal IStorage Storage => storage;
        internal string PatcherId => patcherId;
        internal ScenePatchFile Document { get => scenePatchFile; set => scenePatchFile = value; }
        internal string DiskText => diskText;
        internal string InfoText { get => info; set => info = value; }
        internal JToken SavedRoot => saved;
        internal List<string> Written => written;
        internal HistoryIdentity Identity => identity;
        internal long SavedIdentity => savedIdentity;
        internal string Unrecovered => unrecovered;
        internal bool Uncertain { get => uncertain; set => uncertain = value; }
        internal string BlockedReason { get => Blocked; set => Blocked = value; }
        internal string IncompleteOperationText { get => IncompleteOperation; set => IncompleteOperation = value; }
        internal PatchFileVersionAndRecovery VersionRecovery => versionRecovery;
        internal PatchImportCoordinator Imports => imports;
        internal EmptyFileCleanupCoordinator Cleanup => cleanup;

        internal void RegisterPatchAction(Action action, string name) {
            if (cleanup.TryCaptureAction(action)) return;
            patchActions.Add(action, new object()); history.Register(action, name);
        }

        internal void RecordStep(string name, string key, Action<int, int> replay) {
            var generation = versionRecovery.VersionGeneration;
            var keyGeneration = imports.KeyGeneration(key);
            imports.RecordStepKey(key);
            RegisterPatchAction(() => replay(generation, keyGeneration), name);
        }

        internal void AdoptSavedText(string text) {
            diskText = text;
            saved = text == null ? null : PreservingJson.Parse(text).Root;
            comparedVersion = -1;
        }

        internal void ResetSavedRoot() { saved = null; comparedVersion = -1; }
        internal void NotifyModObjectsChanged() => Notify("mod object change", () => ModObjectsChanged?.Invoke());
        internal void NotifyHistory(string message, StatusTone tone) => Notify("history notice", () => HistoryNotice?.Invoke(message, tone));
        void NotifyReplayed(TargetIdentity target) => Notify("replay", () => Replayed?.Invoke(target));
        // A listener's failure never stops the edit that notifies it, but leaves a trace in the debug log.
        static void Notify(string what, Action notify) {
            try { notify(); }
            catch (Exception e) { PatcherLog.Debug("A listener for " + what + " failed: " + PatcherLog.Reason(e, useBaseException: true)); }
        }

        public FileVersionState VersionState => versionRecovery.VersionState;
        public string ObservedVersion => versionRecovery.ObservedVersion;
        public string VersionMessage => versionRecovery.VersionMessage;
        public bool VersionFileMissing => versionRecovery.VersionFileMissing;
        public ScenePatchFileResult LastVersionApplication => versionRecovery.LastVersionApplication;
        public bool CanSaveForReload => versionRecovery.CanSaveForReload;
        public string SaveRefusal => versionRecovery.SaveRefusal;
        public string BackupPreview => versionRecovery.BackupPreview;
        public void CheckFileVersion() => versionRecovery.CheckFileVersion();
        public Outcome KeepEditorVersion() => versionRecovery.KeepEditorVersion();
        public Outcome UseFileVersion() => versionRecovery.UseFileVersion();
        public bool CanStartFresh => versionRecovery.CanStartFresh;
        public IReadOnlyList<ScenePatchFileDiagnostic> ScenePatchFileDiagnostics => versionRecovery.ScenePatchFileDiagnostics;
        public ScenePatchFileResult LastReread => versionRecovery.LastReread;
        public string LastBackup => versionRecovery.LastBackup;
        public bool FreshStartPending => versionRecovery.FreshStartPending;
        public Outcome Reread(bool confirmed, bool nativeDirty = false) => versionRecovery.Reread(confirmed, nativeDirty);
        public Outcome FreshStart(bool confirmed, bool nativeDirty = false) => versionRecovery.FreshStart(confirmed, nativeDirty);

        public ImportOverview Import => imports.Import;
        public bool ImportOutdated { get => imports.ImportOutdated; set => imports.ImportOutdated = value; }
        public ImportResult LastImport => imports.LastImport;
        public bool HasSteps(string key) => imports.HasSteps(key);
        public Outcome OpenImport() => imports.OpenImport();
        public void CancelImport() => imports.CancelImport();
        public void ChooseImportVersion(int conflict, bool useFile) => imports.ChooseImportVersion(conflict, useFile);
        public Outcome ApplyImport() => imports.ApplyImport();

        public int ModificationCount => scenePatchFile?.Modifications.Count ?? 0;
        public bool CanOfferEmptyFileCleanup => cleanup.CanOfferEmptyFileCleanup;
        public bool HasPendingEmptyFileCleanup => cleanup.HasPendingEmptyFileCleanup;
        public IReadOnlyList<string> CleanupUnknownContent => cleanup.CleanupUnknownContent;
        public IReadOnlyList<string> CleanupForRemoval(TargetIdentity target) => cleanup.CleanupForRemoval(target);
        public IReadOnlyList<string> CleanupForRemoval(IReadOnlyList<TargetIdentity> targets) => cleanup.CleanupForRemoval(targets);
        public Outcome RemoveTogether(IReadOnlyList<TargetIdentity> targets, InspectedTarget inspected, EmptyFileChoice? choice = null) => cleanup.RemoveTogether(targets, inspected, choice);
        public Outcome Remove(TargetIdentity target, InspectedTarget inspected, EmptyFileChoice choice) => cleanup.Remove(target, inspected, choice);
        public Outcome ChooseEmptyFileCleanup(EmptyFileChoice choice) => cleanup.ChooseEmptyFileCleanup(choice);
        public Outcome RemoveAll(EmptyFileChoice choice) => cleanup.RemoveAll(choice);

        public Action ModObjectsChanged;
        public bool IsModObject(TargetIdentity target) => ModObjectOperations.ModObjectKey(this, target) != null;
        public TargetIdentity DuplicateSource(TargetIdentity target) => ModObjectOperations.DuplicateSource(this, target);
        public IReadOnlyList<TargetIdentity> MastControllersAt(Placement placement) => ModObjectOperations.MastControllersAt(this, placement);
        public Outcome PlaceModObject(TargetIdentity inspectedObject, Placement placement, InspectedTarget inspected = null, string group = null, Func<int, int> next = null, TargetIdentity mastController = null) =>
            ModObjectOperations.PlaceModObject(this, inspectedObject, placement, inspected, group, next, mastController);

        internal FileVersionSnapshot FileVersionSnapshot => new FileVersionSnapshot(this, VersionState, VersionMessage, LastBackup, ScenePatchFileDiagnostics.Count != 0);
        internal FilePanelSnapshot FilePanelSnapshot => new FilePanelSnapshot(Import != null, VersionState, ObservedVersion, VersionFileMissing, BackupPreview);
        ReloadState ReloadStateFor(bool nativeDirty) => new ReloadState(Outstanding(nativeDirty), CanSaveForReload, SaveRefusal, IncompleteOperation, VersionState);
        public string ReloadPrompt(bool nativeDirty) => ReloadAdvisor.ReloadPrompt(ReloadStateFor(nativeDirty));
        public bool ReloadDiscardsWork(bool nativeDirty) => Outstanding(nativeDirty).Count != 0;
        public string ExitPrompt(bool nativeDirty) => ReloadAdvisor.ExitPrompt(ReloadStateFor(nativeDirty));
        public string ReloadRequirement => unrecovered;
        public string Reload(ReloadChoice choice, Func<bool> nativeDirty, Action save, Action reload) {
            if (choice == ReloadChoice.Cancel) return null;
            try {
                if (choice == ReloadChoice.Save) {
                    CheckFileVersion();
                    if (!CanSaveForReload) return "Reload cancelled. " + SaveRefusal;
                    save();
                    var warning = ExitWarning(nativeDirty());
                    if (warning != null) return "Reload cancelled. " + warning + (LastSave?.Error == null ? "" : " Last Save failed: " + LastSave.Error
                        + ". Completed writes: " + (LastSave.Completed.Count == 0 ? "none" : String.Join(", ", LastSave.Completed.Select(DisplayItem))) + ".");
                } else if (choice != ReloadChoice.Discard) return "Reload cancelled. The decision was not recognized.";
                reload();
                return null;
            } catch (Exception e) { return "Reload cancelled. " + PatcherLog.Reason(e); }
        }

        // Replaced only by a confirmed recovery of a protected scene patch file.
        ScenePatchFile scenePatchFile;
        readonly List<string> written = new List<string>();
        string diskText, info;
        JToken saved;
        int comparedVersion = -1;
        bool differs;
        long savedIdentity;
        bool uncertain;
        // Set when native Undo/Redo threw, leaving an open partial group.
        string unrecovered;
        // mapIds is ordered topmost-first, so the last entry is the bottom map layer (ADR 0006).
        public static string SceneTargetMapFor(IEnumerable<string> mapIds) {
            var last = (mapIds ?? throw new ArgumentNullException(nameof(mapIds))).LastOrDefault();
            if (String.IsNullOrWhiteSpace(last)) throw new InvalidOperationException("The loaded map context is unavailable");
            return last;
        }
        public string SceneTargetMap => scenePatchFile == null ? null : (string)scenePatchFile.Root["sourceMap"]["mapId"];
        public string CopyIdRefusal => scenePatchFile == null ? Blocked ?? "The scene patch file is unavailable" : null;
        public string CopyId(SceneObservation entry) {
            var refusal = CopyIdRefusal;
            if (refusal != null) throw new InvalidOperationException(refusal);
            return CopyId(SceneTargetMap, entry);
        }
        public static string CopyId(IEnumerable<string> mapIds, SceneObservation entry) => CopyId(SceneTargetMapFor(mapIds), entry);
        static string CopyId(string sceneTargetMap, SceneObservation entry) {
            if (entry == null) throw new ArgumentNullException(nameof(entry));
            return new JObject {
                ["sourceMap"] = new JObject { ["mapId"] = sceneTargetMap },
                ["target"] = entry.Identity.ToJson(),
                ["placement"] = FixedJson(entry.Position, entry.Rotation)
            }.ToString();
        }
        public PatchEditingSession(PatchEngine engine, INativeHistory history, IStorage storage, string patcherId = LoadedMod.PatcherId, string scenePatchFileKey = "") {
            this.engine = engine ?? throw new ArgumentNullException(nameof(engine));
            this.history = history ?? throw new ArgumentNullException(nameof(history));
            this.storage = storage ?? throw new ArgumentNullException(nameof(storage));
            this.patcherId = patcherId; this.scenePatchFileKey = scenePatchFileKey ?? ""; scene = engine.Scene;
            versionRecovery = new PatchFileVersionAndRecovery(this);
            imports = new PatchImportCoordinator(this);
            cleanup = new EmptyFileCleanupCoordinator(this);
            identity = new HistoryIdentity(history); savedIdentity = identity.Current;
            if (history is INativeHistoryActions) { nativeIdentity = new HistoryIdentity(new NativeOnlyHistory(history, action => patchActions.TryGetValue(action, out _))); savedNativeIdentity = nativeIdentity.Current; }
            string scenePatchFileError = null, metadataError = null;
            try { diskText = storage.ReadScenePatchFile(); }
            catch (System.Text.DecoderFallbackException e) {
                scenePatchFileError = PatchFileVersionAndRecovery.InvalidUtf8Message;
                versionRecovery.SetInvalidUtf8(e);
            } catch (Exception e) { scenePatchFileError = "The edited mod's scene patch file cannot be read. " + ScenePatchFile.Sentence(e.Message); }
            try { info = storage.ReadModInfo(); } catch (Exception e) { metadataError = e.Message; }
            // Unreadable Info.json blocks regardless of scene patch file state; fresh start cannot fix it.
            if (metadataError != null) { Blocked = "The edited mod's Info.json cannot be read. " + ScenePatchFile.Sentence(metadataError) + PatchFileVersionAndRecovery.MetadataSuffix; return; }
            if (scenePatchFileError != null) Blocked = scenePatchFileError;
            else try {
                if (diskText == null) { scenePatchFile = ScenePatchFile.Create(SceneTargetMapFor(scene.MapIds)); imports.ResetStartState(); return; }
                var loaded = ScenePatchFile.Load(diskText);
                Blocked = versionRecovery.Refusal(loaded, diskText);
                if (Blocked == null) { scenePatchFile = loaded; AdoptSavedText(diskText); imports.ResetStartState(); ResetApplied(loaded.Modifications); }
            } catch (Exception e) { Blocked = "The edited mod's scene patch file cannot be read. " + ScenePatchFile.Sentence(e.Message); }
            if (Blocked != null) { versionRecovery.ScenePatchFileProblem = true; Blocked = ScenePatchFile.Sentence(Blocked) + PatchFileVersionAndRecovery.ProtectedSuffix; }
        }
        public string Blocked { get; private set; }
        public string IncompleteOperation { get; private set; }
        public SaveReport LastSave { get; private set; }
        public string ScenePatchFileText => scenePatchFile == null ? diskText : scenePatchFile.Serialize();
        public string MinimumPatcherVersion {
            get {
                var minimum = "0.1.0";
                if (scenePatchFile == null) return minimum;
                foreach (var item in scenePatchFile.Items) {
                    var targetObj = item["target"] as JObject;
                    var structure = targetObj?["structure"]?.Type == JTokenType.String ? (string)targetObj["structure"] : null;
                    var component = targetObj?["component"]?.Type == JTokenType.String ? (string)targetObj["component"] : null;
                    var rels = item["relationships"] as JObject;
                    if (item["active"] != null) minimum = Max(minimum, "0.2.0");
                    if (item[ModObjects.SourceMember] != null) minimum = Max(minimum, ModObjects.RequiredVersion);
                    if (targetObj?[TargetIdentity.PadMarkerMember] != null) minimum = Max(minimum, SceneObjects.RequiredVersion);
                    if (targetObj?[TargetIdentity.MarkerIdMember] != null || targetObj?[TargetIdentity.MapPositionMember] != null) minimum = Max(minimum, TargetKeys.RequiredVersion);
                    if ((item["placement"] as JObject)?["mode"]?.Type == JTokenType.String && (string)item["placement"]["mode"] == PatchEngine.FollowingPlacementMode) minimum = Max(minimum, FollowingPlacementVersion);
                    if (rels != null) minimum = Max(minimum, TrackMarkerScene.RequiredVersion);
                    if (rels?["crossingCoverage"] != null) minimum = Max(minimum, CrossingCoverageScene.RequiredVersion);
                    if (rels?["constructionSegments"] != null) minimum = Max(minimum, ConstructionSegmentRule.RequiredVersion);
                    if (item[ReplacementMarkerIds.Member] != null) minimum = Max(minimum, ReplacementMarkerIds.RequiredVersion);
                    if (item["starterPlacement"] != null) minimum = Max(minimum, StarterPlacementScene.RequiredVersion);
                    if (item[CrossingPadScene.LengthMember] != null) minimum = Max(minimum, CrossingPadScene.RequiredVersion);
                    var familyVersion = FamilyDescriptors.MinimumVersionFor(structure, component);
                    if (familyVersion != null) minimum = Max(minimum, familyVersion);
                    TargetIdentity target;
                    try { target = PatchEngine.ParseTarget(targetObj); } catch (InvalidOperationException) { continue; }
                    var board = LocationSigns.RequiredVersion(target);
                    if (board != null) minimum = Max(minimum, board);
                    var required = scene.MinimumPatcherVersion(target);
                    if (required != null) minimum = Max(minimum, required);
                }
                return minimum;
            }
        }
        public const string FollowingPlacementVersion = "0.5.0";
        static string Max(string a, string b) => DependencyMetadata.Number(b) > DependencyMetadata.Number(a) ? b : a;
        public DependentOutput Output(TargetIdentity target) => OutputOf(Resolve(target));

        // Per-document-version target index so outliner IsChanged/HasActivityValue checks stay O(1) per row.
        ScenePatchFile indexedFile;
        int indexedVersion = -1;
        Dictionary<(string Scene, string CanonicalPath, string Component), List<JObject>> targetIndex;

        Dictionary<(string Scene, string CanonicalPath, string Component), List<JObject>> TargetIndex() {
            if (ReferenceEquals(indexedFile, scenePatchFile) && indexedVersion == scenePatchFile.Version && targetIndex != null) return targetIndex;
            var index = new Dictionary<(string, string, string), List<JObject>>();
            foreach (var item in scenePatchFile.Items) {
                var obj = item["target"] as JObject;
                if (obj == null) continue;
                TargetIdentity parsed;
                try { parsed = PatchEngine.ParseTarget(obj); } catch (InvalidOperationException) { continue; }
                var key = (parsed.Scene ?? "", ModObjects.Canonical(parsed.Path) ?? "", parsed.Component ?? "");
                if (!index.TryGetValue(key, out var list)) index[key] = list = new List<JObject>(1);
                list.Add(item);
            }
            indexedFile = scenePatchFile;
            indexedVersion = scenePatchFile.Version;
            return targetIndex = index;
        }

        bool AnyEntryFor(TargetIdentity target, Func<JObject, bool> predicate, bool matchStructure = false) {
            if (scenePatchFile == null || target == null) return false;
            var key = (target.Scene ?? "", ModObjects.Canonical(target.Path) ?? "", target.Component ?? "");
            if (!TargetIndex().TryGetValue(key, out var items)) return false;
            for (var i = 0; i < items.Count; i++) {
                var item = items[i];
                var matched = matchStructure ? Targets(item, target)
                    : item["target"] is JObject other && TargetIdentity.SameObject(other, target);
                if (matched && predicate(item)) return true;
            }
            return false;
        }

        public bool HasActivityValue(TargetIdentity target) =>
            AnyEntryFor(target, item => item["active"] != null && item["active"].Type != JTokenType.Null, matchStructure: true);
        public bool IsChanged(TargetIdentity target) => AnyEntryFor(target, _ => true, matchStructure: true);
        public object Resolve(TargetIdentity target) {
            try { return engine.ResolveUnique(target); }
            catch (InvalidOperationException) { return null; }
        }
        public DependentOutput OutputOf(object resolved) { return engine.Output(resolved); }
        sealed class ResolvedObservation { internal object Target; }
        readonly ConditionalWeakTable<SceneObservation, ResolvedObservation> resolvedObservations = new ConditionalWeakTable<SceneObservation, ResolvedObservation>();
        internal DependentOutput InspectedOutput(SceneObservation inspected, out string problem) {
            problem = null;
            try {
                if (!resolvedObservations.TryGetValue(inspected, out var cached)) {
                    cached = new ResolvedObservation { Target = Resolve(inspected.Identity) };
                    resolvedObservations.Add(inspected, cached);
                }
                return OutputOf(cached.Target);
            } catch (Exception e) { problem = PatcherLog.Reason(e, useBaseException: true); return DependentOutput.None; }
        }
        public Outcome RetryOutput(TargetIdentity target, InspectedTarget inspected = null) {
            var outcome = new Outcome();
            try {
                var resolved = engine.ResolveUnique(target);
                inspected?.Validate(scene, target, resolved);
                outcome.ResolvedTarget = resolved;
                if (engine.Output(resolved).Outstanding.Count == 0) throw new InvalidOperationException("There is no pending output to retry");
                scene.RetryOutput(resolved);
                var output = engine.Output(resolved);
                if (output.Error != null) throw new InvalidOperationException(output.Error);
                outcome.Applied = true;
            } catch (Exception e) { Fail(outcome, e); }
            return outcome;
        }

        public Outcome Edit(TargetIdentity target, Placement placement, bool? active) { return Edit(target, placement, active, null); }
        public Outcome Edit(TargetIdentity target, Placement placement, bool? active, InspectedTarget inspected) {
            return Edit(target, placement, active, inspected, null);
        }
        Outcome IPlacementEditor.EditPlacement(TargetIdentity target, Placement placement, InspectedTarget inspected, Action? validateBeforeMutation) =>
            Edit(target, placement, null, inspected, validateBeforeMutation);
        // Re-validate after file/state callbacks inside the same restoration boundary.
        public Outcome Edit(TargetIdentity target, Placement placement, bool? active, InspectedTarget inspected, Action validateBeforeMutation) {
            return Change("Edit scene object", target, inspected, existing => {
                if (placement == null && active == null) throw new InvalidOperationException("Nothing to change");
                if (placement != null) PatchEngine.CheckPlacement(placement.Position, placement.Rotation);
                if (existing != null) PatchEngine.Parse(existing);
                var following = existing == null ? null : PatchEngine.Parse(existing).State.Placement?.Following;
                JObject nextPlacement = placement != null
                    ? (following != null ? PlacementJson(FollowingPlacement.Relative(following.Anchor, TrackPose(following.Anchor), placement.Position, placement.Rotation)) : FixedJson(Recorded(target, placement)))
                    : (JObject)existing?["placement"]?.DeepClone();
                return WithPlacement(target, existing, nextPlacement, active, preserveStarter: true);
            }, validateBeforeMutation);
        }
        // Converts between map coordinates and recorded frame-relative coordinates via SceneTargetHandler.
        Placement Recorded(TargetIdentity target, Placement inMap) =>
            scene.Recorded(engine.ResolveUnique(target), inMap);
        Placement CurrentInMap(TargetIdentity target) {
            var resolved = engine.ResolveUnique(target);
            return scene.InMap(resolved, scene.Read(resolved).Placement);
        }
        public Outcome Follow(TargetIdentity target, FollowAnchor anchor, InspectedTarget inspected = null, Action validateBeforeMutation = null) {
            return Change("Follow track", target, inspected, existing => {
                if (anchor == null) throw new InvalidOperationException("Select a track or endpoint to follow.");
                if (existing != null) PatchEngine.Parse(existing);
                var current = CurrentInMap(target);
                PatchEngine.CheckPlacement(current?.Position, current?.Rotation);
                var following = FollowingPlacement.Relative(anchor, TrackPose(anchor), current.Position, current.Rotation);
                return WithPlacement(target, existing, PlacementJson(following));
            }, validateBeforeMutation, "follow-");
        }
        public IReadOnlyList<string> Changes(TargetIdentity target) {
            if (scenePatchFile == null || target == null) return new string[0];
            try {
                var resolved = engine.ResolveUnique(target);
                var own = Own(resolved);
                if (own.Count != 1) return new string[0];
                var failure = NotAppliedOf(ScenePatchFile.Key(own[0]));
                if (failure != null) return new[] { FailureLabels.Of(failure.Kind) + ". " + ScenePatchFile.Sentence(failure.Reason) + "." };
                var state = engine.RecordedState(resolved, PatchEngine.Parse(own[0]).State);
                var createsObject = own[0][ModObjects.SourceMember] != null;
                var added = createsObject || ModObjects.MadeBy(target.Path, ModId);
                var placement = createsObject ? null : state.Placement;
                // The file holds a part's placement in its group's frame; the readout compares map positions, as the Placement tab shows them.
                if (placement != null && placement.Following == null)
                    placement = scene.InMap(resolved, placement);
                var lines = ChangeLines(state, engine.Underlying(resolved), placement, added).ToList();
                if (state.CrossingBell != null) {
                    var choice = scene.BellOptions(resolved).FirstOrDefault(option => option.Identifier == state.CrossingBell);
                    lines.Add("Bell sound: " + (choice?.Name ?? CrossingBellChoice.Label(state.CrossingBell)));
                }
                return lines;
            } catch (InvalidOperationException) { return new string[0]; }
        }
        public static IReadOnlyList<string> ChangeLines(ObjectState state, ObjectState before) => ObjectStateFormatter.ChangeLines(state, before, state?.Placement, false);
        static IReadOnlyList<string> ChangeLines(ObjectState state, ObjectState before, Placement placement, bool added) => ObjectStateFormatter.ChangeLines(state, before, placement, added);
        public FollowingPlacement FollowingOf(TargetIdentity target) {
            if (scenePatchFile == null) return null;
            try {
                var resolved = engine.ResolveUnique(target);
                var own = Own(resolved);
                return own.Count == 1 ? PatchEngine.Parse(own[0]).State.Placement?.Following : null;
            } catch (InvalidOperationException) { return null; }
        }
        public bool HasFollowingPlacement => scenePatchFile != null && Blocked == null && scenePatchFile.Items
            .Any(RecordsFollowingPlacement);
        // Edited pads also need updates when their track curve changes under fixed placement.
        public bool HasTrackUpdates => scenePatchFile != null && Blocked == null && scenePatchFile.Items
            .Any(m => RecordsFollowingPlacement(m) || MayTargetPad(m["target"] as JObject));
        static bool RecordsFollowingPlacement(JObject item) =>
            (item["placement"] as JObject)?["mode"]?.Type == JTokenType.String && (string)item["placement"]["mode"] == PatchEngine.FollowingPlacementMode;
        static bool MayTargetPad(JObject target) => target != null && (target["structure"]?.Type == JTokenType.String
            ? (string)target["structure"] == CrossingPadScene.Structure
            : target["structure"] == null && target["component"]?.Type == JTokenType.String && (string)target["component"] == SceneObjectRules.Marker);
        public Outcome StopFollowing(TargetIdentity target, InspectedTarget inspected = null) {
            return Change("Stop following track", target, inspected, existing => {
                if (existing == null || PatchEngine.Parse(existing).State.Placement?.Following == null) throw new InvalidOperationException("The edited mod doesn't set a following placement for this object");
                var current = CurrentInMap(target);
                return WithPlacement(target, existing, FixedJson(Recorded(target, PatchEngine.CheckPlacement(current.Position, current.Rotation))));
            });
        }
        JObject WithPlacement(TargetIdentity target, JObject existing, JObject placement, bool? active = null, bool preserveStarter = false) {
            var value = new JObject { ["target"] = existing?["target"] ?? TargetJson(target) };
            if (existing?[ReplacementMarkerIds.Member] != null) value[ReplacementMarkerIds.Member] = existing[ReplacementMarkerIds.Member].DeepClone();
            if (placement != null) value["placement"] = placement;
            if (active != null) value["active"] = active.Value;
            else if (existing?["active"] != null) value["active"] = existing["active"].DeepClone();
            if (existing?["relationships"] != null) value["relationships"] = existing["relationships"].DeepClone();
            if (existing?[CrossingPadScene.LengthMember] != null) value[CrossingPadScene.LengthMember] = existing[CrossingPadScene.LengthMember].DeepClone();
            if (preserveStarter && existing?["starterPlacement"] != null) value["starterPlacement"] = existing["starterPlacement"].DeepClone();
            value["dependsOn"] = existing?["dependsOn"]?.DeepClone() ?? new JArray();
            return value;
        }
        TrackPose TrackPose(FollowAnchor anchor) {
            var tracks = scene as ITrackPoseScene ?? (scene as SceneCapabilities)?.Tracks;
            if (tracks == null) throw new InvalidOperationException("Following placement is unavailable in this scene");
            return tracks.TrackPose(anchor);
        }
        internal static JObject FixedJson(Placement placement) => FixedJson(placement.Position, placement.Rotation, placement.SeparatePart);
        static JObject FixedJson(IReadOnlyList<double> position, IReadOnlyList<double> rotation, bool? separatePart = null) {
            var value = new JObject { ["mode"] = "fixed", ["position"] = new JArray(position.Cast<object>().ToArray()), ["rotation"] = new JArray(rotation.Cast<object>().ToArray()) };
            if (separatePart.HasValue) value[Placement.SeparatePartMember] = separatePart.Value;
            return value;
        }
        static JObject PlacementJson(FollowingPlacement following) {
            PatchEngine.CheckPlacement(following.Offset, following.Rotation);
            var anchor = following.Anchor;
            var json = new JObject { ["type"] = PatchEngine.TrackAnchorType };
            if (anchor.Node != null) json["node"] = anchor.Node;
            else { json["segment"] = anchor.Location.Segment; json["end"] = anchor.Location.End; json["distance"] = anchor.Location.Distance; }
            return new JObject { ["mode"] = PatchEngine.FollowingPlacementMode, ["anchor"] = json,
                ["offset"] = new JArray(following.Offset.Cast<object>().ToArray()), ["rotation"] = new JArray(following.Rotation.Cast<object>().ToArray()) };
        }
        // Caches resolved targets between reconciliations (4/sec) when liveness is supported, refreshing every 40 runs; mutations always resolve fresh.
        readonly Dictionary<string, KeyValuePair<object, int>> reconciled = new Dictionary<string, KeyValuePair<object, int>>(StringComparer.Ordinal);
        const int ReconcileResolveInterval = 40;
        int reconciliations;
        object ReconcileTarget(TargetIdentity identity) {
            var key = identity.Text;
            if (scene.HasLiveness && reconciled.TryGetValue(key, out var known) && reconciliations - known.Value < ReconcileResolveInterval && scene.IsLive(known.Key, identity)) return known.Key;
            reconciled.Remove(key);
            var resolved = engine.ResolveFresh(identity);
            reconciled[key] = new KeyValuePair<object, int>(resolved, reconciliations);
            return resolved;
        }
        public static string FollowLogLine(string key, Outcome outcome) =>
            "Modification " + key + " at " + (outcome.Target?.Path ?? "an unresolved target")
            + (outcome.UpdatesPadGeometry
                ? (outcome.Applied ? " updated its crossing pad geometry" : " could not update its crossing pad geometry: " + outcome.Error)
                : (outcome.Applied ? " followed its track" : " could not follow its track: " + outcome.Error));
        public IReadOnlyList<KeyValuePair<string, Outcome>> ReconcileFollowingAndPads() {
            reconciliations++;
            engine.ResolveOverride = ReconcileTarget;
            try { return ReconcileFollowing(); }
            finally { engine.ResolveOverride = null; }
        }
        IReadOnlyList<KeyValuePair<string, Outcome>> ReconcileFollowing() {
            var results = new List<KeyValuePair<string, Outcome>>();
            if (scenePatchFile == null || Blocked != null) return results;
            var items = scenePatchFile.Items.ToList();
            foreach (var stale in heldTargets.Keys.Where(k => !items.Any(i => ReferenceEquals(i, heldTargets[k].Item))).ToList()) heldTargets.Remove(stale);
            foreach (var item in items) {
                PatchEngine.Modification parsed;
                try { parsed = PatchEngine.Parse(item); } catch (InvalidOperationException) { continue; }
                var following = parsed.State.Placement?.Following != null;
                if (!following && !MayTargetPad(item["target"] as JObject)) continue;
                if (Current(item, parsed, items)) continue;
                var held = HeldUpdate(item, parsed, items);
                if (held != null) { results.Add(new KeyValuePair<string, Outcome>(parsed.Id, held)); continue; }
                object resolved;
                try { resolved = engine.ResolveUnique(parsed.Identity); } catch (InvalidOperationException) { heldTargets.Remove(parsed.Id); continue; }
                try { engine.CheckModificationPlacement(resolved, parsed); } catch (InvalidPatchDefinitionException) { continue; }
                if (!following && !scene.IsCrossingPad(resolved)) {
                    heldTargets.Remove(parsed.Id);
                    continue;
                }
                heldTargets[parsed.Id] = new Held { Item = item, Target = resolved };
                var outcome = new Outcome { ResolvedTarget = resolved, Target = parsed.Identity, UpdatesPadGeometry = !following };
                var report = true;
                try {
                    if (engine.IsUnsafe(resolved)) throw engine.Guarded(resolved, "Cleanup for this object could not be verified. "
                        + (following ? "Click Recheck or reload the Map Editor before following the track again." : WindowGuidance.RecheckBeforeEditing));
                    var mapContext = scene.MapIds.ToArray();
                    scene.Preflight(resolved);
                    var prior = scene.Read(resolved);
                    var desired = following ? engine.Desired(scenePatchFile.Modifications, resolved, scenePatchFileKey) : prior;
                    // A placement that already agrees can still leave derived state, such as a pad's generated geometry, behind its track.
                    if (Same(prior, desired) && scene.DerivedProblem(resolved, desired) == null) { report = false; continue; }
                    engine.GuardMutation(parsed.Identity, resolved, mapContext, null);
                    ApplyTrackUpdate(resolved, prior, desired, following);
                    outcome.Applied = true;
                } catch (Exception e) { Fail(outcome, e); }
                finally { if (report) results.Add(new KeyValuePair<string, Outcome>(parsed.Id, outcome)); }
            }
            return results;
        }
        sealed class Held { internal JObject Item; internal object Target; }
        readonly Dictionary<string, Held> heldTargets = new Dictionary<string, Held>(StringComparer.Ordinal);
        // Fast-path check avoiding full scan/preflight when held target and state still match.
        bool Current(JObject item, PatchEngine.Modification parsed, List<JObject> items) {
            if (!heldTargets.TryGetValue(parsed.Id, out var held) || !ReferenceEquals(held.Item, item)) return false;
            try {
                if (!scene.StillIdentifies(held.Target, parsed.Identity) || engine.IsUnsafe(held.Target)) return false;
                var key = TargetKey(item);
                if (items.Count(i => !ReferenceEquals(i, item) && TargetKey(i) == key) != 0) return false;
                var prior = scene.Read(held.Target);
                var desired = parsed.State.Placement?.Following != null ? FollowDesired(held.Target, parsed) : prior;
                if (!Same(prior, desired)) return false;
                return scene.DerivedProblem(held.Target, desired) == null;
            } catch (Exception) { return false; }
        }
        // Fast-path placement-only update (e.g. during track drag) when non-placement state matches.
        Outcome HeldUpdate(JObject item, PatchEngine.Modification parsed, List<JObject> items) {
            if (!heldTargets.TryGetValue(parsed.Id, out var held) || !ReferenceEquals(held.Item, item)) return null;
            if (!scene.HasPlacementPreflight) return null;
            object target = held.Target; ObjectState desired, prior;
            var following = parsed.State.Placement?.Following != null;
            try {
                if (!scene.StillIdentifies(target, parsed.Identity) || engine.IsUnsafe(target)) return null;
                var key = TargetKey(item);
                if (items.Count(i => !ReferenceEquals(i, item) && TargetKey(i) == key) != 0) return null;
                prior = scene.Read(target);
                desired = following ? FollowDesired(target, parsed) : prior;
                if (prior.Active != desired.Active || prior.MarkerId != desired.MarkerId || prior.CrossingBell != desired.CrossingBell || !MarkerBinding.Same(prior.Marker, desired.Marker) || !CrossingCoverage.Same(prior.Coverage, desired.Coverage) || !StarterSetting.Same(prior.Starter, desired.Starter)) return null;
                scene.PreflightPlacement(target);
            } catch (Exception) { return null; }
            var outcome = new Outcome { ResolvedTarget = target, Target = parsed.Identity, UpdatesPadGeometry = !following };
            try {
                ApplyTrackUpdate(target, prior, desired, following);
                outcome.Applied = true;
            } catch (Exception e) { Fail(outcome, e); }
            return outcome;
        }
        void ApplyTrackUpdate(object target, ObjectState prior, ObjectState desired, bool following) {
            // Capture old mesh for curve-only pad updates so restoration cannot skip mesh verification.
            var snapshot = following ? null : scene.Capture(target);
            try {
                ApplyAndVerify(target, desired, (t, d) => FollowUpdate(t, following ? d : d.At(null)));
            } catch (Exception e) {
                var failure = following ? "Following the track failed. " : "Rebuilding the crossing pad failed. ";
                if (TryRestoreAndDescribe(target, prior, () => {
                    var ok = following ? ExecuteFollowRestore(target, prior) : scene.Restore(target, snapshot);
                    return ok && Same(scene.Read(target), prior);
                }, out var left))
                    throw FailureWithReason(FailureKind.Restored, failure + "The object is back as it was. Reason: ", e);
                throw FailureWithReason(FailureKind.IncompleteCleanup, failure + "Cleanup could not be verified. Reason: ", e, left);
            }
        }
        bool ExecuteFollowRestore(object target, ObjectState prior) { FollowUpdate(target, prior); return true; }
        ObjectState FollowDesired(object target, PatchEngine.Modification parsed) {
            var underlying = engine.Underlying(target);
            var marker = engine.StoredBinding(target, parsed.State.Marker) ?? underlying.Marker;
            return engine.Evaluate(new ObjectState(parsed.State.Placement, parsed.State.Active ?? underlying.Active, marker, CrossingCoverage.Overlay(underlying.Coverage, parsed.State.Coverage), StarterSetting.Overlay(underlying.Starter, parsed.State.Starter)).WithMarkerId(parsed.State.MarkerId ?? underlying.MarkerId).WithPadLength(parsed.State.PadLength ?? underlying.PadLength));
        }
        void FollowUpdate(object target, ObjectState state) => scene.ApplyFollowUpdate(target, state);
        static string TargetKey(JObject item) {
            var target = item["target"] as JObject;
            return target == null ? null : (string)target["scene"] + "\n" + (string)target["path"] + "\n" + (string)target["component"] + "\n" + (string)target[TargetIdentity.PadMarkerMember]
                + "\n" + target[TargetIdentity.MarkerIdMember]?.ToString(Newtonsoft.Json.Formatting.None) + "\n" + target[TargetIdentity.MapPositionMember]?.ToString(Newtonsoft.Json.Formatting.None);
        }
        static JObject CloneOrCreate(TargetIdentity target, JObject existing) {
            var value = existing == null ? new JObject { ["target"] = TargetJson(target) } : (JObject)existing.DeepClone();
            if (value["dependsOn"] == null) value["dependsOn"] = new JArray();
            return value;
        }
        static JObject SetRelationship(TargetIdentity target, JObject existing, string relation, JToken content, string missingMessage) {
            if (existing != null) PatchEngine.Parse(existing);
            var value = existing == null ? new JObject { ["target"] = TargetJson(target) } : (JObject)existing.DeepClone();
            var relationships = value["relationships"] as JObject;
            if (content == null) {
                if (relationships?[relation] == null) throw new InvalidOperationException(missingMessage);
                relationships.Remove(relation);
                if (!relationships.HasValues) value.Remove("relationships");
                return Empty(value) ? null : value;
            }
            if (relationships == null) value["relationships"] = relationships = new JObject();
            relationships[relation] = content;
            if (value["dependsOn"] == null) value["dependsOn"] = new JArray();
            return value;
        }
        public Outcome Bind(TargetIdentity target, MarkerBinding binding) { return Bind(target, binding, null); }
        public Outcome Bind(TargetIdentity target, MarkerBinding binding, InspectedTarget inspected) {
            binding = StoredBinding(target, binding);
            return Change(binding == null ? "Clear track binding" : "Edit track binding", target, inspected, existing =>
                SetRelationship(target, existing, "trackMarker",
                    binding == null ? null : binding.IsDetached ? new JObject { ["detach"] = true } : LocationJson(binding.Location),
                    "This mod doesn't set a track binding for this object"),
                null, "bind-");
        }
        public Outcome SetPadLength(TargetIdentity target, double? length, InspectedTarget inspected = null) {
            return Change(length.HasValue ? "Edit pad length" : "Clear pad length", target, inspected, existing => {
                if (existing != null) PatchEngine.Parse(existing);
                var value = CloneOrCreate(target, existing);
                if (!length.HasValue) {
                    if (!value.Remove(CrossingPadScene.LengthMember)) throw new InvalidOperationException("This mod doesn't set a length for this pad.");
                    return Empty(value) ? null : value;
                }
                CrossingPadScene.CheckedLength(length.Value);
                value[CrossingPadScene.LengthMember] = length.Value;
                return value;
            }, null, "pad-length-");
        }
        public bool HasPadLength(TargetIdentity target) => Own(engine.ResolveUnique(target)).Any(item => item[CrossingPadScene.LengthMember] != null);
        MarkerBinding StoredBinding(TargetIdentity target, MarkerBinding binding) {
            if (binding?.Location?.End != "b" || target?.Structure != CrossingPadScene.Structure) return binding;
            try {
                return engine.StoredBinding(engine.ResolveUnique(target), binding);
            } catch (Exception) { return binding; }
        }
        // The last ID Generate filled in for each marker, so an applied edit can tell a replaced ID prefix from a typed ID.
        readonly ConditionalWeakTable<object, string> generatedMarkerIds = new ConditionalWeakTable<object, string>();
        public Outcome SetMarkerId(TargetIdentity target, string id, InspectedTarget inspected) {
            object marker = null;
            try { marker = id == null ? null : engine.ResolveUnique(target); } catch (Exception) { }
            var generated = marker != null && generatedMarkerIds.TryGetValue(marker, out var drawn) ? drawn : id == null ? null : MarkerIdOf(target);
            var outcome = ChangeMarkerId(target, id, inspected);
            if (outcome.Applied && id != null) {
                if (marker != null) generatedMarkerIds.Remove(marker);
                outcome.Notice = IdPrefix.Learn(generated, id);
            }
            return outcome;
        }
        Outcome ChangeMarkerId(TargetIdentity target, string id, InspectedTarget inspected) {
            return Change(id == null ? "Clear marker ID" : "Set marker ID", target, inspected, existing => {
                if (existing != null) PatchEngine.Parse(existing);
                // Setting the underlying ID acts as clearing (same refusals); mod-object markers must keep a replacement ID.
                var modObject = existing?[ModObjects.SourceMember] != null;
                if (modObject && id == null) throw new InvalidOperationException(ModObjects.KeepsMarkerId);
                var clearing = !modObject && (id == null || (existing?[ReplacementMarkerIds.Member] != null && id == engine.Underlying(engine.ResolveUnique(target))?.MarkerId));
                if (clearing) {
                    if (existing?[ReplacementMarkerIds.Member] == null) throw new InvalidOperationException("This mod doesn't set a replacement ID for this marker.");
                    var rest = (JObject)existing.DeepClone();
                    rest.Remove(ReplacementMarkerIds.Member);
                    // Only entries remaining in the file need checking here; full removal hits CheckDependentsBeforeRemoval.
                    var dependents = Empty(rest) ? new List<string>() : Dependents(ScenePatchFile.Key(existing));
                    if (dependents.Count != 0) throw new InvalidPatchDefinitionException(ReplacementMarkerIds.DependentRefusal(dependents));
                    if (!Empty(rest)) {
                        var state = PatchEngine.Parse(rest).State;
                        if (state.Active.HasValue || state.Marker != null || state.Starter?.Track != null || state.Placement?.Following != null) {
                            var resolved = engine.ResolveUnique(target);
                            var underlying = engine.Underlying(resolved)?.MarkerId;
                            var user = underlying == null || !scene.SupportsMarkerId ? null : scene.MarkerIdUsers(resolved, underlying).FirstOrDefault();
                            if (user != null) throw new InvalidPatchDefinitionException(ReplacementMarkerIds.ClearRefusal(underlying, user));
                        }
                    }
                    return Empty(rest) ? null : rest;
                }
                var problem = ReplacementMarkerIds.Problem(id);
                if (problem != null) throw new InvalidPatchDefinitionException(problem);
                var value = existing == null ? new JObject { ["target"] = TargetJson(target) } : (JObject)existing.DeepClone();
                value[ReplacementMarkerIds.Member] = id;
                if (value["dependsOn"] == null) value["dependsOn"] = new JArray();
                return value;
            }, null, "marker-id-", replacementId: id);
        }
        public Outcome SetTeleportName(TargetIdentity target, string name, InspectedTarget inspected) {
            name = name?.Trim();
            if (name?.Length == 0) name = null;
            return Change(name == null ? "Clear teleport name" : "Set teleport name", target, inspected, existing => {
                if (existing?[ModObjects.SourceMember] == null || !ModObjects.TakesTeleportName(target?.Structure)) throw new InvalidPatchDefinitionException(ModObjects.TeleportNameOnlySpawnPoints);
                var problem = ModObjects.TeleportNameProblem(name);
                if (problem != null) throw new InvalidPatchDefinitionException(problem);
                var value = (JObject)existing.DeepClone();
                if (name == null) value.Remove(ModObjects.TeleportNameMember); else value[ModObjects.TeleportNameMember] = name;
                return value;
            }, null, "teleport-name-");
        }
        public string TeleportNameOf(TargetIdentity target) {
            var key = ModObjectOperations.ModObjectKey(this, target);
            var token = key == null ? null : scenePatchFile.Modifications[key]?[ModObjects.TeleportNameMember];
            return token?.Type == JTokenType.String ? (string)token : null;
        }
        void NameModObject(object target, JObject entry) {
            if (entry?[ModObjects.SourceMember] == null || !(entry["target"] is JObject made) || made["structure"]?.Type != JTokenType.String || !ModObjects.TakesTeleportName((string)made["structure"])) return;
            var token = entry[ModObjects.TeleportNameMember];
            engine.Name(target, token?.Type == JTokenType.String ? (string)token : null);
        }
        public string MarkerIdOf(TargetIdentity target) {
            try { return scene.Read(engine.ResolveUnique(target))?.MarkerId; } catch (Exception) { return null; }
        }
        public bool HasMarkerId(TargetIdentity target) => AnyEntryFor(target, item => item[ReplacementMarkerIds.Member] != null);
        public string UnderlyingMarkerId(TargetIdentity target) {
            try { return engine.Underlying(engine.ResolveUnique(target))?.MarkerId; } catch (Exception) { return null; }
        }
        public string RepairedMarkerId(TargetIdentity target) {
            var underlying = UnderlyingMarkerId(target);
            var current = MarkerIdOf(target);
            return underlying != null && current != null && underlying != current && MarkerIdUsers(target, underlying).Any(name => name != ReplacementMarkerIds.ForeignOwner) ? underlying : null;
        }
        public IReadOnlyList<string> MarkerIdUsers(TargetIdentity target, string id) {
            try { return scene.SupportsMarkerId && id != null ? scene.MarkerIdUsers(engine.ResolveUnique(target), id) : Array.Empty<string>(); } catch (Exception) { return Array.Empty<string>(); }
        }
        // Matches Commit pre-mutation checks without mutating; underlying ID passes (clears via SetMarkerId refusals).
        public string? MarkerIdRefusal(TargetIdentity target, string? id) {
            if (!scene.SupportsMarkerId) return ReplacementMarkerIds.Problem(id) ?? ReplacementMarkerIds.NotSupported;
            try {
                var resolved = engine.ResolveUnique(target);
                if (id == engine.Underlying(resolved)?.MarkerId) return null;
                var existing = scenePatchFile == null ? null : Own(resolved).FirstOrDefault();
                return MarkerIdClaims.Refusal(id, FileMarkerIds(existing), engine.OtherMarkerIdClaims(scenePatchFileKey))
                    ?? ReplacementMarkerIds.CheckUse(scene, resolved, id);
            } catch (Exception e) {
                return PatcherLog.Reason(e, useBaseException: true);
            }
        }
        public string GenerateMarkerId(TargetIdentity target, Func<int, int> next, out string reason) {
            if (!scene.SupportsMarkerId) { reason = ReplacementMarkerIds.NotSupported; return null; }
            object resolved;
            string underlying;
            Dictionary<string, List<PatchSource>> other;
            try {
                resolved = engine.ResolveUnique(target);
                underlying = engine.Underlying(resolved)?.MarkerId;
                other = engine.OtherMarkerIdClaims(scenePatchFileKey);
            } catch (Exception e) { reason = PatcherLog.Reason(e); return null; }
            var file = FileMarkerIds();
            var generated = ReplacementMarkerIds.Generate(next, id =>
                id == underlying ? ReplacementMarkerIds.UsedBy(id, id)
                : MarkerIdClaims.Refusal(id, file, other) ?? ReplacementMarkerIds.CheckUse(scene, resolved, id), out reason);
            if (generated != null) { generatedMarkerIds.Remove(resolved); generatedMarkerIds.Add(resolved, generated); }
            return generated;
        }

        internal HashSet<string> FileMarkerIds(JObject except = null) => new HashSet<string>(
            (scenePatchFile?.Items ?? Enumerable.Empty<JObject>()).Where(item => !ReferenceEquals(item, except))
                .SelectMany(MarkerIdClaims.Declarations), StringComparer.Ordinal);

        internal void CheckMarkerIdDeclarations(JObject current, JObject value) {
            if (value == null) return;
            var ids = MarkerIdClaims.Declarations(value).Except(current == null ? Enumerable.Empty<string>() : MarkerIdClaims.Declarations(current), StringComparer.Ordinal).ToArray();
            if (ids.Length == 0) return;
            var file = FileMarkerIds(current);
            var other = engine.OtherMarkerIdClaims(scenePatchFileKey);
            foreach (var id in ids) {
                var refusal = MarkerIdClaims.Refusal(id, file, other);
                if (refusal != null) throw new InvalidPatchDefinitionException(refusal);
            }
        }
        public Outcome SetConstructionSegments(TargetIdentity target, IReadOnlyList<string> ids, InspectedTarget inspected, bool detach = false) {
            return Change(ids == null && !detach ? "Clear construction segments" : "Edit construction segments", target, inspected, existing =>
                SetRelationship(target, existing, "constructionSegments",
                    ids == null && !detach ? null : detach ? new JObject { ["detach"] = true } : new JObject { ["segments"] = new JArray(ConstructionSegments.Of(ids).Sorted.Select(id => (JToken)id).ToArray()) },
                    "This mod doesn't set construction segments for this object."),
                null, "segments-");
        }
        public Outcome Cover(TargetIdentity target, string circuit, CircuitCoverage coverage) { return Cover(target, circuit, coverage, null); }
        public Outcome Cover(TargetIdentity target, string circuit, CircuitCoverage coverage, InspectedTarget inspected) {
            return Change(coverage == null ? "Clear crossing coverage" : "Edit crossing coverage", target, inspected, existing => CoverageValue(target, existing, circuit, coverage, false), null, "cover-");
        }
        public Outcome AddDetection(TargetIdentity target, string id, CircuitCoverage tracks, InspectedTarget inspected = null) {
            return Change("Add crossing detection", target, inspected, existing => {
                if (tracks == null || tracks.Kind != CircuitKind.Added) throw new InvalidOperationException("The detection addition needs an approach A span, an island span, and an approach B span. " + WindowGuidance.SelectSpanTracks);
                return CoverageValue(target, existing, id, tracks, true);
            }, null, "cover-");
        }
        public Outcome DeleteDetection(TargetIdentity target, string id, InspectedTarget inspected = null) {
            return Change("Delete crossing detection", target, inspected, existing => CoverageValue(target, existing, id, null, true), null, "cover-");
        }
        public CoveragePreview PreviewAddition(TargetIdentity target, string id, CircuitCoverage tracks, InspectedTarget inspected = null) {
            if (tracks != null && tracks.Kind != CircuitKind.Added) return new CoveragePreview(Array.Empty<string>(), "The detection addition needs an approach A span, an island span, and an approach B span. " + WindowGuidance.SelectSpanTracks);
            return Preview(target, id, tracks, inspected, true);
        }
        public ConstructionSegments ConstructionSegmentsOf(TargetIdentity target) {
            var resolved = engine.ResolveUnique(target);
            return scene.Read(resolved).Segments;
        }
        public bool HasTrackBinding(TargetIdentity target) => AnyEntryFor(target, item => item["relationships"]?["trackMarker"] != null);
        public bool HasConstructionSegments(TargetIdentity target) => AnyEntryFor(target, item => item["relationships"]?["constructionSegments"] != null);
        public CrossingCoverage Coverage(TargetIdentity target) {
            var resolved = engine.ResolveUnique(target);
            scene.Preflight(resolved);
            return scene.Read(resolved).Coverage ?? throw new InvalidOperationException("This object has no crossing coverage");
        }
        // A generated detection addition ID has the generated ID form, with the code letter of the game's own track span IDs
        // (Core.IdGenerator.TrackSpans, such as P6id); null when no unused ID turns up.
        public const string DetectionIdCodeLetter = "P";
        static readonly Random DetectionIdRandom = new Random();
        public string NewDetectionId(Func<int, int> next = null) {
            var used = new HashSet<string>(scenePatchFile?.Items.SelectMany(PatchEngine.AdditionIds) ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
            return ReplacementMarkerIds.Generate(next ?? DetectionIdRandom.Next, id => used.Contains(id) ? "Detection addition " + id + " already exists." : null, DetectionIdCodeLetter, out _);
        }
        public CoveragePreview PreviewCoverage(TargetIdentity target, string circuit, CircuitCoverage coverage, InspectedTarget inspected = null) => Preview(target, circuit, coverage, inspected, false);
        CoveragePreview Preview(TargetIdentity target, string circuit, CircuitCoverage coverage, InspectedTarget inspected, bool addition) {
            try {
                if (Blocked != null) throw new InvalidOperationException(Blocked);
                var resolved = engine.ResolveUnique(target);
                inspected?.Validate(scene, target, resolved);
                if (engine.IsUnsafe(resolved)) throw engine.Guarded(resolved, "Cleanup for this object could not be verified. " + WindowGuidance.RecheckBeforeEditing);
                scene.Preflight(resolved);
                var own = Own(resolved);
                if (own.Count > 1) throw new InvalidOperationException(SeveralModifications);
                var existing = own.FirstOrDefault();
                var current = scene.Read(resolved).Coverage;
                if (!addition && coverage == null && current?[circuit] != null && current[circuit].Kind != CircuitKind.Added) {
                    if (existing != null) PatchEngine.Parse(existing);
                    var circuits = existing?["relationships"]?["crossingCoverage"]?["circuits"] as JObject;
                    if (circuits?.Property(circuit) == null)
                        return new CoveragePreview(CrossingCoverage.Describe(current, current), null, unchanged: true);
                }
                var value = Normalised(existing, CoverageValue(target, existing, circuit, coverage, addition), engine.Underlying(resolved));
                if (value != null) engine.CheckRelationships(resolved, PatchEngine.Parse(value, scenePatchFileKey, existing == null ? null : ScenePatchFile.Key(existing)).State);
                if (value != null && existing != null) {
                    if (value.Parent != null) value = (JObject)value.DeepClone();
                    PreservingJson.KeepStoredPrecision(existing, value);
                }
                var unchanged = value == null ? existing == null : existing != null && PreservingJson.SameModification(existing, value);
                var key = existing == null ? NewId(target, "cover-") : ScenePatchFile.Key(existing);
                var candidate = (JObject)scenePatchFile.Modifications.DeepClone();
                if (value == null) candidate.Remove(key); else candidate[key] = value;
                var desired = engine.Desired(candidate, resolved, scenePatchFileKey).Coverage;
                CheckEffectiveCoverage(resolved, desired);
                var circuitKey = addition ? DetectionAddition.Key(scenePatchFileKey, circuit) : circuit;
                return new CoveragePreview(CrossingCoverage.Describe(current, desired), null, unchanged,
                    ranges: unchanged ? null : desired?[circuitKey]?.CurrentRanges);
            } catch (Exception e) { return new CoveragePreview(Array.Empty<string>(), PatcherLog.Reason(e)); }
        }
        // Re-check effective coverage before mutation so removing one entry cannot leave a crossing without detection.
        internal void CheckEffectiveCoverage(object target, CrossingCoverage desired) {
            if (desired != null) engine.CheckRelationships(target, new ObjectState(null, null, null, desired));
        }
        JObject CoverageValue(TargetIdentity target, JObject existing, string circuit, CircuitCoverage coverage, bool addition) {
            if (String.IsNullOrWhiteSpace(circuit)) throw new InvalidOperationException(addition ? "Enter an ID for the detection addition." : "Select a circuit for this crossing.");
            if (coverage != null && coverage.Kind == CircuitKind.Native) throw new InvalidOperationException("To restore the circuit's original detection spans, clear the coverage set by this mod.");
            if (coverage != null && (coverage.Kind == CircuitKind.Added) != addition) throw new InvalidOperationException(addition ? "Select the tracks for the detection addition" : "For a native circuit, select tracks or detach the circuit. To cover extra tracks, add a detection addition.");
            if (existing != null) PatchEngine.Parse(existing);
            if (addition && coverage != null && scenePatchFile.Items.Any(m => !ReferenceEquals(m, existing) && PatchEngine.AdditionIds(m).Contains(circuit, StringComparer.Ordinal)))
                throw new InvalidOperationException("Addition ID " + circuit + " is already used by another modification in this scene patch file. " + WindowGuidance.ChooseAnotherId);
            var name = addition ? "additions" : "circuits";
            var value = existing == null ? new JObject { ["target"] = TargetJson(target) } : (JObject)existing.DeepClone();
            var relationships = value["relationships"] as JObject ?? new JObject();
            var crossing = relationships["crossingCoverage"] as JObject ?? new JObject();
            var entries = crossing[name] as JObject ?? new JObject();
            if (coverage == null && entries.Property(circuit) == null)
                throw new InvalidOperationException(
                    addition ? "Addition " + circuit + " isn't set by this mod for this crossing" : "Circuit " + circuit + " has no coverage set by this mod");
            if (coverage == null) entries.Remove(circuit); else entries[circuit] = CircuitJson(coverage);
            if (entries.Count == 0) crossing.Remove(name); else if (entries.Parent == null) crossing[name] = entries;
            if (crossing.Count == 0) relationships.Remove("crossingCoverage"); else if (crossing.Parent == null) relationships["crossingCoverage"] = crossing;
            if (!relationships.HasValues) value.Remove("relationships"); else if (relationships.Parent == null) value["relationships"] = relationships;
            if (value["dependsOn"] == null) value["dependsOn"] = new JArray();
            return Empty(value) ? null : value;
        }
        static JObject CircuitJson(CircuitCoverage coverage) {
            var value = new JObject();
            if (coverage.Kind == CircuitKind.Detached) { value["detach"] = true; return value; }
            for (var i = 0; i < 3; i++) value[CircuitCoverage.Roles[i]] = new JObject { ["from"] = LocationJson(coverage.Ranges[i].From), ["to"] = LocationJson(coverage.Ranges[i].To) };
            return value;
        }
        internal static JObject LocationJson(TrackLocation location) => new JObject { ["segment"] = location.Segment, ["end"] = location.End, ["distance"] = location.Distance };
        public string CrossingBell(TargetIdentity target) => scene.Read(engine.ResolveUnique(target)).CrossingBell;
        public string RecordedCrossingBell(TargetIdentity target) {
            if (scenePatchFile == null) return null;
            var own = Own(engine.ResolveUnique(target));
            return own.Count == 1 && own[0]["relationships"] is JObject relationships
                && relationships[CrossingBellChoice.Member] is JValue choice && choice.Type == JTokenType.String
                ? (string)choice : null;
        }
        public IReadOnlyList<CrossingBellOption> CrossingBellOptions(TargetIdentity target) {
            var resolved = engine.ResolveUnique(target);
            if (!scene.SupportsCrossingBellChoice || scene.Read(resolved).CrossingBell == null)
                return Array.Empty<CrossingBellOption>();
            return new[] {
                new CrossingBellOption(CrossingBellChoice.None, "None"),
                new CrossingBellOption(CrossingBellChoice.Default, "Default")
            }.Concat(scene.BellOptions(resolved)).ToArray();
        }
        public Outcome SetCrossingBell(TargetIdentity target, string identifier, InspectedTarget inspected = null) =>
            Change("Set crossing bell sound", target, inspected, existing => {
                var value = existing == null ? new JObject { ["target"] = TargetJson(target), ["dependsOn"] = new JArray() } : (JObject)existing.DeepClone();
                var relationships = value["relationships"] as JObject ?? new JObject();
                relationships[CrossingBellChoice.Member] = identifier;
                if (relationships.Parent == null) value["relationships"] = relationships;
                return value;
            }, prefix: "bell-");
        public Outcome ClearActivity(TargetIdentity target, InspectedTarget inspected = null) {
            return Change("Clear activity", target, inspected, existing => {
                if (existing?["active"] == null) throw new InvalidOperationException("This mod doesn't set activity for this object");
                PatchEngine.Parse(existing);
                var rest = (JObject)existing.DeepClone();
                rest.Remove("active");
                return Empty(rest) ? null : rest;
            });
        }
        static bool Empty(JObject value) => value["placement"] == null && value["active"] == null && value["relationships"] == null && value["starterPlacement"] == null && value[ReplacementMarkerIds.Member] == null && value[CrossingPadScene.LengthMember] == null;
        JObject SetStarterField(TargetIdentity target, JObject existing, string field, JToken content) {
            if (existing != null) PatchEngine.Parse(existing);
            var setup = StarterSetup(target);
            var value = CloneOrCreate(target, existing);
            var starter = value["starterPlacement"] as JObject ?? new JObject();
            starter["setup"] = setup;
            starter[field] = content;
            if (starter.Parent == null) value["starterPlacement"] = starter;
            return value;
        }
        public Outcome PlaceStarter(TargetIdentity target, TrackLocation location, InspectedTarget inspected = null) {
            return Change("Place starter marker", target, inspected, existing => {
                if (location == null) throw new InvalidOperationException("Select a location on the track.");
                return SetStarterField(target, existing, "track", LocationJson(location));
            }, null, "starter-");
        }
        public Outcome ClearStarterTrack(TargetIdentity target, InspectedTarget inspected = null) {
            return Change("Clear starter track location", target, inspected, existing => {
                if (existing?["starterPlacement"]?["track"] == null) throw new InvalidOperationException("This mod doesn't set a track location for this marker");
                PatchEngine.Parse(existing);
                var rest = (JObject)existing.DeepClone();
                var starter = (JObject)rest["starterPlacement"];
                starter.Remove("track");
                if (!starter.Properties().Any(p => p.Name != "setup")) rest.Remove("starterPlacement");
                return Empty(rest) ? null : rest;
            });
        }
        public Outcome SetStarterWreck(TargetIdentity target, bool wreck, InspectedTarget inspected = null) =>
            Change("Set starter wreck", target, inspected, existing => SetStarterField(target, existing, "wreck", wreck), null, "starter-");
        string StarterSetup(TargetIdentity target) {
            var setup = scene.Read(engine.ResolveUnique(target)).Starter?.Setup;
            if (setup != null) return setup;
            engine.CheckRelationships(engine.ResolveUnique(target), new ObjectState(null, null, null, null, new StarterSetting("", null)));
            throw new InvalidOperationException(StarterPlacements.NoReader);
        }
        public bool? StarterWreck(TargetIdentity target) {
            try { return scene.Read(engine.ResolveUnique(target)).Starter?.Wreck; } catch (Exception) { return null; }
        }
        public bool HasStarterTrack(TargetIdentity target) => AnyEntryFor(target, item => item["starterPlacement"]?["track"] != null);
        public bool HasStarterWreck(TargetIdentity target) => AnyEntryFor(target, item => item["starterPlacement"]?["wreck"] != null);
        public IReadOnlyList<double[]> StarterCut(TargetIdentity target, TrackLocation location) {
            try {
                var resolved = engine.ResolveUnique(target);
                location = location ?? scene.Read(resolved).Starter?.Track?.Location;
                return scene.StarterCut(resolved, location);
            } catch (Exception) { return Array.Empty<double[]>(); }
        }
        public Outcome Remove(TargetIdentity target) { return Remove(target, null); }
        public Outcome Remove(TargetIdentity target, InspectedTarget inspected) {
            var modObject = ModObjectOperations.ModObjectKey(this, target);
            if (modObject != null) return ModObjectOperations.RemoveModObject(this, target, modObject, inspected);
            return Change("Remove scene modification", target, inspected, existing => {
                if (existing == null) throw new InvalidOperationException("The edited mod has no modification for this object");
                PatchEngine.Parse(existing);
                return null;
            });
        }
        static readonly string[] RebuiltModObjectMembers = {
            ModObjects.SourceMember, ModObjects.DestinationControllerMember, ModObjects.TeleportNameMember
        };
        static readonly string[] PartModObjectMembers = {
            ModObjects.PartMarkerIdsMember, ModObjects.PartTrackLocationsMember
        };
        Outcome Change(string name, TargetIdentity target, InspectedTarget inspected, Func<JObject, JObject> next, Action validateBeforeMutation = null, string prefix = "place-", string replacementId = null) {
            var outcome = new Outcome();
            try {
                if (Blocked != null) throw new InvalidOperationException(Blocked);
                var resolved = engine.ResolveUnique(target);
                inspected?.Validate(scene, target, resolved);
                outcome.ResolvedTarget = resolved;
                if (engine.IsUnsafe(resolved)) throw engine.Guarded(resolved, "Cleanup for this object could not be verified. " + WindowGuidance.RecheckBeforeEditing);
                engine.Preflight(resolved, replacementId);
                var own = Own(resolved);
                if (own.Count > 1) throw new InvalidOperationException(SeveralModifications);
                var existing = own.FirstOrDefault();
                var ineffective = existing == null ? null : engine.IneffectiveReason(scenePatchFile.Modifications, ScenePatchFile.Key(existing), scenePatchFileKey);
                JObject value;
                try { value = next(existing); }
                catch (InvalidOperationException e) when (existing != null && e.Message.StartsWith("Unsupported", StringComparison.Ordinal)) {
                    throw new InvalidOperationException("This version of Scene Patcher doesn't recognize some content in the modification. It keeps the modification intact and blocks editing and removal");
                }
                // Preserve mod-object metadata when an edit rebuilds the modification from scratch.
                if (value != null && existing?[ModObjects.SourceMember] != null) {
                    if (value[ModObjects.SourceMember] == null) {
                        foreach (var member in RebuiltModObjectMembers) {
                            if (existing[member] == null) continue;
                            if (value.Parent != null) value = (JObject)value.DeepClone();
                            value[member] = existing[member].DeepClone();
                        }
                    }
                    if (value[ModObjects.SourceMember] != null) {
                        foreach (var member in PartModObjectMembers) {
                            if (existing[member] == null || value[member] != null) continue;
                            if (value.Parent != null) value = (JObject)value.DeepClone();
                            value[member] = existing[member].DeepClone();
                        }
                    }
                }
                var under = engine.Underlying(resolved);
                if (under?.Placement?.Frame != null && scene.MarkerGroup(resolved) != null)
                    under = under.At(scene.Recorded(resolved, under.Placement));
                var normal = Normalised(existing, value, under);
                outcome.Reverted = !ReferenceEquals(normal, value) || (value != null && normal != null && !PreservingJson.SameModification(normal, value));
                value = ModObjectOperations.WithModObjectDependency(this, WithIdDependencies(normal, resolved, existing), target);
                value = WithMarkerGroupDependency(value, resolved, existing);
                // Refuse edits to existing ineffective entries (removal remains allowed).
                if (value != null && ineffective != null)
                    throw new InvalidOperationException("Modification " + ScenePatchFile.Key(existing) + " is not effective because " + ineffective + ". Correct that first." + " Nothing was changed");
                if (value == null && existing != null) {
                    var key = ScenePatchFile.Key(existing);
                    CheckDependentsBeforeRemoval(key, MarkerGroupDependents(target, resolved, key, existing, null).Select(entry => entry.Key));
                }
                if (value != null && existing != null) {
                    if (value.Parent != null) value = (JObject)value.DeepClone();
                    PreservingJson.KeepStoredPrecision(existing, value);
                }
                if (value == null ? existing == null : existing != null && PreservingJson.SameModification(existing, value)) { outcome.Reverted = false; outcome.Applied = true; outcome.Unchanged = true; return outcome; }
                var slot = existing == null ? NewId(target, prefix) : ScenePatchFile.Key(existing);
                if (value != null) {
                    if (value.Parent != null) value = (JObject)value.DeepClone();
                    PreservingJson.KeepLiterals(existing, value);
                }
                Commit(target, resolved, inspected, slot, existing, value, validateBeforeMutation);
                RecordStep(name, slot, (g, kg) => Replay(name, slot, target, existing, g, kg));
                outcome.Applied = true;
            } catch (Exception e) { Fail(outcome, e); }
            return outcome;
        }
        readonly HashSet<object> staleCaches = new HashSet<object>(ByIdentity.Instance);
        internal static JObject UpdateDependencies(JObject value, IEnumerable<string> add, IEnumerable<string> remove = null) {
            var dependencies = (value["dependsOn"] as JArray)?.Where(d => d.Type == JTokenType.String).Select(d => (string)d).ToList() ?? new List<string>();
            var removeSet = remove == null ? null : new HashSet<string>(remove, StringComparer.Ordinal);
            var wanted = (removeSet == null ? dependencies : dependencies.Where(d => !removeSet.Contains(d)))
                .Concat(add ?? Enumerable.Empty<string>())
                .Distinct(StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal).ToList();
            if (wanted.SequenceEqual(dependencies.Distinct(StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal))) return value;
            var result = (JObject)value.DeepClone();
            result["dependsOn"] = new JArray(wanted.Cast<object>().ToArray());
            return result;
        }
        JObject WithIdDependencies(JObject value, object resolved, JObject existing) {
            if (value == null || !scene.SupportsMarkerId) return value;
            ObjectState state;
            try { state = PatchEngine.Parse(value).State; } catch (InvalidOperationException) { return value; }
            var settings = state.Active.HasValue || state.Marker != null || state.Placement?.Following != null;
            if (!settings && scene.RewritesRegistration(resolved, state)) staleCaches.Add(resolved);
            var needs = state.MarkerId == null && (settings || staleCaches.Contains(resolved));
            var underlying = engine.Underlying(resolved)?.MarkerId;
            if (underlying == null) return value;
            var needed = new List<string>();
            foreach (var item in scenePatchFile.Items) {
                if (ReferenceEquals(item, existing) || item[ReplacementMarkerIds.Member] == null) continue;
                try {
                    var other = engine.ResolveUnique(PatchEngine.ParseTarget(item["target"] as JObject));
                    if (!ReferenceEquals(other, resolved) && engine.Underlying(other)?.MarkerId == underlying) needed.Add(ScenePatchFile.Key(item));
                } catch (InvalidOperationException) { }
            }
            return needs ? UpdateDependencies(value, needed) : UpdateDependencies(value, null, needed);
        }
        static bool HasFixedPlacement(JObject item) => item?["placement"] is JObject placement
            && placement["mode"]?.Type == JTokenType.String && (string)placement["mode"] == "fixed";
        // Fixed marker placements use their group's frame, so they depend on any group placement.
        JObject WithMarkerGroupDependency(JObject value, object target, JObject existing) {
            if (value == null || (!HasFixedPlacement(value) && !HasFixedPlacement(existing))) return value;
            var group = scene.MarkerGroup(target);
            if (group == null) return value;
            var key = ScenePatchFile.Key(existing);
            foreach (var entry in Own(group).Where(item => item["placement"] != null)) {
                var groupKey = ScenePatchFile.Key(entry);
                if (key == null || !OrdersAfter(groupKey, key)) value = WithDependency(value, groupKey, HasFixedPlacement(value));
            }
            return value;
        }
        bool OrdersAfter(string key, string prerequisite) {
            var pending = new Stack<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            pending.Push(key);
            while (pending.Count != 0) {
                var next = pending.Pop();
                if (next == prerequisite) return true;
                if (seen.Add(next) && (scenePatchFile.Modifications[next] as JObject)?["dependsOn"] is JArray dependencies)
                    foreach (var dependency in dependencies.Where(d => d.Type == JTokenType.String)) pending.Push((string)dependency);
            }
            return false;
        }
        static JObject WithDependency(JObject item, string key, bool required) {
            if (!(item["dependsOn"] is JArray list) || list.Any(d => d.Type != JTokenType.String)) return item;
            var present = list.Values<string>().Contains(key, StringComparer.Ordinal);
            if (present == required) return item;
            var changed = (JObject)item.DeepClone();
            var dependencies = list.Values<string>();
            changed["dependsOn"] = new JArray(required ? dependencies.Append(key).OrderBy(d => d, StringComparer.Ordinal) : dependencies.Where(d => d != key));
            return changed;
        }
        // Update dependent markers on group placement edits; prepare first so failures leave them untouched.
        IReadOnlyList<(string Key, JObject Value)> MarkerGroupDependents(TargetIdentity identity, object group, string key, JObject current, JObject value) {
            var changed = new List<(string, JObject)>();
            var placed = value?["placement"] != null;
            if (identity.Structure != SceneObjects.Structure || placed == (current?["placement"] != null)) return changed;
            foreach (var item in scenePatchFile.Items.Where(HasFixedPlacement)) {
                var markerKey = ScenePatchFile.Key(item);
                if (markerKey == key) continue;
                if (placed && value["dependsOn"] is JArray dependencies && dependencies.Where(d => d.Type == JTokenType.String).Any(d => OrdersAfter((string)d, markerKey))) continue;
                object target;
                try { target = engine.ResolveUnique(PatchEngine.Parse(item).Identity); }
                catch (InvalidOperationException) { continue; }
                if (!ReferenceEquals(scene.MarkerGroup(target), group)) continue;
                var next = WithDependency(item, key, placed);
                if (!ReferenceEquals(next, item)) changed.Add((markerKey, next));
            }
            return changed;
        }
        static AttemptFailure FailureWithReason(FailureKind kind, string prefix, Exception cause, IReadOnlyList<string> left = null) =>
            new AttemptFailure(kind, prefix + PatcherLog.Reason(cause), left);
        internal static void Fail(Outcome outcome, Exception e) {
#if SCENE_PATCHER_FAULTS
            FaultInjection.EndAttempt();
#endif
            outcome.Error = PatcherLog.Reason(e);
            var attempt = e as AttemptFailure;
            outcome.Failure = attempt?.Kind ?? FailureKind.Refused;
            if (attempt != null) { outcome.Remaining = attempt.Remaining; outcome.WasGuarded = attempt.WasGuarded; }
        }
        // Read without scene scan so UI can poll per frame; pending terrain output is not unverified cleanup.
        public bool CleanupUnverified(TargetIdentity target) => engine.UnverifiedCleanup(target) != null;
        public bool CleanupNeedsReload(TargetIdentity target) => engine.CleanupNeedsReload(target);
        public IReadOnlyList<string> RemainingState(TargetIdentity target) => engine.UnverifiedCleanup(target) ?? Array.Empty<string>();
        // Checked before scene comparison so incomplete cleanup reports its failure instead of stale inspection.
        public Outcome GuardOutcome(TargetIdentity target) {
            var guard = engine.GuardFor(target, "Cleanup is unverified");
            if (guard == null) return null;
            var outcome = new Outcome();
            Fail(outcome, guard);
            return outcome;
        }
        // Strips edits matching underlying state within field tolerances while preserving untouched settings.
        static JObject Normalised(JObject existing, JObject value, ObjectState under) {
            if (value == null || under == null) return value;
            ObjectState state;
            try { state = PatchEngine.Parse(value).State; } catch (InvalidOperationException) { return value; }
            var result = (JObject)value.DeepClone();
            bool Changed(JToken was, JToken now) => now != null && !PreservingJson.SameValue(was, now);
            if (Changed(existing?["active"], value["active"]) && state.Active.HasValue && under.Active == state.Active) result.Remove("active");
            if (Changed(existing?[ReplacementMarkerIds.Member], value[ReplacementMarkerIds.Member]) && state.MarkerId != null && under.MarkerId == state.MarkerId) result.Remove(ReplacementMarkerIds.Member);
            // Mod objects have no underlying placement, so they always retain theirs.
            if (value[ModObjects.SourceMember] == null && Changed(existing?["placement"], value["placement"]) && state.Placement != null && state.Placement.Following == null && SamePlacement(state.Placement, under.Placement)) result.Remove("placement");
            if (Changed(existing?[CrossingPadScene.LengthMember], value[CrossingPadScene.LengthMember]) && state.PadLength != null && state.PadLength == under.PadLength) result.Remove(CrossingPadScene.LengthMember);
            var relationships = result["relationships"] as JObject;
            if (relationships != null && Changed(existing?["relationships"]?["trackMarker"], relationships["trackMarker"]) && state.Marker != null && under.Marker != null && MarkerBinding.Same(state.Marker, under.Marker)) {
                relationships.Remove("trackMarker");
                if (!relationships.HasValues) result.Remove("relationships");
            }
            var starter = result["starterPlacement"] as JObject;
            if (starter != null && Changed(existing?["starterPlacement"]?["track"], starter["track"]) && state.Starter?.Track != null && under.Starter?.Track != null && MarkerBinding.Same(state.Starter.Track, under.Starter.Track))
                starter.Remove("track");
            if (starter != null && Changed(existing?["starterPlacement"]?["wreck"], starter["wreck"]) && state.Starter?.Wreck != null && under.Starter?.Wreck == state.Starter.Wreck)
                starter.Remove("wreck");
            if (starter != null && !starter.Properties().Any(p => p.Name != "setup")) result.Remove("starterPlacement");
            relationships = result["relationships"] as JObject;
            if (relationships != null && Changed(existing?["relationships"]?["constructionSegments"], relationships["constructionSegments"]) && state.Segments != null && under.Segments != null && ConstructionSegments.Same(state.Segments, under.Segments)) {
                relationships.Remove("constructionSegments");
                if (!relationships.HasValues) result.Remove("relationships");
            }
            // Native circuit matching its native spans is stripped; replacing a detach keeps explicit tracks (Clear circuit reverts).
            relationships = result["relationships"] as JObject;
            var coverage = relationships?["crossingCoverage"] as JObject;
            if (coverage?["circuits"] is JObject circuits && state.Coverage != null && under.Coverage != null) {
                foreach (var circuit in circuits.Properties().ToList()) {
                    var was = existing?["relationships"]?["crossingCoverage"]?["circuits"]?[circuit.Name];
                    if (Changed(was, circuit.Value) && !PreservingJson.SameValue((was as JObject)?["detach"], true) && CircuitCoverage.CoversNativeTrack(state.Coverage[circuit.Name], under.Coverage[circuit.Name])) circuit.Remove();
                }
                if (!circuits.HasValues) coverage.Remove("circuits");
                if (!coverage.HasValues) relationships.Remove("crossingCoverage");
                if (!relationships.HasValues) result.Remove("relationships");
            }
            if (PreservingJson.SameModification(result, value)) return value;
            return Empty(result) ? null : result;
        }
        static bool SamePlacement(Placement a, Placement b) {
            if (a == null || b == null || (a.Position == null && a.Rotation == null)) return false;
            return (!a.SeparatePart.HasValue || a.SeparatePart == b.SeparatePart) && (a.Position == null || SamePosition(a.Position, b.Position)) && (a.Rotation == null || SameRotation(a.Rotation, b.Rotation));
        }
        // 0.5mm position and ~0.01 deg (1e-8 cosine) tolerances match numeric field precision.
        public static bool SamePosition(IReadOnlyList<double> a, IReadOnlyList<double> b) => PlacementMath.Near(a, b, .0005);
        public static bool SameRotation(IReadOnlyList<double> a, IReadOnlyList<double> b) {
            if (a == null || b == null || a.Count != 4 || b.Count != 4) return false;
            double dot = 0, la = 0, lb = 0;
            for (var i = 0; i < 4; i++) { dot += a[i] * b[i]; la += a[i] * a[i]; lb += b[i] * b[i]; }
            return la > 0 && lb > 0 && Math.Abs(dot) / Math.Sqrt(la * lb) >= 1 - 1e-8;
        }
        // Must not throw inside native Undo/Redo or it corrupts the native grouping.
        public Action<TargetIdentity> Replayed;
        internal Action<string, StatusTone> HistoryNotice;
        // Steps superseded by Use file version or Import file choice become no-ops in native history.
        internal void Replay(string name, string slot, TargetIdentity target, JObject value, int generation, int keyGeneration) {
            if (generation != versionRecovery.VersionGeneration || keyGeneration != imports.KeyGeneration(slot)) {
                RegisterPatchAction(() => Replay(name, slot, target, value, generation, keyGeneration), name);
                NotifyHistory("This Undo or Redo step has no effect because you discarded the edit.", StatusTone.Plain);
                return;
            }
            var current = scenePatchFile.Modifications[slot] as JObject;
            // Refused restoration can only leave scene untouched when current entry was absent or not applied.
            var currentRefused = current != null && NotAppliedOf(slot) != null;
            var sceneHoldsNothing = current == null || currentRefused;
            try {
                contentRefusal = null;
                var resolved = engine.ResolveUnique(target);
                if (engine.IsUnsafe(resolved)) throw new InvalidOperationException("Cleanup for this object could not be verified");
                Commit(target, resolved, null, slot, current, value);
                NotifyReplayed(target);
            } catch (Exception) when (value != null && contentRefusal != null && sceneHoldsNothing) {
                scenePatchFile.Replace(slot, value);
                Refuse(slot, value, contentRefusal);
                NotifyReplayed(target);
                NotifyHistory("Modification " + slot + " is back in the scene patch file but is not applied: " + ScenePatchFile.Sentence(contentRefusal.Reason) + ".", StatusTone.Bad);
            } catch (Exception e) {
                value = current;
                uncertain = true;
                IncompleteOperation = name + " couldn't be reversed or reapplied: " + ScenePatchFile.Sentence(PatcherLog.Reason(e)) + ". The scene patch file keeps the state shown. " + WindowGuidance.SaveStillAvailable;
            }
            RegisterPatchAction(() => Replay(name, slot, target, current, generation, keyGeneration), name);
        }
        NotAppliedModification contentRefusal;
        readonly Dictionary<string, KeyValuePair<JObject, NotAppliedModification>> refusedEntries = new Dictionary<string, KeyValuePair<JObject, NotAppliedModification>>(StringComparer.Ordinal);
        internal void Refuse(string key, JObject entry, string reason) =>
            Refuse(key, entry, new NotAppliedModification(FailureKind.Refused, reason));
        void Refuse(string key, JObject entry, NotAppliedModification refusal) {
            if (entry != null) refusedEntries[key] = new KeyValuePair<JObject, NotAppliedModification>((JObject)entry.DeepClone(), refusal);
        }
        internal void RemoveRefusal(string key) => refusedEntries.Remove(key);
        JObject applied;
        readonly HashSet<string> superseded = new HashSet<string>(StringComparer.Ordinal);
        internal void ResetApplied(JObject modifications) {
            applied = modifications == null ? null : (JObject)modifications.DeepClone();
            refusedEntries.Clear(); superseded.Clear();
        }
        internal void Reapplied(string key) { if (key == null) return; refusedEntries.Remove(key); superseded.Add(key); }
        internal NotAppliedModification NotAppliedOf(string key) {
            if (key == null || !(scenePatchFile?.Modifications[key] is JObject now)) return null;
            if (refusedEntries.TryGetValue(key, out var refused) && PreservingJson.SameModification(now, refused.Key)) return refused.Value;
            if (superseded.Contains(key) || !(applied?[key] is JObject loaded) || !PreservingJson.SameModification(now, loaded)) return null;
            var failure = engine.Failure(scenePatchFileKey, key);
            return failure == null || failure.Applied || !FailureLabels.ShowsAsNotApplied(failure.Failure) ? null
                : new NotAppliedModification(failure.Failure, failure.Error);
        }
        public NotAppliedModification NotApplied(TargetIdentity target) {
            if (scenePatchFile == null || target == null) return null;
            NotAppliedModification found = null; var count = 0;
            foreach (var item in scenePatchFile.Items) {
                if (!Targets(item, target)) continue;
                count++; found = NotAppliedOf(ScenePatchFile.Key(item));
            }
            return count == 1 ? found : null;
        }
        public string Refusal(TargetIdentity target) { var failure = NotApplied(target); return failure?.Kind == FailureKind.Refused ? failure.Reason : null; }
        internal static bool Targets(JObject item, TargetIdentity target) {
            var other = item["target"] as JObject;
            if (other == null || !TargetIdentity.SameObject(other, target)) return false;
            var structure = other["structure"]?.Type == JTokenType.String ? (string)other["structure"] : null;
            return structure == null || target.Structure == null || structure == target.Structure;
        }
        internal void ApplyAndVerify(object target, ObjectState desired, Action<object, ObjectState> apply = null, bool tripFault = false, string failureMessage = "Applied state did not verify") {
            if (apply != null) apply(target, desired); else scene.Apply(target, desired);
#if SCENE_PATCHER_FAULTS
            if (tripFault) FaultInjection.TripAfterMutation();
#endif
            if (!Same(scene.Read(target), desired)) throw new InvalidOperationException(failureMessage);
        }
        // Writes the prior state back; if that write throws, the snapshot taken before the edit restores the object.
        bool RestorePrior(object target, ObjectState prior, object snapshot) {
            try { scene.Apply(target, prior); }
            catch (Exception a) {
                if (snapshot == null) throw;
                PatcherLog.Unexpected("writing the prior state back", a);
                bool restored;
                try { restored = scene.Restore(target, snapshot); } catch (Exception r) { PatcherLog.Unexpected("restoring the captured state", r); throw a; }
                if (!restored) throw;
            }
            return Same(scene.Read(target), prior);
        }
        internal bool TryRestoreAndDescribe(object target, ObjectState prior, Func<bool> restore, out IReadOnlyList<string> left, bool tripFault = false) {
            var restored = false; Exception restoreError = null;
            try {
#if SCENE_PATCHER_FAULTS
                if (tripFault) FaultInjection.TripRestoration();
#endif
                restored = restore();
            } catch (Exception r) { restoreError = r; PatcherLog.Unexpected("restoring an object after a failed edit", r); }
            if (restored) { left = null; return true; }
            left = PatchFiles.RemainingState.Describe(prior, () => scene.Read(target), PatcherLog.Reason(restoreError));
            engine.SetUnsafe(target, true, left);
            return false;
        }
        internal void Commit(TargetIdentity identity, object target, InspectedTarget inspected, string key, JObject current, JObject value, Action validateBeforeMutation = null) {
            CheckMarkerIdDeclarations(current, value);
            var mapContext = scene.MapIds.ToArray();
            var prior = scene.Read(target);
            engine.Underlying(target);
            var markerDependents = MarkerGroupDependents(identity, target, key, current, value);
            scenePatchFile.Replace(key, value);
            var mutating = false; var contentChecked = false; object snapshot = null;
            contentRefusal = null;
            try {
                var desired = engine.Desired(scenePatchFile.Modifications, target, scenePatchFileKey);
                if (value != null) {
                    var modification = PatchEngine.Parse(value, scenePatchFileKey, key);
                    engine.CheckModificationPlacement(target, modification);
                    engine.Plan(scenePatchFile.Modifications, scenePatchFileKey);
                    try { engine.CheckRelationships(target, modification.State); }
                    finally { engine.Unplan(); }
                }
                CheckEffectiveCoverage(target, desired.Coverage);
                contentChecked = true;
                engine.GuardMutation(identity, target, mapContext, inspected, desired.MarkerId);
                validateBeforeMutation?.Invoke();
                if (validateBeforeMutation != null) engine.GuardMutation(identity, target, mapContext, inspected, desired.MarkerId);
                // A second way back: when writing the prior state fails the way the edit did, the captured state restores it.
                try { snapshot = scene.Capture(target); } catch (Exception c) { PatcherLog.Unexpected("capturing the object before an edit", c); }
                mutating = true;
                ApplyAndVerify(target, desired, tripFault: true);
                NameModObject(target, value);
                foreach (var dependent in markerDependents) scenePatchFile.Replace(dependent.Key, dependent.Value);
            } catch (Exception e) {
                scenePatchFile.Replace(key, current);
                if (mutating) PatcherLog.Unexpected("editing " + identity.Path, e);
                if (mutating) try { NameModObject(target, current); } catch (Exception naming) { PatcherLog.Debug("Restoring the mod object name of " + identity.Path + " failed: " + PatcherLog.Reason(naming, useBaseException: true)); }
                if (!mutating && !contentChecked) contentRefusal = new NotAppliedModification(FailureKind.Refused, PatcherLog.Reason(e));
                if (!mutating) throw;
                if (!TryRestoreAndDescribe(target, prior, () => RestorePrior(target, prior, snapshot), out var left, tripFault: true))
                    throw FailureWithReason(FailureKind.IncompleteCleanup, "The edit failed. Cleanup could not be verified. Reason: ", e, left);
                if (engine.AwaitOutput(target)) throw FailureWithReason(FailureKind.AwaitingOutput, "The edit failed and the object is back as it was. The game is still updating the output affected by this edit. Wait for Scene Patcher to verify it before editing again. Reason: ", e);
                throw FailureWithReason(FailureKind.Restored, "The edit failed. The object is back as it was. Reason: ", e);
            }
            Reapplied(key);
        }
        // Re-reads and removes unreferenced owned state before rebuilding from the scene patch file.
        public Outcome Recheck(TargetIdentity target) { return Recheck(target, null); }
        public Outcome Recheck(TargetIdentity target, InspectedTarget inspected) {
            var outcome = new Outcome();
            try {
                if (Blocked != null) throw new InvalidOperationException(Blocked);
                var resolved = engine.ResolveUnique(target);
                if (engine.CleanupNeedsReload(resolved))
                    throw new InvalidOperationException(ModObjects.UnfinishedRemoval + " " + WindowGuidance.ReloadMapEditorBeforeEditing);
                inspected?.Validate(scene, target, resolved);
                outcome.ResolvedTarget = resolved;
                var mapContext = scene.MapIds.ToArray();
                scene.Preflight(resolved);
                foreach (var item in Own(resolved)) {
                    PatchEngine.Modification modification;
                    try { modification = PatchEngine.Parse(item, scenePatchFileKey, ScenePatchFile.Key(item)); }
                    catch (InvalidOperationException) { continue; }
                    engine.CheckModificationPlacement(resolved, modification);
                }
                var desired = engine.Desired(scenePatchFile.Modifications, resolved, scenePatchFileKey);
                // Pre-check effective entries before mutating so refused targets remain refusals rather than incomplete cleanups.
                foreach (var own in engine.EffectiveFor(scenePatchFile.Modifications, resolved, scenePatchFileKey))
                    engine.CheckRelationships(resolved, engine.Evaluate(own.State.LeavingActivity()));
                if (!Same(scene.Read(resolved), desired)) {
                    engine.GuardMutation(target, resolved, mapContext, inspected);
                    try {
                        ApplyAndVerify(resolved, desired);
                    } catch (Exception e) {
                        var left = PatchFiles.RemainingState.Describe(desired, () => scene.Read(resolved), PatcherLog.Reason(e));
                        engine.SetUnsafe(resolved, true, left);
                        throw FailureWithReason(FailureKind.IncompleteCleanup, "The object still does not match the scene patch file. Reason: ", e, left);
                    }
                }
                engine.SetUnsafe(resolved, false);
                var output = engine.Output(resolved);
                if (output.Error != null) scene.RetryOutput(resolved);
                engine.AwaitOutput(resolved);
                outcome.Applied = true;
            } catch (Exception e) { Fail(outcome, e); }
            return outcome;
        }
        internal List<string> Dependents(string key) {
            return scenePatchFile.Modifications.Properties()
                .Where(p => p.Name != key && (p.Value as JObject)?["dependsOn"] is JArray dependencies && dependencies.Any(d => d.Type == JTokenType.String && (string)d == key))
                .Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToList();
        }
        internal void CheckDependentsBeforeRemoval(string key, IEnumerable<string> exempt = null) {
            var dependents = exempt == null ? Dependents(key) : Dependents(key).Except(exempt, StringComparer.Ordinal).ToList();
            if (dependents.Count != 0)
                throw new InvalidOperationException("Modification " + key + " can't be removed because " + String.Join(", ", dependents) + (dependents.Count == 1 ? " names" : " name") + " it in dependsOn. " + (dependents.Count == 1 ? WindowGuidance.ChangeDependentFirst : WindowGuidance.ChangeDependentsFirst) + " Nothing was changed");
        }
        public const string SeveralModifications = "This scene patch file has more than one modification for this object. Combine them into one modification in the file.";
        public string SeveralModificationsBlock(TargetIdentity target) => scenePatchFile != null && Blocked == null &&
            Own(engine.ResolveUnique(target)).Count > 1 ? SeveralModifications : null;
        List<JObject> Own(object target) {
            var own = new List<JObject>();
            foreach (var item in scenePatchFile.Items) {
                try { if (ReferenceEquals(engine.ResolveUnique(PatchEngine.ParseTarget(item["target"] as JObject)), target)) own.Add(item); }
                catch (InvalidOperationException) { }
            }
            return own;
        }
        internal string NewId(TargetIdentity target, string prefix = "place-") {
            var name = new string(target.Path.Substring(target.Path.LastIndexOf('/') + 1).ToLowerInvariant().Select(c => Char.IsLetterOrDigit(c) ? c : '-').ToArray()).Trim('-');
            var stem = name.Length == 0 ? prefix + "object" : name.StartsWith(prefix, StringComparison.Ordinal) ? name : prefix + name;
            var used = new HashSet<string>(scenePatchFile.Modifications.Properties().Select(m => m.Name), StringComparer.Ordinal);
            if (prefix == ModObjects.KeyPrefix) return ModObjects.NextKey(stem, used);
            var id = stem;
            for (var n = 2; used.Contains(id); n++) id = stem + "-" + n;
            return id;
        }
        static JObject TargetJson(TargetIdentity target) => target.ToJson();
        internal static bool Same(ObjectState a, ObjectState b) {
            if (a == null || b == null || a.Active != b.Active || a.MarkerId != b.MarkerId || a.PadLength != b.PadLength || a.CrossingBell != b.CrossingBell || a.Placement == null || b.Placement == null || !MarkerBinding.Same(a.Marker, b.Marker) || !CrossingCoverage.Same(a.Coverage, b.Coverage) || !StarterSetting.Same(a.Starter, b.Starter) || !ConstructionSegments.Same(a.Segments, b.Segments)) return false;
            if (b.Placement.SeparatePart.HasValue && a.Placement.SeparatePart != b.Placement.SeparatePart) return false;
            return PlacementMath.SamePlacement(a.Placement, b.Placement);
        }

        public long HistoryState => identity.Current;
        public HistoryStep StepOf(long state) => identity.StepOf(state);
        public void BeginHistoryExecution() { historyExecuting = true; identity.Begin(); nativeIdentity?.Begin(); }
        public void EndHistoryExecution(Exception error) {
            identity.End(error != null);
            nativeIdentity?.End(error != null);
            historyExecuting = false;
            if (alignNativeCleanPending && error == null && nativeIdentity != null) savedNativeIdentity = nativeIdentity.Current;
            alignNativeCleanPending = false;
            if (error == null) return;
            unrecovered = "Undo or Redo stopped on an error: " + PatcherLog.Reason(error) + ". Undo history couldn't be recovered; further edits might not be recorded. Save still writes the current changes. Reload the Map Editor to clear its unsaved status.";
            IncompleteOperation = unrecovered;
        }
        public Action OutstandingMayHaveChanged;
        public void HistoryChanged() { identity.Observe(); nativeIdentity?.Observe(); if (!historyExecuting) OutstandingMayHaveChanged?.Invoke(); }
        public void AlignNativeCleanHistory() {
            if (historyExecuting) alignNativeCleanPending = true;
            else if (nativeIdentity != null) savedNativeIdentity = nativeIdentity.Current;
        }

        bool PatchOutstanding {
            get {
                if (scenePatchFile == null) return false;
                if (HasPendingEmptyFileCleanup) return cleanup.PendingFileDeletion;
                if (cleanup.RestoreDeletedFile || cleanup.KeepNewEmptyFile) return true;
                // Fresh start stays outstanding until Save replaces the original, even if empty.
                if (FreshStartPending || versionRecovery.AcceptedVersion) return true;
                if (saved == null) return scenePatchFile.Modifications.Count != 0;
                if (comparedVersion != scenePatchFile.Version) { differs = !PreservingJson.SameContent(scenePatchFile.Root, saved); comparedVersion = scenePatchFile.Version; }
                return differs;
            }
        }
        internal bool ChangedOutside(string current) {
            if (saved == null || current == null) return saved != null || current != null;
            try { return !PreservingJson.SameContent(PreservingJson.Parse(current).Root, saved); }
            catch (Exception e) when (e is JsonException || e is ArgumentException || e is InvalidOperationException || e is OverflowException) { return true; }
        }
        bool MetadataOutstanding {
            get {
                if (HasPendingEmptyFileCleanup || cleanup.RestoreDeletedFile && cleanup.HasRemovedDependency) return true;
                if (scenePatchFile == null || scenePatchFile.Modifications.Count == 0) return false;
                try { return DependencyMetadata.Raise(info, patcherId, MinimumPatcherVersion) != null; }
                catch (InvalidOperationException) { return true; }
            }
        }
        public IReadOnlyList<string> Outstanding(bool nativeDirty) {
            var result = new List<string>();
            if (nativeDirty || uncertain || unrecovered != null || (nativeIdentity == null ? identity.Current != savedIdentity : nativeIdentity.Current != savedNativeIdentity)) result.Add(NativeData);
            if (PatchOutstanding) result.Add(PatchData);
            if (MetadataOutstanding) result.Add(Metadata);
            return result;
        }
        public bool IsDirty(bool nativeDirty) { return Outstanding(nativeDirty).Count != 0; }
        public string ExitWarning(bool nativeDirty) {
            var outstanding = Outstanding(nativeDirty);
            if (outstanding.Count == 0) return null;
            return "Changes to the " + OutstandingWriteList(outstanding) + " are still unsaved." + (IncompleteOperation == null ? "" : " " + IncompleteOperation);
        }

        public string SaveRefusalBeforeWrite() {
            if (scenePatchFile == null) return null;
            if (Import != null) return ImportSaveRefusal;
            CheckFileVersion();
            if (SaveRefusal != null) return SaveRefusal;
            if (FreshStartPending) {
                try { versionRecovery.CheckReplacement(); }
                catch (Exception e) { var reason = PatcherLog.Reason(e); return reason.Length == 0 ? reason : Char.ToUpperInvariant(reason[0]) + reason.Substring(1); }
            }
            return DependencyRefusal();
        }
        string DependencyRefusal() {
            if (scenePatchFile.Modifications.Count == 0) return null;
            try { DependencyMetadata.Raise(storage.ReadModInfo(), patcherId, MinimumPatcherVersion); return null; }
            catch (Exception e) { return "The patcher dependency was not written: " + PatcherLog.Reason(e); }
        }
        public void BeginSave() {
            written.Clear();
            var refusal = SaveRefusalBeforeWrite();
            if (refusal != null) throw new InvalidOperationException(refusal);
            if (scenePatchFile == null) return;
            if (HasPendingEmptyFileCleanup) { cleanup.SaveCleanup(); return; }
            cleanup.CancelIfModificationsPresent();
            if (cleanup.RestoreDeletedFile && cleanup.HasRemovedDependency) cleanup.RestoreDependency();
            if (scenePatchFile.Modifications.Count != 0) {
                try {
                    var fresh = storage.ReadModInfo();
                    var raised = DependencyMetadata.Raise(fresh, patcherId, MinimumPatcherVersion);
                    if (raised != null) { storage.WriteModInfo(raised); written.Add(Metadata); }
                    info = raised ?? fresh;
                } catch (Exception e) { throw new InvalidOperationException("The patcher dependency was not written: " + e.Message, e); }
            }
            if (!PatchOutstanding) return;
            try {
                if (FreshStartPending) versionRecovery.CheckReplacement();
                else { CheckFileVersion(); if (!CanSaveForReload) throw new InvalidOperationException(SaveRefusal); }
                var text = scenePatchFile.Serialize();
                storage.WriteScenePatchFile(text);
                AdoptSavedText(text); versionRecovery.ClearAfterSave(); written.Add(PatchData);
                cleanup.ResetAfterSave();
            } catch (Exception e) { throw new InvalidOperationException("The scene patch file was not written: " + e.Message, e); }
        }
        public void CompleteNativeSave() {
            savedIdentity = identity.Current; if (nativeIdentity != null) savedNativeIdentity = nativeIdentity.Current; uncertain = false; IncompleteOperation = unrecovered;
            written.Add(NativeData);
            LastSave = new SaveReport(written, Outstanding(false), null);
        }
        public string FailSave(Exception error) {
            LastSave = new SaveReport(written, Outstanding(true), PatcherLog.Reason(error));
            return PatcherLog.Reason(error).TrimEnd('.') + ". Scene Patcher: completed writes: " + (written.Count == 0 ? "none" : String.Join(", ", written.Select(DisplayItem)))
                + "; outstanding: " + String.Join(", ", LastSave.Outstanding.Select(DisplayItem)) + ". Edits remain in memory. Correct the cause and Save again.";
        }
    }
}
