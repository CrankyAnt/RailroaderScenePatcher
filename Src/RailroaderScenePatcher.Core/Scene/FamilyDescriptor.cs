// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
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
            string sceneKind = null,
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
            SceneKind = sceneKind;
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
        public string SceneKind { get; }
        public bool FramesWhole { get; }
        public bool HoldsBinding { get; }
        public bool UsesTrackPoint { get; }
        public int CrossingRank { get; }
        public bool IsSceneObjectGroup { get; }
        public bool IsCrossingEquipment { get; }
    }
}
