// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing;

internal enum EditKind
{
    Move,
    Rotate,
    Follow,
    MilestoneLink,
    Activity,
    Binding,
    PadLength,
    MarkerId,
    Coverage,
    BellSound,
    Segments,
    TrackLocation,
    Wreck,
    Duplicate,
}

internal enum ObjectMode
{
    Move,
    Rotate,
    Snap,
    Follow,
}

internal static class SupportedEdits
{
    internal static readonly ObjectMode[] AllObjectModes =
    {
        ObjectMode.Move,
        ObjectMode.Rotate,
        ObjectMode.Snap,
        ObjectMode.Follow,
    };

    internal static ObjectMode InitialObjectMode(bool followsTrack) =>
        followsTrack ? ObjectMode.Follow : ObjectMode.Move;

    internal static bool UsesGizmo(ObjectMode mode) => mode is ObjectMode.Move or ObjectMode.Rotate;

    internal static ObjectMode ShownObjectMode(Edit placement, ObjectMode mode) =>
        placement.Reason != null && !UsesGizmo(mode) ? ObjectMode.Move : mode;

    internal static string? ObjectModeTip(
        ObjectMode mode,
        string? description,
        string? modeBlock,
        string? fieldBlock
    ) => EditReasons.Tooltip(description, modeBlock ?? (UsesGizmo(mode) ? fieldBlock : null));

