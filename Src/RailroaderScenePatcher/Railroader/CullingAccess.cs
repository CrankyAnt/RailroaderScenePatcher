// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Helpers;
using Helpers.Culling;
using Scenery;
using UnityEngine;

namespace RailroaderScenePatcher.Railroader;

internal static class CullingAccess
{
    static readonly bool hasManagerSpheres = MemberCheck.Field<CullingManager>("_spheres", typeof(BoundingSphere[]));
    static readonly bool hasManagerNeedsUpdate = MemberCheck.Field<CullingManager>(
        "_needsUpdate",
        typeof(HashSet<CullingManager.Token>)
    );
    static readonly bool hasRendererToken = MemberCheck.Field<RendererCuller>(
        "_cullingToken",
        typeof(CullingManager.Token)
    );
    static readonly bool hasRendererList = MemberCheck.Field<RendererCuller>("_cullRenderers", typeof(Renderer[]));
    static readonly bool hasRendererHost =
        hasRendererList
        && MemberCheck.Field<RendererCuller>("cullingManagerName", typeof(CullingManagerName))
        && MemberCheck.Field<RendererCuller>("_cullingState");
    static readonly bool hasSwitcherToken = MemberCheck.Field<GameObjectCuller>(
        "_cullingToken",
        typeof(CullingManager.Token)
    );
    static readonly bool hasSwitcherState = MemberCheck.Field<GameObjectCuller>("_cullingState");
    static readonly bool hasSwitcherHost =
        hasSwitcherState
        && MemberCheck.Field<GameObjectCuller>("cullingManagerName", typeof(CullingManagerName))
        && MemberCheck.Field<GameObjectCuller>("cullingMode");
    static readonly bool hasSimpleGroup = MemberCheck.Field<SimpleCuller>("_cullingGroup", typeof(CullingGroup));
    static readonly bool hasSimpleMembers =
        hasSimpleGroup
        && MemberCheck.Field<SimpleCuller>("_cullingSpheres", typeof(BoundingSphere[]))
        && MemberCheck.Method<SimpleCuller>("OnTransformDidChange");
    static readonly bool hasBulkMembers =
        MemberCheck.Field<BulkScenery>("_cullingVisible", typeof(bool))
        && MemberCheck.Field<BulkScenery>("_cullingToken", typeof(CullingManager.Token))
        && MemberCheck.Method<BulkScenery>("GetCullingRadius", typeof(float));
    static readonly bool hasBulkProfile = MemberCheck.Field<BulkScenery>("profile", typeof(BulkProfile));
    static readonly bool hasPileCollider = MemberCheck.Field<Pile>("_colliderObject", typeof(GameObject));
    static readonly bool hasPileDimensions =
        MemberCheck.Field<Pile>("width", typeof(float)) && MemberCheck.Field<Pile>("maxHeight", typeof(float));
    static readonly bool hasLogPondDimensions =
        MemberCheck.Field<LogPond>("width", typeof(float)) && MemberCheck.Field<LogPond>("length", typeof(float));

    internal static bool HasBulkMembers => hasBulkMembers;
    internal static bool HasPileDimensions => hasPileDimensions;
    internal static bool HasLogPondDimensions => hasLogPondDimensions;

    internal static void RequireRendererCuller() =>
        MemberCheck.Require(hasRendererToken, typeof(RendererCuller), "_cullingToken");

    internal static void RequireManagerSpheres() =>
        MemberCheck.Require(hasManagerSpheres, typeof(CullingManager), "_spheres");

    internal static void RequireManagerQueue() =>
        MemberCheck.Require(hasManagerSpheres && hasManagerNeedsUpdate, typeof(CullingManager), "culling token state");

    internal static void RequireGroupCullers()
    {
        MemberCheck.Require(hasSimpleMembers, "Simple culler members unavailable");
        MemberCheck.Require(
            hasRendererToken && hasSwitcherToken && hasManagerSpheres,
            "Culling registration members unavailable"
        );
        MemberCheck.Require(hasSwitcherState, "Culling radius members unavailable");
    }

