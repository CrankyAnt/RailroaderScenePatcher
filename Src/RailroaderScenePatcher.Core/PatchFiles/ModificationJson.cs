// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.PatchFiles;

internal static class ModificationJson
{
    internal static bool Empty(JObject value) =>
        value["placement"] == null
        && value[ModFeature.Member] == null
        && value["active"] == null
        && value["relationships"] == null
        && value[MilestoneLink.Member] == null
        && value["starterPlacement"] == null
        && value[ReplacementMarkerIds.Member] == null
        && value[CrossingPadScene.LengthMember] == null;

    internal static JObject UpdateDependencies(
        JObject value,
        IEnumerable<string>? add,
        IEnumerable<string>? remove = null
    )
    {
        var dependencies = value["dependsOn"] is JArray list ? StringItems(list).ToList() : new List<string>();
        var removeSet = remove == null ? null : new HashSet<string>(remove, StringComparer.Ordinal);
        var wanted = (removeSet == null ? dependencies : dependencies.Where(d => !removeSet.Contains(d)))
            .Concat(add ?? Enumerable.Empty<string>())
            .Distinct(StringComparer.Ordinal)
            .OrderBy(k => k, StringComparer.Ordinal)
            .ToList();
        if (wanted.SequenceEqual(dependencies.Distinct(StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal)))
            return value;
        var result = PreservingJson.Copy(value);
        result["dependsOn"] = new JArray(wanted.Cast<object>().ToArray());
        return result;
    }

    internal static IEnumerable<string> StringItems(JArray list) =>
        list.Where(d => d.Type == JTokenType.String).Select(d => (string?)d).OfType<string>();

    internal static JObject FixedJson(Placement placement) =>
        FixedJson(placement.Position, placement.Rotation, placement.SeparatePart);

    internal static JObject FixedJson(
        IReadOnlyList<double> position,
        IReadOnlyList<double> rotation,
        bool? separatePart = null
    )
    {
        var value = new JObject
        {
            ["mode"] = "fixed",
            ["position"] = new JArray(position.Cast<object>().ToArray()),
            ["rotation"] = new JArray(rotation.Cast<object>().ToArray()),
        };
        if (separatePart.HasValue)
            value[Placement.SeparatePartMember] = separatePart.Value;
        return value;
    }

    internal static JObject CircuitJson(CircuitCoverage coverage)
    {
        var value = new JObject();
        if (coverage.Kind == CircuitKind.Detached)
        {
            value["detach"] = true;
            return value;
        }
        var ranges = coverage.Ranges
            ?? throw new ArgumentException("A native circuit has no track ranges to write", nameof(coverage));
        for (var i = 0; i < 3; i++)
            value[CircuitCoverage.Roles[i]] = new JObject
            {
                ["from"] = LocationJson(ranges[i].From),
                ["to"] = LocationJson(ranges[i].To),
            };
        return value;
    }

    internal static JObject LocationJson(TrackLocation location) =>
        new JObject
        {
            ["segment"] = location.Segment,
            ["end"] = location.End,
            ["distance"] = location.Distance,
        };
}
