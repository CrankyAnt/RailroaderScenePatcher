// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
namespace RailroaderScenePatcher.Core.Scene {
    // A scene object's category and kind; Recognised is false for Unclassified.
    public sealed class SceneClass {
        internal SceneClass(string category, string kind, bool recognised = true) {
            Category = category;
            Kind = kind;
            Recognised = recognised;
        }

        public string Category { get; }
        public string Kind { get; }
        public bool Recognised { get; }

        public override string ToString() => Kind == null ? Category : $"{Category} / {Kind}";
    }
}
