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

namespace RailroaderScenePatcher.Core.Editing {
    // Keeps objects in step with track that moves while the Map Editor is open: an object with a following placement
    // moves along, and an edited crossing pad rebuilds its geometry. Runs several times a second, so a modification
    // that was brought up to date once is checked through a short path from then on.
    internal sealed class TrackReconciliation {
        // A resolved target is trusted for this many runs before it is resolved again.
        const int ResolveInterval = 40;

        // The object a modification was last reconciled on, and the modification as it was then.
        sealed class Held {
            internal JObject Item;
            internal object Target;
        }

        readonly PatchEditingSession session;
        readonly PatchEngine engine;
        readonly SceneTargetHandler scene;
        readonly ModificationCommit commits;
        readonly Dictionary<string, Held> heldTargets = new Dictionary<string, Held>(StringComparer.Ordinal);
        // Per target identity: the resolved target and the run that resolved it. Used only where the scene can tell
        // that a target is still live; edits always resolve fresh.
        readonly Dictionary<string, (object Target, int Run)> resolvedTargets =
            new Dictionary<string, (object, int)>(StringComparer.Ordinal);
        int runs;

        internal TrackReconciliation(PatchEditingSession session, ModificationCommit commits) {
            this.session = session;
            this.commits = commits;
            engine = session.Engine;
            scene = session.Scene;
        }

        ScenePatchFile File => session.Document;
        bool Editable => File != null && session.Blocked == null;

        internal bool HasFollowingPlacement => Editable && File.Items.Any(ModificationJson.RecordsFollowingPlacement);

        // Edited pads also need updates when their track curve changes under fixed placement.
        internal bool HasTrackUpdates => Editable && File.Items.Any(NeedsTrackUpdates);

        static bool NeedsTrackUpdates(JObject item) =>
            ModificationJson.RecordsFollowingPlacement(item) || ModificationJson.MayTargetPad(item["target"] as JObject);

        // The debug log line for one outcome that Run returned.
        internal static string FollowLogLine(string key, Outcome outcome) {
            var target = outcome.Target?.Path ?? "an unresolved target";
            var did = outcome.UpdatesPadGeometry ? "updated its crossing pad geometry" : "followed its track";
            var failed = outcome.UpdatesPadGeometry ? "could not update its crossing pad geometry" : "could not follow its track";
            var result = outcome.Applied ? did : $"{failed}: {outcome.Error}";
            return $"Modification {key} at {target} {result}";
        }

        // Brings every following placement and edited pad up to date; returns an outcome per modification that changed
        // its object or failed to, under the modification's key.
        internal IReadOnlyList<KeyValuePair<string, Outcome>> Run() {
            runs++;
            engine.ResolveOverride = ResolveCached;
            try {
                return ReconcileAll();
            } finally {
                engine.ResolveOverride = null;
            }
        }

        IReadOnlyList<KeyValuePair<string, Outcome>> ReconcileAll() {
            var results = new List<KeyValuePair<string, Outcome>>();
            if (!Editable) return results;
            var items = File.Items.ToList();
            ForgetReplacedItems(items);
            foreach (var item in items) {
                Modification parsed;
                try {
                    parsed = ModificationParser.Parse(item);
                } catch (InvalidOperationException) {
                    continue;
                }
                var outcome = Reconcile(item, parsed, items);
                if (outcome != null) results.Add(new KeyValuePair<string, Outcome>(parsed.Id, outcome));
            }
            return results;
        }

        void ForgetReplacedItems(List<JObject> items) {
            var stale = heldTargets.Keys
                .Where(key => !items.Any(item => ReferenceEquals(item, heldTargets[key].Item)))
                .ToList();
            foreach (var key in stale) {
                heldTargets.Remove(key);
            }
        }

        // The outcome of bringing one modification up to date; null when there was nothing to do or to report.
        Outcome Reconcile(JObject item, Modification parsed, List<JObject> items) {
            var following = Follows(parsed);
            if (!following && !ModificationJson.MayTargetPad(item["target"] as JObject)) return null;
            if (UpToDate(item, parsed, items)) return null;
            var held = HeldUpdate(item, parsed, items);
            if (held != null) return held;
            object resolved;
            try {
                resolved = engine.ResolveUnique(parsed.Identity);
            } catch (InvalidOperationException) {
                heldTargets.Remove(parsed.Id);
                return null;
            }
            try {
                engine.CheckModificationPlacement(resolved, parsed);
            } catch (InvalidPatchDefinitionException) {
                return null;
            }
            if (!following && !scene.IsCrossingPad(resolved)) {
                heldTargets.Remove(parsed.Id);
                return null;
            }
            heldTargets[parsed.Id] = new Held { Item = item, Target = resolved };
            return FullUpdate(parsed, resolved, following);
        }

        static bool Follows(Modification parsed) => parsed.State.Placement?.Following != null;

        // The path for a modification without a held target: every check an edit gets, then the update.
        Outcome FullUpdate(Modification parsed, object resolved, bool following) {
            var outcome = new Outcome { ResolvedTarget = resolved, Target = parsed.Identity, UpdatesPadGeometry = !following };
            try {
                if (engine.Guards.IsUnsafe(resolved)) throw engine.Guards.Guarded(resolved, UnverifiedCleanup(following));
                var mapContext = scene.MapIds.ToArray();
                scene.Preflight(resolved);
                var prior = scene.Read(resolved);
                var desired = following ? engine.Desired(File.Modifications, resolved, session.ScenePatchFileKey) : prior;
                // A placement that already agrees can still leave derived state, such as a pad's generated geometry,
                // behind its track.
                var upToDate = ModificationCommit.Same(prior, desired) && scene.DerivedProblem(resolved, desired) == null;
                if (upToDate) return null;
                engine.GuardMutation(parsed.Identity, resolved, mapContext, null);
                ApplyTrackUpdate(resolved, prior, desired, following);
                outcome.Applied = true;
            } catch (Exception e) {
                EditFailures.Record(outcome, e);
            }
            return outcome;
        }

