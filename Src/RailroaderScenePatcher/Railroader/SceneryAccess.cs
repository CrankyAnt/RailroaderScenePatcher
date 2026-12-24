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
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Scene;
using RollingStock;
using Scenery;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Railroader;

internal static class SceneryAccess
{
    const BindingFlags Flags = HarmonyHost.AllFlags;

    static readonly bool hasConstructionWrite =
        MemberCheck.Field<TrackConstructionScenery>("_cachedSegments")
        && MemberCheck.Method<TrackConstructionScenery>("UpdateVisibility");
    static readonly bool hasTrestleInternals =
        MemberCheck.Field<AutoTrestle.AutoTrestle>("_beamMatrices", typeof(List<Matrix4x4>))
        && MemberCheck.Field<AutoTrestle.AutoTrestle>("_hasGenerated", typeof(bool));
    static readonly bool hasProgressionLists =
        MemberCheck.Field<ProgressionEntityObjectController>("activeOnProgressionEnabled", typeof(List<GameObject>))
        && MemberCheck.Field<ProgressionEntityObjectController>(
            "inactiveOnProgressionEnabled",
            typeof(List<GameObject>)
        );
    static readonly bool hasNightLightMultiplier = MemberCheck.Field<NightLightController>(
        "_lightIntensityMultiplier",
        typeof(float)
    );
    static readonly bool hasStorageSyncFields =
        MemberCheck.Field<BulkIndustryStorageSynchronizer>("bulkScenery", typeof(BulkScenery[]))
        && MemberCheck.Field<BulkIndustryStorageSynchronizer>("industryComponentId", typeof(string))
        && MemberCheck.Field<BulkIndustryStorageSynchronizer>("loadId", typeof(string));
    static readonly bool hasPhotoMarker = MemberCheck.Field<BuilderPhotoController>("marker", typeof(TrackMarker));
    static readonly bool hasPropModel = MemberCheck.Field<PropInstance>("_model", typeof(GameObject));
    static readonly bool hasPropDefinition = MemberCheck.Field<PropInstance>("_definition", typeof(PropDefinition));

    static readonly Tuple<Type, FieldInfo>[] drivenFields = ResolveDrivenFields();
    static readonly Type[] animatorTypes = SceneObjectRules
        .Animators.Select(ResolveComponentType)
        .OfType<Type>()
        .ToArray();

    static Tuple<Type, FieldInfo>[] ResolveDrivenFields()
    {
        var found = new List<Tuple<Type, FieldInfo>>();
        foreach (var driven in SceneObjectRules.DrivenFields)
        {
            var type = ResolveComponentType(driven.Component);
            var field = type?.GetField(driven.Field, Flags);
            if (type != null && field != null && typeof(Component).IsAssignableFrom(field.FieldType))
                found.Add(Tuple.Create(type, field));
        }
        return found.ToArray();
    }

    internal static bool HasConstructionWrite => hasConstructionWrite;

    internal static ConstructionCondition ConditionOf(Condition condition) =>
        condition switch
        {
            Condition.Equal => ConstructionCondition.Equal,
            Condition.NoOverlap => ConstructionCondition.NoOverlap,
            _ => ConstructionCondition.Other,
        };

    internal static bool HasProgressionLists => hasProgressionLists;

