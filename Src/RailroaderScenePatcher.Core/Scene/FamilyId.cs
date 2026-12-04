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
        public static FamilyDescriptor Descriptor(this FamilyId family) => FamilyDescriptors.ById(family);
        public static string ToFamilyName(this FamilyId family) => FamilyDescriptors.ById(family)?.Name;
        public static bool IsSceneObjectGroup(this FamilyId family) => FamilyDescriptors.ById(family)?.IsSceneObjectGroup == true;
        public static bool IsCrossingEquipment(this FamilyId family) => FamilyDescriptors.ById(family)?.IsCrossingEquipment == true;
    }
}
