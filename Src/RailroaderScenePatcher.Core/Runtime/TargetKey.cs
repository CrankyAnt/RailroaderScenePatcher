// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
namespace RailroaderScenePatcher.Core.Runtime {
    public sealed class TargetKey {
        // Matches any key so unavailable-capability placeholders fail with their build reason rather than key mismatch.
        public static readonly TargetKey Any = new TargetKey(null, null);

        public TargetKey(string markerId, double[] mapPosition) {
            MarkerId = markerId;
            MapPosition = mapPosition;
        }

        public string MarkerId { get; }
        public double[] MapPosition { get; }
    }
}
