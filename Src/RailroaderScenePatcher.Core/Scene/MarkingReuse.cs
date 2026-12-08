// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace RailroaderScenePatcher.Core.Scene {
    // Reuses marking geometry while camera numbers stay within Tolerance, inputs match by reference, and age < limit.
    // Incomplete passes keep a shorter age so deferred reads continue on subsequent frames.
    public sealed class MarkingReuse {
        public const double Tolerance = 1e-6;
        readonly int maxAge, incompleteAge;
        double[] view = Array.Empty<double>();
        object[] inputs = Array.Empty<object>();
        int frame, age;
        bool kept;

        public MarkingReuse(int maxAge, int incompleteAge = 0) {
            if (maxAge <= 0) throw new ArgumentOutOfRangeException(nameof(maxAge));
            if (incompleteAge < 0 || incompleteAge > maxAge) throw new ArgumentOutOfRangeException(nameof(incompleteAge));
            this.maxAge = maxAge;
            this.incompleteAge = incompleteAge;
        }

        public bool Reuses(IReadOnlyList<double> currentView, IReadOnlyList<object> currentInputs, int currentFrame) {
            var fresh = kept && currentFrame - frame < age && currentFrame >= frame;
            if (!fresh) return false;
            var sameShape = currentView != null && currentView.Count == view.Length
                && currentInputs != null && currentInputs.Count == inputs.Length;
            return sameShape && SameView(currentView) && SameItems(currentInputs, inputs);
        }

        public void Keep(IReadOnlyList<double> currentView, IReadOnlyList<object> currentInputs, int currentFrame, bool complete) {
            age = complete ? maxAge : incompleteAge;
            kept = age > 0;
            if (!kept) return;
            view = Refill(view, currentView);
            inputs = Refill(inputs, currentInputs);
            frame = currentFrame;
        }

        public void Forget() {
            kept = false;
        }

        bool SameView(IReadOnlyList<double> currentView) {
            for (var i = 0; i < view.Length; i++) {
                var near = Math.Abs(currentView[i] - view[i]) <= Tolerance * (1 + Math.Abs(view[i]));
                if (!near) return false;
            }
            return true;
        }

        // Whether both lists hold the same objects in the same order, compared by reference.
        internal static bool SameItems(IReadOnlyList<object> a, IReadOnlyList<object> b) {
            if (a.Count != b.Count) return false;
            for (var i = 0; i < a.Count; i++) {
                if (!ReferenceEquals(a[i], b[i])) return false;
            }
            return true;
        }

        // Copies the source into the kept array, which is replaced only when its length differs.
        internal static T[] Refill<T>(T[] kept, IReadOnlyList<T> source) {
            var target = kept.Length == source.Count ? kept : new T[source.Count];
            for (var i = 0; i < target.Length; i++) target[i] = source[i];
            return target;
        }
    }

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
            return MarkingReuse.SameItems(a, b);
        }
    }

    // Bounded geometry cache; clears completely past limit so entries never grow without bound.
    public sealed class KeptGeometry<T> {
        readonly Dictionary<MarkingKey, T> kept = new Dictionary<MarkingKey, T>();
        readonly int limit;

        public KeptGeometry(int limit) {
            if (limit <= 0) throw new ArgumentOutOfRangeException(nameof(limit));
            this.limit = limit;
        }

        public int Count => kept.Count;

        public bool TryGet(MarkingKey key, out T value) => kept.TryGetValue(key, out value);

        public void Keep(MarkingKey key, T value) {
            if (!kept.ContainsKey(key) && kept.Count >= limit) kept.Clear();
            kept[key] = value;
        }

        public void Remove(MarkingKey key) {
            kept.Remove(key);
        }

        public void Clear() {
            kept.Clear();
        }

        public void RemoveWhere(Func<object, bool> gone) {
            var dropped = new List<MarkingKey>();
            foreach (var key in kept.Keys) {
                if (gone(key.Handle)) dropped.Add(key);
            }
            foreach (var key in dropped) kept.Remove(key);
        }
    }

    // Triggers frame diagnostics once per stationary camera rest and focus set, keeping them off moving frames.
    // The focus set matches item by item by reference, so a caller may refill the same list each frame.
    public sealed class ObservationPace {
        double[] last = Array.Empty<double>();
        double[] observed;
        object[] observedSet = Array.Empty<object>();

        public bool Due(IReadOnlyList<double> view, IReadOnlyList<object> set) {
            if (!Same(last, view)) {
                last = MarkingReuse.Refill(last, view);
                return false;
            }
            var sameSet = MarkingReuse.SameItems(set ?? Array.Empty<object>(), observedSet);
            if (observed != null && sameSet && Same(observed, view)) return false;
            observed = view.ToArray();
            observedSet = set?.ToArray() ?? Array.Empty<object>();
            return true;
        }

        static bool Same(double[] kept, IReadOnlyList<double> view) {
            if (view == null || kept.Length != view.Count || kept.Length == 0) return false;
            for (var i = 0; i < kept.Length; i++) {
                if (!view[i].Equals(kept[i])) return false;
            }
            return true;
        }
    }
}
