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
    internal sealed class ModObjectEdits {
        static readonly Random MarkerIdRandom = new Random();

        readonly PatchEditingSession session;

        internal ModObjectEdits(PatchEditingSession session) {
            this.session = session;
        }

        ScenePatchFile File => session.Document;
        string FileKey => session.ScenePatchFileKey;

        internal string Key(TargetIdentity target) {
            if (File == null || target == null) return null;
            foreach (var item in File.Items)
                if (item[ModObjects.SourceMember] != null && ModificationJson.Targets(item, target)) return ScenePatchFile.Key(item);
            return null;
        }

        internal bool IsModObject(TargetIdentity target) => Key(target) != null;

        // Resolves root original source so mod objects never chain-depend on another mod object.
        internal TargetIdentity DuplicateSource(TargetIdentity target) {
            var key = Key(target);
            if (key == null) return target == null || !ModObjects.Within(target.Path) ? target
                : new TargetIdentity(target.Scene, ModObjects.Plain(target.Path), target.Component, target.Structure);
            try { return ModificationParser.Parse((JObject)File.Modifications[key], FileKey, key).Source ?? target; }
            catch (InvalidOperationException) { return target; }
        }

        internal IReadOnlyList<TargetIdentity> MastControllersAt(Placement placement) {
            var world = ModObjects.MastScene(session.Scene) ?? throw new InvalidOperationException(ModObjects.Unavailable);
            var at = Placement.Checked(placement?.Position, placement?.Rotation);
            return ModObjects.NearestMastControllers(world, at.Position);
        }

        internal Outcome Place(
            TargetIdentity inspectedObject, Placement placement, InspectedTarget inspected = null, string group = null,
            Func<int, int> next = null, TargetIdentity mastController = null) {
            const string name = "Place mod object";
            var outcome = new Outcome();
            try {
                var scene = session.Scene;
                var engine = session.Engine;
                if (session.Blocked != null) throw new InvalidOperationException(session.Blocked);
                if (inspectedObject == null) throw new ArgumentNullException(nameof(inspectedObject));
                if (ModObjects.Scene(scene) == null) throw new InvalidOperationException(ModObjects.Unavailable);
                var at = Placement.Checked(placement?.Position, placement?.Rotation);
                var origin = engine.ResolveUnique(inspectedObject);
                inspected?.Validate(scene, inspectedObject, origin);
                var mastSource = engine.BuiltObjects.MastCopyOf(origin);
                var from = mastSource?.Source ?? DuplicateSource(inspectedObject);
                var plainPath = ModObjects.Plain(from.Path);
                var key = session.Entries.NewId(new TargetIdentity(from.Scene, plainPath, from.Component), ModObjects.KeyPrefix);
                // Crossing pad copies stand beside the holding crossing, like part copies beside their group.
                if (group == null && ModObjects.StandsBesideHolder(from.Structure)) group = ModObjects.ParentOf(plainPath);
                var besidePath = ModObjects.Within(inspectedObject.Path) && group == null ? inspectedObject.Path : from.Path;
                var path = ModObjects.Path(ModObjects.Beside(besidePath, group), FileKey, key);
                var identity = new TargetIdentity(from.Scene, path, from.Component, ModObjects.StructureOf(from.Structure));
                TargetIdentity destination = null;
                if (identity.Structure == ExistingEquipmentScene.MastStructure) {
                    var nearest = MastControllersAt(at);
                    if (nearest.Count == 0) throw new InvalidOperationException(ModObjects.NoMastController);
                    destination = mastController == null && nearest.Count == 1 ? nearest[0]
                        : nearest.FirstOrDefault(candidate => TargetIdentity.SameObject(candidate, mastController));
                    if (destination == null) throw new InvalidOperationException(
                        mastController == null ? ModObjects.ChooseMastController : ModObjects.MastControllerChanged);
                    var controller = engine.ResolveUnique(destination);
                    var masts = (scene as SceneCapabilities)?.MastCapability ?? throw new InvalidOperationException(ModObjects.Unavailable);
                    at = masts.RecordForController(controller, at);
                    path = destination.Path + "/" + ModObjects.Path(ModObjects.NameOf(from.Path), FileKey, key);
                    identity = new TargetIdentity(destination.Scene, path, from.Component, identity.Structure);
                }
                var value = new JObject { ["target"] = identity.ToJson() };
                value[ModObjects.SourceMember] = SourceJson(inspectedObject, from, origin, mastSource);
                if (destination != null) value[ModObjects.DestinationControllerMember] = destination.ToJson();
                var drawn = new HashSet<string>(StringComparer.Ordinal);
                var isMarker = ModObjects.IsSceneMarker(identity.Structure);
                object holder;
                try { holder = engine.ResolveUnique(from); } catch (InvalidOperationException) { holder = origin; }
                var parts = ModObjects.Host(scene)?.PartMarkers(holder) ?? Array.Empty<object>();
                if (isMarker || parts.Count != 0) {
                    var file = session.Entries.MarkerIds();
                    var other = engine.OtherMarkerIdClaims(FileKey);
                    string NewId(object source) => NewMarkerId(scene, source, next, drawn, file, other);
                    if (isMarker) value[ReplacementMarkerIds.Member] = NewId(engine.ResolveUnique(from));
                    if (parts.Count != 0) value[ModObjects.PartMarkerIdsMember] = new JArray(parts.Select(NewId).ToArray<object>());
                }
                if (ModObjects.HasCrossingPads(identity.Structure) && parts.Count != 0) {
                    var pads = ModObjects.PadScene(scene) ?? throw new InvalidOperationException(ModObjects.Unavailable);
                    var tracks = Tracks(scene);
                    var locations = new JArray();
                    foreach (var part in parts) {
                        var location = tracks?.TrackAt(pads.PlacedPadPosition(holder, part, at));
                        if (location == null) throw new InvalidOperationException(ModObjects.NoPadTrack);
                        locations.Add(ModificationJson.Location(location));
                    }
                    value[ModObjects.PartTrackLocationsMember] = locations;
                }
                value["placement"] = ModificationJson.Fixed(at);
                bool isPad = identity.Structure == CrossingPadScene.Structure;
                if (isPad || ModObjects.BindsAtPlacement(identity.Structure)) {
                    var track = Tracks(scene)?.TrackAt(at.Position);
                    if (isPad) {
                        if (track == null) throw new InvalidOperationException(ModObjects.NoPadTrack);
                        track = engine.StoredBinding(origin, MarkerBinding.At(track)).Location;
                    }
                    value["relationships"] = new JObject { ["trackMarker"] = track == null ? new JObject { ["detach"] = true }
                        : ModificationJson.Location(track) };
                }
                var destinationKey = Key(destination);
                value["dependsOn"] = destinationKey == null ? new JArray() : new JArray(destinationKey);
                outcome.Target = identity;
                outcome.ResolvedTarget = Establish(key, identity, value);
                session.History.RecordStep(name, key, (g, kg) => Replay(name, key, identity, null, g, kg));
                outcome.Applied = true;
            } catch (Exception e) { EditFailures.Record(outcome, e); }
            if (outcome.Applied || outcome.Failure == FailureKind.IncompleteCleanup) session.NotifyModObjectsChanged();
            return outcome;
        }

        static ITrackPoseScene Tracks(SceneTargetHandler scene) => scene as ITrackPoseScene ?? (scene as SceneCapabilities)?.Tracks;

        static string NewMarkerId(
            SceneTargetHandler scene, object source, Func<int, int> next, HashSet<string> drawn, HashSet<string> file,
            IReadOnlyDictionary<string, List<PatchSource>> other) {
            if (!scene.SupportsMarkerId) throw new RefusalException(RefusalCode.Replacement, ReplacementMarkerIds.NotSupported);
            var id = ReplacementMarkerIds.Generate(next ?? MarkerIdRandom.Next, candidate => drawn.Contains(candidate)
                ? ReplacementMarkerIds.Shared(candidate)
                : MarkerIdClaims.Refusal(candidate, file, other) ?? scene.NewMarkerIdRefusal(source, candidate), out var reason);
            if (id == null) throw new InvalidOperationException(reason);
            drawn.Add(id);
            return id;
        }

        JObject SourceJson(TargetIdentity inspectedObject, TargetIdentity from, object origin, Modification mastSource) {
            var key = Key(inspectedObject);
            if (key != null && File.Modifications[key]?[ModObjects.SourceMember] is JObject written) return (JObject)written.DeepClone();
            var json = from.ToJson();
            var build = mastSource == null ? ModObjects.Host(session.Scene)?.BuildOf(origin) : mastSource.SourceBuild;
            if (!String.IsNullOrEmpty(build)) json[ModObjects.BuildMember] = build;
            return json;
        }

        object Establish(string key, TargetIdentity identity, JObject value) {
            session.Entries.CheckMarkerIdDeclarations(null, value);
            session.Document.Replace(key, value);
            object built = null;
            try {
                var parsed = ModificationParser.Parse(value, session.ScenePatchFileKey, key);
                built = session.Engine.Builder.Build(parsed, session.ScenePatchFileKey);
                var resolved = session.Engine.ResolveUnique(identity);
                if (!ReferenceEquals(resolved, built)) throw new InvalidOperationException(ModObjects.Taken);
                session.Scene.Preflight(resolved);
                session.Engine.Underlying(resolved);
                var desired = session.Engine.Desired(session.Document.Modifications, resolved, session.ScenePatchFileKey);
                session.Engine.CheckRelationships(resolved, parsed.State);
                session.Commits.ApplyAndVerify(resolved, desired);
                session.NotAppliedEntries.Reapplied(key);
                return resolved;
            } catch (Exception failure) {
                session.Document.Replace(key, null);
                if (built != null && session.Engine.BuiltObjects.CleanupFailed(FileKey, key, built, failure) is AttemptFailure incomplete)
                    throw incomplete;
                throw;
            }
        }

        internal Outcome Remove(TargetIdentity target, string key, InspectedTarget inspected) {
            const string name = "Remove mod object";
            var outcome = new Outcome();
            try {
                if (session.Blocked != null) throw new InvalidOperationException(session.Blocked);
                var identity = ModificationParser.Parse((JObject)File.Modifications[key], FileKey, key).Identity;
                var resolved = session.Resolve(identity);
                if (resolved != null) inspected?.Validate(session.Scene, target, resolved);
                var entries = Withdraw(key, identity);
                session.History.RecordStep(name, key, (g, kg) => Replay(name, key, identity, entries, g, kg));
                outcome.Applied = true;
                session.NotifyModObjectsChanged();
            } catch (Exception e) { EditFailures.Record(outcome, e); }
            return outcome;
        }

        internal List<string> ChildKeys(string key, string path) {
            var below = path + "/";
            var mark = ModObjects.MarkOf(path);
            return File.Modifications.Properties()
                .Where(p => p.Name != key && TargetPath(p.Value) is string inside
                    && inside.StartsWith(below, StringComparison.Ordinal) && ModObjects.MarkOf(inside) == mark)
                .Select(p => p.Name)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToList();
        }

        static string TargetPath(JToken item) {
            var path = item is JObject entry && entry["target"] is JObject target ? target["path"] : null;
            return path?.Type == JTokenType.String ? (string)path : null;
        }

        internal List<KeyValuePair<string, JObject>> Withdraw(string key, TargetIdentity identity) {
            var inside = ChildKeys(key, identity.Path);
            // A modification elsewhere that names it in dependsOn would stop taking effect.
            session.Dependencies.CheckBeforeRemoval(key, inside);
            var resolved = session.Resolve(identity);
            if (resolved != null) session.Engine.BuiltObjects.Remove(session.ScenePatchFileKey, key, resolved);
            var entries = new List<KeyValuePair<string, JObject>>();
            foreach (var slot in new[] { key }.Concat(inside)) {
                entries.Add(new KeyValuePair<string, JObject>(slot, (JObject)session.Document.Modifications[slot]));
                session.Document.Replace(slot, null);
                session.NotAppliedEntries.Forget(slot);
            }
            return entries;
        }

        void Reinstate(string key, TargetIdentity identity, List<KeyValuePair<string, JObject>> entries) {
            Establish(key, identity, entries[0].Value);
            foreach (var entry in entries.Skip(1)) {
                try {
                    var target = TargetIdentity.Parse(entry.Value["target"] as JObject);
                    session.Commits.Commit(target, session.Engine.ResolveUnique(target), null, entry.Key, null, entry.Value);
                } catch (Exception e) {
                    session.Document.Replace(entry.Key, entry.Value);
                    var reason = PatcherLog.Reason(e);
                    session.NotAppliedEntries.Refuse(entry.Key, entry.Value, reason);
                    session.NotifyHistory($"Modification {entry.Key} is back in the scene patch file but is not applied: {reason}.");
                }
            }
        }

        // Undo and Redo of placing or removing a mod object. entries holds what the step puts back; null removes the
        // mod object. Runs inside native Undo or Redo and must not throw.
        internal void Replay(
            string name, string key, TargetIdentity identity, List<KeyValuePair<string, JObject>> entries, int generation,
            int keyGeneration) {
            if (generation != session.VersionRecovery.VersionGeneration || keyGeneration != session.Imports.KeyGeneration(key)) {
                session.History.Register(() => Replay(name, key, identity, entries, generation, keyGeneration), name);
                session.NotifyHistory("This Undo or Redo step has no effect because you discarded the edit.");
                return;
            }
            List<KeyValuePair<string, JObject>> inverse;
            try {
                if (entries == null) inverse = Withdraw(key, identity);
                else { Reinstate(key, identity, entries); inverse = null; }
                session.NotifyModObjectsChanged();
            } catch (Exception e) {
                inverse = entries;
                session.Uncertain = true;
                session.IncompleteOperation = name + " couldn't be reversed or reapplied: " + PatcherLog.Reason(e)
                    + ". The scene patch file keeps the state shown. " + WindowGuidance.SaveStillAvailable;
                if (e is AttemptFailure attempt && attempt.Kind == FailureKind.IncompleteCleanup) {
                    session.IncompleteOperation += " " + WindowGuidance.ReloadMapEditor;
                    session.NotifyModObjectsChanged();
                }
            }
            session.History.Register(() => Replay(name, key, identity, inverse, generation, keyGeneration), name);
        }

        internal JObject WithDependency(JObject value, TargetIdentity target) {
            if (value == null || target == null) return value;
            var root = ModObjects.RootOf(target.Path);
            if (root == null || root == target.Path) return value;
            var owner = File.Modifications.Properties().FirstOrDefault(p => p.Value is JObject item && item[ModObjects.SourceMember] != null
                && TargetPath(item) is string made && ModObjects.SamePath(made, root)
                && item["target"]["scene"]?.Type == JTokenType.String && (string)item["target"]["scene"] == target.Scene)?.Name;
            if (owner == null) return value;
            return ModificationDependencies.Update(value, new[] { owner });
        }
    }
}
