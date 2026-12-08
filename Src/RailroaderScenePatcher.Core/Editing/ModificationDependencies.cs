// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Editing {
    // Keeps the dependsOn lists of the edited scene patch file in step with its content: an edit adds the
    // dependencies the edited modification now needs and drops the ones it no longer needs.
    internal sealed class ModificationDependencies {
        readonly PatchEditingSession session;
        readonly PatchEngine engine;
        readonly SceneTargetHandler scene;
        // Markers whose registration an edit rewrote; later edits to them keep depending on the ID changes below.
        readonly HashSet<object> rewrittenRegistrations = new HashSet<object>(ByIdentity.Instance);

        internal ModificationDependencies(PatchEditingSession session) {
            this.session = session;
            engine = session.Engine;
            scene = session.Scene;
        }

        ScenePatchFile File => session.Document;

        // The keys of the modifications that name key in dependsOn, in ordinal order.
        internal List<string> Dependents(string key) {
            return File.Modifications.Properties()
                .Where(property => property.Name != key && Names(property.Value as JObject, key))
                .Select(property => property.Name)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToList();
        }

        static bool Names(JObject item, string key) =>
            item?["dependsOn"] is JArray dependencies && dependencies.Any(d => d.Type == JTokenType.String && (string)d == key);

        // Refuses the removal of a modification that others depend on; exempt names dependents that go with it.
        internal void CheckBeforeRemoval(string key, IEnumerable<string> exempt = null) {
            var dependents = Dependents(key);
            if (exempt != null) {
                dependents = dependents
                    .Except(exempt, StringComparer.Ordinal)
                    .ToList();
            }
            if (dependents.Count == 0) return;
            var one = dependents.Count == 1;
            var names = one ? "names" : "name";
            var guidance = one ? WindowGuidance.ChangeDependentFirst : WindowGuidance.ChangeDependentsFirst;
            throw new InvalidOperationException(
                $"Modification {key} can't be removed because {String.Join(", ", dependents)} {names} it in dependsOn. {guidance}"
                + " Nothing was changed");
        }

        // The modification with dependsOn changed by the given keys; the same object when nothing changes.
        internal static JObject Update(JObject value, IEnumerable<string> add, IEnumerable<string> remove = null) {
            var current = StringDependencies(value["dependsOn"] as JArray).ToList();
            var removed = new HashSet<string>(remove ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
            var wanted = current
                .Where(dependency => !removed.Contains(dependency))
                .Concat(add ?? Enumerable.Empty<string>())
                .Distinct(StringComparer.Ordinal)
                .OrderBy(dependency => dependency, StringComparer.Ordinal)
                .ToList();
            var sortedCurrent = current
                .Distinct(StringComparer.Ordinal)
                .OrderBy(dependency => dependency, StringComparer.Ordinal);
            if (wanted.SequenceEqual(sortedCurrent)) return value;
            var result = (JObject)value.DeepClone();
            result["dependsOn"] = new JArray(wanted.Cast<object>().ToArray());
            return result;
        }

        static IEnumerable<string> StringDependencies(JArray dependencies) {
            if (dependencies == null) return Enumerable.Empty<string>();
            return dependencies
                .Where(dependency => dependency.Type == JTokenType.String)
                .Select(dependency => (string)dependency);
        }

        // A modification that changes a marker's registration but leaves its ID alone depends on every modification
        // that gives a replacement ID to another marker with the same ID. One that sets its own ID drops them.
        internal JObject WithIdDependencies(JObject value, object resolved, JObject existing) {
            if (value == null || !scene.SupportsMarkerId) return value;
            ObjectState state;
            try {
                state = ModificationParser.Parse(value).State;
            } catch (InvalidOperationException) {
                return value;
            }
            var changesRegistration = state.Active.HasValue || state.Marker != null || state.Placement?.Following != null;
            // Remembered for later edits of this marker, even when this edit is refused afterwards.
            if (!changesRegistration && scene.RewritesRegistration(resolved, state)) rewrittenRegistrations.Add(resolved);
            var needsThem = state.MarkerId == null && (changesRegistration || rewrittenRegistrations.Contains(resolved));
            var underlying = engine.Underlying(resolved)?.MarkerId;
            if (underlying == null) return value;
            var idChanges = ReplacementsOfSameId(resolved, underlying, existing);
            return needsThem ? Update(value, idChanges) : Update(value, null, idChanges);
        }

        // The keys of the other modifications that set a replacement ID on another marker with this underlying ID.
        List<string> ReplacementsOfSameId(object resolved, string underlying, JObject existing) {
            var keys = new List<string>();
            foreach (var item in File.Items) {
                if (ReferenceEquals(item, existing) || item[ReplacementMarkerIds.Member] == null) continue;
                try {
                    var other = engine.ResolveUnique(TargetIdentity.Parse(item["target"] as JObject));
                    var sameId = !ReferenceEquals(other, resolved) && engine.Underlying(other)?.MarkerId == underlying;
                    if (sameId) keys.Add(ScenePatchFile.Key(item));
                } catch (InvalidOperationException) {
                    // A modification whose target doesn't resolve changes no marker.
                }
            }
            return keys;
        }

        // A fixed marker placement is recorded in the frame of its group, so it depends on a placement of that group.
        internal JObject WithMarkerGroupDependency(JObject value, object target, JObject existing) {
            if (value == null) return value;
            var fixedNow = ModificationJson.HasFixedPlacement(value);
            if (!fixedNow && !ModificationJson.HasFixedPlacement(existing)) return value;
            var group = scene.MarkerGroup(target);
            if (group == null) return value;
            var key = ScenePatchFile.Key(existing);
            foreach (var entry in session.Entries.Own(group).Where(item => item["placement"] != null)) {
                var groupKey = ScenePatchFile.Key(entry);
                var groupDependsOnMarker = key != null && OrdersAfter(groupKey, key);
                if (!groupDependsOnMarker) value = WithDependency(value, groupKey, fixedNow);
            }
            return value;
        }

        // The markers whose dependsOn changes when a group gains or loses its placement, each with its new content.
        // Worked out before the edit, so a failure leaves them untouched.
        internal IReadOnlyList<(string Key, JObject Value)> MarkerGroupDependents(
            TargetIdentity identity, object group, string key, JObject current, JObject value) {
            var changed = new List<(string, JObject)>();
            var placed = value?["placement"] != null;
            var wasPlaced = current?["placement"] != null;
            if (identity.Structure != SceneObjects.Structure || placed == wasPlaced) return changed;
            foreach (var item in File.Items.Where(ModificationJson.HasFixedPlacement)) {
                var markerKey = ScenePatchFile.Key(item);
                if (markerKey == key) continue;
                if (placed && GroupOrdersAfter(value, markerKey)) continue;
                var marker = ResolvedTargetOf(item);
                if (marker == null || !ReferenceEquals(scene.MarkerGroup(marker), group)) continue;
                var next = WithDependency(item, key, placed);
                if (!ReferenceEquals(next, item)) changed.Add((markerKey, next));
            }
            return changed;
        }

        // True when the group's modification already depends on the marker's, so the marker can't depend on the group.
        bool GroupOrdersAfter(JObject group, string markerKey) =>
            StringDependencies(group["dependsOn"] as JArray).Any(dependency => OrdersAfter(dependency, markerKey));

        // The object a modification targets; null when the target doesn't resolve.
        object ResolvedTargetOf(JObject item) {
            try {
                return engine.ResolveUnique(ModificationParser.Parse(item).Identity);
            } catch (InvalidOperationException) {
                return null;
            }
        }

        // True when key depends on prerequisite, directly or through other modifications.
        bool OrdersAfter(string key, string prerequisite) {
            var pending = new Stack<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            pending.Push(key);
            while (pending.Count != 0) {
                var next = pending.Pop();
                if (next == prerequisite) return true;
                if (!seen.Add(next)) continue;
                var dependencies = (File.Modifications[next] as JObject)?["dependsOn"] as JArray;
                foreach (var dependency in StringDependencies(dependencies)) {
                    pending.Push(dependency);
                }
            }
            return false;
        }

        // The modification with key added to or dropped from dependsOn; the same object when nothing changes.
        static JObject WithDependency(JObject item, string key, bool required) {
            if (!(item["dependsOn"] is JArray list) || list.Any(d => d.Type != JTokenType.String)) return item;
            var dependencies = list.Values<string>();
            var present = dependencies.Contains(key, StringComparer.Ordinal);
            if (present == required) return item;
            var changed = (JObject)item.DeepClone();
            changed["dependsOn"] = required
                ? new JArray(dependencies.Append(key).OrderBy(d => d, StringComparer.Ordinal))
                : new JArray(dependencies.Where(d => d != key));
            return changed;
        }
    }
}
