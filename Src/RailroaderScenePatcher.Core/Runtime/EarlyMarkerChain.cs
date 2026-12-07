// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;

namespace RailroaderScenePatcher.Core.Runtime {
    // Decides whether the modification of one marker, with the modifications it depends on, can apply before the map
    // has finished loading. One chain checks one marker.
    internal sealed class EarlyMarkerChain {
        const string Deferred = "Early marker application deferred: ";

        readonly PatchEngine engine;
        readonly SortedDictionary<string, JObject> entries;
        readonly string file;
        readonly TargetIdentity marker;
        readonly object nativeTarget;
        readonly IReadOnlyDictionary<string, string> conflicts;
        readonly HashSet<string> visiting = new HashSet<string>(StringComparer.Ordinal);
        readonly HashSet<string> checkedIds = new HashSet<string>(StringComparer.Ordinal);
        // The marker IDs the checked modifications give, per target.
        readonly Dictionary<object, string> renames = new Dictionary<object, string>(ByIdentity.Instance);
        readonly HashSet<object> targets = new HashSet<object>(ByIdentity.Instance);
        readonly List<TargetIdentity> checkedIdentities = new List<TargetIdentity>();

        // nativeTarget is the marker object the game is about to check, when the caller knows it.
        // conflicts holds the marker IDs that another scene patch file also declares.
        internal EarlyMarkerChain(
            PatchEngine engine, SortedDictionary<string, JObject> entries, string file, TargetIdentity marker, object nativeTarget,
            IReadOnlyDictionary<string, string> conflicts) {
            this.engine = engine;
            this.entries = entries;
            this.file = file;
            this.marker = marker;
            this.nativeTarget = nativeTarget;
            this.conflicts = conflicts;
        }

        // The ID of the modification to apply early. It is null when no modification targets the marker, and null with
        // the reason in unavailable when the modification has to wait for the world to load.
        internal string Select(IEnumerable<(string Scene, string Path)> otherTargets, out string unavailable) {
            unavailable = null;
            var roots = entries.Where(TargetsMarker).ToArray();
            if (roots.Length == 0) return null;
            try {
                if (roots.Length > 1) roots = roots.Where(HasReadableDefinition).ToArray();
                if (roots.Length == 0) return null;
                if (roots.Length != 1) throw new InvalidOperationException("More than one modification targets this marker.");
                Check(roots[0].Key, root: true);
                // Out-of-order early application is safe only if skipped work cannot touch any target in this chain.
                if (checkedIdentities.Any(identity => SkippedWorkTouches(identity, otherTargets))) {
                    throw new InvalidOperationException(
                        "Another modification targets the same object before the map has finished loading.");
                }
                return roots[0].Key;
            } catch (Exception e) {
                unavailable = Deferred + PatcherLog.Reason(e);
                return null;
            }
        }

        bool TargetsMarker(KeyValuePair<string, JObject> item) {
            if (!(item.Value["target"] is JObject target)) return false;
            return (string)target["scene"] == marker.Scene
                && ModObjects.SamePath((string)target["path"], marker.Path)
                && (string)target["component"] == marker.Component;
        }

        // Skip unreadable definitions here so the regular pass reports them.
        bool HasReadableDefinition(KeyValuePair<string, JObject> item) {
            try {
                ModificationParser.Parse(item.Value, file, item.Key);
                return true;
            } catch (InvalidOperationException) {
                return false;
            }
        }

        bool SkippedWorkTouches(TargetIdentity identity, IEnumerable<(string Scene, string Path)> otherTargets) {
            var skipped = entries.Where(item => !checkedIds.Contains(item.Key));
            if (skipped.Any(item => TargetsRelatedPath(item.Value, identity) && HasReadableDefinition(item))) return true;
            if (otherTargets == null) return false;
            return otherTargets.Any(other => other.Scene == identity.Scene && RelatedMarkerPath(other.Path, identity.Path));
        }

        static bool TargetsRelatedPath(JObject entry, TargetIdentity identity) {
            if (!(entry["target"] is JObject target)) return false;
            return (string)target["scene"] == identity.Scene && RelatedMarkerPath((string)target["path"], identity.Path);
        }

