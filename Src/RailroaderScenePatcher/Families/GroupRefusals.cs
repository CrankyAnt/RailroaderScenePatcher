// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Linq;
using System;
using Game.Progression;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    // The reasons the patcher refuses to edit a scene object group or one of its parts, read from the live scene.
    internal static class GroupRefusals {
        const string MaskDetail = "The patcher can't update this group's ground masks in this game build. "
            + "You can't move, enable, or disable the group or its parts.";
        const string CameraDetail =
            "The game turns this part on or off based on camera distance. That would override a saved Enabled setting";

        internal static Refusal ForGroup(GameObject root) {
            if (!SceneHierarchy.Loaded(root)) return new Refusal(RefusalCode.Scene, "The group's scene is not loaded");
            // Holders such as Bryson Yard resolve, so they report the structured reason.
            var verdict = SceneVerdicts.VerdictOf(root);
            var refusal = SceneObjectRefusals.GroupRefusalDetail(verdict, SceneVerdicts.PartVerdictOf(root));
            if (refusal != null) return refusal;
            if (verdict?.Disposition != GroupDisposition.Group) {
                return new Refusal(RefusalCode.Structure, "This object is not a listed group");
            }
            var components = root.GetComponentsInChildren<Component>(true);
            var structure = StructureRefusal(components);
            if (structure != null) return structure;
            // A rail bridge moves without the track-owned scenery, which must stay in place.
            if (verdict.Bridge == BridgeKind.Rail) {
                var owned = SceneObjectRefusals.TrackOwnedRefusal(components.Select(c => c.GetType().FullName));
                if (owned != null) return new Refusal(RefusalCode.Structure, owned);
            }
            return GroupPiles.Refusal(components) ?? ForMask(root);
        }

        static Refusal StructureRefusal(Component[] components) {
            foreach (var component in components) {
                if (component == null) return new Refusal(RefusalCode.Structure, "Missing script in the group hierarchy");
                if (component is Rigidbody) {
                    return new Refusal(RefusalCode.Structure, "The group contains a rigidbody. The patcher only supports static colliders");
                }
            }
            return null;
        }

        // A group that holds ground masks can't be edited without the game's ground mask members.
        internal static Refusal ForMask(GameObject root) {
            var unmanaged = root != null && !GroundMaskWorld.Available && GroundMaskWorld.Holds(root);
            return unmanaged ? new Refusal(RefusalCode.Members, MaskDetail) : null;
        }

        // rootRefusal replaces the group rule for the part's top object, such as a crossing's own rule.
        internal static Refusal ForPart(GameObject part, Func<GameObject, Refusal> rootRefusal = null) {
            if (!SceneHierarchy.Loaded(part)) return new Refusal(RefusalCode.Scene, "The part's scene is not loaded");
            var rule = SceneObjectRefusals.PartRefusalDetail(SceneVerdicts.PartVerdictOf(part), SceneVerdicts.VerdictOf(part));
            if (rule != null) return rule;
            if (!SceneVerdicts.IsPart(part)) return new Refusal(RefusalCode.Structure, "This object is not listed as a part");
            var root = SceneVerdicts.TopObjectOf(part);
            if (root == null) return new Refusal(RefusalCode.Structure, "This part's group is no longer listed");
            return rootRefusal != null ? rootRefusal(root) : ForGroup(root);
        }

        // Enabled edits are refused on culler-switched and marker-holding parts; construction-switched objects allow
        // explicit disables.
        internal static Refusal ForActivity(GameObject go) => go == null ? null : ForSwitchedPart(go) ?? ForMarkerActivity(go);

        // Disabling an object that holds track markers would unregister its markers from the track.
        internal static Refusal ForMarkerActivity(GameObject go) {
            if (go == null) return null;
            var verdict = SceneVerdicts.VerdictOf(go);
            if (verdict?.Disposition == GroupDisposition.Group) return MarkerRefusal(verdict.HoldsTrackMarkers);
            if (!SceneVerdicts.IsPart(go)) return null;
            return MarkerRefusal(go.GetComponentsInChildren<TrackMarker>(true).Any(SavedMarker));
        }

        static Refusal MarkerRefusal(bool holdsMarkers) =>
            holdsMarkers ? new Refusal(RefusalCode.MarkerActivity, SceneObjectRefusals.MarkerActivityRefusal) : null;

        static bool SavedMarker(TrackMarker marker) => marker != null && (marker.gameObject.hideFlags & HideFlags.DontSave) == 0;

        // A part a GameObjectCuller switches can't hold an explicit Enabled setting.
        static Refusal ForSwitchedPart(GameObject part) {
            var root = SceneVerdicts.TopObjectOf(part);
            var switched = root != null && GroupCullers.ListingCuller(part, root) != null;
            return switched ? new Refusal(RefusalCode.Camera, CameraDetail) : null;
        }

        // An explicit disable is refused while the shared activity or the progression list members are unavailable.
        internal static Refusal ForDisabling(GameObject go) {
            if (go == null) return null;
            var progressionSwitched = (GameSwitches.Kinds(go) & GameSwitchActivity.Progressions) != 0;
            if (progressionSwitched && !WorldActivity.Arbitrates) return GameSwitchActivity.UnsharedRefusalDetail;
            if (SceneryAccess.HasProgressionLists) return null;
            var controllers = GameSwitches.LoadedOf<ProgressionEntityObjectController>();
            return SceneryAccess.NamedInAnyListField(controllers, go) ? GameSwitchActivity.ProgressionMembersRefusalDetail : null;
        }

        internal static string DisablingDetail(GameObject go) => ForDisabling(go)?.Detail;

        // Objects that hold static-batched LakePolygon water can't be moved: the water renders at its original scene
        // position whatever the transform does. Their activity stays editable.
        internal static string PlacementDetail(GameObject go) {
            var water = BatchedLake(go);
            return water == null ? null : SceneObjectRefusals.StaticBatchRefusal(water);
        }

        // The name of the first static-batched LakePolygon water renderer at or below the object.
        internal static string BatchedLake(GameObject go) {
            if (go == null) return null;
            foreach (var renderer in go.GetComponentsInChildren<Renderer>(true)) {
                if (renderer != null && renderer.isPartOfStaticBatch && HoldsLakeSurface(renderer)) return renderer.name;
            }
            return null;
        }

        static bool HoldsLakeSurface(Renderer renderer) =>
            renderer
                .GetComponents<Component>()
                .Any(c => c != null && c.GetType().FullName == SceneObjectRules.LakeSurface);
    }
}