    internal static string NameOf(EditKind kind) =>
        kind switch
        {
            EditKind.Move => "Move",
            EditKind.Rotate => "Rotate",
            EditKind.Follow => "Follow a track",
            EditKind.MilestoneLink => "Set milestone link",
            EditKind.Activity => "Activity",
            EditKind.Binding => "Set track binding",
            EditKind.PadLength => "Set pad length",
            EditKind.MarkerId => ReplacementMarkerIdState.SetMarkerId,
            EditKind.Coverage => "Edit crossing coverage",
            EditKind.BellSound => "Set crossing bell sound",
            EditKind.Segments => "Set construction segments",
            EditKind.TrackLocation => "Set track location",
            EditKind.Wreck => "Set whether the cars start derailed",
            EditKind.Duplicate => DuplicateState.Label,
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

    internal sealed class Edit
    {
        internal Edit(EditKind kind, Refusal? refusal, string? name = null)
        {
            Kind = kind;
            Name = name ?? NameOf(kind);
            Code = refusal?.Code ?? RefusalCode.None;
            Reason = EditReasons.Shown(refusal);
            Never = refusal != null && !PassingRefusals.Contains(refusal.Code);
        }

        internal EditKind Kind { get; }
        internal string Name { get; }
        internal RefusalCode Code { get; }
        internal string? Reason { get; }
        internal bool Never { get; }
    }

    static readonly HashSet<RefusalCode> PassingRefusals = new()
    {
        RefusalCode.Scene,
        RefusalCode.ParentInactive,
        RefusalCode.AttachedOutOfDate,
        RefusalCode.ControllerDisabled,
        RefusalCode.DuplicateMarkerId,
    };

    internal sealed class Live
    {
        internal bool? Present { get; set; }
        internal bool? Enabled { get; set; }
        internal Refusal? ActivitySwitched { get; set; }
        internal Refusal? DisableProblem { get; set; }
        internal Refusal? BellSoundReason { get; set; }
        internal Refusal? DuplicateReason { get; set; }
        internal bool? MovesCrossingSetup { get; set; }
        internal bool? MovesCrossing { get; set; }
        internal Refusal? MarkerIdReason { get; set; }
        internal Refusal? SharedTarget { get; set; }
        internal StarterSetups? Starters { get; set; }
        internal bool? HoldsConstructionSegments { get; set; }
    }

    internal const string CrossingNoActivity = "Disabling it can leave the gates down",
        CrossingObjectActivity = "Disabling it would take its crossing pads off the track",
        MarkerActivity = "Disabling it would take its track markers off the track",
        CrossingObjectEnable = "Enabling it would put its crossing pads on the track",
        MarkerEnable = "Enabling it would put its track markers on the track",
        NoConnections = "This object has no track or crossing settings";

    static bool IsConnectionEdit(EditKind kind) =>
        kind
            is EditKind.Binding
                or EditKind.PadLength
                or EditKind.MarkerId
                or EditKind.Segments
                or EditKind.TrackLocation
                or EditKind.Wreck
                or EditKind.Coverage
                or EditKind.BellSound;

    static string? ConnectionsUnavailable(SceneObservation? entry, IReadOnlyList<Edit> edits)
    {
        if (entry == null)
            return null;
        Edit? refusal = null;
        foreach (var edit in edits)
        {
            if (!IsConnectionEdit(edit.Kind))
                continue;
            if (!edit.Never)
                return null;
            refusal ??= edit;
        }
        return EditReasons.Sentence(
            refusal?.Reason
                ?? (
                    entry.FamilyId == FamilyId.TrackSpan
                        ? entry.LabeledInspectionOnly ?? ObjectOperations.EditReason(entry)
                        : NoConnections
                )
        );
    }

    static string? MilestoneUnavailable(SceneObservation? entry, IReadOnlyList<Edit> edits)
    {
        if (entry == null)
            return null;
        var link = Find(edits, EditKind.MilestoneLink);
        if (link is { Never: false })
            return null;
        return EditReasons.Sentence(link?.Reason ?? ObjectOperations.EditReason(entry));
    }

    internal static string? TabUnavailable(InspectorTab tab, SceneObservation? entry, IReadOnlyList<Edit> edits) =>
        tab switch
        {
            InspectorTab.Connections => ConnectionsUnavailable(entry, edits),
            InspectorTab.Milestone => MilestoneUnavailable(entry, edits),
            _ => null,
        };

    internal static InspectorTab AvailableTab(
        InspectorTab active,
        SceneObservation? entry,
        IReadOnlyList<Edit> edits
    ) => TabUnavailable(active, entry, edits) == null ? active : InspectorTab.Object;

    internal static bool CanEverDetach(string? structure) =>
        structure is TrackMarkerScene.Structure or MilepostScene.Structure;

    internal static bool CanEverClearBinding(Refusal? clearBindingRefusal) =>
        clearBindingRefusal?.Code is not (RefusalCode.AddedPadBinding or RefusalCode.AddedMarkerBinding);

    internal static bool EditsBinding(string? structure) =>
        FamilyDescriptors.ByStructure(structure)?.HoldsBinding == true;

    internal static bool HoldsBinding(FamilyId family) => FamilyDescriptors.ById(family)?.HoldsBinding == true;

    internal static bool FollowsGroup(SceneObservation? entry) => entry?.FollowsTrackGroup == true;

    internal static bool HoldsSegments(SceneObservation? entry, Live? live = null) =>
        entry != null
        && (
            entry.Identity.Structure == ConstructionSceneryScene.Structure
            || entry.Identity.Structure == SceneObjects.Structure
                && (
                    live?.HoldsConstructionSegments
                    ?? entry.ConnectionReferences.Any(reference =>
                        reference.IsBinding && reference.Kind == ReferenceKind.Segment
                    )
                )
        );

    internal static Edit Placement(SceneObservation entry, Live? live = null) =>
        new(EditKind.Move, PlacementRefusal(entry, live));

    static Refusal? PlacementRefusal(SceneObservation entry, Live? live)
    {
        var structure = entry.Identity.Structure;
        var moves =
            ObjectOperations.EditsCoverage(entry.Identity) ? live?.MovesCrossingSetup
            : structure == CrossingObjectScene.Structure ? live?.MovesCrossing
            : null;
        return structure == CrossingPadScene.Structure ? new Refusal(RefusalCode.PadFollowsTrack)
            : moves == false ? new Refusal(RefusalCode.GameBuild)
            : ObjectRefusal(entry, live);
    }

    static Refusal? LastingObjectRefusal(SceneObservation entry, Live? live) =>
        !ObjectOperations.EditableStructure(entry.Identity.Structure)
            ? entry.Refusal
                ?? (
                    String.IsNullOrWhiteSpace(entry.Operations)
                        ? new Refusal(RefusalCode.State)
                        : new Refusal(RefusalCode.Structure, entry.Operations)
                )
            : live?.SharedTarget;

    static Refusal? ObjectRefusal(SceneObservation entry, Live? live) =>
        LastingObjectRefusal(entry, live) ?? (live?.Present == false ? new Refusal(RefusalCode.Scene) : null);

    internal static Refusal? DuplicateMarkerId(SceneObservation? entry) =>
        entry is { DuplicateMarkerId: true } && ObjectOperations.TakesMarkerId(entry.Identity)
            ? new Refusal(RefusalCode.DuplicateMarkerId)
            : null;

    internal static IReadOnlyList<Edit> Of(SceneObservation? entry, Live? live = null)
    {
        if (entry == null)
            return Array.Empty<Edit>();
        var structure = entry.Identity.Structure;
        var starter = structure == StarterPlacementScene.Structure;
        var editable = ObjectOperations.EditableStructure(structure) && live?.Present != false;
        var coverage = ObjectOperations.EditsCoverage(entry.Identity);
        var whole = coverage || structure == CrossingObjectScene.Structure;
        var controller = structure == ConstructionSceneryScene.Structure;
        var lastingOwn = LastingObjectRefusal(entry, live);
        var own = ObjectRefusal(entry, live);
        var move = PlacementRefusal(entry, live);
        var duplicateId = DuplicateMarkerId(entry);
        var edits = new List<Edit>
        {
            new Edit(EditKind.Move, move),
            new Edit(EditKind.Rotate, move),
            new Edit(EditKind.Follow, move ?? duplicateId),
            new Edit(EditKind.MilestoneLink, move),
        };
        var enabled = live?.Enabled ?? entry.Enabled;
        edits.Add(
            new Edit(
                EditKind.Activity,
                (
                    controller ? new Refusal(RefusalCode.ControllerNoActivity)
                    : coverage ? new Refusal(RefusalCode.CrossingNoActivity)
                    : whole
                        ? new Refusal(enabled ? RefusalCode.CrossingObjectActivity : RefusalCode.CrossingObjectEnable)
                    : null
                )
                    ?? own
                    ?? ForEnable(live?.ActivitySwitched, enabled)
                    ?? (enabled ? live?.DisableProblem : null)
                    ?? duplicateId,
                enabled ? "Disable" : "Enable"
            )
        );
        if (starter)
        {
            edits.Add(new Edit(EditKind.TrackLocation, lastingOwn ?? duplicateId));
            edits.Add(new Edit(EditKind.MarkerId, lastingOwn ?? live?.MarkerIdReason));
            edits.Add(
                new Edit(
                    EditKind.Wreck,
                    lastingOwn ?? StarterPlacements.WreckRefusal(live?.Starters, entry.SetupReaders)
                )
            );
            return InScene(WithDuplicate(edits, entry, live), live);
        }
        if (HoldsSegments(entry, live))
        {
            edits.Add(new Edit(EditKind.Segments, lastingOwn));
            return InScene(WithDuplicate(edits, entry, live), live);
        }
        if (coverage)
        {
            edits.Add(new Edit(EditKind.Coverage, lastingOwn));
            edits.Add(new Edit(EditKind.BellSound, lastingOwn ?? live?.BellSoundReason));
        }
        if (HoldsBinding(entry.FamilyId))
            edits.Add(
                new Edit(
                    EditKind.Binding,
                    EditsBinding(structure)
                        ? lastingOwn ?? duplicateId
                        : own ?? entry.Refusal ?? new Refusal(RefusalCode.Structure, entry.Operations)
                )
            );
        if (structure == CrossingPadScene.Structure)
            edits.Add(new Edit(EditKind.PadLength, lastingOwn));
        if (EditsBinding(structure))
            edits.Add(
                new Edit(
                    EditKind.MarkerId,
                    lastingOwn
                        ?? (
                            ObjectOperations.TakesMarkerId(entry.Identity)
                                ? live?.MarkerIdReason
                                : new Refusal(RefusalCode.Replacement)
                        )
                )
            );
        return InScene(WithDuplicate(edits, entry, live), live);
    }

    static Refusal? ForEnable(Refusal? refusal, bool enabled) =>
        !enabled && refusal?.Code == RefusalCode.MarkerActivity
            ? new Refusal(RefusalCode.MarkerEnable, refusal.Detail)
            : refusal;

    static List<Edit> WithDuplicate(List<Edit> edits, SceneObservation entry, Live? live)
    {
        edits.Add(new Edit(EditKind.Duplicate, live?.DuplicateReason ?? DuplicateState.ReasonRefusal(entry, null)));
        return edits;
    }

    static IReadOnlyList<Edit> InScene(IReadOnlyList<Edit> edits, Live? live) =>
        live?.Present == false
            ? edits
                .Select(edit => edit.Never ? edit : new Edit(edit.Kind, new Refusal(RefusalCode.Scene), edit.Name))
                .ToArray()
            : edits;

    internal static Edit? Find(IEnumerable<Edit>? edits, EditKind kind) =>
        edits?.FirstOrDefault(edit => edit.Kind == kind);

    internal static IReadOnlyList<string> Lines(IReadOnlyList<Edit> edits)
    {
        var lines = new List<string>();
        var available = edits.Where(edit => edit.Reason == null).Select(edit => edit.Name).ToArray();
        if (available.Length != 0)
            lines.Add("Available: " + String.Join(", ", available));
        var unavailable = edits
            .Where(edit => edit.Reason != null)
            .GroupBy(edit => (edit.Reason ?? "").TrimEnd('.'))
            .ToArray();
        if (unavailable.Length != 0)
            lines.Add("Unavailable:");
        foreach (var group in unavailable)
            lines.Add("• " + group.Key + ": " + String.Join(", ", group.Select(edit => edit.Name)));
        return lines;
    }
}

internal static class ObjectOperations
{
    internal const string GroupOperations = "Move, rotate, enable, or disable the whole group.";
    internal const string CrossingObjectOperations =
        "Move or rotate the whole crossing. The crossbucks move together. The pads stay on their tracks.";
    internal const string CrossbuckOperations = "Move, rotate, enable, or disable this crossbuck.";
    internal const string PartOperations = "Move, rotate, enable, or disable this part.";
    internal const string ConstructionSceneryOperations =
        "Move or rotate the controller, make it follow a track, or set its construction segments.";
    internal const string MarkerOperations = "Edit track binding, placement, and activity.";
    internal const string CrossingControllerOperations =
        "Move or rotate the crossing setup, edit circuit coverage, add detection, or choose a bell sound.";
    internal const string MastOperations = "Move, rotate, enable, or disable this mast with its light and gate.";
    internal const string BellOperations = "Move, rotate, enable, or disable this bell.";
    internal static readonly string DetectionSpanOperations = NotEditable(
        "Edit coverage on the crossing controller's Connections tab."
    );
    internal const string MilepostOperations =
        "Move, rotate, enable, or disable the milepost, or change its track binding.";
    internal const string PadOperations =
        "Change the pad's track location to move it. You can also enable or disable it.";

