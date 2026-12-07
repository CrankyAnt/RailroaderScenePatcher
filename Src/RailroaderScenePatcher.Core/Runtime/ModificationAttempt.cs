// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Runtime {
    // One attempt to apply one modification: check its definition, resolve its target, change the object, and restore
    // the object when the change fails. The outcome records how far the attempt got.
    internal sealed class ModificationAttempt {
        readonly PatchEngine engine;
        readonly SceneTargetHandler scene;
        readonly ApplyPass pass;
        readonly string file;
        readonly string id;
        readonly Outcome outcome = new Outcome();
        // The mod object this attempt built; a failed attempt removes it again.
        object builtNow;
        Exception mutationFailure;

        internal ModificationAttempt(PatchEngine engine, ApplyPass pass, string id) {
            this.engine = engine;
            this.pass = pass;
            this.id = id;
            scene = engine.Scene;
            file = pass.ScenePatchFileKey;
        }

        internal Outcome Run() {
            try {
                Attempt(pass.Entry(id));
            } catch (Exception e) {
#if SCENE_PATCHER_FAULTS
                FaultInjection.EndAttempt();
#endif
                RecordFailure(e);
            }
            return outcome;
        }

        void Attempt(JObject item) {
            RefuseMarkerIdConflict(item);
            if (FailedEarlierInThisLoad()) return;
            RefuseUnusableContent(item);
            outcome.Target = TargetIdentity.TryParse(item["target"] as JObject);
            RequireDependencies(item);
            var parsed = Parse(item);
            var identity = parsed.Identity;
            outcome.Target = identity;
            var resolved = Resolve(parsed);
            var mapContext = scene.MapIds.ToArray();
            var expected = ExpectedInspection();
            expected?.Validate(scene, identity, resolved);
            outcome.ResolvedTarget = resolved;
            var guards = engine.Guards;
            if (guards.IsUnsafe(resolved)) throw guards.Guarded(resolved, "Cleanup for this object could not be verified");
            Trace("preflight", identity.Path);
            engine.Preflight(resolved, parsed.State.MarkerId);
            engine.CheckModificationPlacement(resolved, parsed);
            var state = engine.Evaluate(engine.RecordedState(resolved, parsed.State).LeavingActivity());
            engine.CheckRelationships(resolved, state);
            if (AppliedEarly(resolved, state)) {
                Trace("early-confirmed", identity.Path);
                outcome.Applied = true;
                return;
            }
            Trace("capture", identity.Path);
            engine.Underlying(resolved);
            var before = ReadBeforeChange(resolved);
            var snapshot = scene.Capture(resolved);
            // Capture and preflight may invoke native callbacks; re-verify match before mutating.
            engine.GuardMutation(identity, resolved, mapContext, expected, state.MarkerId);
            try {
                Trace("mutation", identity.Path);
                scene.Apply(resolved, state);
#if SCENE_PATCHER_FAULTS
                FaultInjection.TripAfterMutation();
#endif
                Trace("applied", identity.Path);
            } catch (Exception e) {
                mutationFailure = e;
                throw RestoreAfter(e, resolved, snapshot, before, identity.Path);
            }
            outcome.Applied = true;
        }

        void RefuseMarkerIdConflict(JObject item) {
            var conflicts = pass.MarkerConflicts;
            if (conflicts == null) return;
            var conflict = MarkerIdClaims.Declarations(item).FirstOrDefault(conflicts.ContainsKey);
            if (conflict == null) return;
            outcome.ExternalMarkerIdConflict = true;
            outcome.GroupedMarkerIdConflict = pass.GroupedMarkerConflicts;
            outcome.Target = TargetIdentity.TryParse(item["target"] as JObject);
            throw new InvalidPatchDefinitionException(conflicts[conflict]);
        }

        // A modification that failed during this load isn't attempted again, unless the pass retries failures and the
        // earlier failure left no object with unverified cleanup.
        bool FailedEarlierInThisLoad() {
            var previous = engine.Failure(file, id);
            if (previous == null) return false;
            // Asking the guards can settle a target that awaits output, so only a pass that retries asks.
            if (pass.RetryFailures && CleanupVerified(previous)) {
                engine.ClearFailure(file, id);
                return false;
            }
            Trace("retry-blocked");
            outcome.Error = $"Operation already failed during this load: {previous.Error}";
            outcome.Cause = previous.Cause;
            outcome.MapEditorOnly = previous.MapEditorOnly;
            outcome.Target = previous.Target;
            outcome.Failure = FailureKind.AlreadyFailed;
            outcome.Remaining = previous.Remaining;
            return true;
        }

        bool CleanupVerified(Outcome previous) =>
            previous.ResolvedTarget == null || !engine.Guards.IsUnsafe(previous.ResolvedTarget);

        void RefuseUnusableContent(JObject item) {
            var unsupported = ModificationParser.UnsupportedContent(id, item);
            if (unsupported != null) {
                outcome.MapEditorOnly = true;
                throw new InvalidOperationException(unsupported);
            }
            var shared = pass.SharedAdditionOf(item);
            if (shared != null) throw new InvalidPatchDefinitionException(SharedAdditions.Problem(shared));
        }

        // Applies the modifications this one depends on first; this one fails when one of them didn't apply.
        void RequireDependencies(JObject item) {
            string[] dependencies;
            try {
                dependencies = ModificationParser.Dependencies(item);
            } catch (InvalidOperationException e) {
                throw new InvalidPatchDefinitionException(PatcherLog.Reason(e));
            }
            foreach (var dependencyId in dependencies) {
                if (!pass.Contains(dependencyId)) {
                    throw new InvalidPatchDefinitionException($"Dependency {dependencyId} is missing from the scene patch file");
                }
                var dependency = pass.Execute(dependencyId);
                if (dependency.Applied) continue;
                outcome.Cause = dependency.Cause;
                outcome.MapEditorOnly = dependency.MapEditorOnly;
                outcome.ExternalMarkerIdConflict = dependency.ExternalMarkerIdConflict;
                throw new AttemptFailure(FailureKind.DependencyFailed, $"A required modification failed: {dependencyId}");
            }
        }

        Modification Parse(JObject item) {
            try {
                return ModificationParser.Parse(item, file, id);
            } catch (InvalidOperationException e) {
                var unsupported = e.Message.StartsWith("Unsupported", StringComparison.Ordinal) || e.Message == TargetIdentity.Invalid;
                outcome.Cause = FailureCause.InvalidDefinition;
                outcome.MapEditorOnly = unsupported;
                throw;
            }
        }

        // The one object the modification targets; a modification with a source builds its mod object when it is missing.
        object Resolve(Modification parsed) {
            var identity = parsed.Identity;
            Trace("resolve", identity.Path);
            IReadOnlyList<object> matches;
            try {
                matches = engine.Matches(identity);
            } catch (InvalidOperationException) {
                outcome.Cause = FailureCause.InvalidDefinition;
                throw;
            }
            if (parsed.Source != null && TargetResolution.Missing(matches)) {
                try {
                    builtNow = engine.Builder.Build(parsed, file);
                } catch (InvalidOperationException e) when (!(e is AttemptFailure)) {
                    outcome.Cause = FailureCause.InvalidDefinition;
                    throw;
                }
                matches = engine.Matches(identity);
            }
            var unresolved = TargetResolution.Unresolved(matches);
            if (unresolved != null) {
                outcome.Cause = FailureCause.InvalidDefinition;
                var fromFile = pass.InspectedTargets == null;
                throw new InvalidOperationException(fromFile ? TargetResolution.WithAction(unresolved) : unresolved);
            }
            var resolved = matches[0];
            engine.Track(identity, resolved);
            return resolved;
        }

        // The inspection an edit made of this modification's object; null outside an edit.
        InspectedTarget ExpectedInspection() {
            var inspected = pass.InspectedTargets;
            if (inspected == null) return null;
            if (!inspected.TryGetValue(id, out var expected) || expected == null) {
                throw new InvalidOperationException("An inspected target is required for every edited modification");
            }
            return expected;
        }

        // True when the early marker route already applied this modification from the same file text and it still holds.
        bool AppliedEarly(object resolved, ObjectState state) {
            var revision = pass.Revision;
            if (revision == null || !engine.EarlyMarkerApplied(file, id, revision, resolved)) return false;
            return StillApplied(state, scene.Read(resolved));
        }

        static bool StillApplied(ObjectState desired, ObjectState actual) {
            if (actual == null) return false;
            if (desired.MarkerId != null && desired.MarkerId != actual.MarkerId) return false;
            if (desired.Marker != null && !MarkerBinding.Same(desired.Marker, actual.Marker)) return false;
            if (desired.Placement != null && !PlacementStillApplied(desired.Placement, actual.Placement)) return false;
            return desired.Starter == null || StarterStillApplied(desired.Starter, actual.Starter);
        }

        static bool PlacementStillApplied(Placement desired, Placement actual) {
            if (actual == null) return false;
            if (desired.SeparatePart.HasValue && desired.SeparatePart != actual.SeparatePart) return false;
            if (desired.Position != null && !PlacementMath.Near(desired.Position, actual.Position)) return false;
            return desired.Rotation == null || PlacementMath.SameRotation(desired.Rotation, actual.Rotation);
        }

        static bool StarterStillApplied(StarterSetting desired, StarterSetting actual) {
            if (actual == null || !MarkerBinding.Same(desired.Track, actual.Track)) return false;
            return !desired.Wreck.HasValue || desired.Wreck == actual.Wreck;
        }

        // Best-effort pre-mutation read for incomplete-cleanup reporting; read failures don't block the attempt.
        ObjectState ReadBeforeChange(object resolved) {
            try {
                return scene.Read(resolved);
            } catch {
                return null;
            }
        }

        // Puts the object back as it was after a failed change. The returned failure says whether that worked.
        AttemptFailure RestoreAfter(Exception failure, object resolved, object snapshot, ObjectState before, string path) {
            var restored = false;
            Exception restoreError = null;
            Trace("restore-request", path);
            try {
#if SCENE_PATCHER_FAULTS
                FaultInjection.TripRestoration();
#endif
                restored = scene.Restore(resolved, snapshot);
            } catch (Exception e) {
                restoreError = e;
            }
            Trace("restore-result", path, restored ? "verified" : "unverified");
            if (!restored) {
                var remaining = RemainingState.Describe(before, () => scene.Read(resolved), PatcherLog.Reason(restoreError));
                engine.Guards.SetUnsafe(resolved, true, remaining);
                return new AttemptFailure(
                    FailureKind.IncompleteCleanup,
                    $"The change failed. Cleanup could not be verified. Reason: {PatcherLog.Reason(failure)}",
                    remaining);
            }
            if (engine.Guards.AwaitOutput(resolved)) {
                return new AttemptFailure(
                    FailureKind.AwaitingOutput,
                    "The change failed. The object is back as it was. Wait for the game to finish regenerating terrain "
                    + $"before editing it again. Reason: {PatcherLog.Reason(failure)}");
            }
            return new AttemptFailure(
                FailureKind.Restored, $"The change failed. The object is back as it was. Reason: {PatcherLog.Reason(failure)}");
        }

        void RecordFailure(Exception thrown) {
            var failure = thrown;
            // Keep mod object on failed restoration for Recheck; otherwise remove it.
            if (builtNow != null && !engine.Guards.HasUnverifiedCleanup(builtNow)) {
                var removalFailure = engine.BuiltObjects.CleanupFailed(file, id, builtNow, mutationFailure ?? thrown);
                if (removalFailure != null) {
                    failure = removalFailure;
                    outcome.Cause = FailureCause.Unknown;
                }
                outcome.ResolvedTarget = engine.BuiltObjects.Find(file, id);
            }
            outcome.Error = PatcherLog.Reason(failure);
            outcome.RefusalCode = Refusal.CodeOf(failure);
            if (failure is InvalidPatchDefinitionException) outcome.Cause = FailureCause.InvalidDefinition;
            var attempt = failure as AttemptFailure;
            outcome.Failure = attempt?.Kind ?? FailureKind.Refused;
            if (attempt != null) {
                outcome.Remaining = attempt.Remaining;
                outcome.WasGuarded = attempt.WasGuarded;
            }
            if (outcome.Failure == FailureKind.IncompleteCleanup && outcome.ResolvedTarget == null) {
                outcome.ResolvedTarget = engine.BuiltObjects.Find(file, id);
            }
            // Normal pass owns runtime failure deduplication; early marker failures don't suppress it.
            if (!pass.IsEarlyMarker && !outcome.ExternalMarkerIdConflict) engine.RecordFailure(file, id, outcome);
            Trace("failed", error: outcome.Error);
        }

        void Trace(string stage, string path = null, string error = null) => engine.Observe(stage, file, id, path, error);
    }
}
