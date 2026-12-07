// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;

namespace RailroaderScenePatcher.Core.Scene {
    // Triggers frame diagnostics once per stationary camera rest and focus set, keeping them off moving frames.
    // The focus set matches item by item by reference, so a caller may refill the same list each frame.
    public sealed class ObservationPace {
        double[] last = Array.Empty<double>();
        double[] observed;
        object[] observedSet = Array.Empty<object>();

        public bool Due(IReadOnlyList<double> view, IReadOnlyList<object> set) {
            if (!Same(last, view)) {
                if (last.Length != view.Count) last = new double[view.Count];
                for (var i = 0; i < last.Length; i++) last[i] = view[i];
                return false;
            }
            if (observed != null && SameSet(set) && Same(observed, view)) return false;
            observed = view.ToArray();
            observedSet = set?.ToArray() ?? Array.Empty<object>();
            return true;
        }

        bool SameSet(IReadOnlyList<object> set) {
            if ((set?.Count ?? 0) != observedSet.Length) return false;
            for (var i = 0; i < observedSet.Length; i++) {
                if (!ReferenceEquals(set[i], observedSet[i])) return false;
            }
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
