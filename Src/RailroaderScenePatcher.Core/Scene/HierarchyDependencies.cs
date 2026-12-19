// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core.Scene;

internal static class HierarchyDependencies
{
    internal static bool IsOutput(bool createdAtRuntime, bool belowOutputContainer) =>
        createdAtRuntime || belowOutputContainer;

    internal static bool BelowContainer<T>(T? node, IEnumerable<T?>? containers, Func<T, T?> parent)
        where T : class
    {
        var held = (containers ?? Enumerable.Empty<T?>()).OfType<T>().ToArray();
        if (node == null || held.Length == 0 || held.Contains(node))
            return false;
        for (var up = parent(node); up != null; up = parent(up))
            if (held.Contains(up))
                return true;
        return false;
    }

    internal static bool IsRuntimeComponent(string typeName) =>
        typeName == "Helpers.Animation.PlayableGraphAnimatorAdapter";

    internal const string GeneratedPad = "The game rebuilds the pad and its visibility bounds from its track location";
}
