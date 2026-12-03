// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Helpers;
using Helpers.Culling;
using Scenery;
using UnityEngine;

namespace RailroaderScenePatcher {
    // JIT-isolated access to non-public Railroader culling and bulk-scenery internals (ADR 0004).
    internal static class CullingAccess {
        const BindingFlags Flags = HarmonyHost.AllFlags;

        static readonly bool hasManagerSpheres = typeof(CullingManager).GetField("_spheres", Flags)?.FieldType == typeof(BoundingSphere[]);
        static readonly bool hasManagerNeedsUpdate = CheckManagerNeedsUpdate();
        static readonly bool hasRendererToken = typeof(RendererCuller).GetField("_cullingToken", Flags)?.FieldType == typeof(CullingManager.Token);
        static readonly bool hasRendererList = typeof(RendererCuller).GetField("_cullRenderers", Flags)?.FieldType == typeof(Renderer[]);
        static readonly bool hasRendererHostMembers = hasRendererList
            && typeof(RendererCuller).GetField("cullingManagerName", Flags)?.FieldType == typeof(CullingManagerName)
            && typeof(RendererCuller).GetField("_cullingState", Flags) != null;
        static readonly bool hasSwitcherToken = typeof(GameObjectCuller).GetField("_cullingToken", Flags)?.FieldType == typeof(CullingManager.Token);
        static readonly bool hasSwitcherState = typeof(GameObjectCuller).GetField("_cullingState", Flags) != null;
        static readonly bool hasSwitcherHostMembers = hasSwitcherState
            && typeof(GameObjectCuller).GetField("cullingManagerName", Flags)?.FieldType == typeof(CullingManagerName)
            && typeof(GameObjectCuller).GetField("cullingMode", Flags) != null;
        static readonly bool hasSimpleGroup = typeof(SimpleCuller).GetField("_cullingGroup", Flags)?.FieldType == typeof(CullingGroup);
        static readonly bool hasSimpleMembers = hasSimpleGroup
            && typeof(SimpleCuller).GetField("_cullingSpheres", Flags)?.FieldType == typeof(BoundingSphere[])
            && HarmonyHost.FindMethod(typeof(SimpleCuller), "OnTransformDidChange") != null;
        static readonly bool hasBulkMembers = CheckBulkMembers();
        static readonly bool hasBulkProfile = typeof(BulkScenery).GetField("profile", Flags)?.FieldType == typeof(BulkProfile);
        static readonly bool hasPileCollider = typeof(Pile).GetField("_colliderObject", Flags)?.FieldType == typeof(GameObject);
        static readonly bool hasPileDimensions = typeof(Pile).GetField("width", Flags)?.FieldType == typeof(float)
            && typeof(Pile).GetField("maxHeight", Flags)?.FieldType == typeof(float);
        static readonly bool hasLogPondDimensions = typeof(LogPond).GetField("width", Flags)?.FieldType == typeof(float)
            && typeof(LogPond).GetField("length", Flags)?.FieldType == typeof(float);

        static bool CheckManagerNeedsUpdate() {
            var field = typeof(CullingManager).GetField("_needsUpdate", Flags);
            return field != null && typeof(HashSet<CullingManager.Token>).IsAssignableFrom(field.FieldType);
        }

        static bool CheckBulkMembers() {
            var t = typeof(BulkScenery);
            return t.GetField("_cullingVisible", Flags)?.FieldType == typeof(bool)
                && t.GetField("_cullingToken", Flags)?.FieldType == typeof(CullingManager.Token)
                && HarmonyHost.FindMethod(t, "GetCullingRadius")?.ReturnType == typeof(float);
        }

        internal static bool HasBulkMembers => hasBulkMembers;
        internal static bool HasRendererList => hasRendererList;
        internal static bool HasBulkProfile => hasBulkProfile;
        internal static bool HasPileDimensions => hasPileDimensions;
        internal static bool HasLogPondDimensions => hasLogPondDimensions;

        internal static void RequireRendererCuller() {
            if (!hasRendererToken) throw new MissingFieldException(typeof(RendererCuller).FullName, "_cullingToken");
        }

        internal static void RequireManagerSpheres() {
            if (!hasManagerSpheres) throw new MissingFieldException(typeof(CullingManager).FullName, "_spheres");
        }

        internal static void RequireManagerQueue() {
            if (!hasManagerSpheres || !hasManagerNeedsUpdate) throw new MissingMemberException(typeof(CullingManager).FullName, "culling token state");
        }

