// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.PatchFiles;

internal sealed class PreservingJson
{
    static readonly ConditionalWeakTable<JValue, string> SourceLiterals = new ConditionalWeakTable<JValue, string>();

    PreservingJson(JToken root)
    {
        Root = root;
    }

    internal JToken Root { get; }
    internal bool Exact { get; private set; }
    internal JValue? Inexact { get; private set; }

    internal static PreservingJson Of(JObject root) => new PreservingJson(root) { Exact = true };

    internal static PreservingJson Parse(string json)
    {
        PreservingJson result;
        using (var reader = new JsonTextReader(new StringReader(json)))
        {
            reader.DateParseHandling = DateParseHandling.None;
            result = new PreservingJson(
                JToken.ReadFrom(
                    reader,
                    new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error }
                )
            );
            while (reader.Read())
                if (reader.TokenType != JsonToken.Comment)
                    throw new JsonReaderException("Additional content after the JSON value");
        }
        var numbers =
            result.Root.Type == JTokenType.Object || result.Root.Type == JTokenType.Array
                ? ((JContainer)result.Root).DescendantsAndSelf().OfType<JValue>().Where(IsNumber).ToList()
                : new List<JValue>();
        var texts = Literals(json);
        result.Exact = true;
        for (var i = 0; result.Exact && i < numbers.Count; i++)
        {
            double parsed;
            try
            {
                result.Exact =
                    i < texts.Count
                    && Double.TryParse(texts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out parsed)
                    && parsed.Equals((double)numbers[i]);
            }
            catch (Exception e) when (e is InvalidCastException || e is OverflowException || e is FormatException)
            {
                result.Exact = false;
            }
            if (!result.Exact)
                result.Inexact = numbers[i];
        }
        if (result.Exact && texts.Count != numbers.Count)
            result.Exact = false;
        if (result.Exact)
            for (var i = 0; i < numbers.Count; i++)
                SourceLiterals.Add(numbers[i], texts[i]);
        return result;
    }

    static List<string> Literals(string json)
    {
        var found = new List<string>();
        for (var i = 0; i < json.Length; )
        {
            var c = json[i];
            if (c == '"' || c == '\'')
            {
                for (i++; i < json.Length && json[i] != c; i++)
                    if (json[i] == '\\')
                        i++;
                i++;
            }
            else if (c == '/' && i + 1 < json.Length && json[i + 1] == '/')
            {
                while (i < json.Length && json[i] != '\n')
                    i++;
            }
            else if (c == '/' && i + 1 < json.Length && json[i + 1] == '*')
            {
                var end = json.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? json.Length : end + 2;
            }
            else if (Char.IsLetter(c) || c == '_' || c == '$')
            {
                while (i < json.Length && (Char.IsLetterOrDigit(json[i]) || json[i] == '_' || json[i] == '$'))
                    i++;
            }
            else if (c == '-' || (c >= '0' && c <= '9'))
            {
                var start = i;
                while (i < json.Length && "0123456789+-.eE".IndexOf(json[i]) >= 0)
                    i++;
                found.Add(json.Substring(start, i - start));
            }
            else
                i++;
        }
        return found;
    }

    static bool IsNumber(JToken? token)
    {
        return token != null && (token.Type == JTokenType.Integer || token.Type == JTokenType.Float);
    }

    static double Number(JToken token)
    {
        var value = (JValue)token;
        if (
            SourceLiterals.TryGetValue(value, out var literal)
            && Double.TryParse(literal, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
        )
            return parsed;
        return (double)value;
    }

    internal static bool SameContent(JToken a, JToken? b)
    {
        var first = a as JObject;
        var second = b as JObject;
        if (first == null || second == null)
            return SameValue(a, b);
        return SameMembers(first, second, (name, x, y) =>
            name == "modifications" && x is JObject xs && y is JObject ys
                ? SameMembers(xs, ys, (key, m, n) => SameModification(m, n))
                : SameValue(x, y)
        );
    }

    internal static bool SameModification(JToken a, JToken b)
    {
        return a is JObject first && b is JObject second
            ? SameMembers(first, second, (member, p, q) =>
                member == "dependsOn" ? SameDependencies(p, q) : SameValue(p, q)
            )
            : SameValue(a, b);
    }

    static bool SameMembers(JObject a, JObject b, Func<string, JToken, JToken, bool> same)
    {
        if (a.Count != b.Count)
            return false;
        foreach (var property in a.Properties())
        {
            var other = b.Property(property.Name);
            if (other == null || !same(property.Name, property.Value, other.Value))
                return false;
        }
        return true;
    }

    static bool Strings(JToken token)
    {
        return token is JArray array && array.All(x => x.Type == JTokenType.String);
    }

    static bool SameDependencies(JToken a, JToken b)
    {
        if (!Strings(a) || !Strings(b))
            return SameValue(a, b);
        return a.Select(x => (string?)x)
            .OrderBy(x => x, StringComparer.Ordinal)
            .SequenceEqual(b.Select(x => (string?)x).OrderBy(x => x, StringComparer.Ordinal), StringComparer.Ordinal);
    }

    internal static bool SameValue(JToken? a, JToken? b)
    {
        if (a == null || b == null)
            return a == b;
        if (a is JObject first)
            return b is JObject second && SameMembers(first, second, (name, x, y) => SameValue(x, y));
        if (a is JArray items)
        {
            var others = b as JArray;
            if (others == null || items.Count != others.Count)
                return false;
            for (var i = 0; i < items.Count; i++)
                if (!SameValue(items[i], others[i]))
                    return false;
            return true;
        }
        if (IsNumber(a) || IsNumber(b))
            return IsNumber(a) && IsNumber(b) && Number(a) == Number(b);
        return a.Type == b.Type && JToken.DeepEquals(a, b);
    }

    [return: NotNullIfNotNull(nameof(source))]
    internal static T? Copy<T>(T? source)
        where T : JToken
    {
        if (source == null)
            return null;
        var copy = (T)source.DeepClone();
        KeepLiterals(source, copy);
        return copy;
    }

    internal static void KeepLiterals(JToken? old, JToken value)
    {
        if (old is JObject first && value is JObject second)
        {
            foreach (var property in second.Properties())
                KeepLiterals(first[property.Name], property.Value);
        }
        else if (old is JArray items && value is JArray others)
        {
            for (var i = 0; i < items.Count && i < others.Count; i++)
                KeepLiterals(items[i], others[i]);
        }
        else if (
            old is JValue was
            && value is JValue now
            && IsNumber(was)
            && IsNumber(now)
            && !ReferenceEquals(was, now)
            && SourceLiterals.TryGetValue(was, out var literal)
            && Number(was) == Number(now)
        )
        {
            SourceLiterals.Remove(now);
            SourceLiterals.Add(now, literal);
        }
    }

    internal static void KeepStoredPrecision(JToken? old, JToken? value)
    {
        KeepPlacementPrecision(old?["placement"], value?["placement"]);
    }

    static void KeepPlacementPrecision(JToken? old, JToken? value)
    {
        if (!(old is JObject) || !(value is JObject))
            return;
        foreach (var member in new[] { "position", "rotation" })
        {
            if (!(old?[member] is JArray items) || !(value?[member] is JArray others))
                continue;
            for (var i = 0; i < items.Count && i < others.Count; i++)
            {
                if (!IsNumber(items[i]) || !IsNumber(others[i]))
                    continue;
                double was = Number(items[i]),
                    now = Number(others[i]);
                if (was != now && (float)was == (float)now)
                    others[i] = new JValue(was);
            }
        }
    }

    internal string Write()
    {
        return Text(writer => Write(writer, Root, null));
    }

    internal string WriteCanonical()
    {
        return Text(writer => Write(writer, Root, Shape.ScenePatchFile));
    }

    static string Text(Action<JsonWriter> write)
    {
        var text = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
        using (var writer = new JsonTextWriter(text) { Formatting = Formatting.Indented })
            write(writer);
        return text.ToString() + "\n";
    }

    sealed class Shape
    {
        internal string[] Known = Array.Empty<string>();
        internal Func<JObject, string[]>? KnownOf;
        internal Func<string, Shape> Member = name => Unknown;
        internal bool SortedStrings;
        internal Shape? ArrayItem;
        internal static readonly Shape Unknown = new Shape();
        static readonly Shape Location = new Shape { Known = ScenePatchSchema.Location };
        static readonly Shape PartLocations = new Shape { ArrayItem = Location };
        static readonly Shape Span = new Shape
        {
            Known = ScenePatchSchema.Span,
            Member = name => name == "from" || name == "to" ? Location : Unknown,
        };
        static readonly Shape Entry = new Shape
        {
            Known = ScenePatchSchema.CoverageEntry,
            Member = name => name == "approachA" || name == "island" || name == "approachB" ? Span : Unknown,
        };
        static readonly Shape Entries = new Shape { Member = name => Entry };
        static readonly Shape Coverage = new Shape
        {
            Known = ScenePatchSchema.Coverage,
            Member = name => name == "circuits" || name == "additions" ? Entries : Unknown,
        };
        static readonly Shape Anchor = new Shape
        {
            KnownOf = anchor =>
                anchor["type"]?.Type == JTokenType.String && (string?)anchor["type"] == PatchEngine.TrackAnchorType
                    ? ScenePatchSchema.FollowAnchor
                    : new[] { "type" },
        };
        static readonly Shape LastPlace = new Shape { Known = ScenePatchSchema.LastPlace };
        static readonly Shape OverriddenEdit = new Shape { Known = ScenePatchSchema.OverriddenEdit };
        static readonly Shape Placement = new Shape
        {
            Known = ScenePatchSchema.Placement,
            Member = name =>
                name == "anchor" ? Anchor
                : name == Editing.FollowingPlacement.LastPlaceMember ? LastPlace
                : name == Runtime.OverriddenEdit.Member ? OverriddenEdit
                : Unknown,
        };
        static readonly Shape SegmentIds = new Shape { SortedStrings = true };
        static readonly Shape ConstructionSegments = new Shape
        {
            Known = ScenePatchSchema.ConstructionSegments,
            Member = name => name == "segments" ? SegmentIds : Unknown,
        };
        static readonly Shape Moment = new Shape { Known = ScenePatchSchema.PhaseMoment };
        static readonly Shape MilestoneLink = new Shape
        {
            Known = ScenePatchSchema.MilestoneLink,
            Member = name => name == "appears" || name == "disappears" ? Moment : Unknown,
        };
        static readonly Shape Relationships = new Shape
        {
            Known = ScenePatchSchema.Relationships,
            Member = name =>
                name == "trackMarker" ? Location
                : name == "crossingCoverage" ? Coverage
                : name == "constructionSegments" ? ConstructionSegments
                : name == Editing.MilestoneLink.Member ? MilestoneLink
                : Unknown,
        };
        static readonly Shape Target = new Shape { Known = ScenePatchSchema.Target };
        static readonly Shape ModObjectSource = new Shape { Known = ScenePatchSchema.ModObjectSource };
        static readonly Shape Dependencies = new Shape { SortedStrings = true };
        static readonly Shape Starter = new Shape
        {
            Known = ScenePatchSchema.Starter,
            Member = name => name == "track" ? Location : Unknown,
        };
        static readonly Shape Combined = new Shape { ArrayItem = new Shape { Known = ScenePatchSchema.ModFeature } };
        static readonly Shape ModFeatures = new Shape
        {
            ArrayItem = new Shape
            {
                Known = ScenePatchSchema.ModFeature,
                Member = name => name == ModFeature.CombinationMember ? Combined : Unknown,
            },
        };
        static readonly Shape Mark = new Shape
        {
            Known = ScenePatchSchema.Mark,
            Member = name => name == ModFeature.Member ? ModFeatures : Unknown,
        };
        static readonly Shape LinkVariant = new Shape
        {
            Known = ScenePatchSchema.LinkVariant,
            Member = name =>
                name == ModFeature.Member ? ModFeatures
                : name == Editing.MilestoneLink.Member ? MilestoneLink
                : Unknown,
        };
        static readonly Shape LinkVariantList = new Shape { ArrayItem = LinkVariant };
        static readonly Shape Modification = new Shape
        {
            Known = ScenePatchSchema.Modification,
            Member = name =>
                name == "target" || name == ModObjects.DestinationControllerMember ? Target
                : name == ModObjects.SourceMember ? ModObjectSource
                : name == ModObjects.PartTrackLocationsMember ? PartLocations
                : name == "relationships" ? Relationships
                : name == "starterPlacement" ? Starter
                : name == "placement" ? Placement
                : name == "dependsOn" ? Dependencies
                : name == ModFeature.Member ? ModFeatures
                : Unknown,
        };
        static readonly Shape Modifications = new Shape { Member = name => Modification };
        static readonly Dictionary<string, Shape> Sections = EntrySection.All.ToDictionary(
            section => section.Name,
            section =>
            {
                var entry = new Shape
                {
                    Known = section.Members,
                    Member = name =>
                        name == Editing.MilestoneLink.Member ? MilestoneLink
                        : name == LinkVariants.Member ? LinkVariantList
                        : name == section.Mark ? Mark
                        : Unknown,
                };
                return new Shape { Member = name => entry };
            }
        );
        static readonly Shape SceneTargetMap = new Shape { Known = ScenePatchSchema.SourceMap };
        internal static readonly Shape ScenePatchFile = new Shape
        {
            Known = ScenePatchSchema.Document,
            Member = name =>
                name == "sourceMap" ? SceneTargetMap
                : name == "modifications" ? Modifications
                : Sections.TryGetValue(name, out var section) ? section
                : Unknown,
        };
    }

    static void Write(JsonWriter writer, JToken token, Shape? shape)
    {
        if (token is JObject obj)
        {
            writer.WriteStartObject();
            IEnumerable<JProperty> properties = obj.Properties();
            if (shape != null)
            {
                var known = shape.KnownOf?.Invoke(obj) ?? shape.Known;
                properties = known
                    .Select(obj.Property)
                    .OfType<JProperty>()
                    .Concat(
                        obj.Properties()
                            .Where(p => !known.Contains(p.Name, StringComparer.Ordinal))
                            .OrderBy(p => p.Name, StringComparer.Ordinal)
                    );
            }
            foreach (var property in properties)
            {
                writer.WritePropertyName(property.Name);
                Write(writer, property.Value, shape?.Member(property.Name));
            }
            writer.WriteEndObject();
        }
        else if (token is JArray array)
        {
            writer.WriteStartArray();
            IEnumerable<JToken> items = array;
            if (shape != null && shape.SortedStrings && Strings(array))
                items = array.OrderBy(x => (string?)x, StringComparer.Ordinal);
            foreach (var item in items)
                Write(writer, item, shape == null || shape.SortedStrings ? null : shape.ArrayItem ?? Shape.Unknown);
            writer.WriteEndArray();
        }
        else if (token is JValue value && SourceLiterals.TryGetValue(value, out var literal))
            writer.WriteRawValue(literal);
        else
            token.WriteTo(writer);
    }
}

