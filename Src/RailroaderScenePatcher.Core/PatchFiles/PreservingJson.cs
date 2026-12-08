// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json;
using RailroaderScenePatcher.Core.Editing;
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
                result.Root = JToken.ReadFrom(reader,
                    new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
                if (reader.Read()) throw new JsonReaderException("Additional content after the JSON value");
            }
            var numbers = result.Root is JObject || result.Root is JArray
                ? ((JContainer)result.Root).DescendantsAndSelf().OfType<JValue>().Where(IsNumber).ToList()
                : new List<JValue>();
            var texts = Literals(json);
            result.Exact = true;
            // Walk numbers in text order; the first literal/value mismatch (e.g. NaN shift) marks Inexact.
            for (var i = 0; result.Exact && i < numbers.Count; i++) {
                result.Exact = i < texts.Count && SameNumber(texts[i], numbers[i]);
                if (!result.Exact) result.Inexact = numbers[i];
            }
            if (result.Exact && texts.Count != numbers.Count) result.Exact = false;
            if (result.Exact) {
                for (var i = 0; i < numbers.Count; i++) SourceLiterals.Add(numbers[i], texts[i]);
            }
            return result;
        }

        static bool SameNumber(string literal, JValue value) {
            try {
                return Double.TryParse(literal, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
                    && parsed.Equals((double)value);
            }
            catch (Exception e) when (e is InvalidCastException || e is OverflowException || e is FormatException) { return false; }
        }

        // Numeric literals in text order, skipping strings, comments and identifiers.
        static List<string> Literals(string json) {
            var found = new List<string>();
            for (var i = 0; i < json.Length;) {
                var c = json[i];
                var next = i + 1 < json.Length ? json[i + 1] : '\0';
                if (c == '"' || c == '\'') {
                    for (i++; i < json.Length && json[i] != c; i++) if (json[i] == '\\') i++;
                    i++;
                } else if (c == '/' && next == '/') {
                    while (i < json.Length && json[i] != '\n') i++;
                } else if (c == '/' && next == '*') {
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

        static bool IsNumber(JToken token) => token != null && (token.Type == JTokenType.Integer || token.Type == JTokenType.Float);

        static double Number(JToken token) {
            var value = (JValue)token;
            if (!SourceLiterals.TryGetValue(value, out var literal)) return (double)value;
            return Double.TryParse(literal, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : (double)value;
        }

        // Structural equality: unordered object keys, multiset-sorted dependsOn strings, exact values/doubles.
        internal static bool SameContent(JToken a, JToken b) {
            if (!(a is JObject first) || !(b is JObject second)) return SameValue(a, b);
            return SameMembers(first, second, (name, x, y) => name == "modifications" && x is JObject xs && y is JObject ys
                ? SameMembers(xs, ys, (key, m, n) => SameModification(m, n))
                : SameValue(x, y));
        }

        // dependsOn compares as an ordinal multiset when all items are strings; other arrays compare in order.
        internal static bool SameModification(JToken a, JToken b) {
            if (!(a is JObject first) || !(b is JObject second)) return SameValue(a, b);
            return SameMembers(first, second, (member, p, q) => member == "dependsOn" ? SameDependencies(p, q) : SameValue(p, q));
        }

        static bool SameMembers(JObject a, JObject b, Func<string, JToken, JToken, bool> same) {
            if (a.Count != b.Count) return false;
            foreach (var property in a.Properties()) {
                var other = b.Property(property.Name);
                if (other == null || !same(property.Name, property.Value, other.Value)) return false;
            }
            return true;
        }

        static bool Strings(JToken token) => token is JArray array && array.All(x => x.Type == JTokenType.String);

        // Non-string dependsOn arrays fall back to ordered comparison so malformed entries still diff.
        static bool SameDependencies(JToken a, JToken b) {
            if (!Strings(a) || !Strings(b)) return SameValue(a, b);
            IEnumerable<string> Sorted(JToken items) => items.Select(x => (string)x).OrderBy(x => x, StringComparer.Ordinal);
            return Sorted(a).SequenceEqual(Sorted(b), StringComparer.Ordinal);
        }

        internal static bool SameValue(JToken a, JToken b) {
            if (a == null || b == null) return a == b;
            if (a is JObject first) return b is JObject second && SameMembers(first, second, (name, x, y) => SameValue(x, y));
            if (a is JArray items)
                return b is JArray others && items.Count == others.Count && items.Zip(others, SameValue).All(same => same);
            if (IsNumber(a) || IsNumber(b)) return IsNumber(a) && IsNumber(b) && Number(a) == Number(b);
            return a.Type == b.Type && JToken.DeepEquals(a, b);
        }

        // Carry source numeric literals forward to unchanged values so edits only rewrite changed numbers.
        internal static void KeepLiterals(JToken old, JToken value) {
            if (old is JObject first && value is JObject second) {
                foreach (var property in second.Properties()) KeepLiterals(first[property.Name], property.Value);
            } else if (old is JArray items && value is JArray others) {
                for (var i = 0; i < items.Count && i < others.Count; i++) KeepLiterals(items[i], others[i]);
            } else if (IsNumber(old) && IsNumber(value) && !ReferenceEquals(old, value)
                && SourceLiterals.TryGetValue((JValue)old, out var literal) && Number(old) == Number(value)) {
                SourceLiterals.Remove((JValue)value);
                SourceLiterals.Add((JValue)value, literal);
            }
        }

        // Snap values matching at single precision back to source literals so Unity float round-trips don't dirty untouched axes.
        internal static void KeepStoredPrecision(JToken old, JToken value) {
            if (!(old?["placement"] is JObject was) || !(value?["placement"] is JObject now)) return;
            foreach (var member in new[] { "position", "rotation" }) {
                if (!(was[member] is JArray items) || !(now[member] is JArray others)) continue;
                for (var i = 0; i < items.Count && i < others.Count; i++) {
                    if (!IsNumber(items[i]) || !IsNumber(others[i])) continue;
                    double before = Number(items[i]), after = Number(others[i]);
                    if (before != after && (float)before == (float)after) others[i] = new JValue(before);
                }
            }
        }

        // Preserves original JSON property order for unmodified reads.
        internal string Write() => Text(writer => Write(writer, Root, null));
        // Serializes in canonical Shape order without mutating in-memory token positions.
        internal string WriteCanonical() => Text(writer => Write(writer, Root, Shape.ScenePatchFile));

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
                KnownOf = anchor => anchor["type"]?.Type == JTokenType.String && (string)anchor["type"] == PlacementParser.TrackAnchorType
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
                Member = name => name switch {
                    "trackMarker" => Location,
                    "crossingCoverage" => Coverage,
                    "constructionSegments" => ConstructionSegments,
                    _ => Unknown
                }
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
                Member = name => name switch {
                    "target" or ModObjects.DestinationControllerMember => Target,
                    ModObjects.SourceMember => ModObjectSource,
                    ModObjects.PartTrackLocationsMember => PartLocations,
                    "relationships" => Relationships,
                    "starterPlacement" => Starter,
                    "placement" => Placement,
                    "dependsOn" => Dependencies,
                    _ => Unknown
                }
            };
            static readonly Shape Modifications = new Shape { Member = name => Modification };
            static readonly Shape SceneTargetMap = new Shape { Known = ScenePatchSchema.SourceMap };
            internal static readonly Shape ScenePatchFile = new Shape {
                Known = ScenePatchSchema.Document,
                Member = name => name switch { "sourceMap" => SceneTargetMap, "modifications" => Modifications, _ => Unknown }
            };
        }

        static void Write(JsonWriter writer, JToken token, Shape shape) {
            if (token is JObject obj) {
                writer.WriteStartObject();
                foreach (var property in Ordered(obj, shape)) {
                    writer.WritePropertyName(property.Name);
                    Write(writer, property.Value, shape?.Member(property.Name));
                }
                writer.WriteEndObject();
            } else if (token is JArray array) {
                writer.WriteStartArray();
                var sorted = shape != null && shape.SortedStrings && Strings(array);
                IEnumerable<JToken> items = sorted ? array.OrderBy(x => (string)x, StringComparer.Ordinal) : array;
                // Non-string-array dependsOn keeps its original form and item order.
                var itemShape = shape == null || shape.SortedStrings ? null : shape.ArrayItem ?? Shape.Unknown;
                foreach (var item in items) Write(writer, item, itemShape);
                writer.WriteEndArray();
            } else if (token is JValue value && SourceLiterals.TryGetValue(value, out var literal)) writer.WriteRawValue(literal);
            else token.WriteTo(writer);
        }

        static IEnumerable<JProperty> Ordered(JObject obj, Shape shape) {
            if (shape == null) return obj.Properties();
            var known = shape.KnownOf?.Invoke(obj) ?? shape.Known;
            var unknown = obj.Properties()
                .Where(p => !known.Contains(p.Name, StringComparer.Ordinal))
                .OrderBy(p => p.Name, StringComparer.Ordinal);
            return known
                .Select(obj.Property)
                .Where(p => p != null)
                .Concat(unknown);
        }
    }
}