        internal static void RequireGroupCullers() {
            if (!hasSimpleMembers) throw new MissingMemberException("Simple culler members unavailable");
            if (!hasRendererToken || !hasSwitcherToken || !hasManagerSpheres) throw new MissingMemberException("Culling registration members unavailable");
            if (!hasSwitcherState) throw new MissingMemberException("Culling radius members unavailable");
        }

        internal static void RequirePartCullingHost() {
            if (!hasSimpleGroup) throw new MissingFieldException("Own culling unavailable: Helpers.SimpleCuller._cullingGroup is missing");
            if (!hasRendererList) throw new MissingFieldException("Own culling unavailable: Helpers.Culling.RendererCuller._cullRenderers is missing");
            if (!hasRendererHostMembers || !hasSwitcherHostMembers) throw new MissingFieldException("Own culling unavailable: culler host members are missing");
            if (!hasManagerSpheres) throw new MissingFieldException("Own culling unavailable: Helpers.Culling.CullingManager._spheres is missing");
        }

        // --- CullingManager ---
        internal static BoundingSphere[] Spheres(CullingManager manager) {
            if (manager == null) return null;
            if (!hasManagerSpheres) throw new MissingFieldException(typeof(CullingManager).FullName, "_spheres");
            return ReadSpheres(manager);
        }

