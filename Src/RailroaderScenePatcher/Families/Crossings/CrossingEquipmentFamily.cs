// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using KeyValue.Runtime;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using RollingStock.Controls;
using Track.Crossings;
using Track;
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

        // The inspector's readouts for crossing equipment: a mast's key bindings and the live culling state. Reading pins nothing.
        static class CrossingEquipmentReadout {
            internal static IEnumerable<string> Bindings(GameObject go) {
                var lines = new List<string>();
                if (CrossingDeviceWorld.Unavailable != null || go == null) return lines;
                foreach (var lamp in CrossingDeviceWorld.All<KeyValueLampMaterialController>(go)) {
                    lines.Add($"Mast light {lamp.name} uses key '{lamp.key}'");
                }
                foreach (var gate in CrossingDeviceWorld.All<KeyValueBoolAnimator>(go)) {
                    lines.Add($"Mast gate {gate.name} uses key '{gate.key}'");
                }
                var owner = CrossingDeviceWorld.ControllerOf(go);
                if (owner != null) lines.Add($"Controlled by crossing controller {SceneHierarchy.PathOf(owner.transform)}");
                return lines;
            }

            // Culler lists, own-culling removals and active spheres that decide whether the object shows.
            internal static IEnumerable<string> CullingState(GameObject go) {
                var lines = new List<string>();
                var owner = CrossingDeviceWorld.ControllerOf(go);
                if (owner == null) return lines;
                var handed = WorldActivity.HandedOver().ToList();
                for (var t = go.transform; t != null && t.gameObject != owner; t = t.parent) {
                    var handedOver = handed.Any(item => item.Item1 == t.gameObject);
                    if (handedOver) lines.Add(Membership(t, "was removed from the crossing culler's list and uses separate culling"));
                    else if (GroupCullers.ListedOn(t.gameObject, owner)) lines.Add(Membership(t, "is in the crossing culler's list"));
                }
                foreach (var region in WorldActivity.OwnSpheres(owner)) {
                    var holder = region.Owner as GameObject;
                    if (holder == null || !go.transform.IsChildOf(holder.transform)) continue;
                    lines.Add(SphereLine(holder, region));
                }
                if (lines.Count == 0) lines.Add("Culling membership: no game culler enables or disables this object or an object above it");
                return lines;
            }

            static string Membership(Transform t, string state) => $"Culling membership: {SceneHierarchy.PathOf(t)} {state}";

            static string SphereLine(GameObject holder, ObservedRegion region) {
                var sphere = region.Centre == null ? "awaiting registration" : SphereShape(region);
                return $"Own culling sphere at {SceneHierarchy.PathOf(holder.transform)}: {sphere}; shows object: {region.Shows}";
            }

            static string SphereShape(ObservedRegion region) {
                var centre = String.Join(", ", region.Centre.Select(CommandBand.Number));
                return $"center {centre}; radius {CommandBand.Number(region.Radius)}";
            }
        }
    }
}
