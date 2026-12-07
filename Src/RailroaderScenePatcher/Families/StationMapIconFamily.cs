// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using UI.Map;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    // Station map icon family; registers with the map in OnEnable/OnDisable (rules in Core StationMapIconScene).
    internal sealed class StationMapIconFamily : UnityTargetWorld<MapIconObservation> {
        public override FamilyId FamilyId => FamilyId.StationMapIcon;
        protected override string DependencyText => StationMapIconRules.Dependency;
        protected override string OperationsText => StationMapIconRules.Operations;
        protected override string MissingTargetMessage => "The station map icon no longer exists.";
        protected override bool UsesGroupActivity => true;

        public override SceneTargetHandler CreateHandler(FamilyRegistrationContext context) {
            UiAccess.RequireMapIcons();
            if (!SceneCoordinates.Available) throw new InvalidOperationException("The floating origin is unavailable.");
            return new StationMapIconScene(this, Capability.Unchecked, context.GroundMasks);
        }

        protected override bool MatchesTarget(GameObject go) => NativeSceneObjects.StationIcon(go);

        protected override Refusal CheckTarget(GameObject go) {
            if (!Loaded(go)) return new Refusal(RefusalCode.Scene, "The station map icon's scene isn't loaded.");
            if (!NativeSceneObjects.StationIcon(go)) return new Refusal(RefusalCode.Structure, "This object isn't a station map icon.");
            var components = go.GetComponentsInChildren<Component>(true);
            var common = CheckStaticComponents(components,
                "The station map icon has a missing script.",
                "The station map icon has a rigidbody. Only static colliders are supported.");
            if (common != null) return common;
            // Own cullers hold fixed-place spheres that cannot move with the icon.
            var culler = FindCuller(components);
            if (culler == null) return null;
            var type = culler.GetType().FullName;
            var detail = $"The station map icon has a culler of type {type}. The patcher can't move that culler with it.";
            return new Refusal(RefusalCode.Structure, detail);
        }

        protected override MapIconObservation ObserveObject(GameObject go) {
            var parent = go.transform.parent;
            var parentObject = parent == null ? null : parent.gameObject;
            return new MapIconObservation(ReadRootState(go), go.activeInHierarchy, parentObject, Registered(go));
        }

        static bool? Registered(GameObject go) {
            var map = MapBuilder.Shared;
            if (map == null) return null;
            var held = go.GetComponent<MapIcon>();
            return held != null && UiAccess.MapIcons(map).Contains(held);
        }
    }
}
