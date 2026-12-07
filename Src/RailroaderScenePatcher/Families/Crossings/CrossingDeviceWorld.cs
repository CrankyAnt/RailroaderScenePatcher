// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Audio;
using KeyValue.Runtime;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using RollingStock.Controls;
using Track.Crossings;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Families.Crossings {
    // GradeCrossingController children keep their nearest KeyValueObject binding across moves.
    // IntegerLoopingPlayer destroys split clips on disable, so re-enabling requires reconfiguring from the controller's loaded clip.
    // WholeMove on the controller moves children but restores staying TrackMarkers and TrackSpans.
    internal sealed class CrossingDeviceWorld : GroupWorldAdapter {
        static readonly string[] keys = CrossingAccess.EquipmentKeys;
        // Checked once; missing members fail the adapter rather than failing mid-edit.
        internal static readonly string Unavailable = CrossingAccess.EquipmentUnavailable();
        // Shared with inspector to explain disabled-bell refusals.
        static Refusal bellEnable = new Refusal(RefusalCode.Members, "Existing crossing bells are unavailable");

        readonly bool bells;
        // Null when bell audio reconfiguration is unavailable on this game build.
        readonly Action<GameObject> reconfigure;

        internal CrossingDeviceWorld(
            GroupWorld groups, bool bells, Action<GameObject> reconfigure = null, string reconfigureUnavailable = null) : base(groups) {
            if (Unavailable != null) {
                throw new RefusalException(RefusalCode.Members, $"Existing crossing equipment is unavailable: {Unavailable}");
            }
            this.bells = bells;
            this.reconfigure = reconfigure;
            if (bells) bellEnable = reconfigure == null ? BellEnableRefusal(reconfigureUnavailable) : null;
        }

        string Noun => bells ? "bell" : "mast";

        // Nearest ancestor GradeCrossingController GameObject, or null for the controller itself.
        internal static GameObject ControllerOf(GameObject go) {
            if (go == null) return null;
            for (var t = go.transform.parent; t != null; t = t.parent) {
                if (t.GetComponent<GradeCrossingController>() != null) return t.gameObject;
            }
            return null;
        }

        // True if a KeyValueLampMaterialController sits on this object or an ancestor below the controller.
        internal static bool OnLightObject(Transform at) {
            for (var t = at; t != null && t.GetComponent<GradeCrossingController>() == null; t = t.parent) {
                if (t.GetComponent<KeyValueLampMaterialController>() != null) return true;
            }
            return false;
        }

        // Exclude Animator-driven transforms (e.g. gate arms) from unchanged-sibling checks.
        internal static bool AnimatedPart(Transform part, Transform root) {
            for (var t = part; t != null && t != root; t = t.parent) {
                if (t.GetComponent<Animator>() != null) return true;
            }
            return false;
        }

        // The live components of this type on the object and its descendants, inactive ones included.
        internal static T[] All<T>(GameObject root) where T : Component {
            return root.GetComponentsInChildren<T>(true)
                .Where(c => c != null)
                .ToArray();
        }

        internal static Refusal MastRefusal(GameObject go) {
            return EquipmentRefusal(go) ?? ExistingEquipmentPattern.MastRefusal(CrossingMastFacts.Read(go), keys);
        }

        internal static string MastProblem(GameObject go) => MastRefusal(go)?.Detail;

        internal static Refusal BellRefusal(GameObject go) {
            var common = EquipmentRefusal(go);
            if (common != null) return common;
            var owner = ControllerOf(go);
            var component = owner == null ? null : owner.GetComponent<GradeCrossingController>();
            var player = go.GetComponent<IntegerLoopingPlayer>();
            return ExistingEquipmentPattern.BellRefusal(new ExistingBellFacts {
                ControllersOwn = component != null && player != null && ReferenceEquals(CrossingAccess.BellPlayer(component), player),
                ControllerActive = component != null && component.isActiveAndEnabled,
                MissingScript = go.GetComponentsInChildren<Component>(true).Any(c => c == null),
                SharedPath = SharedBellPathCount(go),
            });
        }

        internal static string BellProblem(GameObject go) => BellRefusal(go)?.Detail;

        // Refuse Enabled edits when an ancestor GameObjectCuller would override it or bell reconfiguration is unavailable.
        internal static Refusal ActivityProblemRefusal(GameObject go) {
            if (go == null) return null;
            for (var t = go.transform.parent; t != null; t = t.parent) {
                if (GroupCullers.ListedOn(go, t.gameObject)) return new Refusal(RefusalCode.Camera, CommandBand.EquipmentSwitched);
                if (t.GetComponent<GradeCrossingController>() != null) break;
            }
            return go.GetComponent<IntegerLoopingPlayer>() != null ? bellEnable : null;
        }

        internal static string ActivityProblem(GameObject go) => ActivityProblemRefusal(go)?.Detail;

        protected override GameObject RequireGroup(object group) => Device(group, "crossing controller");

        public override void SetActive(object group, bool active) {
            throw new InvalidOperationException("A crossing controller cannot be enabled or disabled");
        }

        public override void SetPlacement(object group, Placement placement) => Groups.SetPlacement(RequireGroup(group), placement);

        // TrackMarkers and TrackSpans stay at their track locations on WholeMove.
        public override IReadOnlyList<object> Stays(object group) {
            return GroupPlacement.StayingTrackObjects(RequireGroup(group), includeSpans: true);
        }

        public override GroupObservation Observe(object group) {
            var root = RequireGroup(group);
            return Groups.Observe(root, root, part => AnimatedPart(part, root.transform));
        }

        public override IReadOnlyList<object> FindParts(string scene, string path) {
            return SceneHierarchy.LoadedAt(scene, path)
                .Where(IsPart)
                .Cast<object>()
                .ToArray();
        }

        public override string PartRefusal(object part) {
            var problem = Problem(part as GameObject);
            return problem == null ? null : $"This {Noun} cannot be edited: {problem}";
        }

        public override string ActivityRefusal(object part) => ActivityProblem(part as GameObject);

        // Crossing masts and bells never hold lake surfaces.
        public override string PlacementRefusal(object target) => null;

        public override PartObservation ObservePart(object target) {
            var part = Device(target, Noun);
            var root = ControllerOf(part)
                ?? throw new InvalidOperationException($"The crossing controller of this {Noun} no longer exists");
            var parent = part.transform.parent;
            var parentPlacement = PlacementOf(parent);
            var state = new ObjectState(PlacementOf(part.transform), WorldActivity.Serialized(part, root));
            var group = Observe(root);
            var separate = GroupMembership.IsSeparate(part);
            return new PartObservation(state, root, group, parent.gameObject, parentPlacement, separate);
        }

        public override void SetPartActive(object target, bool active) {
            var part = Device(target, Noun);
            // Configure the bell while still inactive (splits clips without starting the loop) before enabling.
            if (bells && active && !part.activeSelf) {
                if (reconfigure == null) {
                    throw new RefusalException(bellEnable ?? new Refusal(RefusalCode.GameBuild, "Existing crossing bells are unavailable"));
                }
                reconfigure(ControllerOf(part));
            }
            Groups.SetPartActive(part, active);
        }

        public override void SetPartPlacement(object target, Placement placement) {
            Groups.SetPartPlacement(Device(target, Noun), placement);
        }

        // Controllers have no FrameAbove; a duplicated crossing uses its mod object as its frame.
        public override object FrameAbove(object handle) => null;

        static Refusal BellEnableRefusal(string reconfigureUnavailable) {
            var reason = reconfigureUnavailable ?? "crossing bells are unavailable";
            var detail = $"The patcher can't restore the bell sound when you enable the bell in this game build: {reason}";
            return new Refusal(RefusalCode.GameBuild, detail);
        }

        // The refusal every mast and bell shares: missing game members or an unloaded scene.
        static Refusal EquipmentRefusal(GameObject go) {
            if (Unavailable != null) {
                return new Refusal(RefusalCode.Members, $"existing crossing equipment cannot be edited on this game build: {Unavailable}");
            }
            if (!SceneHierarchy.Loaded(go)) return new Refusal(RefusalCode.Scene, "its scene is not loaded");
            return null;
        }

        static int SharedBellPathCount(GameObject go) {
            return SceneHierarchy.LoadedAt(go.scene.name, SceneHierarchy.PathOf(go.transform))
                .Count(held => held != null && held.GetComponent<IntegerLoopingPlayer>() != null);
        }

        static GameObject Device(object target, string noun) {
            return target as GameObject ?? throw new InvalidOperationException($"The {noun} no longer exists");
        }

        static Placement PlacementOf(Transform transform) {
            var position = SceneHierarchy.Coordinates(NativeInventory.MapPosition(transform));
            return new Placement(position, SceneHierarchy.Coordinates(transform.rotation));
        }

        bool IsPart(GameObject g) => SceneHierarchy.Loaded(g) && ControllerOf(g) != null && PartComponent(g) != null;

        Component PartComponent(GameObject g) {
            return bells ? (Component)g.GetComponent<IntegerLoopingPlayer>() : g.GetComponent<KeyValueLampMaterialController>();
        }

        string Problem(GameObject go) {
            if (go == null) return "it no longer exists";
            return bells ? BellProblem(go) : MastProblem(go);
        }
    }
}
