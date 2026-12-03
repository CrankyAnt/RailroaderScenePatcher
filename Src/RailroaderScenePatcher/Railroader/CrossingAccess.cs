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

namespace RailroaderScenePatcher {
    // JIT-isolated access to non-public grade-crossing, bell, and crossing-pad builder members (ADR 0004).
    internal static class CrossingAccess {
        const BindingFlags Flags = HarmonyHost.AllFlags;

        static readonly bool hasBellPlayer = typeof(GradeCrossingController).GetField("_bellPlayer", Flags)?.FieldType == typeof(IntegerLoopingPlayer);
        static readonly bool hasAudioLoadReference = typeof(GradeCrossingController).GetField("_audioLoadReference", Flags)?.FieldType == typeof(LoadedAssetReference<AudioClip>);
        static readonly string defaultCrossingBellIdentifier = ReadLiteral(typeof(GradeCrossingController), "DefaultCrossingBellIdentifier");
        static readonly string keyLights = ReadLiteral(typeof(GradeCrossingController), "KeyLights");
        static readonly string keyGates = ReadLiteral(typeof(GradeCrossingController), "KeyGates");

        static readonly bool hasPadMembers = CheckPadMembers();
        static readonly bool hasPadPreviewMembers = CheckPadPreviewMembers();

        static string ReadLiteral(Type type, string name) {
            var field = type.GetField(name, Flags);
            return field != null && field.IsLiteral && field.GetRawConstantValue() is string value && value.Length != 0 ? value : null;
        }

        static bool CheckPadMembers() {
            var pad = typeof(TrackCurveMeshBuilder);
            var baseType = typeof(CurveMeshBuilderBase);
            return HarmonyHost.FindMethod(pad, "GetCurves")?.ReturnType == typeof(List<BezierCurve>)
                && pad.GetField("width", Flags)?.FieldType == typeof(float)
                && pad.GetField("_marker", Flags)?.FieldType == typeof(TrackMarker)
                && baseType.GetField("_renderers", Flags)?.FieldType == typeof(Renderer[])
                && baseType.GetField("_cullingToken", Flags)?.FieldType == typeof(CullingManager.Token)
                && baseType.GetField("_boundsCenterLocal", Flags)?.FieldType == typeof(Vector3)
                && baseType.GetField("_boundsRadius", Flags)?.FieldType == typeof(float)
                && baseType.GetField("meshContainer", Flags)?.FieldType == typeof(Transform)
                && baseType.GetField("meshProfile", Flags)?.FieldType == typeof(CurveMeshProfile);
        }

        static bool CheckPadPreviewMembers() =>
            HarmonyHost.FindMethod(typeof(TrackCurveMeshBuilder), "GetCurvesFromLocation", typeof(Location), typeof(float))?.ReturnType == typeof(List<BezierCurve>)
            && HarmonyHost.FindMethod(typeof(CurveMeshBuilderBase), "Generate", typeof(List<BezierCurve>)) != null;

        // --- GradeCrossingController ---
        internal static bool HasBellPlayer => hasBellPlayer;
        internal static bool HasPadMembers => hasPadMembers;

        internal static string DefaultCrossingBellId =>
            defaultCrossingBellIdentifier ?? throw new MissingFieldException(typeof(GradeCrossingController).FullName, "DefaultCrossingBellIdentifier");

        internal static string[] EquipmentKeys =>
            keyLights != null && keyGates != null ? new[] { keyLights, keyGates } : null;

        internal static string EquipmentUnavailable() {
            if (!hasBellPlayer) return "Track.Crossings.GradeCrossingController._bellPlayer is missing";
            if (keyLights == null || keyGates == null) return "the lights and gates keys of Track.Crossings.GradeCrossingController are missing";
            return null;
        }

        internal static void RequireBellMembers() {
            if (!hasBellPlayer) throw new MissingFieldException(typeof(GradeCrossingController).FullName, "_bellPlayer");
            if (!hasAudioLoadReference) throw new MissingFieldException(typeof(GradeCrossingController).FullName, "_audioLoadReference");
            if (defaultCrossingBellIdentifier == null) throw new MissingFieldException(typeof(GradeCrossingController).FullName, "DefaultCrossingBellIdentifier");
        }

        internal static IntegerLoopingPlayer BellPlayer(GradeCrossingController controller) {
            if (controller == null || !hasBellPlayer) return null;
            return ReadBellPlayer(controller);
        }