    internal static void RequirePartCullingHost()
    {
        MemberCheck.Require(hasSimpleGroup, "Own culling unavailable: Helpers.SimpleCuller._cullingGroup is missing");
        MemberCheck.Require(
            hasRendererList,
            "Own culling unavailable: Helpers.Culling.RendererCuller._cullRenderers is missing"
        );
        MemberCheck.Require(
            hasRendererHost && hasSwitcherHost,
            "Own culling unavailable: culler host members are missing"
        );
        MemberCheck.Require(
            hasManagerSpheres,
            "Own culling unavailable: Helpers.Culling.CullingManager._spheres is missing"
        );
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static BoundingSphere[]? Spheres(CullingManager? manager) => manager != null ? manager._spheres : null;

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void QueueUpdate(CullingManager.Token? token)
    {
        if (token != null && !token.IsRemoved && token.Manager != null)
            token.Manager._needsUpdate.Add(token);
    }

    internal static CullingManager.Token? Token(RendererCuller? culler)
    {
        if (culler == null)
            return null;
        MemberCheck.Require(hasRendererToken, typeof(RendererCuller), "_cullingToken");
        return ReadToken(culler);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static CullingManager.Token? ReadToken(RendererCuller? culler) => culler != null ? culler._cullingToken : null;

    internal static void RefreshRenderer(RendererCuller? culler)
    {
        if (culler != null && Token(culler) != null)
            culler.RequestUpdateCullingPosition();
    }

    internal static Renderer[]? Renderers(RendererCuller? culler) =>
        culler != null && hasRendererList ? ReadRendererList(culler) : null;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static Renderer[]? ReadRendererList(RendererCuller culler) => culler._cullRenderers;

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void SetRenderers(RendererCuller culler, Renderer[] renderers) => culler._cullRenderers = renderers;

    internal static CullingManagerName ManagerName(RendererCuller culler)
    {
        MemberCheck.Require(hasRendererHost, typeof(RendererCuller), "cullingManagerName");
        return ReadManagerName(culler);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static CullingManagerName ReadManagerName(RendererCuller culler) => culler.cullingManagerName;

    internal static bool IsVisible(RendererCuller culler)
    {
        MemberCheck.Require(hasRendererHost, typeof(RendererCuller), "_cullingState");
        return ReadIsVisible(culler);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool ReadIsVisible(RendererCuller culler) => culler._cullingState == RendererCuller.CullingState.Visible;

    internal static CullingManager.Token? Token(GameObjectCuller? culler)
    {
        if (culler == null)
            return null;
        MemberCheck.Require(hasSwitcherToken, typeof(GameObjectCuller), "_cullingToken");
        return ReadToken(culler);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static CullingManager.Token? ReadToken(GameObjectCuller? culler) => culler != null ? culler._cullingToken : null;

    internal static void RefreshSwitcher(GameObjectCuller? culler)
    {
        if (culler != null && Token(culler) != null)
            culler.RequestUpdateCullingPosition();
    }

    internal static CullingManagerName ManagerName(GameObjectCuller culler)
    {
        MemberCheck.Require(hasSwitcherHost, typeof(GameObjectCuller), "cullingManagerName");
        return ReadManagerName(culler);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static CullingManagerName ReadManagerName(GameObjectCuller culler) => culler.cullingManagerName;

    internal static bool IsDistanceBandMode(GameObjectCuller culler)
    {
        MemberCheck.Require(hasSwitcherHost, typeof(GameObjectCuller), "cullingMode");
        return ReadIsDistanceBandMode(culler);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool ReadIsDistanceBandMode(GameObjectCuller culler) =>
        culler.cullingMode == GameObjectCuller.CullingMode.DistanceBand;

    internal static bool IsVisible(GameObjectCuller culler)
    {
        MemberCheck.Require(hasSwitcherState, typeof(GameObjectCuller), "_cullingState");
        return ReadIsVisible(culler);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool ReadIsVisible(GameObjectCuller culler) => culler._cullingState == GameObjectCuller.CullingState.Visible;

    internal static bool IsNotVisible(GameObjectCuller culler)
    {
        MemberCheck.Require(hasSwitcherState, typeof(GameObjectCuller), "_cullingState");
        return ReadIsNotVisible(culler);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool ReadIsNotVisible(GameObjectCuller culler) =>
        culler._cullingState == GameObjectCuller.CullingState.NotVisible;

    internal static CullingGroup? Group(SimpleCuller? culler) =>
        culler != null && hasSimpleGroup ? ReadSimpleGroup(culler) : null;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static CullingGroup? ReadSimpleGroup(SimpleCuller culler) => culler._cullingGroup;

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static BoundingSphere[]? Spheres(SimpleCuller? culler) => culler != null ? culler._cullingSpheres : null;

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void NotifyTransformChanged(SimpleCuller? culler)
    {
        if (culler != null)
            culler.OnTransformDidChange();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static bool BulkVisible(BulkScenery bulk) => bulk._cullingVisible;

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static CullingManager.Token? BulkToken(BulkScenery? bulk) => bulk != null ? bulk._cullingToken : null;

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static float BulkCullingRadius(BulkScenery bulk) => bulk.GetCullingRadius();

    internal static BulkProfile? BulkProfile(BulkScenery? bulk) =>
        bulk != null && hasBulkProfile ? ReadBulkProfile(bulk) : null;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static BulkProfile? ReadBulkProfile(BulkScenery bulk) => bulk.profile;

    internal static GameObject? PileColliderObject(Pile? pile) =>
        pile != null && hasPileCollider ? ReadPileCollider(pile) : null;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static GameObject? ReadPileCollider(Pile pile) => pile._colliderObject;

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static (float Width, float MaxHeight) PileDimensions(Pile pile) => (pile.width, pile.maxHeight);

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static (float Width, float Length) LogPondDimensions(LogPond pond) => (pond.width, pond.length);
}
