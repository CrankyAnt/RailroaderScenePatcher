// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Runtime;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    // Takes the game switch's OnEnable and OnDisable writes for a diverted game-switched object and passes them on.
    internal sealed class SwitchStandIn : MonoBehaviour {
        // Repeated switch failures are logged once, not every frame.
        static readonly LogOnce failures = new LogOnce();

        internal Action<bool> Changed;
        internal string Path;

        void OnEnable() => Forward(true);

        void OnDisable() => Forward(false);

        void Forward(bool active) {
            try {
                Changed?.Invoke(active);
            } catch (Exception e) {
                Failed(e);
            }
        }

        void Failed(Exception e) {
            var message = PatcherLog.Reason(e, useBaseException: true).TrimEnd('.');
            var subject = Path ?? "A scene object";
            failures.Warning(
                $"{Path}|{message}",
                $"{subject} may not turn on or off when progression, a map feature or track construction switches it, "
                + $"because the patcher couldn't pass the change on: {message}. {PatcherLog.ReportToAuthor}");
        }
    }
}