    internal const string NoTrackBinding = "Only markers, mileposts and pads use bindings";
    internal const string ControllerNoActivity =
        "Disabling it would stop bridge parts from following construction state";
    internal const string PadFollowsTrack = "Placed by its track binding";

    internal const string SharedPathBlock = "This path matches more than one object";
    const string SharedPathTail =
        " objects share this hierarchy path. The scene patch file can't identify this object by its path alone";
    internal const string KeyMarkerIdField = "Target marker ID",
        KeyPositionField = "Target map position";
    internal const string KeyMarkerIdTooltip =
        "This object's marker ID in the game. Other objects share its hierarchy path, "
        + "so the scene patch file uses both the path and this ID to identify it.";
    internal const string KeyPositionTooltip =
        "The map coordinates (x and z) where the game placed this object. Other objects share its "
        + "hierarchy path, so the scene patch file uses both the path and these coordinates to identify it.";

    static readonly HashSet<string> EditableStructures = new(StringComparer.Ordinal)
    {
        LocationSigns.Structure,
        BridgeScene.Structure,
        TrackMarkerScene.Structure,
        MilepostScene.Structure,
        CrossingCoverageScene.Structure,
        CrossingPadScene.Structure,
        SceneObjects.Structure,
        ChildObjects.Structure,
        StationMapIconRules.Structure,
        SpawnPoints.Structure,
        ExistingEquipmentScene.MastStructure,
        ExistingEquipmentScene.BellStructure,
        ConstructionSceneryScene.Structure,
        CrossingObjectScene.Structure,
        StarterPlacementScene.Structure,
    };