public abstract class ScenePatchFileReading
{
    private protected ScenePatchFileReading() { }

    public abstract IReadOnlyList<ScenePatchFileDiagnostic> Diagnostics { get; }
    internal abstract bool IsRead(
        [NotNullWhen(true)] out ScenePatchFile? file,
        [NotNullWhen(false)] out UnreadableScenePatchFile? unreadable
    );
}

public sealed class UnreadableScenePatchFile : ScenePatchFileReading
{
    internal UnreadableScenePatchFile(string error, ScenePatchFileDiagnostic diagnostic)
    {
        Error = error;
        Diagnostic = diagnostic;
    }

    public string Error { get; }
    public ScenePatchFileDiagnostic Diagnostic { get; }
    public override IReadOnlyList<ScenePatchFileDiagnostic> Diagnostics => new[] { Diagnostic };

    internal override bool IsRead(
        [NotNullWhen(true)] out ScenePatchFile? file,
        [NotNullWhen(false)] out UnreadableScenePatchFile? unreadable
    )
    {
        file = null;
        unreadable = this;
        return false;
    }
}

public sealed class ScenePatchFile : ScenePatchFileReading
{
    public const int CurrentFormat = 1;
    readonly string original;
    readonly PreservingJson source;
    readonly List<ScenePatchFileDiagnostic> diagnostics = new List<ScenePatchFileDiagnostic>();
    string? serialized;
    IReadOnlyList<SectionEntry>? entries;
    readonly Dictionary<string, ObjectVariants> variants = new Dictionary<string, ObjectVariants>(
        StringComparer.Ordinal
    );
    readonly Dictionary<string, IReadOnlyList<ModFeature>> chosenLinks = new(StringComparer.Ordinal);
    bool edited;
    internal JObject Root { get; }
    internal JObject Stored { get; }
    internal JObject Modifications { get; private set; }
    internal string MapId { get; }
    internal string? EditError { get; }
    public override IReadOnlyList<ScenePatchFileDiagnostic> Diagnostics => diagnostics;

