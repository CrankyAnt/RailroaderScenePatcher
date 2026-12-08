// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Linq;

namespace RailroaderScenePatcher.UI.Window {
    // The inspected object's state in two parts: the badges and the problem count, which a row never shortens,
    // and the kind and plain words, which shorten with an ellipsis. ShortFixed is Fixed with the problem count
    // as a number only. Plain is the same state as tooltip text.
    internal sealed class HeadingState {
        // Two spaces between badges keep CHANGED, the problem count and Inactive beside the switch at the narrowest inspector.
        internal const string Gap = "  ";

        internal string Kind;
        internal string Fixed;
        internal string ShortFixed;
        internal string Rest;
        internal string Plain;

        internal string RestWith(bool kind) => Joined(kind ? Kind : null, Rest);

        internal string Badges(bool shortProblems) => Joined(shortProblems ? ShortFixed : Fixed, Rest);

        static string Joined(params string[] parts) => String.Join(Gap, parts.Where(part => !String.IsNullOrEmpty(part)));
    }
}
