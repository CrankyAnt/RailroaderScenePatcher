// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Game.Scripting;
using Game.Scripting.Modding;
using Model.Database;
using Newtonsoft.Json;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using Relay;
using Relay.Exceptions;
using Relay.Native;
using Track;

namespace RailroaderScenePatcher.Railroader;

internal static class PackSettings
{
    const string FileName = "ModSettings.json",
        ScriptModule = "scenepatcher",
        ModSettingsMod = "sgtmoloch/mod-settings";

    internal static EditedModSettings Of(AssetPackManager.PackEntry pack)
    {
        ModFeatureCatalogue? catalogue;
        try
        {
            catalogue = CatalogueOf(pack) is { Features.Count: > 0 } settings ? WithComposition(settings, pack) : null;
        }
        catch (Exception e)
        {
            return EditedModSettings.Unreadable(
                PatcherLog.Reason(e, useBaseException: true),
                (e as SettingsFileFault)?.Message
            );
        }
        return catalogue != null
            ? EditedModSettings.Of(catalogue, On(pack).Problem, HasModSettings)
            : EditedModSettings.Absent;
    }

    internal static ModFeaturesOn On(AssetPackManager.PackEntry pack)
    {
        try
        {
            var catalogue = CatalogueOf(pack) ?? ModFeatureCatalogue.Empty;
            return catalogue.Features.Count == 0
                ? ModFeaturesOn.Of(catalogue.Features, IsTrackOnMap)
                : catalogue.On(ValuesOf(pack, catalogue), IsTrackOnMap);
        }
        catch (Exception e)
        {
            return ModFeaturesOn.Unreadable(PatcherLog.Reason(e, useBaseException: true));
        }
    }

    static ModFeatureCatalogue? CatalogueOf(AssetPackManager.PackEntry pack)
    {
        return TextOf(pack, FileName) is { } settings
            ? ModFeatureCatalogue.Read(settings, pack.Store.Identifier)
            : null;
    }

    static ModFeatureCatalogue WithComposition(ModFeatureCatalogue catalogue, AssetPackManager.PackEntry pack)
    {
        try
        {
            return TextOf(pack, DividedMap.CompositionFile) is { } composition
                ? catalogue.WithComposition(composition)
                : catalogue;
        }
        catch (Exception e)
        {
            PatcherLog.Warning(
                "Couldn't read the feature combinations and track conditions used by this mod's map: "
                    + (
                        e is JsonReaderException error
                            ? DividedMap.ErrorIn(DividedMap.CompositionFile, error)
                            : PatcherLog.Reason(e, useBaseException: true)
                    )
            );
            return catalogue;
        }
    }

    internal static bool IsTrackOnMap(string id) =>
        Graph.Shared is { } graph && (graph.GetSegment(id) != null || graph.GetNode(id) != null);

    internal static string? TextOf(AssetPackManager.PackEntry pack, string file)
    {
        var path = Path.Combine(pack.Store.BasePath, file);
        return File.Exists(path) ? ModScenePatchFiles.ReadUtf8(path) : null;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static Func<string, object?> ValuesOf(AssetPackManager.PackEntry pack, ModFeatureCatalogue catalogue)
    {
        var known = Ask(pack, "has", catalogue.Settings)
            .Where(setting => setting.Value is true)
            .Select(setting => setting.Key);
        var values = Ask(pack, "read", known.ToArray());
        return key => values.TryGetValue(key, out var value) ? value : null;
    }

    static bool HasModSettings =>
        AssetPackManager.Shared.OrderedPacks.Any(loaded => loaded.Store.Identifier == ModSettingsMod);

    static Dictionary<string, object?> Ask(
        AssetPackManager.PackEntry pack,
        string function,
        IEnumerable<string> settings
    )
    {
        var keys = settings.ToArray();
        var answers = new Dictionary<string, object?>(StringComparer.Ordinal);
        var module = new NativeModule(ScriptModule)
            .DefineFunction("key", 1, args => Value.String(keys[args[0].IntValue]))
            .DefineFunction("answer", 2, args =>
            {
                answers[keys[args[0].IntValue]] = args[1].Type switch
                {
                    Relay.ValueType.Bool => args[1].BoolValue,
                    Relay.ValueType.String => args[1].AsString(),
                    _ => null,
                };
                return Value.Null();
            });
        var builder = ScriptInterpreterFactory.CreatePackScopedBuilder(
            pack.ScriptLoader,
            AssetPackManager.Shared,
            pack.Store.Identifier,
            pack.Store.BasePath,
            ScriptCapabilityTier.DataOnly
        );
        builder.RegisterNamedModule(module);
        var source =
            $"import modsettings\nimport {ScriptModule}\n"
            + String.Concat(
                keys.Select(
                    (_, index) =>
                        $"{ScriptModule}.answer({index}, modsettings.{function}({ScriptModule}.key({index})))\n"
                )
            );
        try
        {
            using var script = builder.BuildScriptInstance(source, pack.Store.Identifier + "/ScenePatcherSettings.rl");
        }
        catch (ScriptException) when (!HasModSettings)
        {
            throw new InvalidOperationException("Railroader Mod Settings isn't installed or is turned off");
        }
        return answers;
    }
}
