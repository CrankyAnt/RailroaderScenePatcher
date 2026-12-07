// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;

namespace RailroaderScenePatcher.Core.Scene {
    // One complex: its anchor and the indices of its members in the group objects it was formed from.
    public sealed class Complex {
        internal Complex(ComplexKind kind, object anchor, IReadOnlyList<int> members, int root) {
            Kind = kind;
            Anchor = anchor;
            Members = members;
            Root = root;
        }

        public ComplexKind Kind { get; }
        public object Anchor { get; }
        public IReadOnlyList<int> Members { get; }
        // Top scene object with parts (-1 if none); represents the group beyond GroupDistance and hides among parts closer in.
        public int Root { get; }
    }
}
