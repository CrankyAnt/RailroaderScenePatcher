// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Collections;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System;
using RailroaderScenePatcher.Core.Editing;
using Game;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Railroader {
    // JIT-isolated access to non-public TrackMarker, TrackSpan, TrackRelativePosition, and MapLoader members (ADR 0004).
    internal static class TrackMarkerAccess {
        const BindingFlags DeclaredFields = (HarmonyHost.AllFlags & ~BindingFlags.Static) | BindingFlags.DeclaredOnly;
        static readonly bool hasMarkerLocation = MemberCheck.Field<TrackMarker>("_location", typeof(SerializableLocation));
        static readonly bool hasMarkerOnEnable = MemberCheck.Method<TrackMarker>("OnEnable", typeof(void));
        static readonly FieldInfo markerLocationChangedField = MemberCheck.EventField<TrackMarker>("OnLocationChanged");
        static readonly bool hasSpanBounds = MemberCheck.Field<TrackSpan>("_lower", typeof(SerializableLocation))
            && MemberCheck.Field<TrackSpan>("_upper", typeof(SerializableLocation));
        static readonly bool hasRelativeMarker = MemberCheck.Field<TrackRelativePosition>("_marker", typeof(TrackMarker));
        static readonly bool hasRelativeMembers = MemberCheck.Field<TrackRelativePosition>("targetTransform", typeof(Transform))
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

        internal static void RequireTrackMarkerMembers() {
            MemberCheck.Require(hasMarkerLocation, typeof(TrackMarker), "_location");
            MemberCheck.Require(hasMarkerOnEnable, typeof(TrackMarker), "OnEnable");
            MemberCheck.Require(markerLocationChangedField != null, typeof(TrackMarker), "OnLocationChanged");
            MemberCheck.Require(hasRelativeMarker && hasRelativeMembers, typeof(TrackRelativePosition), "track group members");
        }

        internal static void RequireSpanBounds() => MemberCheck.Require(hasSpanBounds, typeof(TrackSpan), "_lower/_upper");

        static T Required<T>(T value, string name) where T : class => value ?? throw new ArgumentNullException(name);
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static SerializableLocation SerializedLocation(TrackMarker marker) => Required(marker, nameof(marker))._location;
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void SetSerializedLocation(TrackMarker marker, SerializableLocation value) =>
            Required(marker, nameof(marker))._location = value;
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void InvokeOnEnable(TrackMarker marker) => Required(marker, nameof(marker)).OnEnable();

        internal static Delegate LocationChangedHandlers(TrackMarker marker) {
            if (marker == null) return null;
            MemberCheck.Require(markerLocationChangedField != null, typeof(TrackMarker), "OnLocationChanged");
            return markerLocationChangedField.GetValue(marker) as Delegate;
        }

        internal static void InvokeLocationChanged(TrackMarker marker) => (LocationChangedHandlers(marker) as Action)?.Invoke();

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static SerializableLocation SpanLower(TrackSpan span) => Required(span, nameof(span))._lower;
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static SerializableLocation SpanUpper(TrackSpan span) => Required(span, nameof(span))._upper;
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void SetSpanBounds(TrackSpan span, SerializableLocation lower, SerializableLocation upper) {
            if (span == null) throw new ArgumentNullException(nameof(span));
            span._lower = lower;
            span._upper = upper;
        }

        internal static TrackMarker RelativeMarker(TrackRelativePosition relative) => relative == null ? null : ReadMarker(relative);
        [MethodImpl(MethodImplOptions.NoInlining)] static TrackMarker ReadMarker(TrackRelativePosition relative) => relative._marker;
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static Transform TargetTransform(TrackRelativePosition relative) => relative.targetTransform;
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static Vector3 TargetOffset(TrackRelativePosition relative) => relative.targetOffset;
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static float TargetAngle(TrackRelativePosition relative) => relative.targetAngle;
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool SnapToTerrain(TrackRelativePosition relative) => relative.snapToTerrain;
        internal static bool FollowsTrackGroup(TrackRelativePosition relative) => relative != null && ReadFollowsTrackGroup(relative);
        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool ReadFollowsTrackGroup(TrackRelativePosition relative) => relative.targetActiveFollowsTrackGroup;
        [MethodImpl(MethodImplOptions.NoInlining)] internal static bool Observing(TrackRelativePosition relative) => relative._observing;
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string ObservedGroupId(TrackRelativePosition relative) => relative._observedGroupId;
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static Action<bool> SetTargetActiveCallback(TrackRelativePosition relative) => relative._setTargetActive;
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void SetTargetActiveCallback(TrackRelativePosition relative, Action<bool> callback) =>
            relative._setTargetActive = callback;
        [MethodImpl(MethodImplOptions.NoInlining)] internal static void ObserveGroup(TrackRelativePosition relative) {
            relative.UnsubscribeFromGroupEvents();
            relative.ObserveTrackGroup();
        }
        [MethodImpl(MethodImplOptions.NoInlining)] internal static void StopObservingGroup(TrackRelativePosition relative) =>
            relative.UnsubscribeFromGroupEvents();

        internal static Graph MapLoaderGraph(MapLoader loader) => loader != null && hasMapLoaderGraph ? ReadMapLoaderGraph(loader) : null;
        [MethodImpl(MethodImplOptions.NoInlining)] static Graph ReadMapLoaderGraph(MapLoader loader) => loader._graph;

        static readonly Dictionary<Type, ReferenceField[]> descriptors = new Dictionary<Type, ReferenceField[]>();

        // Only fields whose declared type can hold a scene Component or GameObject (directly, via interface, or in a list)
        // can carry scene references.
        static bool CanHoldSceneObject(Type fieldType) {
            if (fieldType.IsValueType || fieldType == typeof(string)) return false;
            if (fieldType == typeof(object) || fieldType == typeof(UnityEngine.Object)
                || typeof(Component).IsAssignableFrom(fieldType) || typeof(GameObject).IsAssignableFrom(fieldType)) return true;
            if (fieldType.IsArray) return CanHoldSceneObject(fieldType.GetElementType());
            var list = IsGenericList(fieldType) ? fieldType : fieldType.GetInterfaces().FirstOrDefault(IsGenericList);
            if (list != null) return CanHoldSceneObject(list.GetGenericArguments()[0]);
            if (typeof(IList).IsAssignableFrom(fieldType)) return true;
            return fieldType.IsInterface;
        }

        static bool IsGenericList(Type type) => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IList<>);

        static ReferenceField[] Descriptors(Type owner) {
            if (descriptors.TryGetValue(owner, out var known)) return known;
            var found = new List<ReferenceField>();
            for (var type = owner; type != null && type != typeof(MonoBehaviour); type = type.BaseType)
                foreach (var field in type.GetFields(DeclaredFields)) {
                    if (!CanHoldSceneObject(field.FieldType)) continue;
                    var holdsComponent = ReferenceScan.CanHold(field.FieldType, typeof(Component));
                    found.Add(ReferenceField.ForOwner(field.Name, holdsComponent, field.GetValue, IsSerialized(field)));
                }
            known = found.Count == 0 ? Array.Empty<ReferenceField>() : found.ToArray();
            descriptors[owner] = known;
            return known;
        }

        static bool IsSerialized(FieldInfo field) {
            if (field == null) return false;
            var writableInstance = !field.IsStatic && !field.IsInitOnly && !field.IsLiteral;
            var serializeField = field.GetCustomAttributes(true).Any(a => a.GetType().FullName == "UnityEngine.SerializeField");
            return ReferenceScan.IsSerialized(writableInstance, field.IsNotSerialized, field.IsPublic, serializeField);
        }

        internal static IEnumerable<ReferenceField> ReferenceFields(object owner) => Descriptors(owner.GetType());
    }
}
