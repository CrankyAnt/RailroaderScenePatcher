// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core.Scene;

public sealed class SceneClass
{
    internal SceneClass(
        SceneCategory category,
        SceneKind? kind,
        bool recognised = true,
        BridgeKind bridge = BridgeKind.None
    )
    {
        Category = category;
        Kind = kind;
        Recognised = recognised;
        Bridge = bridge;
    }

    public SceneCategory Category { get; }
    public string CategoryName => SceneObjectCategories.Name(Category);
    public SceneKind? Kind { get; }
    public bool Recognised { get; }
    internal BridgeKind Bridge { get; }

    public override string ToString() => SceneObjectKinds.Listed(Category, Kind);
}

public static class SceneFamilies
{
    public const string SceneObject = "Scene object",
        ChildObject = "Child object",
        TrackMarker = "Generic track marker",
        Milepost = "Milepost",
        LocationSign = "Location sign",
        CrossingController = "Grade crossing controller",
        CrossingPad = "Crossing pad marker",
        CrossingMast = "Crossing mast",
        CrossingBell = "Crossing bell",
        TrackSpan = "Track span",
        Bridge = "Bridge",
        BridgeConstruction = "Bridge construction scenery",
        SpawnPoint = "Spawn point",
        StarterPlacement = "Starter placement marker",
        StationMapIcon = "Station map icon",
        CrossingObject = "Crossing without signals";
    public static readonly IReadOnlyList<FamilyId> Crossing = Array.AsReadOnly(
        new[]
        {
            FamilyId.CrossingController,
            FamilyId.CrossingMast,
            FamilyId.CrossingBell,
            FamilyId.CrossingPad,
            FamilyId.TrackSpan,
        }
    );

    public static FamilyId OfMarker(string? markerType, bool crossingPad) =>
        crossingPad ? FamilyId.CrossingPad
        : markerType == null || markerType == "Generic" ? FamilyId.TrackMarker
        : FamilyId.None;
}

public static class SceneClassification
{
    public const string LocPrefix = "Loc:";

    public static SceneClass Class(SceneCategory category, SceneKind? kind, BridgeKind bridge = BridgeKind.None) =>
        new SceneClass(category, kind, category != SceneCategory.Unclassified, bridge);

    internal static SceneClass Fallback(IHierarchyNode? node, FamilyId family, SceneTraits? traits)
    {
        if (family == FamilyId.TrackMarker)
            return (node == null ? null : SceneObjectRules.MarkerSign(node)) ?? Class(SceneCategory.TrackMarker, null);
        return (traits == null ? null : TraitRules.Decide(traits).Class) ?? Class(SceneCategory.Unclassified, null);
    }
}
