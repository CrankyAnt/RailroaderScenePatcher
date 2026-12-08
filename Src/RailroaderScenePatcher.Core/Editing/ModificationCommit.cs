// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing {
    // Brings one object in line with the scene patch file. A commit puts a changed modification in the file and
    // changes the object to match; when that fails, the file and the object go back to what they were.
    internal sealed class ModificationCommit {
        // How far a commit got, which decides what a failure has to undo and how it is reported.
        enum Stage { CheckingContent, Guarding, Mutating }

        readonly PatchEditingSession session;
        readonly PatchEngine engine;
        readonly SceneTargetHandler scene;

        internal ModificationCommit(PatchEditingSession session) {
            this.session = session;
            engine = session.Engine;
            scene = session.Scene;
        }

        ScenePatchFile File => session.Document;
        string FileKey => session.ScenePatchFileKey;

        // Set by a commit that the modification's content stopped before the scene was touched; null otherwise.
        // An Undo or Redo keeps such a modification in the file as not applied.
        internal NotAppliedModification ContentRefusal { get; set; }

        // Replaces the modification under key by value (null removes it) and changes the object to match.
        // validateBeforeMutation runs after the checks, right before the object changes.
        internal void Commit(
            TargetIdentity identity, object target, InspectedTarget inspected, string key, JObject current, JObject value,
            Action validateBeforeMutation = null) {
            session.Entries.CheckMarkerIdDeclarations(current, value);
            var mapContext = scene.MapIds.ToArray();
            var prior = scene.Read(target);
            // Records the object's state without this mod before the first change, for later edits to compare against.
            engine.Underlying(target);
            var markerDependents = session.Dependencies.MarkerGroupDependents(identity, target, key, current, value);
            File.Replace(key, value);
            var stage = Stage.CheckingContent;
            object snapshot = null;
            ContentRefusal = null;
            try {
                var desired = engine.Desired(File.Modifications, target, FileKey);
                if (value != null) CheckContent(target, key, value);
                CheckEffectiveCoverage(target, desired.Coverage);
                stage = Stage.Guarding;
                engine.GuardMutation(identity, target, mapContext, inspected, desired.MarkerId);
                if (validateBeforeMutation != null) {
                    validateBeforeMutation();
                    // The callback may have changed the scene; the object must still be the one inspected.
                    engine.GuardMutation(identity, target, mapContext, inspected, desired.MarkerId);
                }
                snapshot = TryCapture(target);
                stage = Stage.Mutating;
                ApplyAndVerify(target, desired, tripFault: true);
                NameModObject(target, value);
                foreach (var dependent in markerDependents) {
                    File.Replace(dependent.Key, dependent.Value);
                }
            } catch (Exception e) {
                File.Replace(key, current);
                if (stage == Stage.CheckingContent) {
                    ContentRefusal = new NotAppliedModification(FailureKind.Refused, PatcherLog.Reason(e));
                }
                if (stage != Stage.Mutating) throw;
                PatcherLog.Unexpected($"editing {identity.Path}", e);
                TryRestoreName(identity, target, current);
                throw FailureAfterRestoring(target, prior, snapshot, e);
            }
            session.NotAppliedEntries.Reapplied(key);
        }

        void CheckContent(object target, string key, JObject value) {
            var modification = ModificationParser.Parse(value, FileKey, key);
            engine.CheckModificationPlacement(target, modification);
            engine.Plan(File.Modifications, FileKey);
            try {
                engine.CheckRelationships(target, modification.State);
            } finally {
                engine.Unplan();
            }
        }

        // Checked on the coverage of all modifications together, so removing one can't leave a crossing without
        // detection.
        internal void CheckEffectiveCoverage(object target, CrossingCoverage desired) {
            if (desired != null) engine.CheckRelationships(target, new ObjectState(null, null, null, desired));
        }

        // The captured state is a second way back: it restores the object when writing the prior state fails the
        // way the edit did. Without it, only the prior state is written back.
        object TryCapture(object target) {
            try {
                return scene.Capture(target);
            } catch (Exception e) {
                PatcherLog.Unexpected("capturing the object before an edit", e);
                return null;
            }
        }

        internal void ApplyAndVerify(
            object target, ObjectState desired, Action<object, ObjectState> apply = null, bool tripFault = false,
            string failureMessage = "Applied state did not verify") {
            if (apply != null) {
                apply(target, desired);
            } else {
                scene.Apply(target, desired);
            }
#if SCENE_PATCHER_FAULTS
            if (tripFault) FaultInjection.TripAfterMutation();
#endif
            if (!Same(scene.Read(target), desired)) throw new InvalidOperationException(failureMessage);
        }

        // Restores the object after a failed edit and returns the failure that tells how the restoration went.
        AttemptFailure FailureAfterRestoring(object target, ObjectState prior, object snapshot, Exception cause) {
            var restored = TryRestoreAndDescribe(target, prior, () => RestorePrior(target, prior, snapshot), out var left, tripFault: true);
            if (!restored) {
                var message = "The edit failed. Cleanup could not be verified. Reason: ";
                return EditFailures.WithReason(FailureKind.IncompleteCleanup, message, cause, left);
            }
            if (engine.Guards.AwaitOutput(target)) {
                var message = "The edit failed and the object is back as it was. The game is still updating the output affected by"
                    + " this edit. Wait for Scene Patcher to verify it before editing again. Reason: ";
                return EditFailures.WithReason(FailureKind.AwaitingOutput, message, cause);
            }
            return EditFailures.WithReason(FailureKind.Restored, "The edit failed. The object is back as it was. Reason: ", cause);
        }

        // Writes the prior state back; if that write throws, the snapshot taken before the edit restores the object.
        bool RestorePrior(object target, ObjectState prior, object snapshot) {
            try {
                scene.Apply(target, prior);
            } catch (Exception writeFailure) {
                if (snapshot == null) throw;
                PatcherLog.Unexpected("writing the prior state back", writeFailure);
                if (!RestoreSnapshot(target, snapshot, writeFailure)) throw;
            }
            return Same(scene.Read(target), prior);
        }

        // A snapshot restore that throws reports the write failure it was meant to make up for.
        bool RestoreSnapshot(object target, object snapshot, Exception writeFailure) {
            try {
                return scene.Restore(target, snapshot);
            } catch (Exception restoreFailure) {
                PatcherLog.Unexpected("restoring the captured state", restoreFailure);
                throw writeFailure;
            }
        }

        // Runs restore and tells whether the object is back as it was. When it isn't, left describes what remains
        // and the object is guarded against further edits until it is rechecked.
        internal bool TryRestoreAndDescribe(
            object target, ObjectState prior, Func<bool> restore, out IReadOnlyList<string> left, bool tripFault = false) {
            var restored = false;
            Exception restoreError = null;
            try {
#if SCENE_PATCHER_FAULTS
                if (tripFault) FaultInjection.TripRestoration();
#endif
                restored = restore();
            } catch (Exception e) {
                restoreError = e;
                PatcherLog.Unexpected("restoring an object after a failed edit", e);
            }
            if (restored) {
                left = null;
                return true;
            }
            left = RemainingState.Describe(prior, () => scene.Read(target), PatcherLog.Reason(restoreError));
            engine.Guards.SetUnsafe(target, true, left);
            return false;
        }

        // Gives a mod object that takes a teleport name the name its modification holds.
        void NameModObject(object target, JObject entry) {
            if (entry?[ModObjects.SourceMember] == null) return;
            var structure = ModificationJson.Text((entry["target"] as JObject)?["structure"]);
            if (structure == null || !ModObjects.TakesTeleportName(structure)) return;
            engine.Builder.Name(target, ModificationJson.Text(entry[ModObjects.TeleportNameMember]));
        }

        void TryRestoreName(TargetIdentity identity, object target, JObject current) {
            try {
                NameModObject(target, current);
            } catch (Exception e) {
                var reason = PatcherLog.Reason(e, useBaseException: true);
                PatcherLog.Debug($"Restoring the mod object name of {identity.Path} failed: {reason}");
            }
        }

        // Rebuilds the object from the scene patch file after a cleanup that could not be verified.
        internal Outcome Recheck(TargetIdentity target, InspectedTarget inspected = null) {
            var outcome = new Outcome();
            try {
                if (session.Blocked != null) throw new InvalidOperationException(session.Blocked);
                var resolved = engine.ResolveUnique(target);
                if (engine.Guards.CleanupNeedsReload(resolved)) {
                    throw new InvalidOperationException($"{ModObjects.UnfinishedRemoval} {WindowGuidance.ReloadMapEditorBeforeEditing}");
                }
                inspected?.Validate(scene, target, resolved);
                outcome.ResolvedTarget = resolved;
                var mapContext = scene.MapIds.ToArray();
                scene.Preflight(resolved);
                CheckOwnPlacements(resolved);
                var desired = engine.Desired(File.Modifications, resolved, FileKey);
                CheckEffectiveRelationships(resolved);
                if (!Same(scene.Read(resolved), desired)) {
                    engine.GuardMutation(target, resolved, mapContext, inspected);
                    ApplyOrGuard(resolved, desired);
                }
                engine.Guards.SetUnsafe(resolved, false);
                var output = engine.Guards.Output(resolved);
                if (output.Error != null) scene.RetryOutput(resolved);
                engine.Guards.AwaitOutput(resolved);
                outcome.Applied = true;
            } catch (Exception e) {
                EditFailures.Record(outcome, e);
            }
            return outcome;
        }

        void CheckOwnPlacements(object resolved) {
            foreach (var item in session.Entries.Own(resolved)) {
                Modification modification;
                try {
                    modification = ModificationParser.Parse(item, FileKey, ScenePatchFile.Key(item));
                } catch (InvalidOperationException) {
                    continue;
                }
                engine.CheckModificationPlacement(resolved, modification);
            }
        }

        // Checked before the object changes, so a refused modification stays a refusal instead of an incomplete cleanup.
        void CheckEffectiveRelationships(object resolved) {
            var effective = new EffectiveModifications(engine, File.Modifications, FileKey);
            foreach (var own in effective.For(resolved)) {
                engine.CheckRelationships(resolved, engine.Evaluate(own.State.LeavingActivity()));
            }
        }

        void ApplyOrGuard(object resolved, ObjectState desired) {
            try {
                ApplyAndVerify(resolved, desired);
            } catch (Exception e) {
                var left = RemainingState.Describe(desired, () => scene.Read(resolved), PatcherLog.Reason(e));
                engine.Guards.SetUnsafe(resolved, true, left);
                var message = "The object still does not match the scene patch file. Reason: ";
                throw EditFailures.WithReason(FailureKind.IncompleteCleanup, message, e, left);
            }
        }

        // True when the object's state is the state asked for, within the placement tolerance of the scene.
        internal static bool Same(ObjectState a, ObjectState b) {
            if (a == null || b == null || a.Placement == null || b.Placement == null) return false;
            var sameSettings = a.Active == b.Active
                && a.MarkerId == b.MarkerId
                && a.PadLength == b.PadLength
                && a.CrossingBell == b.CrossingBell
                && MarkerBinding.Same(a.Marker, b.Marker)
                && CrossingCoverage.Same(a.Coverage, b.Coverage)
                && StarterSetting.Same(a.Starter, b.Starter)
                && ConstructionSegments.Same(a.Segments, b.Segments);
            if (!sameSettings) return false;
            if (b.Placement.SeparatePart.HasValue && a.Placement.SeparatePart != b.Placement.SeparatePart) return false;
            return PlacementMath.SamePlacement(a.Placement, b.Placement);
        }
    }
}
