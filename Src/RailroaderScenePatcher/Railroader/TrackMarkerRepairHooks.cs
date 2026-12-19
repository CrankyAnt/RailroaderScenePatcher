// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Game.Diagnostics;
using HarmonyLib;
using RailroaderScenePatcher.Core.Runtime;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Railroader;

internal sealed class MarkerCheckWatch
{
    MarkerCheckWatch(bool watched, string reason)
    {
        Watched = watched;
        Reason = reason;
    }

    internal static readonly MarkerCheckWatch None = new MarkerCheckWatch(false, "");

    internal static MarkerCheckWatch Because(string reason) => new MarkerCheckWatch(true, reason);

    internal bool Watched { get; }
    internal string Reason { get; }
}

internal static class TrackMarkerRepairHooks
{
    const string Id = "crankyant.scene-patcher.diagnostics";
    static HarmonyScope? harmony;
    static Func<TrackMarker, MarkerCheckWatch>? beforeCheck;
    static object? graph;
    static object? restoredMarker;
    static bool applying;
    static readonly HashSet<Component> checkedMarkers = new HashSet<Component>();
    static readonly List<WarningAttribution> warnings = new List<WarningAttribution>();

    internal static bool HasChecked(Component marker) => checkedMarkers.Contains(marker);

    internal static IEnumerable<WarningAttribution> Warnings => warnings.ToArray();
    internal static HookInstall Installation { get; private set; } = HookInstall.NotInstalled;

    internal static void CheckRestoredBinding(object marker, Action nativeCheck)
    {
        var prior = restoredMarker;
        restoredMarker = marker;
        try
        {
            nativeCheck();
        }
        finally
        {
            restoredMarker = prior;
        }
    }

    internal sealed class CheckState
    {
        internal readonly TrackMarker Marker;
        internal readonly string Reason,
            Expected;
        internal readonly MessageCollector Collector;
        internal readonly Action<DiagnosticMessage> Observe;
        internal readonly List<CurrentWarning> Emitted = new List<CurrentWarning>();

        internal CheckState(TrackMarker marker, string reason, string expected, MessageCollector collector)
        {
            Marker = marker;
            Reason = reason;
            Expected = expected;
            Collector = collector;
            Observe = Seen;
        }

        void Seen(DiagnosticMessage message)
        {
            if (
                message.Severity == MessageSeverity.Warning
                && message.Source == "System"
                && message.DeduplicationKey == Marker.id
                && message.Originator == Marker.name
                && message.Description == Expected
            )
                Emitted.Add(NativeCurrentWarnings.Snapshot(message));
        }
    }

    internal static void Install(Func<TrackMarker, MarkerCheckWatch> beforeMarkerCheck)
    {
        beforeCheck = beforeMarkerCheck;
        try
        {
            harmony = HarmonyHost.Install(Id, patcher =>
            {
                var method = HarmonyHost.FindMethod(typeof(TrackMarker), "OnEnable");
                if (method == null || method.ReturnType != typeof(void))
                    throw new MissingMethodException("TrackMarker.OnEnable");
                patcher.Patch(
                    method,
                    prefix: new HarmonyMethod(typeof(TrackMarkerRepairHooks), nameof(Before)),
                    postfix: new HarmonyMethod(typeof(TrackMarkerRepairHooks), nameof(After)),
                    finalizer: new HarmonyMethod(typeof(TrackMarkerRepairHooks), nameof(Finish))
                );
            });
            Installation = HookInstall.Installed;
        }
        catch (Exception e)
        {
            harmony = null;
            Installation = HookInstall.Failed(
                "The patcher couldn't prepare to repair track markers before the game checks them: "
                    + PatcherLog.Reason(e, useBaseException: true)
            );
        }
        if (harmony == null)
            return;
        try
        {
            var method = HarmonyHost.FindMethod(typeof(TrackRelativePosition), "ObserveTrackGroup");
            if (method?.ReturnType != typeof(void) || !TrackMarkerAccess.HasRelativeMarker)
                throw new MissingMemberException("TrackRelativePosition.ObserveTrackGroup or _marker");
            harmony.Patch(method, prefix: new HarmonyMethod(typeof(TrackMarkerRepairHooks), nameof(BeforeObserver)));
        }
        catch (Exception e)
        {
            PatcherLog.Warning(
                "The patcher couldn't set up early track marker repairs for track group checks: "
                    + PatcherLog.Reason(e, useBaseException: true)
            );
        }
    }

