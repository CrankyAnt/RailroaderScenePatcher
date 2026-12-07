// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;

namespace RailroaderScenePatcher.Core.Runtime {
    // The targets the patcher must not change again yet: cleanup after a failed change is unverified, or the game is
    // still regenerating output that depends on the target.
    internal sealed class CleanupGuards {
        readonly SceneTargetHandler scene;
        readonly IReadOnlyDictionary<object, TargetIdentity> identities;
        readonly HashSet<object> unverified = new HashSet<object>(ByIdentity.Instance);
        // One line per setting that remains or is uncertain, per unverified target.
        readonly Dictionary<object, IReadOnlyList<string>> remainingState =
            new Dictionary<object, IReadOnlyList<string>>(ByIdentity.Instance);
        readonly HashSet<object> awaitingOutput = new HashSet<object>(ByIdentity.Instance);
        // Removal failed after building a mod object; comparing settings cannot verify cleanup.
        readonly HashSet<object> awaitingRemoval = new HashSet<object>(ByIdentity.Instance);

        // identities gives the identity each tracked target resolved under.
        internal CleanupGuards(SceneTargetHandler scene, IReadOnlyDictionary<object, TargetIdentity> identities) {
            this.scene = scene;
            this.identities = identities;
        }

        // A target that awaits output turns safe once the output settled, and unverified when the output failed.
        internal bool IsUnsafe(object target) {
            if (unverified.Contains(target)) return true;
            if (!awaitingOutput.Contains(target)) return false;
            var output = Output(target);
            if (output.Error != null) {
                awaitingOutput.Remove(target);
                unverified.Add(target);
                return true;
            }
            if (!output.Settled) return true;
            awaitingOutput.Remove(target);
            return false;
        }

        internal void SetUnsafe(object target, bool value, IReadOnlyList<string> remaining = null) {
            if (value) {
                unverified.Add(target);
                remainingState[target] = remaining ?? Array.Empty<string>();
                return;
            }
            unverified.Remove(target);
            awaitingOutput.Remove(target);
            remainingState.Remove(target);
        }

        // Unlike IsUnsafe, this ignores a target that only awaits output.
        internal bool HasUnverifiedCleanup(object target) => unverified.Contains(target);

        internal IReadOnlyList<string> Remaining(object target) {
            if (target == null || !unverified.Contains(target)) return Array.Empty<string>();
            return remainingState.TryGetValue(target, out var lines) ? lines : Array.Empty<string>();
        }

        internal bool AwaitingOutput(object target) => awaitingOutput.Contains(target);

        internal DependentOutput Output(object target) {
            if (target == null) return DependentOutput.None;
            return scene.Output(target) ?? DependentOutput.None;
        }

        // Keeps target guarded until dependent terrain/mask output settles.
        internal bool AwaitOutput(object target) {
            if (Output(target).Settled) return false;
            awaitingOutput.Add(target);
            return true;
        }

        // The failure that refuses a change to a guarded target.
        // Restored targets awaiting dependent output are not incomplete cleanup and need no Recheck.
        internal Exception Guarded(object target, string blocked) {
            if (AwaitingOutput(target)) {
                return new AttemptFailure(
                    FailureKind.AwaitingOutput, "The game is still regenerating terrain after an earlier edit.", wasGuarded: true);
            }
            return new AttemptFailure(FailureKind.Blocked, blocked, Remaining(target));
        }

        // Check recorded guards without searching the scene so incomplete-cleanup stays the reported reason.
        internal Exception GuardFor(TargetIdentity identity, string blocked) {
            if (identity == null) return null;
            foreach (var target in unverified.Concat(awaitingOutput).ToArray()) {
                if (ResolvedUnder(target, identity) && IsUnsafe(target)) return Guarded(target, blocked);
            }
            return null;
        }

        // Reads recorded unsafe targets without searching the scene; skips targets only awaiting terrain output.
        internal IReadOnlyList<string> UnverifiedCleanup(TargetIdentity identity) {
            if (identity == null) return null;
            foreach (var target in unverified) {
                if (awaitingOutput.Contains(target) || !ResolvedUnder(target, identity)) continue;
                return Remaining(target);
            }
            return null;
        }

        // A mod object whose removal failed stays guarded until the map editor reloads.
        internal void AwaitRemoval(object modObject, IReadOnlyList<string> remaining) {
            awaitingRemoval.Add(modObject);
            SetUnsafe(modObject, true, remaining);
        }

        internal void Removed(object modObject) => awaitingRemoval.Remove(modObject);

        internal bool CleanupNeedsReload(object target) => awaitingRemoval.Contains(target);

        internal bool CleanupNeedsReload(TargetIdentity identity) =>
            identity != null && awaitingRemoval.Any(target => ResolvedUnder(target, identity));

        internal void Forget(object target) {
            awaitingRemoval.Remove(target);
            unverified.Remove(target);
            awaitingOutput.Remove(target);
            remainingState.Remove(target);
        }

        bool ResolvedUnder(object target, TargetIdentity identity) {
            if (!identities.TryGetValue(target, out var known) || !TargetIdentity.SameObject(known, identity)) return false;
            return known.Structure == null || identity.Structure == null || known.Structure == identity.Structure;
        }
    }
}
