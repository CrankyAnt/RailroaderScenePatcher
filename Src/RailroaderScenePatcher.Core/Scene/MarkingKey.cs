// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System;

namespace RailroaderScenePatcher.Core.Scene {
    // Keyed by object handle, part references, uncut references, and family for geometry cache lookups.
    public readonly struct MarkingKey : IEquatable<MarkingKey> {
        readonly object handle;
        readonly IReadOnlyList<object> parts, uncut;
        readonly string family;

        public MarkingKey(object handle, IReadOnlyList<object> parts, IReadOnlyList<object> uncut, string family) {
            this.handle = handle;
            this.parts = parts;
            this.uncut = uncut;
            this.family = family;
        }

        public object Handle => handle;

        public bool Equals(MarkingKey other) {
            var sameObject = ReferenceEquals(handle, other.handle) && string.Equals(family, other.family, StringComparison.Ordinal);
            return sameObject && Same(parts, other.parts) && Same(uncut, other.uncut);
        }

        public override bool Equals(object obj) => obj is MarkingKey other && Equals(other);

        public override int GetHashCode() {
            unchecked {
                var hash = handle == null ? 0 : RuntimeHelpers.GetHashCode(handle);
                hash = hash * 31 + (family == null ? 0 : StringComparer.Ordinal.GetHashCode(family));
                hash = hash * 31 + (parts?.Count ?? -1);
                return hash * 31 + (uncut?.Count ?? -1);
            }
        }

        static bool Same(IReadOnlyList<object> a, IReadOnlyList<object> b) {
            if (a == null || b == null) return a == null && b == null;
            if (a.Count != b.Count) return false;
            for (var i = 0; i < a.Count; i++) {
                if (!ReferenceEquals(a[i], b[i])) return false;
            }
            return true;
        }
    }
}
