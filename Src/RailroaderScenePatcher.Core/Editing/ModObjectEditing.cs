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
    // Mod objects in scene patch editing: the placing click of Duplicate adds a modification that holds the source, the
    // mod object's own target and its placement; Remove modification removes the mod object with the modifications
    // of the objects below it. Every other edit of a mod object is an ordinary edit of its target.
    internal static class ModObjectOperations {
        static readonly Random MarkerIdRandom = new Random();

        // The key of this scene patch file's mod object modification whose target is the identity, or null.
        internal static string ModObjectKey(PatchEditingSession session, TargetIdentity target) {
            if (session.Document == null || target == null) return null;
            foreach (var item in session.Document.Items) if (item[ModObjects.SourceMember] != null && PatchEditingSession.Targets(item, target)) return ScenePatchFile.Key(item);
            return null;
        }

        // The scene object a duplicate of the object is built from: the object itself, for a mod object of this scene
        // patch file its own source, and for an object below a mod object the map's object it was copied from, so a mod
        // object never depends on another mod object.
        internal static TargetIdentity DuplicateSource(PatchEditingSession session, TargetIdentity target) {
            var key = ModObjectKey(session, target);
            if (key == null) return target == null || !ModObjects.Within(target.Path) ? target : new TargetIdentity(target.Scene, ModObjects.Plain(target.Path), target.Component, target.Structure);
            try { return PatchEngine.Parse((JObject)session.Document.Modifications[key], session.ScenePatchFileKey, key).Source ?? target; }
            catch (InvalidOperationException) { return target; }
        }

        internal static IReadOnlyList<TargetIdentity> MastControllersAt(PatchEditingSession session, Placement placement) {
            var world = ModObjects.MastScene(session.Scene) ?? throw new InvalidOperationException(ModObjects.Unavailable);
            var at = PatchEngine.CheckPlacement(placement?.Position, placement?.Rotation);
            return ModObjects.NearestMastControllers(world, at.Position);
        }

        internal static Outcome PlaceModObject(PatchEditingSession session, TargetIdentity inspectedObject, Placement placement, InspectedTarget inspected, string group, Func<int, int> next, TargetIdentity mastController) {
            const string name = "Place mod object";
            var outcome = new Outcome();
            try {
                var scene = session.Scene;
                var engine = session.Engine;
                if (session.Blocked != null) throw new InvalidOperationException(session.Blocked);
                if (inspectedObject == null) throw new ArgumentNullException(nameof(inspectedObject));
                if (ModObjects.Scene(scene) == null) throw new InvalidOperationException(ModObjects.Unavailable);
                var at = PatchEngine.CheckPlacement(placement?.Position, placement?.Rotation);
                var origin = engine.ResolveUnique(inspectedObject);
                inspected?.Validate(scene, inspectedObject, origin);
                var mastSource = engine.MastCopyOf(origin);
                var from = mastSource?.Source ?? DuplicateSource(session, inspectedObject);
                var key = session.NewId(new TargetIdentity(from.Scene, ModObjects.Plain(from.Path), from.Component), ModObjects.KeyPrefix);
                // A crossing pad's copy stands beside the crossing that holds the pad, as a part's copy beside its group.
                if (group == null && ModObjects.StandsBesideHolder(from.Structure)) group = ModObjects.ParentOf(ModObjects.Plain(from.Path));
                var beside = ModObjects.Beside(ModObjects.Within(inspectedObject.Path) && group == null ? inspectedObject.Path : from.Path, group);
                var identity = new TargetIdentity(from.Scene, ModObjects.Path(beside, session.ScenePatchFileKey, key), from.Component, ModObjects.StructureOf(from.Structure));
                TargetIdentity destination = null;
                if (identity.Structure == ExistingEquipmentScene.MastStructure) {
                    var nearest = MastControllersAt(session, at);
                    if (nearest.Count == 0) throw new InvalidOperationException(ModObjects.NoMastController);
                    destination = mastController == null && nearest.Count == 1 ? nearest[0]
                        : nearest.FirstOrDefault(candidate => TargetIdentity.SameObject(candidate, mastController));
                    if (destination == null) throw new InvalidOperationException(mastController == null ? ModObjects.ChooseMastController : ModObjects.MastControllerChanged);
                    var controller = engine.ResolveUnique(destination);
                    var masts = (scene as SceneCapabilities)?.MastCapability ?? throw new InvalidOperationException(ModObjects.Unavailable);
                    at = masts.RecordForController(controller, at);
                    identity = new TargetIdentity(destination.Scene, destination.Path + "/" + ModObjects.Path(ModObjects.NameOf(from.Path), session.ScenePatchFileKey, key), from.Component, identity.Structure);
                }
                var value = new JObject { ["target"] = identity.ToJson(), [ModObjects.SourceMember] = SourceJson(session, inspectedObject, from, origin, mastSource) };
                if (destination != null) value[ModObjects.DestinationControllerMember] = destination.ToJson();
                var drawn = new HashSet<string>(StringComparer.Ordinal);
                var isMarker = ModObjects.IsSceneMarker(identity.Structure);
                object holder;
                try { holder = engine.ResolveUnique(from); } catch (InvalidOperationException) { holder = origin; }
                var parts = ModObjects.Host(scene)?.PartMarkers(holder) ?? Array.Empty<object>();
                if (isMarker || parts.Count != 0) {
                    var file = session.FileMarkerIds();
                    var other = engine.OtherMarkerIdClaims(session.ScenePatchFileKey);
                    if (isMarker) value[ReplacementMarkerIds.Member] = NewMarkerId(scene, engine.ResolveUnique(from), next, drawn, file, other);
                    if (parts.Count != 0) value[ModObjects.PartMarkerIdsMember] = new JArray(parts.Select(part => (object)NewMarkerId(scene, part, next, drawn, file, other)).ToArray());
                }
                if (ModObjects.HasCrossingPads(identity.Structure) && parts.Count != 0) {
                    var pads = ModObjects.PadScene(scene) ?? throw new InvalidOperationException(ModObjects.Unavailable);
                    var tracks = scene as ITrackPoseScene ?? (scene as SceneCapabilities)?.Tracks;
                    var locations = new JArray();
                    foreach (var part in parts) {
                        var location = tracks?.TrackAt(pads.PlacedPadPosition(holder, part, at));
                        if (location == null) throw new InvalidOperationException(ModObjects.NoPadTrack);
                        locations.Add(PatchEditingSession.LocationJson(location));
                    }
                    value[ModObjects.PartTrackLocationsMember] = locations;
                }
                value["placement"] = PatchEditingSession.FixedJson(at);
                bool isPad = identity.Structure == CrossingPadScene.Structure;
                if (isPad || ModObjects.BindsAtPlacement(identity.Structure)) {
                    var track = (scene as ITrackPoseScene ?? (scene as SceneCapabilities)?.Tracks)?.TrackAt(at.Position);
                    if (isPad) {
                        if (track == null) throw new InvalidOperationException(ModObjects.NoPadTrack);
                        track = engine.StoredBinding(origin, MarkerBinding.At(track)).Location;
                    }
                    value["relationships"] = new JObject { ["trackMarker"] = track == null ? new JObject { ["detach"] = true }
                        : PatchEditingSession.LocationJson(track) };
                }
                var destinationKey = ModObjectKey(session, destination);
                value["dependsOn"] = destinationKey == null ? new JArray() : new JArray(destinationKey);
                outcome.Target = identity;
                outcome.ResolvedTarget = Establish(session, key, identity, value);
                session.RecordStep(name, key, (g, kg) => ReplayModObject(session, name, key, identity, null, g, kg));
                outcome.Applied = true;
            } catch (Exception e) { PatchEditingSession.Fail(outcome, e); }
            if (outcome.Applied || outcome.Failure == FailureKind.IncompleteCleanup) session.NotifyModObjectsChanged();
            return outcome;
        }

        static string NewMarkerId(IScene scene, object source, Func<int, int> next, HashSet<string> drawn, HashSet<string> file, IReadOnlyDictionary<string, List<PatchSource>> other) {
            if (!(scene is SceneTargetHandler markers) || !markers.SupportsMarkerId) throw new RefusalException(RefusalCode.Replacement, ReplacementMarkerIds.NotSupported);
            var id = ReplacementMarkerIds.Generate(next ?? MarkerIdRandom.Next, candidate => drawn.Contains(candidate) ? ReplacementMarkerIds.Shared(candidate)
                : MarkerIdClaims.Refusal(candidate, file, other, out _) ?? markers.NewMarkerIdRefusal(source, candidate), out var reason);
            if (id == null) throw new InvalidOperationException(reason);
            drawn.Add(id);
            return id;
        }

        static JObject SourceJson(PatchEditingSession session, TargetIdentity inspectedObject, TargetIdentity from, object origin, PatchEngine.Modification mastSource) {
            var key = ModObjectKey(session, inspectedObject);
            if (key != null && session.Document.Modifications[key]?[ModObjects.SourceMember] is JObject written) return (JObject)written.DeepClone();
            var json = from.ToJson();
            var build = mastSource == null ? ModObjects.Host(session.Scene)?.BuildOf(origin) : mastSource.SourceBuild;
            if (!String.IsNullOrEmpty(build)) json[ModObjects.BuildMember] = build;
            return json;
        }

        static object Establish(PatchEditingSession session, string key, TargetIdentity identity, JObject value) {
            session.CheckMarkerIdDeclarations(null, value);
            session.Document.Replace(key, value);
            object built = null;
            try {
                var parsed = PatchEngine.Parse(value, session.ScenePatchFileKey, key);
                built = session.Engine.Build(parsed, session.ScenePatchFileKey);
                var resolved = session.Engine.ResolveUnique(identity);
                if (!ReferenceEquals(resolved, built)) throw new InvalidOperationException(ModObjects.Taken);
                session.Scene.Preflight(resolved);
                session.Engine.Underlying(resolved);
                var desired = session.Engine.Desired(session.Document.Modifications, resolved, session.ScenePatchFileKey);
                session.Engine.CheckRelationships(resolved, parsed.State);
                session.ApplyAndVerify(resolved, desired);
                session.Reapplied(key);
                return resolved;
            } catch (Exception failure) {
                session.Document.Replace(key, null);
                if (built != null && session.Engine.CleanupFailedModObject(session.ScenePatchFileKey, key, built, failure) is AttemptFailure incomplete)
                    throw incomplete;
                throw;
            }
        }

        internal static Outcome RemoveModObject(PatchEditingSession session, TargetIdentity target, string key, InspectedTarget inspected) {
            const string name = "Remove mod object";
            var outcome = new Outcome();
            try {
                if (session.Blocked != null) throw new InvalidOperationException(session.Blocked);
                var identity = PatchEngine.Parse((JObject)session.Document.Modifications[key], session.ScenePatchFileKey, key).Identity;
                var resolved = session.Resolve(identity);
                if (resolved != null) inspected?.Validate(session.Scene, target, resolved);
                var entries = Withdraw(session, key, identity);
                session.RecordStep(name, key, (g, kg) => ReplayModObject(session, name, key, identity, entries, g, kg));
                outcome.Applied = true;
                session.NotifyModObjectsChanged();
            } catch (Exception e) { PatchEditingSession.Fail(outcome, e); }
            return outcome;
        }

        internal static List<string> ModObjectChildKeys(PatchEditingSession session, string key, string path) {
            var below = path + "/";
            return session.Document.Modifications.Properties()
                .Where(p => p.Name != key && p.Value is JObject item && item["target"] is JObject target && target["path"]?.Type == JTokenType.String
                    && ((string)target["path"]).StartsWith(below, StringComparison.Ordinal) && ModObjects.MarkOf((string)target["path"]) == ModObjects.MarkOf(path))
                .Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToList();
        }

        internal static List<KeyValuePair<string, JObject>> Withdraw(PatchEditingSession session, string key, TargetIdentity identity) {
            var inside = ModObjectChildKeys(session, key, identity.Path);
            // A modification elsewhere that names it in dependsOn would stop taking effect.
            session.CheckDependentsBeforeRemoval(key, inside);
            var resolved = session.Resolve(identity);
            if (resolved != null) session.Engine.RemoveModObject(session.ScenePatchFileKey, key, resolved);
            var entries = new List<KeyValuePair<string, JObject>>();
            foreach (var slot in new[] { key }.Concat(inside)) {
                entries.Add(new KeyValuePair<string, JObject>(slot, (JObject)session.Document.Modifications[slot]));
                session.Document.Replace(slot, null);
                session.RemoveRefusal(slot);
            }
            return entries;
        }

        static void Reinstate(PatchEditingSession session, string key, TargetIdentity identity, List<KeyValuePair<string, JObject>> entries) {
            Establish(session, key, identity, entries[0].Value);
            foreach (var entry in entries.Skip(1)) {
                try {
                    var target = PatchEngine.ParseTarget(entry.Value["target"] as JObject);
                    session.Commit(target, session.Engine.ResolveUnique(target), null, entry.Key, null, entry.Value);
                } catch (Exception e) {
                    session.Document.Replace(entry.Key, entry.Value);
                    var reason = PatcherLog.Reason(e);
                    var windowReason = ReferenceReadout.WindowReason(e);
                    session.Refuse(entry.Key, entry.Value, reason, windowReason);
                    session.NotifyHistory("Modification " + entry.Key + " is back in the scene patch file but is not applied: " + (windowReason ?? reason) + ".");
                }
            }
        }

        // Undo and Redo of placing or removing a mod object. entries holds what the step puts back; null removes the
        // mod object. Runs inside native Undo or Redo and must not throw.
        internal static void ReplayModObject(PatchEditingSession session, string name, string key, TargetIdentity identity, List<KeyValuePair<string, JObject>> entries, int generation, int keyGeneration) {
            if (generation != session.VersionRecovery.VersionGeneration || keyGeneration != session.Imports.KeyGeneration(key)) {
                session.RegisterPatchAction(() => ReplayModObject(session, name, key, identity, entries, generation, keyGeneration), name);
                session.NotifyHistory("This discarded scene patch step no longer changes the scene patch file.");
                return;
            }
            List<KeyValuePair<string, JObject>> inverse;
            try {
                if (entries == null) inverse = Withdraw(session, key, identity);
                else { Reinstate(session, key, identity, entries); inverse = null; }
                session.NotifyModObjectsChanged();
            } catch (Exception e) {
                inverse = entries;
                session.Uncertain = true;
                session.IncompleteOperationText = name + " couldn't be reversed or reapplied: " + PatcherLog.Reason(e) + ". The scene patch file keeps the state shown. " + WindowGuidance.SaveStillAvailable;
                if (e is AttemptFailure attempt && attempt.Kind == FailureKind.IncompleteCleanup) {
                    session.IncompleteOperationText += " " + WindowGuidance.ReloadMapEditor;
                    session.NotifyModObjectsChanged();
                }
            }
            session.RegisterPatchAction(() => ReplayModObject(session, name, key, identity, inverse, generation, keyGeneration), name);
        }

        // An edit of an object below a mod object of this scene patch file applies after that mod object is built:
        // dependsOn names the mod object's modification.
        internal static JObject WithModObjectDependency(PatchEditingSession session, JObject value, TargetIdentity target) {
            if (value == null || target == null) return value;
            var root = ModObjects.RootOf(target.Path);
            if (root == null || root == target.Path) return value;
            var owner = session.Document.Modifications.Properties().FirstOrDefault(p => p.Value is JObject item && item[ModObjects.SourceMember] != null
                && item["target"] is JObject made && made["path"]?.Type == JTokenType.String && ModObjects.SamePath((string)made["path"], root) && made["scene"]?.Type == JTokenType.String && (string)made["scene"] == target.Scene)?.Name;
            if (owner == null) return value;
            return PatchEditingSession.UpdateDependencies(value, new[] { owner });
        }
    }
}
