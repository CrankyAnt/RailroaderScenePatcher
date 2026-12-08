// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing;

internal static class ReplacementMarkerIdState {
    internal const string SetMarkerId = "Set replacement ID", ClearMarkerId = "Clear replacement ID", RepairDuplicateId = "Repair duplicate marker ID";
    internal const string GenerateId = "Generate";
    internal const string SetIdOnConnections = "Set replacement ID on the Connections tab";
    internal const string SetIdOnConnectionsTip =
        "Open the Connections tab. In its Replacement marker ID section, enter a replacement ID and click Set replacement ID.";
    internal const string ReplacementIdInstruction = "Click Generate or enter an unused ID. Enter at least one character, with no spaces at either end. "
        + "The prefixes passengerStop: and flare: are reserved.";
    internal const string ReplacementIdTip = "The game registers this marker's track location under this ID. A replacement ID repairs a duplicate "
        + "marker ID. The patcher doesn't check Lua scripts or other mods that look up markers by ID.";

    internal static string GenerateMarkerIdTip => "Fill the field with a random, unused ID that starts with " + ReplacementMarkerIds.GeneratedPrefix
        + ". You can edit the ID. To use a different prefix for future IDs, replace the text before the underscore with unaccented letters and digits.";

    internal static bool ShowsDuplicateRepairs(string? structure, bool offersRepair, bool hasReplacementId) =>
        ObjectOperations.SupportsMarkerId(structure) && (offersRepair || hasReplacementId);
    internal static bool OffersDuplicateRepair(string? structure, bool duplicateMarkerId) =>
        ObjectOperations.SupportsMarkerId(structure) && duplicateMarkerId;

    internal static string? DuplicateRepairReason(bool offersRepair, string? replacementIdReason, string? currentId) =>
        offersRepair ? replacementIdReason
        : currentId == null || currentId.Trim().Length == 0 ? "This marker already has a replacement ID."
        : "This marker already uses " + ReferenceReadout.Id(ReferenceKind.Marker, currentId, ReferenceStatus.Observed) + " as its replacement ID.";

    internal static string NoDetectedProblems(bool offersDuplicateRepair) => offersDuplicateRepair
        ? "None while inactive. Repair the duplicate marker ID before changing whether the marker is enabled, what it binds to, or what it follows."
        : "None detected";

    internal static string ProblemText(InspectionProblem problem, string? repairedId, string? segment) {
        if (repairedId == null || problem.Kind != InspectionProblemKind.MarkerBinding) return problem.Text;
        return ReferenceReadout.Id(ReferenceKind.Marker, repairedId, ReferenceStatus.Unverified) + " was the duplicate ID before the repair. "
            + (segment == null || segment.Trim().Length == 0 ? "The marker has no track binding."
                : "The track binding names " + ReferenceReadout.Id(ReferenceKind.Segment, segment, ReferenceStatus.Missing) + ".")
            + " Click Repair with guided task, or set an existing track on the Connections tab.";
    }

    internal static Refusal? MarkerIdUnavailableRefusal(string family, bool generic, string? underlying, int sharers, bool hasValue) =>
        !generic ? new Refusal(RefusalCode.Replacement)
        : hasValue ? null
        : underlying == null ? new Refusal(RefusalCode.CurrentId)
        : sharers == 0 ? new Refusal(RefusalCode.UniqueId) : null;
    internal static string? MarkerIdUnavailable(string family, bool generic, string? underlying, int sharers, bool hasValue) =>
        MarkerIdUnavailableRefusal(family, generic, underlying, sharers, hasValue)?.ShortText;

    internal static string? MarkerIdSetReason(string? block, string text, string? current) {
        if (block != null) return block;
        var problem = ReplacementMarkerIds.Problem(text);
        if (problem != null) return EditReasons.Sentence(problem);
        return text == current ? "The field already contains the marker's current ID." : null;
    }

    internal static string? ClearMarkerIdReason(bool hasValue) => InspectorActions.NothingToClear(hasValue, "replacement ID for this marker");
    internal static string? ClearMarkerIdReason(string? block, bool hasValue) => block ?? ClearMarkerIdReason(hasValue);

    internal static string SharersCaption(string underlying, string? current) =>
        current == underlying ? "Also using " + ReferenceReadout.Id(ReferenceKind.Marker, underlying, ReferenceStatus.Ambiguous)
            : "Still using " + ReferenceReadout.Id(ReferenceKind.Marker, underlying, ReferenceStatus.Observed) + ", the underlying ID";
}
