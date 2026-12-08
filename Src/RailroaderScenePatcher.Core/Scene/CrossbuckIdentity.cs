// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Scene {
    // How a crossbuck of an unprotected crossing is named and targeted: by its path, and by its pad marker ID only where
    // crossbucks share a path.
    public static class CrossbuckIdentity {
        // Reject padMarkerId on uniquely-pathed crossbucks so identity never carries two identifiers.
        public const string PadMarkerUnshared = "This crossbuck's path identifies it uniquely, so its target doesn't accept padMarkerId. "
            + WindowGuidance.RemovePadMarkerId;

        public static bool IsCrossbuck(SceneObservation row) => row?.Crossbuck == true;

        // Disambiguate crossbucks by crossing name, place (when crossing names collide), and pad marker ID.
        public static string CrossbuckName(string path, string padMarkerId = null, ISet<string> sharedCrossingNames = null) {
            if (path == null) return null;
            var last = path.LastIndexOf('/');
            if (last <= 0) return path;
            var crossing = path.LastIndexOf('/', last - 1);
            var name = path.Substring(crossing + 1, last - crossing - 1);
            var shared = sharedCrossingNames != null && sharedCrossingNames.Contains(name) && crossing > 0;
            var place = shared ? $" in {CrossingPlace(path.Substring(0, crossing))}" : "";
            var pad = padMarkerId == null ? "" : $" (pad marker {padMarkerId})";
            return $"{path.Substring(last + 1)} at {name}{place}{pad}";
        }

        public static ISet<string> SharedCrossingNames(IEnumerable<string> crossbuckPaths) {
            var crossings = (crossbuckPaths ?? Enumerable.Empty<string>())
                .Where(path => path != null && path.LastIndexOf('/') > 0)
                .Select(path => path.Substring(0, path.LastIndexOf('/')))
                .Distinct(StringComparer.Ordinal);
            var shared = crossings
                .GroupBy(LastName, StringComparer.Ordinal)
                .Where(group => group.Count() > 1)
                .Select(group => group.Key);
            return new HashSet<string>(shared, StringComparer.Ordinal);
        }

        public static string PadMarkerRefusal(int crossbucksAtPath) {
            if (crossbucksAtPath == 0) return TargetIdentity.PadMarkerNotAccepted;
            return crossbucksAtPath == 1 ? PadMarkerUnshared : null;
        }

        static string CrossingPlace(string crossingHolderPath) {
            var above = crossingHolderPath
                .Split('/')
                .Reverse()
                .ToArray();
            return ExistingEquipmentPattern.CrossingPlace(null, above);
        }

        static string LastName(string path) => path.Substring(path.LastIndexOf('/') + 1);
    }
}
