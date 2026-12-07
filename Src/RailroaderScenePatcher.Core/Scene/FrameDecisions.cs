// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Scene {
    // The frame decisions an object frame reports per box, for the diagnostic output.
    internal static class FrameDecisions {
        internal static string NotUsed(BoxNote note) => $"{note.Box.Name}: Not used for the frame because {note.Reason}.";

        internal static string Invalid(string name) => $"{name}: Can't draw a frame because the object or camera position is invalid.";

        internal static string Spread(string name) =>
            $"{name}: Can't draw a frame because the gaps between sets of boxes exceed {ShownNumber.Text(BoxFitting.SpreadGap)} m.";

        internal static string TooFar(string name, double distance) =>
            $"{name}: Used for the marker, but too far away for a frame at {ShownNumber.Text(distance)} m.";

        internal static string Buried(string name) => $"{name}: Part of the object, but below the surface and outside the frame.";

        internal static string Projected(string name, bool hasPoints, bool finite) => $"{name}: {Outcome(hasPoints, finite)}";

        static string Outcome(bool hasPoints, bool finite) {
            if (hasPoints) return "used";
            return finite ? "outside view" : "invalid screen position";
        }
    }
}
