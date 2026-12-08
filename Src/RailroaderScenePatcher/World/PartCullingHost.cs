// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Game.Events;
using Helpers.Culling;
using Helpers;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using UnityEngine;

namespace RailroaderScenePatcher.World {
    internal sealed class PartCullingHost : ICullingHost {
        readonly IDisposable[] subscriptions;
        bool unloading;
        internal Action Unloaded;
        internal PartCullingHost() {
            CullingAccess.RequirePartCullingHost();
            // Railroader destroys culling managers on MapWillUnloadEvent; touching them afterward recreates them mid-unload.
            subscriptions = new[] {
                EventBus.Subscribe<MapWillUnloadEvent>(_ => { unloading = true; Unloaded?.Invoke(); }),
                EventBus.Subscribe<MapDidUnloadEvent>(_ => unloading = false),
                EventBus.Subscribe<MapWillLoadEvent>(_ => unloading = false),
                EventBus.Subscribe<MapDidLoadEvent>(_ => unloading = false)
            };
        }
        internal void Dispose() { foreach (var subscription in subscriptions) { try { subscription?.Dispose(); } catch { } } }
        internal void WorldLoaded() { unloading = false; }
        public bool Available => !unloading;
        public bool Alive(object target) => target is UnityEngine.Object native && native != null;

        static CullingGroup GroupOf(object culler) => culler is SimpleCuller simple && simple != null ? CullingAccess.Group(simple) : null;
        public bool Started(object culler) {
            if (culler is SimpleCuller) return GroupOf(culler) != null;
            return !(culler is RendererCuller renderer) || CullingAccess.Renderers(renderer) != null;
        }
        public bool Visible(object simpleCuller) { var group = GroupOf(simpleCuller); return group == null || group.IsVisible(0); }

        sealed class HookToken { internal CullingGroup.StateChanged Before, Installed; internal bool Released; }
        public object Hook(object simpleCuller, bool replace, Func<bool> changed) {
            var group = GroupOf(simpleCuller) ?? throw new InvalidOperationException("The simple culler has not started");
            var token = new HookToken { Before = group.onStateChanged };
            // Listener mode runs native handler first; once released, pass through to native directly.
            token.Installed = sphere => {
                if (token.Released || !replace) token.Before?.Invoke(sphere);
                if (!token.Released && !changed() && replace) token.Before?.Invoke(sphere);
            };
            group.onStateChanged = token.Installed;
            return token;
        }
        public bool Unhook(object simpleCuller, object hook) {
            var token = (HookToken)hook;
            token.Released = true;
            var group = GroupOf(simpleCuller);
            if (group == null) return true;
            if (group.onStateChanged != token.Installed) return false;
            group.onStateChanged = token.Before;
            return true;
        }

