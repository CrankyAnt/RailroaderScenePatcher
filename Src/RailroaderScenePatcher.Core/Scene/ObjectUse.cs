// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Scene;

internal static class ObjectUse {
    internal const string Decorative = "Decorative. Moving or disabling this group has no effect on gameplay.";
    internal const string CrossbuckUse = "Decorative. Moving or disabling this crossbuck has no effect on gameplay.";
    internal const string PartDecorative = "Decorative. Moving or disabling this part has no effect on gameplay.";
    internal const string ObjectDecorative = "Decorative. Moving or disabling this object has no effect on gameplay.";
    internal const string RoadBridgeDecorative = "This bridge is decorative. Edit its road in the Map Editor.";
    internal const string GroundMaskHolderUse =
        "This object's ground mask shapes terrain and vegetation. Moving or disabling the object changes the terrain.";
    internal const string ConstructionDependency =
        "Construction: the game shows or hides parts of this bridge by the construction state of its track segments.";
    const string MarkerGroupUse = "Moving the group keeps its track marker bindings. Disabling it unregisters its markers.";

    internal static string UseInGame(SceneObservation selected, SceneObservation? group, bool stale = false, bool standsAlone = false,
        string? listedCategory = null) {
        var isPart = selected.GroupPath != null && !standsAlone;
        var namedPart = !standsAlone && (isPart || selected.SeparatePart);
        var segments = selected.ConnectionReferences.Where(reference => reference.IsBinding && reference.Kind == ReferenceKind.Segment).ToArray();
        var use = segments.Length != 0 ? ConstructionUse(segments, stale)
            : selected.Interactive.Use
                ?? UseInGame(namedPart, isPart ? group?.Category : listedCategory ?? selected.Category, selected.Storage, selected.IndustryStorage, standsAlone);
        if (selected.HoldsTrackMarkers) use = use == Decorative ? MarkerGroupUse : use + " " + MarkerGroupUse;
        return GroundMaskUse(use, isPart, selected.GroundMask != null, (isPart ? group?.Bridge : selected.Bridge) == BridgeKind.Road);
    }

    internal static string UseInGame(bool part, string? category, string? storage, IndustryStorage facts, bool standsAlone = false) {
        if (facts.ShowsLogPond) return "Log pond displays " + (storage ?? "industry storage") + ". Moving or disabling does not change industry storage.";
        return UseInGame(part, category, facts.Link != null ? storage : null, facts.Piles > 0, standsAlone);
    }

    internal static string UseInGame(bool part, string? category, string? storage, bool holdsPiles, bool standsAlone = false) {
        if (storage != null) return "Displays " + storage + ". Moving or disabling it does not change industry storage.";
        if (!part && !standsAlone && category == SceneObjectCategories.GradeCrossing) return CrossbuckUse;
        if (category != SceneObjectCategories.IndustryProps && category != SceneObjectCategories.LoadingDocks && category != SceneObjectCategories.StorageDisplay)
            return standsAlone ? ObjectDecorative : part ? PartDecorative : Decorative;
        return "Decorative industry object. Moving or disabling it does not affect loading or unloading." + (holdsPiles ? " Storage piles still display." : "");
    }

    internal static string ConstructionUse(IEnumerable<ObservedReference> segments, bool stale) =>
        "The game shows or hides parts of this bridge, such as its steel and abutments, by the construction state of "
        + Prose.Join(segments.Select(s => ReferenceReadout.Id(ReferenceKind.Segment, s.Id, ReferenceReadout.Current(s.Status, stale)))) + ".";

    internal static string GroundMaskUse(string use, bool part, bool hasMask, bool roadBridge = false) {
        if (roadBridge && !part && use == Decorative)
            return hasMask ? RoadBridgeDecorative + " " + GroundMaskHolderUse : RoadBridgeDecorative;
        if (!hasMask) return use;
        return use == Decorative || use == PartDecorative || use == ObjectDecorative ? GroundMaskHolderUse : use + " " + GroundMaskHolderUse;
    }

    internal static string LakeSurfaceDependency(bool batched) => batched
        ? "This lake surface is fixed in the scene. Edit its lake masks in the Map Editor."
        : "Lake surface moves with this object. Edit native lake masks in the Map Editor.";

    internal static string StorageName(string? industry, string? load, string? industryComponentId, string? loadId) =>
        industry != null && load != null && !String.IsNullOrWhiteSpace(industry) && !String.IsNullOrWhiteSpace(load)
            ? Lower(load) + " storage of " + industry : "storage of load " + loadId + " at industry component " + industryComponentId;

    static string Lower(string word) => word.Length > 1 && Char.IsUpper(word[1]) ? word : Char.ToLowerInvariant(word[0]) + word.Substring(1);
}
