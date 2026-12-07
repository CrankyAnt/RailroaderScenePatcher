// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using KeyValue.Runtime;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using RollingStock.Controls;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Families.Crossings {
    // The inspector's readouts for crossing equipment: a mast's key bindings and the live culling state. Reading pins nothing.
    internal static class CrossingEquipmentReadout {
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