        static string UnverifiedCleanup(bool following) {
            var guidance = following
                ? "Click Recheck or reload the Map Editor before following the track again."
                : WindowGuidance.RecheckBeforeEditing;
            return $"Cleanup for this object could not be verified. {guidance}";
        }

        // The short path that skips the scene scan and the preflight: true when the held target still is the
        // modification's object and already has the state the modification asks for.
        bool UpToDate(JObject item, Modification parsed, List<JObject> items) {
            var held = HeldFor(item, parsed);
            if (held == null) return false;
            try {
                if (!StillOwnsTarget(held, item, parsed, items)) return false;
                var prior = scene.Read(held.Target);
                var desired = Follows(parsed) ? FollowDesired(held.Target, parsed) : prior;
                if (!ModificationCommit.Same(prior, desired)) return false;
                return scene.DerivedProblem(held.Target, desired) == null;
            } catch (Exception) {
                return false;
            }
        }

        // The short path for a change in placement only, as while track is dragged; null sends the modification
        // through the full path.
        Outcome HeldUpdate(JObject item, Modification parsed, List<JObject> items) {
            var held = HeldFor(item, parsed);
            if (held == null || !scene.HasPlacementPreflight) return null;
            var target = held.Target;
            var following = Follows(parsed);
            ObjectState prior;
            ObjectState desired;
            try {
                if (!StillOwnsTarget(held, item, parsed, items)) return null;
                prior = scene.Read(target);
                desired = following ? FollowDesired(target, parsed) : prior;
                if (!SameBesidesPlacement(prior, desired)) return null;
                scene.PreflightPlacement(target);
            } catch (Exception) {
                return null;
            }
            var outcome = new Outcome { ResolvedTarget = target, Target = parsed.Identity, UpdatesPadGeometry = !following };
            try {
                ApplyTrackUpdate(target, prior, desired, following);
                outcome.Applied = true;
            } catch (Exception e) {
                EditFailures.Record(outcome, e);
            }
            return outcome;
        }

        Held HeldFor(JObject item, Modification parsed) {
            var known = heldTargets.TryGetValue(parsed.Id, out var held) && ReferenceEquals(held.Item, item);
            return known ? held : null;
        }

        // True while the held target is safe to change and no other modification shares its target.
        bool StillOwnsTarget(Held held, JObject item, Modification parsed, List<JObject> items) {
            if (!scene.StillIdentifies(held.Target, parsed.Identity) || engine.Guards.IsUnsafe(held.Target)) return false;
            var key = ModificationJson.TargetKey(item);
            return !items.Any(other => !ReferenceEquals(other, item) && ModificationJson.TargetKey(other) == key);
        }

        static bool SameBesidesPlacement(ObjectState prior, ObjectState desired) =>
            prior.Active == desired.Active
            && prior.MarkerId == desired.MarkerId
            && prior.CrossingBell == desired.CrossingBell
            && MarkerBinding.Same(prior.Marker, desired.Marker)
            && CrossingCoverage.Same(prior.Coverage, desired.Coverage)
            && StarterSetting.Same(prior.Starter, desired.Starter);

        void ApplyTrackUpdate(object target, ObjectState prior, ObjectState desired, bool following) {
            // Capture the old mesh for curve-only pad updates, so restoration cannot skip mesh verification.
            var snapshot = following ? null : scene.Capture(target);
            try {
                commits.ApplyAndVerify(target, desired, (t, state) => scene.ApplyFollowUpdate(t, following ? state : state.At(null)));
            } catch (Exception e) {
                var failure = following ? "Following the track failed. " : "Rebuilding the crossing pad failed. ";
                bool Restore() {
                    if (following) {
                        scene.ApplyFollowUpdate(target, prior);
                    } else if (!scene.Restore(target, snapshot)) {
                        return false;
                    }
                    return ModificationCommit.Same(scene.Read(target), prior);
                }
                if (commits.TryRestoreAndDescribe(target, prior, Restore, out var left)) {
                    throw EditFailures.WithReason(FailureKind.Restored, $"{failure}The object is back as it was. Reason: ", e);
                }
                throw EditFailures.WithReason(FailureKind.IncompleteCleanup, $"{failure}Cleanup could not be verified. Reason: ", e, left);
            }
        }

        // The state a following placement asks for, worked out for the held target without the whole file.
        ObjectState FollowDesired(object target, Modification parsed) {
            var state = parsed.State;
            var underlying = engine.Underlying(target);
            var marker = engine.StoredBinding(target, state.Marker) ?? underlying.Marker;
            var coverage = CrossingCoverage.Overlay(underlying.Coverage, state.Coverage);
            var starter = StarterSetting.Overlay(underlying.Starter, state.Starter);
            var desired = new ObjectState(state.Placement, state.Active ?? underlying.Active, marker, coverage, starter)
                .WithMarkerId(state.MarkerId ?? underlying.MarkerId)
                .WithPadLength(state.PadLength ?? underlying.PadLength);
            return engine.Evaluate(desired);
        }

        object ResolveCached(TargetIdentity identity) {
            var key = identity.Text;
            if (scene.HasLiveness && resolvedTargets.TryGetValue(key, out var known)) {
                var recent = runs - known.Run < ResolveInterval;
                if (recent && scene.IsLive(known.Target, identity)) return known.Target;
            }
            resolvedTargets.Remove(key);
            var resolved = engine.ResolveFresh(identity);
            resolvedTargets[key] = (resolved, runs);
            return resolved;
        }
    }
}
