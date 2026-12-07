// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;

namespace RailroaderScenePatcher.Core.Scene {
    // One component of an inspected object, with the references other objects hold to it.
    internal sealed class HierarchyComponent {
        internal HierarchyComponent(string label, bool? enabled, bool generated, IEnumerable<string> incoming = null) {
            Label = label;
            Enabled = enabled;
            Generated = generated;
            Incoming = incoming ?? new string[0];
        }

        internal string Label { get; }
        internal bool? Enabled { get; }
        internal bool Generated { get; }
        internal IEnumerable<string> Incoming { get; }
    }
}
