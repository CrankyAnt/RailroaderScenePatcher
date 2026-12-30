// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing;

public enum ProblemRepair
{
    None,
    DuplicateMarkerId,
    TrackBinding,
    StarterLocation,
    ConstructionSegments,
    CrossingCoverage,
    FollowAnchor,
}

public sealed class ObjectProblem
{
    public ObjectProblem(
        InspectionProblemKind kind,
        string shortLine,
        string fullText,
        ProblemRepair repair,
        ProblemRepair requiresFirst,
        string? repairTip,
        string? prerequisiteReason
    )
    {
        Kind = kind;
        ShortLine = shortLine;
        FullText = fullText;
        Repair = repair;
        RequiresFirst = requiresFirst;
        RepairTip = repairTip;
        PrerequisiteReason = prerequisiteReason;
    }

    public InspectionProblemKind Kind { get; }
    public string ShortLine { get; }
    public string FullText { get; }
    public ProblemRepair Repair { get; }
    public ProblemRepair RequiresFirst { get; }
    public string? RepairTip { get; }
    public string? PrerequisiteReason { get; }
    public bool CanRepair => Repair != ProblemRepair.None;
}

public static class ObjectProblems
{
    public const string RepairLabel = "Repair";
    public const string CloseLabel = "Close";
    public const string CloseTip = "Close the duplicate marker ID repair view and return to the tabs.";

    public static IReadOnlyList<ObjectProblem> List(
        SceneObservation entry,
        IReadOnlyList<InspectionProblem> problems,
        string? repairedMarkerId = null,
        bool? holdsConstructionSegments = null
    )
    {
        if (entry == null)
            throw new ArgumentNullException(nameof(entry));
        var source = problems ?? Array.Empty<InspectionProblem>();
        var structure = entry.Identity.Structure;
        var supportsMarkerId = ObjectOperations.SupportsMarkerId(structure);
        var hasDuplicateInList = source.Any(problem => problem.Kind == InspectionProblemKind.DuplicateMarkerId);
        var hasDuplicate = supportsMarkerId && (entry.DuplicateMarkerId || hasDuplicateInList);
        var holdsSegments = holdsConstructionSegments ?? SupportedEdits.HoldsSegments(entry);
        var items = new List<ObjectProblem>(source.Count + 1);
        if (hasDuplicate && !hasDuplicateInList)
        {
            items.Add(
                Build(
                    InspectionProblemKind.DuplicateMarkerId,
                    entry.MarkerIdNote ?? ReplacementMarkerIdState.NoDetectedProblems(true),
                    ProblemRepair.DuplicateMarkerId,
                    ProblemRepair.None
                )
            );
        }
        var segment = entry.MarkerLocation?.Segment;
        foreach (var problem in source)
        {
            var repair = RepairFor(structure, problem.Kind, holdsSegments);
            var requiresFirst = RequiresFirstFor(repair, hasDuplicate);
            var fullText = ReplacementMarkerIdState.ProblemText(problem, repairedMarkerId, segment);
            var item = Build(problem.Kind, fullText, repair, requiresFirst);
            if (problem.Kind == InspectionProblemKind.DuplicateMarkerId)
                items.Insert(0, item);
            else
                items.Add(item);
        }
        return Array.AsReadOnly(items.ToArray());
    }

    static ObjectProblem Build(
        InspectionProblemKind kind,
        string fullText,
        ProblemRepair repair,
        ProblemRepair requiresFirst
    ) =>
        new ObjectProblem(
            kind,
            ShortLineOf(kind),
            fullText,
            repair,
            requiresFirst,
            RepairTipOf(repair),
            PrerequisiteReasonOf(requiresFirst)
        );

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

    static ProblemRepair RequiresFirstFor(ProblemRepair repair, bool hasDuplicate) =>
        hasDuplicate
        && repair is ProblemRepair.TrackBinding or ProblemRepair.StarterLocation or ProblemRepair.FollowAnchor
            ? ProblemRepair.DuplicateMarkerId
            : ProblemRepair.None;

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
            _ => "Other object problem",
        };

    static string? RepairTipOf(ProblemRepair repair) =>
        repair switch
        {
            ProblemRepair.DuplicateMarkerId =>
                "Open a view with only the duplicate marker ID repair. Set a replacement ID on this marker or select another marker that shares the ID. Click Close to return to the tabs.",
            ProblemRepair.TrackBinding =>
                "Open the Connections tab, with any track location proposal at the top. Click Track to select a track in the world and set the binding at once, or enter a track location and click Set.",
            ProblemRepair.StarterLocation =>
                "Open the Connections tab, with any track location proposal at the top. Click Track to select a track in the world and set the location at once, or enter a track location and click Set for the starting car cut.",
            ProblemRepair.ConstructionSegments =>
                "Open the Connections tab. Click Track to select a segment in the world and add it, or enter construction segment IDs and click Set.",
            ProblemRepair.CrossingCoverage =>
                "Open the Connections tab to repair crossing detection and circuit coverage.",
            ProblemRepair.FollowAnchor =>
                "Switch the Object tab to Follow. Click Track or Node to select a track or endpoint in the world and apply the edit at once, or click Stop to end following.",
            _ => null,
        };

    static string? PrerequisiteReasonOf(ProblemRepair requiresFirst) =>
        requiresFirst switch
        {
            ProblemRepair.DuplicateMarkerId => "Repair the duplicate marker ID before using this repair.",
            _ => null,
        };
}
