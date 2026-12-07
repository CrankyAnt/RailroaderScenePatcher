// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using UnityEngine;

namespace RailroaderScenePatcher.Families.Crossings {
    // WholeMove moves crossbucks with the crossing object while keeping crossing pads anchored to track.
    internal sealed class CrossingObjectGroupWorld : GroupWorldAdapter {
        internal CrossingObjectGroupWorld(GroupWorld groups) : base(groups) { }

        protected override GameObject RequireGroup(object group) {
            return group as GameObject ?? throw new InvalidOperationException("The crossing object no longer exists");
        }

        public override GroupObservation Observe(object group) {
            var root = RequireGroup(group);
            return Groups.Observe(root, root, null);
        }

        public override void SetActive(object group, bool active) => throw new InvalidOperationException(CrossingObjectScene.NoActivity);

        public override IReadOnlyList<object> Stays(object group) {
            return GroupPlacement.StayingTrackObjects(RequireGroup(group), includeSpans: false);
        }
    }
}
