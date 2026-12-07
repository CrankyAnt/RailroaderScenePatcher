// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;

namespace RailroaderScenePatcher.Core.Scene {
    // Time-budgets first-time world reads per pass so slow unrelated work never starves caching.
    public sealed class ReadBudget {
        readonly double limit;
        readonly Func<double> clock;
        double spent;
        // limit and clock() are in milliseconds.
        public ReadBudget(double limit, Func<double> clock) {
            this.limit = limit;
            this.clock = clock ?? throw new ArgumentNullException(nameof(clock));
        }

        public void Begin() => spent = 0;
        public bool Exhausted => spent > limit;
        public double Spent => spent;

        public T Read<T>(Func<T> read) {
            var start = clock();
            try { return read(); }
            finally { spent += Math.Max(0, clock() - start); }
        }
    }
}
