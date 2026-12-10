// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;

namespace RailroaderScenePatcher.Core.Scene {
    public sealed class SceneClass {
        internal SceneClass(string category, string? kind, bool recognised = true) { Category = category; Kind = kind; Recognised = recognised; }
        public string Category { get; }
        public string? Kind { get; }
        public bool Recognised { get; }
        public override string ToString() => Kind == null ? Category : Category + " / " + Kind;
    }

    // Technical object families governing edit behavior.
    public static class SceneFamilies {
        public const string SceneObject = SceneObjectRules.Family, ChildObject = SceneObjectRules.ChildFamily, TrackMarker = "Generic track marker", Milepost = "Milepost", LocationSign = "Location sign",
            CrossingController = ObjectMarkingGeometry.ControllerFamily, CrossingPad = "Crossing pad marker", CrossingMast = ExistingEquipmentScene.MastFamily, CrossingBell = ExistingEquipmentScene.BellFamily,
            TrackSpan = "Track span", Bridge = SceneObjectCategories.BridgeFamily, BridgeConstruction = SceneObjectCategories.ConstructionFamily,
            SpawnPoint = SpawnPoints.Family, StarterPlacement = StarterPlacements.Family, StationMapIcon = StationMapIconRules.Family;
        public static readonly IReadOnlyList<string> Crossing = Array.AsReadOnly(new[] { CrossingController, CrossingMast, CrossingBell, CrossingPad, TrackSpan });
        public static string Name(FamilyId family) => family.ToFamilyName();
        public static FamilyId Parse(string family) => FamilyDescriptors.ByName(family)?.Id ?? FamilyId.None;
        // Keep unreadable markers (null type) as Generic track marker so the inventory exposes why they cannot be edited.
        public static string OfMarker(string? markerType, bool crossingPad) =>
            crossingPad ? CrossingPad : markerType == null || markerType == "Generic" ? TrackMarker : null;
    }

    public static class SceneClassification {
        public const string TrackMarker = "Track marker", SpawnPoint = SceneFamilies.SpawnPoint, StarterPlacement = "Starter placement", StationMapIcon = SceneFamilies.StationMapIcon;
        public const string Mileposts = "Mileposts";
        public const string LocationSigns = "Location signs", OtherSigns = "Other signs";
        public const string ProtectedCrossings = "Crossings with signals", UnprotectedCrossings = "Crossings without signals";
        public const string LakeSurfaces = "Lake surfaces", StoragePiles = "Storage piles", LogPonds = "Log ponds";
        public const string LocPrefix = "Loc:";

        public static SceneClass Class(string category, string? kind) => new SceneClass(category, kind, category != SceneObjectCategories.Unclassified);

        // Name-free fallback: a visible generic track marker is a sign, a scene object goes through the trait rules.
        internal static SceneClass Fallback(IHierarchyNode? node, string family, SceneTraits? traits) {
            if (SceneFamilies.Parse(family) == FamilyId.TrackMarker) return (node == null ? null : SceneObjectRules.MarkerSign(node)) ?? Class(TrackMarker, null);
            return (traits == null ? null : TraitRules.Decide(traits).Class) ?? Class(SceneObjectCategories.Unclassified, null);
        }
    }
}
