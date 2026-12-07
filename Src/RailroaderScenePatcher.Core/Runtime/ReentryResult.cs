// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;

namespace RailroaderScenePatcher.Core.Runtime {
    public sealed class ReentryResult {
        internal ReentryResult(int retained, int released, IReadOnlyList<string> failures) {
            Retained = retained;
            Released = released;
            Failures = failures;
        }

        public int Retained { get; }
        public int Released { get; }
        // Failed releases keep their targets recorded so the next load attempt retries them.
        public IReadOnlyList<string> Failures { get; }
    }
}
