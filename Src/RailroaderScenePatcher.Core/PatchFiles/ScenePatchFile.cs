// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.PatchFiles {
    public sealed class ScenePatchFile {
        public const int CurrentFormat = 1;
        const string VersionExpected =
            "Start the file with \"formatVersion\": 1. To read a newer format, use a patcher version that supports it";
        static readonly Regex JsonInteger = new Regex("^-?(0|[1-9][0-9]*)$");
        internal readonly JObject Root;
        readonly string original;
        readonly PreservingJson source;
        readonly List<ScenePatchFileDiagnostic> diagnostics = new List<ScenePatchFileDiagnostic>();
        string serialized;
        bool edited;
        public string Error { get; private set; }
        public bool CanWrite => Root != null && Error == null;
        internal string EditError { get; private set; }
        public IReadOnlyList<ScenePatchFileDiagnostic> Diagnostics => diagnostics;
        internal JObject Modifications => (JObject)Root["modifications"];
        internal IEnumerable<JObject> Items => Modifications.PropertyValues().OfType<JObject>();
        internal int Version { get; private set; }

        // Non-null Inexact preserves the offending JValue path for numeric precision diagnostics.
        ScenePatchFile(PreservingJson source, string error, string original = null) {
            (this.source, Root, Error, this.original) = (source, source?.Root as JObject, error, original);
            if (source == null || source.Exact) return;
            EditError = "Numeric content of this scene patch file cannot be preserved exactly by an edit";
            var place = source.Inexact;
            diagnostics.Add(ScenePatchFileDiagnostic.Create(original, place?.Path ?? "", EditError,
                "Write numbers as JSON number literals. Correct values such as NaN or Infinity outside scene patch editing",
                place ?? (JToken)Root));
        }

        static ScenePatchFile Protected(string json, string message, string path, string expected, JToken token = null, int line = 0,
            string technicalDetail = null, bool unreadable = false) {
            var rejected = new ScenePatchFile(null, technicalDetail == null ? message : message + ". " + Sentence(technicalDetail), json);
            rejected.diagnostics.Add(
                ScenePatchFileDiagnostic.Create(json, path, message, expected, token, line, technicalDetail, unreadable));
            return rejected;
        }

        public static ScenePatchFile Load(string json) {
            // Check formatVersion first so newer/unknown formats protect the file regardless of body content.
            var version = DeclaredVersion(json);
            if (version?.Problem != null) return Protected(json, version.Problem, "formatVersion", VersionExpected, null, version.Line);
            try {
                var source = PreservingJson.Parse(json);
                if (!(source.Root is JObject root)) {
                    return Protected(json, "Invalid scene patch file envelope. The scene patch file must be a JSON object", "",
                        "A JSON object with formatVersion, sourceMap, and modifications", source.Root);
                }
                var map = root["sourceMap"] as JObject;
                if (map?["mapId"]?.Type != JTokenType.String || String.IsNullOrWhiteSpace((string)map["mapId"])) {
                    return Protected(json, "The scene patch file needs a map ID", "sourceMap.mapId",
                        "\"sourceMap\": { \"mapId\": \"<the scene target map>\" } with the ID of the edited map or one of its map layers. "
                            + "Use a map definition that is not a map patch, normally the bottom map layer",
                        root["sourceMap"]?["mapId"] ?? root["sourceMap"]);
                }
                if (!(root["modifications"] is JObject modifications)) {
                    return Protected(json, "Set modifications to a JSON object keyed by modification ID", "modifications",
                        "\"modifications\": { \"<modification ID>\": { ... } }", root["modifications"]);
                }
                var malformed = modifications.Properties().FirstOrDefault(p => String.IsNullOrWhiteSpace(p.Name) || !(p.Value is JObject));
                if (malformed != null) {
                    return Protected(json, "Give each modification a non-empty ID and a JSON object", malformed.Path,
                        "\"<modification ID>\": { \"target\": { ... }, ... } with a non-empty modification ID", malformed);
                }
                var loaded = new ScenePatchFile(source, null, json);
                // Unrecognized modifications remain intact in the file with a diagnostic explaining why.
                foreach (var property in modifications.Properties()) {
                    try { ModificationParser.Parse((JObject)property.Value, null, property.Name); }
                    catch (InvalidOperationException e) {
                        loaded.diagnostics.Add(ScenePatchFileDiagnostic.Create(json, property.Path,
                            $"Modification {property.Name} won't apply. {Sentence(e.Message)}",
                            "Check target, placement, active, relationships, and dependsOn in the format reference. "
                                + "Correct invalid values outside scene patch editing. Keep any content that needs a newer patcher",
                            property.Value));
                    }
                }
                return loaded;
            } catch (Exception e) when (Unreadable(e)) {
                var reader = e as JsonReaderException;
                return Protected(json, "Unreadable scene patch file", reader?.Path ?? "", null, line: reader?.LineNumber ?? 0,
                    technicalDetail: e.Message, unreadable: true);
            }
        }

        // The exceptions JSON reading throws for text that is not a readable scene patch file.
        static bool Unreadable(Exception e) =>
            e is JsonException || e is ArgumentException || e is InvalidOperationException || e is OverflowException;

        public static string FormatProblem(string json) => DeclaredVersion(json)?.Problem;

        sealed class Declaration {
            internal string Problem;
            internal int Line;
        }

        // Scan top-level formatVersion alone so newer versions are recognized even if the body fails full parsing.
        static Declaration DeclaredVersion(string json) {
            if (json == null) return null;
            var found = new List<Declaration>();
            var values = new List<string>();
            try {
                using (var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None }) {
                    bool Next() {
                        while (reader.Read()) if (reader.TokenType != JsonToken.Comment) return true;
                        return false;
                    }
                    if (!Next() || reader.TokenType != JsonToken.StartObject) return null;
                    while (Next() && reader.TokenType == JsonToken.PropertyName) {
                        var name = (string)reader.Value;
                        var line = reader.LineNumber;
                        if (!Next()) return null;
                        if (name == "formatVersion") {
                            found.Add(new Declaration { Line = line });
                            // Reject non-JSON integer forms (e.g. 01, 0x1) that JsonTextReader accepts by checking the raw literal.
                            var literal = reader.TokenType == JsonToken.Integer
                                ? SourceLiteral(json, reader.LineNumber, reader.LinePosition)
                                : null;
                            values.Add(literal != null && JsonInteger.IsMatch(literal) ? literal : null);
                        }
                        reader.Skip();
                    }
                }
            } catch (Exception e) when (Unreadable(e) || e is FormatException) {
                // Any formatVersion declared before a mid-file parse error still governs.
                var declared = values.FindIndex(v => v != "1");
                return declared < 0 ? null : Describe(found[declared], values[declared]);
            }
            if (found.Count == 0) {
                return new Declaration {
                    Problem = "Missing format version. The scene patch file does not declare formatVersion, so none of its content is read"
                };
            }
            var other = values.FindIndex(v => v != "1");
            return other < 0 ? new Declaration() : Describe(found[other], values[other]);
        }

        // Walks backwards from JsonTextReader's position because JsonTextReader normalizes forms like 01 or 0x1.
        static string SourceLiteral(string json, int line, int position) {
            var start = 0;
            for (int i = 0, current = 1; current < line && i < json.Length; i++) {
                if (json[i] == '\r' && i + 1 < json.Length && json[i + 1] == '\n') i++;
                if (json[i] == '\n' || json[i] == '\r') {
                    current++;
                    start = i + 1;
                }
            }
            var end = Math.Min(json.Length, start + position) - 1;
            bool Part(char c) => Char.IsLetterOrDigit(c) || c == '+' || c == '-' || c == '.';
            while (end >= start && !Part(json[end])) end--;
            var first = end;
            while (first > start && Part(json[first - 1])) first--;
            return end < first ? null : json.Substring(first, end - first + 1);
        }

        internal static string Sentence(string message) {
            var text = (message ?? "").Trim();
            while (text.EndsWith(".", StringComparison.Ordinal)) text = text.Substring(0, text.Length - 1).TrimEnd();
            return text;
        }

        static Declaration Describe(Declaration version, string value) {
            var newer = value != null && value.All(c => c >= '0' && c <= '9') && (value.Length > 1 || value[0] - '0' > CurrentFormat);
            version.Problem = newer
                ? $"Newer format version {value}. This patcher reads format version {CurrentFormat} "
                    + "and applies none of this scene patch file's content"
                : $"Unrecognized format version. The formatVersion must be the number {CurrentFormat}. "
                    + "The patcher didn't read the rest of the file";
            return version;
        }

        // Semantic JSON comparison ignoring whitespace, key order, comments, and numeric literal formatting.
        public static bool SameContent(string first, string second) {
            if (first == null || second == null) return first == null && second == null;
            if (String.Equals(first, second, StringComparison.Ordinal)) return true;
            try { return PreservingJson.SameContent(PreservingJson.Parse(first).Root, PreservingJson.Parse(second).Root); }
            catch (Exception e) when (Unreadable(e)) { return false; }
        }

        internal static ScenePatchFile Create(string mapId) {
            var empty = new JObject {
                ["formatVersion"] = 1, ["sourceMap"] = new JObject { ["mapId"] = mapId }, ["modifications"] = new JObject()
            };
            var scenePatchFile = Load(empty.ToString(Formatting.None));
            scenePatchFile.edited = true;
            return scenePatchFile;
        }

        internal static string Key(JObject item) => (item?.Parent as JProperty)?.Name;

        internal void Replace(string key, JObject value) {
            if (String.IsNullOrWhiteSpace(key)) throw new InvalidOperationException("Give the modification an ID");
            var property = Modifications.Property(key);
            if (property == null) {
                if (value != null) Modifications.Add(key, value);
            } else if (value == null) {
                // Null detached property value so Undo restores the original JToken instance.
                property.Remove();
                property.Value = JValue.CreateNull();
            } else property.Value = value;
            edited = true;
            serialized = null;
            Version++;
        }

        internal string Serialize() => serialized ??= source.WriteCanonical();

        // Returns original text verbatim when unedited so untouched files keep exact formatting.
        public string Write() {
            if (!CanWrite) throw new InvalidOperationException("Scene patch file cannot be safely written");
            return edited ? Serialize() : original;
        }
    }

    internal static class VersionRequirement {
        public const string Delivery = "0.5.0";
        // Matches explicit structure, or component alone only when structure is omitted.
        public static string For(TargetIdentity target, string structure, string component, string version) {
            if (target == null) return null;
            var componentOnly = component != null && target.Structure == null && target.Component == component;
            return target.Structure == structure || componentOnly ? version : null;
        }
    }
}
