// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core;

namespace RailroaderScenePatcher {
    // Presentation of typed refusals. Runtime checks retain their diagnostic detail; the window
    // names the same short reason wherever it explains an unavailable edit.
    internal static class EditReasons {
        internal const string Structure = "Its structure isn't supported", State = "Its state can't be read",
            Scene = "Its scene isn't loaded", Members = "Required game support is unavailable",
            References = "Its marker references can't be read", Family = "This family has no supported edits",
            Fixed = "Uses fixed placement", Crossing = "Edit it on its crossing controller",
            Starter = "Has no effect on where cars start", Replacement = "Requires a supported scene marker",
            NoReader = "No new-game car placement uses it", SeveralReaders = "Several new-game car placements use it",
            Setups = "The new-game setups can't be read", CurrentId = "Its current ID can't be read",
            UniqueId = "No other object uses its marker ID", Camera = "The game switches it by camera distance",
            ParentInactive = "Its parent object must be active", AttachedOutOfDate = "Its attached object is out of date",
            ControllerDisabled = "Its crossing controller is disabled", GameBuild = "Not supported on this game build",
            ProgressionUnread = "Progression data can't be read", MapFeatureUnread = "Map feature data can't be read",
            SharedActivity = "Progression or a map feature controls it", TrackGroupActivity = "Its track group controls its activity",
            CrossingPad = "Edit its crossing pad separately", SpawnPoints = "Edit its spawn points one by one",
            MapIcon = "Edit its map icon separately", StationClickSpots = "Contains a station click spot",
            ConstructionController = "It has a construction controller", OnMilepost = "Edit it on its milepost",
            OnCrossingPad = "Edit it on its crossing pad", OnGroup = "Edit it on its group",
            WholeGroup = "Edit the whole group instead", Parts = "Edit its parts directly", Groups = "Edit its groups instead";

        internal static string Text(RefusalCode code) {
            switch (code) {
                case RefusalCode.Structure: return Structure;
                case RefusalCode.State: return State;
                case RefusalCode.Scene: return Scene;
                case RefusalCode.Members: return Members;
                case RefusalCode.References: return References;
                case RefusalCode.Family: return Family;
                case RefusalCode.Fixed: return Fixed;
                case RefusalCode.Crossing: return Crossing;
                case RefusalCode.Starter: return Starter;
                case RefusalCode.Replacement: return Replacement;
                case RefusalCode.NoReader: return NoReader;
                case RefusalCode.SeveralReaders: return SeveralReaders;
                case RefusalCode.Setups: return Setups;
                case RefusalCode.CurrentId: return CurrentId;
                case RefusalCode.UniqueId: return UniqueId;
                case RefusalCode.Camera: return Camera;
                case RefusalCode.ParentInactive: return ParentInactive;
                case RefusalCode.AttachedOutOfDate: return AttachedOutOfDate;
                case RefusalCode.ControllerDisabled: return ControllerDisabled;
                case RefusalCode.GameBuild: return GameBuild;
                case RefusalCode.ProgressionUnread: return ProgressionUnread;
                case RefusalCode.MapFeatureUnread: return MapFeatureUnread;
                case RefusalCode.SharedActivity: return SharedActivity;
                case RefusalCode.TrackGroupActivity: return TrackGroupActivity;
                case RefusalCode.CrossingPad: return CrossingPad;
                case RefusalCode.SpawnPoints: return SpawnPoints;
                case RefusalCode.MapIcon: return MapIcon;
                case RefusalCode.StationClickSpots: return StationClickSpots;
                case RefusalCode.ConstructionController: return ConstructionController;
                case RefusalCode.OnMilepost: return OnMilepost;
                case RefusalCode.OnCrossingPad: return OnCrossingPad;
                case RefusalCode.OnGroup: return OnGroup;
                case RefusalCode.WholeGroup: return WholeGroup;
                case RefusalCode.Parts: return Parts;
                case RefusalCode.Groups: return Groups;
                case RefusalCode.CrossingNoActivity: return SupportedEdits.CrossingNoActivity;
                case RefusalCode.PadFollowsTrack: return CommandBand.PadFollowsTrack;
                case RefusalCode.ControllerNoPlacement: return CommandBand.ControllerNoPlacement;
                case RefusalCode.ControllerNoActivity: return CommandBand.ControllerNoActivity;
                case RefusalCode.BellNoRotation: return CommandBand.BellNoRotation;
                case RefusalCode.GroupEnable: return CommandBand.GroupEnableReason;
                case RefusalCode.SharedPath: return CommandBand.SharedPathBlock;
                case RefusalCode.NoTrackBinding: return CommandBand.NoTrackBinding;
                default: return null;
            }
        }

        internal static string Short(RefusalCode code) =>
            code == RefusalCode.None ? null : Text(code) ?? Structure;

        internal static string Short(Refusal refusal) =>
            refusal == null || refusal.Code == RefusalCode.None ? null : Text(refusal.Code) ?? Structure;

        // Other failures, such as an invalid entered value or incomplete cleanup, keep their own correction text.
        internal static string Message(RefusalCode code, string fallback) =>
            code == RefusalCode.None ? fallback : Text(code) ?? fallback;

        internal static string Message(Refusal refusal) =>
            refusal == null || refusal.Code == RefusalCode.None ? null : Text(refusal.Code) ?? refusal.Detail;

        // Every fixed reason in the ticket. No reason contains a runtime identifier or a family placeholder.
        internal static readonly string[] Known = {
            SupportedEdits.CrossingNoActivity, CommandBand.PadFollowsTrack, CommandBand.ControllerNoPlacement, CommandBand.ControllerNoActivity,
            Fixed, CommandBand.BellNoRotation, Starter, CommandBand.GroupEnableReason, Camera,
            SharedActivity, ProgressionUnread, MapFeatureUnread,
            Replacement, CommandBand.SharedPathBlock, CurrentId, UniqueId, Crossing, Scene, State,
            CrossingPad, NoReader, SeveralReaders, Setups,
            CommandBand.NoTrackBinding, References, Members, Structure,
            SpawnPoints, MapIcon, StationClickSpots, ConstructionController, Family,
            WholeGroup, Parts, Groups,
            GameBuild, ParentInactive, AttachedOutOfDate,
            ControllerDisabled, OnMilepost, OnCrossingPad,
            TrackGroupActivity, OnGroup
        };
    }
}
