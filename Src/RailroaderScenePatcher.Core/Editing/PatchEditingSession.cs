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
            Placements = new PlacementEdits(this);
            MarkerIds = new MarkerIdEdits(this);
            Coverages = new CoverageEdits(this);
            Starters = new StarterEdits(this);
            Settings = new SettingEdits(this);
            ModObjectEdits = new ModObjectEdits(this);
            TrackReconciliation = new TrackReconciliation(this, Commits);
            Readout = new ChangeReadout(this);
            ReloadAdvisor = new ReloadAdvisor(this);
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
        internal PlacementEdits Placements { get; }
        internal MarkerIdEdits MarkerIds { get; }
        internal CoverageEdits Coverages { get; }
        internal StarterEdits Starters { get; }
        internal SettingEdits Settings { get; }
        internal ModObjectEdits ModObjectEdits { get; }
        internal TrackReconciliation TrackReconciliation { get; }
        internal ChangeReadout Readout { get; }
        internal ReloadAdvisor ReloadAdvisor { get; }

        // The key under which the scene patch file was applied; it scopes the identities of what the file adds.
        public string ScenePatchFileKey { get; }
        // Why the file can't be edited; null when it can.
        public string Blocked { get; internal set; }
        // An operation that left the session in a state that Save or a reload has to settle.
        public string IncompleteOperation { get; internal set; }
        public string ScenePatchFileText => Document == null ? Saving.DiskText : Document.Serialize();
        public string MinimumPatcherVersion => RequiredPatcherVersion.Of(Document, Scene);
        public int ModificationCount => Document?.Modifications.Count ?? 0;
        string SceneTargetMap => Document == null ? null : (string)Document.Root["sourceMap"]["mapId"];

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

        bool HasRelationship(TargetIdentity target, string relation) =>
            Entries.Any(target, item => item["relationships"]?[relation] != null);

        // Why the object's modification was refused; null when it is applied or failed in another way.
        public string Refusal(TargetIdentity target) {
            var failure = NotAppliedEntries.For(target);
            return failure?.Kind == FailureKind.Refused ? failure.Reason : null;
        }

        public string SeveralModificationsBlock(TargetIdentity target) {
            if (Document == null || Blocked != null) return null;
            return Entries.Own(Engine.ResolveUnique(target)).Count > 1 ? SeveralModifications : null;
        }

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

        // What the loaded object currently has, read from the scene.
        public ConstructionSegments ConstructionSegmentsOf(TargetIdentity target) => Scene.Read(Engine.ResolveUnique(target)).Segments;
        public string CrossingBell(TargetIdentity target) => Scene.Read(Engine.ResolveUnique(target)).CrossingBell;

        public string ExitWarning(bool nativeDirty) {
            var outstanding = Saving.Outstanding(nativeDirty);
            if (outstanding.Count == 0) return null;
            var incomplete = IncompleteOperation == null ? "" : $" {IncompleteOperation}";
            return $"Changes to the {OutstandingWriteList(outstanding)} are still unsaved.{incomplete}";
        }
    }
}
