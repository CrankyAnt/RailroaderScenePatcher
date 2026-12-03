// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Reflection;
using RailroaderScenePatcher.Core;

namespace RailroaderScenePatcher {
    // Native members of the game's culling that several capabilities read.
    internal static class NativeCulling {
        // The culling spheres of a culling manager, looked up on each read; null when the game lacks them.
        internal static FieldInfo ManagerSpheres => Native.Type(CullerTypes.CullingManager)?.GetField("_spheres", Native.Flags);

        internal static FieldInfo RendererToken(Type culler) => culler.GetField("_cullingToken", Native.Flags)
            ?? throw new MissingFieldException(culler.FullName, "_cullingToken");

        internal static void RefreshRenderer(object culler, FieldInfo token) {
            // OnEnable registers the first sphere at the current transform. Before then there is no sphere to move.
            if (token.GetValue(culler) != null) Native.Call(culler, "RequestUpdateCullingPosition");
        }
    }
}
