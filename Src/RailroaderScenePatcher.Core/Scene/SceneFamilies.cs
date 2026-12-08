// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;

namespace RailroaderScenePatcher.Core.Scene {
    // Technical object families governing edit behavior.
    public static class SceneFamilies {
        public const string SceneObject = SceneObjectRules.Family;
        public const string ChildObject = SceneObjectRules.ChildFamily;
        public const string TrackMarker = "Generic track marker";
        public const string Milepost = "Milepost";
        public const string LocationSign = "Location sign";
        public const string CrossingController = "Grade crossing controller";
        public const string CrossingPad = "Crossing pad marker";
        public const string CrossingMast = ExistingEquipmentScene.MastFamily;
        public const string CrossingBell = ExistingEquipmentScene.BellFamily;
        public const string TrackSpan = "Track span";
        public const string Bridge = SceneObjectCategories.BridgeFamily;
        public const string BridgeConstruction = SceneObjectCategories.ConstructionFamily;
        public const string SpawnPoint = SpawnPoints.Family;
        public const string StarterPlacement = StarterPlacements.Family;
        public const string StationMapIcon = StationMapIconRules.Family;

        public static readonly IReadOnlyList<string> Crossing =
            Array.AsReadOnly(new[] { CrossingController, CrossingMast, CrossingBell, CrossingPad, TrackSpan });

        public static FamilyId Parse(string family) => FamilyDescriptors.ByName(family)?.Id ?? FamilyId.None;

        // Keep unreadable markers (null type) as Generic track marker so the inventory exposes why they cannot be edited.
        public static string OfMarker(string markerType, bool crossingPad) {
            if (crossingPad) return CrossingPad;
            return markerType == null || markerType == "Generic" ? TrackMarker : null;
        }

        // Whole-framed roots (scene-object groups, crossing controllers, controllerless crossings) aggregate descendant renderers.
        public static bool FramesWhole(string family) => FamilyDescriptors.ByName(family)?.FramesWhole == true;

        // Crossing controllers and crossing objects exclude TrackMarker (whistle signs) and TrackSpan (invisible spans) from whole framing.
        public static bool WholeCounts(string family, IEnumerable<string> families) {
            var id = Parse(family);
            var crossing = id == FamilyId.CrossingController || id == FamilyId.CrossingObject;
            if (!crossing || families == null) return true;
            return !families.Any(LeftOutOfWhole);
        }

        static bool LeftOutOfWhole(string family) {
            var member = Parse(family);
            return member == FamilyId.TrackMarker || member == FamilyId.TrackSpan;
        }
    }
}
