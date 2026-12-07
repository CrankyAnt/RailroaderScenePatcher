// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Diagnostics;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.World {
    // Spreads the first reading of the world over several passes. A budgeted pass postpones the readings it has no time
    // left for, so filling the caches never stalls a frame; an unbudgeted pass reads everything it needs.
    internal sealed class ReadPacing {
        const double BudgetMs = 4;
        static readonly Stopwatch clock = Stopwatch.StartNew();

        readonly ReadBudget budget = new ReadBudget(BudgetMs, Now);
        double passStart;
        bool budgeted = true;

        // Set by any reading the pass postponed. Only a full Draw pass resets and reads it.
        internal bool Incomplete;

        internal ReadBudget Budget => budget;
        internal bool Budgeted => budgeted;
        internal bool ReadsOverBudget => budget.Exhausted;
        // The pass spent its time, either on readings or on anything else.
        internal bool Exhausted => budget.Exhausted || Now() - passStart > BudgetMs;
        // The pass postpones a reading it has not made before.
        internal bool Postpones => budgeted && Exhausted;

        internal void Begin(bool budgeted) {
            budget.Begin();
            this.budgeted = budgeted;
            passStart = Now();
        }

        internal T Read<T>(Func<T> read) => budget.Read(read);

        static double Now() => clock.Elapsed.TotalMilliseconds;
    }
}