    internal override bool IsRead(
        [NotNullWhen(true)] out ScenePatchFile? file,
        [NotNullWhen(false)] out UnreadableScenePatchFile? unreadable
    )
    {
        file = this;
        unreadable = null;
        return true;
    }

    ScenePatchFile(PreservingJson source, JObject root, string mapId, JObject modifications, string original)
    {
        this.source = source;
        this.original = original;
        Root = root;
        MapId = mapId;
        Stored = Modifications = modifications;
        ReadVariants();
        if (!source.Exact)
        {
            EditError = "If you edit this scene patch file, the patcher can't preserve its numbers exactly";
            var place = source.Inexact;
            diagnostics.Add(
                ScenePatchFileDiagnostic.Create(
                    original,
                    place?.Path ?? "",
                    EditError,
                    "Write numbers as JSON number literals. Correct values such as NaN or Infinity outside Scene Patcher",
                    place ?? (JToken)root
                )
            );
        }
    }

    static UnreadableScenePatchFile Protected(
        string json,
        string message,
        string path,
        string? expected,
        JToken? token = null,
        int line = 0,
        string? technicalDetail = null,
        bool unreadable = false
    ) =>
        new UnreadableScenePatchFile(
            unreadable ? message + ". " + (line > 0 ? "Line " + line : "The text") + InvalidJsonCorrection : message,
            ScenePatchFileDiagnostic.Create(json, path, message, expected, token, line, technicalDetail, unreadable)
        );

