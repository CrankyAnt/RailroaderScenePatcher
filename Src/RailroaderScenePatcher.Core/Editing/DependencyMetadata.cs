// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json;
using RailroaderScenePatcher.Core.PatchFiles;

namespace RailroaderScenePatcher.Core.Editing {
    // Reads and rewrites the required dependency on one mod in a mod's Info.json. Each rewrite returns the new file
    // text, or null when the file already says what is asked.
    internal static class DependencyMetadata {
        static readonly Regex Version = new Regex("^(\\d+)\\.(\\d+)\\.(\\d+)([a-z]?)$");
        static readonly string[] Operators = { ">=", "<=", "==", ">", "<", "~", "^" };
        static readonly char[] Space = { ' ' };
        const int MinorStep = 10000;
        const int MajorStep = 1000000;

        // One version constraint of a dependency entry, such as ">=0.5.0". An entry without operator means "==".
        readonly struct Constraint {
            internal Constraint(string op, string version) {
                Operator = op;
                Version = version;
            }

            internal string Operator { get; }
            internal string Version { get; }
            internal bool IsUpperBound => Operator == "<" || Operator == "<=";
            internal bool IsLowerBound => Operator == ">=" || Operator == ">";
            internal string Text => (Operator.Length == 0 ? "==" : Operator) + Version;
        }

        // A version as one comparable number: major, minor and patch with an optional letter suffix.
        internal static int Number(string version) {
            var match = Version.Match(version ?? "");
            var major = 0;
            var minor = 0;
            var patch = 0;
            var parsed = match.Success
                && Int32.TryParse(match.Groups[1].Value, out major)
                && Int32.TryParse(match.Groups[2].Value, out minor)
                && Int32.TryParse(match.Groups[3].Value, out patch);
            var fits = parsed && major <= 2146 && minor <= 99 && patch <= 99;
            if (!fits) throw new InvalidOperationException($"'{version}' is not a mod version");
            var suffix = match.Groups[4].Value;
            var suffixNumber = suffix.Length == 0 ? 0 : suffix[0] - 'a' + 1;
            return major * MajorStep + minor * MinorStep + patch * 100 + suffixNumber;
        }

        internal static string Remove(string info, string modId, out string removed) {
            removed = null;
            if (info == null) return null;
            var json = Read(info);
            var entry = Find(Required(json, create: false), modId);
            if (entry == null) return null;
            removed = (string)entry;
            entry.Remove();
            return json.Write();
        }

        internal static string Restore(string info, string modId, string entry) {
            var json = Read(info);
            var required = Required(json, create: true);
            if (Find(required, modId) != null) return null;
            required.Add(entry);
            return json.Write();
        }

        // Makes the dependency on modId require at least minimum, keeping the other constraints of an existing entry.
        internal static string Raise(string info, string modId, string minimum) {
            var json = Read(info);
            var required = Required(json, create: true);
            var existing = Find(required, modId);
            var need = Number(minimum);
            var entry = $"{modId} >={minimum}";
            if (existing == null) {
                required.Add(entry);
                return json.Write();
            }
            var constraints = Constraints((string)existing);
            // Keep existing constraint that already excludes every lower version.
            if (constraints.Any(c => !c.IsUpperBound && Number(c.Version) >= need)) return null;
            var kept = constraints
                .Where(c => !c.IsLowerBound)
                .ToList();
            var excluding = kept.FirstOrDefault(c => !Satisfies(need, c.Operator, Number(c.Version)));
            if (excluding.Version != null) {
                var constraint = excluding.Operator + excluding.Version;
                throw new InvalidOperationException(
                    $"Info.json constrains {modId} to {constraint}, which excludes the required minimum {minimum}."
                    + " Correct that constraint and save again.");
            }
            existing.Replace(String.Join(" ", new[] { entry }.Concat(kept.Select(c => c.Text))));
            return json.Write();
        }

        // The constraints after the mod ID; an operator may stand apart from its version, as in ">= 0.5.0".
        static List<Constraint> Constraints(string entry) {
            var parts = entry.Split(Space, StringSplitOptions.RemoveEmptyEntries);
            var constraints = new List<Constraint>();
            for (var i = 1; i < parts.Length; i++) {
                var text = parts[i];
                var standsApart = Operators.Contains(text) && i + 1 < parts.Length;
                if (standsApart) {
                    i++;
                    text += parts[i];
                }
                var op = Operators.FirstOrDefault(o => text.StartsWith(o, StringComparison.Ordinal)) ?? "";
                constraints.Add(new Constraint(op, text.Substring(op.Length).Trim()));
            }
            return constraints;
        }

        static bool Satisfies(int version, string op, int bound) {
            var nextMinor = (bound / MinorStep + 1) * MinorStep;
            var nextMajor = (bound / MajorStep + 1) * MajorStep;
            // A caret bound below 1.0.0 only allows patch changes.
            var caretLimit = bound / MajorStep == 0 ? nextMinor : nextMajor;
            return op switch {
                ">=" => version >= bound,
                ">" => version > bound,
                "<=" => version <= bound,
                "<" => version < bound,
                "~" => version >= bound && version < nextMinor,
                "^" => version >= bound && version < caretLimit,
                _ => version == bound,
            };
        }

        static PreservingJson Read(string info) {
            if (info == null) throw new InvalidOperationException("The mod's Info.json is missing");
            PreservingJson json;
            try {
                json = PreservingJson.Parse(info);
            } catch (Exception e) when (e is JsonException || e is ArgumentException) {
                throw new InvalidOperationException($"The mod's Info.json is unreadable: {e.Message}");
            }
            var rewritable = json.Root is JObject && json.Exact;
            if (!rewritable) throw new InvalidOperationException("The mod's Info.json cannot be rewritten without changing its content");
            return json;
        }

        // The list of required dependencies; without create, null when the file has none.
        static JArray Required(PreservingJson json, bool create) {
            var root = (JObject)json.Root;
            if (root["dependencies"] == null) {
                if (!create) return null;
                root["dependencies"] = new JObject();
            }
            var dependencies = root["dependencies"] as JObject;
            if (dependencies == null) throw new InvalidOperationException("Info.json dependencies is not an object");
            if (dependencies["required"] == null) {
                if (!create) return null;
                dependencies["required"] = new JArray();
            }
            var required = dependencies["required"] as JArray;
            var listsStrings = required != null && required.All(x => x.Type == JTokenType.String);
            if (!listsStrings) throw new InvalidOperationException("Info.json required dependencies is not a list of strings");
            return required;
        }

        static JToken Find(JArray required, string modId) {
            if (required == null) return null;
            var entries = required
                .Where(x => ModIdOf((string)x) == modId)
                .ToList();
            if (entries.Count > 1) throw new InvalidOperationException($"Info.json lists {modId} more than once");
            return entries.SingleOrDefault();
        }

        static string ModIdOf(string entry) => entry.Split(Space, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
    }
}
