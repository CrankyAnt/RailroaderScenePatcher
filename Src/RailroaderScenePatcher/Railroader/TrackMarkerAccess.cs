// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Game;
using Game.State;
using RailroaderScenePatcher.Core.Editing;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Railroader;

internal static class TrackMarkerAccess
{
    static readonly bool hasMarkerLocation = MemberCheck.Field<TrackMarker>("_location", typeof(SerializableLocation));
    static readonly bool hasMarkerOnEnable = MemberCheck.Method<TrackMarker>("OnEnable", typeof(void));
    static readonly FieldInfo? markerLocationChangedField = MemberCheck.EventField<TrackMarker>("OnLocationChanged");
    static readonly bool hasSpanBounds =
        MemberCheck.Field<TrackSpan>("_lower", typeof(SerializableLocation))
        && MemberCheck.Field<TrackSpan>("_upper", typeof(SerializableLocation));
    static readonly bool hasRelativeMarker = MemberCheck.Field<TrackRelativePosition>("_marker", typeof(TrackMarker));
    static readonly bool hasRelativeMembers =
        MemberCheck.Field<TrackRelativePosition>("targetTransform", typeof(Transform))
        && MemberCheck.Field<TrackRelativePosition>("targetOffset", typeof(Vector3))
        && MemberCheck.Field<TrackRelativePosition>("targetAngle", typeof(float))
        && MemberCheck.Field<TrackRelativePosition>("snapToTerrain", typeof(bool))
        && MemberCheck.Field<TrackRelativePosition>("targetActiveFollowsTrackGroup", typeof(bool))
        && MemberCheck.Field<TrackRelativePosition>("_observing", typeof(bool))
        && MemberCheck.Field<TrackRelativePosition>("_observedGroupId", typeof(string))
        && MemberCheck.Field<TrackRelativePosition>("_setTargetActive", typeof(Action<bool>))
        && MemberCheck.Method<TrackRelativePosition>("UnsubscribeFromGroupEvents")
        && MemberCheck.Method<TrackRelativePosition>("ObserveTrackGroup")
        && MemberCheck.AnyMethod<TrackRelativePosition>("OnGraphGroupEnabledDidChange");
    static readonly bool hasMapLoaderGraph = MemberCheck.Field<MapLoader>("_graph", typeof(Graph));

    internal static bool HasMarkerLocation => hasMarkerLocation;
    internal static bool HasRelativeMarker => hasRelativeMarker;
    internal static bool HasMapLoaderGraph => hasMapLoaderGraph;

    internal static void RequireTrackMarkerMembers()
    {
        MemberCheck.Require(hasMarkerLocation, typeof(TrackMarker), "_location");
        MemberCheck.Require(hasMarkerOnEnable, typeof(TrackMarker), "OnEnable");
        MemberCheck.Require(markerLocationChangedField != null, typeof(TrackMarker), "OnLocationChanged");
        MemberCheck.Require(
            hasRelativeMarker && hasRelativeMembers,
            typeof(TrackRelativePosition),
            "track group members"
        );
    }

    internal static void RequireSpanBounds() => MemberCheck.Require(hasSpanBounds, typeof(TrackSpan), "_lower/_upper");

