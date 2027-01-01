// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;

namespace RailroaderScenePatcher.Core.Runtime;

public static class EditorToolsFormat
{
    const string Prefix = "seado.rr-world-setup/";
    const string KnownVersion = "1";
    const string ScenePrefix = "scene:";
    const double RotationTolerance = 0.005;

    static readonly (EditorToolsKind Kind, string Name)[] Names =
    {
        (EditorToolsKind.Sign, Prefix + "signs-v"),
        (EditorToolsKind.Structure, Prefix + "structures-v"),
        (EditorToolsKind.LightPole, Prefix + "lights-v"),
        (EditorToolsKind.Removed, "rex.rrtools/removed-scenery-v"),
    };

    public static string KeyOf(EditorToolsKind kind) => Names.First(known => known.Kind == kind).Name + KnownVersion;

    public static bool Holds(string key) => Parse(key) != null;

    public static bool HoldsRemovals(string key) => Parse(key)?.Kind == EditorToolsKind.Removed;

    public static Dictionary<EditorToolsKind, EditorToolsSection> Read(
        IEnumerable<KeyValuePair<string, JToken>> stored,
        Func<EditorToolsKind, bool> readable,
        bool composed = false
    )
    {
        var sections = new Dictionary<EditorToolsKind, EditorToolsSection>();
        foreach (var item in stored)
        {
            if (Parse(item.Key) is not { } found)
                continue;
            if (found.Version != KnownVersion || !readable(found.Kind))
                sections[found.Kind] = new EditorToolsSection(null, false);
            else if (!sections.ContainsKey(found.Kind))
                sections.Add(
                    found.Kind,
                    found.Kind == EditorToolsKind.Removed
                        ? RemovedIn(item.Value, composed)
                        : SectionOf(found.Kind, item.Value)
                );
        }
        return sections;
    }

    public static IEnumerable<string> RemovalIds(Func<EditorToolsKind, string?> idOf)
    {
        if (idOf(EditorToolsKind.Sign) is { } sign)
            yield return "sign:" + sign;
        if (idOf(EditorToolsKind.LightPole) is { } pole)
            yield return "pole:" + pole;
        if (idOf(EditorToolsKind.Structure) is not { } structure)
            yield break;
        yield return "structure:" + structure;
        if (structure.StartsWith(ScenePrefix, StringComparison.Ordinal))
            yield return "decor:" + structure.Substring(ScenePrefix.Length);
    }

    public static JToken Without(EditorToolsKind kind, JToken section, string id)
    {
        var rest = section.DeepClone();
        if (kind == EditorToolsKind.Removed)
        {
            if (rest["items"] is not JObject items || !items.Remove(id))
                throw new InvalidOperationException("The removal isn't in the edited map");
            return rest;
        }
        var removed = (rest["Edits"]?.Children<JObject>() ?? Enumerable.Empty<JObject>())
            .Where(edit => (string?)edit["Id"] == id)
            .ToArray();
        if (removed.Length != 1)
            throw new InvalidOperationException("The edit isn't in the edited mod");
        removed[0].Remove();
        return rest;
    }

    static (EditorToolsKind Kind, string Version)? Parse(string key)
    {
        foreach (var (kind, name) in Names)
            if (key.StartsWith(name, StringComparison.Ordinal))
                return (kind, key.Substring(name.Length));
        return null;
    }

    static bool? IsKnown(JToken? version) =>
        version == null ? null : version.Type == JTokenType.Integer && (long)version == 1;

    static EditorToolsSection RemovedIn(JToken content, bool composed)
    {
        if (content.Type == JTokenType.Null)
            return new EditorToolsSection(null, true, EditorToolsRemovals.None);
        var names = new Dictionary<string, string?>(StringComparer.Ordinal);
        if (
            content is not JObject section
            || (section["items"] ?? (composed ? null : new JObject())) is not JObject items
        )
            return new EditorToolsSection(null, false);
        foreach (var item in items.Properties())
        {
            var name = (item.Value as JObject)?["name"];
            if (item.Value.Type != JTokenType.Null && name?.Type != JTokenType.String)
                return new EditorToolsSection(null, false);
            names.Add(item.Name, (string?)name);
        }
        return new EditorToolsSection(null, IsKnown(section["version"]), new EditorToolsRemovals(names, composed));
    }

    static EditorToolsSection SectionOf(EditorToolsKind kind, JToken content)
    {
        if (content.Type == JTokenType.Null)
            return new EditorToolsSection(Array.Empty<EditorToolsEntry>(), true);
        if (content is not JObject section)
            return new EditorToolsSection(null, false);
        var supported = IsKnown(section["Version"]);
        if (section["Edits"] is not { } edits)
            return new EditorToolsSection(null, supported);
        try
        {
            var entries = edits
                .Children<JObject>()
                .Where(edit => kind != EditorToolsKind.LightPole || (bool?)edit["Added"] != true)
                .Select(edit => EntryOf(kind, edit))
                .ToArray();
            if (entries.Select(entry => entry.Id).Distinct(StringComparer.Ordinal).Count() != entries.Length)
                supported = false;
            return new EditorToolsSection(entries, supported);
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or FormatException)
        {
            return new EditorToolsSection(null, false);
        }
    }

    static EditorToolsEntry EntryOf(EditorToolsKind kind, JObject edit)
    {
        double Number(string name) => edit[name] is { } value ? (float)value : 0;
        var position = new[] { Number("X"), Number("Y"), Number("Z") };
        var half = Number("Yaw") * Math.PI / 360;
        var rotation =
            kind == EditorToolsKind.LightPole
                ? new[] { 0, Math.Sin(half), 0, Math.Cos(half) }
                : new[] { Number("Qx"), Number("Qy"), Number("Qz"), Number("Qw") };
        PatchEngine.CheckPlacement(position, rotation);
        if (Math.Abs(QuaternionMath.Length(rotation) - 1) > RotationTolerance)
            throw new InvalidOperationException("An edit's rotation isn't a unit quaternion");
        return new EditorToolsEntry(
            (string?)edit["Id"] ?? throw new InvalidOperationException("An edit has no ID"),
            new Placement(position, QuaternionMath.Normalize(rotation)),
            kind == EditorToolsKind.LightPole ? (bool?)edit["Hidden"] != true : null
        );
    }
}
