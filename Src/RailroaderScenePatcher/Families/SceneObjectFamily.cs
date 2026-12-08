// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RollingStock.Controls;
using Scenery;
using TMPro;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    // Registration and inventory observation for SceneObject (top scene objects) and ChildObject (parts).
    internal sealed class SceneObjectFamily : ModFamily {
        const string GroupCullingDependency = "The group's culling and its parts' colliders move with the group.";
        const string PileDependency = "Moving the pile rebuilds its logs and collider at the new position.";
        const string LogPondDependency = "Moving the log pond updates where it lays out its logs.";

        readonly bool isTop;

        SceneObjectFamily(bool isTop) { this.isTop = isTop; }
        internal static SceneObjectFamily Top() => new SceneObjectFamily(isTop: true);
        internal static SceneObjectFamily Child() => new SceneObjectFamily(isTop: false);

        public override FamilyId FamilyId => isTop ? FamilyId.SceneObject : FamilyId.ChildObject;
        protected override string UnavailableLogKey => "groups and parts";
        public override bool MovesGroundMasks => true;
        public override bool IsTopSceneObject => isTop;
        public override bool IsChildPart => !isTop;
        public override bool UsesGroupEnabled => true;
        public override bool UsesCulledActivity => true;

        public override SceneTargetHandler CreateHandler(FamilyRegistrationContext context) =>
            isTop ? CreateTopHandler(context) : CreatePartHandler(context);

        static SceneTargetHandler CreatePartHandler(FamilyRegistrationContext context) {
            if (context.GroupWorld == null) {
                var reason = context.UnavailableReason(SceneObjects.Structure) ?? "groups are unavailable";
                throw new InvalidOperationException(reason);
            }
            return new ChildObjects(context.GroupWorld, context.GroupHolds, masks: context.GroundMasks);
        }

        static SceneTargetHandler CreateTopHandler(FamilyRegistrationContext context) {
            var groupWorld = new GroupWorld(context.TrackPlaced);
            context.GroupWorld = groupWorld;
            var holds = new PartHolds();
            context.GroupHolds = holds;
            var handler = new SceneObjects(groupWorld, Capability.Unchecked, holds, context.GroundMasks, context.TrackPlaced);
            context.SceneObjects = handler;
            context.MarkerScene?.UseGroups(groupWorld, holds);
            return handler;
        }

        public override void Observe(Component target, FamilyObservationContext context, FamilyObservationDetails details) {
            var go = target.gameObject;
            ObserveHierarchy(go, context, details);
            if (isTop) ObserveTop(go, context, details);
            else ObservePart(go, context, details);
        }

        void ObservePart(GameObject go, FamilyObservationContext context, FamilyObservationDetails details) {
            Refusal partRefusal = null;
            context.Read(() => partRefusal = GroupRefusals.ForPart(go, context.GroupRefusal));
            details.Refusal = partRefusal;
            details.Structure = partRefusal == null ? Structure : null;
            details.Operations = partRefusal == null ? CommandBand.PartOperations : CommandBand.NotEditable(partRefusal.Detail);
        }

        void ObserveTop(GameObject go, FamilyObservationContext context, FamilyObservationDetails details) {
            Refusal groupRefusal = null;
            SceneObjectVerdict verdict = null;
            context.Read(() => {
                verdict = SceneVerdicts.VerdictOf(go);
                groupRefusal = context.GroupRefusal != null ? context.GroupRefusal(go) : GroupRefusals.ForGroup(go);
            });
            var crossbuck = verdict?.Crossbuck == true;
            details.InspectionOnly = CommandBand.GroupInspectionOnlyRefusal(verdict, context.Family);
            details.Refusal = groupRefusal;
            var editable = details.InspectionOnly == null && groupRefusal == null;
            details.Structure = editable ? Structure : null;
            details.Operations = TopOperations(details.InspectionOnly, groupRefusal, crossbuck);
            details.Category = verdict?.Category;
            details.Kind = verdict?.Kind;
            details.Bridge = verdict != null ? verdict.Bridge : BridgeKind.None;
            details.HoldsTrackMarkers = verdict?.HoldsTrackMarkers == true;
            details.Crossbuck = crossbuck;
            if (crossbuck) context.Read(() => ObserveCrossbuck(go, verdict, details));
        }

        static string TopOperations(Refusal inspectionOnly, Refusal groupRefusal, bool crossbuck) {
            if (inspectionOnly != null) return inspectionOnly.Detail;
            if (groupRefusal != null) return CommandBand.NotEditable(groupRefusal.Detail);
            return crossbuck ? CommandBand.CrossbuckOperations : CommandBand.GroupOperations;
        }

        static void ObserveCrossbuck(GameObject go, SceneObjectVerdict verdict, FamilyObservationDetails details) {
            details.PadMarkerId = SceneVerdicts.TargetPadMarkerId(go);
            var sharedNames = SceneVerdicts.SharedCrossingNames();
            details.DisplayName = CrossbuckIdentity.CrossbuckName(verdict.Path, details.PadMarkerId, sharedNames);
        }

        void ObserveHierarchy(GameObject go, FamilyObservationContext context, FamilyObservationDetails details) {
            details.Dependencies.Add(isTop ? GroupCullingDependency : PartCullingMessages.PartCullingDependency);
            var found = StorageComponents.Of(context.Components, go);
            if (!isTop && found.OwnPile) context.Read(() => ObservePile(go, details));
            if (!found.OwnPile && found.PondCount != 0) context.Read(() => ObserveLogPonds(go, found, details));
            if (found.LakeSurface) {
                var batched = GroupRefusals.BatchedLake(go) != null;
                details.Dependencies.Add(CommandBand.LakeSurfaceDependency(batched));
            }
            if (!found.OwnPile && found.PileCount != 0) details.Bindings.Add(CommandBand.PilesBinding(found.PileCount));
            context.Read(() => ObserveConstruction(go, details));
            context.Read(() => InteractiveBindings.Collect(go, TopObject(go), details.Bindings, details.Dependencies));
        }

        GameObject TopObject(GameObject go) => isTop ? go : SceneVerdicts.TopObjectOf(go);

        static void ObservePile(GameObject go, FamilyObservationDetails details) {
            var storage = BulkSceneryStorage.Of(go);
            if (storage == null) return;
            details.Bindings.Add(storage.Binding);
            details.StorageName = storage.Name;
            details.Dependencies.Add(PileDependency);
        }

        static void ObserveLogPonds(GameObject go, StorageComponents found, FamilyObservationDetails details) {
            var pond = found.FirstPond.gameObject;
            var self = pond == go;
            var storage = BulkSceneryStorage.Of(pond);
            details.StorageName = storage?.Name;
            var below = self ? 0 : found.PondCount;
            details.Bindings.AddRange(CommandBand.LogPondBindings(self, below, storage?.Binding));
            if (self) details.Dependencies.Add(LogPondDependency);
        }

        static void ObserveConstruction(GameObject go, FamilyObservationDetails details) {
            var ids = GameSwitches.ConstructionSegmentsOf(go);
            if (ids == null) return;
            details.Dependencies.Add(CommandBand.ConstructionDependency);
            details.ConstructionIds = ids;
        }

        // The storage piles, log ponds and lake surfaces among the components at and below the observed object.
        sealed class StorageComponents {
            internal bool OwnPile;
            internal int PileCount;
            internal Component FirstPond;
            internal int PondCount;
            internal bool LakeSurface;

            internal static StorageComponents Of(Component[] components, GameObject go) {
                var found = new StorageComponents();
                for (var i = 0; i < components.Length; i++) {
                    var component = components[i];
                    if (component == null) continue;
                    var type = component.GetType();
                    if (type == typeof(Pile)) {
                        found.PileCount++;
                        if (component.gameObject == go) found.OwnPile = true;
                    } else if (type == typeof(LogPond)) {
                        if (found.FirstPond == null) found.FirstPond = component;
                        found.PondCount++;
                    } else if (!found.LakeSurface && type.FullName == SceneObjectRules.LakeSurface) {
                        found.LakeSurface = true;
                    }
                }
                return found;
            }
        }

        // The pickable toggles, key-value objects and name texts a group or part holds, as inspector bindings.
        static class InteractiveBindings {
            const string ToggleDependency =
                "The game uses this toggle's collider to detect clicks. It reads the toggle's setting from the key-value object above it.";

            // Reads them only below a top scene object that holds toggles; root is that top scene object.
            internal static void Collect(GameObject go, GameObject root, List<string> bindings, List<string> dependencies) {
                if (!SceneVerdicts.HoldsToggles(root)) return;
                var owned = new List<GameObject>();
                Own(go.transform, owned);
                var toggles = 0;
                var holders = 0;
                foreach (var at in owned) {
                    var counted = AddOwnBindings(at, bindings);
                    toggles += counted.Toggles;
                    holders += counted.Holders;
                }
                if (toggles != 0) dependencies.Add(ToggleDependency);
                var saved = go.GetComponentsInChildren<Component>(true)
                    .Where(c => c != null && (c.gameObject.hideFlags & HideFlags.DontSave) == 0)
                    .Select(c => c.GetType().FullName)
                    .ToArray();
                var holdersBelow = saved.Count(type => type == CommandBand.KeyValueObject) - holders;
                if (holdersBelow > 0) bindings.Add(CommandBand.KeyObjectsBelowBinding(holdersBelow));
                var togglesBelow = saved.Count(type => type == CommandBand.PickableToggle) - toggles;
                if (togglesBelow > 0) bindings.Add(CommandBand.TogglesBelowBinding(togglesBelow));
            }

            // The saved objects at and below t that no part below it owns.
            static void Own(Transform t, List<GameObject> owned) {
                if ((t.gameObject.hideFlags & HideFlags.DontSave) != 0) return;
                owned.Add(t.gameObject);
                foreach (Transform child in t) {
                    if (!SceneVerdicts.IsPart(child.gameObject)) Own(child, owned);
                }
            }

            static (int Toggles, int Holders) AddOwnBindings(GameObject at, List<string> bindings) {
                var components = at.GetComponents<Component>()
                    .Where(c => c != null)
                    .ToArray();
                var types = components
                    .Select(c => c.GetType().FullName)
                    .ToArray();
                var toggles = 0;
                var holders = 0;
                foreach (var toggle in components.OfType<KeyValuePickableToggle>()) {
                    bindings.Add(CommandBand.ToggleBinding(CommandBand.ToggleKind(types), toggle.key));
                    toggles++;
                }
                if (types.Contains(CommandBand.KeyValueObject)) {
                    var keyObject = components.OfType<GlobalKeyValueObject>().FirstOrDefault();
                    bindings.Add(CommandBand.KeyObjectBinding(keyObject?.globalObjectId));
                    holders++;
                }
                foreach (var text in components.OfType<TextMeshPro>()) {
                    if (!String.IsNullOrWhiteSpace(text.text)) bindings.Add(CommandBand.NameTextBinding(OneLine(text.text)));
                }
                return (toggles, holders);
            }

            static string OneLine(string text) {
                var lines = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                return String.Join(" ", lines).Trim();
            }
        }
    }
}
