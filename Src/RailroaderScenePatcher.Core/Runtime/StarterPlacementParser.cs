// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;

namespace RailroaderScenePatcher.Core.Runtime {
    // Reads the starterPlacement member of a modification.
    internal static class StarterPlacementParser {
        const string What = "starter placement";

        // An omitted wreck keeps the native setting.
        internal static StarterSetting Parse(JToken token) {
            var starter = token as JObject;
            if (starter == null) {
                throw new InvalidOperationException(
                    "Invalid starter placement: include setup and at least one of track or wreck in starterPlacement");
            }
            if (!ScenePatchSchema.Only(starter, ScenePatchSchema.Starter)) {
                throw new InvalidOperationException("Unsupported starter placement content");
            }
            if (!PatchJson.NonBlankString(starter, "setup")) {
                throw new InvalidOperationException(
                    "Invalid starter placement: set setup to the start setup that places cars at this marker");
            }
            var setup = (string)starter["setup"];
            var wreck = ParseWreck(starter);
            var namesTrack = starter.Property("track") != null;
            if (!namesTrack && wreck == null) throw new InvalidOperationException(StarterPlacements.NothingSet);
            var track = namesTrack ? ParseTrack(starter["track"] as JObject) : null;
            return new StarterSetting(setup, track, wreck);
        }

        static bool? ParseWreck(JObject starter) {
            if (starter.Property("wreck") == null) return null;
            var wreck = starter["wreck"];
            if (wreck.Type != JTokenType.Boolean) {
                throw new InvalidOperationException("Invalid starter placement: wreck must be true or false");
            }
            return (bool)wreck;
        }

        // A detach parses here so the capability can refuse it.
        static MarkerBinding ParseTrack(JObject track) {
            if (track == null) {
                throw new InvalidOperationException(
                    "Invalid starter placement: track must be a track location with segment, end, and distance");
            }
            if (TrackLocationParser.ParseDetach(track, What)) return MarkerBinding.Detached;
            return MarkerBinding.At(TrackLocationParser.Parse(track, What, "Unsupported starter placement track content"));
        }
    }
}
