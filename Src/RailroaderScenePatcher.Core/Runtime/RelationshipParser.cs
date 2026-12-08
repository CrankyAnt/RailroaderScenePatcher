// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;

namespace RailroaderScenePatcher.Core.Runtime {
    // What the relationships member of a modification sets; a member it leaves out stays null.
    internal sealed class ParsedRelationships {
        internal MarkerBinding Marker;
        internal CrossingCoverage Coverage;
        internal ConstructionSegments Segments;
        internal string CrossingBell;

        internal bool Empty => Marker == null && Coverage == null && Segments == null && CrossingBell == null;
    }

    // Reads the relationships member of a modification.
    internal static class RelationshipParser {
        const string What = "relationship";
        const string UnsupportedContent = "Unsupported relationship content";

        // The owner scopes addition IDs to the scene patch file that supplies them.
        internal static ParsedRelationships Parse(JToken token, string owner) {
            var parsed = new ParsedRelationships();
            if (token == null) return parsed;
            var relationships = token as JObject;
            var supported = relationships != null
                && ScenePatchSchema.Only(relationships, ScenePatchSchema.Relationships)
                && relationships.HasValues;
            if (!supported) throw new InvalidOperationException("Unsupported relationships");
            if (relationships[CrossingBellChoice.Member] is JToken choice) parsed.CrossingBell = ParseCrossingBell(choice);
            if (relationships["trackMarker"] is JToken marker) parsed.Marker = ParseTrackMarker(marker);
            if (relationships["crossingCoverage"] is JToken coverage) parsed.Coverage = ParseCoverage(coverage).OwnedBy(owner ?? "");
            if (relationships["constructionSegments"] is JToken segments) parsed.Segments = ParseSegments(segments);
            return parsed;
        }

        static string ParseCrossingBell(JToken choice) {
            if (!PatchJson.NonBlankString(choice)) {
                throw new InvalidPatchDefinitionException("Set the crossing bell sound to none, default, or a Bell definition ID.");
            }
            return (string)choice;
        }

        static MarkerBinding ParseTrackMarker(JToken token) {
            var marker = token as JObject;
            if (marker == null) {
                throw new InvalidOperationException("Unsupported relationships: trackMarker needs a location or an explicit detach");
            }
            if (TrackLocationParser.ParseDetach(marker, What)) return MarkerBinding.Detached;
            return MarkerBinding.At(TrackLocationParser.Parse(marker, What, UnsupportedContent));
        }

        // Parse detach on constructionSegments so the capability can refuse it with its domain reason.
        static ConstructionSegments ParseSegments(JToken token) {
            var value = token as JObject;
            if (value == null) {
                throw new InvalidOperationException(
                    "Invalid relationship: set constructionSegments to an object with a segments list of track segment IDs.");
            }
            if (TrackLocationParser.ParseDetach(value, What)) return ConstructionSegments.Detached;
            var listsOnly = ScenePatchSchema.Only(value, ScenePatchSchema.ConstructionSegmentsList);
            if (!listsOnly) throw new InvalidOperationException(UnsupportedContent);
            var listed = value["segments"] as JArray;
            if (listed == null || listed.Count == 0) {
                throw new InvalidOperationException("Invalid relationship: segments must list at least one track segment ID.");
            }
            if (!listed.All(PatchJson.NonBlankString)) {
                throw new InvalidOperationException("Invalid relationship: give each construction segment as a track segment ID.");
            }
            var ids = listed.Select(id => (string)id).ToArray();
            var duplicate = ids
                .GroupBy(id => id, StringComparer.Ordinal)
                .FirstOrDefault(group => group.Count() > 1);
            if (duplicate != null) {
                throw new InvalidOperationException(
                    $"Invalid relationship: construction segment {duplicate.Key} is listed more than once.");
            }
            return ConstructionSegments.Of(ids);
        }

