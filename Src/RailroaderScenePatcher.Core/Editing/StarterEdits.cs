// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing {
    // The edits to a starter placement marker: its track location and its wreck setting.
    internal sealed class StarterEdits {
        readonly PatchEditingSession session;
        readonly PatchEngine engine;
        readonly SceneTargetHandler scene;

        internal StarterEdits(PatchEditingSession session) {
            this.session = session;
            engine = session.Engine;
            scene = session.Scene;
        }

        internal Outcome Place(TargetIdentity target, TrackLocation location, InspectedTarget inspected = null) {
            return Change("Place starter marker", target, inspected, existing => {
                if (location == null) throw new InvalidOperationException("Select a location on the track.");
                return WithField(target, existing, "track", ModificationJson.Location(location));
            });
        }

        internal Outcome SetWreck(TargetIdentity target, bool wreck, InspectedTarget inspected = null) =>
            Change("Set starter wreck", target, inspected, existing => WithField(target, existing, "wreck", wreck));

        Outcome Change(string name, TargetIdentity target, InspectedTarget inspected, Func<JObject, JObject> next) =>
            session.Steps.Change(name, target, inspected, next, null, "starter-");

        internal Outcome ClearTrack(TargetIdentity target, InspectedTarget inspected = null) {
            return session.Steps.Change("Clear starter track location", target, inspected, existing => {
                if (existing?["starterPlacement"]?["track"] == null) {
                    throw new InvalidOperationException("This mod doesn't set a track location for this marker");
                }
                ModificationParser.Parse(existing);
                var rest = (JObject)existing.DeepClone();
                var starter = (JObject)rest["starterPlacement"];
                starter.Remove("track");
                var setsSomething = starter.Properties().Any(p => p.Name != "setup");
                if (!setsSomething) rest.Remove("starterPlacement");
                return ModificationJson.IsEmpty(rest) ? null : rest;
            });
        }

        // Every starter placement names the setup it belongs to, next to the fields this mod sets.
        JObject WithField(TargetIdentity target, JObject existing, string field, JToken content) {
            if (existing != null) ModificationParser.Parse(existing);
            var setup = Setup(target);
            var value = ModificationJson.CopyWithDependsOn(target, existing);
            var starter = value["starterPlacement"] as JObject ?? new JObject();
            starter["setup"] = setup;
            starter[field] = content;
            if (starter.Parent == null) value["starterPlacement"] = starter;
            return value;
        }

        // The setup of the starter placement marker. An object without one fails the starter check with that check's reason.
        string Setup(TargetIdentity target) {
            var setup = scene.Read(engine.ResolveUnique(target)).Starter?.Setup;
            if (setup != null) return setup;
            var anySetup = new ObjectState(null, null, null, null, new StarterSetting("", null));
            engine.CheckRelationships(engine.ResolveUnique(target), anySetup);
            throw new InvalidOperationException(StarterPlacements.NoReader);
        }

        internal bool? Wreck(TargetIdentity target) {
            try {
                return scene.Read(engine.ResolveUnique(target)).Starter?.Wreck;
            } catch (Exception) {
                return null;
            }
        }

        // The car cut of the marker at the location; a null location takes the marker's current track location.
        internal IReadOnlyList<double[]> Cut(TargetIdentity target, TrackLocation location) {
            try {
                var resolved = engine.ResolveUnique(target);
                var at = location ?? scene.Read(resolved).Starter?.Track?.Location;
                return scene.StarterCut(resolved, at);
            } catch (Exception) {
                return Array.Empty<double[]>();
            }
        }
    }
}
