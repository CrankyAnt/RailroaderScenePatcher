// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
namespace RailroaderScenePatcher.Core.Scene {
    // Which track spans the inventory lists, and which of them get an outliner row.
    public static class TrackSpanListing {
        public const string CrossingCoverageRoot = "CrankyAnt Scene Patcher crossing coverage";

        // Runtime ops-data spans are not serialized and stay out of the inventory; serialized and patcher-added crossing spans
        // enter it.
        public static bool SpanListed(bool serialized, bool patcherOwned, bool crossingHeld) => serialized || patcherOwned || crossingHeld;

        // Track spans stay in the inventory for crossing coverage, but get no outliner row, marker or world selection candidate:
        // the modder reaches a detection span only through its controller's circuits.
        public static bool SpanWithoutRow(SceneObservation row) => row?.Family == SceneFamilies.TrackSpan;
    }
}