    internal static string NotEditable(string? reason) => EditReasons.Labeled(ReasonLabel.NotEditable, reason);

    internal static Refusal NotYetSupported(string kind) =>
        new Refusal(RefusalCode.Family, kind + " cannot be edited", ReasonLabel.NotYetSupported);

    static string? GroupMoveRefusal(SceneObjectVerdict? verdict) =>
        verdict != null && verdict.Disposition != GroupDisposition.Group && verdict.ReasonIsSentence
            ? verdict.Reason ?? ""
            : null;

    internal static Refusal? GroupInspectionOnlyRefusal(SceneObjectVerdict? verdict, FamilyId family)
    {
        if (verdict?.Disposition == GroupDisposition.Group)
            return null;
        if (verdict != null && GroupMoveRefusal(verdict) is { } reason)
            return new Refusal(
                verdict.RefusalCode != RefusalCode.None ? verdict.RefusalCode : RefusalCode.Structure,
                reason,
                ReasonLabel.NotEditableAsGroup
            );
        return NotYetSupported(verdict?.Reason ?? "this " + family.ToFamilyName()?.ToLowerInvariant());
    }

    internal static Refusal? InspectionOnlyRefusal(FamilyId family, bool supportedKind) =>
        supportedKind || family == FamilyId.BridgeConstruction
            ? null
            : NotYetSupported("Objects listed under " + family.ToFamilyName());