        internal static LoadedAssetReference<AudioClip> AudioLoadReference(GradeCrossingController controller) {
            if (controller == null) return null;
            if (!hasAudioLoadReference) throw new MissingFieldException(typeof(GradeCrossingController).FullName, "_audioLoadReference");
            return ReadAudioLoadReference(controller);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static IntegerLoopingPlayer ReadBellPlayer(GradeCrossingController controller) => controller._bellPlayer;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static LoadedAssetReference<AudioClip> ReadAudioLoadReference(GradeCrossingController controller) => controller._audioLoadReference;

        // --- CrossingMastBells Harmony targets ---
        internal static MethodInfo VirtualAudioSourceStopMethod() {
            var type = typeof(IAudioSource).Assembly.GetType("Audio.VirtualAudioSource", false)
                ?? throw new MissingMemberException("Audio.VirtualAudioSource");
            return HarmonyHost.Method(type, nameof(IAudioSource.Stop));
        }

        // --- TrackCurveMeshBuilder / CurveMeshBuilderBase ---
        internal static void RequirePadBuilderMembers() {
            if (!hasPadMembers) throw new MissingMemberException(typeof(TrackCurveMeshBuilder).FullName, "crossing-pad builder members");
        }

        internal static void RequirePadPreviewMembers() {
            if (!hasPadPreviewMembers) throw new InvalidOperationException("This game build can't preview a crossing pad.");
        }

        internal static List<BezierCurve> GetCurves(TrackCurveMeshBuilder builder) {
            if (!hasPadMembers) throw new MissingMethodException(typeof(TrackCurveMeshBuilder).FullName, "GetCurves");
            return CallGetCurves(builder);
        }

        internal static List<BezierCurve> GetCurvesFromLocation(Location location, float radius) {
            if (!hasPadPreviewMembers) throw new InvalidOperationException("This game build can't preview a crossing pad.");
            return CallGetCurvesFromLocation(location, radius);
        }

        internal static void GenerateCurves(CurveMeshBuilderBase builder, List<BezierCurve> curves) {
            if (!hasPadPreviewMembers) throw new InvalidOperationException("This game build can't preview a crossing pad.");
            CallGenerateCurves(builder, curves);
        }

        internal static float Width(TrackCurveMeshBuilder builder) {
            if (!hasPadMembers) throw new MissingFieldException(typeof(TrackCurveMeshBuilder).FullName, "width");
            return ReadWidth(builder);
        }

        internal static void SetWidth(TrackCurveMeshBuilder builder, float value) {
            if (!hasPadMembers) throw new MissingFieldException(typeof(TrackCurveMeshBuilder).FullName, "width");
            WriteWidth(builder, value);
        }

        internal static Renderer[] Renderers(CurveMeshBuilderBase builder) {
            if (builder == null || !hasPadMembers) return null;
            return ReadRenderers(builder);
        }

        internal static void SetRenderers(CurveMeshBuilderBase builder, Renderer[] renderers) {
            if (!hasPadMembers) throw new MissingFieldException(typeof(CurveMeshBuilderBase).FullName, "_renderers");
            WriteRenderers(builder, renderers);
        }

        internal static CullingManager.Token CullingToken(CurveMeshBuilderBase builder) {
            if (builder == null) return null;
            if (!hasPadMembers) throw new MissingFieldException(typeof(CurveMeshBuilderBase).FullName, "_cullingToken");
            return ReadCullingToken(builder);
        }

        internal static Vector3 BoundsCenterLocal(CurveMeshBuilderBase builder) {
            if (!hasPadMembers) throw new MissingFieldException(typeof(CurveMeshBuilderBase).FullName, "_boundsCenterLocal");
            return ReadBoundsCenter(builder);
        }

        internal static void SetBoundsCenterLocal(CurveMeshBuilderBase builder, Vector3 value) {
            if (!hasPadMembers) throw new MissingFieldException(typeof(CurveMeshBuilderBase).FullName, "_boundsCenterLocal");
            WriteBoundsCenter(builder, value);
        }

        internal static float BoundsRadius(CurveMeshBuilderBase builder) {
            if (!hasPadMembers) throw new MissingFieldException(typeof(CurveMeshBuilderBase).FullName, "_boundsRadius");
            return ReadBoundsRadius(builder);
        }

        internal static void SetBoundsRadius(CurveMeshBuilderBase builder, float value) {
            if (!hasPadMembers) throw new MissingFieldException(typeof(CurveMeshBuilderBase).FullName, "_boundsRadius");
            WriteBoundsRadius(builder, value);
        }

        internal static Transform MeshContainer(CurveMeshBuilderBase builder) {
            if (builder == null || !hasPadMembers) return null;
            return ReadMeshContainer(builder);
        }

        internal static void SetMeshContainer(CurveMeshBuilderBase builder, Transform value) {
            if (!hasPadMembers) throw new MissingFieldException(typeof(CurveMeshBuilderBase).FullName, "meshContainer");
            WriteMeshContainer(builder, value);
        }

        internal static CurveMeshProfile MeshProfile(CurveMeshBuilderBase builder) {
            if (builder == null || !hasPadMembers) return null;
            return ReadMeshProfile(builder);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static List<BezierCurve> CallGetCurves(TrackCurveMeshBuilder builder) => builder.GetCurves();

        [MethodImpl(MethodImplOptions.NoInlining)]
        static List<BezierCurve> CallGetCurvesFromLocation(Location location, float radius) => TrackCurveMeshBuilder.GetCurvesFromLocation(location, radius);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void CallGenerateCurves(CurveMeshBuilderBase builder, List<BezierCurve> curves) => builder.Generate(curves);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static float ReadWidth(TrackCurveMeshBuilder builder) => builder.width;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void WriteWidth(TrackCurveMeshBuilder builder, float value) { builder.width = value; }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static Renderer[] ReadRenderers(CurveMeshBuilderBase builder) => builder._renderers;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void WriteRenderers(CurveMeshBuilderBase builder, Renderer[] renderers) { builder._renderers = renderers; }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static CullingManager.Token ReadCullingToken(CurveMeshBuilderBase builder) => builder._cullingToken;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static Vector3 ReadBoundsCenter(CurveMeshBuilderBase builder) => builder._boundsCenterLocal;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void WriteBoundsCenter(CurveMeshBuilderBase builder, Vector3 value) { builder._boundsCenterLocal = value; }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static float ReadBoundsRadius(CurveMeshBuilderBase builder) => builder._boundsRadius;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void WriteBoundsRadius(CurveMeshBuilderBase builder, float value) { builder._boundsRadius = value; }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static Transform ReadMeshContainer(CurveMeshBuilderBase builder) => builder.meshContainer;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void WriteMeshContainer(CurveMeshBuilderBase builder, Transform value) { builder.meshContainer = value; }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static CurveMeshProfile ReadMeshProfile(CurveMeshBuilderBase builder) => builder.meshProfile;
    }
}