        internal static void QueueUpdate(CullingManager.Token token) {
            if (token == null || token.IsRemoved || token.Manager == null) return;
            if (!hasManagerNeedsUpdate) throw new MissingFieldException(typeof(CullingManager).FullName, "_needsUpdate");
            AddNeedsUpdate(token.Manager, token);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static BoundingSphere[] ReadSpheres(CullingManager manager) => manager._spheres;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void AddNeedsUpdate(CullingManager manager, CullingManager.Token token) => manager._needsUpdate.Add(token);

        // --- RendererCuller ---
        internal static CullingManager.Token Token(RendererCuller culler) {
            if (culler == null) return null;
            if (!hasRendererToken) throw new MissingFieldException(typeof(RendererCuller).FullName, "_cullingToken");
            return ReadRendererToken(culler);
        }

        internal static void RefreshRenderer(RendererCuller culler) {
            // OnEnable registers the first sphere at the current transform. Before then there is no sphere to move.
            if (culler != null && Token(culler) != null) culler.RequestUpdateCullingPosition();
        }

        internal static Renderer[] Renderers(RendererCuller culler) {
            if (culler == null || !hasRendererList) return null;
            return ReadRendererList(culler);
        }

        internal static void SetRenderers(RendererCuller culler, Renderer[] renderers) {
            if (!hasRendererList) throw new MissingFieldException(typeof(RendererCuller).FullName, "_cullRenderers");
            WriteRendererList(culler, renderers);
        }

        internal static CullingManagerName ManagerName(RendererCuller culler) {
            if (!hasRendererHostMembers) throw new MissingFieldException(typeof(RendererCuller).FullName, "cullingManagerName");
            return ReadRendererManagerName(culler);
        }

        internal static bool IsVisible(RendererCuller culler) {
            if (!hasRendererHostMembers) throw new MissingFieldException(typeof(RendererCuller).FullName, "_cullingState");
            return ReadRendererVisible(culler);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static CullingManager.Token ReadRendererToken(RendererCuller culler) => culler._cullingToken;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static Renderer[] ReadRendererList(RendererCuller culler) => culler._cullRenderers;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void WriteRendererList(RendererCuller culler, Renderer[] renderers) { culler._cullRenderers = renderers; }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static CullingManagerName ReadRendererManagerName(RendererCuller culler) => culler.cullingManagerName;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool ReadRendererVisible(RendererCuller culler) => culler._cullingState == RendererCuller.CullingState.Visible;

        // --- GameObjectCuller ---
        internal static CullingManager.Token Token(GameObjectCuller culler) {
            if (culler == null) return null;
            if (!hasSwitcherToken) throw new MissingFieldException(typeof(GameObjectCuller).FullName, "_cullingToken");
            return ReadSwitcherToken(culler);
        }

        internal static void RefreshSwitcher(GameObjectCuller culler) {
            if (culler != null && Token(culler) != null) culler.RequestUpdateCullingPosition();
        }

        internal static CullingManagerName ManagerName(GameObjectCuller culler) {
            if (!hasSwitcherHostMembers) throw new MissingFieldException(typeof(GameObjectCuller).FullName, "cullingManagerName");
            return ReadSwitcherManagerName(culler);
        }

        internal static bool IsDistanceBandMode(GameObjectCuller culler) {
            if (!hasSwitcherHostMembers) throw new MissingFieldException(typeof(GameObjectCuller).FullName, "cullingMode");
            return ReadSwitcherDistanceBandMode(culler);
        }

        internal static bool IsVisible(GameObjectCuller culler) {
            if (!hasSwitcherState) throw new MissingFieldException(typeof(GameObjectCuller).FullName, "_cullingState");
            return ReadSwitcherVisible(culler);
        }

        internal static bool IsNotVisible(GameObjectCuller culler) {
            if (!hasSwitcherState) throw new MissingFieldException(typeof(GameObjectCuller).FullName, "_cullingState");
            return ReadSwitcherNotVisible(culler);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static CullingManager.Token ReadSwitcherToken(GameObjectCuller culler) => culler._cullingToken;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static CullingManagerName ReadSwitcherManagerName(GameObjectCuller culler) => culler.cullingManagerName;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool ReadSwitcherDistanceBandMode(GameObjectCuller culler) => culler.cullingMode == GameObjectCuller.CullingMode.DistanceBand;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool ReadSwitcherVisible(GameObjectCuller culler) => culler._cullingState == GameObjectCuller.CullingState.Visible;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool ReadSwitcherNotVisible(GameObjectCuller culler) => culler._cullingState == GameObjectCuller.CullingState.NotVisible;

        // --- SimpleCuller ---
        internal static CullingGroup Group(SimpleCuller culler) {
            if (culler == null || !hasSimpleGroup) return null;
            return ReadSimpleGroup(culler);
        }

        internal static BoundingSphere[] Spheres(SimpleCuller culler) {
            if (culler == null) return null;
            if (!hasSimpleMembers) throw new MissingFieldException(typeof(SimpleCuller).FullName, "_cullingSpheres");
            return ReadSimpleSpheres(culler);
        }

        internal static void NotifyTransformChanged(SimpleCuller culler) {
            if (culler == null) return;
            if (!hasSimpleMembers) throw new MissingMethodException(typeof(SimpleCuller).FullName, "OnTransformDidChange");
            CallSimpleMoved(culler);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static CullingGroup ReadSimpleGroup(SimpleCuller culler) => culler._cullingGroup;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static BoundingSphere[] ReadSimpleSpheres(SimpleCuller culler) => culler._cullingSpheres;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void CallSimpleMoved(SimpleCuller culler) => culler.OnTransformDidChange();

        // --- BulkScenery / Pile / LogPond ---
        internal static bool BulkVisible(BulkScenery bulk) {
            if (!hasBulkMembers) throw new MissingFieldException(typeof(BulkScenery).FullName, "_cullingVisible");
            return ReadBulkVisible(bulk);
        }

        internal static CullingManager.Token BulkToken(BulkScenery bulk) {
            if (bulk == null) return null;
            if (!hasBulkMembers) throw new MissingFieldException(typeof(BulkScenery).FullName, "_cullingToken");
            return ReadBulkToken(bulk);
        }

        internal static float BulkCullingRadius(BulkScenery bulk) {
            if (!hasBulkMembers) throw new MissingMethodException(typeof(BulkScenery).FullName, "GetCullingRadius");
            return CallBulkRadius(bulk);
        }

        internal static BulkProfile BulkProfile(BulkScenery bulk) {
            if (bulk == null || !hasBulkProfile) return null;
            return ReadBulkProfile(bulk);
        }

        internal static GameObject PileColliderObject(Pile pile) {
            if (pile == null || !hasPileCollider) return null;
            return ReadPileCollider(pile);
        }

        internal static (float Width, float MaxHeight) PileDimensions(Pile pile) {
            if (!hasPileDimensions) throw new MissingFieldException(typeof(Pile).FullName, "width");
            return ReadPileDimensions(pile);
        }

        internal static (float Width, float Length) LogPondDimensions(LogPond pond) {
            if (!hasLogPondDimensions) throw new MissingFieldException(typeof(LogPond).FullName, "width");
            return ReadLogPondDimensions(pond);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool ReadBulkVisible(BulkScenery bulk) => bulk._cullingVisible;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static CullingManager.Token ReadBulkToken(BulkScenery bulk) => bulk._cullingToken;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static float CallBulkRadius(BulkScenery bulk) => bulk.GetCullingRadius();

        [MethodImpl(MethodImplOptions.NoInlining)]
        static BulkProfile ReadBulkProfile(BulkScenery bulk) => bulk.profile;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static GameObject ReadPileCollider(Pile pile) => pile._colliderObject;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static (float, float) ReadPileDimensions(Pile pile) => (pile.width, pile.maxHeight);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static (float, float) ReadLogPondDimensions(LogPond pond) => (pond.width, pond.length);
    }
}
