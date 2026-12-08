// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System;
using Game.Diagnostics;
using HarmonyLib;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Session;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Railroader {
    // This hook never skips the native check. It records only warnings emitted by that invocation of the original method.
    internal static class NativeRepairHooks {
        const string Id = "crankyant.scene-patcher.diagnostics";
        static HarmonyScope harmony;
        static PatcherLifecycle owner;
        static object graph;
        static object restoredMarker;
        static bool applying;
        static readonly HashSet<Component> checkedMarkers = new HashSet<Component>();
        internal static bool HasChecked(Component marker) => checkedMarkers.Contains(marker);
        // An intentional restoration must reach the game's check without reapplying the still-unsaved disk scene patch file.
        internal static void CheckRestoredBinding(object marker, Action nativeCheck) {
            var prior = restoredMarker;
            restoredMarker = marker;
            try { nativeCheck(); } finally { restoredMarker = prior; }
        }
        static readonly List<WarningAttribution> warnings = new List<WarningAttribution>();
        internal static IEnumerable<WarningAttribution> Warnings => warnings.ToArray();
        internal static string Error { get; private set; }
        internal sealed class CheckState {
            internal TrackMarker Marker;
            internal string Reason, Expected;
            internal MessageCollector Collector;
            internal Action<DiagnosticMessage> Observe;
            internal readonly List<CurrentWarning> Emitted = new List<CurrentWarning>();
        }
        internal static void Install(PatcherLifecycle value) {
            owner = value;
            try {
                harmony = HarmonyHost.Install(Id, patcher => {
                    var method = HarmonyHost.FindMethod(typeof(TrackMarker), "OnEnable");
                    if (method == null || method.ReturnType != typeof(void)) throw new MissingMethodException("TrackMarker.OnEnable");
                    patcher.Patch(method, prefix: Hook(nameof(Before)), postfix: Hook(nameof(After)), finalizer: Hook(nameof(Finish)));
                });
            } catch (Exception e) {
                harmony = null;
                Error = "The patcher couldn't prepare to repair track markers before the game checks them: "
                    + PatcherLog.Reason(e, useBaseException: true);
            }
            if (harmony == null) return;
            try {
                var method = HarmonyHost.FindMethod(typeof(TrackRelativePosition), "ObserveTrackGroup");
                if (method?.ReturnType != typeof(void) || !TrackMarkerAccess.HasRelativeMarker)
                    throw new MissingMemberException("TrackRelativePosition.ObserveTrackGroup or _marker");
                harmony.Patch(method, prefix: Hook(nameof(BeforeObserver)));
            } catch (Exception e) {
                PatcherLog.Warning("The patcher couldn't set up early track marker repairs for track group checks: "
                    + PatcherLog.Reason(e, useBaseException: true));
            }
        }
        static HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(NativeRepairHooks), name);
        internal static void Reset() {
            warnings.Clear();
            checkedMarkers.Clear();
            graph = null;
        }
        internal static void Remove() {
            harmony?.Dispose();
            harmony = null;
            owner = null;
            Reset();
        }
        static string TryEarly(TrackMarker marker) {
            if (applying || marker == null || !marker.gameObject.scene.IsValid() || ReferenceEquals(restoredMarker, marker)) return null;
            if (!ReferenceEquals(graph, Graph.Shared)) {
                Reset();
                graph = Graph.Shared;
            }
            if (Graph.Shared == null || !Graph.Shared.HasPopulatedCollections) return null;
            applying = true;
            try { return owner?.BeforeMarkerCheck(marker); }
            finally { applying = false; }
        }
        static void BeforeObserver(TrackRelativePosition __instance) {
            try {
                if (Application.isPlaying && !applying) TryEarly(TrackMarkerAccess.RelativeMarker(__instance));
            } catch (Exception e) { PatcherLog.Debug($"Early track group observation deferred: {PatcherLog.Reason(e)}"); }
        }
        static void Before(TrackMarker __instance, out CheckState __state) {
            __state = null;
            if (ReferenceEquals(restoredMarker, __instance)) return;
            try {
                var marker = __instance;
                if (marker == null || !marker.gameObject.scene.IsValid()) return;
                var reason = TryEarly(marker);
                if (reason == null) return;
                var location = marker.Location;
                if (location.HasValue && location.Value.IsValid) return;
                // Shared native marker IDs cannot identify one registration or diagnostic safely.
                if (String.IsNullOrEmpty(marker.id) || MarkersWithId(marker.id) != 1) return;
                var serialized = TrackMarkerAccess.SerializedLocation(marker);
                var at = $"{serialized.segmentId} + {serialized.distance.ToString("F1", CultureInfo.CurrentCulture)}m";
                var expected = $"Track marker {marker.id} is not on the track at {at} and will have no effect.";
                var state = new CheckState { Marker = marker, Reason = reason, Collector = MessageCollector.Shared, Expected = expected };
                if (state.Collector == null) return;
                state.Observe = message => {
                    if (IsExpected(message, marker, state.Expected)) state.Emitted.Add(NativePatchDiagnostics.Snapshot(message));
                };
                state.Collector.OnMessageAdded += state.Observe;
                state.Collector.OnMessageUpdated += state.Observe;
                __state = state;
            } catch { /* Readiness or attribution uncertainty leaves the game's diagnostic intact. */ }
        }
        static int MarkersWithId(string id) =>
            Resources.FindObjectsOfTypeAll<TrackMarker>().Count(m => m != null && m.gameObject.scene.IsValid() && m.id == id);
        static bool IsExpected(DiagnosticMessage message, TrackMarker marker, string expected) =>
            message.Severity == MessageSeverity.Warning && message.Source == "System" && message.DeduplicationKey == marker.id
            && message.Originator == marker.name && message.Description == expected;
        static void After(TrackMarker __instance, CheckState __state, bool __runOriginal) {
            var sameGraph = Graph.Shared != null && ReferenceEquals(graph, Graph.Shared);
            if (__runOriginal && __instance != null && sameGraph) checkedMarkers.Add(__instance);
            if (__state == null) return;
            Detach(__state);
            if (!__runOriginal || __state.Marker == null || __state.Emitted.Count != 1) return;
            var emitted = __state.Emitted[0];
            warnings.RemoveAll(w => ReferenceEquals(w.Warning.Token, emitted.Token));
            warnings.Add(new WarningAttribution(emitted, __state.Marker.gameObject, __state.Reason));
        }
        static void Detach(CheckState state) {
            if (state?.Collector == null) return;
            state.Collector.OnMessageAdded -= state.Observe;
            state.Collector.OnMessageUpdated -= state.Observe;
        }
        static Exception Finish(Exception __exception, CheckState __state) {
            Detach(__state);
            return __exception;
        }
    }
}
