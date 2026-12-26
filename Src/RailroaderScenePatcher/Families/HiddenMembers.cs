// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using BezierCurveMesh;
using Helpers;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using Scenery;
using UnityEngine;

namespace RailroaderScenePatcher.Families;

internal sealed class HiddenMembers : IObjectVisibility
{
    sealed class Held(Action restore)
    {
        internal readonly Action Restore = restore;
        internal int Holders = 1;
    }

    static readonly Dictionary<Component, Held> held = new();
    static readonly List<Component> found = new();
    readonly Dictionary<GameObject, HashSet<Component>> hidden = new();
    readonly HashSet<GameObject> growing = new();

    internal bool Hides(GameObject root) => hidden.ContainsKey(root);

    internal static bool Holds(Component component) => held.ContainsKey(component);

    public void Hide(object target)
    {
        if (target is not GameObject root || root == null)
            return;
        if (!hidden.TryGetValue(root, out var members))
            hidden.Add(root, members = new HashSet<Component>());
        foreach (
            var component in members
                .Where(component =>
                    component == null || NativeSceneObjects.SeparateFrom(root.transform, component.transform)
                )
                .ToArray()
        )
        {
            members.Remove(component);
            Release(component);
        }
        var changed = false;
        root.GetComponentsInChildren(true, found);
        foreach (var component in found)
        {
            if (component is PropInstance or CurveMeshBuilderBase)
                growing.Add(root);
            if (
                component == null
                || members.Contains(component)
                || NativeSceneObjects.SeparateFrom(root.transform, component.transform)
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
        foreach (var component in members)
            Release(component);
        Physics.SyncTransforms();
    }

    public void Refresh()
    {
        foreach (var root in growing)
            Hide(root);
    }

    static void Release(Component component)
    {
        if (!held.TryGetValue(component, out var other) || --other.Holders > 0)
            return;
        held.Remove(component);
        if (component != null)
            other.Restore();
    }

    static Action? Suppress(Component component)
    {
        switch (component)
        {
            case Renderer { forceRenderingOff: false } draw:
                draw.forceRenderingOff = true;
                return () => draw.forceRenderingOff = false;
            case Collider { enabled: true } shape:
                shape.enabled = false;
                return () => shape.enabled = true;
            case Light light when light.color != Color.black:
                var color = light.color;
                light.color = Color.black;
                return () => light.color = color;
            case Behaviour { enabled: true } behaviour when Shows(behaviour):
                behaviour.enabled = false;
                return () => behaviour.enabled = true;
            default:
                return null;
        }
    }

    static bool Shows(Behaviour behaviour) =>
        behaviour is Canvas or BulkScenery
        || SceneObjectRules.HoldsGroundMask(new[] { behaviour.GetType().FullName })
        || behaviour.GetType().FullName == InteractiveBindings.PickableToggle;
}
