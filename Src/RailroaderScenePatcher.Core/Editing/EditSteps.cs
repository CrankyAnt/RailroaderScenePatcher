// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing {
    // Runs an edit to the modification of one object as one step: works out the changed modification, commits it to
    // the file and the scene, and registers the step in the Undo history. Undo and Redo replay the step.
    internal sealed class EditSteps {
        // Mod-object members that an edit which rebuilds the modification from scratch doesn't carry over itself.
        static readonly string[] RebuiltModObjectMembers = {
            ModObjects.SourceMember, ModObjects.DestinationControllerMember, ModObjects.TeleportNameMember
        };
        static readonly string[] PartModObjectMembers = {
            ModObjects.PartMarkerIdsMember, ModObjects.PartTrackLocationsMember
        };

        readonly PatchEditingSession session;
        readonly PatchEngine engine;
        readonly SceneTargetHandler scene;

        internal EditSteps(PatchEditingSession session) {
            this.session = session;
            engine = session.Engine;
            scene = session.Scene;
        }

        ScenePatchFile File => session.Document;
        ModificationDependencies Dependencies => session.Dependencies;

        // next gets the object's stored modification (null when the file has none) and returns the modification to
        // store instead (null to remove it); it throws to refuse the edit. prefix starts the key of a new
        // modification. An edit that changes nothing reports Unchanged and registers no step.
        internal Outcome Change(
            string name, TargetIdentity target, InspectedTarget inspected, Func<JObject, JObject> next,
            Action validateBeforeMutation = null, string prefix = "place-", string replacementId = null) {
            var outcome = new Outcome();
            try {
                if (session.Blocked != null) throw new InvalidOperationException(session.Blocked);
                var resolved = engine.ResolveUnique(target);
                inspected?.Validate(scene, target, resolved);
                outcome.ResolvedTarget = resolved;
                RequireVerifiedCleanup(resolved);
                engine.Preflight(resolved, replacementId);
                var existing = session.Entries.Single(resolved);
                var ineffective = IneffectiveReason(existing);
                var edited = KeepModObjectMembers(existing, Next(next, existing));
                var normal = Normalisation.Of(existing, edited, UnderlyingAsRecorded(resolved));
                var droppedSettings = edited != null && normal != null && !PreservingJson.SameModification(normal, edited);
                outcome.Reverted = !ReferenceEquals(normal, edited) || droppedSettings;
                var value = WithDependencies(normal, target, resolved, existing);
                // An ineffective modification can be removed, but not edited.
                if (value != null && ineffective != null) {
                    var key = ScenePatchFile.Key(existing);
                    throw new InvalidOperationException(
                        $"Modification {key} is not effective because {ineffective}. Correct that first. Nothing was changed");
                }
                if (value == null && existing != null) CheckRemoval(target, resolved, existing);
                if (value != null && existing != null) {
                    value = ModificationJson.Detached(value);
                    PreservingJson.KeepStoredPrecision(existing, value);
                }
                if (ModificationJson.SameAsStored(existing, value)) {
                    outcome.Reverted = false;
                    outcome.Applied = true;
                    outcome.Unchanged = true;
                    return outcome;
                }
                var slot = existing == null ? session.Entries.NewId(target, prefix) : ScenePatchFile.Key(existing);
                if (value != null) {
                    value = ModificationJson.Detached(value);
                    PreservingJson.KeepLiterals(existing, value);
                }
                session.Commits.Commit(target, resolved, inspected, slot, existing, value, validateBeforeMutation);
                session.History.RecordStep(name, slot, (generation, keyGeneration) =>
                    Replay(name, slot, target, existing, generation, keyGeneration));
                outcome.Applied = true;
            } catch (Exception e) {
                EditFailures.Record(outcome, e);
            }
            return outcome;
        }

        // Refuses to edit an object whose cleanup after an earlier failure is unverified.
        internal void RequireVerifiedCleanup(object resolved) {
            if (!engine.Guards.IsUnsafe(resolved)) return;
            throw engine.Guards.Guarded(resolved, $"Cleanup for this object could not be verified. {WindowGuidance.RecheckBeforeEditing}");
        }

        string IneffectiveReason(JObject existing) {
            if (existing == null) return null;
            var effective = new EffectiveModifications(engine, File.Modifications, session.ScenePatchFileKey);
            return effective.IneffectiveReason(ScenePatchFile.Key(existing));
        }

        static JObject Next(Func<JObject, JObject> next, JObject existing) {
            try {
                return next(existing);
            } catch (InvalidOperationException e) when (existing != null && e.Message.StartsWith("Unsupported", StringComparison.Ordinal)) {
                throw new InvalidOperationException(
                    "This version of Scene Patcher doesn't recognize some content in the modification."
                    + " It keeps the modification intact and blocks editing and removal");
            }
        }

        // Carries the members that make a modification a mod object over to its edited version.
        static JObject KeepModObjectMembers(JObject existing, JObject value) {
            if (value == null || existing?[ModObjects.SourceMember] == null) return value;
            if (value[ModObjects.SourceMember] == null) {
                foreach (var member in RebuiltModObjectMembers.Where(member => existing[member] != null)) {
                    value = ModificationJson.Detached(value);
                    value[member] = existing[member].DeepClone();
                }
            }
            foreach (var member in PartModObjectMembers.Where(member => existing[member] != null)) {
                if (value[member] != null) continue;
                value = ModificationJson.Detached(value);
                value[member] = existing[member].DeepClone();
            }
            return value;
        }

        // The object's state without this mod, with a grouped marker's placement in the frame the file records it in.
        ObjectState UnderlyingAsRecorded(object resolved) {
            var under = engine.Underlying(resolved);
            var grouped = under?.Placement?.Frame != null && scene.MarkerGroup(resolved) != null;
            return grouped ? under.At(scene.Recorded(resolved, under.Placement)) : under;
        }

        JObject WithDependencies(JObject value, TargetIdentity target, object resolved, JObject existing) {
            value = Dependencies.WithIdDependencies(value, resolved, existing);
            value = ModObjectOperations.WithModObjectDependency(session, value, target);
            return Dependencies.WithMarkerGroupDependency(value, resolved, existing);
        }

        // The markers of a group that depend on its placement stop depending on it when the placement goes.
        void CheckRemoval(TargetIdentity target, object resolved, JObject existing) {
            var key = ScenePatchFile.Key(existing);
            var released = Dependencies.MarkerGroupDependents(target, resolved, key, existing, null);
            Dependencies.CheckBeforeRemoval(key, released.Select(entry => entry.Key));
        }

        // Undo and Redo of a step: puts value back under slot and registers the opposite step. Runs inside native
        // Undo or Redo and must not throw, which would corrupt the native grouping.
        internal void Replay(string name, string slot, TargetIdentity target, JObject value, int generation, int keyGeneration) {
            // A step that a file version choice or an import superseded does nothing, but stays in the history.
            var superseded = generation != session.VersionRecovery.VersionGeneration
                || keyGeneration != session.Imports.KeyGeneration(slot);
            if (superseded) {
                session.History.Register(() => Replay(name, slot, target, value, generation, keyGeneration), name);
                session.NotifyHistory("This Undo or Redo step has no effect because you discarded the edit.");
                return;
            }
            var current = File.Modifications[slot] as JObject;
            // A refused replay leaves the scene untouched only when the current modification is absent or not applied.
            var sceneHoldsNothing = current == null || session.NotAppliedEntries.Of(slot) != null;
            var commits = session.Commits;
            try {
                commits.ContentRefusal = null;
                var resolved = engine.ResolveUnique(target);
                if (engine.Guards.IsUnsafe(resolved)) throw new InvalidOperationException("Cleanup for this object could not be verified");
                commits.Commit(target, resolved, null, slot, current, value);
                session.NotifyReplayed(target);
            } catch (Exception) when (value != null && commits.ContentRefusal != null && sceneHoldsNothing) {
                KeepAsNotApplied(slot, target, value, commits.ContentRefusal);
            } catch (Exception e) {
                var reason = ScenePatchFile.Sentence(PatcherLog.Reason(e));
                session.Uncertain = true;
                session.IncompleteOperation = $"{name} couldn't be reversed or reapplied: {reason}."
                    + $" The scene patch file keeps the state shown. {WindowGuidance.SaveStillAvailable}";
            }
            session.History.Register(() => Replay(name, slot, target, current, generation, keyGeneration), name);
        }

        // The file gets the modification back although its content was refused, so Undo and Redo lose nothing.
        void KeepAsNotApplied(string slot, TargetIdentity target, JObject value, NotAppliedModification refusal) {
            File.Replace(slot, value);
            session.NotAppliedEntries.Refuse(slot, value, refusal);
            session.NotifyReplayed(target);
            var reason = ScenePatchFile.Sentence(refusal.Reason);
            session.NotifyHistory($"Modification {slot} is back in the scene patch file but is not applied: {reason}.");
        }
    }
}
