// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core.Scene {
    // Which families frame their whole object, and which of its members count toward that frame.
    public static class WholeFraming {
        public const string ControllerFamily = "Grade crossing controller";

        // Whole-framed roots (scene-object groups, crossing controllers, controllerless crossings) aggregate descendant renderers.
        public static bool FramesWhole(string family) => FamilyDescriptors.ByName(family)?.FramesWhole == true;

        // Crossing controllers and crossing objects exclude TrackMarker (whistle signs) and TrackSpan (invisible spans) from whole framing.
        public static bool WholeCounts(string family, IEnumerable<string> families) {
            var id = SceneFamilies.Parse(family);
            var crossing = id == FamilyId.CrossingController || id == FamilyId.CrossingObject;
            if (!crossing || families == null) return true;
            return !families.Any(IsLeftOut);
        }

        static bool IsLeftOut(string family) {
            var member = SceneFamilies.Parse(family);
            return member == FamilyId.TrackMarker || member == FamilyId.TrackSpan;
        }
    }
}
