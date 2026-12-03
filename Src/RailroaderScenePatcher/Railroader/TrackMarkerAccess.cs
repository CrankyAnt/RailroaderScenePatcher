// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Game;
using Game.State;
using RailroaderScenePatcher.Core;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher {
    // JIT-isolated access to non-public TrackMarker, TrackSpan, TrackRelativePosition, and MapLoader members (ADR 0004).
    internal static class TrackMarkerAccess {
        const BindingFlags Flags = HarmonyHost.AllFlags;

        static readonly bool hasMarkerLocation = typeof(TrackMarker).GetField("_location", Flags)?.FieldType == typeof(SerializableLocation);
        static readonly bool hasMarkerOnEnable = HarmonyHost.FindMethod(typeof(TrackMarker), "OnEnable")?.ReturnType == typeof(void);
        static readonly FieldInfo markerLocationChangedField = CheckEventField(typeof(TrackMarker), "OnLocationChanged");
        static readonly bool hasSpanBounds = typeof(TrackSpan).GetField("_lower", Flags)?.FieldType == typeof(SerializableLocation)
            && typeof(TrackSpan).GetField("_upper", Flags)?.FieldType == typeof(SerializableLocation);
        static readonly bool hasRelativeMarker = typeof(TrackRelativePosition).GetField("_marker", Flags)?.FieldType == typeof(TrackMarker);
        static readonly bool hasRelativeMembers = CheckRelativeMembers();
        static readonly bool hasMapLoaderGraph = typeof(MapLoader).GetField("_graph", Flags)?.FieldType == typeof(Graph);

        static FieldInfo CheckEventField(Type type, string name) {
            var field = type.GetField(name, Flags);
            return field != null && typeof(Delegate).IsAssignableFrom(field.FieldType) ? field : null;
        }

        static bool CheckRelativeMembers() {
            var t = typeof(TrackRelativePosition);
            return t.GetField("targetTransform", Flags)?.FieldType == typeof(Transform)
                && t.GetField("targetOffset", Flags)?.FieldType == typeof(Vector3)
                && t.GetField("targetAngle", Flags)?.FieldType == typeof(float)
                && t.GetField("snapToTerrain", Flags)?.FieldType == typeof(bool)
                && t.GetField("targetActiveFollowsTrackGroup", Flags)?.FieldType == typeof(bool)
                && t.GetField("_observing", Flags)?.FieldType == typeof(bool)
                && t.GetField("_observedGroupId", Flags)?.FieldType == typeof(string)
                && t.GetField("_setTargetActive", Flags)?.FieldType == typeof(Action<bool>)
                && HarmonyHost.FindMethod(t, "UnsubscribeFromGroupEvents") != null
                && HarmonyHost.FindMethod(t, "ObserveTrackGroup") != null
                && t.GetMethod("OnGraphGroupEnabledDidChange", Flags) != null;
        }

        internal static bool HasMarkerLocation => hasMarkerLocation;
        internal static bool HasRelativeMarker => hasRelativeMarker;
        internal static bool HasSpanBounds => hasSpanBounds;
        internal static bool HasMapLoaderGraph => hasMapLoaderGraph;

        internal static void RequireTrackMarkerMembers() {
            if (!hasMarkerLocation) throw new MissingFieldException(typeof(TrackMarker).FullName, "_location");
            if (!hasMarkerOnEnable) throw new MissingMethodException(typeof(TrackMarker).FullName, "OnEnable");
            if (markerLocationChangedField == null) throw new MissingFieldException(typeof(TrackMarker).FullName, "OnLocationChanged");
            if (!hasRelativeMarker || !hasRelativeMembers) throw new MissingMemberException(typeof(TrackRelativePosition).FullName, "track group members");
        }

        internal static void RequireSpanBounds() {
            if (!hasSpanBounds) throw new MissingFieldException(typeof(TrackSpan).FullName, "_lower/_upper");
        }

        // --- TrackMarker ---
        internal static SerializableLocation SerializedLocation(TrackMarker marker) {
            if (marker == null) throw new ArgumentNullException(nameof(marker));
            if (!hasMarkerLocation) throw new MissingFieldException(typeof(TrackMarker).FullName, "_location");
            return ReadSerializedLocation(marker);
        }

        internal static void SetSerializedLocation(TrackMarker marker, SerializableLocation value) {
            if (marker == null) throw new ArgumentNullException(nameof(marker));
            if (!hasMarkerLocation) throw new MissingFieldException(typeof(TrackMarker).FullName, "_location");
            WriteSerializedLocation(marker, value);
        }

        internal static void InvokeOnEnable(TrackMarker marker) {
            if (marker == null) throw new ArgumentNullException(nameof(marker));
            if (!hasMarkerOnEnable) throw new MissingMethodException(typeof(TrackMarker).FullName, "OnEnable");
            CallOnEnable(marker);
        }

        internal static Delegate LocationChangedHandlers(TrackMarker marker) {
            if (marker == null) return null;
            if (markerLocationChangedField == null) throw new MissingFieldException(typeof(TrackMarker).FullName, "OnLocationChanged");
            return markerLocationChangedField.GetValue(marker) as Delegate;
        }

        internal static void InvokeLocationChanged(TrackMarker marker) =>
            (LocationChangedHandlers(marker) as Action)?.Invoke();

        [MethodImpl(MethodImplOptions.NoInlining)]
        static SerializableLocation ReadSerializedLocation(TrackMarker marker) => marker._location;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void WriteSerializedLocation(TrackMarker marker, SerializableLocation value) { marker._location = value; }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void CallOnEnable(TrackMarker marker) => marker.OnEnable();

        // --- TrackSpan ---
        internal static SerializableLocation SpanLower(TrackSpan span) {
            if (span == null) throw new ArgumentNullException(nameof(span));
            if (!hasSpanBounds) throw new MissingFieldException(typeof(TrackSpan).FullName, "_lower");
            return ReadSpanLower(span);
        }

        internal static SerializableLocation SpanUpper(TrackSpan span) {
            if (span == null) throw new ArgumentNullException(nameof(span));
            if (!hasSpanBounds) throw new MissingFieldException(typeof(TrackSpan).FullName, "_upper");
            return ReadSpanUpper(span);
        }

        internal static void SetSpanBounds(TrackSpan span, SerializableLocation lower, SerializableLocation upper) {
            if (span == null) throw new ArgumentNullException(nameof(span));
            if (!hasSpanBounds) throw new MissingFieldException(typeof(TrackSpan).FullName, "_lower");
            WriteSpanBounds(span, lower, upper);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static SerializableLocation ReadSpanLower(TrackSpan span) => span._lower;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static SerializableLocation ReadSpanUpper(TrackSpan span) => span._upper;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void WriteSpanBounds(TrackSpan span, SerializableLocation lower, SerializableLocation upper) {
            span._lower = lower;
            span._upper = upper;
        }

        // --- TrackRelativePosition ---
        internal static TrackMarker RelativeMarker(TrackRelativePosition relative) {
            if (relative == null) return null;
            if (!hasRelativeMarker) throw new MissingFieldException(typeof(TrackRelativePosition).FullName, "_marker");
            return ReadRelativeMarker(relative);
        }

        internal static Transform TargetTransform(TrackRelativePosition relative) {
            if (!hasRelativeMembers) throw new MissingFieldException(typeof(TrackRelativePosition).FullName, "targetTransform");
            return ReadTargetTransform(relative);
        }

        internal static Vector3 TargetOffset(TrackRelativePosition relative) {
            if (!hasRelativeMembers) throw new MissingFieldException(typeof(TrackRelativePosition).FullName, "targetOffset");
            return ReadTargetOffset(relative);
        }

        internal static float TargetAngle(TrackRelativePosition relative) {
            if (!hasRelativeMembers) throw new MissingFieldException(typeof(TrackRelativePosition).FullName, "targetAngle");
            return ReadTargetAngle(relative);
        }

        internal static bool SnapToTerrain(TrackRelativePosition relative) {
            if (!hasRelativeMembers) throw new MissingFieldException(typeof(TrackRelativePosition).FullName, "snapToTerrain");
            return ReadSnapToTerrain(relative);
        }

        internal static bool FollowsTrackGroup(TrackRelativePosition relative) {
            if (relative == null) return false;
            if (!hasRelativeMembers) throw new MissingFieldException(typeof(TrackRelativePosition).FullName, "targetActiveFollowsTrackGroup");
            return ReadFollowsTrackGroup(relative);
        }

        internal static bool Observing(TrackRelativePosition relative) {
            if (!hasRelativeMembers) throw new MissingFieldException(typeof(TrackRelativePosition).FullName, "_observing");
            return ReadObserving(relative);
        }

        internal static string ObservedGroupId(TrackRelativePosition relative) {
            if (!hasRelativeMembers) throw new MissingFieldException(typeof(TrackRelativePosition).FullName, "_observedGroupId");
            return ReadObservedGroupId(relative);
        }

        internal static Action<bool> SetTargetActiveCallback(TrackRelativePosition relative) {
            if (!hasRelativeMembers) throw new MissingFieldException(typeof(TrackRelativePosition).FullName, "_setTargetActive");
            return ReadSetTargetActive(relative);
        }

        internal static void SetTargetActiveCallback(TrackRelativePosition relative, Action<bool> callback) {
            if (!hasRelativeMembers) throw new MissingFieldException(typeof(TrackRelativePosition).FullName, "_setTargetActive");
            WriteSetTargetActive(relative, callback);
        }

        internal static void ObserveGroup(TrackRelativePosition relative) {
            if (!hasRelativeMembers) throw new MissingMethodException(typeof(TrackRelativePosition).FullName, "ObserveTrackGroup");
            CallObserveGroup(relative);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static TrackMarker ReadRelativeMarker(TrackRelativePosition relative) => relative._marker;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static Transform ReadTargetTransform(TrackRelativePosition relative) => relative.targetTransform;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static Vector3 ReadTargetOffset(TrackRelativePosition relative) => relative.targetOffset;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static float ReadTargetAngle(TrackRelativePosition relative) => relative.targetAngle;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool ReadSnapToTerrain(TrackRelativePosition relative) => relative.snapToTerrain;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool ReadFollowsTrackGroup(TrackRelativePosition relative) => relative.targetActiveFollowsTrackGroup;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool ReadObserving(TrackRelativePosition relative) => relative._observing;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static string ReadObservedGroupId(TrackRelativePosition relative) => relative._observedGroupId;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static Action<bool> ReadSetTargetActive(TrackRelativePosition relative) => relative._setTargetActive;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void WriteSetTargetActive(TrackRelativePosition relative, Action<bool> callback) { relative._setTargetActive = callback; }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void CallObserveGroup(TrackRelativePosition relative) {
            relative.UnsubscribeFromGroupEvents();
            relative.ObserveTrackGroup();
        }

        // --- MapLoader ---
        internal static Graph MapLoaderGraph(MapLoader loader) {
            if (loader == null || !hasMapLoaderGraph) return null;
            return ReadMapLoaderGraph(loader);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static Graph ReadMapLoaderGraph(MapLoader loader) => loader._graph;

        // --- Harmony target for NewGameStartHook ---
        internal static MethodInfo ApplyNewGameSetupMethod() {
            var method = HarmonyHost.FindMethod(typeof(StateManager), nameof(StateManager.ApplyNewGameSetup), typeof(NewGameSetup));
            if (method == null || method.ReturnType != typeof(void)) throw new MissingMethodException("StateManager.ApplyNewGameSetup");
            return method;
        }

        // --- Dynamic field scan for TrackMarkerWorld.ReferrerWalk ---
        static readonly Dictionary<Type, KeyValuePair<FieldInfo, bool>[]> descriptors = new Dictionary<Type, KeyValuePair<FieldInfo, bool>[]>();

        static KeyValuePair<FieldInfo, bool>[] Descriptors(Type owner) {
            if (descriptors.TryGetValue(owner, out var known)) return known;
            var found = new List<KeyValuePair<FieldInfo, bool>>();
            for (var type = owner; type != null && type != typeof(MonoBehaviour); type = type.BaseType)
                foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    found.Add(new KeyValuePair<FieldInfo, bool>(field, ReferenceScan.CanHold(field.FieldType, typeof(Component))));
            descriptors[owner] = known = found.ToArray();
            return known;
        }

        internal static IEnumerable<ReferenceField> ReferenceFields(object owner) {
            foreach (var descriptor in Descriptors(owner.GetType())) {
                var f = descriptor.Key;
                yield return new ReferenceField(f.Name, descriptor.Value, () => f.GetValue(owner), ReferenceScan.IsSerialized(f));
            }
        }

        // Temporary forwarding helper for unmigrated Batch 3/4 callers of TrackMarkerWorld.Field; removed in Batch 4.
        internal static object ReadLegacyField(object owner, string name) => Native.Read(owner, name);
    }
}
