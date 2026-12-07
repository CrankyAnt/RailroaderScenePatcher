// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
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
}
