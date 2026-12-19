// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Game.Events;
using Helpers;
using Helpers.Culling;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using UnityEngine;

namespace RailroaderScenePatcher.World;

internal sealed class PartCullingHost : ICullingHost
{
    readonly IDisposable[] subscriptions;
    bool unloading;
    internal Action? Unloaded;

    internal PartCullingHost()
    {
        CullingAccess.RequirePartCullingHost();
        subscriptions = new[]
        {
            EventBus.Subscribe<MapWillUnloadEvent>(_ =>
            {
                unloading = true;
                Unloaded?.Invoke();
            }),
            EventBus.Subscribe<MapDidUnloadEvent>(_ => unloading = false),
            EventBus.Subscribe<MapWillLoadEvent>(_ => unloading = false),
            EventBus.Subscribe<MapDidLoadEvent>(_ => unloading = false),
        };
    }

    internal void Dispose()
    {
        foreach (var subscription in subscriptions)
        {
            try
            {
                subscription?.Dispose();
            }
            catch { }
        }
    }

    internal void WorldLoaded()
    {
        unloading = false;
    }

    public bool Available => !unloading;

    public bool Alive(object target) => target is UnityEngine.Object native && native != null;

    static CullingGroup? GroupOf(object culler) =>
        culler is SimpleCuller simple && simple != null ? CullingAccess.Group(simple) : null;

    public bool Started(object culler) =>
        culler is SimpleCuller
            ? GroupOf(culler) != null
            : !(culler is RendererCuller renderer) || CullingAccess.Renderers(renderer) != null;

    public bool Visible(object simpleCuller)
    {
        var group = GroupOf(simpleCuller);
        return group == null || group.IsVisible(0);
    }

    sealed class HookToken
    {
        internal CullingGroup.StateChanged? Before,
            Installed;
        internal bool Released;
    }

    public object Hook(object simpleCuller, bool replace, Func<bool> changed)
    {
        var group = GroupOf(simpleCuller) ?? throw new InvalidOperationException("The simple culler has not started");
        var token = new HookToken { Before = group.onStateChanged };
        token.Installed = sphere =>
        {
            if (token.Released || !replace)
                token.Before?.Invoke(sphere);
            if (!token.Released && !changed() && replace)
                token.Before?.Invoke(sphere);
        };
        group.onStateChanged = token.Installed;
        return token;
    }

    public bool Unhook(object simpleCuller, object hook)
    {
        var token = (HookToken)hook;
        token.Released = true;
        var group = GroupOf(simpleCuller);
        if (group == null)
            return true;
        if (group.onStateChanged != token.Installed)
            return false;
        group.onStateChanged = token.Before;
        return true;
    }

    sealed class Registration : CullingManager.ICullingEventHandler
    {
        internal Registration(Transform owner, CullerKind kind, Action<bool> changed)
        {
            Owner = owner;
            Kind = kind;
            Changed = changed;
        }

        internal readonly Transform Owner;
        internal readonly CullerKind Kind;
        internal readonly Action<bool> Changed;
        internal CullingManager.Token? Token;
        internal CullingManager? Manager;
        internal Vector3 Local;
        internal bool DistanceBandMode;
        internal int VisibleBand;
        internal bool Released;
        internal bool Live => Held != null;
        internal (CullingManager.Token Token, CullingManager Manager)? Held
        {
            get
            {
                var token = Token;
                var manager = Manager;
                return !Released && token != null && !token.IsRemoved && manager != null ? (token, manager) : null;
            }
        }

        public void CullingSphereStateChanged(bool isVisible, int distanceBand)
        {
            if (!Live || Owner == null)
                return;
            Changed(CullingActivity.Shows(Kind, DistanceBandMode, isVisible, distanceBand, VisibleBand));
        }

        public void RequestUpdateCullingPosition()
        {
            var owner = Owner;
            if (Held is not { } held || owner == null)
                return;
            try
            {
                held.Token.UpdatePosition(owner.TransformPoint(Local));
            }
            catch (ArgumentException) { }
        }
    }

    static Vector3 Scene(IReadOnlyList<double> map, Transform owner) =>
        NativeInventory.ScenePosition(
            new Vector3((float)map[0], (float)map[1], (float)map[2]),
            NativeInventory.MovesWithOrigin(owner)
        );

