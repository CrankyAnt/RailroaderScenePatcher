// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace RailroaderScenePatcher.Core.PatchFiles;

internal sealed class MapCondition(IReadOnlyList<ModFeature> features, bool wanted)
{
    static readonly string[] TrackPrefixes = { "seg:", "node:" };

    internal IReadOnlyList<ModFeature> Features => features;
    internal bool Wanted => wanted;

    internal bool Holds(ModFeaturesOn on) => features.Any(on.Contains) == wanted;

    internal static MapCondition Read(JObject when)
    {
        var setting = (string?)when["setting"] ?? throw new FormatException("a condition has no setting");
        foreach (var prefix in TrackPrefixes)
            if (setting.StartsWith(prefix, StringComparison.Ordinal))
                return new MapCondition(new[] { ModFeature.OfTrack(setting.Substring(prefix.Length)) }, true);
        return (when["oneOf"] ?? when["equals"]) switch
        {
            null or JValue { Value: bool } => new MapCondition(
                new[] { new ModFeature(setting) },
                when["equals"] is not JValue { Value: false }
            ),
            JArray options => new MapCondition(options.Select(option => Option(setting, option)).ToArray(), true),
            var option => new MapCondition(new[] { Option(setting, option) }, true),
        };
    }

    static ModFeature Option(string setting, JToken option) => new(setting, (string?)option ?? "");
}
