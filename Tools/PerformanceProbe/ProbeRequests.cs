// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace PerformanceProbe;

internal enum ProbeState
{
    [EnumMember(Value = "idle")]
    Idle,

    [EnumMember(Value = "recording")]
    Recording,

    [EnumMember(Value = "disabled")]
    Disabled,
}

internal enum Outcome
{
    Complete,
    Incomplete,
}

internal static class Outcomes
{
    internal static string Text(this Outcome outcome) => outcome == Outcome.Complete ? "complete" : "incomplete";

    internal static Outcome When(bool complete) => complete ? Outcome.Complete : Outcome.Incomplete;
}

internal enum PhaseRule
{
    None,
    Converted,
    Text,
}

internal sealed class RequestKind
{
    internal RequestKind(
        string prefix,
        string noun,
        string fields,
        string? stopFields = null,
        PhaseRule phase = PhaseRule.None
    )
    {
        Prefix = prefix;
        Noun = noun;
        Fields = Sorted(fields);
        StopFields = stopFields == null ? null : Sorted(stopFields);
        Phase = phase;
    }

    internal string Prefix { get; }
    internal string Noun { get; }
    internal IReadOnlyList<string> Fields { get; }
    internal IReadOnlyList<string>? StopFields { get; }
    internal PhaseRule Phase { get; }

    internal string PathOf(string folder, string id, string suffix) => Path.Combine(folder, Prefix + "-" + id + suffix);

    internal string ResultPath(string folder, string id) => PathOf(folder, id, ".result.json");

    internal bool PhaseValid(JObject q) =>
        Phase switch
        {
            PhaseRule.Converted => ProbeFiles.PhasePattern.IsMatch((string?)q["phase"] ?? ""),
            PhaseRule.Text => q["phase"] is { Type: JTokenType.String } phase
                && ProbeFiles.PhasePattern.IsMatch((string?)phase ?? ""),
            _ => true,
        };

    static string[] Sorted(string fields) => [.. fields.Split(' ').OrderBy(x => x, StringComparer.Ordinal)];
}

internal readonly struct ProbeRequest
{
    internal ProbeRequest(string id, JObject body, bool stop)
    {
        Id = id;
        Body = body;
        Stop = stop;
    }

    internal string Id { get; }
    internal JObject Body { get; }
    internal bool Stop { get; }
}

internal static class ProbeFiles
{
    static readonly Regex IdPattern = new("\\A[a-f0-9]{32}\\z");
    static readonly Regex IssuedPattern = new(@"\A\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d{1,7})?Z\z");
    internal static readonly Regex PhasePattern = new("\\A[a-z0-9][a-z0-9-]{0,79}\\z");

    internal static JObject Read(string path) =>
        JObject.Parse(
            File.ReadAllText(path),
            new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error }
        );

    internal static JObject ReadRequest(string path)
    {
        using var text = File.OpenText(path);
        using var reader = new JsonTextReader(text) { DateParseHandling = DateParseHandling.None };
        var value = JObject.Load(
            reader,
            new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error }
        );
        while (reader.Read())
            if (reader.TokenType != JsonToken.Comment)
                throw new InvalidDataException("trailing request content");
        return value;
    }

    internal static void WriteNew(string path, JObject obj)
    {
        if (File.Exists(path))
            throw new IOException("file already exists: " + path);
        var tmp = path + ".tmp";
        using (var file = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var writer = new StreamWriter(file, new UTF8Encoding(false)))
        {
            writer.Write(obj.ToString(Formatting.None));
        }
        File.Move(tmp, path);
    }

    internal static string? ValidId(string? id) => id != null && IdPattern.IsMatch(id) ? id : null;

    internal static bool Issued(JObject q, out DateTimeOffset issued)
    {
        issued = default;
        return q["issuedUtc"] is { Type: JTokenType.String } token
            && (string?)token is { } text
            && IssuedPattern.IsMatch(text)
            && DateTimeOffset.TryParseExact(
                text,
                "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'",
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out issued
            );
    }

    internal static JToken Required(JObject q, string name) =>
        q[name] ?? throw new InvalidDataException("request field " + name + " is missing");

    internal static string? OptionalString(JObject q, string name, int max)
    {
        var token = q[name];
        if (token == null || token.Type == JTokenType.Null)
            return null;
        if (token.Type != JTokenType.String || (string?)token is not { Length: > 0 } text || text.Length > max)
            throw new InvalidDataException(
                name + " must be null or a non-empty string of at most " + max + " characters"
            );
        return text;
    }

    internal static string Now() => DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
}
