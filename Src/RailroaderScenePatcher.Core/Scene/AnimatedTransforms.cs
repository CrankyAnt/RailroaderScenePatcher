// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;

namespace RailroaderScenePatcher.Core.Scene {
    // The transforms the game moves while running, which are no parts (Railroader 0.6.3, matches GroupWorld.AddDriven).
    public static class AnimatedTransforms {
        // KeyValueBoolAnimator animates at runtime.
        public static readonly IReadOnlyList<string> Animators = Array.AsReadOnly(new[] { "RollingStock.Controls.KeyValueBoolAnimator" });

        // Component fields referencing transforms driven every frame.
        public static readonly IReadOnlyList<DrivenField> DrivenFields = Array.AsReadOnly(new[] {
            new DrivenField("RollingStock.GaugeNeedle", "needle"),
            new DrivenField("Effects.LanternController", "filamentRenderer"),
        });

        public static bool Animates(IEnumerable<string> components) =>
            components != null && components.Any(type => type != null && Animators.Contains(type));
    }
}
