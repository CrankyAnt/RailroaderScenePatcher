// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.PatchFiles {
    internal sealed class PreservingJson {
        // Source numeric literal per parsed JValue; tokens added by edits have none.
        static readonly ConditionalWeakTable<JValue, string> SourceLiterals = new ConditionalWeakTable<JValue, string>();
        internal JToken Root { get; private set; }
        // False when numeric literals couldn't be matched to parsed values; text must not be rewritten.
        internal bool Exact { get; private set; }
        internal JValue Inexact { get; private set; }
        internal static PreservingJson Parse(string json) {
            var result = new PreservingJson();
            using (var reader = new JsonTextReader(new StringReader(json))) {
                reader.DateParseHandling = DateParseHandling.None;
                result.Root = JToken.ReadFrom(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
                if (reader.Read()) throw new JsonReaderException("Additional content after the JSON value");
            }
            var numbers = result.Root.Type == JTokenType.Object || result.Root.Type == JTokenType.Array
                ? ((JContainer)result.Root).DescendantsAndSelf().OfType<JValue>().Where(IsNumber).ToList()
                : new List<JValue>();
            var texts = Literals(json);
            result.Exact = true;
            // Walk numbers in text order; the first literal/value mismatch (e.g. NaN shift) marks Inexact.
            for (var i = 0; result.Exact && i < numbers.Count; i++) {
                double parsed;
                try { result.Exact = i < texts.Count && Double.TryParse(texts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out parsed) && parsed.Equals((double)numbers[i]); }
                catch (Exception e) when (e is InvalidCastException || e is OverflowException || e is FormatException) { result.Exact = false; }
                if (!result.Exact) result.Inexact = numbers[i];
            }
            if (result.Exact && texts.Count != numbers.Count) result.Exact = false;
            if (result.Exact) for (var i = 0; i < numbers.Count; i++) SourceLiterals.Add(numbers[i], texts[i]);
            return result;
        }
        static List<string> Literals(string json) {
            var found = new List<string>();
            for (var i = 0; i < json.Length;) {
                var c = json[i];
                if (c == '"' || c == '\'') {
                    for (i++; i < json.Length && json[i] != c; i++) if (json[i] == '\\') i++;
                    i++;
                } else if (c == '/' && i + 1 < json.Length && json[i + 1] == '/') {
                    while (i < json.Length && json[i] != '\n') i++;
                } else if (c == '/' && i + 1 < json.Length && json[i + 1] == '*') {
                    var end = json.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    i = end < 0 ? json.Length : end + 2;
                } else if (Char.IsLetter(c) || c == '_' || c == '$') {
                    while (i < json.Length && (Char.IsLetterOrDigit(json[i]) || json[i] == '_' || json[i] == '$')) i++;
                } else if (c == '-' || (c >= '0' && c <= '9')) {
                    var start = i;
                    while (i < json.Length && "0123456789+-.eE".IndexOf(json[i]) >= 0) i++;
                    found.Add(json.Substring(start, i - start));
                } else i++;
            }
            return found;
        }
        static bool IsNumber(JToken token) { return token != null && (token.Type == JTokenType.Integer || token.Type == JTokenType.Float); }
        static double Number(JToken token) {
            var value = (JValue)token;
            if (SourceLiterals.TryGetValue(value, out var literal) && Double.TryParse(literal, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)) return parsed;
            return (double)value;
        }
        // Structural equality: unordered object keys, multiset-sorted dependsOn strings, exact values/doubles.
        internal static bool SameContent(JToken a, JToken b) {
            var first = a as JObject; var second = b as JObject;
            if (first == null || second == null) return SameValue(a, b);
            return SameMembers(first, second, (name, x, y) => name == "modifications" && x is JObject xs && y is JObject ys
                ? SameMembers(xs, ys, (key, m, n) => SameModification(m, n))
                : SameValue(x, y));
        }
        // dependsOn compares as an ordinal multiset when all items are strings; other arrays compare in order.
        internal static bool SameModification(JToken a, JToken b) {
            return a is JObject first && b is JObject second ? SameMembers(first, second, (member, p, q) => member == "dependsOn" ? SameDependencies(p, q) : SameValue(p, q)) : SameValue(a, b);
        }
        static bool SameMembers(JObject a, JObject b, Func<string, JToken, JToken, bool> same) {
            if (a.Count != b.Count) return false;
            foreach (var property in a.Properties()) {
                var other = b.Property(property.Name);
                if (other == null || !same(property.Name, property.Value, other.Value)) return false;
            }
            return true;
        }
        static bool Strings(JToken token) { return token is JArray array && array.All(x => x.Type == JTokenType.String); }
        // Non-string dependsOn arrays fall back to ordered comparison so malformed entries still diff.
        static bool SameDependencies(JToken a, JToken b) {
            if (!Strings(a) || !Strings(b)) return SameValue(a, b);
            return a.Select(x => (string)x).OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(b.Select(x => (string)x).OrderBy(x => x, StringComparer.Ordinal), StringComparer.Ordinal);
        }
        internal static bool SameValue(JToken a, JToken b) {
            if (a == null || b == null) return a == b;
            if (a is JObject first) return b is JObject second && SameMembers(first, second, (name, x, y) => SameValue(x, y));
            if (a is JArray items) {
                var others = b as JArray;
                if (others == null || items.Count != others.Count) return false;
                for (var i = 0; i < items.Count; i++) if (!SameValue(items[i], others[i])) return false;
                return true;
            }
            if (IsNumber(a) || IsNumber(b)) return IsNumber(a) && IsNumber(b) && Number(a) == Number(b);
            return a.Type == b.Type && JToken.DeepEquals(a, b);
        }
        // Carry source numeric literals forward to unchanged values so edits only rewrite changed numbers.
        internal static void KeepLiterals(JToken old, JToken value) {
            if (old is JObject first && value is JObject second) {
                foreach (var property in second.Properties()) KeepLiterals(first[property.Name], property.Value);
            } else if (old is JArray items && value is JArray others) {
                for (var i = 0; i < items.Count && i < others.Count; i++) KeepLiterals(items[i], others[i]);
            } else if (IsNumber(old) && IsNumber(value) && !ReferenceEquals(old, value) && SourceLiterals.TryGetValue((JValue)old, out var literal) && Number(old) == Number(value)) {
                SourceLiterals.Remove((JValue)value);
                SourceLiterals.Add((JValue)value, literal);
            }
        }
        // Snap values matching at single precision back to source literals so Unity float round-trips don't dirty untouched axes.
        internal static void KeepStoredPrecision(JToken old, JToken value) {
            KeepPlacementPrecision(old?["placement"], value?["placement"]);
        }
        static void KeepPlacementPrecision(JToken old, JToken value) {
            if (!(old is JObject) || !(value is JObject)) return;
            foreach (var member in new[] { "position", "rotation" }) {
                if (!(old?[member] is JArray items) || !(value?[member] is JArray others)) continue;
                for (var i = 0; i < items.Count && i < others.Count; i++) {
                    if (!IsNumber(items[i]) || !IsNumber(others[i])) continue;
                    double was = Number(items[i]), now = Number(others[i]);
                    if (was != now && (float)was == (float)now) others[i] = new JValue(was);
                }
            }
        }
        // Preserves original JSON property order for unmodified reads.
        internal string Write() { return Text(writer => Write(writer, Root, null)); }
        // Serializes in canonical Shape order without mutating in-memory token positions.
        internal string WriteCanonical() { return Text(writer => Write(writer, Root, Shape.ScenePatchFile)); }
        static string Text(Action<JsonWriter> write) {
            var text = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
            using (var writer = new JsonTextWriter(text) { Formatting = Formatting.Indented }) write(writer);
            return text.ToString() + "\n";
        }
        // Canonical Shape orders known members first and unknown keys ordinally at every depth.
        sealed class Shape {
            internal string[] Known = new string[0];
            // Overrides Known for objects whose member order depends on their own content.
            internal Func<JObject, string[]> KnownOf;
            internal Func<string, Shape> Member = name => Unknown;
            internal bool SortedStrings;
            internal Shape ArrayItem;
            internal static readonly Shape Unknown = new Shape();
            static readonly Shape Location = new Shape { Known = ScenePatchSchema.Location };
            static readonly Shape PartLocations = new Shape { ArrayItem = Location };
            static readonly Shape Span = new Shape {
                Known = ScenePatchSchema.Span,
                Member = name => name == "from" || name == "to" ? Location : Unknown
            };
            static readonly Shape Entry = new Shape {
                Known = ScenePatchSchema.CoverageEntry,
                Member = name => name == "approachA" || name == "island" || name == "approachB" ? Span : Unknown
            };
            static readonly Shape Entries = new Shape { Member = name => Entry };
            static readonly Shape Coverage = new Shape {
                Known = ScenePatchSchema.Coverage,
                Member = name => name == "circuits" || name == "additions" ? Entries : Unknown
            };
            // A track anchor orders its known members after type; any other type orders all members after type ordinally.
            static readonly Shape Anchor = new Shape {
                KnownOf = anchor => anchor["type"]?.Type == JTokenType.String && (string)anchor["type"] == PatchEngine.TrackAnchorType
                    ? ScenePatchSchema.FollowAnchor : new[] { "type" }
            };
            static readonly Shape Placement = new Shape {
                Known = ScenePatchSchema.Placement,
                Member = name => name == "anchor" ? Anchor : Unknown
            };
            static readonly Shape SegmentIds = new Shape { SortedStrings = true };
            static readonly Shape ConstructionSegments = new Shape {
                Known = ScenePatchSchema.ConstructionSegments,
                Member = name => name == "segments" ? SegmentIds : Unknown
            };
            static readonly Shape Relationships = new Shape {
                Known = ScenePatchSchema.Relationships,
                Member = name => name == "trackMarker" ? Location
                    : name == "crossingCoverage" ? Coverage
                    : name == "constructionSegments" ? ConstructionSegments
                    : Unknown
            };
            static readonly Shape Target = new Shape { Known = ScenePatchSchema.Target };
            static readonly Shape ModObjectSource = new Shape { Known = ScenePatchSchema.ModObjectSource };
            static readonly Shape Dependencies = new Shape { SortedStrings = true };
            static readonly Shape Starter = new Shape {
                Known = ScenePatchSchema.Starter,
                Member = name => name == "track" ? Location : Unknown
            };
            static readonly Shape Modification = new Shape {
                Known = ScenePatchSchema.Modification,
                Member = name => name == "target" || name == ModObjects.DestinationControllerMember ? Target
                    : name == ModObjects.SourceMember ? ModObjectSource
                    : name == ModObjects.PartTrackLocationsMember ? PartLocations
                    : name == "relationships" ? Relationships
                    : name == "starterPlacement" ? Starter
                    : name == "placement" ? Placement
                    : name == "dependsOn" ? Dependencies
                    : Unknown
            };
            static readonly Shape Modifications = new Shape { Member = name => Modification };
            static readonly Shape SceneTargetMap = new Shape { Known = ScenePatchSchema.SourceMap };
            internal static readonly Shape ScenePatchFile = new Shape {
                Known = ScenePatchSchema.Document,
                Member = name => name == "sourceMap" ? SceneTargetMap : name == "modifications" ? Modifications : Unknown
            };
        }
        static void Write(JsonWriter writer, JToken token, Shape shape) {
            if (token is JObject obj) {
                writer.WriteStartObject();
                IEnumerable<JProperty> properties = obj.Properties();
                if (shape != null) {
                    var known = shape.KnownOf?.Invoke(obj) ?? shape.Known;
                    properties = known.Select(obj.Property).Where(p => p != null)
                        .Concat(obj.Properties().Where(p => !known.Contains(p.Name, StringComparer.Ordinal)).OrderBy(p => p.Name, StringComparer.Ordinal));
                }
                foreach (var property in properties) { writer.WritePropertyName(property.Name); Write(writer, property.Value, shape?.Member(property.Name)); }
                writer.WriteEndObject();
            } else if (token is JArray array) {
                writer.WriteStartArray();
                IEnumerable<JToken> items = array;
                if (shape != null && shape.SortedStrings && Strings(array)) items = array.OrderBy(x => (string)x, StringComparer.Ordinal);
                // Non-string-array dependsOn keeps its original form and item order.
                foreach (var item in items) Write(writer, item, shape == null || shape.SortedStrings ? null : shape.ArrayItem ?? Shape.Unknown);
                writer.WriteEndArray();
            } else if (token is JValue value && SourceLiterals.TryGetValue(value, out var literal)) writer.WriteRawValue(literal);
            else token.WriteTo(writer);
        }
    }
    public sealed class ScenePatchFile {
        public const int CurrentFormat = 1;
        internal readonly JObject Root;
        readonly string original;
        readonly PreservingJson source;
        readonly List<ScenePatchFileDiagnostic> diagnostics = new List<ScenePatchFileDiagnostic>();
        string serialized;
        bool edited;
        public string Error { get; private set; }
        public bool CanWrite { get { return Root != null && Error == null; } }
        internal string EditError { get; private set; }
        public IReadOnlyList<ScenePatchFileDiagnostic> Diagnostics => diagnostics;
        // Non-null Inexact preserves the offending JValue path for numeric precision diagnostics.
        private ScenePatchFile(PreservingJson source, string error, string original = null) {
            this.source = source; Root = source?.Root as JObject; Error = error; this.original = original;
            if (source != null && !source.Exact) {
                EditError = "Numeric content of this scene patch file cannot be preserved exactly by an edit";
                var place = source.Inexact;
                diagnostics.Add(ScenePatchFileDiagnostic.Create(original, place?.Path ?? "", EditError, "Numbers written as plain JSON literals; correct values such as NaN or Infinity outside scene patch editing", place ?? (JToken)Root));
            }
        }
        static ScenePatchFile Protected(string json, string message, string path, string expected, JToken token = null, int line = 0, string technicalDetail = null, bool unreadable = false) {
            var rejected = new ScenePatchFile(null, technicalDetail == null ? message : message + ". " + Sentence(technicalDetail), json);
            rejected.diagnostics.Add(ScenePatchFileDiagnostic.Create(json, path, message, expected, token, line, technicalDetail, unreadable));
            return rejected;
        }
        const string VersionExpected = "\"formatVersion\": 1 as the first thing the scene patch file declares; a newer scene patch file needs the patcher version that wrote it";
        public static ScenePatchFile Load(string json) {
            // Check formatVersion first so newer/unknown formats protect the file regardless of body content.
            var version = DeclaredVersion(json);
            if (version != null && version.Problem != null) return Protected(json, version.Problem, "formatVersion", VersionExpected, null, version.Line);
            try {
                var source = PreservingJson.Parse(json);
                var root = source.Root as JObject;
                if (root == null)
                    return Protected(json, "Invalid scene patch file envelope. The scene patch file must be a JSON object", "", "A JSON object with formatVersion, sourceMap, and modifications", source.Root);
                if (!(root["sourceMap"] is JObject sceneTargetMap) || sceneTargetMap["mapId"]?.Type != JTokenType.String || String.IsNullOrWhiteSpace((string)sceneTargetMap["mapId"]))
                    return Protected(json, "The scene patch file needs a map ID", "sourceMap.mapId", "\"sourceMap\": { \"mapId\": \"<the scene target map>\" } with the ID of the edited map or one of its map layers. Use a map definition that is not a map patch, normally the bottom map layer", root["sourceMap"]?["mapId"] ?? root["sourceMap"]);
                if (!(root["modifications"] is JObject modifications))
                    return Protected(json, "Invalid scene patch file map context or modifications. The modifications must be an object keyed by modification ID", "modifications", "\"modifications\": { \"<modification ID>\": { ... } }", root["modifications"]);
                foreach (var property in modifications.Properties())
                    if (String.IsNullOrWhiteSpace(property.Name) || !(property.Value is JObject))
                        return Protected(json, "Every modification must be an object under a key that is not empty", property.Path, "\"<modification ID>\": { \"target\": { ... }, ... } under a key that is not empty", property);
                var loaded = new ScenePatchFile(source, null, json);
                // Unrecognized modifications remain intact in the file with a diagnostic explaining why.
                foreach (var property in modifications.Properties()) {
                    try { PatchEngine.Parse((JObject)property.Value, null, property.Name); }
                    catch (InvalidOperationException e) {
                        loaded.diagnostics.Add(ScenePatchFileDiagnostic.Create(json, property.Path, "Modification " + property.Name + " is not executed. " + Sentence(e.Message),
                            "A target, a placement and/or active, relationships, and a dependsOn list as the format reference describes. Correct known values outside scene patch editing; keep content of a newer patcher unless you mean to remove it", property.Value));
                    }
                }
                return loaded;
            } catch (Exception e) when (e is JsonException || e is ArgumentException || e is InvalidOperationException || e is OverflowException) {
                var reader = e as JsonReaderException;
                return Protected(json, "Unreadable scene patch file", reader?.Path ?? "", null, line: reader?.LineNumber ?? 0, technicalDetail: e.Message, unreadable: true);
            }
        }
        public static string FormatProblem(string json) => DeclaredVersion(json)?.Problem;
        sealed class Declaration { internal string Problem; internal int Line; }
        // Scan top-level formatVersion alone so newer versions are recognized even if the body fails full parsing.
        static Declaration DeclaredVersion(string json) {
            if (json == null) return null;
            var found = new List<Declaration>();
            var values = new List<string>();
            try {
                using (var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None }) {
                    bool Next() { while (reader.Read()) if (reader.TokenType != JsonToken.Comment) return true; return false; }
                    if (!Next() || reader.TokenType != JsonToken.StartObject) return null;
                    while (Next() && reader.TokenType == JsonToken.PropertyName) {
                        var name = (string)reader.Value;
                        var line = reader.LineNumber;
                        if (!Next()) return null;
                        if (name == "formatVersion") {
                            found.Add(new Declaration { Line = line });
                            // Reject non-JSON integer forms (e.g. 01, 0x1) that JsonTextReader accepts by checking the raw literal.
                            var literal = reader.TokenType == JsonToken.Integer ? SourceLiteral(json, reader.LineNumber, reader.LinePosition) : null;
                            values.Add(literal != null && JsonInteger.IsMatch(literal) ? literal : null);
                        }
                        reader.Skip();
                    }
                }
            } catch (Exception e) when (e is JsonException || e is ArgumentException || e is InvalidOperationException || e is OverflowException || e is FormatException) {
                // Any formatVersion declared before a mid-file parse error still governs.
                var declared = values.FindIndex(v => v != "1");
                if (declared < 0) return null;
                return Describe(found[declared], values[declared]);
            }
            if (found.Count == 0) return new Declaration { Problem = "Missing format version. The scene patch file does not declare formatVersion, so none of its content is read" };
            var other = values.FindIndex(v => v != "1");
            return other < 0 ? new Declaration() : Describe(found[other], values[other]);
        }
        static readonly System.Text.RegularExpressions.Regex JsonInteger = new System.Text.RegularExpressions.Regex("^-?(0|[1-9][0-9]*)$");
        // Walks backwards from JsonTextReader's position because JsonTextReader normalizes forms like 01 or 0x1.
        static string SourceLiteral(string json, int line, int position) {
            var start = 0;
            for (int i = 0, current = 1; current < line && i < json.Length; i++) {
                if (json[i] == '\r' && i + 1 < json.Length && json[i + 1] == '\n') i++;
                if (json[i] == '\n' || json[i] == '\r') { current++; start = i + 1; }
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
            var digits = value != null && value.All(c => c >= '0' && c <= '9');
            if (digits && (value.Length > 1 || value[0] - '0' > CurrentFormat))
                version.Problem = "Newer format version " + value + ". This patcher reads format version " + CurrentFormat + " and applies none of this scene patch file's content";
            else version.Problem = "Unrecognized format version. The formatVersion must be the number " + CurrentFormat + "; none of this scene patch file's content is read";
            return version;
        }
        // Semantic JSON comparison ignoring whitespace, key order, comments, and numeric literal formatting.
        public static bool SameContent(string first, string second) {
            if (first == null || second == null) return first == null && second == null;
            if (String.Equals(first, second, StringComparison.Ordinal)) return true;
            try { return PreservingJson.SameContent(PreservingJson.Parse(first).Root, PreservingJson.Parse(second).Root); }
            catch (Exception e) when (e is JsonException || e is ArgumentException || e is InvalidOperationException || e is OverflowException) { return false; }
        }
        internal static ScenePatchFile Create(string mapId) {
            var scenePatchFile = Load(new JObject { ["formatVersion"] = 1, ["sourceMap"] = new JObject { ["mapId"] = mapId }, ["modifications"] = new JObject() }.ToString(Formatting.None));
            scenePatchFile.edited = true;
            return scenePatchFile;
        }
        internal JObject Modifications { get { return (JObject)Root["modifications"]; } }
        internal IEnumerable<JObject> Items { get { return Modifications.PropertyValues().OfType<JObject>(); } }
        internal static string Key(JObject item) { return (item?.Parent as JProperty)?.Name; }
        internal int Version { get; private set; }
        internal void Replace(string key, JObject value) {
            if (String.IsNullOrWhiteSpace(key)) throw new InvalidOperationException("A modification needs a key");
            // Null detached property value so Undo restores the original JToken instance.
            var property = Modifications.Property(key);
            if (property == null) { if (value != null) Modifications.Add(key, value); }
            else if (value == null) { property.Remove(); property.Value = JValue.CreateNull(); }
            else property.Value = value;
            edited = true; serialized = null; Version++;
        }
        internal string Serialize() { return serialized ?? (serialized = source.WriteCanonical()); }
        // Returns original text verbatim when unedited so untouched files keep exact formatting.
        public string Write() {
            if (!CanWrite) throw new InvalidOperationException("Scene patch file cannot be safely written");
            return edited ? Serialize() : original;
        }
    }

    internal static class VersionRequirement {
        public const string Delivery = "0.5.0";
        // Matches explicit structure, or component alone only when structure is omitted.
        public static string For(TargetIdentity target, string structure, string component, string version) =>
            target != null && (target.Structure == structure || (component != null && target.Structure == null && target.Component == component)) ? version : null;
    }
}
