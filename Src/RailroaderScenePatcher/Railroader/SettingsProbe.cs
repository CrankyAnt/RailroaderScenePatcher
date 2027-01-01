// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.IO;
using System.Linq;
using Game.Scripting;
using Game.Scripting.Modding;
using Model.Database;
using Newtonsoft.Json.Linq;
using Relay;
using Relay.Native;

namespace RailroaderScenePatcher.Railroader;

// Throwaway prototype for issue 304: reads the settings of the map mod through its own script scope.
internal static class SettingsProbe
{
    const string ModId = "crankyant/sp304-map-mod";

    internal static void Run(string when)
    {
        try
        {
            var manager = AssetPackManager.Shared;
            if (manager == null)
            {
                Log(when, "AssetPackManager.Shared is null");
                return;
            }
            var packs = manager.OrderedPacks?.ToList();
            if (packs == null)
            {
                Log(when, "OrderedPacks is null");
                return;
            }
            Log(
                when,
                "packs: "
                    + String.Join(", ", packs.Select(p => p.Store.Identifier).Where(i => !i.StartsWith("rr/", StringComparison.Ordinal)).ToArray())
            );
            var pack = packs.FirstOrDefault(p => p.Store.Identifier == ModId);
            if (pack == null)
            {
                Log(when, ModId + " is not in OrderedPacks");
                return;
            }
            var path = Path.Combine(pack.Store.BasePath, "ModSettings.json");
            var keys = JObject.Parse(File.ReadAllText(path))["settings"]!
                .Select(s => (string?)s["key"] ?? "")
                .Append("no_such_key");
            foreach (var key in keys)
                Log(when, key + " = " + Read(manager, pack, key));
        }
        catch (Exception e)
        {
            Log(when, "probe failed: " + e.GetType().FullName + ": " + e.Message);
        }
    }

    internal static string Current(string key)
    {
        var manager = AssetPackManager.Shared;
        var pack = manager?.OrderedPacks?.FirstOrDefault(p => p.Store.Identifier == ModId);
        return manager == null || pack == null ? "unavailable" : Read(manager, pack, key);
    }

    static string Read(AssetPackManager manager, AssetPackManager.PackEntry pack, string key)
    {
        try
        {
            string result = "(script returned nothing)";
            var probe = new NativeModule("probe").DefineFunction(
                "put",
                1,
                args =>
                {
                    result = args[0].Type + " " + args[0].ToString();
                    return Value.Null();
                }
            );
            var builder = ScriptInterpreterFactory.CreatePackScopedBuilder(
                pack.ScriptLoader,
                manager,
                pack.Store.Identifier,
                pack.Store.BasePath,
                ScriptCapabilityTier.DataOnly
            );
            builder.RegisterNamedModule(probe);
            var source = "import modsettings\nimport probe\nprobe.put(modsettings.read(\"" + key + "\"))\n";
            using var script = builder.BuildScriptInstance(source, pack.Store.Identifier + "/ScenePatcherProbe.rl");
            return result;
        }
        catch (Exception e)
        {
            return "EXCEPTION " + e.GetType().FullName + ": " + e.Message;
        }
    }

    static void Log(string when, string text) => UnityEngine.Debug.Log("[SP304] " + when + ": " + text);
}