    internal static void RequireTrestleMembers() =>
        MemberCheck.Require(hasTrestleInternals, typeof(AutoTrestle.AutoTrestle), "_beamMatrices/_hasGenerated");

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void SetConstructionSegments(
        TrackConstructionScenery controller,
        List<TrackSegment> segments,
        bool refreshVisibility
    )
    {
        controller._cachedSegments = segments;
        if (refreshVisibility)
            controller.UpdateVisibility();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static bool UsesConstructionSegments(TrackConstructionScenery controller, List<TrackSegment> segments) =>
        controller._cachedSegments?.SequenceEqual(segments) == true;

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static bool HasGenerated(AutoTrestle.AutoTrestle trestle) => trestle._hasGenerated;

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static List<Matrix4x4> BeamMatrices(AutoTrestle.AutoTrestle trestle) => trestle._beamMatrices;

    internal static List<GameObject>? ActiveOnProgressionEnabled(ProgressionEntityObjectController? controller) =>
        controller != null && hasProgressionLists ? ReadActiveList(controller) : null;

    internal static List<GameObject>? InactiveOnProgressionEnabled(ProgressionEntityObjectController? controller) =>
        controller != null && hasProgressionLists ? ReadInactiveList(controller) : null;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static List<GameObject>? ReadActiveList(ProgressionEntityObjectController controller) =>
        controller.activeOnProgressionEnabled;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static List<GameObject>? ReadInactiveList(ProgressionEntityObjectController controller) =>
        controller.inactiveOnProgressionEnabled;

    internal static bool HeldInAnyListField(IEnumerable<Component> components, GameObject target)
    {
        foreach (var component in components)
        foreach (var field in component.GetType().GetFields(Flags))
        {
            if (field.FieldType == typeof(string) || !typeof(IEnumerable).IsAssignableFrom(field.FieldType))
                continue;
            try
            {
                if (
                    field.GetValue(component) is IEnumerable items
                    && items.Cast<object>().Any(item => ReferenceEquals(item, target))
                )
                    return true;
            }
            catch { }
        }
        return false;
    }

    internal static bool TryLightIntensityMultiplier(NightLightController controller, out float multiplier)
    {
        if (controller != null && hasNightLightMultiplier)
        {
            multiplier = ReadLightMultiplier(controller);
            return true;
        }
        multiplier = 0f;
        return false;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static float ReadLightMultiplier(NightLightController controller) => controller._lightIntensityMultiplier;

    internal static Type? ResolveComponentType(string? fullName)
    {
        if (String.IsNullOrEmpty(fullName))
            return null;
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            var found = assembly.GetType(fullName, false);
            if (found != null)
                return found;
        }
        return null;
    }

    internal static void ClearNotCopiedRoleFlags(Component? component)
    {
        if (component == null)
            return;
        var typeName = component.GetType().FullName;
        foreach (var entry in ModObjects.NotCopied.Where(f => f.Key == typeName))
        {
            var info = component.GetType().GetField(entry.Value, Flags);
            if (info != null && info.FieldType == typeof(bool))
                info.SetValue(component, false);
            else
                throw new MissingFieldException(entry.Key, entry.Value);
        }
    }

    internal static bool TryStorageSync(
        BulkIndustryStorageSynchronizer? sync,
        out BulkScenery[]? scenery,
        out string? industryComponentId,
        out string? loadId
    )
    {
        if (sync != null && hasStorageSyncFields)
        {
            ReadStorageSync(sync, out scenery, out industryComponentId, out loadId);
            return true;
        }
        scenery = null;
        industryComponentId = null;
        loadId = null;
        return false;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void ReadStorageSync(
        BulkIndustryStorageSynchronizer sync,
        out BulkScenery[]? scenery,
        out string? industryComponentId,
        out string? loadId
    )
    {
        scenery = sync.bulkScenery;
        industryComponentId = sync.industryComponentId;
        loadId = sync.loadId;
    }

    internal static GameObject? PropModel(PropInstance prop)
    {
        MemberCheck.Require(hasPropModel, typeof(PropInstance), "_model");
        return ReadPropModel(prop);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static GameObject? ReadPropModel(PropInstance prop) => prop._model;

    internal static PropDefinition? PropDefinition(PropInstance prop)
    {
        MemberCheck.Require(hasPropDefinition, typeof(PropInstance), "_definition");
        return ReadPropDefinition(prop);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static PropDefinition? ReadPropDefinition(PropInstance prop) => prop._definition;

    internal static bool IsPropModel(Transform? t)
    {
        if (!hasPropModel || t == null || t.parent == null)
            return false;
        var prop = t.parent.GetComponent<PropInstance>();
        return prop != null && PropModel(prop) == t.gameObject;
    }

    internal static int LoadedPropModels(IReadOnlyList<PropInstance>? props)
    {
        if (!hasPropModel || props == null)
            return 0;
        var loaded = 0;
        foreach (var prop in props)
            if (prop != null && PropModel(prop) != null)
                loaded++;
        return loaded;
    }

    internal static TrackMarker? PhotoRigMarker(BuilderPhotoController? rig) =>
        rig != null && hasPhotoMarker ? ReadPhotoRigMarker(rig) : null;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static TrackMarker? ReadPhotoRigMarker(BuilderPhotoController rig) => rig.marker;

    internal static void AddDrivenTransforms(Transform world, HashSet<Transform> found)
    {
        foreach (var type in animatorTypes)
        foreach (var animator in world.GetComponentsInChildren(type, true))
            if (animator != null)
                found.Add(animator.transform);
        foreach (var driven in drivenFields)
        foreach (var owner in world.GetComponentsInChildren(driven.Item1, true))
            if (owner != null && driven.Item2.GetValue(owner) is Component target && target != null)
                found.Add(target.transform);
    }
}
