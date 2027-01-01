// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RailroaderScenePatcher.Core.Runtime;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Railroader;

internal static class TrackMarkerRepairHooks
{
    const string Id = "crankyant.scene-patcher.diagnostics";
    static HarmonyScope? harmony;
    static Action<TrackMarker>? repairEarly;
    static Func<TrackMarker, bool>? awaitsModification;
    static Func<TrackMarker, bool>? skipsCheck;
    static object? graph;
    static object? restoredMarker;
    static bool applying;
    static readonly HashSet<Component> checkedMarkers = new HashSet<Component>();
    static readonly HashSet<TrackMarker> deferred = new HashSet<TrackMarker>();
    static readonly HashSet<TrackRelativePosition> deferredObservers = new HashSet<TrackRelativePosition>();

    internal static bool HasChecked(Component marker) => checkedMarkers.Contains(marker);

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

    internal static void RunDeferredChecks(Func<TrackMarker, bool> settled)
    {
        var markers = deferred.ToArray();
        deferred.Clear();
        foreach (var marker in markers)
        {
            if (marker == null || !marker.isActiveAndEnabled)
                continue;
            try
            {
                if (OnTrack(marker) || settled(marker))
                    continue;
            }
            catch (Exception e)
            {
                PatcherLog.Debug("Couldn't check a track marker after the load: " + PatcherLog.Reason(e));
            }
            try
            {
                CheckRestoredBinding(marker, () => TrackMarkerAccess.InvokeOnEnable(marker));
            }
            catch (Exception e)
            {
                PatcherLog.Warning(
                    "The game's check of track marker "
                        + marker.id
                        + " failed: "
                        + PatcherLog.Reason(e, useBaseException: true)
                );
            }
        }
        RunDeferredObservers();
    }

    static void RunDeferredObservers()
    {
        var observers = deferredObservers.ToArray();
        deferredObservers.Clear();
        foreach (var observer in observers)
        {
            try
            {
                if (observer != null && !TrackMarkerAccess.Observing(observer))
                    TrackMarkerAccess.ObserveGroup(observer);
            }
            catch (Exception e)
            {
                PatcherLog.Warning(
                    "The game's check of a marker's track group failed: " + PatcherLog.Reason(e, useBaseException: true)
                );
            }
        }
    }

    static bool OnTrack(TrackMarker marker) => marker.Location is { IsValid: true };

    internal static void Install(
        Action<TrackMarker> repairBeforeCheck,
        Func<TrackMarker, bool> awaitsModificationOf,
        Func<TrackMarker, bool> skipsCheckOf
    )
    {
        repairEarly = repairBeforeCheck;
        awaitsModification = awaitsModificationOf;
        skipsCheck = skipsCheckOf;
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
                    postfix: new HarmonyMethod(typeof(TrackMarkerRepairHooks), nameof(After))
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
            TrackMarkerAccess.RequireTrackMarkerMembers();
            var method = HarmonyHost.Method(typeof(TrackRelativePosition), "ObserveTrackGroup");
            harmony.Patch(method, prefix: new HarmonyMethod(typeof(TrackMarkerRepairHooks), nameof(BeforeObserver)));
        }
        catch (Exception e)
        {
            PatcherLog.Warning(
                "The patcher couldn't delay the game's track group checks: "
                    + PatcherLog.Reason(e, useBaseException: true)
            );
        }
    }

    internal static void Reset()
    {
        deferred.Clear();
        deferredObservers.Clear();
        checkedMarkers.Clear();
        graph = null;
    }

    internal static void Remove()
    {
        harmony?.Dispose();
        harmony = null;
        repairEarly = null;
        awaitsModification = null;
        skipsCheck = null;
        Reset();
        Installation = Installation.Removed();
    }

    static bool EnterGraph()
    {
        var current = Graph.Shared;
        if (current == null || !current.HasPopulatedCollections)
            return false;
        if (!ReferenceEquals(graph, current))
        {
            Reset();
            graph = current;
        }
        return true;
    }

    static void TryEarly(TrackMarker marker)
    {
        if (applying)
            return;
        applying = true;
        try
        {
            repairEarly?.Invoke(marker);
        }
        catch (Exception e)
        {
            PatcherLog.Debug("Couldn't change a track marker before the game's check: " + PatcherLog.Reason(e));
        }
        finally
        {
            applying = false;
        }
    }

    static bool AwaitsRepair(TrackMarker marker) => !OnTrack(marker) && awaitsModification?.Invoke(marker) == true;

    static bool BeforeObserver(TrackRelativePosition __instance)
    {
        try
        {
            var marker = TrackMarkerAccess.RelativeMarker(__instance);
            if (marker == null || !marker.gameObject.scene.IsValid() || !EnterGraph() || !AwaitsRepair(marker))
                return true;
            deferredObservers.Add(__instance);
            return false;
        }
        catch (Exception e)
        {
            PatcherLog.Debug("Couldn't put off the game's track group check: " + PatcherLog.Reason(e));
            return true;
        }
    }

    static bool Before(TrackMarker __instance)
    {
        if (ReferenceEquals(restoredMarker, __instance))
            return true;
        try
        {
            if (__instance == null || !__instance.gameObject.scene.IsValid() || !EnterGraph())
                return true;
            TryEarly(__instance);
            if (skipsCheck?.Invoke(__instance) == true)
                return false;
            if (!AwaitsRepair(__instance))
                return true;
            deferred.Add(__instance);
            return false;
        }
        catch (Exception e)
        {
            PatcherLog.Debug("Couldn't put off the game's track marker check: " + PatcherLog.Reason(e));
            return true;
        }
    }

    static void After(TrackMarker __instance, bool __runOriginal)
    {
        if (!__runOriginal || __instance == null)
            return;
        deferred.Remove(__instance);
        if (Graph.Shared != null && ReferenceEquals(graph, Graph.Shared))
            checkedMarkers.Add(__instance);
    }
}