        // The same path, or one path below the other.
        static bool RelatedMarkerPath(string a, string b) {
            if (a == null || b == null) return false;
            a = ModObjects.Canonical(a);
            b = ModObjects.Canonical(b);
            return a == b || a.StartsWith(b + "/", StringComparison.Ordinal) || b.StartsWith(a + "/", StringComparison.Ordinal);
        }

        // Checks one modification and, before it, the modifications it depends on; throws the reason it has to wait.
        void Check(string id, bool root) {
            if (checkedIds.Contains(id)) return;
            if (!visiting.Add(id) || !entries.TryGetValue(id, out var entry)) {
                throw new InvalidOperationException("Early marker application needs an available, acyclic dependency chain.");
            }
            var parsed = ModificationParser.Parse(entry, file, id);
            var identity = parsed.Identity;
            var state = parsed.State;
            var early = AppliesBeforeWorldLoad(parsed, root);
            if (!early) throw new InvalidOperationException("Apply this modification after the world loads.");
            if (conflicts != null && MarkerIdClaims.Declarations(entry).Any(conflicts.ContainsKey)) {
                throw new InvalidOperationException("A declared marker ID conflicts with another scene patch file.");
            }
            if (state.MarkerId != null && DeclaredByAnother(id, state.MarkerId)) {
                throw new InvalidOperationException("Another modification in this file declares the marker ID.");
            }
            var resolved = ResolveForEarlyUse(identity, id, root);
            if (root && marker.Structure != null && identity.Structure != null && identity.Structure != marker.Structure) {
                throw new InvalidOperationException("The target structure differs from the marker's structure.");
            }

            foreach (var dependency in parsed.Dependencies) Check(dependency, root: false);
            engine.Preflight(resolved, state.MarkerId);
            var desired = engine.Evaluate(engine.RecordedState(resolved, state).LeavingActivity());
            if (renames.Count != 0) engine.Scene.CheckEarlyRelationships(resolved, desired, renames);
            else engine.CheckRelationships(resolved, desired);
            if (state.MarkerId != null) {
                if (renames.Values.Contains(state.MarkerId)) {
                    throw new InvalidOperationException("The early modifications declare the same marker ID.");
                }
                renames.Add(resolved, state.MarkerId);
            }
            checkedIdentities.Add(identity);
            visiting.Remove(id);
            checkedIds.Add(id);
        }

        // Before the world loads, the root modification has to bind a marker to track or only rename it; a modification
        // it depends on can only rename.
        static bool AppliesBeforeWorldLoad(Modification parsed, bool root) {
            var state = parsed.State;
            var component = parsed.Identity.Component;
            var onMarker = component == TargetKeys.MarkerComponent || component == MilepostScene.Component;
            var needsWorld = parsed.Source != null
                || state.Active != null
                || state.PadLength != null
                || state.Coverage != null
                || state.Segments != null
                || state.Placement?.Following != null
                || state.Placement?.SeparatePart != null;
            if (!onMarker || needsWorld) return false;
            var renameOnly = state.MarkerId != null && state.Marker == null && state.Starter == null && state.Placement == null;
            var bindsTrack = state.Marker?.Location != null || state.Starter?.Track?.Location != null;
            return renameOnly || (root && bindsTrack);
        }

        bool DeclaredByAnother(string id, string markerId) =>
            entries.Any(item => item.Key != id && MarkerIdClaims.Declarations(item.Value).Contains(markerId));

        object ResolveForEarlyUse(TargetIdentity identity, string id, bool root) {
            var matches = engine.Matches(identity);
            var unique = TargetResolution.Unresolved(matches) == null;
            if (!unique || (root && nativeTarget != null && !ReferenceEquals(nativeTarget, matches[0]))) {
                throw new InvalidOperationException("The target isn't yet uniquely identified and available.");
            }
            var resolved = matches[0];
            if (!targets.Add(resolved) || engine.Guards.IsUnsafe(resolved) || engine.Failure(file, id) != null) {
                throw new InvalidOperationException("The target isn't ready for early application.");
            }
            return resolved;
        }
    }
}
