// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;

namespace RailroaderScenePatcher.Core.Scene {
    // Why the patcher refuses to edit a scene object group or part, and which verdicts resolve a target: a listed group or
    // part, or one the patcher refuses with a stated reason.
    public static class SceneObjectRefusals {
        public const string MapIconReason = "The patcher can't move this group because it contains a map icon.";
        public const string StationAgentReason = "This group can't be moved as a whole because it contains a station click spot. "
            + "Edit station click spots in the Map Editor.";
        public const string CrossingPadReason = "A track binding places this group's crossing pad, so the group can't move as a whole. "
            + "Edit the crossing pad marker separately.";
        public const string SpawnPointReason = "This group contains spawn points and can't move as a whole. "
            + "Edit its spawn points separately.";
        public const string ConstructionOutsideBridge = "This group can't be moved as a whole because it contains a construction "
            + "controller and isn't a supported rail bridge.";
        public const string GroupContainsNativeData = "This group contains native map data. Edit the native objects in the Map Editor.";
        // Disabling a group with track markers would deactivate the markers and drop their track registrations.
        public const string MarkerActivityRefusal = "This object contains track markers, so you can't enable or disable it. "
            + "Disabling it would take its markers off the track.";
        public const string CullerOnlyRefusal = "This path names an object that only carries a simple culler, which isn't an editable "
            + "part. Edit its parts directly.";
        public const string BridgePartIsGrouped = "This path names a part of a rail bridge. Edit the bridge or select the part under "
            + "it in the outliner.";
        public const string BridgeModelRefusal = "This path names a model of a rail bridge part. Edit the part that holds it.";
        public const string GroupHolderRefusal = "This object only holds other groups. Edit the groups inside it.";
        public const string TopObjectRefusal = "This path names a group, not a part. Edit it as a group.";

        // Track-owned components cannot move with a bridge; TrackMarker and TrackRelativePosition move and keep their bindings.
        static readonly string[] MarkerComponents = { "Track.TrackMarker", "Track.TrackRelativePosition" };

        public static string TrackOwnedRefusal(IEnumerable<string> types) {
            var owned = (types ?? Enumerable.Empty<string>()).FirstOrDefault(TrackOwned);
            if (owned == null) return null;
            return $"This rail bridge contains {owned}, which belongs to the track. The bridge can't be moved, enabled, or disabled.";
        }

        public static string BulkMembersRefusal(bool piles, bool ponds) {
            if (piles && ponds) {
                return "The patcher can't check storage piles and log ponds in this game build. "
                    + "You can't move, enable, or disable this group or those parts.";
            }
            if (ponds) {
                return "The patcher can't check log ponds in this game build. "
                    + "You can't move, enable, or disable this group or its log pond.";
            }
            return "The patcher can't check storage piles in this game build. "
                + "You can't move, enable, or disable this group or its piles.";
        }

        public static string StaticBatchRefusal(string lake) => $"The lake surface {lake} can't be moved because the game would "
            + "still draw it at its old position. Edit the lake masks in the Map Editor.";

        public static bool Resolves(PartVerdict verdict) => verdict?.Disposition == PartDisposition.Part || PartRefusal(verdict) != null;

        public static bool Resolves(PartVerdict verdict, SceneObjectVerdict group) =>
            verdict?.Disposition == PartDisposition.Part || PartRefusal(verdict, group) != null;

        public static bool ResolvesGroup(SceneObjectVerdict verdict) =>
            verdict?.Disposition == GroupDisposition.Group || GroupRefusal(verdict) != null;

        public static Refusal PartRefusalDetail(PartVerdict verdict) {
            if (verdict?.Reason == SceneObjectParts.CullerOnlyChildren) return new Refusal(RefusalCode.Parts, CullerOnlyRefusal);
            if (verdict?.Reason == BridgeModelRefusal) return new Refusal(RefusalCode.Structure, BridgeModelRefusal);
            return null;
        }

        public static Refusal PartRefusalDetail(PartVerdict verdict, SceneObjectVerdict group) {
            if (group?.Disposition == GroupDisposition.Group) return new Refusal(RefusalCode.WholeGroup, TopObjectRefusal);
            return PartRefusalDetail(verdict);
        }

        public static string PartRefusal(PartVerdict verdict) => PartRefusalDetail(verdict)?.Detail;

        public static string PartRefusal(PartVerdict verdict, SceneObjectVerdict group) => PartRefusalDetail(verdict, group)?.Detail;

        public static Refusal GroupRefusalDetail(SceneObjectVerdict verdict) =>
            verdict?.Disposition == GroupDisposition.GroupHolder ? new Refusal(RefusalCode.Groups, GroupHolderRefusal) : null;

        public static Refusal GroupRefusalDetail(SceneObjectVerdict verdict, PartVerdict part) {
            if (part?.FormerBridgeGroup == true) return new Refusal(RefusalCode.Structure, BridgePartIsGrouped);
            return GroupRefusalDetail(verdict);
        }

        public static string GroupRefusal(SceneObjectVerdict verdict) => GroupRefusalDetail(verdict)?.Detail;

        public static string GroupRefusal(SceneObjectVerdict verdict, PartVerdict part) => GroupRefusalDetail(verdict, part)?.Detail;

        static bool TrackOwned(string type) {
            if (type == null || MarkerComponents.Contains(type)) return false;
            return type.StartsWith("Track.", StringComparison.Ordinal) || type.StartsWith("AutoTrestle.", StringComparison.Ordinal);
        }
    }
}
