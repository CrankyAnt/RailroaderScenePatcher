// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace RailroaderScenePatcher.Core.PatchFiles;

internal abstract class MapCondition
{
    const string SegmentPrefix = "seg:",
        NodePrefix = "node:";

    internal sealed class TrackOnMap(string id) : MapCondition
    {
        internal string Id => id;

        internal override bool Holds(ModFeaturesOn on, Func<string, bool> isTrackOnMap) => isTrackOnMap(id);
    }

    internal sealed class AnyOn(IReadOnlyList<ModFeature> features, bool wanted) : MapCondition
    {
        internal IReadOnlyList<ModFeature> Features => features;

        internal override bool Holds(ModFeaturesOn on, Func<string, bool> isTrackOnMap) =>
            features.Any(on.Contains) == wanted;
    }

    internal abstract bool Holds(ModFeaturesOn on, Func<string, bool> isTrackOnMap);

    internal static MapCondition Read(JObject when)
    {
        var setting = (string?)when["setting"] ?? throw new FormatException("a condition has no setting");
        foreach (var prefix in new[] { SegmentPrefix, NodePrefix })
            if (setting.StartsWith(prefix, StringComparison.Ordinal))
                return new TrackOnMap(setting.Substring(prefix.Length));
        return (when["oneOf"] ?? when["equals"]) switch
        {
            null or JValue { Value: bool } => new AnyOn(
                new[] { new ModFeature(setting) },
                when["equals"] is not JValue { Value: false }
            ),
            JArray options => new AnyOn(options.Select(option => Option(setting, option)).ToArray(), true),
            var option => new AnyOn(new[] { Option(setting, option) }, true),
        };
    }

    static ModFeature Option(string setting, JToken option) => new(setting, (string?)option ?? "");
}
