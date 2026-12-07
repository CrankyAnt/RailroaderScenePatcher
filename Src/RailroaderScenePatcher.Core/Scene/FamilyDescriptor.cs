// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Scene {
    // Authoritative static metadata for one scene-object family. Dynamic per-target rules (such as the
    // legacy Sylva board version exception or node-driven classification) live alongside their domain rules.
    public sealed class FamilyDescriptor {
        internal FamilyDescriptor(
            FamilyId id,
            string name,
            string component,
            string structure = null,
            string minimumVersion = null,
            bool matchesComponentWithoutStructure = false,
            string sceneCategory = null,
            string sceneSubcategory = null,
            bool framesWhole = false,
            bool holdsBinding = false,
            bool usesTrackPoint = false,
            int crossingRank = 5,
            bool isSceneObjectGroup = false,
            bool isCrossingEquipment = false) {
            Id = id;
            Name = name;
            Component = component;
            Structure = structure;
            MinimumVersion = minimumVersion;
            MatchesComponentWithoutStructure = matchesComponentWithoutStructure;
            SceneCategory = sceneCategory;
            SceneSubcategory = sceneSubcategory;
            FramesWhole = framesWhole;
            HoldsBinding = holdsBinding;
            UsesTrackPoint = usesTrackPoint;
            CrossingRank = crossingRank;
            IsSceneObjectGroup = isSceneObjectGroup;
            IsCrossingEquipment = isCrossingEquipment;
        }

        public FamilyId Id { get; }
        public string Name { get; }
        public string Component { get; }
        public string Structure { get; }
        public string MinimumVersion { get; }
        public bool MatchesComponentWithoutStructure { get; }
        public string SceneCategory { get; }
        public string SceneSubcategory { get; }
        public bool FramesWhole { get; }
        public bool HoldsBinding { get; }
        public bool UsesTrackPoint { get; }
        public int CrossingRank { get; }
        public bool IsSceneObjectGroup { get; }
        public bool IsCrossingEquipment { get; }
    }

    public static class FamilyDescriptors {
        public static readonly IReadOnlyList<FamilyDescriptor> All = Array.AsReadOnly(new[] {
            new FamilyDescriptor(
                FamilyId.SceneObject,
                SceneFamilies.SceneObject,
                SceneObjects.ComponentType,
                SceneObjects.Structure,
                SceneObjects.RequiredVersion,
                framesWhole: true,
                isSceneObjectGroup: true),
            new FamilyDescriptor(
                FamilyId.ChildObject,
                SceneFamilies.ChildObject,
                ChildObjects.ComponentType,
                ChildObjects.Structure,
                ChildObjects.RequiredVersion,
                framesWhole: true,
                isSceneObjectGroup: true),
            new FamilyDescriptor(
                FamilyId.TrackMarker,
                SceneFamilies.TrackMarker,
                TargetKeys.MarkerComponent,
                TrackMarkerScene.Structure,
                TrackMarkerScene.RequiredVersion,
                matchesComponentWithoutStructure: true,
                holdsBinding: true),
            new FamilyDescriptor(
                FamilyId.Milepost,
                SceneFamilies.Milepost,
                MilepostScene.Component,
                MilepostScene.Structure,
                MilepostScene.RequiredVersion,
                matchesComponentWithoutStructure: true,
                sceneCategory: SceneObjectCategories.Signs,
                sceneSubcategory: SceneClassification.Mileposts,
                holdsBinding: true),
            new FamilyDescriptor(
                FamilyId.LocationSign,
                SceneFamilies.LocationSign,
                LocationSigns.CullerType,
                LocationSigns.Structure,
                sceneCategory: SceneObjectCategories.Signs,
                sceneSubcategory: SceneClassification.LocationSigns),
            new FamilyDescriptor(
                FamilyId.CrossingController,
                SceneFamilies.CrossingController,
                CrossingCoverageScene.ComponentType,
                CrossingCoverageScene.Structure,
                CrossingCoverageScene.RequiredVersion,
                matchesComponentWithoutStructure: true,
                sceneCategory: SceneObjectCategories.GradeCrossing,
                framesWhole: true),
            new FamilyDescriptor(
                FamilyId.CrossingPad,
                SceneFamilies.CrossingPad,
                TargetKeys.MarkerComponent,
                CrossingPadScene.Structure,
                CrossingPadScene.RequiredVersion,
                sceneCategory: SceneObjectCategories.GradeCrossing,
                holdsBinding: true,
                crossingRank: 4,
                isCrossingEquipment: true),
            new FamilyDescriptor(
                FamilyId.CrossingMast,
                SceneFamilies.CrossingMast,
                ExistingEquipmentScene.MastComponent,
                ExistingEquipmentScene.MastStructure,
                ExistingEquipmentScene.RequiredVersion,
                sceneCategory: SceneObjectCategories.GradeCrossing,
                crossingRank: 0,
                isCrossingEquipment: true),
            new FamilyDescriptor(
                FamilyId.CrossingBell,
                SceneFamilies.CrossingBell,
                ExistingEquipmentScene.BellComponent,
                ExistingEquipmentScene.BellStructure,
                ExistingEquipmentScene.RequiredVersion,
                sceneCategory: SceneObjectCategories.GradeCrossing,
                crossingRank: 2,
                isCrossingEquipment: true),
            new FamilyDescriptor(
                FamilyId.TrackSpan,
                SceneFamilies.TrackSpan,
                "Track.TrackSpan",
                crossingRank: 6),
            new FamilyDescriptor(
                FamilyId.Bridge,
                SceneFamilies.Bridge,
                CullerTypes.RendererCuller,
                BridgeScene.Structure,
                VersionRequirement.Delivery,
                sceneCategory: SceneObjectCategories.Bridge,
                sceneSubcategory: SceneObjectCategories.RailBridges),
            new FamilyDescriptor(
                FamilyId.BridgeConstruction,
                SceneFamilies.BridgeConstruction,
                ConstructionSceneryScene.ComponentType,
                ConstructionSceneryScene.Structure,
                ConstructionSegmentRule.RequiredVersion,
                matchesComponentWithoutStructure: true,
                sceneCategory: SceneObjectCategories.Bridge,
                sceneSubcategory: SceneObjectCategories.RailBridges),
            new FamilyDescriptor(
                FamilyId.SpawnPoint,
                SceneFamilies.SpawnPoint,
                SpawnPoints.Component,
                SpawnPoints.Structure,
                SpawnPoints.RequiredVersion,
                matchesComponentWithoutStructure: true,
                sceneCategory: SceneClassification.SpawnPoint),
            new FamilyDescriptor(
                FamilyId.StarterPlacement,
                SceneFamilies.StarterPlacement,
                TargetKeys.MarkerComponent,
                StarterPlacementScene.Structure,
                StarterPlacementScene.RequiredVersion,
                sceneCategory: SceneClassification.StarterPlacement,
                usesTrackPoint: true),
            new FamilyDescriptor(
                FamilyId.StationMapIcon,
                SceneFamilies.StationMapIcon,
                StationMapIconRules.Component,
                StationMapIconRules.Structure,
                StationMapIconRules.RequiredVersion,
                matchesComponentWithoutStructure: true,
                sceneCategory: SceneClassification.StationMapIcon),
            new FamilyDescriptor(
                FamilyId.CrossingObject,
                CrossingObjectScene.Family,
                CrossingObjectScene.ComponentType,
                CrossingObjectScene.Structure,
                CrossingObjectScene.RequiredVersion,
                sceneCategory: SceneObjectCategories.GradeCrossing,
                framesWhole: true),
        });

        static readonly FamilyDescriptor[] IndexedById = BuildIdIndex();
        static readonly Dictionary<string, FamilyDescriptor> IndexedByName =
            All.ToDictionary(d => d.Name, StringComparer.Ordinal);
        static readonly Dictionary<string, FamilyDescriptor> IndexedByStructure =
            All.Where(d => d.Structure != null).ToDictionary(d => d.Structure, StringComparer.Ordinal);
        static readonly Dictionary<string, FamilyDescriptor> IndexedByUnstructuredComponent =
            All.Where(d => d.MatchesComponentWithoutStructure && d.MinimumVersion != null)
                .ToDictionary(d => d.Component, StringComparer.Ordinal);

        static FamilyDescriptor[] BuildIdIndex() {
            var table = new FamilyDescriptor[All.Max(d => (int)d.Id) + 1];
            foreach (var descriptor in All) table[(int)descriptor.Id] = descriptor;
            return table;
        }

        public static FamilyDescriptor ById(FamilyId id) {
            var index = (int)id;
            return index > 0 && index < IndexedById.Length ? IndexedById[index] : null;
        }

        public static FamilyDescriptor ByName(string name) =>
            String.IsNullOrEmpty(name) || !IndexedByName.TryGetValue(name, out var descriptor) ? null : descriptor;

        public static FamilyDescriptor ByStructure(string structure) =>
            String.IsNullOrEmpty(structure) || !IndexedByStructure.TryGetValue(structure, out var descriptor) ? null : descriptor;

        public static string MinimumVersionFor(FamilyId id, TargetIdentity target) {
            var descriptor = ById(id);
            if (descriptor?.MinimumVersion == null) return null;
            return VersionRequirement.For(
                target,
                descriptor.Structure,
                descriptor.MatchesComponentWithoutStructure ? descriptor.Component : null,
                descriptor.MinimumVersion);
        }

        public static string MinimumVersionFor(string structure, string component) {
            if (!String.IsNullOrEmpty(structure))
                return ByStructure(structure)?.MinimumVersion;
            if (!String.IsNullOrEmpty(component) && IndexedByUnstructuredComponent.TryGetValue(component, out var descriptor))
                return descriptor.MinimumVersion;
            return null;
        }
    }
}
