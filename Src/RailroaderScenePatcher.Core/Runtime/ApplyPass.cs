// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Runtime {
    // One pass over the modifications of a scene patch file. Each modification is attempted at most once, after the
    // modifications it depends on.
    internal sealed class ApplyPass {
        readonly PatchEngine engine;
        readonly ApplyRequest request;
        readonly SortedDictionary<string, JObject> entries;
        readonly HashSet<string> sharedAdditions;
        readonly Dictionary<string, Outcome> outcomes;
        readonly HashSet<string> visiting = new HashSet<string>();

        // markerConflicts is null when no other scene patch file can declare the same marker IDs.
        internal ApplyPass(
            PatchEngine engine, ApplyRequest request, JObject modifications, IReadOnlyDictionary<string, string> markerConflicts,
            Dictionary<string, Outcome> outcomes) {
            this.engine = engine;
            this.request = request;
            this.outcomes = outcomes;
            MarkerConflicts = markerConflicts;
            entries = ModificationParser.Entries(modifications);
            sharedAdditions = SharedAdditions.Among(entries.Values);
        }

        internal string ScenePatchFileKey => request.ScenePatchFileKey;
        internal IReadOnlyDictionary<string, InspectedTarget> InspectedTargets => request.InspectedTargets;
        internal bool RetryFailures => request.RetryFailures;
        internal IReadOnlyDictionary<string, string> MarkerConflicts { get; }
        // The caller grouped the conflicts over all loaded scene patch files, and reports them once for the group.
        internal bool GroupedMarkerConflicts => request.MarkerConflicts != null;
        internal bool IsEarlyMarker => request.Route == ApplyRoute.EarlyMarker;

        // The file text an early marker application is confirmed against. A pass that edits or retries always applies again.
        internal string Revision {
            get {
                if (IsEarlyMarker) return request.Json;
                var plainLoad = request.Route == ApplyRoute.All && InspectedTargets == null && !RetryFailures;
                return plainLoad ? request.Json : null;
            }
        }

        internal bool Contains(string id) => entries.ContainsKey(id);

        internal JObject Entry(string id) => entries[id];

        // The addition ID or marker ID that the modification shares with another one in the file; null when it shares none.
        internal string SharedAdditionOf(JObject item) => SharedAdditions.IdsOf(item).FirstOrDefault(sharedAdditions.Contains);

        internal void Run(ScenePatchFileResult result) {
            switch (request.Route) {
                case ApplyRoute.EarlyMarker:
                    ApplyEarlyMarker(result);
                    break;
                case ApplyRoute.EarlySpawns:
                    ApplyEarlySpawns(result);
                    break;
                default:
                    ApplyAll();
                    break;
            }
        }

        void ApplyAll() {
            // Independent modifications execute in ordinal key order regardless of JSON property order.
            foreach (var id in entries.Keys) Execute(id);
            engine.BuiltObjects.RemoveDropped(ScenePatchFileKey, entries);
        }

        // An early route applies only a subset, so it leaves the mod objects dropped from the file in place.
        void ApplyEarlySpawns(ScenePatchFileResult result) {
            foreach (var id in entries.Keys) {
                if (IsEarlySpawn(id, out var unavailable)) {
                    Execute(id);
                } else if (unavailable != null) {
                    result.EarlyRouteUnavailable = unavailable;
                }
            }
        }

        // New game reads spawn points before world-load apply (ApplyNewGameSetup), so a fixed placement of a map spawn
        // point applies early. Everything else waits for the world to load without recording a failure yet.
        // unavailable says why a spawn point modification has to wait; it stays null for any other modification.
        bool IsEarlySpawn(string id, out string unavailable) {
            unavailable = null;
            Modification parsed;
            try {
                parsed = ModificationParser.Parse(entries[id], null, id);
            } catch (InvalidOperationException) {
                return false;
            }
            // Duplicated spawns stay below map priorities, so new games never start at them.
            if (parsed.Source != null || !IsSpawnPoint(parsed.Identity)) return false;
            if (NeedsLoadedWorld(parsed)) {
                unavailable = $"Modification {id} must wait for the world to load because it has dependencies, following placement, "
                    + "or relationships.";
                return false;
            }
            try {
                var matches = engine.Matches(parsed.Identity);
                if (TargetResolution.Unresolved(matches) != null) {
                    throw new InvalidOperationException("The target isn't yet uniquely identified and available.");
                }
                if (engine.Guards.IsUnsafe(matches[0])) {
                    throw new InvalidOperationException("The patcher couldn't verify cleanup for this object.");
                }
                engine.Scene.Preflight(matches[0]);
                return true;
            } catch (Exception e) {
                var reason = PatcherLog.Reason(e);
                unavailable = $"A prerequisite for placing spawn points before the new game starts is unavailable: {reason}";
                return false;
            }
        }

        static bool IsSpawnPoint(TargetIdentity identity) =>
            identity.Component == SpawnPoints.Component && (identity.Structure == null || identity.Structure == SpawnPoints.Structure);

        static bool NeedsLoadedWorld(Modification parsed) {
            var state = parsed.State;
            var relates = state.Marker != null || state.Coverage != null || state.CrossingBell != null || state.Segments != null;
            var setsMore = state.Starter != null || state.MarkerId != null || state.PadLength != null;
            return parsed.Dependencies.Length != 0 || state.Placement?.Following != null || relates || setsMore;
        }

        void ApplyEarlyMarker(ScenePatchFileResult result) {
            var chain = new EarlyMarkerChain(engine, entries, ScenePatchFileKey, request.Marker, request.NativeTarget, MarkerConflicts);
            var selected = chain.Select(request.OtherTargets, out var unavailable);
            result.EarlyRouteUnavailable = unavailable;
            if (selected == null) return;
            Execute(selected);
            foreach (var item in outcomes.ToArray()) {
                var outcome = item.Value;
                if (outcome.Applied) {
                    engine.RecordEarlyMarker(ScenePatchFileKey, item.Key, request.Json, outcome.ResolvedTarget);
                } else if (WaitsForWorldLoad(outcome)) {
                    result.EarlyRouteUnavailable = result.EarlyRouteUnavailable ?? $"Early marker application deferred: {outcome.Error}";
                    outcomes.Remove(item.Key);
                }
            }
        }

        // The regular pass tries the modification again once the world has loaded, so the early pass reports no failure.
        static bool WaitsForWorldLoad(Outcome outcome) {
            if (outcome.WasGuarded) return false;
            var failure = outcome.Failure;
            return failure == FailureKind.Refused || failure == FailureKind.Restored || failure == FailureKind.DependencyFailed;
        }

        internal Outcome Execute(string id) {
            if (outcomes.TryGetValue(id, out var prior)) return prior;
            if (!visiting.Add(id)) {
                return new Outcome {
                    Error = "The modification dependencies form a cycle",
                    Cause = FailureCause.InvalidDefinition,
                    Failure = FailureKind.Refused
                };
            }
            Outcome outcome;
            try {
                outcome = new ModificationAttempt(engine, this, id).Run();
            } finally {
                visiting.Remove(id);
            }
            outcomes[id] = outcome;
            return outcome;
        }
    }
}