    internal static Refusal? SpanInspectionOnlyRefusal(bool controllerHolds) =>
        InspectionOnlyRefusal(FamilyId.TrackSpan, controllerHolds);

    internal static bool RefusedEquipment(FamilyId family, Refusal? refusal) =>
        (family == FamilyId.CrossingMast || family == FamilyId.CrossingBell) && refusal != null;

    internal static Refusal? SharedPathRefusal(int holders) =>
        holders > 1 ? new Refusal(RefusalCode.SharedPath, holders + SharedPathTail) : null;

    internal static string KeyPosition(double[] at) => EnteredEditValues.MapPositionLine(at[0], at[1]);

    internal static string? EditReason(SceneObservation? entry)
    {
        if (entry == null)
            return EditReasons.State;
        if (entry.Refusal != null)
            return EditReasons.Short(entry.Refusal);
        return String.IsNullOrWhiteSpace(entry.Operations) ? EditReasons.State : EditReasons.Structure;
    }

    internal static string? InspectorEditBlock(bool editable, SceneObservation? entry) =>
        editable ? null : EditReason(entry);

    internal static bool EditableStructure(string? structure) =>
        structure != null && EditableStructures.Contains(structure);

    internal static bool SupportsMarkerId(string? structure) =>
        structure != null && (ModObjects.IsSceneMarker(structure) || structure == StarterPlacementScene.Structure);

    internal static bool TakesMarkerId(TargetIdentity? identity) => SupportsMarkerId(identity?.Structure);

    internal static bool EditsCoverage(TargetIdentity? identity) =>
        identity?.Structure == CrossingCoverageScene.Structure;

    internal static string TrackGroup(bool heldInactive, bool canToggle, string? keeper = null) =>
        heldInactive || keeper != null
            ? (heldInactive ? "This mod" : keeper)
                + " keeps the object inactive."
                + (
                    canToggle
                        ? " Click Enable to let the track group control it again, so it's active only while that group is enabled."
                        : ""
                )
            : "Activity follows the track group." + (canToggle ? " Click Disable to keep the object inactive." : "");
}
