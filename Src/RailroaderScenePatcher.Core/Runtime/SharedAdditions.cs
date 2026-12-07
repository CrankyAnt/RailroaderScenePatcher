// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;

namespace RailroaderScenePatcher.Core.Runtime {
    // A scene patch file uses each addition ID and each declared marker ID once; a modification that shares one is refused.
    internal static class SharedAdditions {
        const string MarkerIdKey = "marker ID ";

        // The addition IDs and declared marker IDs of one modification.
        // Blank addition keys fail on their own validation rather than as shared IDs.
        internal static IEnumerable<string> IdsOf(JObject item) {
            var relationships = item["relationships"] as JObject;
            var coverage = relationships?["crossingCoverage"] as JObject;
            var additions = coverage?["additions"] as JObject;
            var additionIds = additions?
                .Properties()
                .Select(property => property.Name)
                .Where(name => !String.IsNullOrWhiteSpace(name));
            var markerIds = MarkerIdClaims.Declarations(item).Select(id => MarkerIdKey + id);
            return (additionIds ?? Enumerable.Empty<string>()).Concat(markerIds);
        }

        // The IDs that more than one of the modifications uses.
        internal static HashSet<string> Among(IEnumerable<JObject> items) {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var shared = new HashSet<string>(StringComparer.Ordinal);
            foreach (var id in items.SelectMany(IdsOf)) {
                if (!seen.Add(id)) shared.Add(id);
            }
            return shared;
        }

        internal static string Problem(string sharedId) {
            if (sharedId.StartsWith(MarkerIdKey, StringComparison.Ordinal)) {
                return ReplacementMarkerIds.Shared(sharedId.Substring(MarkerIdKey.Length));
            }
            return $"Addition ID {sharedId} is used by more than one modification. Use each addition ID only once in the scene patch file";
        }
    }
}
