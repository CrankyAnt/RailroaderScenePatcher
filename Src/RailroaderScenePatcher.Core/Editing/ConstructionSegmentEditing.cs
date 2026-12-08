// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing;

internal static class ConstructionSegmentEditing {
    internal const string ClearSegments = "Clear segments";
    internal const string ConstructionSegmentsEffect = "The game shows or hides parts of this bridge, such as its steel and abutments, by the construction "
        + "state of these track segments. Setting other segments changes which parts the game shows. The bridge doesn't move.";
    internal const string RepairConstructionSegments = "Repair construction segments";
    internal const string RepairConstructionSegmentsTip = "Open the Connections tab to select the segments of the bridge's track.";
    internal const string SegmentDetachReason =
        "A construction controller can't be detached. It needs its construction segments to show or hide parts of the bridge.";
    const string ConstructionRecovery = " On the Connections tab, select the segments of the bridge's track and click Set.";
    static readonly char[] SegmentSeparators = { ',', ' ', '\t' };

    internal static (IReadOnlyList<InspectionProblem> Problems, string? Note) ConstructionSegmentFindings(
        IEnumerable<string>? ids, ICollection<string>? known, string? graphError) {
        var all = (ids ?? Enumerable.Empty<string>()).ToArray();
        var problems = all.Where(id => String.IsNullOrWhiteSpace(id) || (known != null && !known.Contains(id)))
            .Select(id => (String.IsNullOrWhiteSpace(id) ? "A construction segment has no ID."
                : "Construction segment " + ReferenceReadout.Id(ReferenceKind.Segment, id, ReferenceStatus.Missing, captionNamesKind: true) + ".")
                + ConstructionRecovery)
            .Distinct(StringComparer.Ordinal).Select(text => new InspectionProblem(text, InspectionProblemKind.ConstructionSegments)).ToArray();
        return (problems, all.Length != 0 && known == null ? "Construction segment validity unknown: " + graphError : null);
    }

    internal static (IReadOnlyList<InspectionProblem> Problems, string? Note) RepairableConstructionFindings(
        string? structure, IEnumerable<string>? ids, ICollection<string>? known, string? graphError) =>
        structure == SceneObjects.Structure || structure == ConstructionSceneryScene.Structure
            ? ConstructionSegmentFindings(ids, known, graphError) : (Array.Empty<InspectionProblem>(), null);

    internal static bool OffersConstructionRepair(IEnumerable<InspectionProblem> problems) =>
        problems.Any(problem => problem.Kind == InspectionProblemKind.ConstructionSegments);

    internal static IReadOnlyList<string> SegmentIds(string? text) =>
        (text ?? "").Split(SegmentSeparators, StringSplitOptions.RemoveEmptyEntries).Select(id => id.Trim()).Where(id => id.Length != 0).ToArray();

    internal static string SegmentText(IEnumerable<string>? ids) => String.Join(", ", (ids ?? Enumerable.Empty<string>()).OrderBy(id => id, StringComparer.Ordinal));

    internal static string AddSegment(string? text, string? id, IEnumerable<string>? missing = null) {
        var gone = new HashSet<string>(missing ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
        var ids = SegmentIds(text).Where(existing => !gone.Contains(existing)).ToList();
        var picked = id?.Trim();
        if (picked is { Length: > 0 } && !ids.Contains(picked, StringComparer.Ordinal)) ids.Add(picked);
        return String.Join(", ", ids);
    }

    internal static string? SegmentsReason(string? block, string? text, IReadOnlyList<string>? current) {
        if (block != null) return block;
        var ids = SegmentIds(text);
        if (ids.Count == 0) return "Enter at least one segment ID.";
        return current != null && new HashSet<string>(ids, StringComparer.Ordinal).SetEquals(current)
            ? "The field already lists the current construction segments." : null;
    }

    internal static string? ClearSegmentsReason(bool hasValue) => InspectorActions.NothingToClear(hasValue, "construction segments for this object");
}
