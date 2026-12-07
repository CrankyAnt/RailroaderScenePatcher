// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;

namespace RailroaderScenePatcher.Core.Runtime {
    // Desired or observed state; null members are left untouched on apply.
    public sealed class ObjectState {
        public ObjectState(Placement placement, bool? active) : this(placement, active, null) { }

        public ObjectState(Placement placement, bool? active, MarkerBinding marker) : this(placement, active, marker, null) { }

        public ObjectState(
            Placement placement, bool? active, MarkerBinding marker, CrossingCoverage coverage, StarterSetting starter = null,
            string crossingBell = null) {
            Placement = placement;
            Active = active;
            Marker = marker;
            Coverage = coverage;
            Starter = starter;
            CrossingBell = crossingBell;
        }

        public Placement Placement { get; private set; }
        public bool? Active { get; }
        public MarkerBinding Marker { get; private set; }
        // Mod coverage lists only explicit overrides; observed coverage lists every circuit of the crossing.
        public CrossingCoverage Coverage { get; }
        public string CrossingBell { get; }
        public StarterSetting Starter { get; }
        public ConstructionSegments Segments { get; private set; }
        public string MarkerId { get; private set; }
        public double? PadLength { get; private set; }
        // Distinguishes a modification overlay (LeavesActivity=true, keeps prior disables) from a complete desired state
        // (null Active restores group activity).
        public bool LeavesActivity { get; private set; }

        // The state under a modification with the modification laid over it; members the modification leaves null keep
        // their value from the state under it.
        internal static ObjectState Overlay(ObjectState under, ObjectState mod) {
            var coverage = CrossingCoverage.Overlay(under.Coverage, mod.Coverage);
            var starter = StarterSetting.Overlay(under.Starter, mod.Starter);
            var placement = mod.Placement ?? under.Placement;
            var bell = mod.CrossingBell ?? under.CrossingBell;
            var overlaid = new ObjectState(placement, mod.Active ?? under.Active, mod.Marker ?? under.Marker, coverage, starter, bell);
            return overlaid
                .WithSegments(ConstructionSegments.Overlay(under.Segments, mod.Segments))
                .WithMarkerId(mod.MarkerId ?? under.MarkerId)
                .WithPadLength(mod.PadLength ?? under.PadLength);
        }

        internal ObjectState At(Placement placement) {
            var copy = Clone();
            copy.Placement = placement;
            return copy;
        }

        internal ObjectState WithMarker(MarkerBinding marker) {
            var copy = Clone();
            copy.Marker = marker;
            return copy;
        }

        public ObjectState WithSegments(ConstructionSegments segments) {
            var copy = Clone();
            copy.Segments = segments;
            return copy;
        }

        public ObjectState WithMarkerId(string markerId) {
            var copy = Clone();
            copy.MarkerId = markerId;
            return copy;
        }

        public ObjectState WithPadLength(double? length) {
            var copy = Clone();
            copy.PadLength = length;
            return copy;
        }

        public ObjectState LeavingActivity() {
            var copy = Clone();
            copy.LeavesActivity = true;
            return copy;
        }

        ObjectState Clone() => (ObjectState)MemberwiseClone();
    }
}
