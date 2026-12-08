// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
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

        // A listed part, or a part the patcher refuses with a stated reason. Without a group verdict the part is judged alone.
        public static bool Resolves(PartVerdict verdict, SceneObjectVerdict group = null) =>
            verdict?.Disposition == PartDisposition.Part || PartRefusalDetail(verdict, group) != null;

        // A listed group, or a group the patcher refuses with a stated reason.
        public static bool ResolvesGroup(SceneObjectVerdict verdict) =>
            verdict?.Disposition == GroupDisposition.Group || GroupRefusalDetail(verdict) != null;

        // Why the patcher refuses to edit the path as a part, or null. A path that names a listed group is edited as a group.
        public static Refusal PartRefusalDetail(PartVerdict verdict, SceneObjectVerdict group = null) {
            if (group?.Disposition == GroupDisposition.Group) return new Refusal(RefusalCode.WholeGroup, TopObjectRefusal);
            if (verdict?.Reason == SceneObjectParts.CullerOnlyChildren) return new Refusal(RefusalCode.Parts, CullerOnlyRefusal);
            if (verdict?.Reason == BridgeModelRefusal) return new Refusal(RefusalCode.Structure, BridgeModelRefusal);
            return null;
        }

        // Why the patcher refuses to edit the path as a group, or null. A part of a rail bridge is edited with its bridge.
        public static Refusal GroupRefusalDetail(SceneObjectVerdict verdict, PartVerdict part = null) {
            if (part?.FormerBridgeGroup == true) return new Refusal(RefusalCode.Structure, BridgePartIsGrouped);
            if (verdict?.Disposition == GroupDisposition.GroupHolder) return new Refusal(RefusalCode.Groups, GroupHolderRefusal);
            return null;
        }

        static bool TrackOwned(string type) {
            if (type == null || MarkerComponents.Contains(type)) return false;
            return type.StartsWith("Track.", StringComparison.Ordinal) || type.StartsWith("AutoTrestle.", StringComparison.Ordinal);
        }
    }

    // A component anywhere in a group's serialized hierarchy that makes the group inspection-only.
    public sealed class GroupExclusion {
        internal GroupExclusion(string component, string reason, RefusalCode refusalCode) {
            Component = component;
            Reason = reason;
            RefusalCode = refusalCode;
        }

        public string Reason { get; }
        public RefusalCode RefusalCode { get; }
        public string Component { get; }
    }
}