    const string InvalidJsonExpected = "Valid JSON",
        InvalidJsonCorrection = " isn't valid JSON";
    const string ShapeExpected =
        "A JSON object with formatVersion, sourceMap and modifications, as the format reference describes";
    const string VersionExpected =
        "Start the file with \"formatVersion\": 1. To read a newer format, use a patcher version that supports it";

    public static ScenePatchFileReading Load(string json)
    {
        var version = DeclaredVersion(json);
        if (version != null && version.Problem != null)
            return Protected(json, version.Problem, "formatVersion", VersionExpected, null, version.Line);
        PreservingJson source;
        try
        {
            source = PreservingJson.Parse(json);
        }
        catch (Exception e)
            when (e is JsonException
                || e is ArgumentException
                || e is InvalidOperationException
                || e is OverflowException
            )
        {
            var reader = e as JsonReaderException;
            return Protected(
                json,
                "Unreadable scene patch file",
                reader?.Path ?? "",
                InvalidJsonExpected,
                line: reader?.LineNumber ?? 0,
                technicalDetail: e.Message,
                unreadable: true
            );
        }
        try
        {
            var root = source.Root as JObject;
            if (root == null)
                return Protected(
                    json,
                    "The scene patch file has an invalid structure. It must be a JSON object",
                    "",
                    "A JSON object with formatVersion, sourceMap, and modifications",
                    source.Root
                );
            if (
                !(root["sourceMap"] is JObject sceneTargetMap)
                || sceneTargetMap["mapId"]?.Type != JTokenType.String
                || (string?)sceneTargetMap["mapId"] is not string mapId
                || String.IsNullOrWhiteSpace(mapId)
            )
                return Protected(
                    json,
                    "The scene patch file needs a map ID",
                    "sourceMap.mapId",
                    "\"sourceMap\": { \"mapId\": \"<the scene target map>\" } with the ID of the edited map or one of its map layers. "
                        + "Use a map definition that is not a map patch, normally the bottom map layer",
                    (root["sourceMap"] as JObject)?["mapId"] ?? root["sourceMap"]
                );
            if (!(root["modifications"] is JObject modifications))
                return Protected(
                    json,
                    "Set modifications to a JSON object keyed by modification ID",
                    "modifications",
                    "\"modifications\": { \"<modification ID>\": { ... } }",
                    root["modifications"]
                );
            foreach (var property in modifications.Properties())
                if (String.IsNullOrWhiteSpace(property.Name) || !(property.Value is JObject))
                    return Protected(
                        json,
                        "Give each modification a non-empty ID and a JSON object",
                        property.Path,
                        "\"<modification ID>\": { \"target\": { ... }, ... } with a non-empty modification ID",
                        property
                    );
            var loaded = new ScenePatchFile(source, root, mapId, modifications, json);
            foreach (var property in modifications.Properties())
            {
                try
                {
                    PatchEngine.Parse((JObject)property.Value, null, property.Name);
                }
                catch (InvalidOperationException e)
                {
                    loaded.diagnostics.Add(
                        ScenePatchFileDiagnostic.Create(
                            json,
                            property.Path,
                            "Modification " + property.Name + " won't apply. " + WithoutFinalPeriod(e.Message),
                            "Check target, placement, active, relationships, and dependsOn in the format reference. Correct invalid values outside Scene Patcher. Keep any content that needs a newer patcher",
                            property.Value,
                            modification: new ModificationEntry(property.Name, (JObject)property.Value)
                        )
                    );
                }
            }
            foreach (var entry in loaded.Entries)
                if (entry.Error is { } error)
                    loaded.diagnostics.Add(
                        ScenePatchFileDiagnostic.Create(
                            json,
                            entry.Source.Path,
                            WithoutFinalPeriod(error),
                            entry.Section.Expected + ". Keep any content that needs a newer patcher",
                            entry.Source,
                            modification: entry.Source is JProperty { Value: var content }
                                ? new ModificationEntry(entry.Name, content, entry.Section)
                                : null
                        )
                    );
            return loaded;
        }
        catch (Exception e)
            when (e is JsonException
                || e is ArgumentException
                || e is InvalidOperationException
                || e is OverflowException
            )
        {
            return Protected(
                json,
                "The patcher couldn't check this scene patch file",
                "",
                ShapeExpected,
                technicalDetail: e.Message
            );
        }
    }

