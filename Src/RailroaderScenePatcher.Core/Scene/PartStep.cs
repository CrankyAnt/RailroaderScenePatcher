// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
namespace RailroaderScenePatcher.Core.Scene {
    // What the part walk decides for one child object, and how it walks on below it.
    internal readonly struct PartStep {
        PartStep(PartDisposition disposition, string reason, bool descends, string ruleBelow) {
            Disposition = disposition;
            Reason = reason;
            Descends = descends;
            RuleBelow = ruleBelow;
        }

        internal static readonly PartStep Part = new PartStep(PartDisposition.Part, null, true, null);
        internal static readonly PartStep ExistingFamily = new PartStep(PartDisposition.ExistingFamily, null, false, null);

        internal PartDisposition Disposition { get; }
        internal string Reason { get; }
        internal bool Descends { get; }
        // The rule every object below inherits, or null when each object below is judged on its own.
        internal string RuleBelow { get; }

        // Not listed, and nothing below is walked.
        internal static PartStep Stop(string reason) => new PartStep(PartDisposition.NotListed, reason, false, null);

        // Not listed, and every object below inherits the reason.
        internal static PartStep Inherited(string reason) => new PartStep(PartDisposition.NotListed, reason, true, reason);

        // Not listed, and the objects below are judged on their own.
        internal static PartStep Wrapper(string reason) => new PartStep(PartDisposition.NotListed, reason, true, null);
    }
}
