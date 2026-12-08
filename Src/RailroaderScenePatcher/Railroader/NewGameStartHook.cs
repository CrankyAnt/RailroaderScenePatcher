// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using Game.State;
using Game;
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
                    var method = HarmonyHost.FindMethod(typeof(StateManager), nameof(StateManager.ApplyNewGameSetup), typeof(NewGameSetup));
                    if (method == null || method.ReturnType != typeof(void))
                        throw new MissingMethodException("StateManager.ApplyNewGameSetup");
                    patcher.Patch(method, prefix: new HarmonyMethod(typeof(NewGameStartHook), nameof(Before)));
                });
            } catch (Exception e) {
                harmony = null;
                var reason = PatcherLog.Reason(e, useBaseException: true);
                Error = $"The patcher couldn't prepare to apply spawn point changes before a new game starts: {reason}";
            }
        }

        internal static void Remove() {
            harmony?.Dispose();
            harmony = null;
            owner = null;
        }

        static void Before() {
            try { owner?.BeforeNewGameStart(); } catch { /* The game's own start stays. */ }
        }
    }
}
