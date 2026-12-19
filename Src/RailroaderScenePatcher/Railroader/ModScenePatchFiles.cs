// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Game;
using Model.Database;
using Model.Definition.Data;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Railroader;

internal static class ModScenePatchFiles
{
    internal const string PatcherId = LoadedMod.PatcherId;
    internal static Action<string?>? Written;

    internal static string ReadUtf8(string path) => ModStorage.Decode(File.ReadAllBytes(path));

    internal static ModStorage ActiveStorage()
    {
        var root = ActiveRoot();
        if (root == null || !Directory.Exists(root))
            throw new InvalidOperationException("The patcher couldn't find a writable folder for the edited mod");
        return new ModStorage(root, null, text => Written?.Invoke(text));
    }

    internal static string[] MapIds()
    {
        var id = ActiveMapDefinition.Identifier;
        if (String.IsNullOrEmpty(id))
            throw new InvalidOperationException("No map definition is loaded");
        var layers = ActiveMapDefinition.MapLayerIdentifiers;
        if (layers == null)
            throw new InvalidOperationException("The patcher couldn't read the loaded map's layers");
        return new[] { id }.Concat(layers).Distinct(StringComparer.Ordinal).ToArray();
    }

    internal static string[] MapPatchIds()
    {
        try
        {
            return ReadMapPatchIds();
        }
        catch (Exception e)
        {
            if (!mapPatchFallbackLogged)
            {
                mapPatchFallbackLogged = true;
                PatcherLog.Debug(
                    "The patcher couldn't identify map patches in the loaded map: "
                        + PatcherLog.Reason(e, useBaseException: true)
                );
            }
            return Array.Empty<string>();
        }
    }

    static bool mapPatchFallbackLogged;

    static string[] ReadMapPatchIds()
    {
        var found = new List<string>();
        var current = ActiveMapDefinition.Current;
        if (current != null && current.Definition != null && current.Definition.Role == MapRole.Patch)
            found.Add(current.Identifier);
        var provider = AssetPackManager.Shared;
        if (provider != null)
        {
            foreach (var id in MapIds().Skip(1))
            {
                try
                {
                    var definition = provider.DefinitionForIdentifier<MapDefinition>(id, out _);
                    if (definition != null && definition.Role == MapRole.Patch)
                        found.Add(id);
                }
                catch { }
            }
        }
        return found.Distinct(StringComparer.Ordinal).ToArray();
    }

    internal static bool IsMapEditor => ActiveMapDefinition.IsEditTarget;

    internal static string? ActiveRoot()
    {
        var manager = AssetPackManager.Shared
            ?? throw new InvalidOperationException("Native receiver unavailable for GetPackBasePathForDefinition");
        var root = manager.GetPackBasePathForDefinition(ActiveMapDefinition.Identifier);
        return root == null ? null : Path.GetFullPath(root);
    }

    internal static string EditedModId()
    {
        var root = ActiveRoot();
        var manager = AssetPackManager.Shared;
        if (root != null && manager?.OrderedPacks != null)
            foreach (var entry in manager.OrderedPacks)
            {
                var store = entry.Store;
                if (String.Equals(Path.GetFullPath(store.BasePath), root, StringComparison.OrdinalIgnoreCase))
                    return store.Identifier;
            }
        throw new InvalidOperationException("The patcher couldn't identify which mod owns the selected map definition");
    }

    internal static IReadOnlyList<LoadedMod> Discover() => Discover(onlyEditedMod: true);

    internal static IReadOnlyList<LoadedMod> DiscoverMarkerClaimSources() => Discover(onlyEditedMod: false);

    static List<LoadedMod> Discover(bool onlyEditedMod)
    {
        var manager = AssetPackManager.Shared ?? throw new InvalidOperationException("Load order unavailable");
        var mods = manager.OrderedPacks ?? throw new InvalidOperationException("Load order unavailable");
        string? editedModRoot = null;
        if (IsMapEditor)
        {
            var packRoot = manager.GetPackBasePathForDefinition(ActiveMapDefinition.Identifier);
            if (packRoot == null)
                throw new InvalidOperationException(
                    "The patcher couldn't identify which mod owns the selected map definition"
                );
            editedModRoot = Path.GetFullPath(packRoot);
        }
        var found = new List<LoadedMod>();
        var position = 0;
        foreach (var entry in mods)
        {
            position++;
            string? identifier = null;
            try
            {
                var store = entry.Store;
                identifier = store.Identifier;
                var root = Path.GetFullPath(store.BasePath);
                var editTarget =
                    editedModRoot != null && String.Equals(root, editedModRoot, StringComparison.OrdinalIgnoreCase);
                if (onlyEditedMod && editedModRoot != null && !editTarget)
                    continue;
                var path = Path.Combine(root, "Data", "scene-patches.json");
                if (!File.Exists(path))
                    continue;
                if (String.IsNullOrWhiteSpace(identifier))
                    throw new InvalidOperationException("Mod identifier unavailable");
                string info,
                    json;
                try
                {
                    info = ReadUtf8(Path.Combine(root, "Info.json"));
                    json = ReadUtf8(path);
                }
                catch (Exception e)
                {
                    found.Add(
                        new LoadedMod(
                            new PatchSource(identifier, identifier, null),
                            null,
                            null,
                            editTarget,
                            "Couldn't read the scene patch file or its mod's Info.json: " + e.GetType().Name
                        )
                    );
                    continue;
                }
                found.Add(LoadedMod.Read(identifier, info, json, editTarget));
            }
            catch (Exception e)
            {
                found.Add(
                    new LoadedMod(
                        new PatchSource(
                            identifier ?? "loaded mod " + position,
                            identifier ?? "loaded mod " + position,
                            null
                        ),
                        null,
                        null,
                        editedModRoot != null,
                        "Cannot inspect loaded mod: " + PatcherLog.Reason(e, useBaseException: true)
                    )
                );
            }
        }
        return found;
    }
}
