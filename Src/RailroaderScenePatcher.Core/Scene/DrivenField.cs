// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
namespace RailroaderScenePatcher.Core.Scene {
    // A component field that references a transform the game drives every frame.
    public sealed class DrivenField {
        internal DrivenField(string component, string field) {
            Component = component;
            Field = field;
        }

        public string Component { get; }
        public string Field { get; }
    }
}
