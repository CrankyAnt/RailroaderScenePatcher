// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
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
        const string RemoveName = "Remove scene modification";
        const string ChangedSinceReview = "The scene patch file changed. Review the removal again.";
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
        bool ChoseRemoval => emptyFileRemoval?.Choice == EmptyFileChoice.Remove && !emptyFileRemoval.Cancelled;
        internal bool CanOfferEmptyFileCleanup =>
            CanChooseCleanup && ModificationCount == 0 && session.Saving.DiskText != null && !HasPendingEmptyFileCleanup;
        internal bool HasPendingEmptyFileCleanup => ModificationCount == 0 && ChoseRemoval && !emptyFileRemoval.Completed;
        internal bool KeepNewEmptyFile => ModificationCount == 0 && session.Saving.DiskText == null
            && emptyFileRemoval?.Choice == EmptyFileChoice.Keep && !emptyFileRemoval.Cancelled;
        internal bool PendingFileDeletion => HasPendingEmptyFileCleanup && !deletedForCleanup && session.Saving.DiskText != null;
        internal bool RestoreDeletedFile => deletedForCleanup && !HasPendingEmptyFileCleanup && !ChoseRemoval;
        internal bool HasRemovedDependency => removedDependency != null;

        internal void CancelIfModificationsPresent() {
            if (emptyFileRemoval != null && ModificationCount != 0) emptyFileRemoval.Cancelled = true;
        }

        internal void ResetAfterSave() {
            deletedForCleanup = false;
            removedDependency = null;
            if (emptyFileRemoval?.Choice == EmptyFileChoice.Keep) emptyFileRemoval.Cancelled = true;
        }

        // Members of the document beyond those an empty scene patch file needs; removing the file also removes these.
        internal IReadOnlyList<string> CleanupUnknownContent {
            get {
                if (session.Document == null) return Array.Empty<string>();
                var root = session.Document.Root;
                var rootExtras = root.Properties().Where(p => !ScenePatchSchema.Document.Contains(p.Name, StringComparer.Ordinal));
                var mapExtras = ((JObject)root["sourceMap"]).Properties().Where(p => p.Name != "mapId");
                return rootExtras
                    .Concat(mapExtras)
                    .Select(p => p.Path)
                    .ToArray();
            }
        }

        internal IReadOnlyList<string> CleanupForRemoval(TargetIdentity target) {
            if (!CanChooseCleanup || target == null || ModificationCount == 0) return null;
            var modObject = session.ModObjectEdits.Key(target);
            if (modObject == null) return ModificationCount == 1 && session.IsChanged(target) ? CleanupUnknownContent : null;
            var root = (string)session.Document.Modifications[modObject]["target"]["path"];
            var removesAll = session.ModObjectEdits.ChildKeys(modObject, root).Count + 1 == ModificationCount;
            return removesAll ? CleanupUnknownContent : null;
        }

        internal Outcome Remove(TargetIdentity target, InspectedTarget inspected, EmptyFileChoice choice) {
            if (choice == EmptyFileChoice.Cancel) return new Outcome();
            if (CleanupForRemoval(target) == null) return new Outcome { Error = ChangedSinceReview };
            return ApplyRemoval(choice, RemoveName, () => session.Settings.Remove(target, inspected));
        }

        // Several targets with one owner leave together, in the given order, as one Undo step; a failure undoes all of them.
        internal IReadOnlyList<string> CleanupForRemoval(IReadOnlyList<TargetIdentity> targets) {
            if (targets == null || targets.Count == 0) return null;
            if (targets.Count == 1) return CleanupForRemoval(targets[0]);
            if (!CanChooseCleanup || ModificationCount == 0) return null;
            if (targets.Any(target => session.ModObjectEdits.Key(target) != null)) return null;
            return targets.Count(session.IsChanged) == ModificationCount ? CleanupUnknownContent : null;
        }

        internal Outcome RemoveTogether(IReadOnlyList<TargetIdentity> targets, InspectedTarget inspected, EmptyFileChoice? choice = null) {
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
                if (CleanupForRemoval(targets) == null) return new Outcome { Error = ChangedSinceReview };
                return ApplyRemoval(choice.Value, RemoveName, RemoveEach, keepStepKeys: true);
            }
            var actions = new List<Action>();
            var removed = RecordRemoval(RemoveEach, actions, session.Imports.SnapshotStepKeys());
            if (removed.Applied && actions.Count > 0) session.History.Register(() => ReplayTogether(actions), RemoveName);
            return removed;
        }

        void ReplayTogether(List<Action> actions) {
            var inverse = RunRemovalActions(actions);
            session.History.Register(() => ReplayTogether(inverse), RemoveName);
        }

        internal Outcome ChooseEmptyFileCleanup(EmptyFileChoice choice) {
            if (choice == EmptyFileChoice.Cancel || choice == EmptyFileChoice.Keep) return new Outcome { Applied = true, Unchanged = true };
            if (!CanOfferEmptyFileCleanup) return new Outcome { Error = ChangedSinceReview };
            return ApplyRemoval(choice, "Remove empty scene patch file on Save", () => new Outcome { Applied = true });
        }

        internal Outcome RemoveAll(EmptyFileChoice choice) {
            if (choice == EmptyFileChoice.Cancel) return new Outcome();
            if (!CanChooseCleanup || ModificationCount == 0) return new Outcome { Error = ChangedSinceReview };
            return ApplyRemoval(choice, RemoveAllName, RemoveAllEntries);
        }

        Outcome RemoveAllEntries() {
            var outcome = new Outcome();
            try {
                while (ModificationCount != 0) RemoveNextEntry();
                outcome.Applied = true;
            } catch (Exception e) { EditFailures.Record(outcome, e); }
            return outcome;
        }

        // Withdraw dependents before prerequisites; a cycle has no scene effect if all its entries failed to apply.
        void RemoveNextEntry() {
            var keys = session.Document.Modifications.Properties()
                .Select(p => p.Name)
                .OrderBy(k => k, StringComparer.Ordinal)
                .ToArray();
            var key = keys.FirstOrDefault(k => session.Dependencies.Dependents(k).Count == 0)
                ?? keys.FirstOrDefault(k => session.NotAppliedEntries.Of(k) != null)
                ?? throw new InvalidOperationException("The patcher couldn't remove the modifications in dependency order.");
            var value = (JObject)session.Document.Modifications[key];
            var notApplied = session.NotAppliedEntries.Of(key);
            TargetIdentity target = null;
            try { target = TargetIdentity.Parse(value["target"] as JObject); }
            catch (InvalidOperationException) when (notApplied != null) { }
            var resolved = target == null ? null : session.Resolve(target);
            if (target != null && (session.CleanupUnverified(target) || (resolved != null && session.Engine.Guards.IsUnsafe(resolved))))
                throw new InvalidOperationException(
                    "Cleanup for this object could not be verified. " + WindowGuidance.RecheckBeforeEditing);
            if (notApplied != null) {
                ReplayUnappliedRemoval(key, null, notApplied.Reason,
                    session.VersionRecovery.VersionGeneration, session.Imports.KeyGeneration(key));
                session.Imports.RecordStepKey(key);
            } else if (value[ModObjects.SourceMember] != null) {
                var entries = session.ModObjectEdits.Withdraw(key, target);
                session.History.RecordStep(RemoveAllName, key,
                    (g, kg) => session.ModObjectEdits.Replay(RemoveAllName, key, target, entries, g, kg));
            } else {
                if (resolved == null) throw new InvalidOperationException($"The patcher couldn't find the object for modification {key}.");
                session.Scene.Preflight(resolved);
                session.Commits.Commit(target, resolved, null, key, value, null);
                session.History.RecordStep(RemoveAllName, key, (g, kg) => session.Steps.Replay(RemoveAllName, key, target, value, g, kg));
            }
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
            var outcome = RecordRemoval(remove, actions, priorSteps);
            if (!outcome.Applied) return outcome;
            emptyFileRemoval = new EmptyFileRemoval { Choice = choice };
            var generation = session.VersionRecovery.VersionGeneration;
            session.History.Register(() => ReplayRemoval(name, actions, prior, generation), name);
            return outcome;
        }

        // Runs remove while collecting its undo actions; a failed removal is undone at once.
        Outcome RecordRemoval(Func<Outcome> remove, List<Action> actions, string[] priorSteps) {
            removalActions = actions;
            Outcome outcome;
            try { outcome = remove(); }
            finally { removalActions = null; }
            if (outcome.Applied) return outcome;
            if (actions.Count > 0) RunRemovalActions(actions);
            if (priorSteps != null) session.Imports.RestoreStepKeys(priorSteps);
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

        // Consent is only valid for the empty editor document and the file as last read or saved by this session.
        internal void SaveCleanup() {
            if (!HasPendingEmptyFileCleanup) return;
            if (!deletedForCleanup) {
                try { DeleteFileForCleanup(); }
                catch (Exception e) { throw Failure("remove the scene patch file", e); }
            }
            try {
                var fresh = ReadCleanupInfo();
                if (String.Equals(session.Saving.InfoText, fresh, StringComparison.Ordinal)) {
                    var next = DependencyMetadata.Remove(fresh, session.PatcherId, out var removed);
                    if (next != null) {
                        session.Storage.WriteModInfo(next);
                        session.Saving.InfoText = next;
                        removedDependency = removed;
                        session.Saving.Written.Add(PatchEditingSession.Metadata);
                    }
                }
                emptyFileRemoval.Completed = true;
            } catch (Exception e) { throw Failure("remove the Scene Patcher dependency", e); }
        }

        static InvalidOperationException Failure(string action, Exception cause) =>
            new InvalidOperationException($"The patcher couldn't {action}. {PatcherLog.Reason(cause)}", cause);

        void DeleteFileForCleanup() {
            var fresh = ReadCleanupInfo();
            // A dry run: an Info.json the dependency can't be removed from stops cleanup before the file is deleted.
            if (String.Equals(session.Saving.InfoText, fresh, StringComparison.Ordinal))
                DependencyMetadata.Remove(fresh, session.PatcherId, out _);
            CancelIfFileChanged(session.Storage.ReadScenePatchFile());
            if (!HasPendingEmptyFileCleanup) {
                session.VersionRecovery.CheckFileVersion();
                throw new InvalidOperationException(
                    "The patcher canceled removal because the scene patch file changed outside scene patch editing.");
            }
            var hadFile = session.Saving.DiskText != null;
            if (hadFile) {
                session.Storage.DeleteScenePatchFile();
                session.Saving.Written.Add(PatchEditingSession.PatchData);
            }
            deletedForCleanup = hadFile;
            session.Saving.AdoptSavedText(null);
        }

        // Deleting a dependency requires an unchanged, readable Info.json; a failed read withholds consent.
        string ReadCleanupInfo() {
            try { return session.Storage.ReadModInfo(); }
            catch (Exception e) when (e is IOException || e is DecoderFallbackException || e is UnauthorizedAccessException) {
                return null;
            }
        }

        internal void RestoreDependency() {
            try {
                var fresh = session.Storage.ReadModInfo();
                var next = DependencyMetadata.Restore(fresh, session.PatcherId, removedDependency);
                if (next != null) {
                    session.Storage.WriteModInfo(next);
                    session.Saving.Written.Add(PatchEditingSession.Metadata);
                }
                session.Saving.InfoText = next ?? fresh;
                removedDependency = null;
            } catch (Exception e) { throw Failure("restore the Scene Patcher dependency", e); }
        }
    }
}
