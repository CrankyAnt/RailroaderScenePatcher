// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Scene;

static class FamilyDescriptorTests
{
    public static void Run()
    {
        EachFamilyHasItsDecisions();
        EachFamilyIsFoundByItsStructure();
        Console.WriteLine("PASS: family descriptors");
    }

    static void EachFamilyHasItsDecisions()
    {
        foreach (
            var (id, binding, group, equipment, trackPoint, category, kind) in new (
                FamilyId Id,
                bool Binding,
                bool Group,
                bool Equipment,
                bool TrackPoint,
                SceneCategory? Category,
                SceneKind? Kind
            )[]
            {
                (FamilyId.SceneObject, false, true, false, false, null, null),
                (FamilyId.ChildObject, false, true, false, false, null, null),
                (FamilyId.TrackMarker, true, false, false, false, null, null),
                (FamilyId.Milepost, true, false, false, false, SceneCategory.Signs, SceneKind.Mileposts),
                (FamilyId.LocationSign, false, false, false, false, SceneCategory.Signs, SceneKind.LocationSigns),
                (FamilyId.CrossingController, false, false, false, false, SceneCategory.GradeCrossing, null),
                (FamilyId.CrossingPad, true, false, true, false, SceneCategory.GradeCrossing, null),
                (FamilyId.CrossingMast, false, false, true, false, SceneCategory.GradeCrossing, null),
                (FamilyId.CrossingBell, false, false, true, false, SceneCategory.GradeCrossing, null),
                (FamilyId.TrackSpan, false, false, false, false, null, null),
                (FamilyId.Bridge, false, false, false, false, SceneCategory.Bridge, SceneKind.RailBridges),
                (FamilyId.BridgeConstruction, false, false, false, false, SceneCategory.Bridge, SceneKind.RailBridges),
                (FamilyId.SpawnPoint, false, false, false, false, SceneCategory.SpawnPoint, null),
                (FamilyId.StarterPlacement, false, false, false, true, SceneCategory.StarterPlacement, null),
                (FamilyId.StationMapIcon, false, false, false, false, SceneCategory.StationMapIcon, null),
                (FamilyId.CrossingObject, false, false, false, false, SceneCategory.GradeCrossing, null),
            }
        )
        {
            var descriptor = FamilyDescriptors.Of(id);
            Check(descriptor.HoldsBinding == binding, id + ": holds a binding should be " + binding);
            Check(id.IsSceneObjectGroup() == group, id + ": scene object group should be " + group);
            Check(id.IsCrossingEquipment() == equipment, id + ": crossing equipment should be " + equipment);
            Check(descriptor.UsesTrackPoint == trackPoint, id + ": uses a track point should be " + trackPoint);
            Check(descriptor.SceneCategory == category, id + ": category should be " + category);
            Check(descriptor.SceneKind == kind, id + ": kind should be " + kind);
        }
    }

    static void EachFamilyIsFoundByItsStructure()
    {
        foreach (var descriptor in FamilyDescriptors.All)
        {
            Check(
                descriptor.Structure == null
                    || FamilyDescriptors.ByStructure(descriptor.Structure)?.Id == descriptor.Id,
                descriptor.Id + " is found by its structure"
            );
        }
    }
}