    internal static void Reset()
    {
        warnings.Clear();
        checkedMarkers.Clear();
        graph = null;
    }

    internal static void Remove()
    {
        harmony?.Dispose();
        harmony = null;
        beforeCheck = null;
        Reset();
        Installation = Installation.Removed();
    }

    static MarkerCheckWatch TryEarly(TrackMarker? marker)
    {
        if (applying || marker == null || !marker.gameObject.scene.IsValid() || ReferenceEquals(restoredMarker, marker))
            return MarkerCheckWatch.None;
        if (!ReferenceEquals(graph, Graph.Shared))
        {
            Reset();
            graph = Graph.Shared;
        }
        if (Graph.Shared == null || !Graph.Shared.HasPopulatedCollections)
            return MarkerCheckWatch.None;
        applying = true;
        try
        {
            return beforeCheck?.Invoke(marker) ?? MarkerCheckWatch.None;
        }
        finally
        {
            applying = false;
        }
    }

    static void BeforeObserver(TrackRelativePosition __instance)
    {
        try
        {
            if (Application.isPlaying && !applying)
                TryEarly(TrackMarkerAccess.RelativeMarker(__instance));
        }
        catch (Exception e)
        {
            PatcherLog.Debug("Early track group observation deferred: " + PatcherLog.Reason(e));
        }
    }

    static void Before(TrackMarker __instance, out CheckState? __state)
    {
        __state = null;
        if (ReferenceEquals(restoredMarker, __instance))
            return;
        try
        {
            var marker = __instance;
            if (marker == null || !marker.gameObject.scene.IsValid())
                return;
            var watch = TryEarly(marker);
            if (!watch.Watched)
                return;
            var location = marker.Location;
            if (location.HasValue && location.Value.IsValid)
                return;
            if (
                String.IsNullOrEmpty(marker.id)
                || Resources
                    .FindObjectsOfTypeAll<TrackMarker>()
                    .Count(m => m != null && m.gameObject.scene.IsValid() && m.id == marker.id) != 1
            )
                return;
            var serialized = TrackMarkerAccess.SerializedLocation(marker);
            var segment = serialized.segmentId;
            var distance = serialized.distance;
            var expected =
                "Track marker "
                + marker.id
                + " is not on the track at "
                + segment
                + " + "
                + distance.ToString("F1", CultureInfo.CurrentCulture)
                + "m and will have no effect.";
            var collector = MessageCollector.Shared;
            if (collector == null)
                return;
            var state = new CheckState(marker, watch.Reason, expected, collector);
            collector.OnMessageAdded += state.Observe;
            collector.OnMessageUpdated += state.Observe;
            __state = state;
        }
        catch { }
    }

    static void After(TrackMarker __instance, CheckState? __state, bool __runOriginal)
    {
        if (__runOriginal && __instance != null && Graph.Shared != null && ReferenceEquals(graph, Graph.Shared))
            checkedMarkers.Add(__instance);
        if (__state == null)
            return;
        Detach(__state);
        if (!__runOriginal || __state.Marker == null || __state.Emitted.Count != 1)
            return;
        warnings.RemoveAll(w => ReferenceEquals(w.Warning.Token, __state.Emitted[0].Token));
        warnings.Add(new WarningAttribution(__state.Emitted[0], __state.Marker.gameObject, __state.Reason));
    }

    static void Detach(CheckState? state)
    {
        if (state == null || state.Collector == null)
            return;
        state.Collector.OnMessageAdded -= state.Observe;
        state.Collector.OnMessageUpdated -= state.Observe;
    }

    static Exception? Finish(Exception? __exception, CheckState? __state)
    {
        Detach(__state);
        return __exception;
    }
}
