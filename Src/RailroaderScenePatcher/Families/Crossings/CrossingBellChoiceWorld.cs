// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Session;
using Track.Crossings;
using UnityEngine;

namespace RailroaderScenePatcher.Families.Crossings {
    // The bell sound choice of one crossing controller; refuses every choice when the game build has no crossing bells.
    internal sealed class CrossingBellChoiceWorld : ICrossingBellChoiceWorld {
        const string NoBellSounds = "Crossing bell sounds are unavailable for this controller.";

        readonly CrossingBells bells;

        internal CrossingBellChoiceWorld() {
            try {
                bells = new CrossingBells();
            } catch (Exception e) {
                BellsUnavailable = "crossing bells are unavailable on this game build";
                PatcherLog.Debug(() => $"Crossing bell capability check failed: {e}");
            }
        }

        internal string BellsUnavailable { get; }

        internal Action<GameObject> ReconfigureBell => bells == null ? (Action<GameObject>)null : bells.ReconfigureNative;

        public string BellDefinition(object target) => CanChooseBell(target, out var destination) ? bells.Selected(destination) : null;

        public void CheckBellDefinition(object target, string identifier) {
            if (!CanChooseBell(target, out var destination)) throw new InvalidOperationException(NoBellSounds);
            bells.CheckChoice(destination, identifier);
        }

        public void SetBellDefinition(object target, string identifier) {
            if (CanChooseBell(target, out var destination)) bells.Select(destination, identifier);
            else if (identifier != null) throw new InvalidOperationException(NoBellSounds);
        }

        public IReadOnlyList<CrossingBellOption> BellOptions(object target) =>
            CanChooseBell(target, out var destination) ? bells.Options(destination) : Array.Empty<CrossingBellOption>();

        // A bell can be chosen for a loaded object that holds exactly one crossing controller.
        bool CanChooseBell(object target, out GameObject destination) {
            destination = target as GameObject;
            if (bells == null || !SceneHierarchy.Loaded(destination)) return false;
            return destination.GetComponents<GradeCrossingController>().Length == 1;
        }
    }
}
