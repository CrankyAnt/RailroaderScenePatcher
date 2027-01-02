// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Game;
using Game.Events;
using HarmonyLib;
using Helpers;
using RailroaderScenePatcher.Core.Runtime;
using Track.Data;
using UnityEngine;

namespace RailroaderScenePatcher.Railroader;

internal static class HiddenMapObjects
{
    const string Id = "crankyant.scene-patcher.hidden-map-objects";
    static readonly HashSet<string> names = new(StringComparer.Ordinal);
    static readonly Dictionary<string, GameObject> hidden = new(StringComparer.Ordinal);
    static IObjectVisibility? visibility;
    static HarmonyScope? harmony;

    internal static bool MapIsUnloading { get; private set; }
    internal static HookInstall Installation { get; private set; } = HookInstall.NotInstalled;

    internal static void Install(IObjectVisibility by)
    {
        MapIsUnloading = false;
        Remove();
        visibility = by;
        var unload = EventBus.Subscribe<MapWillUnloadEvent>(_ => MapIsUnloading = true);
        try
        {
            harmony = HarmonyHost.Install(Id, Patch, unload.Dispose);
            Installation = HookInstall.Installed;
        }
        catch (Exception e)
        {
            unload.Dispose();
            Installation = HookInstall.Failed(
                "Scene Patcher can't hide objects and ground in this version of the game: "
                    + PatcherLog.Reason(e, useBaseException: true)
            );
        }
    }

    static void Patch(Harmony patcher)
    {
        MemberCheck.Require(
            MemberCheck.Property<MapObjectManager>("Root", typeof(GameObject)),
            typeof(MapObjectManager),
            "Root"
        );
        MemberCheck.Require(
            MemberCheck.Property<MapObjectActivation>("Key", typeof(string)),
            typeof(MapObjectActivation),
            "Key"
        );
        patcher.Patch(
            HarmonyHost.Method(
                typeof(MapObjectSpawner),
                nameof(MapObjectSpawner.SpawnOne),
                typeof(GameObject),
                typeof(string),
                typeof(MapObjectDTO)
            ),
            postfix: new HarmonyMethod(typeof(HiddenMapObjects), nameof(AfterSpawn))
        );
        patcher.Patch(
            HarmonyHost.Method(typeof(RiverBuilder), nameof(RiverBuilder.BuildSpline)),
            postfix: new HarmonyMethod(typeof(HiddenMapObjects), nameof(AfterBuildSpline))
        );
    }

    internal static void Remove()
    {
        names.Clear();
        try
        {
            if (!MapIsUnloading)
                ShowUnnamed();
        }
        finally
        {
            harmony?.Dispose();
            harmony = null;
            Installation = Installation.Removed();
        }
    }

    internal static void Hide(IEnumerable<string> ids)
    {
        names.Clear();
        names.UnionWith(ids);
        ShowUnnamed();
        var root = MapObjectManager.Shared?.Root;
        if (root == null)
            return;
        foreach (Transform child in root.transform)
            if (
                child.TryGetComponent<MapObjectActivation>(out var spawned)
                && names.Contains(spawned.Key)
                && !(hidden.TryGetValue(spawned.Key, out var known) && known == child.gameObject)
            )
                HideSpawned(spawned.Key, child.gameObject);
    }

    internal static void Refresh() => visibility?.Refresh();

    static void ShowUnnamed()
    {
        foreach (var name in hidden.Keys.Where(name => !names.Contains(name)).ToArray())
        {
            visibility?.Show(hidden[name]);
            hidden.Remove(name);
        }
    }

    static void HideSpawned(string name, GameObject spawned)
    {
        if (hidden.TryGetValue(name, out var before))
            visibility?.Show(before);
        hidden[name] = spawned;
        visibility?.Hide(spawned);
    }

    static void AfterSpawn(string __1, GameObject __result)
    {
        if (__result == null || !names.Contains(__1))
            return;
        try
        {
            HideSpawned(__1, __result);
        }
        catch (Exception e)
        {
            StaysVisible(e);
        }
    }

    static void AfterBuildSpline(RiverBuilder __instance)
    {
        if (hidden.Count == 0)
            return;
        var spawned = __instance.GetComponentInParent<MapObjectActivation>(true);
        if (spawned == null || !hidden.ContainsValue(spawned.gameObject))
            return;
        try
        {
            visibility?.Hide(spawned.gameObject);
        }
        catch (Exception e)
        {
            StaysVisible(e);
        }
    }

    static void StaysVisible(Exception e) =>
        PatcherLog.Warning("An object tied to a hidden mod feature is still visible.", ReportTo.PatcherAuthor, e);
}
