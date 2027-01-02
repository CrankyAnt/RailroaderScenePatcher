// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing;

internal enum ProblemRepair
{
    None,
    DuplicateMarkerId,
    TrackBinding,
    StarterLocation,
    ConstructionSegments,
    CrossingCoverage,
    FollowAnchor,
}

internal sealed class ObjectProblem(
    string shortLine,
    string fullText,
    ProblemRepair repair,
    string? repairTip,
    string? prerequisiteReason
)
{
    internal string ShortLine => shortLine;
    internal string FullText => fullText;
    internal ProblemRepair Repair => repair;
    internal string? RepairTip => repairTip;
    internal string? PrerequisiteReason => prerequisiteReason;
    internal bool CanRepair => repair != ProblemRepair.None;
}

internal static class ObjectProblems
{
    internal const string RepairLabel = "Repair";
    internal const string CloseLabel = "Close";
    internal const string CloseTip = "Close the duplicate marker ID repair view and return to the tabs.";

    internal static IReadOnlyList<ObjectProblem> List(
        SceneObservation entry,
        IReadOnlyList<InspectionProblem> problems,
        string? repairedMarkerId,
        bool holdsConstructionSegments
    )
    {
        var structure = entry.Identity.Structure;
        var supportsMarkerId = ObjectOperations.SupportsMarkerId(structure);
        var hasDuplicateInList = problems.Any(problem => problem.Kind == InspectionProblemKind.DuplicateMarkerId);
        var hasDuplicate = supportsMarkerId && (entry.DuplicateMarkerId || hasDuplicateInList);
        var items = new List<ObjectProblem>(problems.Count + 1);
        if (hasDuplicate && !hasDuplicateInList)
        {
            items.Add(
                Build(
                    InspectionProblemKind.DuplicateMarkerId,
                    entry.MarkerIdNote ?? ReplacementMarkerIdState.NoDetectedProblems(true),
                    ProblemRepair.DuplicateMarkerId,
                    null
                )
            );
        }
        var segment = entry.MarkerLocation?.Segment;
        foreach (var problem in problems)
        {
            var repair = RepairFor(structure, problem.Kind, holdsConstructionSegments);
            var prerequisiteReason = PrerequisiteReasonFor(repair, hasDuplicate);
            var fullText = ReplacementMarkerIdState.ProblemText(problem, repairedMarkerId, segment);
            var item = Build(problem.Kind, fullText, repair, prerequisiteReason);
            if (problem.Kind == InspectionProblemKind.DuplicateMarkerId)
                items.Insert(0, item);
            else
                items.Add(item);
        }
        return Array.AsReadOnly(items.ToArray());
    }

    internal static ObjectProblem? OfModFeatures(InspectionProblem problem) =>
        problem.Kind is InspectionProblemKind.ModFeatures or InspectionProblemKind.MissingModFeature
            ? Build(problem.Kind, problem.Text, ProblemRepair.None, null)
            : null;

    static ObjectProblem Build(
        InspectionProblemKind kind,
        string fullText,
        ProblemRepair repair,
        string? prerequisiteReason
    ) => new ObjectProblem(ShortLineOf(kind), fullText, repair, RepairTipOf(repair), prerequisiteReason);

    static ProblemRepair RepairFor(string? structure, InspectionProblemKind kind, bool holdsSegments) =>
        kind switch
        {
            InspectionProblemKind.DuplicateMarkerId => ObjectOperations.SupportsMarkerId(structure)
                ? ProblemRepair.DuplicateMarkerId
                : ProblemRepair.None,
            InspectionProblemKind.MarkerBinding or InspectionProblemKind.MarkerDistance => structure
            == StarterPlacementScene.Structure
                ? ProblemRepair.StarterLocation
            : SupportedEdits.EditsBinding(structure) ? ProblemRepair.TrackBinding
            : ProblemRepair.None,
            InspectionProblemKind.StarterCut => structure == StarterPlacementScene.Structure
                ? ProblemRepair.StarterLocation
                : ProblemRepair.None,
            InspectionProblemKind.PadGeometry => structure == CrossingPadScene.Structure
                ? ProblemRepair.TrackBinding
                : ProblemRepair.None,
            InspectionProblemKind.ConstructionSegments => holdsSegments
            || structure == ConstructionSceneryScene.Structure
                ? ProblemRepair.ConstructionSegments
                : ProblemRepair.None,
            InspectionProblemKind.CrossingDetection => structure == CrossingCoverageScene.Structure
                ? ProblemRepair.CrossingCoverage
                : ProblemRepair.None,
            InspectionProblemKind.FollowAnchor => ObjectOperations.EditableStructure(structure)
            && structure != CrossingPadScene.Structure
                ? ProblemRepair.FollowAnchor
                : ProblemRepair.None,
            _ => ProblemRepair.None,
        };

    static string ShortLineOf(InspectionProblemKind kind) =>
        kind switch
        {
            InspectionProblemKind.DuplicateMarkerId => "Duplicate marker ID",
            InspectionProblemKind.MarkerBinding => "Broken track binding",
            InspectionProblemKind.MarkerDistance => "Track binding off segment",
            InspectionProblemKind.StarterCut => "Starting car cut doesn't fit",
            InspectionProblemKind.PadGeometry => "Crossing pad can't be rebuilt",
            InspectionProblemKind.ConstructionSegments => "Missing construction segment",
            InspectionProblemKind.CrossingDetection => "Crossing detection problem",
            InspectionProblemKind.FollowAnchor => "Can't follow track or endpoint",
            InspectionProblemKind.SpanBinding => "Detection span endpoint off track",
            InspectionProblemKind.Modification => "This mod's modification wasn't applied",
            InspectionProblemKind.ModFeatures => "Mod features disagree",
            InspectionProblemKind.MissingModFeature => "Mod feature no longer exists",
            _ => "Other object problem",
        };

    static string? RepairTipOf(ProblemRepair repair) =>
        repair switch
        {
            ProblemRepair.DuplicateMarkerId =>
                "Open a view with only the duplicate marker ID repair. Set a replacement ID on this marker or select another marker that shares the ID. Click Close to return to the tabs.",
            ProblemRepair.TrackBinding =>
                "Open the Connections tab, with any track location proposal at the top. Click Track to select a track in the world and set the binding at once, or enter a track location.",
            ProblemRepair.StarterLocation =>
                "Open the Connections tab, with any track location proposal at the top. Click Track to select a track in the world and set the location at once, or enter a track location for the starting car cut.",
            ProblemRepair.ConstructionSegments =>
                "Open the Connections tab. Click Track to select a segment in the world and add it, or enter construction segment IDs.",
            ProblemRepair.CrossingCoverage =>
                "Open the Connections tab to repair crossing detection and circuit coverage.",
            ProblemRepair.FollowAnchor =>
                "Switch the Object tab to Follow. Click Track or Node to select a track or endpoint in the world and apply the edit at once, or click Stop to end following.",
            _ => null,
        };

    static string? PrerequisiteReasonFor(ProblemRepair repair, bool hasDuplicate) =>
        hasDuplicate
        && repair is ProblemRepair.TrackBinding or ProblemRepair.StarterLocation or ProblemRepair.FollowAnchor
            ? "Repair the duplicate marker ID before using this repair."
            : null;
}
