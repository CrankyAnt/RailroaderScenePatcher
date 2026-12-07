// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Model.Ops.Definition;
using Model.Ops;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using RollingStock.Controls;
using Scenery;
using TMPro;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    // Registration and inventory observation for SceneObject (top scene objects) and ChildObject (parts).
    internal sealed class SceneObjectFamily : ModFamily {
        const string Pile = SceneObjectRules.StoragePile, LogPond = SceneObjectRules.LogPond, LakeSurface = SceneObjectRules.LakeSurface;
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

        public override SceneTargetHandler CreateHandler(FamilyRegistrationContext context) {
            if (!isTop) {
                if (context.GroupWorld == null) throw new InvalidOperationException(context.UnavailableReason(SceneObjects.Structure) ?? "groups are unavailable");
                return new ChildObjects(context.GroupWorld, context.GroupHolds, masks: context.GroundMasks);
            }
            var groupWorld = context.GroupWorld = new GroupWorld(context.TrackPlaced);
            var holds = context.GroupHolds = new PartHolds();
            var handler = context.SceneObjects = new SceneObjects(groupWorld, Capability.Unchecked, holds, context.GroundMasks, context.TrackPlaced);
            context.MarkerScene?.UseGroups(groupWorld, holds);
            return handler;
        }

        public override void Observe(Component target, FamilyObservationContext context, FamilyObservationDetails details) {
            var go = target.gameObject;
            ObserveHierarchy(go, context, details);
            if (!isTop) {
                Refusal partRefusal = null;
                context.Read(() => partRefusal = GroupWorld.PartProblemRefusal(go, context.GroupRefusal));
                details.Refusal = partRefusal;
                details.Structure = partRefusal == null ? Structure : null;
                details.Operations = partRefusal == null ? CommandBand.PartOperations : CommandBand.NotEditable(partRefusal.Detail);
                return;
            }
            Refusal groupRefusal = null; SceneObjectVerdict verdict = null;
            context.Read(() => { verdict = NativeSceneObjects.VerdictOf(go); groupRefusal = context.GroupRefusal != null ? context.GroupRefusal(go) : GroupWorld.ProblemRefusal(go); });
            details.InspectionOnly = CommandBand.GroupInspectionOnlyRefusal(verdict, context.Family);
            details.Refusal = groupRefusal;
            details.Structure = details.InspectionOnly == null && groupRefusal == null ? Structure : null;
            details.Operations = details.InspectionOnly != null ? details.InspectionOnly.Detail
                : groupRefusal == null ? (verdict?.Crossbuck == true ? CommandBand.CrossbuckOperations : CommandBand.GroupOperations)
                : CommandBand.NotEditable(groupRefusal.Detail);
            details.Category = verdict?.Category;
            details.Kind = verdict?.Kind;
            details.Bridge = verdict != null ? verdict.Bridge : BridgeKind.None;
            details.HoldsTrackMarkers = verdict?.HoldsTrackMarkers == true;
            details.Crossbuck = verdict?.Crossbuck == true;
            if (verdict?.Crossbuck == true) context.Read(() => {
                details.PadMarkerId = NativeSceneObjects.TargetPadMarkerId(go);
                details.DisplayName = SceneObjectRules.CrossbuckName(verdict.Path, details.PadMarkerId, NativeSceneObjects.SharedCrossingNames());
            });
        }

        void ObserveHierarchy(GameObject go, FamilyObservationContext context, FamilyObservationDetails details) {
            var components = context.Components;
            details.Dependencies.Add(isTop ? "Culling and colliders of every part follow the group." : SceneObjectRules.PartCullingDependency);
            var hasPile = false;
            var pileCount = 0;
            Component firstPond = null;
            var pondCount = 0;
            var hasLakeSurface = false;
            for (var i = 0; i < components.Length; i++) {
                var component = components[i];
                if (component == null) continue;
                var type = component.GetType();
                if (type == typeof(Pile)) {
                    pileCount++;
                    if (component.gameObject == go) hasPile = true;
                } else if (type == typeof(LogPond)) {
                    if (firstPond == null) firstPond = component;
                    pondCount++;
                } else if (!hasLakeSurface && type.FullName == LakeSurface) {
                    hasLakeSurface = true;
                }
            }
            if (!isTop && hasPile) context.Read(() => {
                var storage = PileStorage(go);
                if (storage != null) { details.Bindings.Add(storage.Item1); details.StorageName = storage.Item2; details.Dependencies.Add("Industry storage display: the pile rebuilds its logs and collider at its current position."); }
            });
            if (!hasPile && pondCount != 0) context.Read(() => {
                var self = firstPond.gameObject == go;
                var storage = PileStorage(firstPond.gameObject);
                details.StorageName = storage?.Item2;
                details.Bindings.AddRange(CommandBand.LogPondBindings(self, self ? 0 : pondCount, storage?.Item1));
                if (self) details.Dependencies.Add("Industry storage display: the log pond lays out its logs at its current position.");
            });
            if (hasLakeSurface)
                details.Dependencies.Add(CommandBand.LakeSurfaceDependency(GroupWorld.BatchedLake(go) != null));
            if (!hasPile && pileCount != 0)
                details.Bindings.Add(CommandBand.PilesBinding(pileCount));
            context.Read(() => {
                var ids = GroupWorld.ConstructionSegmentsOf(go);
                if (ids == null) return;
                details.Dependencies.Add(CommandBand.ConstructionDependency);
                details.ConstructionIds = ids;
            });
            context.Read(() => InteractiveBindings(go, isTop ? go : NativeSceneObjects.TopObjectOf(go), details.Bindings, details.Dependencies));
        }

        static void InteractiveBindings(GameObject go, GameObject root, List<string> bindings, List<string> dependencies) {
            if (!NativeSceneObjects.HoldsToggles(root)) return;
            var owned = new List<GameObject>();
            void Own(Transform t) {
                if ((t.gameObject.hideFlags & HideFlags.DontSave) != 0) return;
                owned.Add(t.gameObject);
                foreach (Transform child in t) if (!NativeSceneObjects.IsPart(child.gameObject)) Own(child);
            }
            Own(go.transform);
            int toggles = 0, holders = 0;
            foreach (var at in owned) {
                var components = at.GetComponents<Component>().Where(c => c != null).ToArray();
                var types = components.Select(c => c.GetType().FullName).ToArray();
                foreach (var toggle in components.OfType<KeyValuePickableToggle>()) { bindings.Add(CommandBand.ToggleBinding(CommandBand.ToggleKind(types), toggle.key)); toggles++; }
                if (types.Contains(CommandBand.KeyValueObject)) { bindings.Add(CommandBand.KeyObjectBinding(components.OfType<GlobalKeyValueObject>().FirstOrDefault()?.globalObjectId)); holders++; }
                foreach (var text in components.OfType<TextMeshPro>()) {
                    if (!String.IsNullOrWhiteSpace(text.text)) bindings.Add(CommandBand.NameTextBinding(String.Join(" ", text.text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)).Trim()));
                }
            }
            if (toggles != 0) dependencies.Add("Pickable toggle: clicks reach it through its collider at its current position. The game reads its state by key from the key-value object above it.");
            var saved = go.GetComponentsInChildren<Component>(true).Where(c => c != null && (c.gameObject.hideFlags & HideFlags.DontSave) == 0).Select(c => c.GetType().FullName).ToArray();
            var holdersBelow = saved.Count(type => type == CommandBand.KeyValueObject) - holders;
            if (holdersBelow > 0) bindings.Add(CommandBand.KeyObjectsBelowBinding(holdersBelow));
            var below = saved.Count(type => type == CommandBand.PickableToggle) - toggles;
            if (below > 0) bindings.Add(CommandBand.TogglesBelowBinding(below));
        }

        // Cached once per discovery so each Pile/LogPond does not re-scan all BulkIndustryStorageSynchronizers.
        static Dictionary<BulkScenery, Tuple<string, string>> storageByScenery;
        internal static void InvalidateStorage() { storageByScenery = null; }

        static Tuple<string, string> PileStorage(GameObject pile) {
            var scenery = pile == null ? null : (BulkScenery)pile.GetComponent<Pile>() ?? pile.GetComponent<LogPond>();
            if (scenery == null) return null;
            if (storageByScenery == null) {
                var map = new Dictionary<BulkScenery, Tuple<string, string>>();
                foreach (var storage in Resources.FindObjectsOfTypeAll<BulkIndustryStorageSynchronizer>().Where(c => c != null && SceneHierarchy.Loaded(c)).OrderBy(c => c.GetInstanceID())) {
                    if (!SceneryAccess.TryStorageSync(storage, out var filled, out var componentId, out var loadId) || filled == null) continue;
                    Tuple<string, string> info = null;
                    foreach (var item in filled) {
                        if (!(item is BulkScenery bulk) || bulk == null || map.ContainsKey(bulk)) continue;
                        if (info == null) {
                            string industry = null, load = null;
                            try {
                                var ops = OpsController.Shared; var dot = componentId?.IndexOf('.') ?? -1;
                                var found = ops == null || dot <= 0 ? null : ops.IndustryForId(componentId.Substring(0, dot));
                                industry = found == null ? null : found.name;
                            } catch (Exception e) { PatcherLog.Debug("The industry of storage " + componentId + " couldn't be read: " + PatcherLog.Reason(e, useBaseException: true)); }
                            try { var known = CarLoadLibrary.GetLoad(loadId); load = known?.description; }
                            catch (Exception e) { PatcherLog.Debug("The load " + loadId + " of storage " + componentId + " couldn't be read: " + PatcherLog.Reason(e, useBaseException: true)); }
                            info = Tuple.Create(CommandBand.StorageBinding(componentId, loadId), CommandBand.StorageName(industry, load, componentId, loadId));
                        }
                        map[bulk] = info;
                    }
                }
                storageByScenery = map;
            }
            return storageByScenery.TryGetValue(scenery, out var result) ? result : null;
        }
    }
}
