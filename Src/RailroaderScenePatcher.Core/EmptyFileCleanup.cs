// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace RailroaderScenePatcher.Core {
    public enum EmptyFileChoice { Remove, Keep, Cancel }

    public sealed partial class PatchEditingSession {
        sealed class EmptyFileRemoval {
            public EmptyFileChoice Choice;
            public bool Cancelled, Completed;
        }

        EmptyFileRemoval emptyFileRemoval;
        List<Action> removalActions;
        bool deletedForCleanup;
        string removedDependency;

        public int ModificationCount => scenePatchFile?.Modifications.Count ?? 0;
        bool CanChooseCleanup => scenePatchFile != null && Blocked == null && SaveRefusal == null && replacementBackup == null && !acceptedVersion;
        public bool CanOfferEmptyFileCleanup => CanChooseCleanup && ModificationCount == 0 && diskText != null && !HasPendingEmptyFileCleanup;
        public bool HasPendingEmptyFileCleanup => ModificationCount == 0 && emptyFileRemoval?.Choice == EmptyFileChoice.Remove
            && !emptyFileRemoval.Cancelled && !emptyFileRemoval.Completed;
        bool KeepNewEmptyFile => ModificationCount == 0 && diskText == null && emptyFileRemoval?.Choice == EmptyFileChoice.Keep && !emptyFileRemoval.Cancelled;
        bool PendingFileDeletion => HasPendingEmptyFileCleanup && !deletedForCleanup && diskText != null;
        bool RestoreDeletedFile => deletedForCleanup && !HasPendingEmptyFileCleanup
            && (emptyFileRemoval?.Choice != EmptyFileChoice.Remove || emptyFileRemoval.Cancelled);

        // These are the members left in the resulting empty document that this version does not recognize.
        public IReadOnlyList<string> CleanupUnknownContent {
            get {
                if (scenePatchFile == null) return Array.Empty<string>();
                return scenePatchFile.Root.Properties().Where(p => p.Name != "formatVersion" && p.Name != "sourceMap" && p.Name != "modifications")
                    .Select(p => p.Path).Concat(((JObject)scenePatchFile.Root["sourceMap"]).Properties().Where(p => p.Name != "mapId").Select(p => p.Path)).ToArray();
            }
        }

        public IReadOnlyList<string> CleanupForRemoval(TargetIdentity target) {
            if (!CanChooseCleanup || target == null || ModificationCount == 0) return null;
            var modObject = ModObjectKey(target);
            if (modObject != null) {
                var root = (string)scenePatchFile.Modifications[modObject]["target"]["path"];
                return ModObjectChildKeys(modObject, root).Count + 1 == ModificationCount ? CleanupUnknownContent : null;
            }
            return ModificationCount == 1 && IsChanged(target) ? CleanupUnknownContent : null;
        }

        public Outcome Remove(TargetIdentity target, InspectedTarget inspected, EmptyFileChoice choice) {
            if (choice == EmptyFileChoice.Cancel) return new Outcome();
            if (CleanupForRemoval(target) == null) return new Outcome { Error = "The scene patch file changed. Review the removal again." };
            return ApplyRemoval(choice, "Remove scene modification", () => Remove(target, inspected));
        }

        public Outcome ChooseEmptyFileCleanup(EmptyFileChoice choice) {
            if (choice == EmptyFileChoice.Cancel || choice == EmptyFileChoice.Keep) return new Outcome { Applied = true, Unchanged = true };
            if (!CanOfferEmptyFileCleanup) return new Outcome { Error = "The scene patch file changed. Review the removal again." };
            return ApplyRemoval(choice, "Remove empty scene patch file on Save", () => new Outcome { Applied = true });
        }

        const string RemoveAllName = "Remove all modifications";

        public Outcome RemoveAll(EmptyFileChoice choice) {
            if (choice == EmptyFileChoice.Cancel) return new Outcome();
            if (!CanChooseCleanup || ModificationCount == 0) return new Outcome { Error = "The scene patch file changed. Review the removal again." };
            return ApplyRemoval(choice, RemoveAllName, RemoveAllEntries);
        }

        Outcome RemoveAllEntries() {
            var outcome = new Outcome();
            try {
                while (ModificationCount != 0) {
                    var keys = scenePatchFile.Modifications.Properties().Select(p => p.Name).OrderBy(k => k, StringComparer.Ordinal).ToArray();
                    // Withdraw dependents before their prerequisites. A cycle has no scene effect if all its entries failed to apply.
                    var key = keys.FirstOrDefault(k => Dependents(k).Count == 0) ?? keys.FirstOrDefault(k => NotAppliedOf(k) != null);
                    if (key == null) throw new InvalidOperationException("The modifications could not be removed in dependency order.");
                    var value = (JObject)scenePatchFile.Modifications[key];
                    var notApplied = NotAppliedOf(key);
                    TargetIdentity target = null;
                    try { target = PatchEngine.ParseTarget(value["target"] as JObject); }
                    catch (InvalidOperationException) when (notApplied != null) { }
                    var resolved = target == null ? null : Resolve(target);
                    if (target != null && (CleanupUnverified(target) || resolved != null && engine.IsUnsafe(resolved)))
                        throw new InvalidOperationException("Cleanup for this object could not be verified. " + WindowGuidance.RecheckBeforeEditing);
                    var generation = versionGeneration;
                    var keyGeneration = KeyGeneration(key);
                    if (notApplied != null) {
                        ReplayUnappliedRemoval(key, null, notApplied.Reason, generation, keyGeneration);
                    } else if (value[ModObjects.SourceMember] != null) {
                        var entries = Withdraw(key, target);
                        RegisterPatchAction(() => ReplayModObject(RemoveAllName, key, target, entries, generation, keyGeneration), RemoveAllName);
                    } else {
                        if (resolved == null) throw new InvalidOperationException("The object of modification " + key + " could not be found.");
                        scene.Preflight(resolved);
                        Commit(target, resolved, null, key, value, null);
                        RegisterPatchAction(() => Replay(RemoveAllName, key, target, value, generation, keyGeneration, false, false), RemoveAllName);
                    }
                    stepKeys.Add(key);
                }
                outcome.Applied = true;
            } catch (Exception e) { Fail(outcome, e); }
            return outcome;
        }

        void ReplayUnappliedRemoval(string key, JObject value, string reason, int generation, int keyGeneration) {
            var current = value;
            if (generation == versionGeneration && keyGeneration == KeyGeneration(key)) {
                current = (JObject)scenePatchFile.Modifications[key];
                scenePatchFile.Replace(key, value);
                if (value != null) Refuse(key, value, reason);
            }
            RegisterPatchAction(() => ReplayUnappliedRemoval(key, current, reason, generation, keyGeneration), RemoveAllName);
        }

        Outcome ApplyRemoval(EmptyFileChoice choice, string name, Func<Outcome> remove) {
            var prior = emptyFileRemoval;
            var priorSteps = name == RemoveAllName ? stepKeys.ToArray() : null;
            var actions = new List<Action>();
            removalActions = actions;
            Outcome outcome;
            try { outcome = remove(); }
            finally { removalActions = null; }
            if (!outcome.Applied) {
                if (actions.Count > 0) RunRemovalActions(actions);
                if (priorSteps != null) { stepKeys.Clear(); stepKeys.UnionWith(priorSteps); }
                return outcome;
            }
            emptyFileRemoval = new EmptyFileRemoval { Choice = choice };
            var generation = versionGeneration;
            RegisterPatchAction(() => ReplayRemoval(name, actions, prior, generation), name);
            return outcome;
        }

        List<Action> RunRemovalActions(List<Action> actions) {
            var inverse = new List<Action>();
            removalActions = inverse;
            try {
                for (var i = actions.Count - 1; i >= 0; i--) actions[i]();
            } finally { removalActions = null; }
            return inverse;
        }

        void ReplayRemoval(string name, List<Action> actions, EmptyFileRemoval prior, int generation) {
            var inverse = RunRemovalActions(actions);
            var current = emptyFileRemoval;
            if (versionGeneration == generation) {
                emptyFileRemoval = prior;
                if (prior != null && !deletedForCleanup) prior.Completed = false;
            }
            RegisterPatchAction(() => ReplayRemoval(name, inverse, current, generation), name);
        }

        void CancelCleanupIfFileChanged(string text) {
            if (HasPendingEmptyFileCleanup && ChangedOutside(text)) CancelPendingCleanup();
        }

        void CancelPendingCleanup() {
            if (HasPendingEmptyFileCleanup) emptyFileRemoval.Cancelled = true;
        }

        void SaveEmptyFileCleanup() {
            // Consent is only valid for the empty editor document and the file as last read or saved by this session.
            if (!HasPendingEmptyFileCleanup) return;
            if (!deletedForCleanup) {
                try {
                    var fresh = ReadCleanupInfo();
                    // Validate the possible metadata change before deleting the patch file.
                    if (String.Equals(info, fresh, StringComparison.Ordinal)) DependencyMetadata.Remove(fresh, patcherId, out _);
                    CancelCleanupIfFileChanged(storage.ReadScenePatchFile());
                    if (!HasPendingEmptyFileCleanup) {
                        CheckFileVersion();
                        throw new InvalidOperationException("The scene patch file changed outside scene patch editing. Its removal was canceled.");
                    }
                    var hadFile = diskText != null;
                    if (hadFile) { storage.DeleteScenePatchFile(); written.Add(PatchData); }
                    deletedForCleanup = hadFile;
                    diskText = null; saved = null; comparedVersion = -1;
                } catch (Exception e) { throw new InvalidOperationException("The scene patch file was not removed. " + PatcherLog.Reason(e), e); }
            }
            try {
                var fresh = ReadCleanupInfo();
                if (String.Equals(info, fresh, StringComparison.Ordinal)) {
                    var next = DependencyMetadata.Remove(fresh, patcherId, out var removed);
                    if (next != null) { storage.WriteModInfo(next); info = next; removedDependency = removed; written.Add(Metadata); }
                }
                emptyFileRemoval.Completed = true;
            } catch (Exception e) { throw new InvalidOperationException("The Scene Patcher dependency was not removed. " + PatcherLog.Reason(e), e); }
        }

        // Deleting a dependency requires an unchanged readable Info.json. A failed read cannot grant consent to edit it.
        string ReadCleanupInfo() {
            try { return storage.ReadModInfo(); }
            catch (System.IO.IOException) { return null; }
            catch (System.Text.DecoderFallbackException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        void RestoreEmptyFileDependency() {
            try {
                var fresh = storage.ReadModInfo();
                var next = DependencyMetadata.Restore(fresh, patcherId, removedDependency);
                if (next != null) { storage.WriteModInfo(next); written.Add(Metadata); }
                info = next ?? fresh;
                removedDependency = null;
            } catch (Exception e) { throw new InvalidOperationException("The Scene Patcher dependency was not restored. " + PatcherLog.Reason(e), e); }
        }
    }
}
