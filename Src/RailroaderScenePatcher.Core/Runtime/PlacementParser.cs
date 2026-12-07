// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;

namespace RailroaderScenePatcher.Core.Runtime {
    // Reads the placement member of a modification: a fixed placement or a following placement.
    internal static class PlacementParser {
        internal const string FollowingPlacementMode = "following";
        internal const string TrackAnchorType = "track";
        const string FixedPlacementMode = "fixed";
        const string Following = "following placement";

        // A copy of a crossing pad (padCopy) never follows track: its track binding places it.
        internal static Placement Parse(JToken token, bool padCopy) {
            if (token == null) return null;
            var placement = token as JObject;
            var mode = placement?["mode"]?.Type == JTokenType.String ? (string)placement["mode"] : null;
            if (padCopy && mode == FollowingPlacementMode) {
                throw new InvalidPatchDefinitionException(CrossingPadScene.PlacementRefusal, RefusalCode.PadFollowsTrack);
            }
            if (mode == FixedPlacementMode && ScenePatchSchema.Only(placement, ScenePatchSchema.FixedPlacement)) {
                return ParseFixed(placement);
            }
            if (mode == FollowingPlacementMode && ScenePatchSchema.Only(placement, ScenePatchSchema.FollowingPlacementMembers)) {
                return new Placement { Following = ParseFollowing(placement) };
            }
            throw new InvalidOperationException("Unsupported placement");
        }

        static Placement ParseFixed(JObject placement) {
            var parsed = Placement.Checked(Numbers(placement["position"], 3), Numbers(placement["rotation"], 4));
            var separate = placement[Placement.SeparatePartMember];
            if (separate != null && separate.Type != JTokenType.Boolean) {
                throw new InvalidPatchDefinitionException("Separate part must be true or false");
            }
            parsed.SeparatePart = (bool?)separate;
            return parsed;
        }

        static FollowingPlacement ParseFollowing(JObject placement) {
            var anchor = ParseFollowAnchor(placement["anchor"] as JObject);
            var offset = Numbers(placement["offset"], 3);
            var rotation = Numbers(placement["rotation"], 4);
            Placement.Checked(offset, rotation);
            return new FollowingPlacement(anchor, offset, rotation);
        }

        // A follow anchor type this version does not know is unsupported (kept for a later version); every other anchor fault
        // is invalid. Messages say "what the object follows" because the window never shows the word anchor.
        static FollowAnchor ParseFollowAnchor(JObject anchor) {
            if (anchor == null) {
                throw new InvalidPatchDefinitionException("Following placement needs an object with a type to say what the object follows");
            }
            if (!PatchJson.NonBlankString(anchor, "type")) {
                throw new InvalidPatchDefinitionException($"Set the type of what the object follows, for example \"{TrackAnchorType}\"");
            }
            var type = (string)anchor["type"];
            if (type != TrackAnchorType) {
                throw new InvalidOperationException($"Unsupported following placement: this patcher version can't follow type \"{type}\"");
            }
            return anchor["node"] == null ? ParseTrackLocationAnchor(anchor) : ParseTrackNodeAnchor(anchor);
        }

        static FollowAnchor ParseTrackNodeAnchor(JObject anchor) {
            var namesNodeOnly = ScenePatchSchema.Only(anchor, ScenePatchSchema.TrackNodeAnchor) && PatchJson.NonBlankString(anchor, "node");
            if (!namesNodeOnly) {
                throw new InvalidPatchDefinitionException(
                    "Invalid following placement: node must name a track node and stand alone beside type");
            }
            return FollowAnchor.Endpoint((string)anchor["node"]);
        }

        static FollowAnchor ParseTrackLocationAnchor(JObject anchor) {
            if (!ScenePatchSchema.Only(anchor, ScenePatchSchema.TrackLocationAnchor)) {
                throw new InvalidPatchDefinitionException(
                    "Invalid following placement: a track location holds only type, segment, end, and distance");
            }
            return FollowAnchor.At(TrackLocationParser.ParseFields(anchor, Following));
        }

        static double[] Numbers(JToken token, int count) {
            var values = token as JArray;
            if (values == null || values.Count != count || !values.All(PatchJson.IsNumber)) {
                throw new InvalidOperationException("Invalid placement coordinates");
            }
            return values.Select(value => (double)value).ToArray();
        }
    }
}
