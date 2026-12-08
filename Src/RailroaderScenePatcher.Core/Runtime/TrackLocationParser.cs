// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Runtime {
    // Reads a track location (segment, end, distance) and the explicit detach that can stand in its place.
    // The what argument names the member being read in the messages, such as "relationship" or "starter placement";
    // unsupported is the refusal for a location that holds a member this version doesn't know.
    internal static class TrackLocationParser {
        internal static TrackLocation Parse(JObject location, string what, string unsupported) {
            if (!ScenePatchSchema.Only(location, ScenePatchSchema.Location)) throw new InvalidOperationException(unsupported);
            return ParseFields(location, what);
        }

        // Reads the location members and leaves the check on other members to the caller.
        internal static TrackLocation ParseFields(JObject location, string what) {
            if (!PatchJson.NonBlankString(location, "segment")) {
                throw new InvalidOperationException($"Invalid {what}: segment must name a track segment");
            }
            var end = location["end"];
            var namesAnEnd = end?.Type == JTokenType.String && ((string)end == "a" || (string)end == "b");
            if (!namesAnEnd) throw new InvalidOperationException($"Invalid {what}: end must be \"a\" or \"b\"");
            var distanceToken = location["distance"];
            if (distanceToken == null || !PatchJson.IsNumber(distanceToken)) {
                throw new InvalidOperationException($"Invalid {what}: distance must be a number");
            }
            var distance = (double)distanceToken;
            if (!PlacementMath.IsFinite(distance) || distance < 0) {
                throw new InvalidOperationException($"Invalid {what}: distance must be a nonnegative finite number");
            }
            return new TrackLocation((string)location["segment"], (string)end, distance);
        }

        // True when the holder detaches instead of naming a location; a detach must be true and stand alone.
        internal static bool ParseDetach(JObject holder, string what) {
            var detach = holder["detach"];
            if (detach == null) return false;
            var standsAlone = ScenePatchSchema.Only(holder, ScenePatchSchema.Detach);
            if (!standsAlone || detach.Type != JTokenType.Boolean || !(bool)detach) {
                throw new InvalidOperationException($"Invalid {what}: detach must be true and stand alone");
            }
            return true;
        }
    }
}
