// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Game;
using Game.Builtins;
using Game.MapEditor;
using RailroaderScenePatcher.Core.Editing;
using Track.Data;
using UnityEngine;

namespace RailroaderScenePatcher.Railroader;

internal sealed class NativeMapObjects : INativeObjectScene
{
    static readonly bool hasMapObjects =
        MemberCheck.Property<MapObjectManager>("Objects", typeof(IReadOnlyDictionary<string, MapObjectDTO>))
        && MemberCheck.Property<MapObjectManager>("Root", typeof(GameObject))
        && MemberCheck.Property<MapObjectActivation>("Key", typeof(string))
        && MemberCheck.Property<ObjectsEditor>("Objects", typeof(IReadOnlyDictionary<string, MapObjectDTO>))
        && MemberCheck.Property<BuiltinDTO>("BuiltinId", typeof(string))
        && MemberCheck.Method<BuiltinCatalog>(
            "TryGetPrefab",
            typeof(bool),
            typeof(string),
            typeof(GameObject).MakeByRefType()
        );

    static readonly bool hasSelection =
        MemberCheck.Property<MapEditor>("Selection", typeof(MapEditorSelection))
        && MemberCheck.Property<MapEditorSelection>("SelectedMapObjects", typeof(IEnumerable<MapObjectDTO>))
        && MemberCheck.Method<ObjectsEditor>(
            "TryGetKey",
            typeof(bool),
            typeof(MapObjectDTO),
            typeof(string).MakeByRefType()
        );

    static readonly Dictionary<string, bool> structures = new(StringComparer.Ordinal);
    readonly Dictionary<string, MapObjectActivation> found = new(StringComparer.Ordinal);
    readonly Dictionary<string, Transform?> lastWhenMissed = new(StringComparer.Ordinal);

    public IReadOnlyList<(string Name, string Kind)> Linkable =>
        hasMapObjects && MapObjects() is { } objects ? ReadLinkable(objects) : Array.Empty<(string, string)>();

    public string? Selected => hasMapObjects && hasSelection ? ReadSelected() : null;

    public bool HasObject(string name) =>
        !hasMapObjects || MapObjects() is not { } objects || objects.ContainsKey(name);

    public bool HasLinkable(string name) =>
        !hasMapObjects || MapObjects() is not { } objects || IsLinkable(objects, name);

    public object? Find(string name)
    {
        MemberCheck.Require(hasMapObjects, "The native map objects are unavailable");
        return FindSpawned(name);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    GameObject? FindSpawned(string name)
    {
        if (found.TryGetValue(name, out var known) && known != null && known.Key == name)
            return known.gameObject;
        var root = MapObjectManager.Shared?.Root;
        if (root == null || MapObjects() is not { } objects || !IsLinkable(objects, name))
        {
            lastWhenMissed.Remove(name);
            return null;
        }
        var parent = root.transform;
        var last = parent.childCount == 0 ? null : parent.GetChild(parent.childCount - 1);
        if (lastWhenMissed.TryGetValue(name, out var before) && before == last)
            return null;
        for (var i = 0; i < parent.childCount; i++)
            if (parent.GetChild(i).TryGetComponent<MapObjectActivation>(out var spawned) && spawned.Key == name)
            {
                found[name] = spawned;
                lastWhenMissed.Remove(name);
                return spawned.gameObject;
            }
        lastWhenMissed[name] = last;
        return null;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static IReadOnlyDictionary<string, MapObjectDTO>? MapObjects()
    {
        var controller = MapEditorController.Shared;
        return controller != null && controller.MapEditor is { } editor
            ? editor.ObjectsEditor.Objects
            : MapObjectManager.Shared?.Objects;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool IsLinkable(IReadOnlyDictionary<string, MapObjectDTO> objects, string name) =>
        objects.TryGetValue(name, out var data) && KindOf(data) != null;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static (string, string)[] ReadLinkable(IReadOnlyDictionary<string, MapObjectDTO> objects) =>
        objects
            .Select(pair => (pair.Key, Kind: KindOf(pair.Value)))
            .Where(native => native.Kind != null)
            .Select(native => (native.Key, native.Kind ?? ""))
            .OrderBy(native => native.Key, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    [MethodImpl(MethodImplOptions.NoInlining)]
    static string? ReadSelected()
    {
        var controller = MapEditorController.Shared;
        if (controller == null || controller.MapEditor is not { } editor)
            return null;
        var selected = editor.Selection.SelectedMapObjects.Take(2).ToArray();
        return
            selected.Length == 1
            && KindOf(selected[0]) != null
            && editor.ObjectsEditor.TryGetKey(selected[0], out var name)
            ? name
            : null;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static string? KindOf(MapObjectDTO data) =>
        data switch
        {
            PropPlacementDTO prop => "Prop " + prop.Identifier,
            BuiltinDTO { BuiltinId.Length: > 0 } builtin when IsStructure(builtin.BuiltinId) => builtin.BuiltinId,
            _ => null,
        };

    static bool IsStructure(string builtin)
    {
        if (structures.TryGetValue(builtin, out var known))
            return known;
        var catalog = BuiltinCatalog.Shared;
        if (catalog == null)
            return false;
        return structures[builtin] =
            catalog.TryGetPrefab(builtin, out var prefab)
            && prefab.GetComponentInChildren<CarLoaderBuiltin>(true) != null;
    }
}