    internal static SerializableLocation SerializedLocation(TrackMarker marker)
    {
        MemberCheck.Require(hasMarkerLocation, typeof(TrackMarker), "_location");
        return ReadSerializedLocation(marker);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static SerializableLocation ReadSerializedLocation(TrackMarker marker)
    {
        if (marker == null)
            throw new ArgumentNullException(nameof(marker));
        return marker._location;
    }

    internal static void SetSerializedLocation(TrackMarker marker, SerializableLocation value)
    {
        MemberCheck.Require(hasMarkerLocation, typeof(TrackMarker), "_location");
        ReadSetSerializedLocation(marker, value);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void ReadSetSerializedLocation(TrackMarker marker, SerializableLocation value)
    {
        if (marker == null)
            throw new ArgumentNullException(nameof(marker));
        marker._location = value;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void InvokeOnEnable(TrackMarker marker)
    {
        if (marker == null)
            throw new ArgumentNullException(nameof(marker));
        marker.OnEnable();
    }

    internal static Delegate? LocationChangedHandlers(TrackMarker? marker)
    {
        if (marker == null)
            return null;
        var field = markerLocationChangedField
            ?? throw new MissingMemberException(typeof(TrackMarker).FullName, "OnLocationChanged");
        return field.GetValue(marker) as Delegate;
    }

    internal static void InvokeLocationChanged(TrackMarker? marker) =>
        (LocationChangedHandlers(marker) as Action)?.Invoke();

    internal static SerializableLocation SpanLower(TrackSpan span)
    {
        MemberCheck.Require(hasSpanBounds, typeof(TrackSpan), "_lower/_upper");
        return ReadSpanLower(span);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static SerializableLocation ReadSpanLower(TrackSpan span)
    {
        if (span == null)
            throw new ArgumentNullException(nameof(span));
        return span._lower;
    }

    internal static SerializableLocation SpanUpper(TrackSpan span)
    {
        MemberCheck.Require(hasSpanBounds, typeof(TrackSpan), "_lower/_upper");
        return ReadSpanUpper(span);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static SerializableLocation ReadSpanUpper(TrackSpan span)
    {
        if (span == null)
            throw new ArgumentNullException(nameof(span));
        return span._upper;
    }

    internal static void SetSpanBounds(TrackSpan span, SerializableLocation lower, SerializableLocation upper)
    {
        MemberCheck.Require(hasSpanBounds, typeof(TrackSpan), "_lower/_upper");
        ReadSetSpanBounds(span, lower, upper);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void ReadSetSpanBounds(TrackSpan span, SerializableLocation lower, SerializableLocation upper)
    {
        if (span == null)
            throw new ArgumentNullException(nameof(span));
        span._lower = lower;
        span._upper = upper;
    }

    internal static TrackMarker? RelativeMarker(TrackRelativePosition? relative) =>
        relative == null ? null : ReadRelativeMarker(relative);

    [MethodImpl(MethodImplOptions.NoInlining)]
    static TrackMarker? ReadRelativeMarker(TrackRelativePosition relative) => relative._marker;

    internal static Transform? TargetTransform(TrackRelativePosition relative)
    {
        MemberCheck.Require(hasRelativeMembers, typeof(TrackRelativePosition), "targetTransform");
        return ReadTargetTransform(relative);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static Transform? ReadTargetTransform(TrackRelativePosition relative) => relative.targetTransform;

    internal static Vector3 TargetOffset(TrackRelativePosition relative)
    {
        MemberCheck.Require(hasRelativeMembers, typeof(TrackRelativePosition), "targetOffset");
        return ReadTargetOffset(relative);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static Vector3 ReadTargetOffset(TrackRelativePosition relative) => relative.targetOffset;

    internal static float TargetAngle(TrackRelativePosition relative)
    {
        MemberCheck.Require(hasRelativeMembers, typeof(TrackRelativePosition), "targetAngle");
        return ReadTargetAngle(relative);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static float ReadTargetAngle(TrackRelativePosition relative) => relative.targetAngle;

    internal static bool SnapToTerrain(TrackRelativePosition relative)
    {
        MemberCheck.Require(hasRelativeMembers, typeof(TrackRelativePosition), "snapToTerrain");
        return ReadSnapToTerrain(relative);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool ReadSnapToTerrain(TrackRelativePosition relative) => relative.snapToTerrain;

    internal static bool FollowsTrackGroup(TrackRelativePosition? relative)
    {
        if (relative == null)
            return false;
        MemberCheck.Require(hasRelativeMembers, typeof(TrackRelativePosition), "targetActiveFollowsTrackGroup");
        return ReadFollowsTrackGroup(relative);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool ReadFollowsTrackGroup(TrackRelativePosition relative) => relative.targetActiveFollowsTrackGroup;

    internal static bool Observing(TrackRelativePosition relative)
    {
        MemberCheck.Require(hasRelativeMembers, typeof(TrackRelativePosition), "_observing");
        return ReadObserving(relative);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool ReadObserving(TrackRelativePosition relative) => relative._observing;

    internal static string? ObservedGroupId(TrackRelativePosition relative)
    {
        MemberCheck.Require(hasRelativeMembers, typeof(TrackRelativePosition), "_observedGroupId");
        return ReadObservedGroupId(relative);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static string? ReadObservedGroupId(TrackRelativePosition relative) => relative._observedGroupId;

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static Action<bool>? SetTargetActiveCallback(TrackRelativePosition relative) => relative._setTargetActive;

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void SetTargetActiveCallback(TrackRelativePosition relative, Action<bool>? callback) =>
        relative._setTargetActive = callback;

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void ObserveGroup(TrackRelativePosition relative)
    {
        relative.UnsubscribeFromGroupEvents();
        relative.ObserveTrackGroup();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void StopObservingGroup(TrackRelativePosition relative) => relative.UnsubscribeFromGroupEvents();

    internal static Graph? MapLoaderGraph(MapLoader? loader) =>
        loader != null && hasMapLoaderGraph ? ReadMapLoaderGraph(loader) : null;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static Graph? ReadMapLoaderGraph(MapLoader loader) => loader._graph;

    internal static MethodInfo ApplyNewGameSetupMethod()
    {
        var method = HarmonyHost.FindMethod(
            typeof(StateManager),
            nameof(StateManager.ApplyNewGameSetup),
            typeof(NewGameSetup)
        );
        if (method == null || method.ReturnType != typeof(void))
            throw new MissingMethodException("StateManager.ApplyNewGameSetup");
        return method;
    }

    static readonly Dictionary<Type, ReferenceField[]> descriptors = new Dictionary<Type, ReferenceField[]>();

    static bool CanHoldSceneObject(Type fieldType)
    {
        if (fieldType.IsValueType || fieldType == typeof(string))
            return false;
        if (
            fieldType == typeof(object)
            || fieldType == typeof(UnityEngine.Object)
            || typeof(Component).IsAssignableFrom(fieldType)
            || typeof(GameObject).IsAssignableFrom(fieldType)
        )
            return true;
        if (fieldType.IsArray)
            return CanHoldSceneObject(fieldType.GetElementType());
        if (fieldType.IsGenericType && fieldType.GetGenericTypeDefinition() == typeof(IList<>))
            return CanHoldSceneObject(fieldType.GetGenericArguments()[0]);
        foreach (var iface in fieldType.GetInterfaces())
            if (iface.IsGenericType && iface.GetGenericTypeDefinition() == typeof(IList<>))
                return CanHoldSceneObject(iface.GetGenericArguments()[0]);
        if (typeof(System.Collections.IList).IsAssignableFrom(fieldType))
            return true;
        return fieldType.IsInterface;
    }

    static ReferenceField[] Descriptors(Type owner)
    {
        if (descriptors.TryGetValue(owner, out var known))
            return known;
        var found = new List<ReferenceField>();
        for (var type = owner; type != null && type != typeof(MonoBehaviour); type = type.BaseType)
            foreach (
                var field in type.GetFields(
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly
                )
            )
            {
                if (!CanHoldSceneObject(field.FieldType))
                    continue;
                found.Add(
                    ReferenceField.ForOwner(
                        field.Name,
                        ReferenceScan.CanHold(field.FieldType, typeof(Component)),
                        field.GetValue,
                        IsSerialized(field)
                    )
                );
            }
        descriptors[owner] = known = found.Count == 0 ? Array.Empty<ReferenceField>() : found.ToArray();
        return known;
    }

    static bool IsSerialized(FieldInfo field) =>
        field != null
        && ReferenceScan.IsSerialized(
            !field.IsStatic && !field.IsInitOnly && !field.IsLiteral,
            field.IsNotSerialized,
            field.IsPublic,
            field
                .GetCustomAttributes(true)
                .Any(attribute => attribute.GetType().FullName == "UnityEngine.SerializeField")
        );

    internal static IEnumerable<ReferenceField> ReferenceFields(object owner) => Descriptors(owner.GetType());
}
