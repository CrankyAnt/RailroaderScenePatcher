// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing {
    // One Map Editor session on the scene patch file of the edited mod. It is the entry to everything the window does
    // with that file: every edit changes the file and the loaded scene together and becomes one Undo step, and Save
    // writes the file with the edited mod's dependency on Scene Patcher. The work is done by the parts this class
    // creates; each part owns the state of its subject.
    public sealed class PatchEditingSession {
        public const string NativeData = "native map data";
        public const string PatchData = "scene patch file";
        public const string Metadata = "dependency metadata";
        public const string ImportSaveRefusal = "An import is open in Scene Patcher. Click Import or Cancel first.";
        public const string SeveralModifications =
            "This scene patch file has more than one modification for this object. Combine them into one modification in the file.";
        const string UnreadableScenePatchFile = "The edited mod's scene patch file cannot be read. ";

        readonly PlacementEdits placements;
        readonly MarkerIdEdits markerIds;
        readonly CoverageEdits coverages;
        readonly StarterEdits starters;
        readonly SettingEdits settings;
        readonly TrackReconciliation trackReconciliation;
        readonly ChangeReadout readout;

        public PatchEditingSession(
            PatchEngine engine, INativeHistory history, IStorage storage, string patcherId = LoadedMod.PatcherId,
            string scenePatchFileKey = "") {
            Engine = engine ?? throw new ArgumentNullException(nameof(engine));
            if (history == null) throw new ArgumentNullException(nameof(history));
            Storage = storage ?? throw new ArgumentNullException(nameof(storage));
            PatcherId = patcherId;
            ScenePatchFileKey = scenePatchFileKey ?? "";
            Scene = engine.Scene;
            VersionRecovery = new PatchFileVersionAndRecovery(this);
            Imports = new PatchImportCoordinator(this);
            Cleanup = new EmptyFileCleanupCoordinator(this);
            History = new SessionHistory(this, history);
            Saving = new SessionSave(this);
            Entries = new FileEntries(this);
            NotAppliedEntries = new NotAppliedEntries(this);
            Dependencies = new ModificationDependencies(this);
            Commits = new ModificationCommit(this);
            Steps = new EditSteps(this);
            placements = new PlacementEdits(this);
            markerIds = new MarkerIdEdits(this);
            coverages = new CoverageEdits(this);
            starters = new StarterEdits(this);
            settings = new SettingEdits(this);
            trackReconciliation = new TrackReconciliation(this, Commits);
            readout = new ChangeReadout(this);
            Load();
        }

        internal PatchEngine Engine { get; }
        internal SceneTargetHandler Scene { get; }
        internal IStorage Storage { get; }
        internal string PatcherId { get; }
        // Replaced only by a confirmed recovery of a protected scene patch file; null while the file can't be edited.
        internal ScenePatchFile Document { get; set; }
        // Set when an Undo or Redo step failed, so the scene might not hold what the file says.
        internal bool Uncertain { get; set; }

        internal PatchFileVersionAndRecovery VersionRecovery { get; }
        internal PatchImportCoordinator Imports { get; }
        internal EmptyFileCleanupCoordinator Cleanup { get; }
        internal SessionHistory History { get; }
        internal SessionSave Saving { get; }
        internal FileEntries Entries { get; }
        internal NotAppliedEntries NotAppliedEntries { get; }
        internal ModificationDependencies Dependencies { get; }
        internal ModificationCommit Commits { get; }
        internal EditSteps Steps { get; }

        // The key under which the scene patch file was applied; it scopes the identities of what the file adds.
        public string ScenePatchFileKey { get; }
        public string ModId => ScenePatchFileKey;
        // Why the file can't be edited; null when it can.
        public string Blocked { get; internal set; }
        // An operation that left the session in a state that Save or a reload has to settle.
        public string IncompleteOperation { get; internal set; }
        public SaveReport LastSave => Saving.LastSave;
        public string ScenePatchFileText => Document == null ? Saving.DiskText : Document.Serialize();
        public string MinimumPatcherVersion => RequiredPatcherVersion.Of(Document, Scene);
        public int ModificationCount => Document?.Modifications.Count ?? 0;
        public string SceneTargetMap => Document == null ? null : (string)Document.Root["sourceMap"]["mapId"];

        // Listeners. Replayed and HistoryNotice run inside native Undo and Redo.
        public Action ModObjectsChanged;
        public Action<TargetIdentity> Replayed;
        public Action<string> HistoryNotice;
        public Action OutstandingMayHaveChanged;

        public static string DisplayItem(string item) {
            if (item == NativeData) return "map data";
            return item == Metadata ? "patcher dependency" : item;
        }

        public static string OutstandingWriteList(IReadOnlyList<string> outstanding) => Prose.Join(outstanding.Select(DisplayItem));

        // mapIds is ordered topmost-first, so the last entry is the bottom map layer (ADR 0006).
        public static string SceneTargetMapFor(IEnumerable<string> mapIds) {
            if (mapIds == null) throw new ArgumentNullException(nameof(mapIds));
            var last = mapIds.LastOrDefault();
            if (String.IsNullOrWhiteSpace(last)) throw new InvalidOperationException("The loaded map context is unavailable");
            return last;
        }

        void Load() {
            var fileProblem = ReadScenePatchFile();
            string infoProblem = null;
            try {
                Saving.InfoText = Storage.ReadModInfo();
            } catch (Exception e) {
                infoProblem = e.Message;
            }
            // Unreadable Info.json blocks regardless of scene patch file state; fresh start cannot fix it.
            if (infoProblem != null) {
                var reason = ScenePatchFile.Sentence(infoProblem);
                Blocked = $"The edited mod's Info.json cannot be read. {reason}{PatchFileVersionAndRecovery.MetadataSuffix}";
                return;
            }
            fileProblem = fileProblem ?? OpenScenePatchFile();
            if (fileProblem == null) return;
            VersionRecovery.ScenePatchFileProblem = true;
            Blocked = ScenePatchFile.Sentence(fileProblem) + PatchFileVersionAndRecovery.ProtectedSuffix;
        }

        // Each of the two steps returns why the file can't be edited, or null.
        string ReadScenePatchFile() {
            try {
                Saving.ReadScenePatchFile();
                return null;
            } catch (DecoderFallbackException e) {
                VersionRecovery.SetInvalidUtf8(e);
                return PatchFileVersionAndRecovery.InvalidUtf8Message;
            } catch (Exception e) {
                return UnreadableScenePatchFile + ScenePatchFile.Sentence(e.Message);
            }
        }

        string OpenScenePatchFile() {
            try {
                var text = Saving.DiskText;
                if (text == null) {
                    Document = ScenePatchFile.Create(SceneTargetMapFor(Scene.MapIds));
                    Imports.ResetStartState();
                    return null;
                }
                var loaded = ScenePatchFile.Load(text);
                var refusal = VersionRecovery.Refusal(loaded, text);
                if (refusal != null) return refusal;
                Document = loaded;
                Saving.AdoptSavedText(text);
                Imports.ResetStartState();
                NotAppliedEntries.Reset(loaded.Modifications);
                return null;
            } catch (Exception e) {
                return UnreadableScenePatchFile + ScenePatchFile.Sentence(e.Message);
            }
        }

        internal void NotifyModObjectsChanged() => Notify("mod object change", () => ModObjectsChanged?.Invoke());
        internal void NotifyHistory(string message) => Notify("history notice", () => HistoryNotice?.Invoke(message));
        internal void NotifyReplayed(TargetIdentity target) => Notify("replay", () => Replayed?.Invoke(target));

        // A listener's failure never stops the edit that notifies it, but leaves a trace in the debug log.
        static void Notify(string what, Action notify) {
            try {
                notify();
            } catch (Exception e) {
                PatcherLog.Debug($"A listener for {what} failed: {PatcherLog.Reason(e, useBaseException: true)}");
            }
        }

        // File version on disk and recovery of a protected file.
        public FileVersionState VersionState => VersionRecovery.VersionState;
        public string ObservedVersion => VersionRecovery.ObservedVersion;
        public string VersionMessage => VersionRecovery.VersionMessage;
        public bool VersionFileMissing => VersionRecovery.VersionFileMissing;
        public ScenePatchFileResult LastVersionApplication => VersionRecovery.LastVersionApplication;
        public bool CanSaveForReload => VersionRecovery.CanSaveForReload;
        public string SaveRefusal => VersionRecovery.SaveRefusal;
        public string BackupPreview => VersionRecovery.BackupPreview;
        public void CheckFileVersion() => VersionRecovery.CheckFileVersion();
        public Outcome KeepEditorVersion() => VersionRecovery.KeepEditorVersion();
        public Outcome UseFileVersion() => VersionRecovery.UseFileVersion();
        public bool CanStartFresh => VersionRecovery.CanStartFresh;
        public IReadOnlyList<ScenePatchFileDiagnostic> ScenePatchFileDiagnostics => VersionRecovery.ScenePatchFileDiagnostics;
        public ScenePatchFileResult LastReread => VersionRecovery.LastReread;
        public string LastBackup => VersionRecovery.LastBackup;
        public bool FreshStartPending => VersionRecovery.FreshStartPending;
        public Outcome Reread(bool confirmed, bool nativeDirty = false) => VersionRecovery.Reread(confirmed, nativeDirty);
        public Outcome FreshStart(bool confirmed, bool nativeDirty = false) => VersionRecovery.FreshStart(confirmed, nativeDirty);

        // Import.
        public ImportOverview Import => Imports.Import;
        public bool ImportOutdated { get => Imports.ImportOutdated; set => Imports.ImportOutdated = value; }
        public ImportResult LastImport => Imports.LastImport;
        public bool HasSteps(string key) => Imports.HasSteps(key);
        public Outcome OpenImport() => Imports.OpenImport();
        public void CancelImport() => Imports.CancelImport();
        public void ChooseImportVersion(int conflict, bool useFile) => Imports.ChooseImportVersion(conflict, useFile);
        public Outcome ApplyImport() => Imports.ApplyImport();

        // Removal, with the choice what to do with a file that ends up empty.
        public bool CanOfferEmptyFileCleanup => Cleanup.CanOfferEmptyFileCleanup;
        public bool HasPendingEmptyFileCleanup => Cleanup.HasPendingEmptyFileCleanup;
        public IReadOnlyList<string> CleanupUnknownContent => Cleanup.CleanupUnknownContent;
        public IReadOnlyList<string> CleanupForRemoval(TargetIdentity target) => Cleanup.CleanupForRemoval(target);
        public IReadOnlyList<string> CleanupForRemoval(IReadOnlyList<TargetIdentity> targets) => Cleanup.CleanupForRemoval(targets);
        public Outcome RemoveTogether(IReadOnlyList<TargetIdentity> targets, InspectedTarget inspected, EmptyFileChoice? choice = null) =>
            Cleanup.RemoveTogether(targets, inspected, choice);
        public Outcome Remove(TargetIdentity target, InspectedTarget inspected, EmptyFileChoice choice) =>
            Cleanup.Remove(target, inspected, choice);
        public Outcome ChooseEmptyFileCleanup(EmptyFileChoice choice) => Cleanup.ChooseEmptyFileCleanup(choice);
        public Outcome RemoveAll(EmptyFileChoice choice) => Cleanup.RemoveAll(choice);
        public Outcome Remove(TargetIdentity target, InspectedTarget inspected = null) => settings.Remove(target, inspected);

        // Mod objects.
        public bool IsModObject(TargetIdentity target) => ModObjectOperations.ModObjectKey(this, target) != null;
        public TargetIdentity DuplicateSource(TargetIdentity target) => ModObjectOperations.DuplicateSource(this, target);
        public IReadOnlyList<TargetIdentity> MastControllersAt(Placement placement) =>
            ModObjectOperations.MastControllersAt(this, placement);
        public Outcome PlaceModObject(
            TargetIdentity inspectedObject, Placement placement, InspectedTarget inspected = null, string group = null,
            Func<int, int> next = null, TargetIdentity mastController = null) =>
            ModObjectOperations.PlaceModObject(this, inspectedObject, placement, inspected, group, next, mastController);
        public Outcome SetTeleportName(TargetIdentity target, string name, InspectedTarget inspected) =>
            settings.SetTeleportName(target, name, inspected);
        public string TeleportNameOf(TargetIdentity target) => settings.TeleportNameOf(target);

        // Reload and exit of the Map Editor.
        public string ReloadPrompt(bool nativeDirty) => ReloadAdvisor.ReloadPrompt(this, nativeDirty);
        public bool ReloadDiscardsWork(bool nativeDirty) => ReloadAdvisor.ReloadDiscardsWork(this, nativeDirty);
        public string ExitPrompt(bool nativeDirty) => ReloadAdvisor.ExitPrompt(this, nativeDirty);
        public string ReloadRequirement => History.Unrecovered;
        public string Reload(ReloadChoice choice, Func<bool> nativeDirty, Action save, Action reload) =>
            ReloadAdvisor.Reload(this, choice, nativeDirty, save, reload);

        // Copy ID: the text that identifies a scene object for a hand-written modification.
        public string CopyIdRefusal => Document == null ? Blocked ?? "The scene patch file is unavailable" : null;

        public string CopyId(SceneObservation entry) {
            var refusal = CopyIdRefusal;
            if (refusal != null) throw new InvalidOperationException(refusal);
            return CopyId(SceneTargetMap, entry);
        }

        public static string CopyId(IEnumerable<string> mapIds, SceneObservation entry) => CopyId(SceneTargetMapFor(mapIds), entry);

        static string CopyId(string sceneTargetMap, SceneObservation entry) {
            if (entry == null) throw new ArgumentNullException(nameof(entry));
            var json = new JObject {
                ["sourceMap"] = new JObject { ["mapId"] = sceneTargetMap },
                ["target"] = entry.Identity.ToJson(),
                ["placement"] = ModificationJson.Fixed(entry.Position, entry.Rotation)
            };
            return json.ToString();
        }

        // What the file holds for an object. These read the file only, so the window can ask per row and per frame.
        public bool IsChanged(TargetIdentity target) => Entries.Any(target, _ => true, matchStructure: true);
        public bool HasActivityValue(TargetIdentity target) =>
            Entries.Any(target, item => item["active"] != null && item["active"].Type != JTokenType.Null, matchStructure: true);
        public bool HasMarkerId(TargetIdentity target) => Entries.Any(target, item => item[ReplacementMarkerIds.Member] != null);
        public bool HasTrackBinding(TargetIdentity target) => HasRelationship(target, "trackMarker");
        public bool HasConstructionSegments(TargetIdentity target) => HasRelationship(target, "constructionSegments");
        public bool HasStarterTrack(TargetIdentity target) => Entries.Any(target, item => item["starterPlacement"]?["track"] != null);
        public bool HasStarterWreck(TargetIdentity target) => Entries.Any(target, item => item["starterPlacement"]?["wreck"] != null);
        public NotAppliedModification NotApplied(TargetIdentity target) => NotAppliedEntries.For(target);

        bool HasRelationship(TargetIdentity target, string relation) =>
            Entries.Any(target, item => item["relationships"]?[relation] != null);

        // Why the object's modification was refused; null when it is applied or failed in another way.
        public string Refusal(TargetIdentity target) {
            var failure = NotApplied(target);
            return failure?.Kind == FailureKind.Refused ? failure.Reason : null;
        }

        public string SeveralModificationsBlock(TargetIdentity target) {
            if (Document == null || Blocked != null) return null;
            return Entries.Own(Engine.ResolveUnique(target)).Count > 1 ? SeveralModifications : null;
        }

        public IReadOnlyList<string> Changes(TargetIdentity target) => readout.Lines(target);
        public static IReadOnlyList<string> ChangeLines(ObjectState state, ObjectState before) =>
            ObjectStateFormatter.ChangeLines(state, before, state?.Placement, false);

        // The loaded object of a target, its output and its cleanup state.
        public object Resolve(TargetIdentity target) {
            try {
                return Engine.ResolveUnique(target);
            } catch (InvalidOperationException) {
                return null;
            }
        }

        public DependentOutput Output(TargetIdentity target) => OutputOf(Resolve(target));
        public DependentOutput OutputOf(object resolved) => Engine.Guards.Output(resolved);

        public Outcome RetryOutput(TargetIdentity target, InspectedTarget inspected = null) {
            var outcome = new Outcome();
            try {
                var resolved = Engine.ResolveUnique(target);
                inspected?.Validate(Scene, target, resolved);
                outcome.ResolvedTarget = resolved;
                var pending = Engine.Guards.Output(resolved).Outstanding.Count != 0;
                if (!pending) throw new InvalidOperationException("There is no pending output to retry");
                Scene.RetryOutput(resolved);
                var output = Engine.Guards.Output(resolved);
                if (output.Error != null) throw new InvalidOperationException(output.Error);
                outcome.Applied = true;
            } catch (Exception e) {
                EditFailures.Record(outcome, e);
            }
            return outcome;
        }

        // Read without a scene scan, so the window can poll per frame; pending terrain output is not unverified cleanup.
        public bool CleanupUnverified(TargetIdentity target) => Engine.Guards.UnverifiedCleanup(target) != null;
        public bool CleanupNeedsReload(TargetIdentity target) => Engine.Guards.CleanupNeedsReload(target);
        public IReadOnlyList<string> RemainingState(TargetIdentity target) =>
            Engine.Guards.UnverifiedCleanup(target) ?? Array.Empty<string>();

        // The failure of an object whose cleanup is unverified; null when it has none. Checked before the scene is
        // compared, so incomplete cleanup reports its failure instead of a stale inspection.
        public Outcome GuardOutcome(TargetIdentity target) {
            var guard = Engine.Guards.GuardFor(target, "Cleanup is unverified");
            if (guard == null) return null;
            var outcome = new Outcome();
            EditFailures.Record(outcome, guard);
            return outcome;
        }

        public Outcome Recheck(TargetIdentity target, InspectedTarget inspected = null) => Commits.Recheck(target, inspected);

        // Placement and activity.
        public Outcome Edit(
            TargetIdentity target, Placement placement, bool? active, InspectedTarget inspected = null,
            Action validateBeforeMutation = null) =>
            placements.Edit(target, placement, active, inspected, validateBeforeMutation);
        public Outcome Follow(
            TargetIdentity target, FollowAnchor anchor, InspectedTarget inspected = null, Action validateBeforeMutation = null) =>
            placements.Follow(target, anchor, inspected, validateBeforeMutation);
        public Outcome StopFollowing(TargetIdentity target, InspectedTarget inspected = null) =>
            placements.StopFollowing(target, inspected);
        public FollowingPlacement FollowingOf(TargetIdentity target) => placements.FollowingOf(target);
        public Outcome ClearActivity(TargetIdentity target, InspectedTarget inspected = null) => settings.ClearActivity(target, inspected);

        // Objects that follow moving track.
        public bool HasFollowingPlacement => trackReconciliation.HasFollowingPlacement;
        public bool HasTrackUpdates => trackReconciliation.HasTrackUpdates;
        public IReadOnlyList<KeyValuePair<string, Outcome>> ReconcileFollowingAndPads() => trackReconciliation.Run();

        public static string FollowLogLine(string key, Outcome outcome) {
            var target = outcome.Target?.Path ?? "an unresolved target";
            var did = outcome.UpdatesPadGeometry ? "updated its crossing pad geometry" : "followed its track";
            var failed = outcome.UpdatesPadGeometry ? "could not update its crossing pad geometry" : "could not follow its track";
            var result = outcome.Applied ? did : $"{failed}: {outcome.Error}";
            return $"Modification {key} at {target} {result}";
        }

        // Track binding, pad length and construction segments.
        public Outcome Bind(TargetIdentity target, MarkerBinding binding, InspectedTarget inspected = null) =>
            settings.Bind(target, binding, inspected);
        public Outcome SetPadLength(TargetIdentity target, double? length, InspectedTarget inspected = null) =>
            settings.SetPadLength(target, length, inspected);
        public bool HasPadLength(TargetIdentity target) => settings.HasPadLength(target);
        public Outcome SetConstructionSegments(
            TargetIdentity target, IReadOnlyList<string> ids, InspectedTarget inspected, bool detach = false) =>
            settings.SetConstructionSegments(target, ids, inspected, detach);
        public ConstructionSegments ConstructionSegmentsOf(TargetIdentity target) => Scene.Read(Engine.ResolveUnique(target)).Segments;

        // Replacement marker IDs.
        public Outcome SetMarkerId(TargetIdentity target, string id, InspectedTarget inspected) => markerIds.Set(target, id, inspected);
        public string MarkerIdOf(TargetIdentity target) => markerIds.Current(target);
        public string UnderlyingMarkerId(TargetIdentity target) => markerIds.Underlying(target);
        public string RepairedMarkerId(TargetIdentity target) => markerIds.Repaired(target);
        public IReadOnlyList<string> MarkerIdUsers(TargetIdentity target, string id) => markerIds.Users(target, id);
        public string MarkerIdRefusal(TargetIdentity target, string id) => markerIds.Refusal(target, id);
        public string GenerateMarkerId(TargetIdentity target, Func<int, int> next, out string reason) =>
            markerIds.Generate(target, next, out reason);

        // Crossing detection and bell sound.
        public Outcome Cover(TargetIdentity target, string circuit, CircuitCoverage coverage, InspectedTarget inspected = null) =>
            coverages.Cover(target, circuit, coverage, inspected);
        public Outcome AddDetection(TargetIdentity target, string id, CircuitCoverage tracks, InspectedTarget inspected = null) =>
            coverages.AddDetection(target, id, tracks, inspected);
        public Outcome DeleteDetection(TargetIdentity target, string id, InspectedTarget inspected = null) =>
            coverages.DeleteDetection(target, id, inspected);
        public CoveragePreview PreviewCoverage(
            TargetIdentity target, string circuit, CircuitCoverage coverage, InspectedTarget inspected = null) =>
            coverages.PreviewCoverage(target, circuit, coverage, inspected);
        public CoveragePreview PreviewAddition(
            TargetIdentity target, string id, CircuitCoverage tracks, InspectedTarget inspected = null) =>
            coverages.PreviewAddition(target, id, tracks, inspected);
        public CrossingCoverage Coverage(TargetIdentity target) => coverages.Current(target);
        public string NewDetectionId(Func<int, int> next = null) => coverages.NewDetectionId(next);
        public string CrossingBell(TargetIdentity target) => Scene.Read(Engine.ResolveUnique(target)).CrossingBell;
        public string RecordedCrossingBell(TargetIdentity target) => settings.RecordedCrossingBell(target);
        public IReadOnlyList<CrossingBellOption> CrossingBellOptions(TargetIdentity target) => settings.CrossingBellOptions(target);
        public Outcome SetCrossingBell(TargetIdentity target, string identifier, InspectedTarget inspected = null) =>
            settings.SetCrossingBell(target, identifier, inspected);

        // Starter placement markers.
        public Outcome PlaceStarter(TargetIdentity target, TrackLocation location, InspectedTarget inspected = null) =>
            starters.Place(target, location, inspected);
        public Outcome ClearStarterTrack(TargetIdentity target, InspectedTarget inspected = null) => starters.ClearTrack(target, inspected);
        public Outcome SetStarterWreck(TargetIdentity target, bool wreck, InspectedTarget inspected = null) =>
            starters.SetWreck(target, wreck, inspected);
        public bool? StarterWreck(TargetIdentity target) => starters.Wreck(target);
        public IReadOnlyList<double[]> StarterCut(TargetIdentity target, TrackLocation location) => starters.Cut(target, location);

        // Undo and Redo history.
        public long HistoryState => History.Current;
        public HistoryStep StepOf(long state) => History.StepOf(state);
        public void BeginHistoryExecution() => History.BeginExecution();
        public void EndHistoryExecution(Exception error) => History.EndExecution(error);
        public void HistoryChanged() => History.Changed();
        public void AlignNativeCleanHistory() => History.AlignNativeClean();

        // Save.
        public IReadOnlyList<string> Outstanding(bool nativeDirty) => Saving.Outstanding(nativeDirty);
        public bool IsDirty(bool nativeDirty) => Outstanding(nativeDirty).Count != 0;
        public string SaveRefusalBeforeWrite() => Saving.RefusalBeforeWrite();
        public void BeginSave() => Saving.Begin();
        public void CompleteNativeSave() => Saving.CompleteNativeSave();
        public string FailSave(Exception error) => Saving.Fail(error);

        public string ExitWarning(bool nativeDirty) {
            var outstanding = Outstanding(nativeDirty);
            if (outstanding.Count == 0) return null;
            var incomplete = IncompleteOperation == null ? "" : $" {IncompleteOperation}";
            return $"Changes to the {OutstandingWriteList(outstanding)} are still unsaved.{incomplete}";
        }
    }
}
