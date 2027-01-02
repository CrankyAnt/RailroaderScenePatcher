// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.PatchFiles;

internal static class ScenePatchSchema
{
    internal static readonly string[] Document = new[] { "formatVersion", "sourceMap", "modifications" }
        .Concat(EntrySection.All.Select(section => section.Name))
        .ToArray();
    internal static readonly string[] SourceMap = { "mapId" };
    internal static readonly string[] Target =
    {
        "scene",
        "path",
        "component",
        "structure",
        TargetIdentity.PadMarkerMember,
        TargetIdentity.MarkerIdMember,
        TargetIdentity.MapPositionMember,
    };
    internal static readonly string[] ModObjectSource = Target.Concat(new[] { ModObjects.BuildMember }).ToArray();
    internal static readonly string[] Modification =
    {
        "target",
        PatchFiles.ModFeature.Member,
        ModObjects.SourceMember,
        ModObjects.DestinationControllerMember,
        ModObjects.TeleportNameMember,
        ReplacementMarkerIds.Member,
        ModObjects.PartMarkerIdsMember,
        ModObjects.PartTrackLocationsMember,
        "relationships",
        "starterPlacement",
        CrossingPadScene.LengthMember,
        "placement",
        "dependsOn",
        "active",
    };
    internal static readonly string[] ModFeature =
    {
        PatchFiles.ModFeature.SettingMember,
        PatchFiles.ModFeature.OptionMember,
        PatchFiles.ModFeature.TrackMember,
        PatchFiles.ModFeature.CombinationMember,
    };
    internal static readonly string[] Mark = { PatchFiles.ModFeature.Member };
    internal static readonly string[] LinkVariant = { PatchFiles.ModFeature.Member, Editing.MilestoneLink.Member };
    internal static readonly string[] Placement =
    {
        "mode",
        "position",
        "anchor",
        "offset",
        "rotation",
        Editing.FollowingPlacement.LastPlaceMember,
        Runtime.Placement.SeparatePartMember,
        Runtime.OverriddenEdit.Member,
    };
    internal static readonly string[] FixedPlacement =
    {
        "mode",
        "position",
        "rotation",
        Runtime.Placement.SeparatePartMember,
        Runtime.OverriddenEdit.Member,
    };
    internal static readonly string[] FollowingPlacementMembers =
    {
        "mode",
        "anchor",
        "offset",
        "rotation",
        Editing.FollowingPlacement.LastPlaceMember,
        Runtime.OverriddenEdit.Member,
    };
    internal static readonly string[] LastPlace = { "position", "rotation" };
    internal static readonly string[] OverriddenEdit = { "position", "rotation", "active" };
    internal static readonly string[] FollowAnchor = { "type", "segment", "end", "distance", "node" };
    internal static readonly string[] TrackLocationAnchor = { "type", "segment", "end", "distance" };
    internal static readonly string[] TrackNodeAnchor = { "type", "node" };
    internal static readonly string[] Location = { "segment", "end", "distance" };
    internal static readonly string[] Detach = { "detach" };
    internal static readonly string[] Relationships =
    {
        "trackMarker",
        "crossingCoverage",
        "constructionSegments",
        CrossingBellChoice.Member,
        Editing.MilestoneLink.Member,
    };
    internal static readonly string[] ConstructionSegments = { "segments", "detach" };
    internal static readonly string[] ConstructionSegmentsList = { "segments" };
    internal static readonly string[] MilestoneLink = { "appears", "disappears", "replaces" };
    internal static readonly string[] MilestoneMoment = { "milestone", "moment" };
    internal static readonly string[] PhaseMoment = { "milestone", "moment", "segment", "phase" };
    internal static readonly string[] Starter = { "setup", "track", "wreck" };
    internal static readonly string[] Coverage = { "circuits", "additions" };
    internal static readonly string[] CoverageEntry = { "approachA", "island", "approachB", "detach" };
    internal static readonly string[] CoverageCircuit = { "approachA", "island", "approachB" };
    internal static readonly string[] Span = { "from", "to" };

    internal static bool Only(JObject obj, IReadOnlyList<string> allowed) =>
        obj.Properties().All(p => allowed.Contains(p.Name, StringComparer.Ordinal));
}