    public static string? FormatProblem(string json) => DeclaredVersion(json)?.Problem;

    sealed class Declaration
    {
        internal string? Problem;
        internal int Line;
    }

    static Declaration? DeclaredVersion(string json)
    {
        if (json == null)
            return null;
        var found = new List<Declaration>();
        var values = new List<string?>();
        try
        {
            using (
                var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None }
            )
            {
                bool Next()
                {
                    while (reader.Read())
                        if (reader.TokenType != JsonToken.Comment)
                            return true;
                    return false;
                }
                if (!Next() || reader.TokenType != JsonToken.StartObject)
                    return null;
                while (Next() && reader.TokenType == JsonToken.PropertyName)
                {
                    var name = (string?)reader.Value;
                    var line = reader.LineNumber;
                    if (!Next())
                        return null;
                    if (name == "formatVersion")
                    {
                        found.Add(new Declaration { Line = line });
                        var literal =
                            reader.TokenType == JsonToken.Integer
                                ? SourceLiteral(json, reader.LineNumber, reader.LinePosition)
                                : null;
                        values.Add(literal != null && JsonInteger.IsMatch(literal) ? literal : null);
                    }
                    reader.Skip();
                }
            }
        }
        catch (Exception e)
            when (e is JsonException
                || e is ArgumentException
                || e is InvalidOperationException
                || e is OverflowException
                || e is FormatException
            )
        {
            var declared = values.FindIndex(v => v != "1");
            if (declared < 0)
                return null;
            return Describe(found[declared], values[declared]);
        }
        if (found.Count == 0)
            return new Declaration
            {
                Problem =
                    "The scene patch file is missing formatVersion, so the patcher doesn't read any of its content",
            };
        var other = values.FindIndex(v => v != "1");
        return other < 0 ? new Declaration() : Describe(found[other], values[other]);
    }

    static readonly System.Text.RegularExpressions.Regex JsonInteger = new System.Text.RegularExpressions.Regex(
        "^-?(0|[1-9][0-9]*)$"
    );

    static string? SourceLiteral(string json, int line, int position)
    {
        var start = 0;
        for (int i = 0, current = 1; current < line && i < json.Length; i++)
        {
            if (json[i] == '\r' && i + 1 < json.Length && json[i + 1] == '\n')
                i++;
            if (json[i] == '\n' || json[i] == '\r')
            {
                current++;
                start = i + 1;
            }
        }
        var end = Math.Min(json.Length, start + position) - 1;
        bool Part(char c) => Char.IsLetterOrDigit(c) || c == '+' || c == '-' || c == '.';
        while (end >= start && !Part(json[end]))
            end--;
        var first = end;
        while (first > start && Part(json[first - 1]))
            first--;
        return end < first ? null : json.Substring(first, end - first + 1);
    }

    internal static string WithoutFinalPeriod(string? message)
    {
        var text = (message ?? "").Trim();
        while (text.EndsWith(".", StringComparison.Ordinal))
            text = text.Substring(0, text.Length - 1).TrimEnd();
        return text;
    }

    static Declaration Describe(Declaration version, string? value)
    {
        if (
            value is { } digits
            && digits.All(c => c >= '0' && c <= '9')
            && (digits.Length > 1 || digits[0] - '0' > CurrentFormat)
        )
            version.Problem =
                "This scene patch file uses a newer format version ("
                + value
                + "). This patcher reads format version "
                + CurrentFormat
                + ", so it doesn't apply any of the file's content";
        else
            version.Problem =
                "Unrecognized format version. The formatVersion must be the number "
                + CurrentFormat
                + ". The patcher didn't read the rest of the file";
        return version;
    }

    public static bool SameContent(string? first, string? second)
    {
        if (first == null || second == null)
            return first == null && second == null;
        if (String.Equals(first, second, StringComparison.Ordinal))
            return true;
        try
        {
            return PreservingJson.SameContent(PreservingJson.Parse(first).Root, PreservingJson.Parse(second).Root);
        }
        catch (Exception e)
            when (e is JsonException
                || e is ArgumentException
                || e is InvalidOperationException
                || e is OverflowException
            )
        {
            return false;
        }
    }

    internal static ScenePatchFile Create(string mapId)
    {
        var modifications = new JObject();
        var root = new JObject
        {
            ["formatVersion"] = CurrentFormat,
            ["sourceMap"] = new JObject { ["mapId"] = mapId },
            ["modifications"] = modifications,
        };
        return new ScenePatchFile(PreservingJson.Of(root), root, mapId, modifications, root.ToString(Formatting.None))
        {
            edited = true,
        };
    }

    internal ScenePatchFile Copy() =>
        (
            Load(Serialize()) as ScenePatchFile
            ?? throw new InvalidOperationException("The canonical text of the scene patch file couldn't be read again")
        ).ShownAs(this);

    internal IEnumerable<JObject> Items
    {
        get { return Modifications.PropertyValues().OfType<JObject>(); }
    }

    internal IEnumerable<ObjectVariants> Hidden => variants.Values.Where(held => held.Shown == null);

    internal IEnumerable<ObjectVariants> Objects =>
        Modifications.Properties().Select(property => property.Name).Concat(Hidden.Select(held => held.Key)).Select(Of);

    internal IEnumerable<(string Key, JObject Item)> Variants =>
        Objects.SelectMany(held => held.Values.Select(item => (held.Key, item)));

    internal bool NamesModFeatures =>
        Objects.Any(held => held.NamesModFeatures) || Entries.Any(entry => entry.NamesModFeatures);

    internal ObjectVariants Of(string key) =>
        variants.TryGetValue(key, out var held) ? held : ObjectVariants.Of(key, Modifications[key] as JObject);

    void ReadVariants()
    {
        variants.Clear();
        Modifications = Stored;
        foreach (var held in ObjectVariants.In(Stored).ToArray())
        {
            variants[held.Key] = held;
            if (held.StoredAsShown)
                continue;
            ShowApart();
            foreach (var key in held.StoredKeys)
                Put(Modifications, key, null);
            Put(Modifications, held.Key, held.Shown);
        }
    }

    void ShowApart()
    {
        if (ReferenceEquals(Modifications, Stored))
            Modifications = PreservingJson.Copy(Stored);
    }

    internal ScenePatchFile ShownAs(ScenePatchFile other)
    {
        foreach (var held in variants.Values.ToArray())
            if (other.variants.TryGetValue(held.Key, out var known))
                Hold(held.ShowingAs(known));
        foreach (var chosen in other.chosenLinks)
            ChooseLink(chosen.Key, chosen.Value);
        return this;
    }

    internal void Hold(ObjectVariants next)
    {
        var before = Of(next.Key);
        next = next.Keyed(key => Stored[key] != null && !before.StoredKeys.Contains(key));
        if (ReferenceEquals(before, next))
            return;
        var shown = ReferenceEquals(Modifications[next.Key], next.Shown);
        var changed = false;
        if (ReferenceEquals(Modifications, Stored) && next.StoredAsShown && before.StoredAsShown)
            changed = !shown;
        else
        {
            ShowApart();
            foreach (var key in before.StoredKeys.Except(next.StoredKeys, StringComparer.Ordinal).ToArray())
            {
                Put(Stored, key, null);
                changed = true;
            }
            foreach (var (key, value) in next.StoredKeys.Zip(next.Values, (key, value) => (key, value)))
                if (Stored[key] is not { } stored || !PreservingJson.SameModification(stored, value))
                {
                    Put(Stored, key, value.Parent == null ? PreservingJson.Copy(value) : value);
                    changed = true;
                }
        }
        if (!shown)
            Put(Modifications, next.Key, next.Shown);
        if (next.NamesModFeatures || !next.StoredAsShown)
            variants[next.Key] = next;
        else
            variants.Remove(next.Key);
        if (changed)
            Edited();
        else
            Version++;
    }

    internal void ReplaceStored(IEnumerable<(string Key, JObject? Value)> changes)
    {
        var any = false;
        foreach (var (key, value) in changes.ToArray())
        {
            Put(Stored, key, value);
            any = true;
        }
        if (!any)
            return;
        ReadVariants();
        Edited();
    }

    internal IReadOnlyList<SectionEntry> Entries =>
        entries ??= PatchEngine
            .ParseEntries(Root)
            .Select(entry => chosenLinks.TryGetValue(entry.Key, out var chosen) ? entry.Showing(chosen) : entry)
            .ToArray();

    internal void ChooseLink(string entry, IReadOnlyList<ModFeature> chosen)
    {
        chosenLinks[entry] = chosen;
        entries = null;
        Version++;
    }

    internal static JObject EntriesIn(JToken? root, EntrySection section) =>
        (root as JObject)?[section.Name] as JObject ?? new JObject();

    internal static int EntryCount(JToken? root) => EntrySection.All.Sum(section => EntriesIn(root, section).Count);

    internal JToken? Entry(EntrySection section, string name) => EntriesIn(Root, section)[name];

    internal static string Key(JObject item) =>
        KeyOrNull(item) ?? throw new InvalidOperationException("The modification isn't in the scene patch file");

    internal static string? KeyOrNull(JObject item) => (item.Parent as JProperty)?.Name;

    internal int Version { get; private set; }

    internal void Replace(string key, JObject? value)
    {
        if (String.IsNullOrWhiteSpace(key))
            throw new InvalidOperationException("Give the modification an ID");
        Hold(Of(key).Edited(value));
    }

    internal void Rewrite(string key, JObject value) => Hold(Of(key).Rewritten(value));

    internal void RequireReadable(EntrySection section)
    {
        if (Root[section.Name] is not (null or JObject))
            throw new InvalidOperationException(section.Unreadable + " Fix it outside Scene Patcher.");
    }

    internal void ReplaceEntry(EntrySection section, string name, JToken? value)
    {
        RequireReadable(section);
        var held = EntriesIn(Root, section);
        Put(held, name, value);
        if (held.Count == 0)
            Root.Remove(section.Name);
        else if (held.Parent == null)
            Root.Add(section.Name, held);
        Edited();
    }

    static void Put(JObject held, string key, JToken? value)
    {
        if (value?.Parent != null)
            value = PreservingJson.Copy(value);
        var property = held.Property(key);
        if (property == null)
        {
            if (value != null)
                held.Add(key, value);
        }
        else if (value == null)
        {
            property.Remove();
            property.Value = JValue.CreateNull();
        }
        else
            property.Value = value;
    }

    void Edited()
    {
        edited = true;
        serialized = null;
        entries = null;
        Version++;
    }

    internal string Serialize()
    {
        return serialized ?? (serialized = source.WriteCanonical());
    }

    public string Write() => edited ? Serialize() : original;
}

internal static class VersionRequirement
{
    public const string Delivery = "0.5.0";

    public static string? For(TargetIdentity? target, string? structure, string? component, string version) =>
        target != null
        && (
            target.Structure == structure
            || (component != null && target.Structure == null && target.Component == component)
        )
            ? version
            : null;
}
