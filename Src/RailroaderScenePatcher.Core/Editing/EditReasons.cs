// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing;

internal static class EditReasons
{
    internal const string Structure = "This object type isn't supported",
        State = "Its state can't be read",
        Scene = "Its scene isn't loaded",
        Members = "Required game support is unavailable",
        References = "Its marker references can't be read",
        Family = "This family has no supported edits",
        Crossing = "Edit it on its crossing controller",
        Replacement = "Requires a supported scene marker",
        NoReader = "No new-game car placement uses it",
        SeveralReaders = "Several new-game car placements use it",
        Setups = "The new-game setups can't be read",
        CurrentId = "Its current ID can't be read",
        UniqueId = "No other object uses its marker ID",
        DuplicateMarkerId = "Repair the duplicate marker ID first",
        Camera = "The game switches it on or off based on the distance to the camera",
        ParentInactive = "Its parent object must be active",
        AttachedOutOfDate = "The attached object has changed",
        ControllerDisabled = "Its crossing controller is disabled",
        GameBuild = "Not supported on this game build",
        ProgressionUnread = "Progression data can't be read",
        MapFeatureUnread = "Map feature data can't be read",
        SharedActivity = "Progression or a map feature controls it",
        TrackGroupActivity = "Its track group controls its activity",
        CrossingPad = "Edit its crossing pad separately",
        SpawnPoints = "Edit its spawn points one by one",
        MapIcon = "Edit its map icon separately",
        StationClickSpots = "It contains a station click spot",
        ConstructionController = "It has a construction controller",
        OnMilepost = "Edit it on its milepost",
        OnCrossingPad = "Edit it on its crossing pad",
        OnGroup = "Edit it on its group",
        WholeGroup = "Edit the whole group",
        Parts = "Edit its parts directly",
        Groups = "Edit its groups";

    internal static string? Text(RefusalCode code)
    {
        switch (code)
        {
            case RefusalCode.Structure:
                return Structure;
            case RefusalCode.State:
                return State;
            case RefusalCode.Scene:
                return Scene;
            case RefusalCode.Members:
                return Members;
            case RefusalCode.References:
                return References;
            case RefusalCode.Family:
                return Family;
            case RefusalCode.Crossing:
                return Crossing;
            case RefusalCode.Replacement:
                return Replacement;
            case RefusalCode.NoReader:
                return NoReader;
            case RefusalCode.SeveralReaders:
                return SeveralReaders;
            case RefusalCode.Setups:
                return Setups;
            case RefusalCode.CurrentId:
                return CurrentId;
            case RefusalCode.UniqueId:
                return UniqueId;
            case RefusalCode.DuplicateMarkerId:
                return DuplicateMarkerId;
            case RefusalCode.Camera:
                return Camera;
            case RefusalCode.ParentInactive:
                return ParentInactive;
            case RefusalCode.AttachedOutOfDate:
                return AttachedOutOfDate;
            case RefusalCode.ControllerDisabled:
                return ControllerDisabled;
            case RefusalCode.GameBuild:
                return GameBuild;
            case RefusalCode.ProgressionUnread:
                return ProgressionUnread;
            case RefusalCode.MapFeatureUnread:
                return MapFeatureUnread;
            case RefusalCode.SharedActivity:
                return SharedActivity;
            case RefusalCode.TrackGroupActivity:
                return TrackGroupActivity;
            case RefusalCode.CrossingPad:
                return CrossingPad;
            case RefusalCode.SpawnPoints:
                return SpawnPoints;
            case RefusalCode.MapIcon:
                return MapIcon;
            case RefusalCode.StationClickSpots:
                return StationClickSpots;
            case RefusalCode.ConstructionController:
                return ConstructionController;
            case RefusalCode.OnMilepost:
                return OnMilepost;
            case RefusalCode.OnCrossingPad:
                return OnCrossingPad;
            case RefusalCode.OnGroup:
                return OnGroup;
            case RefusalCode.WholeGroup:
                return WholeGroup;
            case RefusalCode.Parts:
                return Parts;
            case RefusalCode.Groups:
                return Groups;
            case RefusalCode.CrossingNoActivity:
                return SupportedEdits.CrossingNoActivity;
            case RefusalCode.CrossingObjectActivity:
                return SupportedEdits.CrossingObjectActivity;
            case RefusalCode.MarkerActivity:
                return SupportedEdits.MarkerActivity;
            case RefusalCode.CrossingObjectEnable:
                return SupportedEdits.CrossingObjectEnable;
            case RefusalCode.MarkerEnable:
                return SupportedEdits.MarkerEnable;
            case RefusalCode.PadFollowsTrack:
                return ObjectOperations.PadFollowsTrack;
            case RefusalCode.ControllerNoActivity:
                return ObjectOperations.ControllerNoActivity;
            case RefusalCode.SharedPath:
                return ObjectOperations.SharedPathBlock;
            case RefusalCode.NoTrackBinding:
                return ObjectOperations.NoTrackBinding;
            case RefusalCode.NoBindingToClear:
                return NoBindingToClear;
            case RefusalCode.AddedPadBinding:
                return AddedPadBinding;
            case RefusalCode.AddedMarkerBinding:
                return AddedMarkerBinding;
            default:
                return null;
        }
    }

