// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Scene;
using Track.Crossings;
using UnityEngine;

namespace RailroaderScenePatcher.Families.Crossings {
    // The existing masts or bells of crossing controllers, one family each.
    internal sealed class CrossingEquipmentFamily : ModFamily {
        readonly bool bells;

        CrossingEquipmentFamily(bool bells) {
            this.bells = bells;
        }

        public override FamilyId FamilyId => bells ? FamilyId.CrossingBell : FamilyId.CrossingMast;
        protected override string UnavailableLogKey => "existing crossing equipment";
        public override bool MovesGroundMasks => false;
        public override bool UsesCulledActivity => true;

        string Operations => bells ? CommandBand.BellOperations : CommandBand.MastOperations;

        internal static CrossingEquipmentFamily Mast() => new CrossingEquipmentFamily(false);

        internal static CrossingEquipmentFamily Bell() => new CrossingEquipmentFamily(true);

        public override SceneTargetHandler CreateHandler(FamilyRegistrationContext context) {
            var mastWorld = context.RequireMastWorld();
            if (!bells) return ExistingEquipmentScene.Masts(mastWorld, context.CrossingHolds);
            var groups = context.GroupWorld
                ?? throw new InvalidOperationException("the patcher couldn't prepare to control when moved parts are shown");
            var choice = context.BellChoiceWorld;
            var reconfigure = choice?.ReconfigureBell;
            var unavailable = choice == null ? "the patcher couldn't prepare crossing equipment" : choice.BellsUnavailable;
            var world = new CrossingDeviceWorld(groups, true, reconfigure, unavailable);
            return ExistingEquipmentScene.Bells(world, context.CrossingHolds);
        }

        public override void Observe(Component target, FamilyObservationContext context, FamilyObservationDetails details) {
            var go = target.gameObject;
            var refusal = new Refusal(RefusalCode.State, "Existing crossing equipment editing is unavailable");
            context.Read(() => refusal = bells ? CrossingDeviceWorld.BellRefusal(go) : CrossingDeviceWorld.MastRefusal(go));
            var unattachedGate = !bells && refusal == null && target.GetType().FullName != ExistingEquipmentScene.MastComponent;
            if (unattachedGate) {
                refusal = new Refusal(RefusalCode.Structure, "this gate isn't attached to a crossing light, so it isn't part of a mast");
            }
            if (!bells) context.Read(() => details.Bindings.AddRange(CrossingEquipmentReadout.Bindings(go)));
            context.Read(() => details.RuntimeNotes.AddRange(CrossingEquipmentReadout.CullingState(go)));
            AddReferencesAbove(go, context, details);
            details.Refusal = refusal;
            var editable = refusal == null;
            details.Structure = editable ? Structure : null;
            details.Operations = editable ? Operations : CommandBand.NotEditable(refusal.Detail);
            if (context.Controller != null) context.Read(() => details.DisplayName = DisplayName(go, context.Controller));
        }

        // References into the object's ancestors, reported on the object itself.
        static void AddReferencesAbove(GameObject go, FamilyObservationContext context, FamilyObservationDetails details) {
            for (var t = go.transform.parent; t != null; t = t.parent) {
                if (!context.Incoming.TryGetValue(t.gameObject, out var above)) continue;
                var references = above.Select(line => new HierarchyReference(
                    line.Target, $"Above this object, {line.Before.ToLowerInvariant()}", line.After, line.Field));
                details.RuntimeReferences.AddRange(references);
            }
        }

        static string DisplayName(GameObject go, GradeCrossingController controller) {
            var place = ExistingEquipmentPattern.CrossingPlace(controller.gameObject.name, Ancestors(controller.transform));
            return $"{go.name} at {place}";
        }

        static IReadOnlyList<string> Ancestors(Transform t) {
            var names = new List<string>();
            for (var p = t.parent; p != null; p = p.parent) names.Add(p.name);
            return names;
        }
    }
}
