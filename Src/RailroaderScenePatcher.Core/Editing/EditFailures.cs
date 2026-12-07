// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Editing {
    // Turns the exception that stopped an edit into what the edit's outcome reports.
    internal static class EditFailures {
        // An exception that isn't an attempt failure is a refusal: the edit changed nothing.
        internal static void Record(Outcome outcome, Exception e) {
#if SCENE_PATCHER_FAULTS
            FaultInjection.EndAttempt();
#endif
            outcome.Error = PatcherLog.Reason(e);
            var attempt = e as AttemptFailure;
            outcome.Failure = attempt?.Kind ?? FailureKind.Refused;
            if (attempt == null) return;
            outcome.Remaining = attempt.Remaining;
            outcome.WasGuarded = attempt.WasGuarded;
        }

        // A failure of an edit that reached the scene; its message ends with the reason of the cause.
        internal static AttemptFailure WithReason(
            FailureKind kind, string message, Exception cause, IReadOnlyList<string> left = null) =>
            new AttemptFailure(kind, message + PatcherLog.Reason(cause), left);
    }
}
