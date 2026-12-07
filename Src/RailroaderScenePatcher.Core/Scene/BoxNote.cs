// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT

namespace RailroaderScenePatcher.Core.Scene {
    // Why a box is left out of its object's frame, for the frame decisions.
    internal readonly struct BoxNote {
        internal BoxNote(ObjectMarkingBox box, string reason) {
            Box = box;
            Reason = reason;
        }

        internal ObjectMarkingBox Box { get; }
        internal string Reason { get; }
    }
}
