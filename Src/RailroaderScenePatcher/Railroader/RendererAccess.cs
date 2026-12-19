// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Reflection;
using RailroaderScenePatcher.Core.Runtime;
using UnityEngine;

namespace RailroaderScenePatcher.Railroader;

internal static class RendererAccess
{
    const string MissingBatchRoot = "Renderer.staticBatchRootTransform is missing";
    static readonly PropertyInfo? batchRoot = typeof(Renderer).GetProperty(
        "staticBatchRootTransform",
        HarmonyHost.AllFlags
    );

    internal static bool CanReadStaticBatchRoot(out string failure)
    {
        failure = batchRoot == null ? MissingBatchRoot : "";
        return batchRoot != null;
    }

    internal static bool TryStaticBatchRoot(Renderer renderer, out Transform? root, out string failure)
    {
        root = null;
        var getter = batchRoot;
        if (getter == null)
        {
            failure = MissingBatchRoot;
            return false;
        }
        try
        {
            root = getter.GetValue(renderer, null) as Transform;
            failure = "";
            return true;
        }
        catch (TargetInvocationException e)
        {
            failure = PatcherLog.Reason(e, useBaseException: true) ?? "";
            return false;
        }
    }
}
