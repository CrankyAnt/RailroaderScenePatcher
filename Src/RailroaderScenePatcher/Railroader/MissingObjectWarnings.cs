// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Game.Progression;
using HarmonyLib;
using RailroaderScenePatcher.Core.Runtime;
using UI.Diagnostics;

namespace RailroaderScenePatcher.Railroader;

internal static class MissingObjectWarnings
{
    const string Id = "crankyant.scene-patcher.missing-objects";
    static readonly bool hasAutoShow = MemberCheck.Field<MessageLogWindow>("_autoShowPending", typeof(bool));
    static HarmonyScope? harmony;
    static MethodInfo? check;
    static Func<string, bool>? accountsFor;
    static bool worldLoaded;
    static bool silenced;
    static readonly List<object[]> deferred = new();
    static readonly Dictionary<(MapFeature Feature, string Key), bool> accounted = new();
    static readonly NativeCurrentWarnings warnings = new();
    static readonly LogOnce failures = new();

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

    internal static void Silence(Action change)
    {
        silenced = true;
        try
        {
            change();
        }
        finally
        {
            silenced = false;
        }
    }

    internal static void RunDeferredChecks()
    {
        worldLoaded = true;
        var checks = deferred.ToArray();
        deferred.Clear();
        foreach (var arguments in checks)
            RunCheck(arguments);
    }

    static void RunCheck(params object[] arguments)
    {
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

    internal static void FollowEdits()
    {
        foreach (var pair in accounted.ToArray())
        {
            var (feature, key) = pair.Key;
            if (feature == null || Accounts(key) is var now && now == pair.Value)
                continue;
            accounted[pair.Key] = now;
            if (now)
                try
                {
                    Withdraw(feature, key);
                }
                catch (Exception e)
                {
                    PatcherLog.Warning(
                        "The patcher couldn't remove the missing-object warning for a map feature: "
                            + PatcherLog.Reason(e, useBaseException: true)
                    );
                }
            else if (hasAutoShow)
                RestoreWithoutOpeningLog(feature, key);
            else
                RunCheck(feature, key);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void RestoreWithoutOpeningLog(MapFeature feature, string key)
    {
        var log = MessageLogWindow.Shared;
        var opens = log != null && log._autoShowPending;
        RunCheck(feature, key);
        if (log != null)
            log._autoShowPending = opens;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Withdraw(MapFeature feature, string key)
    {
        var shown = "map-feature-object/" + feature.identifier + "/" + key;
        foreach (var warning in warnings.Current.Where(row => row.Source == "System" && row.Key == shown))
            warnings.Remove(warning);
    }

    internal static void Reset()
    {
        worldLoaded = false;
        deferred.Clear();
        accounted.Clear();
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
        if (silenced)
            return false;
        if (!worldLoaded)
        {
            deferred.Add(new object[] { feature, key });
            return false;
        }
        return !(accounted[(feature, key)] = Accounts(key));
    }

    static bool Accounts(string key)
    {
        try
        {
            return accountsFor?.Invoke(key) == true;
        }
        catch (Exception e)
        {
            failures.Debug(key, () =>
                "Couldn't check whether a missing object is replaced or removed: " + PatcherLog.Reason(e)
            );
            return false;
        }
    }
}