        // circuits key by native island span ID (omitted circuits stay unchanged); additions key by mod-scoped ID.
        static CrossingCoverage ParseCoverage(JToken token) {
            var coverage = token as JObject;
            if (coverage == null || !coverage.HasValues) {
                throw new InvalidOperationException(
                    "Invalid relationship: crossingCoverage must be an object that contains circuits, additions or both");
            }
            if (!ScenePatchSchema.Only(coverage, ScenePatchSchema.Coverage)) throw new InvalidOperationException(UnsupportedContent);
            var parsed = new List<KeyValuePair<string, CircuitCoverage>>();
            foreach (var section in ScenePatchSchema.Coverage) {
                if (coverage[section] == null) continue;
                var addition = section == "additions";
                var entries = coverage[section] as JObject;
                if (entries == null || !entries.HasValues) {
                    var keyedBy = addition ? "addition ID" : "the island span ID of the circuit";
                    throw new InvalidOperationException(
                        $"Invalid relationship: {section} must be an object with at least one entry, keyed by {keyedBy}");
                }
                foreach (var entry in entries.Properties().OrderBy(property => property.Name, StringComparer.Ordinal)) {
                    parsed.Add(ParseCircuit(entry, section, addition));
                }
            }
            return new CrossingCoverage(parsed);
        }

        static KeyValuePair<string, CircuitCoverage> ParseCircuit(JProperty entry, string section, bool addition) {
            if (String.IsNullOrWhiteSpace(entry.Name)) {
                var advice = addition ? "Use the addition ID as the key" : "Use the island span ID as the circuit key";
                throw new InvalidOperationException($"Invalid relationship: a key of {section} is empty. {advice}");
            }
            var kind = addition ? "addition" : "circuit";
            var label = $"{kind} {entry.Name}";
            var circuit = entry.Value as JObject;
            if (circuit == null) throw new InvalidOperationException($"Invalid relationship: {label} must be an object");
            var key = addition ? DetectionAddition.Key("", entry.Name) : entry.Name;
            if (!addition && DetectionAddition.Id(key) != null) {
                throw new InvalidOperationException($"Invalid relationship: {key} is not the ID of an island span");
            }
            if (circuit["detach"] != null) {
                if (addition) throw new InvalidOperationException("Invalid relationship: to delete an addition, remove its entry.");
                TrackLocationParser.ParseDetach(circuit, What);
                return new KeyValuePair<string, CircuitCoverage>(key, CircuitCoverage.Detached);
            }
            if (!ScenePatchSchema.Only(circuit, ScenePatchSchema.CoverageCircuit)) throw new InvalidOperationException(UnsupportedContent);
            var ranges = new SpanRange[3];
            for (var i = 0; i < ranges.Length; i++) {
                ranges[i] = ParseRange(circuit[CircuitCoverage.Roles[i]] as JObject, label, addition);
            }
            var coverage = addition
                ? CircuitCoverage.Added(ranges[0], ranges[1], ranges[2])
                : CircuitCoverage.Tracks(ranges[0], ranges[1], ranges[2]);
            return new KeyValuePair<string, CircuitCoverage>(key, coverage);
        }

        static SpanRange ParseRange(JObject range, string label, bool addition) {
            if (range == null) {
                var alternative = addition ? "" : ", or an explicit detach";
                throw new InvalidOperationException($"Invalid relationship: {label} needs approachA, island, and approachB{alternative}");
            }
            if (!ScenePatchSchema.Only(range, ScenePatchSchema.Span)) throw new InvalidOperationException(UnsupportedContent);
            return new SpanRange(ParseRangeEnd(range["from"]), ParseRangeEnd(range["to"]));
        }

        static TrackLocation ParseRangeEnd(JToken token) {
            if (!(token is JObject location)) {
                throw new InvalidOperationException("Invalid relationship: include segment, end, and distance for the track location");
            }
            return TrackLocationParser.Parse(location, What, UnsupportedContent);
        }
    }
}
