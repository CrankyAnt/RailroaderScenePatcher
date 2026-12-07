// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;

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
            return sameShape && SameView(currentView) && SameInputs(currentInputs);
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

        bool SameInputs(IReadOnlyList<object> currentInputs) {
            for (var i = 0; i < inputs.Length; i++) {
                if (!ReferenceEquals(currentInputs[i], inputs[i])) return false;
            }
            return true;
        }

        // Copies the source into the kept array, which is replaced only when its length differs.
        static T[] Refill<T>(T[] kept, IReadOnlyList<T> source) {
            var target = kept.Length == source.Count ? kept : new T[source.Count];
            for (var i = 0; i < target.Length; i++) target[i] = source[i];
            return target;
        }
    }
}
