// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;

namespace RailroaderScenePatcher.Core.Runtime {
    // The mod objects the engine built: which modification of which scene patch file each one belongs to, where it
    // stands now, and how it leaves the scene again.
    internal sealed class BuiltModObjects {
        readonly PatchEngine engine;
        readonly SceneTargetHandler scene;
        // Scene patch file key, then modification ID, to the mod object built for it.
        readonly Dictionary<string, Dictionary<string, object>> byFile =
            new Dictionary<string, Dictionary<string, object>>(StringComparer.Ordinal);
        // Maps mod-object marks to live paths so child targets resolve even when the parent mod object moved.
        readonly Dictionary<string, string> standingRoots = new Dictionary<string, string>(StringComparer.Ordinal);
        readonly ConditionalWeakTable<object, Modification> mastCopies = new ConditionalWeakTable<object, Modification>();

        internal BuiltModObjects(PatchEngine engine) {
            this.engine = engine;
            scene = engine.Scene;
        }

        internal Dictionary<string, object> For(string scenePatchFileKey) {
            var key = scenePatchFileKey ?? "";
            if (!byFile.TryGetValue(key, out var built)) {
                built = new Dictionary<string, object>(StringComparer.Ordinal);
                byFile[key] = built;
            }
            return built;
        }

        // The mod object built for a modification; null when there is none.
        internal object Find(string scenePatchFileKey, string id) {
            For(scenePatchFileKey).TryGetValue(id, out var built);
            return built;
        }

        internal bool IsBuilt(object handle) =>
            byFile.Values.Any(built => built.Values.Any(modObject => ReferenceEquals(modObject, handle)));

        internal void Record(string scenePatchFileKey, string id, string root, object modObject) {
            standingRoots[ModObjects.MarkOf(root)] = root;
            For(scenePatchFileKey)[id] = modObject;
        }

        internal void RecordMastCopy(object modObject, Modification parsed) => mastCopies.Add(modObject, parsed);

        // The modification that built a crossing mast copy; null for any other object.
        internal Modification MastCopyOf(object handle) => mastCopies.TryGetValue(handle, out var parsed) ? parsed : null;

        // The identity at the path where its mod object stands now.
        internal TargetIdentity Standing(TargetIdentity identity) {
            var mark = ModObjects.MarkOf(identity.Path);
            if (mark == null || !standingRoots.TryGetValue(mark, out var root)) return identity;
            var path = ModObjects.Moved(identity.Path, root);
            return path == identity.Path ? identity : identity.At(path);
        }

        // Remove mod objects dropped from the file, deepest path first.
        internal void RemoveDropped(string scenePatchFileKey, IReadOnlyDictionary<string, JObject> entries) {
            var dropped = For(scenePatchFileKey)
                .Where(pair => !entries.TryGetValue(pair.Key, out var entry) || entry[ModObjects.SourceMember] == null)
                .OrderByDescending(pair => StandingPathLength(pair.Value))
                .ToArray();
            foreach (var gone in dropped) {
                try {
                    Remove(scenePatchFileKey, gone.Key, gone.Value);
                } catch (Exception e) {
                    var reason = PatcherLog.Reason(e);
                    PatcherLog.Debug($"The patcher couldn't remove a mod object that is no longer in its scene patch file: {reason}");
                }
            }
        }

        int StandingPathLength(object modObject) {
            var known = engine.IdentityOf(modObject);
            return known == null ? 0 : Standing(known).Path.Length;
        }

        // Failed releases wait for the next load attempt, which retries the cleanup.
        internal void Remove(string scenePatchFileKey, string id, object modObject) {
            var known = engine.IdentityOf(modObject);
            var path = known == null ? null : ModObjects.Canonical(known.Path);
            if (scene is SceneCapabilities capabilities) capabilities.RemoveModObject(modObject);
            else ModObjects.Scene(scene)?.Remove(modObject);
            engine.Guards.Removed(modObject);
            For(scenePatchFileKey).Remove(id);
            mastCopies.Remove(modObject);
            var mark = known == null ? null : ModObjects.MarkOf(known.Path);
            if (mark != null) standingRoots.Remove(mark);
            var failures = engine.ReleaseWithin(modObject, path);
            if (failures.Count == 0) return;
            throw new AttemptFailure(
                FailureKind.IncompleteCleanup,
                $"Some owned state of the removed mod object remains. {WindowGuidance.ReloadMapEditor}",
                failures);
        }

        // Removes the mod object of a failed change; null when it is gone, otherwise the failure that reports what remains.
        internal AttemptFailure CleanupFailed(string scenePatchFileKey, string id, object built, Exception failure) {
            try {
                Remove(scenePatchFileKey, id, built);
                return null;
            } catch (Exception cleanup) {
                var remaining = (cleanup as AttemptFailure)?.Remaining ?? new[] {
                    $"The mod object may still be in the scene. {ScenePatchFile.Sentence(PatcherLog.Reason(cleanup))}"
                };
                if (ReferenceEquals(Find(scenePatchFileKey, id), built)) engine.Guards.AwaitRemoval(built, remaining);
                var reason = PatcherLog.Reason(failure);
                return new AttemptFailure(
                    FailureKind.IncompleteCleanup, $"The change failed. Cleanup is incomplete. Reason: {reason}", remaining);
            }
        }

        // Drops a target that left the scene from every scene patch file's mod objects.
        internal void Forget(object target) {
            foreach (var built in byFile.Values) {
                var ids = built
                    .Where(pair => ReferenceEquals(pair.Value, target))
                    .Select(pair => pair.Key)
                    .ToArray();
                foreach (var id in ids) built.Remove(id);
            }
        }
    }
}
