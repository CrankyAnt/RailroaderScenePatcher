// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using RailroaderScenePatcher.Core.Editing;

namespace RailroaderScenePatcher.Core.Families {
    internal sealed class MarkerShape {
        internal MarkerShape(int markers, bool missingScript, bool milepost, bool padBuilder, string type) {
            Markers = markers;
            MissingScript = missingScript;
            Milepost = milepost;
            PadBuilder = padBuilder;
            Type = type;
        }
        internal int Markers { get; }
        internal bool MissingScript { get; }
        internal bool Milepost { get; }
        internal bool PadBuilder { get; }
        internal string Type { get; }
    }
    // Covers Generic markers (including whistle signs in crossings) while excluding mileposts and Crossing-type pad markers.
    internal static class MarkerPattern {
        internal static Refusal RefusalDetail(MarkerShape shape) {
            if (shape.Markers != 1) return new Refusal(RefusalCode.Structure, MarkerCountProblem(shape.Markers));
            if (shape.MissingScript) return new Refusal(RefusalCode.Structure, "The marker object is missing a script");
            if (shape.Milepost) return new Refusal(RefusalCode.OnMilepost, "Edit this marker through its milepost");
            if (shape.PadBuilder) return new Refusal(RefusalCode.OnCrossingPad, "Edit this marker through its crossing pad");
            if (shape.Type != "Generic")
                return new Refusal(RefusalCode.Structure, $"Only Generic track markers are supported; this marker is {shape.Type}");
            return null;
        }

        static string MarkerCountProblem(int markers) =>
            markers == 0 ? "The object has no track marker" : "The object has several track markers";
    }
}
