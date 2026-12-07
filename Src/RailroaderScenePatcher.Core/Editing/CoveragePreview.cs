// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;
using RailroaderScenePatcher.Core.Families.Crossings;

namespace RailroaderScenePatcher.Core.Editing {
    // What a crossing coverage edit would do, worked out without changing the file or the scene.
    public sealed class CoveragePreview {
        internal CoveragePreview(
            IReadOnlyList<string> lines, string error, bool unchanged = false, IReadOnlyList<SpanRange> ranges = null) {
            Lines = lines;
            Error = error;
            Unchanged = unchanged;
            Ranges = ranges;
        }

        public IReadOnlyList<SpanRange> Ranges { get; }
        public IReadOnlyList<string> Lines { get; }
        public string Error { get; }
        public bool Unchanged { get; }

        internal static CoveragePreview Failed(string error) => new CoveragePreview(Array.Empty<string>(), error);
    }
}
