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
using Track;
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
        && MemberCheck.Property<PropPlacementDTO>("Identifier", typeof(string))
        && MemberCheck.Property<BuiltinDTO>("BuiltinId", typeof(string))
        && MemberCheck.Method<BuiltinCatalog>(
            "TryGetPrefab",
            typeof(bool),
            typeof(string),
            typeof(GameObject).MakeByRefType()
        );

    internal static readonly bool ReadsNames = MemberCheck.Method<ObjectsEditor>(
        "TryGetKey",
        typeof(bool),
        typeof(MapObjectDTO),
        typeof(string).MakeByRefType()
    );

    static readonly bool hasSelection =
        MapEditorAccess.RefreshesWindowSelection
        && MemberCheck.Property<MapEditor>("Selection", typeof(MapEditorSelection))
        && MemberCheck.Property<MapEditorSelection>("SelectedMapObjects", typeof(IEnumerable<MapObjectDTO>))
        && MemberCheck.Property<MapEditorSelection>("Count", typeof(int))
        && MemberCheck.Method<MapEditorSelection>("Select", typeof(void), typeof(SelectableItem), typeof(bool))
        && MemberCheck.Method<MapEditorSelection>("Clear", typeof(void))
        && MemberCheck.Method<SelectableItem>("FromMapObject", typeof(SelectableItem), typeof(MapObjectDTO))
        && ReadsNames;

    static readonly bool hasTrackSelection =
        MemberCheck.Property<MapEditorSelection>("SelectedSegments", typeof(IEnumerable<TrackSegment>))
        && MemberCheck.Property<MapEditorSelection>("SelectedNodes", typeof(IEnumerable<TrackNode>))
        && MemberCheck.Field<TrackSegment>("id", typeof(string))
        && MemberCheck.Field<TrackNode>("id", typeof(string));

    static readonly bool hasPositions =
        hasMapObjects
        && MemberCheck.Property<MapObjectDTO>("Position", typeof(Vector3))
        && MemberCheck.Property<MapEditor>("Composition", typeof(MapCompositionSession))
        && MemberCheck.Property<MapCompositionSession>("BaselineData", typeof(MapDTO))
        && MemberCheck.Property<MapDTO>("objects", typeof(IReadOnlyDictionary<string, MapObjectDTO>));

    static readonly Dictionary<string, bool> structures = new(StringComparer.Ordinal);
    readonly Dictionary<string, MapObjectActivation> found = new(StringComparer.Ordinal);
    readonly Dictionary<string, Transform?> lastWhenMissed = new(StringComparer.Ordinal);

    public NativeSelection? Selection => hasMapObjects && hasSelection ? ReadSelection() : null;

    public void SelectObject(string? name)
    {
        if (hasMapObjects && hasSelection)
            WriteSelection(name);
    }

    public double[]? PositionOf(string name) => hasPositions ? ReadPosition(name) : null;

    public bool HasObject(string name) =>
        !hasMapObjects || MapObjects() is not { } objects || objects.ContainsKey(name);

    public bool HasLinkable(string name) =>
        !hasMapObjects || MapObjects() is not { } objects || KindIn(objects, name) != null;

    public string? KindOf(string name) => hasMapObjects && MapObjects() is { } objects ? KindIn(objects, name) : null;

    public bool IsDisabled(string name) => hasMapObjects && MapObjects() is { } objects && ReadDisabled(objects, name);

    public (string Id, string Version)? PropModOf(string name) =>
        hasMapObjects && MapObjects() is { } objects ? PropModIn(objects, name) : null;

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
        if (root == null || MapObjects() is not { } objects || KindIn(objects, name) == null)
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
    static string? KindIn(IReadOnlyDictionary<string, MapObjectDTO> objects, string name) =>
        objects.TryGetValue(name, out var data) ? KindOf(data) : null;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool ReadDisabled(IReadOnlyDictionary<string, MapObjectDTO> objects, string name) =>
        objects.TryGetValue(name, out var data) && data.Enabled == false;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static (string Id, string Version)? PropModIn(IReadOnlyDictionary<string, MapObjectDTO> objects, string name) =>
        objects.TryGetValue(name, out var data) && data is PropPlacementDTO prop
            ? ModScenePatchFiles.ModOfProp(prop.Identifier)
            : null;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static NativeSelection? ReadSelection()
    {
        var controller = MapEditorController.Shared;
        if (controller == null || controller.MapEditor is not { } editor)
            return null;
        var selection = editor.Selection;
        if (selection.Count == 0)
            return NativeSelection.Nothing;
        if (selection.Count != 1)
            return ReadTogether(editor, selection);
        if (selection.SelectedMapObjects.FirstOrDefault() is { } data)
            return new NativeSelection(editor.ObjectsEditor.TryGetKey(data, out var name) ? name : null);
        return hasTrackSelection ? ReadTrack(selection) : new NativeSelection(null);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static NativeSelection ReadTogether(MapEditor editor, MapEditorSelection selection)
    {
        var names = new List<string>();
        foreach (var data in selection.SelectedMapObjects)
            if (editor.ObjectsEditor.TryGetKey(data, out var name))
                names.Add(name);
        return names.Count == selection.Count ? NativeSelection.Of(names) : new NativeSelection(null);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static NativeSelection ReadTrack(MapEditorSelection selection) =>
        new(null, selection.SelectedSegments.FirstOrDefault()?.id, selection.SelectedNodes.FirstOrDefault()?.id);

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void WriteSelection(string? name)
    {
        var controller = MapEditorController.Shared;
        if (controller == null || controller.MapEditor is not { } editor)
            return;
        if (name != null && editor.ObjectsEditor.Objects.TryGetValue(name, out var data))
            editor.Selection.Select(SelectableItem.FromMapObject(data));
        else
            editor.Selection.Clear();
        MapEditorAccess.RefreshWindowSelection(controller);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static double[]? ReadPosition(string name)
    {
        var controller = MapEditorController.Shared;
        var composition = controller == null ? null : controller.MapEditor?.Composition;
        var loaded = new[] { MapObjects(), composition?.BaselineData?.objects };
        foreach (var objects in loaded)
            if (objects != null && objects.TryGetValue(name, out var data))
                return new double[] { data.Position.x, data.Position.y, data.Position.z };
        return null;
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
