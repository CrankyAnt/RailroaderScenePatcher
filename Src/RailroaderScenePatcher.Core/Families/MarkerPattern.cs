// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using RailroaderScenePatcher.Core.Editing;

namespace RailroaderScenePatcher.Core.Families {
    internal sealed class MarkerShape {
        internal MarkerShape(int markers, bool missingScript, bool milepost, bool padBuilder, string type) {
            Markers = markers; MissingScript = missingScript; Milepost = milepost; PadBuilder = padBuilder; Type = type;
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
            if (shape.Markers != 1) return new Refusal(RefusalCode.Structure, shape.Markers == 0 ? "The object has no track marker" : "The object has several track markers");
            if (shape.MissingScript) return new Refusal(RefusalCode.Structure, "Missing script on the marker object");
            if (shape.Milepost) return new Refusal(RefusalCode.OnMilepost, "Use the milepost's own settings to edit it");
            if (shape.PadBuilder) return new Refusal(RefusalCode.OnCrossingPad, "Edit this marker through its crossing pad");
            if (shape.Type != "Generic") return new Refusal(RefusalCode.Structure, "Only Generic track markers are supported; this marker is " + shape.Type);
            return null;
        }
        internal static string Refusal(MarkerShape shape) => RefusalDetail(shape)?.Detail;
    }
}
