// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using AssetPack.Common;
using AssetPack.Runtime;
using Game;
using Model.Database;
using Model.Definition.Data;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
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
        return new ModStorage(
            root,
            null,
            text => Written?.Invoke(text),
            infoWritten: info => UpdateGameDependencies(root, info)
        );
    }

    static void UpdateGameDependencies(string root, string text)
    {
        var info = PackAt(root)?.Info;
        if (info == null)
            throw new InvalidOperationException("The game has no details of the edited mod");
        info.Dependencies ??= new AssetPackDependencies();
        info.Dependencies.Required = DependencyMetadata
            .RequiredEntries(JObject.Parse(text))
            .Select(entry => entry.Text)
            .ToList();
    }

    static readonly bool findsPropMods =
        MemberCheck.Method<AssetPackManager>(
            "TryGetStoreForDefinition",
            typeof(bool),
            typeof(string),
            typeof(AssetPackRuntimeStore).MakeByRefType()
        )
        && MemberCheck.Property<AssetPackRuntimeStore>("Domain", typeof(string))
        && MemberCheck.Property<AssetPackInfo>("Version", typeof(string));

    internal static (string Id, string Version)? ModOfProp(string definition) =>
        findsPropMods ? ReadModOfProp(definition) : null;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static (string Id, string Version)? ReadModOfProp(string definition)
    {
        if (
            String.IsNullOrEmpty(definition)
            || AssetPackManager.Shared is not { } manager
            || !manager.TryGetStoreForDefinition(definition, out var store)
            || store.Domain == "rr"
        )
            return null;
        var root = Path.GetFullPath(store.BasePath);
        return !String.Equals(root, ActiveRoot(), StringComparison.OrdinalIgnoreCase) && PackAt(root) is { } pack
            ? (store.Identifier, pack.Info.Version ?? "")
            : null;
    }

    static AssetPackManager.PackEntry? PackAt(string root) =>
        AssetPackManager.Shared?.OrderedPacks?.FirstOrDefault(pack =>
            String.Equals(Path.GetFullPath(pack.Store.BasePath), root, StringComparison.OrdinalIgnoreCase)
        );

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

    internal static string EditedModId() => EditedPack().Store.Identifier;

    internal static AssetPackManager.PackEntry EditedPack()
    {
        if (ActiveRoot() is { } root && PackAt(root) is { } pack)
            return pack;
        throw new InvalidOperationException("The patcher couldn't identify which mod owns the selected map definition");
    }

    enum EditorSelection
    {
        EditedMod,
        EditedAndUnderlyingMods,
        LoadedMods,
    }

    internal static Func<string, IEnumerable<string>> Requirements() =>
        LoadedMod.Requirements(
            () =>
                AssetPackManager.Shared?.OrderedPacks ?? throw new InvalidOperationException("Load order unavailable"),
            entry => entry.Store.Identifier,
            entry => entry.Info?.Dependencies?.Required
        );

    internal static IReadOnlyList<LoadedMod> Discover() => Discover(EditorSelection.EditedAndUnderlyingMods);

    internal static IReadOnlyList<LoadedMod> DiscoverEditedMod() => Discover(EditorSelection.EditedMod);

    internal static IReadOnlyList<LoadedMod> DiscoverMarkerClaimSources() => Discover(EditorSelection.LoadedMods);

    static HashSet<string> LayerRoots(AssetPackManager manager)
    {
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in MapIds().Skip(1))
            if (manager.GetPackBasePathForDefinition(id) is { } root)
                roots.Add(Path.GetFullPath(root));
        return roots;
    }

    static List<LoadedMod> Discover(EditorSelection selection)
    {
        var manager = AssetPackManager.Shared ?? throw new InvalidOperationException("Load order unavailable");
        var mods = manager.OrderedPacks ?? throw new InvalidOperationException("Load order unavailable");
        string? editedModRoot = null;
        var layerRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (IsMapEditor)
        {
            var packRoot = manager.GetPackBasePathForDefinition(ActiveMapDefinition.Identifier);
            if (packRoot == null)
                throw new InvalidOperationException(
                    "The patcher couldn't identify which mod owns the selected map definition"
                );
            editedModRoot = Path.GetFullPath(packRoot);
            layerRoots = LayerRoots(manager);
        }
        var found = new List<LoadedMod>();
        var position = 0;
        foreach (var entry in mods)
        {
            position++;
            string? identifier = null;
            bool editTarget = false,
                underlying = false;
            try
            {
                var store = entry.Store;
                identifier = store.Identifier;
                var root = Path.GetFullPath(store.BasePath);
                editTarget =
                    editedModRoot != null && String.Equals(root, editedModRoot, StringComparison.OrdinalIgnoreCase);
                underlying = !editTarget && layerRoots.Contains(root);
                if (
                    editedModRoot != null
                    && !editTarget
                    && (
                        selection == EditorSelection.EditedMod
                        || selection == EditorSelection.EditedAndUnderlyingMods && !underlying
                    )
                )
                    continue;
                var path = Path.Combine(root, "Data", "scene-patches.json");
                if (!File.Exists(path))
                    continue;
                if (String.IsNullOrWhiteSpace(identifier))
                    throw new InvalidOperationException("Mod identifier unavailable");
                string? info = null;
                string json;
                try
                {
                    json = ReadUtf8(path);
                    try
                    {
                        info = ReadUtf8(Path.Combine(root, "Info.json"));
                    }
                    catch (Exception e) when (editTarget)
                    {
                        PatcherLog.Debug(() => "Reading the edited mod's Info.json: " + PatcherLog.Reason(e));
                    }
                }
                catch (Exception e)
                {
                    found.Add(
                        new LoadedMod(
                            new PatchSource(identifier, identifier, null, underlying: underlying),
                            null,
                            null,
                            editTarget,
                            "Couldn't read the scene patch file or its mod's Info.json: " + e.GetType().Name
                        )
                    );
                    continue;
                }
                var mod = LoadedMod.Read(identifier, info, json, editTarget, underlying);
                found.Add(selection == EditorSelection.LoadedMods ? mod : mod.Following(() => PackSettings.On(entry)));
            }
            catch (Exception e)
            {
                found.Add(
                    new LoadedMod(
                        new PatchSource(
                            identifier ?? "loaded mod " + position,
                            identifier ?? "loaded mod " + position,
                            null,
                            underlying: underlying
                        ),
                        null,
                        null,
                        editTarget,
                        "Cannot inspect loaded mod: " + PatcherLog.Reason(e, useBaseException: true)
                    )
                );
            }
        }
        return found;
    }
}
