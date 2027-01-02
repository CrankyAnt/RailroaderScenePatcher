// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using BezierCurveMesh;
using Game;
using Helpers;
using Map.Runtime.MaskComponents;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using Scenery;
using UnityEngine;

namespace RailroaderScenePatcher.Families;

internal sealed class HiddenMembers(
    bool drawingOnly = false,
    bool searchesAgain = false,
    Func<GameObject, IReadOnlyList<GameObject>>? staying = null
) : IObjectVisibility
{
    sealed class Held(Action<Component> restore)
    {
        internal readonly Action<Component> Restore = restore;
        internal int Holders = 1;
    }

    static readonly Dictionary<Component, Held> held = new();
    static readonly List<Component> found = new();
    readonly Dictionary<GameObject, HashSet<Component>> hidden = new();
    readonly HashSet<GameObject> growing = new();
    readonly HashSet<MaskComponentBase> masks = new();

    internal bool Hides(GameObject root) => hidden.ContainsKey(root);

    internal static bool Holds(Component component) => held.ContainsKey(component);

    internal static void ShowCopy(Component original, Component copy)
    {
        if (held.TryGetValue(original, out var known))
            known.Restore(copy);
    }

    public void Hide(object target)
    {
        if (target is not GameObject root || root == null)
            return;
        if (!hidden.TryGetValue(root, out var members))
            hidden.Add(root, members = new HashSet<Component>());
        var native = root.TryGetComponent<MapObjectActivation>(out _);
        if (native && searchesAgain)
            growing.Add(root);
        var left = staying?.Invoke(root) ?? Array.Empty<GameObject>();
        bool Separate(Component component) =>
            !native && NativeSceneObjects.SeparateFrom(root.transform, component.transform)
            || left.Any(go => go != null && component.transform.IsChildOf(go.transform));
        foreach (var component in members.Where(component => component == null || Separate(component)).ToArray())
        {
            members.Remove(component);
            Forget(component);
        }
        var changed = false;
        root.GetComponentsInChildren(true, found);
        foreach (var component in found)
        {
            if (component is PropInstance or CurveMeshBuilderBase)
                growing.Add(root);
            if (component is PropInstance prop)
            {
                prop.OnDidLoadModels -= HideLoaded;
                prop.OnDidLoadModels += HideLoaded;
            }
            if (
                component == null
                || drawingOnly && !Draws(component)
                || members.Contains(component)
                || Separate(component)
            )
                continue;
            if (held.TryGetValue(component, out var other))
                other.Holders++;
            else if (Suppress(component) is { } restore)
                held.Add(component, new Held(restore));
            else
                continue;
            members.Add(component);
            changed |= component is Collider;
            if (component is MaskComponentBase mask)
                masks.Add(mask);
        }
        found.Clear();
        if (changed)
            Physics.SyncTransforms();
    }

    public void Show(object target)
    {
        if (target is not GameObject root || !hidden.TryGetValue(root, out var members))
            return;
        hidden.Remove(root);
        growing.Remove(root);
        if (root != null)
            foreach (var prop in root.GetComponentsInChildren<PropInstance>(true))
                prop.OnDidLoadModels -= HideLoaded;
        foreach (var component in members)
            Forget(component);
        Physics.SyncTransforms();
    }

    void HideLoaded(Transform model)
    {
        for (var at = model; at != null; at = at.parent)
            if (hidden.ContainsKey(at.gameObject))
                Hide(at.gameObject);
    }

    public void Refresh()
    {
        foreach (var root in growing)
            Hide(root);
        foreach (var mask in masks)
            if (mask != null && !mask.enabled && TerrainMaskAccess.Registered(mask))
            {
                mask.enabled = true;
                mask.enabled = false;
            }
    }

    void Forget(Component component)
    {
        if (component is MaskComponentBase mask)
            masks.Remove(mask);
        Release(component);
    }

    static void Release(Component component)
    {
        if (!held.TryGetValue(component, out var other) || --other.Holders > 0)
            return;
        held.Remove(component);
        if (component != null)
            other.Restore(component);
    }

    static Action<Component>? Suppress(Component component)
    {
        switch (component)
        {
            case Renderer { forceRenderingOff: false } draw:
                draw.forceRenderingOff = true;
                return shown => ((Renderer)shown).forceRenderingOff = false;
            case Collider { enabled: true } shape:
                shape.enabled = false;
                return shown => ((Collider)shown).enabled = true;
            case Light light when light.color != Color.black:
                var color = light.color;
                light.color = Color.black;
                return shown => ((Light)shown).color = color;
            case Behaviour { enabled: true } behaviour when Shows(behaviour):
                behaviour.enabled = false;
                return shown => ((Behaviour)shown).enabled = true;
            default:
                return null;
        }
    }

    static bool Draws(Component component) =>
        component is Renderer or Light or Canvas or BulkScenery or MaskComponentBase;

    static bool Shows(Behaviour behaviour) =>
        Draws(behaviour) || behaviour.GetType().FullName == InteractiveBindings.PickableToggle;
}
