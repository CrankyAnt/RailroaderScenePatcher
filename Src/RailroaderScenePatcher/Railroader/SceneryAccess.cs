// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Effects;
using Game.Mow;
using Game.Progression;
using Helpers;
using Model.Definition.Data;
using RailroaderScenePatcher.Core;
using RollingStock;
using Scenery;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher {
    // JIT-isolated access to non-public construction, trestle, progression, night-light, prop, storage, and photo members (ADR 0004).
    internal static class SceneryAccess {
        const BindingFlags Flags = HarmonyHost.AllFlags;

        static readonly bool hasConstructionWrite = typeof(TrackConstructionScenery).GetField("_cachedSegments", Flags) != null
            && HarmonyHost.FindMethod(typeof(TrackConstructionScenery), "UpdateVisibility") != null;
        static readonly bool hasTrestleInternals = typeof(AutoTrestle.AutoTrestle).GetField("_beamMatrices", Flags)?.FieldType == typeof(List<Matrix4x4>)
            && typeof(AutoTrestle.AutoTrestle).GetField("_hasGenerated", Flags)?.FieldType == typeof(bool);
        static readonly bool hasProgressionLists = typeof(ProgressionEntityObjectController).GetField("activeOnProgressionEnabled", Flags)?.FieldType == typeof(List<GameObject>)
            && typeof(ProgressionEntityObjectController).GetField("inactiveOnProgressionEnabled", Flags)?.FieldType == typeof(List<GameObject>);
        static readonly bool hasNightLightMultiplier = typeof(NightLightController).GetField("_lightIntensityMultiplier", Flags)?.FieldType == typeof(float);
        static readonly bool hasStorageSyncFields = typeof(BulkIndustryStorageSynchronizer).GetField("bulkScenery", Flags)?.FieldType == typeof(BulkScenery[])
            && typeof(BulkIndustryStorageSynchronizer).GetField("industryComponentId", Flags)?.FieldType == typeof(string)
            && typeof(BulkIndustryStorageSynchronizer).GetField("loadId", Flags)?.FieldType == typeof(string);
        static readonly bool hasPropModel = typeof(PropInstance).GetField("_model", Flags)?.FieldType == typeof(GameObject);
        static readonly bool hasPropDefinition = typeof(PropInstance).GetField("_definition", Flags)?.FieldType == typeof(PropDefinition);
        static readonly bool hasPhotoMarker = typeof(BuilderPhotoController).GetField("marker", Flags)?.FieldType == typeof(TrackMarker);

        static readonly Tuple<Type, FieldInfo>[] drivenFields = SceneObjectRules.DrivenFields
            .Select(d => { var type = ResolveComponentType(d.Component); return Tuple.Create(type, type?.GetField(d.Field, Flags)); })
            .Where(d => d.Item1 != null && d.Item2 != null && typeof(Component).IsAssignableFrom(d.Item2.FieldType)).ToArray();
        static readonly Type[] animatorTypes = SceneObjectRules.Animators.Select(ResolveComponentType).Where(type => type != null).ToArray();

        internal static bool HasConstructionWrite => hasConstructionWrite;
        internal static bool HasProgressionLists => hasProgressionLists;

        internal static void RequireTrestleMembers() {
            if (!hasTrestleInternals) throw new MissingFieldException(typeof(AutoTrestle.AutoTrestle).FullName, "_beamMatrices/_hasGenerated");
        }

        // --- TrackConstructionScenery ---
        internal static void ResetAndRefreshConstruction(TrackConstructionScenery controller, bool refreshVisibility) {
            if (!hasConstructionWrite) throw new MissingMemberException(typeof(TrackConstructionScenery).FullName, "_cachedSegments/UpdateVisibility");
            ClearAndUpdate(controller, refreshVisibility);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void ClearAndUpdate(TrackConstructionScenery controller, bool refreshVisibility) {
            controller._cachedSegments = null;
            if (refreshVisibility) controller.UpdateVisibility();
        }

        // --- AutoTrestle ---
        internal static bool HasGenerated(AutoTrestle.AutoTrestle trestle) {
            if (!hasTrestleInternals) throw new MissingFieldException(typeof(AutoTrestle.AutoTrestle).FullName, "_hasGenerated");
            return ReadHasGenerated(trestle);
        }

        internal static List<Matrix4x4> BeamMatrices(AutoTrestle.AutoTrestle trestle) {
            if (!hasTrestleInternals) throw new MissingFieldException(typeof(AutoTrestle.AutoTrestle).FullName, "_beamMatrices");
            return ReadBeamMatrices(trestle);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool ReadHasGenerated(AutoTrestle.AutoTrestle trestle) => trestle._hasGenerated;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static List<Matrix4x4> ReadBeamMatrices(AutoTrestle.AutoTrestle trestle) => trestle._beamMatrices;

        // --- ProgressionEntityObjectController ---
        internal static List<GameObject> ActiveOnProgressionEnabled(ProgressionEntityObjectController controller) {
            if (controller == null || !hasProgressionLists) return null;
            return ReadActiveList(controller);
        }

        internal static List<GameObject> InactiveOnProgressionEnabled(ProgressionEntityObjectController controller) {
            if (controller == null || !hasProgressionLists) return null;
            return ReadInactiveList(controller);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static List<GameObject> ReadActiveList(ProgressionEntityObjectController controller) => controller.activeOnProgressionEnabled;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static List<GameObject> ReadInactiveList(ProgressionEntityObjectController controller) => controller.inactiveOnProgressionEnabled;

        // Fallback scan when known progression/feature list fields are missing on an incompatible build.
        internal static bool NamedInAnyListField(IEnumerable<Component> components, GameObject target) {
            foreach (var component in components)
                foreach (var field in component.GetType().GetFields(Flags)) {
                    if (field.FieldType == typeof(string) || !typeof(IEnumerable).IsAssignableFrom(field.FieldType)) continue;
                    try { if (field.GetValue(component) is IEnumerable items && items.Cast<object>().Any(item => ReferenceEquals(item, target))) return true; }
                    catch { }
                }
            return false;
        }

        // --- NightLightController ---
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

        // --- Dynamic serialized component type & ModObjects.NotCopied field reset ---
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

        // --- BulkIndustryStorageSynchronizer ---
        internal static bool TryStorageSync(BulkIndustryStorageSynchronizer sync, out BulkScenery[] scenery, out string industryComponentId, out string loadId) {
            if (sync != null && hasStorageSyncFields) {
                ReadStorageSync(sync, out scenery, out industryComponentId, out loadId);
                return true;
            }
            scenery = null; industryComponentId = null; loadId = null;
            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void ReadStorageSync(BulkIndustryStorageSynchronizer sync, out BulkScenery[] scenery, out string industryComponentId, out string loadId) {
            scenery = sync.bulkScenery;
            industryComponentId = sync.industryComponentId;
            loadId = sync.loadId;
        }

        // --- PropInstance ---
        internal static GameObject PropModel(PropInstance prop) {
            if (!hasPropModel) throw new MissingFieldException(typeof(PropInstance).FullName, "_model");
            return ReadPropModel(prop);
        }

        internal static PropDefinition PropDefinition(PropInstance prop) {
            if (!hasPropDefinition) throw new MissingFieldException(typeof(PropInstance).FullName, "_definition");
            return ReadPropDefinition(prop);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static GameObject ReadPropModel(PropInstance prop) => prop._model;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static PropDefinition ReadPropDefinition(PropInstance prop) => prop._definition;

        // --- BuilderPhotoController ---
        internal static TrackMarker PhotoRigMarker(BuilderPhotoController rig) {
            if (rig == null || !hasPhotoMarker) return null;
            return ReadPhotoRigMarker(rig);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static TrackMarker ReadPhotoRigMarker(BuilderPhotoController rig) => rig.marker;

        // --- Dynamic driven-transform scan for NativeSceneObjects ---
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
