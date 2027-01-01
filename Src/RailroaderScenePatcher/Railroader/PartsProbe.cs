// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.IO;
using Newtonsoft.Json.Linq;

namespace RailroaderScenePatcher.Railroader;

// Throwaway prototype for issue 304: keeps the entries of a scene patch file whose optional part is on.
internal static class PartsProbe
{
    internal static string Apply(string root, string json)
    {
        var path = Path.Combine(root, "Data", "parts-probe.json");
        if (ModScenePatchFiles.IsMapEditor || !File.Exists(path))
            return json;
        try
        {
            var config = JObject.Parse(File.ReadAllText(path));
            var file = JObject.Parse(json);
            var entries = (JObject)file["modifications"]!;
            foreach (var simple in ((JObject)config["simple"]!).Properties())
                if (!On((string)simple.Value!))
                    entries.Remove(simple.Name);
            var pair = (JObject)config["instance"]!;
            var original = (string)pair["original"]!;
            var copy = (string)pair["copy"]!;
            bool first = On((string)pair["originalKey"]!),
                second = On((string)pair["copyKey"]!);
            if (!first && second)
                entries[original]!["placement"] = entries[copy]!["placement"]!.DeepClone();
            if (!first && !second)
                entries.Remove(original);
            if (!(first && second))
                entries.Remove(copy);
            var kept = String.Empty;
            foreach (var entry in entries.Properties())
                kept += entry.Name + " ";
            UnityEngine.Debug.Log("[SP304] parts: original on=" + first + " copy on=" + second + " kept: " + kept);
            return file.ToString();
        }
        catch (Exception e)
        {
            UnityEngine.Debug.Log("[SP304] parts failed: " + e);
            return json;
        }
    }

    static bool On(string key) => SettingsProbe.Current(key) == "Bool true";
}
