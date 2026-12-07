// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.PatchFiles {
    public enum EmptyFileChoice { Remove, Keep, Cancel }

    internal sealed class EmptyFileCleanupCoordinator {
        sealed class EmptyFileRemoval {
            public EmptyFileChoice Choice;
            public bool Cancelled, Completed;
        }

        const string RemoveAllName = "Remove all modifications";
        readonly PatchEditingSession session;
        EmptyFileRemoval emptyFileRemoval;
        List<Action> removalActions;
        bool deletedForCleanup;
        string removedDependency;

        internal EmptyFileCleanupCoordinator(PatchEditingSession session) { this.session = session; }

        internal bool TryCaptureAction(Action action) {
            if (removalActions == null) return false;
            removalActions.Add(action);
            return true;
        }

        int ModificationCount => session.ModificationCount;
        bool CanChooseCleanup => session.Document != null && session.Blocked == null && session.VersionRecovery.SaveRefusal == null
            && !session.VersionRecovery.FreshStartPending && !session.VersionRecovery.AcceptedVersion;
        internal bool CanOfferEmptyFileCleanup => CanChooseCleanup && ModificationCount == 0 && session.Saving.DiskText != null && !HasPendingEmptyFileCleanup;
        internal bool HasPendingEmptyFileCleanup => ModificationCount == 0 && emptyFileRemoval?.Choice == EmptyFileChoice.Remove
            && !emptyFileRemoval.Cancelled && !emptyFileRemoval.Completed;
        internal bool KeepNewEmptyFile => ModificationCount == 0 && session.Saving.DiskText == null && emptyFileRemoval?.Choice == EmptyFileChoice.Keep && !emptyFileRemoval.Cancelled;
        internal bool PendingFileDeletion => HasPendingEmptyFileCleanup && !deletedForCleanup && session.Saving.DiskText != null;
        internal bool RestoreDeletedFile => deletedForCleanup && !HasPendingEmptyFileCleanup
            && (emptyFileRemoval?.Choice != EmptyFileChoice.Remove || emptyFileRemoval.Cancelled);
        internal bool HasRemovedDependency => removedDependency != null;

        internal void CancelIfModificationsPresent() {
            if (emptyFileRemoval != null && ModificationCount != 0) emptyFileRemoval.Cancelled = true;
        }

        internal void ResetAfterSave() {
            deletedForCleanup = false;
            removedDependency = null;
            if (emptyFileRemoval?.Choice == EmptyFileChoice.Keep) emptyFileRemoval.Cancelled = true;
        }

        internal IReadOnlyList<string> CleanupUnknownContent {
            get {
                if (session.Document == null) return Array.Empty<string>();
                return session.Document.Root.Properties().Where(p => p.Name != "formatVersion" && p.Name != "sourceMap" && p.Name != "modifications")
                    .Select(p => p.Path).Concat(((JObject)session.Document.Root["sourceMap"]).Properties().Where(p => p.Name != "mapId").Select(p => p.Path)).ToArray();
            }
        }

        internal IReadOnlyList<string> CleanupForRemoval(TargetIdentity target) {
            if (!CanChooseCleanup || target == null || ModificationCount == 0) return null;
            var modObject = session.ModObjectEdits.Key(target);
            if (modObject != null) {
                var root = (string)session.Document.Modifications[modObject]["target"]["path"];
                return session.ModObjectEdits.ChildKeys(modObject, root).Count + 1 == ModificationCount ? CleanupUnknownContent : null;
            }
            return ModificationCount == 1 && session.IsChanged(target) ? CleanupUnknownContent : null;
        }

        internal Outcome Remove(TargetIdentity target, InspectedTarget inspected, EmptyFileChoice choice) {
            if (choice == EmptyFileChoice.Cancel) return new Outcome();
            if (CleanupForRemoval(target) == null) return new Outcome { Error = "The scene patch file changed. Review the removal again." };
            return ApplyRemoval(choice, "Remove scene modification", () => session.Settings.Remove(target, inspected));
        }

        // Several targets with one owner leave together, in the given order, as one Undo step; a failure undoes all of them.
        internal IReadOnlyList<string> CleanupForRemoval(IReadOnlyList<TargetIdentity> targets) {
            if (targets == null || targets.Count == 0) return null;
            if (targets.Count == 1) return CleanupForRemoval(targets[0]);
            if (!CanChooseCleanup || ModificationCount == 0 || targets.Any(target => session.ModObjectEdits.Key(target) != null)) return null;
            return targets.Count(session.IsChanged) == ModificationCount ? CleanupUnknownContent : null;
        }

        internal Outcome RemoveTogether(
            IReadOnlyList<TargetIdentity> targets, InspectedTarget inspected, EmptyFileChoice? choice = null) {
            if (choice == EmptyFileChoice.Cancel) return new Outcome();
            Outcome RemoveEach() {
                var outcome = new Outcome { Applied = true, Unchanged = true };
                for (var i = 0; i < targets.Count; i++) {
                    if (!session.IsChanged(targets[i])) continue;
                    outcome = session.Settings.Remove(targets[i], i == 0 ? inspected : null);
                    if (!outcome.Applied) return outcome;
                }
                return outcome;
            }
            if (choice.HasValue) {
                if (CleanupForRemoval(targets) == null) return new Outcome { Error = "The scene patch file changed. Review the removal again." };
                return ApplyRemoval(choice.Value, "Remove scene modification", RemoveEach, keepStepKeys: true);
            }
            var actions = new List<Action>();
            var priorSteps = session.Imports.SnapshotStepKeys();
            removalActions = actions;
            Outcome removed;
            try { removed = RemoveEach(); }
            finally { removalActions = null; }
            if (!removed.Applied) {
                if (actions.Count > 0) RunRemovalActions(actions);
                session.Imports.RestoreStepKeys(priorSteps);
                return removed;
            }
            if (actions.Count > 0) session.History.Register(() => ReplayTogether(actions), "Remove scene modification");
            return removed;
        }

        void ReplayTogether(List<Action> actions) {
            var inverse = RunRemovalActions(actions);
            session.History.Register(() => ReplayTogether(inverse), "Remove scene modification");
        }

        internal Outcome ChooseEmptyFileCleanup(EmptyFileChoice choice) {
            if (choice == EmptyFileChoice.Cancel || choice == EmptyFileChoice.Keep) return new Outcome { Applied = true, Unchanged = true };
            if (!CanOfferEmptyFileCleanup) return new Outcome { Error = "The scene patch file changed. Review the removal again." };
            return ApplyRemoval(choice, "Remove empty scene patch file on Save", () => new Outcome { Applied = true });
        }

        internal Outcome RemoveAll(EmptyFileChoice choice) {
            if (choice == EmptyFileChoice.Cancel) return new Outcome();
            if (!CanChooseCleanup || ModificationCount == 0) return new Outcome { Error = "The scene patch file changed. Review the removal again." };
            return ApplyRemoval(choice, RemoveAllName, RemoveAllEntries);
        }

        Outcome RemoveAllEntries() {
            var outcome = new Outcome();
            try {
                while (ModificationCount != 0) {
                    var keys = session.Document.Modifications.Properties().Select(p => p.Name).OrderBy(k => k, StringComparer.Ordinal).ToArray();
                    // Withdraw dependents before prerequisites; a cycle has no scene effect if all its entries failed to apply.
                    var key = keys.FirstOrDefault(k => session.Dependencies.Dependents(k).Count == 0) ?? keys.FirstOrDefault(k => session.NotAppliedEntries.Of(k) != null);
                    if (key == null) throw new InvalidOperationException("The patcher couldn't remove the modifications in dependency order.");
                    var value = (JObject)session.Document.Modifications[key];
                    var notApplied = session.NotAppliedEntries.Of(key);
                    TargetIdentity target = null;
                    try { target = TargetIdentity.Parse(value["target"] as JObject); }
                    catch (InvalidOperationException) when (notApplied != null) { }
                    var resolved = target == null ? null : session.Resolve(target);
                    if (target != null && (session.CleanupUnverified(target) || resolved != null && session.Engine.Guards.IsUnsafe(resolved)))
                        throw new InvalidOperationException("Cleanup for this object could not be verified. " + WindowGuidance.RecheckBeforeEditing);
                    if (notApplied != null) {
                        ReplayUnappliedRemoval(key, null, notApplied.Reason, session.VersionRecovery.VersionGeneration, session.Imports.KeyGeneration(key));
                        session.Imports.RecordStepKey(key);
                    } else if (value[ModObjects.SourceMember] != null) {
                        var entries = session.ModObjectEdits.Withdraw(key, target);
                        session.History.RecordStep(RemoveAllName, key, (g, kg) => session.ModObjectEdits.Replay(RemoveAllName, key, target, entries, g, kg));
                    } else {
                        if (resolved == null) throw new InvalidOperationException("The patcher couldn't find the object for modification " + key + ".");
                        session.Scene.Preflight(resolved);
                        session.Commits.Commit(target, resolved, null, key, value, null);
                        session.History.RecordStep(RemoveAllName, key, (g, kg) => session.Steps.Replay(RemoveAllName, key, target, value, g, kg));
                    }
                }
                outcome.Applied = true;
            } catch (Exception e) { EditFailures.Record(outcome, e); }
            return outcome;
        }

        void ReplayUnappliedRemoval(string key, JObject value, string reason, int generation, int keyGeneration) {
            var current = value;
            if (generation == session.VersionRecovery.VersionGeneration && keyGeneration == session.Imports.KeyGeneration(key)) {
                current = (JObject)session.Document.Modifications[key];
                session.Document.Replace(key, value);
                if (value != null) session.NotAppliedEntries.Refuse(key, value, reason);
            }
            session.History.Register(() => ReplayUnappliedRemoval(key, current, reason, generation, keyGeneration), RemoveAllName);
        }

        Outcome ApplyRemoval(EmptyFileChoice choice, string name, Func<Outcome> remove, bool keepStepKeys = false) {
            var prior = emptyFileRemoval;
            var priorSteps = name == RemoveAllName || keepStepKeys ? session.Imports.SnapshotStepKeys() : null;
            var actions = new List<Action>();
            removalActions = actions;
            Outcome outcome;
            try { outcome = remove(); }
            finally { removalActions = null; }
            if (!outcome.Applied) {
                if (actions.Count > 0) RunRemovalActions(actions);
                if (priorSteps != null) session.Imports.RestoreStepKeys(priorSteps);
                return outcome;
            }
            emptyFileRemoval = new EmptyFileRemoval { Choice = choice };
            var generation = session.VersionRecovery.VersionGeneration;
            session.History.Register(() => ReplayRemoval(name, actions, prior, generation), name);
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
            if (session.VersionRecovery.VersionGeneration == generation) {
                emptyFileRemoval = prior;
                if (prior != null && !deletedForCleanup) prior.Completed = false;
            }
            session.History.Register(() => ReplayRemoval(name, inverse, current, generation), name);
        }

        internal void CancelIfFileChanged(string text) {
            if (HasPendingEmptyFileCleanup && session.Saving.ChangedOutside(text)) CancelPending();
        }

        internal void CancelPending() {
            if (HasPendingEmptyFileCleanup) emptyFileRemoval.Cancelled = true;
        }

        internal void SaveCleanup() {
            // Consent is only valid for the empty editor document and the file as last read or saved by this session.
            if (!HasPendingEmptyFileCleanup) return;
            if (!deletedForCleanup) {
                try {
                    var fresh = ReadCleanupInfo();
                    if (String.Equals(session.Saving.InfoText, fresh, StringComparison.Ordinal)) DependencyMetadata.Remove(fresh, session.PatcherId, out _);
                    CancelIfFileChanged(session.Storage.ReadScenePatchFile());
                    if (!HasPendingEmptyFileCleanup) {
                        session.VersionRecovery.CheckFileVersion();
                        throw new InvalidOperationException("The patcher canceled removal because the scene patch file changed outside scene patch editing.");
                    }
                    var hadFile = session.Saving.DiskText != null;
                    if (hadFile) { session.Storage.DeleteScenePatchFile(); session.Saving.Written.Add(PatchEditingSession.PatchData); }
                    deletedForCleanup = hadFile;
                    session.Saving.AdoptSavedText(null);
                } catch (Exception e) { throw new InvalidOperationException("The patcher couldn't remove the scene patch file. " + PatcherLog.Reason(e), e); }
            }
            try {
                var fresh = ReadCleanupInfo();
                if (String.Equals(session.Saving.InfoText, fresh, StringComparison.Ordinal)) {
                    var next = DependencyMetadata.Remove(fresh, session.PatcherId, out var removed);
                    if (next != null) { session.Storage.WriteModInfo(next); session.Saving.InfoText = next; removedDependency = removed; session.Saving.Written.Add(PatchEditingSession.Metadata); }
                }
                emptyFileRemoval.Completed = true;
            } catch (Exception e) { throw new InvalidOperationException("The patcher couldn't remove the Scene Patcher dependency. " + PatcherLog.Reason(e), e); }
        }

        // Deleting a dependency requires an unchanged, readable Info.json; a failed read withholds consent.
        string ReadCleanupInfo() {
            try { return session.Storage.ReadModInfo(); }
            catch (System.IO.IOException) { return null; }
            catch (System.Text.DecoderFallbackException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        internal void RestoreDependency() {
            try {
                var fresh = session.Storage.ReadModInfo();
                var next = DependencyMetadata.Restore(fresh, session.PatcherId, removedDependency);
                if (next != null) { session.Storage.WriteModInfo(next); session.Saving.Written.Add(PatchEditingSession.Metadata); }
                session.Saving.InfoText = next ?? fresh;
                removedDependency = null;
            } catch (Exception e) { throw new InvalidOperationException("The patcher couldn't restore the Scene Patcher dependency. " + PatcherLog.Reason(e), e); }
        }
    }
}
