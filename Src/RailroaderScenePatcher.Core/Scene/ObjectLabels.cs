// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;

namespace RailroaderScenePatcher.Core.Scene;

internal static class ObjectLabels {
    internal const string PartFamily = "Part";
    internal const string GroupFamily = "Group";
    internal const string StandaloneFamily = "Scene object";
    internal const string SelectGroupTip = "Inspect this part's group of scene objects.";
    const string Green = "#7FB86B", Amber = "#E8A33D", Red = "#FF8080";

    internal sealed class Badge {
        internal Badge(string text, string color) { Text = text; Color = color; }
        internal string Text { get; }
        internal string Color { get; }
        internal string Markup => "<color=" + Color + "><b><size=90%>" + Text + "</size></b></color>";
    }

    internal static readonly Badge Changed = new("* CHANGED", Amber), Added = new("+ ADDED", Green), Refused = new("× REFUSED", Red),
        NotApplied = new("× NOT APPLIED", Red);

    internal static string? ShownFamily(SceneObservation? entry, bool standsAlone = false) {
        if (entry == null) return null;
        switch (entry.FamilyId) {
            case FamilyId.ChildObject: return standsAlone ? StandaloneFamily : PartFamily;
            case FamilyId.SceneObject: return GroupFamily;
            default: return entry.Family;
        }
    }

    internal static bool TrackSide(ComplexKind kind, string? category, BridgeKind bridge) =>
        kind == ComplexKind.GradeCrossingSetup || kind == ComplexKind.RailBridgeConstruction
        || (kind == ComplexKind.SceneObject && (category == SceneObjectCategories.GradeCrossing || category == SceneObjectCategories.Stations
            || (category == SceneObjectCategories.Bridge && bridge == BridgeKind.Rail)));

    internal static string GroupLine(bool trackSide) => "Group of scene objects" + (trackSide ? ", not a track group" : "");
    internal static string GroupMarkerText(string? name, bool trackSide) => (String.IsNullOrEmpty(name) ? "" : name + "\n") + GroupLine(trackSide);

    internal static string CandidateLabel(SceneObservation entry) =>
        ShownFamily(entry) + ": " + entry.Identity.Path + (entry.Active ? "" : " [inactive]");

    internal static string InspectionOnlyLine(string? reason) => "Inspection only: " + EditReasons.Sentence(reason);

    internal static string RowMarkers(bool problem, bool changed, bool added, FailureKind? failure = null) =>
        (problem ? "!" : "") + (failure != null ? "×" : ShowsChanged(changed, added) ? "*" : "") + (added ? "+" : "");
    static bool ShowsChanged(bool changed, bool added) => changed && !added;
    internal static FailureKind? ShownFailure(bool changed, FailureKind? failure) => changed ? failure : null;
    internal static string FailureTooltipLine(FailureKind failure) =>
        "This mod's modification of this object is " + (failure == FailureKind.Refused ? "refused" : "not applied") + ". The Changes tab gives the reason.";

    internal static IReadOnlyList<Badge> Badges(bool changed, bool added, FailureKind? failure = null) {
        var badges = new List<Badge>();
        if (failure != null) badges.Add(failure == FailureKind.Refused ? Refused : NotApplied);
        else if (ShowsChanged(changed, added)) badges.Add(Changed);
        if (added) badges.Add(Added);
        return badges;
    }

    internal static List<T> StateParts<T>(T? family, T? inactive, IEnumerable<T>? badges, T? inspectionOnly, T? problems) where T : class {
        var parts = new List<T>(badges ?? Enumerable.Empty<T>());
        foreach (var part in new[] { problems, family, inactive, inspectionOnly }) if (part != null) parts.Add(part);
        return parts;
    }
}
