// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Scene {
    // What the patcher tells about the culling of moved parts.
    public static class PartCullingMessages {
        public const string PartCullingDependency = "Culling and colliders move with the part. A part moved outside the sphere of "
            + "a culler above it keeps its own culling, and that culler keeps its radius.";

        public static string CullingUpdateFailure(string group) {
            var parts = String.IsNullOrEmpty(group) ? "moved parts" : $"moved parts of {group}";
            return $"The patcher couldn't update visibility for {parts}. {PatcherLog.ReportToAuthor}";
        }

        public static string LeftoverWrapper(string culler) => $"Released visibility rules for game culler {culler}. Another component "
            + "had already replaced the game's visibility handler, so that handler stays in use.";
    }
}
