// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using AssetPack.Runtime;
using Audio;
using BezierCurveMesh;
using Core;
using Helpers.Culling;
using Track;
using Track.Crossings;
using UnityEngine;

namespace RailroaderScenePatcher.Railroader;

internal static class CrossingAccess
{
    static readonly bool hasBellPlayer = MemberCheck.Field<GradeCrossingController>(
        "_bellPlayer",
        typeof(IntegerLoopingPlayer)
    );
    static readonly bool hasAudioLoadReference = MemberCheck.Field<GradeCrossingController>(
        "_audioLoadReference",
        typeof(LoadedAssetReference<AudioClip>)
    );
    static readonly string? defaultCrossingBellIdentifier = MemberCheck.StringLiteral<GradeCrossingController>(
        "DefaultCrossingBellIdentifier"
    );
    static readonly string? keyLights = MemberCheck.StringLiteral<GradeCrossingController>("KeyLights");
    static readonly string? keyGates = MemberCheck.StringLiteral<GradeCrossingController>("KeyGates");

    static readonly IReadOnlyList<string> missingPadMembers = MemberCheck.Missing(
        MemberCheck.MissingMethod<TrackCurveMeshBuilder>("GetCurves", typeof(List<BezierCurve>)),
        MemberCheck.MissingField<TrackCurveMeshBuilder>("width", typeof(float)),
        MemberCheck.MissingField<TrackCurveMeshBuilder>("_marker", typeof(TrackMarker)),
        MemberCheck.MissingField<CurveMeshBuilderBase>("_renderers", typeof(Renderer[])),
        MemberCheck.MissingField<CurveMeshBuilderBase>("_cullingToken", typeof(CullingManager.Token)),
        MemberCheck.MissingField<CurveMeshBuilderBase>("_boundsCenterLocal", typeof(Vector3)),
        MemberCheck.MissingField<CurveMeshBuilderBase>("_boundsRadius", typeof(float)),
        MemberCheck.MissingField<CurveMeshBuilderBase>("meshContainer", typeof(Transform)),
        MemberCheck.MissingField<CurveMeshBuilderBase>("meshProfile", typeof(CurveMeshProfile))
    );
    static readonly bool hasPadMembers = missingPadMembers.Count == 0;
    static readonly bool hasPadPreviewMembers =
        MemberCheck.Method<TrackCurveMeshBuilder>(
            "GetCurvesFromLocation",
            typeof(List<BezierCurve>),
            typeof(Location),
            typeof(float)
        ) && MemberCheck.Method<CurveMeshBuilderBase>("Generate", null, typeof(List<BezierCurve>));

    internal static bool HasBellPlayer => hasBellPlayer;

    internal static string DefaultCrossingBellId =>
        defaultCrossingBellIdentifier
        ?? throw new MissingFieldException(typeof(GradeCrossingController).FullName, "DefaultCrossingBellIdentifier");

    internal static string[]? EquipmentKeys =>
        keyLights != null && keyGates != null ? new[] { keyLights, keyGates } : null;

    internal static string? EquipmentUnavailable()
    {
        if (!hasBellPlayer)
            return "Track.Crossings.GradeCrossingController._bellPlayer is missing";
        if (keyLights == null || keyGates == null)
            return "the lights and gates keys of Track.Crossings.GradeCrossingController are missing";
        return null;
    }

    internal static void RequireBellMembers()
    {
        MemberCheck.Require(hasBellPlayer, typeof(GradeCrossingController), "_bellPlayer");
        MemberCheck.Require(hasAudioLoadReference, typeof(GradeCrossingController), "_audioLoadReference");
        MemberCheck.Require(
            defaultCrossingBellIdentifier != null,
            typeof(GradeCrossingController),
            "DefaultCrossingBellIdentifier"
        );
    }

    internal static IntegerLoopingPlayer? BellPlayer(GradeCrossingController? controller) =>
        controller != null && hasBellPlayer ? ReadBellPlayer(controller) : null;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static IntegerLoopingPlayer? ReadBellPlayer(GradeCrossingController controller) => controller._bellPlayer;

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static LoadedAssetReference<AudioClip>? AudioLoadReference(GradeCrossingController? controller) =>
        controller != null ? controller._audioLoadReference : null;

    internal static MethodInfo VirtualAudioSourceStopMethod()
    {
        var type = typeof(IAudioSource).Assembly.GetType("Audio.VirtualAudioSource", false)
            ?? throw new MissingMemberException("Audio.VirtualAudioSource");
        return HarmonyHost.Method(type, nameof(IAudioSource.Stop));
    }

    internal static void RequirePadBuilderMembers() =>
        MemberCheck.Require(
            hasPadMembers,
            "The following crossing pad builder members are missing or have a different type in this game build: "
                + String.Join(", ", missingPadMembers)
        );

    internal static void RequirePadPreviewMembers()
    {
        if (!hasPadPreviewMembers)
            throw new InvalidOperationException("This game build can't preview a crossing pad.");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static List<BezierCurve> GetCurves(TrackCurveMeshBuilder builder) => builder.GetCurves();

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static List<BezierCurve> GetCurvesFromLocation(Location location, float radius) =>
        TrackCurveMeshBuilder.GetCurvesFromLocation(location, radius);

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void GenerateCurves(CurveMeshBuilderBase builder, List<BezierCurve> curves) =>
        builder.Generate(curves);

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static float Width(TrackCurveMeshBuilder builder) => builder.width;

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void SetWidth(TrackCurveMeshBuilder builder, float value) => builder.width = value;

    internal static Renderer[]? Renderers(CurveMeshBuilderBase? builder) =>
        builder != null && hasPadMembers ? ReadRenderers(builder) : null;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static Renderer[]? ReadRenderers(CurveMeshBuilderBase builder) => builder._renderers;

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void SetRenderers(CurveMeshBuilderBase builder, Renderer[]? renderers) =>
        builder._renderers = renderers;

    internal static void KeepWithoutMesh(CurveMeshBuilderBase builder) =>
        SetRenderers(builder, Array.Empty<Renderer>());

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static CullingManager.Token? CullingToken(CurveMeshBuilderBase? builder) =>
        builder != null ? builder._cullingToken : null;

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static Vector3 BoundsCenterLocal(CurveMeshBuilderBase builder) => builder._boundsCenterLocal;

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void SetBoundsCenterLocal(CurveMeshBuilderBase builder, Vector3 value) =>
        builder._boundsCenterLocal = value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static float BoundsRadius(CurveMeshBuilderBase builder) => builder._boundsRadius;

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void SetBoundsRadius(CurveMeshBuilderBase builder, float value) => builder._boundsRadius = value;

    internal static Transform? MeshContainer(CurveMeshBuilderBase? builder) =>
        builder != null && hasPadMembers ? ReadMeshContainer(builder) : null;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static Transform? ReadMeshContainer(CurveMeshBuilderBase builder) => builder.meshContainer;

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void SetMeshContainer(CurveMeshBuilderBase builder, Transform value) =>
        builder.meshContainer = value;

    internal static CurveMeshProfile? MeshProfile(CurveMeshBuilderBase? builder) =>
        builder != null && hasPadMembers ? ReadMeshProfile(builder) : null;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static CurveMeshProfile? ReadMeshProfile(CurveMeshBuilderBase builder) => builder.meshProfile;
}
