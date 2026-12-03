// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System;
using Game;
using Model.Database;
using Model.Definition.Data;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Railroader {
    internal static class ModScenePatchFiles {
        internal const string PatcherId = LoadedMod.PatcherId;
        // Raised after the patcher wrote the edited mod's scene patch file, with the written text.
        internal static Action<string> Written;
        internal static string ReadUtf8(string path) => ModStorage.Decode(File.ReadAllBytes(path));
        // The storage of the edited mod, the only destination the patcher writes. Mods that supply a map layer or terrain tile set are never one.
        internal static ModStorage ActiveStorage() {
            var root = ActiveRoot();
            if (root == null || !Directory.Exists(root)) throw new InvalidOperationException("The edited mod has no known writable location");
            return new ModStorage(root, null, text => Written?.Invoke(text));
        }
        internal static string[] MapIds() {
            var id = ActiveMapDefinition.Identifier;
            if (String.IsNullOrEmpty(id)) throw new InvalidOperationException("No active map definition");
            var layers = ActiveMapDefinition.MapLayerIdentifiers;
            if (layers == null) throw new InvalidOperationException("Resolved map layers unavailable");
            return new[] { id }.Concat(layers).Distinct(StringComparer.Ordinal).ToArray();
        }
        // The map patches in the map context: map definitions whose role is Patch. Only the native map editor's context holds
        // them, the edited map patch and the map patches it builds on among its map layers; in a save none is there. When the
        // game's members cannot be read, no map patch is known and the map context check works as before 0.6.3.
        internal static string[] MapPatchIds() {
            try { return ReadMapPatchIds(); }
            catch (Exception e) {
                if (!mapPatchFallbackLogged) {
                    mapPatchFallbackLogged = true;
                    PatcherLog.Debug("Map patch identification in the loaded map failed: " + PatcherLog.Reason(e, useBaseException: true));
                }
                return new string[0];
            }
        }
        // Receives the one log line of the fallback above; the mod sets it to its log.
        static bool mapPatchFallbackLogged;
        static string[] ReadMapPatchIds() {
            var found = new List<string>();
            var current = ActiveMapDefinition.Current;
            if (current != null && current.Definition != null && current.Definition.Role == MapRole.Patch)
                found.Add(current.Identifier);
            var provider = AssetPackManager.Shared;
            if (provider != null) {
                foreach (var id in MapIds().Skip(1)) {
                    try {
                        var definition = provider.DefinitionForIdentifier<MapDefinition>(id, out _);
                        if (definition != null && definition.Role == MapRole.Patch) found.Add(id);
                    } catch { }
                }
            }
            return found.Distinct(StringComparer.Ordinal).ToArray();
        }
        internal static bool IsMapEditor => ActiveMapDefinition.IsEditTarget;
        internal static string ActiveRoot() {
            var manager = AssetPackManager.Shared ?? throw new InvalidOperationException("Native receiver unavailable for GetPackBasePathForDefinition");
            var root = manager.GetPackBasePathForDefinition(ActiveMapDefinition.Identifier);
            return root == null ? null : Path.GetFullPath(root);
        }
        // The identifier of the mod that owns the active map definition: the key its scene patch file is applied under.
        internal static string EditedModId() {
            var root = ActiveRoot();
            var manager = AssetPackManager.Shared;
            if (root != null && manager?.OrderedPacks != null)
                foreach (var entry in manager.OrderedPacks) {
                    var store = entry.Store;
                    if (String.Equals(Path.GetFullPath(store.BasePath), root, StringComparison.OrdinalIgnoreCase)) return store.Identifier;
                }
            throw new InvalidOperationException("Edited mod owner unavailable");
        }
        // The mods carrying a scene patch file, in Railroader's load order (AssetPackManager.OrderedPacks). In the native map editor only the
        // edited mod is returned, marked as edit target. Whether a mod applies is decided by LoadedMod and the engine.
        internal static IReadOnlyList<LoadedMod> Discover() => Discover(onlyEditedMod: true);
        internal static IReadOnlyList<LoadedMod> DiscoverMarkerClaimSources() => Discover(onlyEditedMod: false);
        static IReadOnlyList<LoadedMod> Discover(bool onlyEditedMod) {
            var manager = AssetPackManager.Shared ?? throw new InvalidOperationException("Load order unavailable");
            var mods = manager.OrderedPacks ?? throw new InvalidOperationException("Load order unavailable");
            string editedModRoot = null;
            if (IsMapEditor) {
                editedModRoot = manager.GetPackBasePathForDefinition(ActiveMapDefinition.Identifier);
                if (editedModRoot == null) throw new InvalidOperationException("Edited mod owner unavailable");
                editedModRoot = Path.GetFullPath(editedModRoot);
            }
            var found = new List<LoadedMod>();
            var position = 0;
            foreach (var entry in mods) {
                position++;
                string identifier = null;
                try {
                    var store = entry.Store;
                    identifier = store.Identifier;
                    var root = Path.GetFullPath(store.BasePath);
                    var editTarget = editedModRoot != null && String.Equals(root, editedModRoot, StringComparison.OrdinalIgnoreCase);
                    if (onlyEditedMod && editedModRoot != null && !editTarget) continue;
                    var path = Path.Combine(root, "Data", "scene-patches.json");
                    if (!File.Exists(path)) continue;
                    if (String.IsNullOrWhiteSpace(identifier)) throw new InvalidOperationException("Mod identifier unavailable");
                    string info = null, json = null, error = null;
                    try { info = ReadUtf8(Path.Combine(root, "Info.json")); json = ReadUtf8(path); }
                    catch (Exception e) { error = "Cannot read scene patch file or supplying metadata: " + e.GetType().Name; }
                    var mod = error == null ? LoadedMod.Read(identifier, info, json, editTarget) : new LoadedMod(new PatchSource(identifier, identifier, null), null, null, editTarget, error);
                    found.Add(mod);
                } catch (Exception e) {
                    // One unreadable mod entry does not hide the mods after it.
                    found.Add(new LoadedMod(new PatchSource(identifier ?? "loaded mod " + position, identifier ?? "loaded mod " + position, null), null, null, editedModRoot != null, "Cannot inspect loaded mod: " + PatcherLog.Reason(e, useBaseException: true)));
                }
            }
            return found;
        }
    }
}
