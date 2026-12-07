// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Editing;

namespace RailroaderScenePatcher.Core.Runtime {
    // Why a target does not name exactly one object in the loaded map, in the words the modder reads.
    public static class TargetResolution {
        public const string TargetMissing = "This target doesn't match any object in the loaded map.";
        public const string TargetMissingAction =
            "Select the intended object in Scene Patcher. Compare Identity on the Object tab with scene, path, and component in the file. "
            + "Correct the target or remove the modification.";
        public const string TargetAmbiguous = "This target matches more than one object in the loaded map.";
        public const string TargetAmbiguousAction = WindowGuidance.UseSpecificTarget;

        internal static bool Missing(IReadOnlyList<object> matches) =>
            matches == null || matches.Count == 0 || (matches.Count == 1 && matches[0] == null);

        // Missing or ambiguous result, null when exactly one object matches.
        internal static string Unresolved(IReadOnlyList<object> matches) {
            if (Missing(matches)) return TargetMissing;
            return matches.Count == 1 ? null : TargetAmbiguous;
        }

        // The unresolved result followed by what the modder can do about it in the file.
        internal static string WithAction(string unresolved) {
            var action = unresolved == TargetMissing ? TargetMissingAction : TargetAmbiguousAction;
            return $"{unresolved} {action}";
        }

        // Refusal for an inspected object: the modder picked it, so name it and say why the patcher can't hold on to it.
        public static string InspectedShared(TargetIdentity identity, int matches) {
            var others = matches > 2 ? $"{matches - 1} other objects in the loaded map have" : "Another object in the loaded map has";
            return $"{others} the same name and path as the inspected object, {identity?.Path}, "
                + $"so the patcher can't tell which one to change. {WindowGuidance.ClickRefreshAndInspect} "
                + "If it's still refused, this object can only be inspected.";
        }

        // Missing or shared result for an inspected object, null when exactly one object matches.
        public static string InspectedUnresolved(TargetIdentity identity, IReadOnlyList<object> matches) {
            if (Missing(matches)) return TargetMissing;
            return matches.Count == 1 ? null : InspectedShared(identity, matches.Count);
        }
    }
}
