// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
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

    readonly Dictionary<string, MapObjectActivation> found = new(StringComparer.Ordinal);

    public bool Lacks(string name) => hasMapObjects && MapObjects() is { } objects && !HasLinkable(objects, name);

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
        if (root == null || MapObjects() is not { } objects || !HasLinkable(objects, name))
            return null;
        var parent = root.transform;
        for (var i = 0; i < parent.childCount; i++)
            if (parent.GetChild(i).TryGetComponent<MapObjectActivation>(out var spawned) && spawned.Key == name)
            {
                found[name] = spawned;
                return spawned.gameObject;
            }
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
    static bool HasLinkable(IReadOnlyDictionary<string, MapObjectDTO> objects, string name) =>
        objects.TryGetValue(name, out var data)
        && (data is PropPlacementDTO || data is BuiltinDTO builtin && IsStructure(builtin.BuiltinId));

    static bool IsStructure(string builtin)
    {
        var catalog = BuiltinCatalog.Shared;
        return catalog != null
            && catalog.TryGetPrefab(builtin, out var prefab)
            && prefab.GetComponentInChildren<CarLoaderBuiltin>(true) != null;
    }
}