        sealed class Registration : CullingManager.ICullingEventHandler {
            internal CullingManager.Token Token;
            internal CullingManager Manager;
            internal Transform Owner;
            internal Vector3 Local;
            internal CullerKind Kind;
            internal bool DistanceBandMode;
            internal int VisibleBand;
            internal Action<bool> Changed;
            internal bool Released;
            internal bool Live => !Released && Token != null && !Token.IsRemoved && Manager != null;
            public void CullingSphereStateChanged(bool isVisible, int distanceBand) {
                if (!Live || Owner == null) return;
                Changed(CullingActivity.Shows(Kind, DistanceBandMode, isVisible, distanceBand, VisibleBand));
            }
            // Keep sphere aligned across floating-origin shifts.
            public void RequestUpdateCullingPosition() {
                if (!Live || Owner == null) return;
                try { Token.UpdatePosition(Owner.TransformPoint(Local)); } catch (ArgumentException) { }
            }
        }
        static Vector3 Scene(IReadOnlyList<double> map, Transform owner) =>
            NativeInventory.ScenePosition(WorldSpace.Vector(map), NativeInventory.MovesWithOrigin(owner));
        public object Register(
            object culler, CullerKind kind, object owner, IReadOnlyList<double> centre, double radius, Action<bool> changed) {
            if (unloading) return null;
            var part = ((GameObject)owner).transform;
            var registration = new Registration { Owner = part, Kind = kind, Changed = changed };
            try {
                // SimpleCuller has no distance band; host its stand-in sphere in CullingManager.Scenery.
                if (kind == CullerKind.Simple) registration.Manager = CullingManager.Scenery;
                else if (kind == CullerKind.Renderer) {
                    var renderer = (RendererCuller)culler;
                    registration.Manager = CullingManager.ManagerForName(CullingAccess.ManagerName(renderer));
                    registration.VisibleBand = renderer.visibleDistanceBand;
                } else {
                    var switcher = (GameObjectCuller)culler;
                    registration.Manager = CullingManager.ManagerForName(CullingAccess.ManagerName(switcher));
                    registration.VisibleBand = switcher.visibleDistanceBand;
                    registration.DistanceBandMode = CullingAccess.IsDistanceBandMode(switcher);
                }
                // Disabled/missing managers throw if AddSphere is called.
                if (registration.Manager == null || !registration.Manager.isActiveAndEnabled) return null;
                var scene = Scene(centre, part);
                registration.Local = part.InverseTransformPoint(scene);
                registration.Token = registration.Manager.AddSphere(scene, (float)radius, registration);
            }
            // Manager not yet configured/enabled; retry on next update.
            catch (InvalidOperationException) { return null; }
            return registration;
        }
        public bool Live(object registration) => ((Registration)registration).Live;
        public void Move(object registration, IReadOnlyList<double> centre, double radius) {
            var own = (Registration)registration;
            if (!own.Live || own.Owner == null) return;
            var scene = Scene(centre, own.Owner);
            own.Local = own.Owner.InverseTransformPoint(scene);
            // A stale token throws ArgumentException; mark Released so the controller re-registers.
            try { own.Token.UpdatePosition(scene, (float)radius); } catch (ArgumentException) { own.Released = true; }
        }
        public void Release(object registration) {
            var own = (Registration)registration;
            var live = own.Live;
            own.Released = true;
            if (!live) return;
            try { own.Token.Dispose(); } catch (ArgumentException) { }
        }
        public IReadOnlyList<double> Sphere(object registration) {
            var own = (Registration)registration;
            if (!own.Live || own.Owner == null) return null;
            var spheres = CullingAccess.Spheres(own.Manager);
            var index = own.Token.Index;
            if (spheres == null || index < 0 || index >= spheres.Length) return null;
            var map = NativeInventory.MapPosition(spheres[index].position, NativeInventory.MovesWithOrigin(own.Owner));
            return new double[] { map.x, map.y, map.z, spheres[index].radius };
        }
        public void SetActive(object node, bool active) { var go = (GameObject)node; if (go.activeSelf != active) go.SetActive(active); }
        public IReadOnlyList<object> Renderers(object rendererCuller) =>
            (CullingAccess.Renderers((RendererCuller)rendererCuller) ?? Array.Empty<Renderer>()).Cast<object>().ToArray();
        public void SetRenderers(object rendererCuller, IReadOnlyList<object> renderers) =>
            CullingAccess.SetRenderers((RendererCuller)rendererCuller, renderers.Cast<Renderer>().ToArray());
        public bool Shows(object culler) =>
            culler is GameObjectCuller switcher ? CullingAccess.IsVisible(switcher) : CullingAccess.IsVisible((RendererCuller)culler);
        public void SetEnabled(object renderer, bool enabled) {
            var shape = (Renderer)renderer;
            if (shape.enabled != enabled) shape.enabled = enabled;
        }
        public bool Under(object renderer, object node) => ((Renderer)renderer).transform.IsChildOf(((GameObject)node).transform);
        public int Unlist(object gameObjectCuller, object node) {
            var list = ((GameObjectCuller)gameObjectCuller).gameObjects; var index = list.IndexOf((GameObject)node);
            if (index >= 0) list.RemoveAt(index);
            return index;
        }
        public void Relist(object gameObjectCuller, object node, int index) {
            var list = ((GameObjectCuller)gameObjectCuller).gameObjects; var go = (GameObject)node;
            if (!list.Contains(go)) list.Insert(Math.Max(0, Math.Min(index, list.Count)), go);
        }
    }
}
