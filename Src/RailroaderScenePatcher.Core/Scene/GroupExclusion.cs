// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using RailroaderScenePatcher.Core.Editing;

namespace RailroaderScenePatcher.Core.Scene {
    // A component anywhere in a group's serialized hierarchy that makes the group inspection-only.
    public sealed class GroupExclusion {
        internal GroupExclusion(string component, string reason, RefusalCode refusalCode) {
            Component = component;
            Reason = reason;
            RefusalCode = refusalCode;
        }

        public string Reason { get; }
        public RefusalCode RefusalCode { get; }
        public string Component { get; }
    }
}
