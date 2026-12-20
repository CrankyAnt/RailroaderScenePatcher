// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing;

internal static class MarkerIdClaims
{
    internal static IEnumerable<string> Declarations(JObject modification)
    {
        var markerId = modification[ReplacementMarkerIds.Member];
        if (
            markerId?.Type == JTokenType.String
            && (string?)markerId is string single
            && !String.IsNullOrWhiteSpace(single)
        )
            yield return single;
        if (modification[ModObjects.PartMarkerIdsMember] is not JArray parts)
            yield break;
        foreach (
            var id in parts
                .Where(value => value.Type == JTokenType.String)
                .Select(value => (string?)value)
                .OfType<string>()
                .Where(value => !String.IsNullOrWhiteSpace(value))
                .Distinct(StringComparer.Ordinal)
        )
        {
            yield return id;
        }
    }

    internal static Dictionary<string, List<PatchSource>> Loaded(SceneTargetHandler scene, IEnumerable<LoadedMod> mods)
    {
        var claims = new Dictionary<string, List<PatchSource>>(StringComparer.Ordinal);
        var read = new HashSet<string>(StringComparer.Ordinal);
        foreach (var mod in mods)
        {
            if (mod == null || !mod.Applicable || !read.Add(mod.Source.Identifier))
                continue;
            if (
                ScenePatchFile.Load(mod.Json) is not ScenePatchFile file
                || SceneTargetMapCheck.Problem(scene, file.MapId) != null
            )
                continue;
            foreach (
                var id in file
                    .Items.SelectMany(Declarations)
                    .Where(id => ReplacementMarkerIds.Problem(id) == null)
                    .Distinct(StringComparer.Ordinal)
            )
            {
                if (!claims.TryGetValue(id, out var sources))
                    claims.Add(id, sources = new List<PatchSource>());
                sources.Add(mod.Source);
            }
        }
        return claims;
    }

    internal static string OtherFile(string id, IReadOnlyList<PatchSource> sources) =>
        ReferenceReadout.Id(ReferenceKind.Marker, id, ReferenceStatus.Observed)
        + (sources.Count == 1 ? " is declared in a scene patch file from " : " is declared in scene patch files from ")
        + String.Join(", ", sources.Select(Name))
        + ". "
        + WindowGuidance.ChooseAnotherId;

    internal static MarkerIdProblem? Refusal(
        string? id,
        HashSet<string> local,
        IReadOnlyDictionary<string, List<PatchSource>> other
    )
    {
        if (id == null)
            return null;
        if (local.Contains(id))
            return new MarkerIdProblem(MarkerIdProblemKind.Taken, ReplacementMarkerIds.Shared(id));
        return other.TryGetValue(id, out var sources)
            ? new MarkerIdProblem(MarkerIdProblemKind.Taken, OtherFile(id, sources))
            : null;
    }

    internal static string Conflict(string id, IReadOnlyList<PatchSource> sources) =>
        ReferenceReadout.Id(ReferenceKind.Marker, id, ReferenceStatus.Observed)
        + " is declared by "
        + String.Join(", ", sources.Select(Name))
        + ". The conflicting declarations were refused.";

    static string Name(PatchSource source) =>
        source.Name == null || source.Name == source.Identifier
            ? source.Identifier
            : source.Name + " [" + source.Identifier + "]";
}

internal static class ReplacementMarkerIdState
{
    internal const string SetMarkerId = "Set replacement ID",
        ClearMarkerId = "Clear replacement ID",
        RepairDuplicateId = "Repair duplicate marker ID";
    internal const string GenerateId = "Generate";
    internal const string SetIdOnConnections = "Set replacement ID on the Connections tab";
    internal const string SetIdOnConnectionsTip =
        "Open the Connections tab. In its Replacement ID section, enter a replacement ID and click Set replacement ID.";
    internal const string ReplacementIdInstruction =
        "Click Generate or enter an unused ID. Enter at least one character, with no spaces at either end. "
        + "The prefixes passengerStop: and flare: are reserved.";
    internal const string ReplacementIdTip =
        "The game registers this marker's track location under this ID. A replacement ID repairs a duplicate "
        + "marker ID. The patcher doesn't check Lua scripts or other mods that look up markers by ID.";

