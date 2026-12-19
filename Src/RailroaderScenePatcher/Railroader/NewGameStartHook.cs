// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using HarmonyLib;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Railroader;

internal static class NewGameStartHook
{
    const string Id = "crankyant.scene-patcher.new-game-start";
    static HarmonyScope? harmony;
    static Action? beforeStart;
    internal static HookInstall Installation { get; private set; } = HookInstall.NotInstalled;

    internal static void Install(Action beforeNewGameStart)
    {
        beforeStart = beforeNewGameStart;
        try
        {
            harmony = HarmonyHost.Install(Id, patcher =>
            {
                var method = TrackMarkerAccess.ApplyNewGameSetupMethod();
                patcher.Patch(method, prefix: new HarmonyMethod(typeof(NewGameStartHook), nameof(Before)));
            });
            Installation = HookInstall.Installed;
        }
        catch (Exception e)
        {
            harmony = null;
            Installation = HookInstall.Failed(
                "The patcher couldn't prepare to apply spawn point changes before a new game starts: "
                    + PatcherLog.Reason(e, useBaseException: true)
            );
        }
    }

    internal static void Remove()
    {
        harmony?.Dispose();
        harmony = null;
        beforeStart = null;
        Installation = Installation.Removed();
    }

    static void Before()
    {
        try
        {
            beforeStart?.Invoke();
        }
        catch { }
    }
}
