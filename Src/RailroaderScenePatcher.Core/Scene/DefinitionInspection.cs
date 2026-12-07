// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Newtonsoft.Json.Linq;

namespace RailroaderScenePatcher.Core.Scene {
    // The check of one modification in a scene patch file against the current inventory.
    public sealed class DefinitionInspection {
        public string Id { get; }
        public int MatchCount { get; }
        public IReadOnlyList<string> Dependencies { get; }
        public IReadOnlyList<string> Problems { get; }

        internal DefinitionInspection(string id, int matches, IEnumerable<string> dependencies, IEnumerable<string> problems) {
            Id = id;
            MatchCount = matches;
            Dependencies = Array.AsReadOnly(dependencies.ToArray());
            Problems = Array.AsReadOnly(problems.ToArray());
        }

        // A problem with the whole file, so none of its modifications was checked.
        internal static DefinitionInspection ForFile(string problem) =>
            new DefinitionInspection(null, 0, Array.Empty<string>(), new[] { problem });

        // countMatches counts the inventory objects that a well-formed target names.
        internal static DefinitionInspection Of(
            string id, JObject modification, IReadOnlyDictionary<string, JObject> modifications, Func<JObject, int> countMatches) {
            var problems = new List<string>();
            var declared = modification["dependsOn"] as JArray;
            if (!WellFormedDependencies(declared)) problems.Add("Invalid modification dependencies");
            var dependencies = DependencyIds(declared);
            foreach (var dependency in dependencies) {
                if (!modifications.ContainsKey(dependency)) problems.Add($"Missing dependency {dependency}");
            }
            var target = modification["target"] as JObject;
            var matches = 0;
            if (!WellFormedTarget(target)) problems.Add("Invalid target identity");
            else {
                matches = countMatches(target);
                if (matches != 1) problems.Add(MatchProblem(matches));
            }
            return new DefinitionInspection(id, matches, dependencies, problems);
        }

        static bool WellFormedDependencies(JArray declared) =>
            declared != null && declared.All(dependency => IsText(dependency) && !String.IsNullOrWhiteSpace((string)dependency));

        static string[] DependencyIds(JArray declared) {
            if (declared == null) return Array.Empty<string>();
            return declared
                .Where(IsText)
                .Select(dependency => (string)dependency)
                .ToArray();
        }

        static bool WellFormedTarget(JObject target) {
            if (target == null) return false;
            var keysFilled = new[] { "scene", "path", "component" }.All(key => IsFilledText(target[key]));
            var structure = target["structure"];
            return keysFilled && (structure == null || IsText(structure));
        }

        static bool IsText(JToken token) => token.Type == JTokenType.String;

        static bool IsFilledText(JToken token) => token?.Type == JTokenType.String && !String.IsNullOrWhiteSpace((string)token);

        static string MatchProblem(int matches) =>
            matches == 0 ? "The target is missing or the patcher can't inspect it" : "More than one object matches the target";
    }
}
