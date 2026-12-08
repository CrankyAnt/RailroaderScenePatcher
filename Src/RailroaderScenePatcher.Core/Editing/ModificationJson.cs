// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing {
    // Builds and reads the JSON of one modification of a scene patch file. An edit never changes the stored
    // modification: it works on a copy that replaces the stored one when the edit is committed.
    internal static class ModificationJson {
        // The members that make a modification change something; a modification without any of them is removed.
        static readonly string[] SettingMembers = {
            "placement", "active", "relationships", "starterPlacement", ReplacementMarkerIds.Member, CrossingPadScene.LengthMember
        };

        internal static string Text(JToken token) => token?.Type == JTokenType.String ? (string)token : null;

        internal static bool IsEmpty(JObject value) => SettingMembers.All(member => value[member] == null);

        // Throws for a stored modification this version can't read, before an edit builds on it. EditSteps reports
        // unsupported content as a modification that stays intact.
        internal static void RequireReadable(JObject existing) {
            if (existing != null) ModificationParser.Parse(existing);
        }

        // A copy of the stored modification, or a new modification for the target when the file has none.
        internal static JObject Copy(TargetIdentity target, JObject existing) =>
            existing == null ? new JObject { ["target"] = target.ToJson() } : (JObject)existing.DeepClone();

        internal static JObject CopyWithDependsOn(TargetIdentity target, JObject existing) {
            var value = Copy(target, existing);
            EnsureDependsOn(value);
            return value;
        }

        internal static void EnsureDependsOn(JObject value) {
            if (value["dependsOn"] == null) value["dependsOn"] = new JArray();
        }

        // A copy without the member, or null when nothing else is left to keep the modification for.
        internal static JObject Without(JObject existing, string member) {
            var rest = (JObject)existing.DeepClone();
            rest.Remove(member);
            return IsEmpty(rest) ? null : rest;
        }

        // The stored modification with one relationship set, or cleared when content is null.
        internal static JObject SetRelationship(
            TargetIdentity target, JObject existing, string relation, JToken content, string missingMessage) {
            RequireReadable(existing);
            var value = Copy(target, existing);
            var relationships = value["relationships"] as JObject;
            if (content == null) {
                if (relationships?[relation] == null) throw new InvalidOperationException(missingMessage);
                relationships.Remove(relation);
                if (!relationships.HasValues) value.Remove("relationships");
                return IsEmpty(value) ? null : value;
            }
            if (relationships == null) {
                relationships = new JObject();
                value["relationships"] = relationships;
            }
            relationships[relation] = content;
            EnsureDependsOn(value);
            return value;
        }

        // A modification rebuilt around a placement: the other settings of the stored modification carry over, and a
        // null active keeps the stored activity.
        internal static JObject WithPlacement(
            TargetIdentity target, JObject existing, JObject placement, bool? active = null, bool preserveStarter = false) {
            var value = new JObject { ["target"] = existing?["target"] ?? target.ToJson() };
            CopyMember(existing, value, ReplacementMarkerIds.Member);
            if (placement != null) value["placement"] = placement;
            if (active != null) {
                value["active"] = active.Value;
            } else {
                CopyMember(existing, value, "active");
            }
            CopyMember(existing, value, "relationships");
            CopyMember(existing, value, CrossingPadScene.LengthMember);
            if (preserveStarter) CopyMember(existing, value, "starterPlacement");
            value["dependsOn"] = existing?["dependsOn"]?.DeepClone() ?? new JArray();
            return value;
        }

        static void CopyMember(JObject from, JObject to, string member) {
            var content = from?[member];
            if (content != null) to[member] = content.DeepClone();
        }

        // True when storing value changes nothing: both absent, or the same content.
        internal static bool SameAsStored(JObject existing, JObject value) {
            if (value == null) return existing == null;
            return existing != null && PreservingJson.SameModification(existing, value);
        }

        // A copy when the modification already sits in a file, so a change to it can't change that file.
        internal static JObject Detached(JObject value) => value.Parent != null ? (JObject)value.DeepClone() : value;

        internal static JObject Fixed(Placement placement) =>
            Fixed(placement.Position, placement.Rotation, placement.SeparatePart);

        internal static JObject Fixed(IReadOnlyList<double> position, IReadOnlyList<double> rotation, bool? separatePart = null) {
            var value = new JObject { ["mode"] = "fixed", ["position"] = Numbers(position), ["rotation"] = Numbers(rotation) };
            if (separatePart.HasValue) value[Placement.SeparatePartMember] = separatePart.Value;
            return value;
        }

        internal static JObject Following(FollowingPlacement following) {
            Placement.Checked(following.Offset, following.Rotation);
            return new JObject {
                ["mode"] = PlacementParser.FollowingPlacementMode,
                ["anchor"] = Anchor(following.Anchor),
                ["offset"] = Numbers(following.Offset),
                ["rotation"] = Numbers(following.Rotation)
            };
        }

        static JObject Anchor(FollowAnchor anchor) {
            var json = new JObject { ["type"] = PlacementParser.TrackAnchorType };
            if (anchor.Node != null) {
                json["node"] = anchor.Node;
                return json;
            }
            json["segment"] = anchor.Location.Segment;
            json["end"] = anchor.Location.End;
            json["distance"] = anchor.Location.Distance;
            return json;
        }

        static JArray Numbers(IReadOnlyList<double> values) => new JArray(values.Cast<object>().ToArray());

        internal static JObject Location(TrackLocation location) =>
            new JObject { ["segment"] = location.Segment, ["end"] = location.End, ["distance"] = location.Distance };

        internal static JObject Circuit(CircuitCoverage coverage) {
            if (coverage.Kind == CircuitKind.Detached) return Detach();
            var value = new JObject();
            for (var i = 0; i < 3; i++) {
                var range = coverage.Ranges[i];
                value[CircuitCoverage.Roles[i]] = new JObject { ["from"] = Location(range.From), ["to"] = Location(range.To) };
            }
            return value;
        }

        internal static JObject Detach() => new JObject { ["detach"] = true };

        internal static bool HasFixedPlacement(JObject item) => PlacementMode(item) == "fixed";

        internal static bool RecordsFollowingPlacement(JObject item) => PlacementMode(item) == PlacementParser.FollowingPlacementMode;

        static string PlacementMode(JObject item) => Text((item?["placement"] as JObject)?["mode"]);

        // True for the target of a crossing pad, and for a marker target that doesn't name its structure and so can
        // turn out to be one.
        internal static bool MayTargetPad(JObject target) {
            if (target == null) return false;
            var structure = target["structure"];
            if (structure?.Type == JTokenType.String) return (string)structure == CrossingPadScene.Structure;
            return structure == null && Text(target["component"]) == SceneObjectRules.Marker;
        }

        // True when the modification is for this object; a structure named on both sides must agree as well.
        internal static bool Targets(JObject item, TargetIdentity target) {
            var other = item["target"] as JObject;
            if (other == null || !TargetIdentity.SameObject(other, target)) return false;
            var structure = Text(other["structure"]);
            return structure == null || target.Structure == null || structure == target.Structure;
        }

        // One text per distinct target, to find the modifications that share a target without resolving it.
        internal static string TargetKey(JObject item) {
            var target = item["target"] as JObject;
            if (target == null) return null;
            var parts = new[] {
                (string)target["scene"],
                (string)target["path"],
                (string)target["component"],
                (string)target[TargetIdentity.PadMarkerMember],
                target[TargetIdentity.MarkerIdMember]?.ToString(Formatting.None),
                target[TargetIdentity.MapPositionMember]?.ToString(Formatting.None)
            };
            return String.Join("\n", parts);
        }
    }
}
