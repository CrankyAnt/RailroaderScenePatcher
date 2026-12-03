// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using Track.Crossings;
using UnityEngine;

namespace RailroaderScenePatcher.Families.Crossings {
    internal sealed class CrossingBellChoiceWorld : ICrossingBellChoiceWorld {
        readonly CrossingBells bells;
        readonly string bellsUnavailable;
        internal CrossingBellChoiceWorld() {
            try { bells = new CrossingBells(); }
            catch (Exception e) {
                bellsUnavailable = "crossing bells are unavailable on this game build";
                PatcherLog.Debug(() => "Crossing bell capability check failed: " + e);
            }
        }
        internal string BellsUnavailable => bellsUnavailable;
        internal Action<GameObject> ReconfigureBell => bells == null ? (Action<GameObject>)null : bells.ReconfigureNative;
        internal Action<string, string, string> Warn { set { if (bells != null) bells.Warn = value; } }
        bool CanChooseBell(GameObject destination) => bells != null && destination != null && destination.scene.IsValid() && destination.scene.isLoaded && destination.GetComponents<GradeCrossingController>().Length == 1;
        public string BellDefinition(object target) => target is GameObject destination && CanChooseBell(destination) ? bells.Selected(destination) : null;
        public void CheckBellDefinition(object target, string identifier) {
            if (!(target is GameObject destination) || !CanChooseBell(destination)) throw new InvalidOperationException("Crossing bell sounds are unavailable for this controller.");
            bells.CheckChoice(destination, identifier);
        }
        public void SetBellDefinition(object target, string identifier) {
            if (target is GameObject destination && CanChooseBell(destination)) bells.Select(destination, identifier);
            else if (identifier != null) throw new InvalidOperationException("Crossing bell sounds are unavailable for this controller.");
        }
        public IReadOnlyList<CrossingBellOption> BellOptions(object target) => target is GameObject destination && CanChooseBell(destination)
            ? bells.Options(destination) : Array.Empty<CrossingBellOption>();
    }
}
