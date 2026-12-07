// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Session;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    // Reads a group or crossing whose objects may be unreadable; a failure skips the group and logs one diagnostic per root.
    internal static class GroupReads {
        static readonly GroupSkips groupSkips = new GroupSkips(PatcherLog.Debug);

        static string GroupPath(GameObject root) => root == null ? null : $"{root.scene.name}/{SceneHierarchy.PathOf(root.transform)}";

        internal static void Skip(GameObject root, string reason) => groupSkips.Skip(GroupPath(root), reason);

        internal static T Read<T>(GameObject root, Func<T> read) where T : class => groupSkips.Read(() => GroupPath(root), read);

        // Reads the parts of the group or crossing at root; a failure skips them and logs one diagnostic.
        internal static void ReadParts(Transform root, Action read) => groupSkips.ReadParts(() => GroupPath(root.gameObject), read);
    }
}
