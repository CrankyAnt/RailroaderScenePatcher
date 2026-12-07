// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
namespace RailroaderScenePatcher.Core.Scene {
    // A family id's static metadata, read from its descriptor.
    public static class FamilyIdExtensions {
        public static FamilyDescriptor Descriptor(this FamilyId family) => FamilyDescriptors.ById(family);
        public static string ToFamilyName(this FamilyId family) => FamilyDescriptors.ById(family)?.Name;
        public static bool IsSceneObjectGroup(this FamilyId family) => FamilyDescriptors.ById(family)?.IsSceneObjectGroup == true;
        public static bool IsCrossingEquipment(this FamilyId family) => FamilyDescriptors.ById(family)?.IsCrossingEquipment == true;
    }
}
