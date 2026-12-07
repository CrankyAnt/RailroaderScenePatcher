// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using HarmonyLib;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Session;

namespace RailroaderScenePatcher.Railroader {
    // Places the spawn points a new game reads before the mods' OnWorldLoad.
    internal static class NewGameStartHook {
        const string Id = "crankyant.scene-patcher.new-game-start";
        static HarmonyScope harmony;
        static PatcherLifecycle owner;
        internal static string Error { get; private set; }

        internal static void Install(PatcherLifecycle value) {
            owner = value;
            try {
                harmony = HarmonyHost.Install(Id, patcher => {
                    var method = TrackMarkerAccess.ApplyNewGameSetupMethod();
                    patcher.Patch(method, prefix: new HarmonyMethod(typeof(NewGameStartHook), nameof(Before)));
                });
            } catch (Exception e) {
                harmony = null;
                Error = "The patcher couldn't prepare to apply spawn point changes before a new game starts: " + PatcherLog.Reason(e, useBaseException: true);
            }
        }

        internal static void Remove() { harmony?.Dispose(); harmony = null; owner = null; }

        static void Before() {
            try { owner?.BeforeNewGameStart(); } catch { /* The game's own start stays. */ }
        }
    }
}
