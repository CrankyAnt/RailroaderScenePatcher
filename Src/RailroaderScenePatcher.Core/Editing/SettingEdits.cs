// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing {
    // The edits that set or clear one setting of an object: its track binding, pad length, construction segments,
    // bell sound, activity and teleport name, and the removal of its whole modification.
    internal sealed class SettingEdits {
        readonly PatchEditingSession session;
        readonly PatchEngine engine;
        readonly SceneTargetHandler scene;

        internal SettingEdits(PatchEditingSession session) {
            this.session = session;
            engine = session.Engine;
            scene = session.Scene;
        }

        EditSteps Steps => session.Steps;

        // A null binding clears the track binding this mod sets.
        internal Outcome Bind(TargetIdentity target, MarkerBinding binding, InspectedTarget inspected = null) {
            var stored = StoredBinding(target, binding);
            var name = stored == null ? "Clear track binding" : "Edit track binding";
            return Steps.Change(name, target, inspected, existing => {
                var missing = "This mod doesn't set a track binding for this object";
                return ModificationJson.SetRelationship(target, existing, "trackMarker", BindingJson(stored), missing);
            }, prefix: "bind-");
        }

        static JObject BindingJson(MarkerBinding binding) {
            if (binding == null) return null;
            return binding.IsDetached ? ModificationJson.Detach() : ModificationJson.Location(binding.Location);
        }

        // A crossing pad records a binding at end "b" of a segment in the form the engine stores for it.
        MarkerBinding StoredBinding(TargetIdentity target, MarkerBinding binding) {
            if (binding?.Location?.End != "b" || target?.Structure != CrossingPadScene.Structure) return binding;
            try {
                return engine.StoredBinding(engine.ResolveUnique(target), binding);
            } catch (Exception) {
                return binding;
            }
        }

        // A null length clears the length this mod sets.
        internal Outcome SetPadLength(TargetIdentity target, double? length, InspectedTarget inspected = null) {
            var name = length.HasValue ? "Edit pad length" : "Clear pad length";
            return Steps.Change(name, target, inspected, existing => {
                ModificationJson.RequireReadable(existing);
                var value = ModificationJson.CopyWithDependsOn(target, existing);
                if (!length.HasValue) {
                    var removed = value.Remove(CrossingPadScene.LengthMember);
                    if (!removed) throw new InvalidOperationException("This mod doesn't set a length for this pad.");
                    return ModificationJson.IsEmpty(value) ? null : value;
                }
                CrossingPadScene.CheckedLength(length.Value);
                value[CrossingPadScene.LengthMember] = length.Value;
                return value;
            }, prefix: "pad-length-");
        }

        internal bool HasPadLength(TargetIdentity target) {
            var own = session.Entries.Own(engine.ResolveUnique(target));
            return own.Any(item => item[CrossingPadScene.LengthMember] != null);
        }

        // Null IDs without detach clear the construction segments this mod sets.
        internal Outcome SetConstructionSegments(
            TargetIdentity target, IReadOnlyList<string> ids, InspectedTarget inspected, bool detach = false) {
            var clears = ids == null && !detach;
            var name = clears ? "Clear construction segments" : "Edit construction segments";
            return Steps.Change(name, target, inspected, existing => {
                var content = clears ? null : SegmentsJson(ids, detach);
                var missing = "This mod doesn't set construction segments for this object.";
                return ModificationJson.SetRelationship(target, existing, "constructionSegments", content, missing);
            }, prefix: "segments-");
        }

        static JObject SegmentsJson(IReadOnlyList<string> ids, bool detach) {
            if (detach) return ModificationJson.Detach();
            var sorted = ConstructionSegments.Of(ids).Sorted
                .Select(id => (JToken)id)
                .ToArray();
            return new JObject { ["segments"] = new JArray(sorted) };
        }

        internal Outcome SetCrossingBell(TargetIdentity target, string identifier, InspectedTarget inspected = null) {
            return Steps.Change("Set crossing bell sound", target, inspected, existing => {
                var value = ModificationJson.Copy(target, existing);
                if (existing == null) value["dependsOn"] = new JArray();
                var relationships = value["relationships"] as JObject ?? new JObject();
                relationships[CrossingBellChoice.Member] = identifier;
                if (relationships.Parent == null) value["relationships"] = relationships;
                return value;
            }, prefix: "bell-");
        }

        // The bell sound the file records for the crossing; null when it records none.
        internal string RecordedCrossingBell(TargetIdentity target) {
            if (session.Document == null) return null;
            var own = session.Entries.Own(engine.ResolveUnique(target));
            if (own.Count != 1 || !(own[0]["relationships"] is JObject relationships)) return null;
            return ModificationJson.Text(relationships[CrossingBellChoice.Member] as JValue);
        }

        // The sounds a crossing with a bell can get; empty for an object without one.
        internal IReadOnlyList<CrossingBellOption> CrossingBellOptions(TargetIdentity target) {
            var resolved = engine.ResolveUnique(target);
            var hasBell = scene.SupportsCrossingBellChoice && scene.Read(resolved).CrossingBell != null;
            if (!hasBell) return Array.Empty<CrossingBellOption>();
            var fixedOptions = new[] {
                new CrossingBellOption(CrossingBellChoice.None, "None"),
                new CrossingBellOption(CrossingBellChoice.Default, "Default")
            };
            return fixedOptions.Concat(scene.BellOptions(resolved)).ToArray();
        }

        internal Outcome ClearActivity(TargetIdentity target, InspectedTarget inspected = null) {
            return Steps.Change("Clear activity", target, inspected, existing => {
                if (existing?["active"] == null) throw new InvalidOperationException("This mod doesn't set activity for this object");
                ModificationJson.RequireReadable(existing);
                return ModificationJson.Without(existing, "active");
            });
        }

        // A blank name clears the teleport name. Only spawn points that this mod placed take one.
        internal Outcome SetTeleportName(TargetIdentity target, string name, InspectedTarget inspected) {
            name = name?.Trim();
            if (name?.Length == 0) name = null;
            var stepName = name == null ? "Clear teleport name" : "Set teleport name";
            return Steps.Change(stepName, target, inspected, existing => {
                var takesName = existing?[ModObjects.SourceMember] != null && ModObjects.TakesTeleportName(target?.Structure);
                if (!takesName) throw new InvalidPatchDefinitionException(ModObjects.TeleportNameOnlySpawnPoints);
                var problem = ModObjects.TeleportNameProblem(name);
                if (problem != null) throw new InvalidPatchDefinitionException(problem);
                var value = (JObject)existing.DeepClone();
                if (name == null) {
                    value.Remove(ModObjects.TeleportNameMember);
                } else {
                    value[ModObjects.TeleportNameMember] = name;
                }
                return value;
            }, prefix: "teleport-name-");
        }

        internal string TeleportNameOf(TargetIdentity target) {
            var key = session.ModObjectEdits.Key(target);
            if (key == null) return null;
            return ModificationJson.Text(session.Document.Modifications[key]?[ModObjects.TeleportNameMember]);
        }

        // Removes the object's modification; a mod object goes from the scene with it.
        internal Outcome Remove(TargetIdentity target, InspectedTarget inspected = null) {
            var modObject = session.ModObjectEdits.Key(target);
            if (modObject != null) return session.ModObjectEdits.Remove(target, modObject, inspected);
            return Steps.Change("Remove scene modification", target, inspected, existing => {
                if (existing == null) throw new InvalidOperationException("The edited mod has no modification for this object");
                ModificationJson.RequireReadable(existing);
                return null;
            });
        }
    }
}