    internal static string? Short(RefusalCode code) => code == RefusalCode.None ? null : Text(code) ?? Structure;

    internal static string? Shown(Refusal? refusal) =>
        refusal?.Code == RefusalCode.Other ? refusal.Detail : Short(refusal);

    internal static string? Short(Refusal? refusal) =>
        refusal == null || refusal.Code == RefusalCode.None ? null : Text(refusal.Code) ?? Structure;

    internal static string? Message(RefusalCode code, string? fallback) =>
        code == RefusalCode.None ? fallback : Text(code) ?? fallback;

    internal static string Labeled(ReasonLabel label, string? reason) =>
        label switch
        {
            ReasonLabel.NotEditable => "Not editable: ",
            ReasonLabel.NotYetSupported => "Not yet supported: ",
            ReasonLabel.NotEditableAsGroup => "Not editable as a group: ",
            _ => "",
        } + reason;

    internal static string Sentence(string? reason)
    {
        var text = (reason ?? "").Trim();
        return text.Length == 0 ? text : FullStop(Char.ToUpperInvariant(text[0]) + text.Substring(1));
    }

    internal static string FullStop(string text) =>
        text.EndsWith(".", StringComparison.Ordinal)
        || text.EndsWith("?", StringComparison.Ordinal)
        || text.EndsWith("!", StringComparison.Ordinal)
            ? text
            : text + ".";

    internal static string EditingLine(string? block) =>
        (block ?? "").Trim() is { Length: > 0 } text ? FullStop(text) : "";

    internal static string? Tooltip(string? description, string? reason) =>
        String.IsNullOrEmpty(reason) ? description : Sentence(reason);

    internal static string? BlockedValueTip(string? block) => Tooltip(null, block);

    internal const string InspectFirst = "Inspect an object first.",
        SelectionUnavailable = "World selection is unavailable.",
        PickPending = "Finish or cancel the track or node pick first.";
    internal const string SeveralSelected = "Several objects are selected. Select one object to use this.";
    internal const string NothingToSelect =
        "The loaded map has no objects that the patcher can edit, so there is nothing to select in the world.";

    internal static string? SelectInWorld(bool available, bool pending, bool placing) =>
        !available ? SelectionUnavailable
        : pending ? PickPending
        : placing
            ? "Clicking in the world places the mod object, so you can't select anything. Place the object, click Release or press Esc to stop placing, or click Cancel to discard it."
        : null;

    internal static string? NeedsOneObject(ObjectSelection selection) =>
        selection.Several ? SeveralSelected
        : selection.Any ? null
        : InspectFirst;

    internal static string NotPossibleFor(string name, string? reason) =>
        "Not possible for " + name + ". " + Sentence(reason);

    internal static string? Focus(ObjectSelection selection, string? noTarget = null) =>
        NeedsOneObject(selection) is { } needed ? needed
        : String.IsNullOrEmpty(noTarget) ? null
        : noTarget;

    internal static string? Clear(bool inspected, bool pending) =>
        inspected || pending ? null : "There is no selection to clear.";

    internal static string? NothingToClear(bool hasValue, string subject) =>
        hasValue ? null : "This mod sets no " + subject + ".";

    internal const string NoBindingToClear = "This mod sets no track binding for this object.",
        AddedPadBinding = "This mod adds this crossing pad, so there's no earlier binding to restore.",
        AddedMarkerBinding =
            "This mod adds this object, so there's no earlier binding to restore. To remove the binding, click Detach.";

    internal static string? ClearLocationReason(bool hasValue) =>
        NothingToClear(hasValue, "track location for this marker");
}
