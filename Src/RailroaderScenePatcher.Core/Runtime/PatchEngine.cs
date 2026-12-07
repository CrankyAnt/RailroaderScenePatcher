// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Runtime {
    // Applies scene patch files to the loaded scene and remembers, for the lifetime of the loaded map, which objects
    // it resolved, what state they had without this mod and which modifications failed.
    public sealed class PatchEngine {
        // Prefix for JSON stage traces parsed by native test observation and attempt summary tools.
        public const string AttemptTrace = "Attempt trace: ";

        readonly SceneTargetHandler scene;
        // The failed modifications of this load; a failed modification isn't attempted again in a regular pass.
        readonly Dictionary<string, Outcome> failed = new Dictionary<string, Outcome>();
        // The modifications the early marker route applied, with the file text they came from.
        readonly Dictionary<(string File, string Id), (string Revision, object Target)> earlyMarkers =
            new Dictionary<(string, string), (string, object)>();
        // The state each target had when the engine first read it.
        readonly Dictionary<object, ObjectState> underlying = new Dictionary<object, ObjectState>();
        // Recorded in resolution order so reentry distinguishes retained objects from reconstructed ones.
        readonly Dictionary<object, TargetIdentity> identities = new Dictionary<object, TargetIdentity>(ByIdentity.Instance);
        readonly List<object> resolutionOrder = new List<object>();
        // Mod object removed from scene, but releasing its owned state failed.
        readonly HashSet<object> awaitingRelease = new HashSet<object>(ByIdentity.Instance);

        public PatchEngine(SceneTargetHandler scene) {
            this.scene = scene ?? throw new ArgumentNullException(nameof(scene));
            Guards = new CleanupGuards(scene, identities);
            BuiltObjects = new BuiltModObjects(this);
            Builder = new ModObjectBuilder(this);
        }

        internal SceneTargetHandler Scene => scene;
        internal CleanupGuards Guards { get; }
        internal BuiltModObjects BuiltObjects { get; }
        internal ModObjectBuilder Builder { get; }
        // The other loaded mods whose scene patch files can declare the same marker IDs.
        public Func<IEnumerable<LoadedMod>> AdditionalMarkerClaimSources { get; set; }
        // Cached resolver override used during high-frequency reconciliation.
        internal Func<TargetIdentity, object> ResolveOverride;

        public ScenePatchFileResult Apply(string json) => Apply(json, "");

        public ScenePatchFileResult Apply(string json, string scenePatchFileKey) => Apply(json, scenePatchFileKey, null);

        public ScenePatchFileResult Apply(
            string json, string scenePatchFileKey, IReadOnlyDictionary<string, InspectedTarget> inspectedTargets) {
            return ApplyScenePatchFile(ApplyRequest.All(json, scenePatchFileKey, inspectedTargets));
        }

        internal ScenePatchFileResult ApplyLoaded(LoadedMod mod, IReadOnlyDictionary<string, string> markerConflicts) =>
            ApplyScenePatchFile(ApplyRequest.All(mod.Json, mod.Source.Identifier, markerConflicts: markerConflicts));

        // Explicit file-version choice retries failed IDs while respecting cleanup guards.
        internal ScenePatchFileResult ApplyFileVersion(string json, string scenePatchFileKey) =>
            ApplyScenePatchFile(ApplyRequest.All(json, scenePatchFileKey, retryFailures: true));

        public ScenePatchFileResult BeforeNativeCheck(string json, string scenePatchFileKey, TargetIdentity target) =>
            BeforeNativeCheck(json, scenePatchFileKey, target, null, null, null);

        // Applies the modification of one marker, with what it depends on, before the game checks that marker.
        internal ScenePatchFileResult BeforeNativeCheck(
            string json, string scenePatchFileKey, TargetIdentity target, object nativeTarget,
            IReadOnlyDictionary<string, string> markerConflicts, IEnumerable<(string Scene, string Path)> otherTargets) {
            if (target == null) throw new ArgumentNullException(nameof(target));
            var request = ApplyRequest.EarlyMarker(json, scenePatchFileKey, target, nativeTarget, markerConflicts, otherTargets);
            return ApplyScenePatchFile(request);
        }

        // New game reads spawn points before world-load apply (ApplyNewGameSetup); apply eligible fixed spawns early.
        public ScenePatchFileResult BeforeNewGameStart(string json, string scenePatchFileKey) =>
            ApplyScenePatchFile(ApplyRequest.EarlySpawns(json, scenePatchFileKey));

        ScenePatchFileResult ApplyScenePatchFile(ApplyRequest request) {
            Observe("document-dispatch", request.ScenePatchFileKey);
            var outcomes = new Dictionary<string, Outcome>();
            var result = new ScenePatchFileResult { Outcomes = outcomes };
            var scenePatchFile = ScenePatchFile.Load(request.Json);
            if (!scenePatchFile.CanWrite) {
                result.Error = scenePatchFile.Error;
                result.MapEditorOnly = true;
                return result;
            }
            try {
                var mapId = (string)scenePatchFile.Root["sourceMap"]["mapId"];
                var mapProblem = SceneTargetMapCheck.Problem(scene, mapId);
                if (mapProblem != null) {
                    result.Error = mapProblem;
                    result.MapEditorOnly = true;
                    result.NotApplicable = SceneTargetMapCheck.NotApplicable(scene, mapProblem, mapId);
                    return result;
                }
                if (scene.Capability == Capability.Incompatible) {
                    result.Error = "Placement capability is incompatible";
                    return result;
                }
                var markerConflicts = MarkerConflictsFor(request);
                var pass = new ApplyPass(this, request, scenePatchFile.Modifications, markerConflicts, outcomes);
                Plan(scenePatchFile.Modifications, request.ScenePatchFileKey, markerConflicts);
                pass.Run(result);
            } catch (Exception e) {
                result.Error = $"Scene check failed: {PatcherLog.Reason(e)}";
            } finally {
                Unplan();
            }
            return result;
        }

        // The refusal per marker ID that another scene patch file also declares. Conflicts from the caller stand; without
        // them the engine finds its own, except on the early spawn route.
        IReadOnlyDictionary<string, string> MarkerConflictsFor(ApplyRequest request) {
            var given = request.MarkerConflicts;
            if (given != null || request.Route == ApplyRoute.EarlySpawns || AdditionalMarkerClaimSources == null) return given;
            return OtherMarkerIdClaims(request.ScenePatchFileKey)
                .ToDictionary(claim => claim.Key, claim => MarkerIdClaims.OtherFile(claim.Key, claim.Value), StringComparer.Ordinal);
        }

        internal Dictionary<string, List<PatchSource>> OtherMarkerIdClaims(string owner) {
            var mods = AdditionalMarkerClaimSources?.Invoke() ?? Enumerable.Empty<LoadedMod>();
            return MarkerIdClaims.Loaded(scene, mods.Where(mod => mod?.Source.Identifier != owner));
        }

        // Tells a scene that plans ahead which state the starter placements of the file ask for.
        internal void Plan(JObject modifications, string owner, IReadOnlyDictionary<string, string> markerConflicts = null) {
            if (!scene.UsesPlannedState) return;
            var desired = new Dictionary<object, ObjectState>(ByIdentity.Instance);
            foreach (var entry in ModificationParser.Entries(modifications)) {
                if (entry.Value["starterPlacement"] == null) continue;
                var conflicts = markerConflicts != null && MarkerIdClaims.Declarations(entry.Value).Any(markerConflicts.ContainsKey);
                if (conflicts) continue;
                try {
                    var parsed = ModificationParser.Parse(entry.Value, owner, entry.Key);
                    var target = ResolveUnique(parsed.Identity);
                    var planned = desired.TryGetValue(target, out var before);
                    desired[target] = planned ? ObjectState.Overlay(before, parsed.State) : parsed.State;
                } catch (InvalidOperationException) {
                    // An entry that cannot be parsed or resolved has no planned state; the apply pass reports why.
                }
            }
            scene.Plan(desired);
        }

        internal void Unplan() => scene.Plan(null);

        // Reentry retains objects still matching their identity or unsettled, and releases gone/reconstructed ones.
        public ReentryResult Reenter() {
            failed.Clear();
            earlyMarkers.Clear();
            var retained = 0;
            var released = 0;
            var failures = new List<string>();
            foreach (var target in resolutionOrder.ToArray()) {
                var identity = identities[target];
                var removed = awaitingRelease.Contains(target);
                bool present;
                try {
                    present = !removed && StillPresent(identity, target);
                } catch (Exception e) {
                    var reason = PatcherLog.Reason(e);
                    failures.Add($"{identity.Label}: the patcher couldn't check the existing object and left it unchanged: {reason}");
                    retained++;
                    continue;
                }
                if (present) {
                    retained++;
                    continue;
                }
                try {
                    Forget(target);
                } catch (Exception e) {
                    var gone = removed ? "removed" : "reconstructed";
                    failures.Add($"{identity.Label}: owned state of the {gone} object remains: {PatcherLog.Reason(e)}");
                    continue;
                }
                BuiltObjects.Forget(target);
                released++;
            }
            return new ReentryResult(retained, released, failures);
        }

        bool StillPresent(TargetIdentity identity, object target) {
            var matches = Matches(identity) ?? Array.Empty<object>();
            return matches.Any(match => ReferenceEquals(match, target)) || scene.Unsettled(target);
        }

        internal void Track(TargetIdentity identity, object target) {
            if (target == null || identities.ContainsKey(target)) return;
            identities.Add(target, identity);
            resolutionOrder.Add(target);
        }

        // The identity a tracked target resolved under; null for an object the engine doesn't track.
        internal TargetIdentity IdentityOf(object target) => identities.TryGetValue(target, out var known) ? known : null;

        void Forget(object target) {
            scene.Release(target);
            awaitingRelease.Remove(target);
            identities.Remove(target);
            resolutionOrder.Remove(target);
            underlying.Remove(target);
            Guards.Forget(target);
        }

        // Releases a removed mod object and every tracked target below its path, and returns one line per failed
        // release. A failed release waits for the next load attempt.
        internal List<string> ReleaseWithin(object modObject, string path) {
            var failures = new List<string>();
            var within = resolutionOrder
                .Where(target => ReferenceEquals(target, modObject) || IsBelow(target, path))
                .ToArray();
            foreach (var target in within) {
                try {
                    Forget(target);
                } catch (Exception e) {
                    awaitingRelease.Add(target);
                    failures.Add($"{identities[target].Label}: {PatcherLog.Reason(e)}");
                }
            }
            return failures;
        }

        bool IsBelow(object target, string path) {
            if (path == null) return false;
            return ModObjects.Canonical(identities[target].Path).StartsWith(path + "/", StringComparison.Ordinal);
        }

        // Underlying state follows frame movement so relative placements stay valid when the frame moves.
        internal ObjectState Underlying(object target) {
            if (!underlying.TryGetValue(target, out var state)) {
                state = scene.Read(target);
                underlying.Add(target, state);
            }
            if (state?.Placement?.Frame == null) return state;
            var now = scene.FramePlacement(target);
            return now == null ? state : state.At(state.Placement.InFrame(now));
        }

        internal object ResolveUnique(TargetIdentity identity) =>
            ResolveOverride != null ? ResolveOverride(identity) : ResolveFresh(identity);

        // Track resolved target immediately so cleanup and reentry know it even if later steps fail.
        internal object ResolveFresh(TargetIdentity identity) {
            var matches = Matches(identity);
            var unresolved = TargetResolution.Unresolved(matches);
            if (unresolved != null) throw new InvalidOperationException(unresolved);
            Track(identity, matches[0]);
            return matches[0];
        }

        // The objects in the scene that the identity names, looked up where its mod object stands now.
        internal IReadOnlyList<object> Matches(TargetIdentity identity) {
            var standing = BuiltObjects.Standing(identity);
            if (standing.PadMarkerId != null) {
                var refusal = scene.PadMarkerRefusal(standing);
                if (refusal != null) throw new InvalidOperationException(refusal);
            }
            return scene.Matching(standing);
        }

        internal void Preflight(object target, string markerId) {
            if (markerId != null) scene.PreflightMarkerId(target, markerId);
            else scene.Preflight(target);
        }

        // Re-verify target, preflight, map context, and inspected observation immediately before mutating.
        internal void GuardMutation(
            TargetIdentity identity, object resolved, string[] mapContext, InspectedTarget expected, string markerId = null) {
            Preflight(resolved, markerId);
            var current = Matches(identity);
            if (current == null || current.Count != 1 || !ReferenceEquals(current[0], resolved)) {
                throw new InvalidOperationException($"Target changed before mutation. {WindowGuidance.RefreshAndInspect}");
            }
            if (!mapContext.SequenceEqual(scene.MapIds)) throw new InvalidOperationException("Map context changed before mutation");
            expected?.Validate(scene, identity, resolved);
        }

        // Rejects unsupported relationships and invalid relationship targets before mutating.
        internal void CheckRelationships(object target, ObjectState state) =>
            scene.ValidateRelationships(target, RecordedState(target, state));

        internal void CheckModificationPlacement(object target, Modification modification) {
            var placement = modification.State.Placement;
            if (placement == null) return;
            // A pad copy's fixed placement is the origin used to build the copy.
            var buildsCopy = modification.Source != null && placement.Following == null;
            if (!buildsCopy && scene.IsCrossingPad(target)) {
                throw new InvalidPatchDefinitionException(CrossingPadScene.PlacementRefusal, RefusalCode.PadFollowsTrack);
            }
        }

        // Overlays effective modifications onto underlying state for owner's addition scope.
        internal ObjectState Desired(JObject modifications, object target, string owner = "") {
            var own = new EffectiveModifications(this, modifications, owner).For(target);
            var state = Underlying(target);
            foreach (var item in own) state = ObjectState.Overlay(state, RecordedState(target, item.State));
            return Evaluate(state);
        }

        // Crossing-pad bindings normalize to end a; leave observed/captured state untouched for restore.
        internal ObjectState RecordedState(object target, ObjectState state) {
            var marker = StoredBinding(target, state?.Marker);
            return ReferenceEquals(marker, state?.Marker) ? state : state.WithMarker(marker);
        }

        internal MarkerBinding StoredBinding(object target, MarkerBinding binding) {
            var location = binding?.Location;
            if (location?.End != "b") return binding;
            var stored = scene.StoredBinding(target, location);
            return ReferenceEquals(stored, location) ? binding : MarkerBinding.At(stored);
        }

        // Resolves following placements at the follow anchor's live pose; throws before mutation if unresolved.
        internal ObjectState Evaluate(ObjectState state) {
            var following = state?.Placement?.Following;
            if (following == null) return state;
            var tracks = scene as ITrackPoseScene ?? (scene as SceneCapabilities)?.Tracks;
            if (tracks == null) throw new InvalidOperationException("Following placement is unavailable in this scene");
            return state.At(following.Evaluate(tracks.TrackPose(following.Anchor)));
        }

        // The failure of a modification during this load; null when it has not failed.
        internal Outcome Failure(string scenePatchFileKey, string id) =>
            failed.TryGetValue(FailedKey(scenePatchFileKey, id), out var outcome) ? outcome : null;

        internal void RecordFailure(string scenePatchFileKey, string id, Outcome outcome) =>
            failed[FailedKey(scenePatchFileKey, id)] = outcome;

        internal void ClearFailure(string scenePatchFileKey, string id) => failed.Remove(FailedKey(scenePatchFileKey, id));

        // The length prefix keeps a file key followed by an ID apart from a longer file key that starts the same.
        static string FailedKey(string scenePatchFileKey, string id) {
            var scope = scenePatchFileKey ?? "";
            return $"{scope.Length}:{scope}{id}";
        }

        internal void RecordEarlyMarker(string scenePatchFileKey, string id, string revision, object target) =>
            earlyMarkers[(scenePatchFileKey, id)] = (revision, target);

        // True when the early marker route applied this modification to this object from the same file text.
        internal bool EarlyMarkerApplied(string scenePatchFileKey, string id, string revision, object target) {
            if (!earlyMarkers.TryGetValue((scenePatchFileKey, id), out var early)) return false;
            return early.Revision == revision && ReferenceEquals(early.Target, target);
        }

        internal void Observe(string stage, string scenePatchFile, string id = null, string path = null, string error = null) {
            PatcherLog.Debug(() => {
                var trace = new JObject {
                    ["stage"] = stage,
                    ["document"] = scenePatchFile,
                    ["id"] = id,
                    ["path"] = path,
                    ["error"] = error,
                    ["engineRuntimeId"] = RuntimeHelpers.GetHashCode(this)
                };
                return AttemptTrace + trace.ToString(Newtonsoft.Json.Formatting.None);
            });
        }
    }
}
