// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Families.Crossings;

namespace RailroaderScenePatcher.Core.Scene {
    // Technical scene-object families supported by the patcher. Each family maps to one exact
    // display and serialized name preserved from GLOSSARY.md.
    public enum FamilyId {
        None = 0,
        SceneObject,
        ChildObject,
        TrackMarker,
        Milepost,
        LocationSign,
        CrossingController,
        CrossingPad,
        CrossingMast,
        CrossingBell,
        TrackSpan,
        Bridge,
        BridgeConstruction,
        SpawnPoint,
        StarterPlacement,
        StationMapIcon,
        CrossingObject,
    }

    public static class FamilyIdExtensions {
        public static string ToFamilyName(this FamilyId family) {
            switch (family) {
                case FamilyId.SceneObject: return SceneFamilies.SceneObject;
                case FamilyId.ChildObject: return SceneFamilies.ChildObject;
                case FamilyId.TrackMarker: return SceneFamilies.TrackMarker;
                case FamilyId.Milepost: return SceneFamilies.Milepost;
                case FamilyId.LocationSign: return SceneFamilies.LocationSign;
                case FamilyId.CrossingController: return SceneFamilies.CrossingController;
                case FamilyId.CrossingPad: return SceneFamilies.CrossingPad;
                case FamilyId.CrossingMast: return SceneFamilies.CrossingMast;
                case FamilyId.CrossingBell: return SceneFamilies.CrossingBell;
                case FamilyId.TrackSpan: return SceneFamilies.TrackSpan;
                case FamilyId.Bridge: return SceneFamilies.Bridge;
                case FamilyId.BridgeConstruction: return SceneFamilies.BridgeConstruction;
                case FamilyId.SpawnPoint: return SceneFamilies.SpawnPoint;
                case FamilyId.StarterPlacement: return SceneFamilies.StarterPlacement;
                case FamilyId.StationMapIcon: return SceneFamilies.StationMapIcon;
                case FamilyId.CrossingObject: return CrossingObjectScene.Family;
                default: return null;
            }
        }

        public static bool IsSceneObjectGroup(this FamilyId family) =>
            family == FamilyId.SceneObject || family == FamilyId.ChildObject;

        public static bool IsCrossingEquipment(this FamilyId family) =>
            family == FamilyId.CrossingMast || family == FamilyId.CrossingBell || family == FamilyId.CrossingPad;
    }
}
