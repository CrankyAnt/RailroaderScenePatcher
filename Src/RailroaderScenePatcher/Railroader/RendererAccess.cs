// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Reflection;
using UnityEngine;

namespace RailroaderScenePatcher.Railroader;

internal static class RendererAccess {
    static readonly PropertyInfo? batchRoot = typeof(Renderer).GetProperty("staticBatchRootTransform", HarmonyHost.AllFlags);

    internal static bool HasStaticBatchRoot => batchRoot != null;

    internal static Transform? StaticBatchRoot(Renderer renderer) => batchRoot?.GetValue(renderer, null) as Transform;
}
