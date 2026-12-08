// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing;

internal static class ObjectOperations {
    internal const string NotEditablePrefix = "Not editable: ", NotYetSupportedPrefix = "Not yet supported: ",
        NotEditableAsGroupPrefix = "Not editable as a group: ";

    internal const string GroupOperations = "Move, rotate, enable, or disable the whole group.";
    internal const string CrossingObjectOperations = "Move or rotate the whole crossing. The crossbucks move together. The pads stay on their tracks.";
    internal const string CrossbuckOperations = "Move, rotate, enable, or disable this crossbuck.";
    internal const string PartOperations = "Move, rotate, enable, or disable this part.";
    internal const string ConstructionSceneryOperations = "Move or rotate the controller, make it follow a track, or set its construction segments.";
    internal const string MarkerOperations = "Edit track binding, placement, and activity.";
    internal const string CrossingControllerOperations =
        "Move or rotate the crossing setup, edit circuit coverage, add detection, or choose a bell sound.";
    internal const string MastOperations = "Move, rotate, enable, or disable this mast with its light and gate.";
    internal const string BellOperations = "Move, rotate, enable, or disable this bell.";
    internal const string DetectionSpanOperations = NotEditablePrefix + "Edit coverage on the crossing controller's Connections tab.";
    internal const string MilepostOperations = "Move, rotate, enable, disable, or change the milepost's track binding.";
    internal const string PadOperations = "Change the pad's track location to move it. You can also enable or disable it.";

    internal const string GroupEnableReason = "Clear activity restores track group control";
    internal const string NoTrackBinding = "Only markers, mileposts and pads use bindings";
    internal const string ControllerNoActivity = "Disabling it would stop bridge parts from following construction state";
    internal const string PadFollowsTrack = "Placed by its track binding";

    internal const string SharedPathBlock = "This path doesn't identify one object";
    const string SharedPathTail = " objects have this hierarchy path. A scene patch file target can't single out this object";
    internal const string KeyMarkerIdField = "Target marker ID", KeyPositionField = "Target map position";
    internal const string KeyMarkerIdTooltip = "This object's marker ID in the game. Other objects share its hierarchy path, "
        + "so the scene patch file uses both the path and this ID to identify it.";
    internal const string KeyPositionTooltip = "The map coordinates (x and z) where the game placed this object. Other objects share its "
        + "hierarchy path, so the scene patch file uses both the path and these coordinates to identify it.";

    static readonly HashSet<string> EditableStructures = new(StringComparer.Ordinal) {
        LocationSigns.Structure, BridgeScene.Structure, TrackMarkerScene.Structure, MilepostScene.Structure, CrossingCoverageScene.Structure,
        CrossingPadScene.Structure, SceneObjects.Structure, ChildObjects.Structure, StationMapIconRules.Structure, SpawnPoints.Structure,
        ExistingEquipmentScene.MastStructure, ExistingEquipmentScene.BellStructure, ConstructionSceneryScene.Structure,
        CrossingObjectScene.Structure, StarterPlacementScene.Structure };

    internal static string NotEditable(string reason) => NotEditablePrefix + reason;
    internal static string NotYetSupported(string kind) => NotYetSupportedPrefix + kind + " cannot be edited";

    static string? NotEditableReason(string? operations) =>
        operations != null && operations.StartsWith(NotEditablePrefix, StringComparison.Ordinal) ? operations.Substring(NotEditablePrefix.Length) : null;

    internal static string? NotEditableAsGroup(string? inspectionOnly) =>
        inspectionOnly != null && inspectionOnly.StartsWith(NotEditableAsGroupPrefix, StringComparison.Ordinal)
            ? inspectionOnly.Substring(NotEditableAsGroupPrefix.Length) : null;

    internal static Refusal? GroupInspectionOnlyRefusal(SceneObjectVerdict? verdict, string family) {
        if (verdict?.Disposition == GroupDisposition.Group) return null;
        if (verdict != null && verdict.ReasonIsSentence)
            return new Refusal(verdict.RefusalCode != RefusalCode.None ? verdict.RefusalCode : RefusalCode.Structure, NotEditableAsGroupPrefix + verdict.Reason);
        return new Refusal(RefusalCode.Family, NotYetSupported(verdict?.Reason ?? "this " + family.ToLowerInvariant()));
    }

    internal static Refusal? InspectionOnlyRefusal(string family, bool supportedKind) =>
        supportedKind || SceneFamilies.Parse(family) == FamilyId.BridgeConstruction ? null
            : new Refusal(RefusalCode.Family, NotYetSupported("Objects listed under " + family));

    internal static Refusal? SpanInspectionOnlyRefusal(bool controllerHolds) =>
        InspectionOnlyRefusal(FamilyId.TrackSpan.ToFamilyName(), controllerHolds);

    internal static bool RefusedEquipment(FamilyId family, string? operations) =>
        (family == FamilyId.CrossingMast || family == FamilyId.CrossingBell) && NotEditableReason(operations) != null;
    internal static bool RefusedEquipment(string family, string? operations) => RefusedEquipment(SceneFamilies.Parse(family), operations);

    internal static Refusal? SharedPathRefusal(int holders) => holders > 1 ? new Refusal(RefusalCode.SharedPath, holders + SharedPathTail) : null;
    internal static string KeyPosition(double[] at) => "x " + ShownNumber.Text(at[0]) + ", z " + ShownNumber.Text(at[1]);

    internal static string? EditReason(SceneObservation? entry) {
        if (entry == null) return EditReasons.State;
        if (entry.Refusal != null) return EditReasons.Short(entry.Refusal);
        return String.IsNullOrWhiteSpace(entry.Operations) ? EditReasons.State : EditReasons.Structure;
    }
    internal static string? InspectorEditBlock(bool editable, SceneObservation? entry) => editable ? null : EditReason(entry);

    internal static bool EditableStructure(string? structure) => structure != null && EditableStructures.Contains(structure);
    internal static bool SupportsMarkerId(string? structure) =>
        structure != null && (ModObjects.IsSceneMarker(structure) || structure == StarterPlacementScene.Structure);
    internal static bool TakesMarkerId(TargetIdentity? identity) => SupportsMarkerId(identity?.Structure);
    internal static bool EditsCoverage(TargetIdentity? identity) => identity?.Structure == CrossingCoverageScene.Structure;

    internal static Refusal? ActivityRefusal(bool enable, bool followsGroup) =>
        enable && followsGroup ? new Refusal(RefusalCode.GroupEnable, GroupEnableReason) : null;
    internal static string TrackGroup(bool editable) => editable
        ? "Activity follows the track group. Disable keeps it inactive. Clear activity returns control to the track group."
        : "Activity follows the track group.";
}
