// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Game.Diagnostics;
using HarmonyLib;
using RailroaderScenePatcher.Core;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher {
    internal sealed class NativePatchDiagnostics : NativeCurrentWarnings, IPatchDiagnostics {
        readonly Action<string, string, string> report;
        internal NativePatchDiagnostics(Action<string, string, string> report) { this.report = report; }
        // The row is about the supplying mod's scene patch file.
        public void Warning(PatchFailure failure) => report(failure.DiagnosticKey, failure.Message, failure.ModIdentifier + ":Data/scene-patches.json");
    }
    internal class NativeCurrentWarnings : ICurrentWarnings {
        public IEnumerable<CurrentWarning> Current => MessageCollector.Shared == null ? Enumerable.Empty<CurrentWarning>() : MessageCollector.Shared.Messages.Where(m => !m.IsRemoved && m.Severity == MessageSeverity.Warning).Select(Snapshot).ToArray();
        internal static CurrentWarning Snapshot(DiagnosticMessage message) => new CurrentWarning(message, message.Source, message.DeduplicationKey, message.Originator, message.Description);
        public void Remove(CurrentWarning row) {
            var message = row.Token as DiagnosticMessage;
            if (message != null && MessageCollector.Shared != null && MessageCollector.Shared.Messages.Contains(message)) MessageCollector.Shared.RemoveMessage(message);
        }
    }
    // This hook never skips the native check. It records only warnings emitted by that invocation of the original method.
    internal static class NativeRepairHooks {
        const string Id = "crankyant.scene-patcher.diagnostics";
        static HarmonyScope harmony;
        static EntryPoint owner;
        static object graph;
        static object restoredMarker;
        static bool applying;
        static readonly HashSet<Component> checkedMarkers = new HashSet<Component>();
        internal static bool HasChecked(Component marker) => checkedMarkers.Contains(marker);
        // An intentional restoration must reach the game's check without reapplying the still-unsaved disk scene patch file.
        internal static void CheckRestoredBinding(object marker, Action nativeCheck) {
            var prior = restoredMarker; restoredMarker = marker;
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
        internal static void Install(EntryPoint value) {
            owner = value;
            try {
                harmony = HarmonyHost.Install(Id, patcher => {
                    var method = typeof(TrackMarker).GetMethod("OnEnable", BindingFlags.Instance | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
                    if (method == null || method.ReturnType != typeof(void)) throw new MissingMethodException("TrackMarker.OnEnable");
                    patcher.Patch(method, prefix: new HarmonyMethod(typeof(NativeRepairHooks), nameof(Before)), postfix: new HarmonyMethod(typeof(NativeRepairHooks), nameof(After)), finalizer: new HarmonyMethod(typeof(NativeRepairHooks), nameof(Finish)));
                });
            } catch (Exception e) { harmony = null; Error = "The patcher couldn't prepare to repair track markers before the game checks them: " + PatcherLog.Reason(e, useBaseException: true); }
            if (harmony == null) return;
            try {
                var relative = typeof(TrackRelativePosition);
                var method = relative.GetMethod("ObserveTrackGroup", Native.Flags, null, Type.EmptyTypes, null);
                if (method?.ReturnType != typeof(void) || relative.GetField("_marker", Native.Flags)?.FieldType != typeof(TrackMarker))
                    throw new MissingMemberException("TrackRelativePosition.ObserveTrackGroup or _marker");
                harmony.Patch(method, prefix: new HarmonyMethod(typeof(NativeRepairHooks), nameof(BeforeObserver)));
            } catch (Exception e) { PatcherLog.Warning("The patcher couldn't prepare track group observation before the game reads the binding: " + PatcherLog.Reason(e, useBaseException: true)); }
        }
        internal static void Reset() { warnings.Clear(); checkedMarkers.Clear(); graph = null; }
        internal static void Remove() { harmony?.Dispose(); harmony = null; owner = null; Reset(); }
        static string TryEarly(TrackMarker marker) {
            if (applying || marker == null || !marker.gameObject.scene.IsValid() || ReferenceEquals(restoredMarker, marker)) return null;
            if (!ReferenceEquals(graph, Graph.Shared)) { Reset(); graph = Graph.Shared; }
            if (Graph.Shared == null || !Graph.Shared.HasPopulatedCollections) return null;
            applying = true;
            try { return owner?.BeforeMarkerCheck(marker); }
            finally { applying = false; }
        }
        static void BeforeObserver(TrackRelativePosition __instance) {
            try {
                if (Application.isPlaying && !applying) TryEarly(Native.Read(__instance, "_marker") as TrackMarker);
            } catch (Exception e) { PatcherLog.Debug("Early track group observation deferred: " + PatcherLog.Reason(e)); }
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
                if (String.IsNullOrEmpty(marker.id) || Resources.FindObjectsOfTypeAll<TrackMarker>().Count(m => m != null && m.gameObject.scene.IsValid() && m.id == marker.id) != 1) return;
                var serialized = Native.Read(marker, "_location");
                var segment = Native.Read(serialized, "segmentId"); var distance = Convert.ToSingle(Native.Read(serialized, "distance"), CultureInfo.InvariantCulture);
                var state = new CheckState { Marker = marker, Reason = reason, Collector = MessageCollector.Shared,
                    Expected = "Track marker " + marker.id + " is not on the track at " + segment + " + " + distance.ToString("F1", CultureInfo.CurrentCulture) + "m and will have no effect." };
                if (state.Collector == null) return;
                state.Observe = message => {
                    if (message.Severity == MessageSeverity.Warning && message.Source == "System" && message.DeduplicationKey == marker.id && message.Originator == marker.name && message.Description == state.Expected)
                        state.Emitted.Add(NativePatchDiagnostics.Snapshot(message));
                };
                state.Collector.OnMessageAdded += state.Observe; state.Collector.OnMessageUpdated += state.Observe;
                __state = state;
            } catch { /* Readiness or attribution uncertainty leaves the game's diagnostic intact. */ }
        }
        static void After(TrackMarker __instance, CheckState __state, bool __runOriginal) {
            if (__runOriginal && __instance != null && Graph.Shared != null && ReferenceEquals(graph, Graph.Shared)) checkedMarkers.Add(__instance);
            if (__state == null) return;
            Detach(__state);
            if (!__runOriginal || __state.Marker == null || __state.Emitted.Count != 1) return;
            warnings.RemoveAll(w => ReferenceEquals(w.Warning.Token, __state.Emitted[0].Token));
            warnings.Add(new WarningAttribution(__state.Emitted[0], __state.Marker.gameObject, __state.Reason));
        }
        static void Detach(CheckState state) {
            if (state?.Collector == null) return;
            state.Collector.OnMessageAdded -= state.Observe; state.Collector.OnMessageUpdated -= state.Observe;
        }
        static Exception Finish(Exception __exception, CheckState __state) { Detach(__state); return __exception; }
    }
}
