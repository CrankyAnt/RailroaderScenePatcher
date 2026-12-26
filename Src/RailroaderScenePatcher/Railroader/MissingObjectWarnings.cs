// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Reflection;
using Game.Progression;
using HarmonyLib;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Railroader;

internal static class MissingObjectWarnings
{
    const string Id = "crankyant.scene-patcher.missing-objects";
    static HarmonyScope? harmony;
    static MethodInfo? check;
    static Func<string, bool>? accountsFor;
    static bool worldLoaded;
    static readonly List<object[]> deferred = new();

    internal static HookInstall Installation { get; private set; } = HookInstall.NotInstalled;

    internal static void Install(Func<string, bool> accountsForMissing)
    {
        accountsFor = accountsForMissing;
        try
        {
            harmony = HarmonyHost.Install(Id, patcher =>
            {
                check = HarmonyHost.Method(
                    typeof(MapFeatureManager),
                    "WarnIfUnknownMapObject",
                    typeof(MapFeature),
                    typeof(string)
                );
                patcher.Patch(check, prefix: new HarmonyMethod(typeof(MissingObjectWarnings), nameof(Before)));
            });
            Installation = HookInstall.Installed;
        }
        catch (Exception e)
        {
            harmony = null;
            Installation = HookInstall.Failed(
                "The patcher couldn't prepare to check which objects of a milestone are replaced or removed: "
                    + PatcherLog.Reason(e, useBaseException: true)
            );
        }
    }

    internal static void RunDeferredChecks()
    {
        worldLoaded = true;
        var checks = deferred.ToArray();
        deferred.Clear();
        foreach (var arguments in checks)
            try
            {
                check?.Invoke(null, arguments);
            }
            catch (Exception e)
            {
                PatcherLog.Warning(
                    "The game's check for missing objects of a map feature failed: "
                        + PatcherLog.Reason(e, useBaseException: true)
                );
            }
    }

    internal static void Reset()
    {
        worldLoaded = false;
        deferred.Clear();
    }

    internal static void Remove()
    {
        harmony?.Dispose();
        harmony = null;
        check = null;
        accountsFor = null;
        Reset();
        Installation = Installation.Removed();
    }

    static bool Before(MapFeature feature, string key)
    {
        if (!worldLoaded)
        {
            deferred.Add(new object[] { feature, key });
            return false;
        }
        try
        {
            return accountsFor?.Invoke(key) != true;
        }
        catch (Exception e)
        {
            PatcherLog.Debug("Couldn't check whether a missing object is replaced or removed: " + PatcherLog.Reason(e));
            return true;
        }
    }
}