    public object? Register(
        object culler,
        CullerKind kind,
        object owner,
        IReadOnlyList<double> centre,
        double radius,
        Action<bool> changed
    )
    {
        if (unloading)
            return null;
        var part = ((GameObject)owner).transform;
        var registration = new Registration(part, kind, changed);
        try
        {
            CullingManager? manager;
            if (kind == CullerKind.Simple)
                manager = CullingManager.Scenery;
            else if (kind == CullerKind.Renderer)
            {
                var renderer = (RendererCuller)culler;
                manager = CullingManager.ManagerForName(CullingAccess.ManagerName(renderer));
                registration.VisibleBand = renderer.visibleDistanceBand;
            }
            else
            {
                var switcher = (GameObjectCuller)culler;
                manager = CullingManager.ManagerForName(CullingAccess.ManagerName(switcher));
                registration.VisibleBand = switcher.visibleDistanceBand;
                registration.DistanceBandMode = CullingAccess.IsDistanceBandMode(switcher);
            }
            registration.Manager = manager;
            if (manager == null || !manager.isActiveAndEnabled)
                return null;
            var scene = Scene(centre, part);
            registration.Local = part.InverseTransformPoint(scene);
            registration.Token = manager.AddSphere(scene, (float)radius, registration);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
        return registration;
    }

    public bool Live(object registration) => ((Registration)registration).Live;

    public void Move(object registration, IReadOnlyList<double> centre, double radius)
    {
        var own = (Registration)registration;
        var owner = own.Owner;
        if (own.Held is not { } held || owner == null)
            return;
        var scene = Scene(centre, owner);
        own.Local = owner.InverseTransformPoint(scene);
        try
        {
            held.Token.UpdatePosition(scene, (float)radius);
        }
        catch (ArgumentException)
        {
            own.Released = true;
        }
    }

    public void Release(object registration)
    {
        var own = (Registration)registration;
        var held = own.Held;
        own.Released = true;
        if (held is not { } live)
            return;
        try
        {
            live.Token.Dispose();
        }
        catch (ArgumentException) { }
    }

    public IReadOnlyList<double>? Sphere(object registration)
    {
        var own = (Registration)registration;
        var owner = own.Owner;
        if (own.Held is not { } held || owner == null)
            return null;
        var spheres = CullingAccess.Spheres(held.Manager);
        var index = held.Token.Index;
        if (spheres == null || index < 0 || index >= spheres.Length)
            return null;
        var map = NativeInventory.MapPosition(spheres[index].position, NativeInventory.MovesWithOrigin(owner));
        return new double[] { map.x, map.y, map.z, spheres[index].radius };
    }

    public void SetActive(object node, bool active)
    {
        var go = (GameObject)node;
        if (go.activeSelf != active)
            go.SetActive(active);
    }

    public IReadOnlyList<object> Renderers(object rendererCuller) =>
        (CullingAccess.Renderers((RendererCuller)rendererCuller) ?? Array.Empty<Renderer>()).Cast<object>().ToArray();

    public void SetRenderers(object rendererCuller, IReadOnlyList<object> renderers) =>
        CullingAccess.SetRenderers((RendererCuller)rendererCuller, renderers.Cast<Renderer>().ToArray());

    public bool Shows(object culler) =>
        culler is GameObjectCuller switcher
            ? CullingAccess.IsVisible(switcher)
            : CullingAccess.IsVisible((RendererCuller)culler);

    public void SetEnabled(object renderer, bool enabled)
    {
        var shape = (Renderer)renderer;
        if (shape.enabled != enabled)
            shape.enabled = enabled;
    }

    public bool Under(object renderer, object node) =>
        ((Renderer)renderer).transform.IsChildOf(((GameObject)node).transform);

    public int Unlist(object gameObjectCuller, object node)
    {
        var list = ((GameObjectCuller)gameObjectCuller).gameObjects;
        var index = list.IndexOf((GameObject)node);
        if (index >= 0)
            list.RemoveAt(index);
        return index;
    }

    public void Relist(object gameObjectCuller, object node, int index)
    {
        var list = ((GameObjectCuller)gameObjectCuller).gameObjects;
        var go = (GameObject)node;
        if (!list.Contains(go))
            list.Insert(Math.Max(0, Math.Min(index, list.Count)), go);
    }
}