    internal static string GenerateMarkerIdTip =>
        "Fill the field with a random, unused ID that starts with "
        + ReplacementMarkerIds.GeneratedPrefix
        + ". You can edit the ID. To use a different prefix for future IDs, replace the text before the underscore with unaccented letters and digits.";

    internal static bool ShowsDuplicateRepairs(string? structure, bool offersRepair, bool hasReplacementId) =>
        ObjectOperations.SupportsMarkerId(structure) && (offersRepair || hasReplacementId);

    internal static bool OffersDuplicateRepair(string? structure, bool duplicateMarkerId) =>
        ObjectOperations.SupportsMarkerId(structure) && duplicateMarkerId;

    internal static string? DuplicateRepairReason(bool offersRepair, string? replacementIdReason, string? currentId) =>
        offersRepair ? replacementIdReason
        : currentId == null || currentId.Trim().Length == 0 ? "This marker already has a replacement ID."
        : "This marker already uses "
            + ReferenceReadout.Id(ReferenceKind.Marker, currentId, ReferenceStatus.Observed)
            + " as its replacement ID.";

    internal static string NoDetectedProblems(bool offersDuplicateRepair) =>
        offersDuplicateRepair
            ? "None while the marker is inactive. Repair the duplicate marker ID before changing whether the marker is enabled, what it binds to, or what it follows."
            : "None detected";

    internal static string ProblemText(InspectionProblem problem, string? repairedId, string? segment)
    {
        if (repairedId == null || problem.Kind != InspectionProblemKind.MarkerBinding)
            return problem.Text;
        return ReferenceReadout.Id(ReferenceKind.Marker, repairedId, ReferenceStatus.Stored)
            + " was the duplicate ID before the repair. "
            + (
                segment == null || segment.Trim().Length == 0
                    ? "The marker has no track binding."
                    : "The track binding names "
                        + ReferenceReadout.Id(ReferenceKind.Segment, segment, ReferenceStatus.Missing)
                        + "."
            )
            + " Click Repair with guided task, or set the track binding on the Connections tab.";
    }

    internal static Refusal? MarkerIdUnavailableRefusal(bool generic, string? underlying, int sharers, bool hasValue) =>
        !generic ? new Refusal(RefusalCode.Replacement)
        : hasValue ? null
        : underlying == null ? new Refusal(RefusalCode.CurrentId)
        : sharers == 0 ? new Refusal(RefusalCode.UniqueId)
        : null;

    internal static string? MarkerIdUnavailable(bool generic, string? underlying, int sharers, bool hasValue) =>
        MarkerIdUnavailableRefusal(generic, underlying, sharers, hasValue)?.ShortText;

    internal static string? MarkerIdSetReason(string? block, string text, string? current)
    {
        if (block != null)
            return block;
        var problem = ReplacementMarkerIds.Problem(text);
        if (problem != null)
            return EditReasons.Sentence(problem);
        return text == current ? "The field already contains the marker's current ID." : null;
    }

    internal static string? ClearMarkerIdReason(bool hasValue) =>
        EditReasons.NothingToClear(hasValue, "replacement ID for this marker");

    internal static string? ClearMarkerIdReason(string? block, bool hasValue) => block ?? ClearMarkerIdReason(hasValue);

    internal static string SharersCaption(string underlying, string? current) =>
        current == underlying ? "Also using this marker's ID" : "Still using this marker's previous ID";

    internal static string SharedId(string underlying, string? current) =>
        current == underlying
            ? ReferenceReadout.Id(ReferenceKind.Marker, underlying, ReferenceStatus.Ambiguous)
            : ReferenceReadout.Id(ReferenceKind.Marker, underlying, ReferenceStatus.Observed)
                + ". This marker had this ID before the replacement.";
}
