// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Session;
using UnityEngine;

namespace RailroaderScenePatcher.Families.Crossings {
    // Track spans are inspected only; a span a crossing controller holds is edited through that controller's circuits.
    internal sealed class TrackSpanFamily : ModFamily {
        public override FamilyId FamilyId => FamilyId.TrackSpan;
        public override bool MovesGroundMasks => false;

        public override SceneTargetHandler CreateHandler(FamilyRegistrationContext context) => null;

        public override void Observe(Component target, FamilyObservationContext context, FamilyObservationDetails details) {
            GameObject spanHolder = null;
            context.Read(() => spanHolder = CrossingSpanHolders.HolderOf(target));
            details.HolderPath = spanHolder == null ? null : SceneHierarchy.PathOf(spanHolder.transform);
            details.PatcherOwnedSpan = CoverageSpanRoots.Owns(target);
            details.InspectionOnly = CommandBand.SpanInspectionOnlyRefusal(spanHolder != null);
            if (spanHolder != null) {
                details.Refusal = new Refusal(RefusalCode.Crossing, CommandBand.DetectionSpanOperations);
                details.Operations = CommandBand.DetectionSpanOperations;
            }
        }
    }
}
