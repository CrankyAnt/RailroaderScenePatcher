// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Collections;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System;
using Effects;
using Game.Mow;
using Game.Progression;
using Helpers;
using Model.Definition.Data;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Scene;
using RollingStock;
using Scenery;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Railroader {
    // JIT-isolated access to non-public construction, trestle, progression, night-light, prop, storage, and photo members (ADR 0004).
    internal static class SceneryAccess {
        const BindingFlags Flags = HarmonyHost.AllFlags;

        static readonly bool hasConstructionWrite = MemberCheck.Field<TrackConstructionScenery>("_cachedSegments")
            && MemberCheck.Method<TrackConstructionScenery>("UpdateVisibility");
        static readonly bool hasTrestleInternals = MemberCheck.Field<AutoTrestle.AutoTrestle>("_beamMatrices", typeof(List<Matrix4x4>))
            && MemberCheck.Field<AutoTrestle.AutoTrestle>("_hasGenerated", typeof(bool));
        static readonly bool hasProgressionLists =
            MemberCheck.Field<ProgressionEntityObjectController>("activeOnProgressionEnabled", typeof(List<GameObject>))
            && MemberCheck.Field<ProgressionEntityObjectController>("inactiveOnProgressionEnabled", typeof(List<GameObject>));
        static readonly bool hasNightLightMultiplier = MemberCheck.Field<NightLightController>("_lightIntensityMultiplier", typeof(float));
        static readonly bool hasStorageSyncFields = MemberCheck.Field<BulkIndustryStorageSynchronizer>("bulkScenery", typeof(BulkScenery[]))
            && MemberCheck.Field<BulkIndustryStorageSynchronizer>("industryComponentId", typeof(string))
            && MemberCheck.Field<BulkIndustryStorageSynchronizer>("loadId", typeof(string));
        static readonly bool hasPhotoMarker = MemberCheck.Field<BuilderPhotoController>("marker", typeof(TrackMarker));
        static readonly bool hasPropModel = MemberCheck.Field<PropInstance>("_model", typeof(GameObject));

        static readonly Tuple<Type, FieldInfo>[] drivenFields = AnimatedTransforms.DrivenFields
            .Select(d => {
                var type = ResolveComponentType(d.Component);
                return Tuple.Create(type, type?.GetField(d.Field, Flags));
            })
            .Where(d => d.Item1 != null && d.Item2 != null && typeof(Component).IsAssignableFrom(d.Item2.FieldType))
            .ToArray();
        static readonly Type[] animatorTypes = AnimatedTransforms.Animators
            .Select(ResolveComponentType)
            .Where(type => type != null)
            .ToArray();

        internal static bool HasConstructionWrite => hasConstructionWrite;
        internal static bool HasProgressionLists => hasProgressionLists;
        internal static void RequireTrestleMembers() =>
            MemberCheck.Require(hasTrestleInternals, typeof(AutoTrestle.AutoTrestle), "_beamMatrices/_hasGenerated");

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void ResetAndRefreshConstruction(TrackConstructionScenery controller, bool refreshVisibility) {
            controller._cachedSegments = null;
            if (refreshVisibility) controller.UpdateVisibility();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool HasGenerated(AutoTrestle.AutoTrestle trestle) => trestle._hasGenerated;
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static List<Matrix4x4> BeamMatrices(AutoTrestle.AutoTrestle trestle) => trestle._beamMatrices;

        internal static List<GameObject> ActiveOnProgressionEnabled(ProgressionEntityObjectController controller) =>
            controller != null && hasProgressionLists ? ReadActiveList(controller) : null;
        internal static List<GameObject> InactiveOnProgressionEnabled(ProgressionEntityObjectController controller) =>
            controller != null && hasProgressionLists ? ReadInactiveList(controller) : null;
        [MethodImpl(MethodImplOptions.NoInlining)]
        static List<GameObject> ReadActiveList(ProgressionEntityObjectController controller) => controller.activeOnProgressionEnabled;
        [MethodImpl(MethodImplOptions.NoInlining)]
        static List<GameObject> ReadInactiveList(ProgressionEntityObjectController controller) => controller.inactiveOnProgressionEnabled;

        // Fallback scan when known progression/feature list fields are missing on an incompatible build.
        internal static bool NamedInAnyListField(IEnumerable<Component> components, GameObject target) {
            foreach (var component in components)
                foreach (var field in component.GetType().GetFields(Flags)) {
                    if (field.FieldType == typeof(string) || !typeof(IEnumerable).IsAssignableFrom(field.FieldType)) continue;
                    try {
                        if (field.GetValue(component) is IEnumerable items
                            && items.Cast<object>().Any(item => ReferenceEquals(item, target))) return true;
                    } catch { }
                }
            return false;
        }

        internal static bool TryLightIntensityMultiplier(NightLightController controller, out float multiplier) {
            if (controller != null && hasNightLightMultiplier) {
                multiplier = ReadLightMultiplier(controller);
                return true;
            }
            multiplier = 0f;
            return false;
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        static float ReadLightMultiplier(NightLightController controller) => controller._lightIntensityMultiplier;

        internal static Type ResolveComponentType(string fullName) {
            if (String.IsNullOrEmpty(fullName)) return null;
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies()) {
                var found = assembly.GetType(fullName, false);
                if (found != null) return found;
            }
            return null;
        }

        internal static void ClearNotCopiedRoleFlags(Component component) {
            if (component == null) return;
            var typeName = component.GetType().FullName;
            foreach (var entry in ModObjects.NotCopied.Where(f => f.Key == typeName)) {
                var info = component.GetType().GetField(entry.Value, Flags);
                if (info != null && info.FieldType == typeof(bool)) info.SetValue(component, false);
                else throw new MissingFieldException(entry.Key, entry.Value);
            }
        }

        internal static bool TryStorageSync(
            BulkIndustryStorageSynchronizer sync, out BulkScenery[] scenery, out string industryComponentId, out string loadId) {
            scenery = null;
            industryComponentId = null;
            loadId = null;
            if (sync == null || !hasStorageSyncFields) return false;
            ReadStorageSync(sync, out scenery, out industryComponentId, out loadId);
            return true;
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        static void ReadStorageSync(
            BulkIndustryStorageSynchronizer sync, out BulkScenery[] scenery, out string industryComponentId, out string loadId) {
            scenery = sync.bulkScenery;
            industryComponentId = sync.industryComponentId;
            loadId = sync.loadId;
        }

        [MethodImpl(MethodImplOptions.NoInlining)] internal static GameObject PropModel(PropInstance prop) => prop._model;
        [MethodImpl(MethodImplOptions.NoInlining)] internal static PropDefinition PropDefinition(PropInstance prop) => prop._definition;
        // A PropInstance instantiates its model as a DontSave child, and only while the camera is near (PropInstance.SetLoaded).
        // Its other DontSave children, such as hydrated map masks, are not the model. False when the game lacks PropInstance._model.
        internal static bool IsPropModel(Transform t) {
            if (!hasPropModel || t == null || t.parent == null) return false;
            var prop = t.parent.GetComponent<PropInstance>();
            return prop != null && PropModel(prop) == t.gameObject;
        }
        internal static int LoadedPropModels(IReadOnlyList<PropInstance> props) {
            if (!hasPropModel || props == null) return 0;
            var loaded = 0;
            foreach (var prop in props) if (prop != null && PropModel(prop) != null) loaded++;
            return loaded;
        }

        internal static TrackMarker PhotoRigMarker(BuilderPhotoController rig) =>
            rig != null && hasPhotoMarker ? ReadPhotoRigMarker(rig) : null;
        [MethodImpl(MethodImplOptions.NoInlining)] static TrackMarker ReadPhotoRigMarker(BuilderPhotoController rig) => rig.marker;

        internal static void AddDrivenTransforms(Transform world, HashSet<Transform> found) {
            foreach (var type in animatorTypes)
                foreach (var animator in world.GetComponentsInChildren(type, true))
                    if (animator != null) found.Add(animator.transform);
            foreach (var driven in drivenFields)
                foreach (var owner in world.GetComponentsInChildren(driven.Item1, true))
                    if (owner != null && driven.Item2.GetValue(owner) is Component target && target != null) found.Add(target.transform);
        }
    }
}
