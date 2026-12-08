// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Families.Crossings;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using RollingStock.Controls;
using Track.Crossings;
using Track;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace RailroaderScenePatcher.World {
    // Clones runtime copies of source objects under their target paths without modifying scene assets.
    internal sealed class ModObjectWorld : ModObjectHost {
        internal CrossingPadWorld PadWorld { get; set; }
        public override bool SupportsSources => true;
        public override bool SupportsPads => true;
        public override bool SupportsMasts => true;
        public override bool SupportsNames => true;
        // Unity reports destroyed objects as null, so world unload clears the set naturally.
        static readonly HashSet<GameObject> modObjects = new HashSet<GameObject>();
        static readonly HashSet<GameObject> bridgeCopies = new HashSet<GameObject>();
        readonly Dictionary<GameObject, GameObject> mastControllers = new Dictionary<GameObject, GameObject>();
        internal static bool IsModObject(GameObject go) => go != null && modObjects.Contains(go);
        internal static bool IsBridgeCopy(GameObject go) => IsModObject(go) && bridgeCopies.Contains(go);
        // The scene object each mod object was duplicated from, so it keeps its source's category and kind.
        static readonly Dictionary<GameObject, GameObject> copiedFrom = new Dictionary<GameObject, GameObject>();
        internal static GameObject SourceOf(GameObject go) =>
            go != null && copiedFrom.TryGetValue(go, out var source) && source != null ? source : null;
        // True for a mod object or any descendant (e.g. a duplicated crossing's pad).
        internal static bool Within(GameObject go) {
            for (var t = go == null ? null : go.transform; t != null; t = t.parent) if (modObjects.Contains(t.gameObject)) return true;
            return false;
        }
        static readonly Dictionary<GameObject, string> pathNames = new Dictionary<GameObject, string>();
        internal static string PathName(Transform t) =>
            pathNames.Count != 0 && pathNames.TryGetValue(t.gameObject, out var name) ? name : t.name;
        // Game teleport reads GameObject.name; keep path lookup mapped to the original target name.
        public override void Name(object modObject, string name) {
            var made = modObject as GameObject;
            if (made == null || !modObjects.Contains(made))
                throw new InvalidOperationException("The patcher can only rename a mod object it built.");
            foreach (var gone in pathNames.Keys.Where(go => go == null).ToList()) pathNames.Remove(gone);
            if (!pathNames.TryGetValue(made, out var pathName)) pathName = made.name;
            if (name == null || name == pathName) {
                pathNames.Remove(made);
                made.name = pathName;
            } else {
                pathNames[made] = pathName;
                made.name = name;
            }
            NativeSceneObjects.Invalidate();
        }
        public override string NameOf(object modObject) => (modObject as GameObject)?.name;
        public override string BuildOf(object source) => ModObjectSignature.Of(source as GameObject);
        public override IReadOnlyList<SourceInstance> Identical(TargetIdentity source, string build) =>
            ModObjectSignature.Identical(source, build);
        public override IReadOnlyList<SourceInstance> Instances(TargetIdentity source) => ModObjectSignature.Instances(source);
        public override IReadOnlyList<object> PartMarkers(object source) => source is GameObject go && go != null
            ? ModObjectPreparation.Pads(go).Select(m => (object)m.gameObject).ToArray()
            : Array.Empty<object>();
        public override double[] PlacedPadPosition(object crossing, object pad, Placement placement) {
            var root = ((GameObject)crossing).transform;
            var relative = Quaternion.Inverse(root.rotation) * (((GameObject)pad).transform.position - root.position);
            var offset = RotationOf(placement) * relative;
            return new[] { placement.Position[0] + offset.x, placement.Position[1] + offset.y, placement.Position[2] + offset.z };
        }
        public override object Build(TargetIdentity identity, object source, Placement placement, string markerId) =>
            Build(identity, source, placement, markerId, null);
        public override object Build(
            TargetIdentity identity, object source, Placement placement, string markerId, IReadOnlyList<string> partMarkerIds) =>
            Copy(identity, source, placement, new CopyMarkers { MarkerId = markerId, PartIds = partMarkerIds });
        public override object BuildPad(TargetIdentity identity, object source, Placement placement, string id, TrackLocation location) =>
            Copy(identity, source, placement, new CopyMarkers { MarkerId = id, PadLocation = location });
        public override object BuildCrossing(TargetIdentity identity, object source, Placement placement,
            IReadOnlyList<string> ids, IReadOnlyList<TrackLocation> locations) =>
            Copy(identity, source, placement, new CopyMarkers { PartIds = ids, PartLocations = locations });
        public override IEnumerable<(TargetIdentity Identity, double[] Position)> MastControllers() {
            var controllers = Resources.FindObjectsOfTypeAll<GradeCrossingController>()
                .Where(c => c != null && c.gameObject.scene.IsValid() && c.gameObject.scene.isLoaded)
                .Select(c => c.gameObject)
                .Distinct()
                .GroupBy(go => (Scene: go.scene.name, Path: SceneHierarchy.PathOf(go.transform)));
            foreach (var group in controllers) {
                var count = group.Count();
                foreach (var go in group) {
                    var key = count > 1 ? TargetKeyCache.Of(go) : null;
                    var identity = TargetKeys.For(group.Key.Scene, group.Key.Path, CrossingCoverageScene.ComponentType, key?.MarkerId,
                        key?.MapPosition, count, CrossingCoverageScene.Structure);
                    var position = NativeInventory.MapPosition(go.transform);
                    yield return (identity, new double[] { position.x, position.y, position.z });
                }
            }
        }
        public override object BuildMast(TargetIdentity identity, object source, Placement placement, object destination) {
            var from = source as GameObject;
            var controller = destination as GameObject;
            if (controller == null || controller.GetComponents<GradeCrossingController>().Length != 1)
                throw new InvalidOperationException("The recorded crossing controller is unavailable.");
            RequireMast(from);
            RequireFreePath(identity);
            var at = NativeInventory.ScenePosition(MapOf(placement), NativeInventory.MovesWithOrigin(controller.transform));
            var made = Object.Instantiate(from, Holder(), true);
            try {
                made.name = ModObjects.NameOf(identity.Path);
                ModObjectPreparation.Prepare(from, made);
                made.SetActive(false);
                if (made.scene != controller.scene) {
                    made.transform.SetParent(null, true);
                    SceneManager.MoveGameObjectToScene(made, controller.scene);
                }
                made.transform.SetParent(controller.transform, true);
                made.transform.SetPositionAndRotation(at, RotationOf(placement));
                var joined = made.scene.name == identity.Scene && SceneHierarchy.PathOf(made.transform) == identity.Path
                    && CrossingDeviceWorld.ControllerOf(made) == controller;
                if (!joined) throw new InvalidOperationException("The mod object didn't join the recorded crossing controller.");
                RequireMast(made);
                made.SetActive(GroupCullers.RegisterCrossingMast(controller, made));
                Physics.SyncTransforms();
                Stand(made, from);
                foreach (var retired in mastControllers.Keys.Where(go => go == null).ToArray()) mastControllers.Remove(retired);
                mastControllers.Add(made, controller);
                CrossingMastBells.Register(made, controller);
                NativeSceneObjects.Invalidate();
                return made;
            } catch {
                GroupCullers.UnregisterCrossingMast(controller, made);
                Remove(made);
                throw;
            }
        }
        sealed class CopyMarkers {
            internal string MarkerId;
            internal TrackLocation PadLocation;
            internal IReadOnlyList<string> PartIds;
            internal IReadOnlyList<TrackLocation> PartLocations;
        }
        object Copy(TargetIdentity identity, object source, Placement placement, CopyMarkers markers) {
            var from = source as GameObject;
            if (from == null) throw new InvalidOperationException("The source of this mod object is not a scene object.");
            if (placement?.Position?.Length != 3 || placement.Rotation?.Length != 4)
                throw new InvalidOperationException(ModObjects.NeedsPlacement);
            RequireFreePath(identity);
            // Walk up from source to the target path's parent (handles identical instances under different parents).
            var within = ModObjects.ParentOf(identity.Path);
            var parent = from.transform.parent;
            while (parent != null && SceneHierarchy.PathOf(parent) != within) parent = parent.parent;
            var above = parent == null ? null : SceneHierarchy.PathOf(parent);
            if (from.scene.name != identity.Scene || above != within)
                throw new InvalidOperationException("The mod object's scene path must be beside its source. " + ModObjects.TargetShape);
            var name = above == null ? identity.Path : identity.Path.Substring(above.Length + 1);
            var map = MapOf(placement);
            var rotation = RotationOf(placement);
            // Origin-shift behavior follows the parent when parented, or the source for root objects.
            var scene = NativeInventory.ScenePosition(map, NativeInventory.MovesWithOrigin(parent != null ? parent : from.transform));
            GameObject made = null;
            try {
                made = Object.Instantiate(from, Holder(), true);
                made.name = name;
                made.transform.SetPositionAndRotation(scene, rotation);
                // Copies are unaffected by game progression switches and always start active.
                if (!made.activeSelf) made.SetActive(true);
                var bell = ModObjectPreparation.SourceBell(from, made);
                ModObjectPreparation.Prepare(from, made);
                ModObjectPreparation.StandAlone(made, bell, markers.PartIds ?? Array.Empty<string>());
                var boundPads = markers.PartLocations == null ? new List<TrackMarker>() : ModObjectPreparation.Pads(made);
                for (var i = 0; i < boundPads.Count; i++) BindPad(boundPads[i].gameObject, markers.PartLocations[i]);
                // Reassign global IDs before enabling so crossing light/gate/bell state stays isolated from the source.
                foreach (var global in made.GetComponentsInChildren<GlobalKeyValueObject>(true))
                    global.globalObjectId = ModObjects.OwnGlobalId(global.globalObjectId, identity.Path);
                // Assign own marker ID before parenting so OnEnable does not overwrite the source's track graph registration.
                if (markers.MarkerId != null) AssignMarker(made, markers);
                // Parenting into the active scene starts components at the target placement.
                made.transform.SetParent(parent, true);
                if (parent == null) SceneManager.MoveGameObjectToScene(made, from.scene);
                foreach (var pad in boundPads) {
                    PadWorld.Generate(pad.gameObject);
                    if (!PadWorld.Geometry(pad.gameObject).Generated)
                        throw new InvalidOperationException("The game couldn't build a crossing pad at its track location.");
                }
                Physics.SyncTransforms();
                if (SceneHierarchy.PathOf(made.transform) != identity.Path)
                    throw new InvalidOperationException("The mod object ended up at a different scene path than requested.");
                Stand(made, from);
                if (identity.Structure == BridgeScene.Structure) {
                    bridgeCopies.RemoveWhere(go => go == null);
                    bridgeCopies.Add(made);
                }
                // Reclassify hierarchy so the new mod object gets its verdict and target key.
                NativeSceneObjects.Invalidate();
                return made;
            } catch {
                if (made != null) {
                    made.SetActive(false);
                    Object.Destroy(made);
                }
                throw;
            }
        }
        void AssignMarker(GameObject made, CopyMarkers markers) {
            var marker = made.GetComponent<TrackMarker>()
                ?? throw new InvalidOperationException("The source of this mod object has no track marker for its marker ID.");
            marker.id = markers.MarkerId;
            if (!ModObjectPreparation.IsPad(marker)) return;
            ModObjectPreparation.ClearPadMesh(marker);
            if (markers.PadLocation != null) BindPad(made, markers.PadLocation);
            else marker.Location = null;
        }
        void BindPad(GameObject pad, TrackLocation location) {
            var world = PadWorld ?? throw new InvalidOperationException(ModObjects.Unavailable);
            var lengths = world.SegmentLengths(location.Segment);
            if (lengths.Count != 1 || location.Distance > lengths[0] + 0.001)
                throw new InvalidOperationException("The patcher can't place the crossing pad at its saved track location. "
                    + "In the scene patch file, use a unique segment ID from the map and a distance within that segment.");
            var fromA = location.End == "a" ? location.Distance : lengths[0] - location.Distance;
            world.SetLocation(pad, PadDistance.Along(location.Segment, fromA, lengths[0]));
        }
        static void RequireMast(GameObject mast) {
            var problem = CrossingDeviceWorld.MastProblem(mast);
            if (problem != null) throw new InvalidOperationException(problem);
        }
        static void RequireFreePath(TargetIdentity identity) {
            if (SceneHierarchy.LoadedAt(identity.Scene, identity.Path).Count != 0) throw new InvalidOperationException(ModObjects.Taken);
        }
        static void Stand(GameObject made, GameObject from) {
            modObjects.RemoveWhere(go => go == null);
            modObjects.Add(made);
            foreach (var gone in copiedFrom.Keys.Where(go => go == null).ToArray()) copiedFrom.Remove(gone);
            // A copy of a mod object records that mod object's own source, so removing the first copy keeps the chain.
            copiedFrom[made] = SourceOf(from) ?? from;
        }
        // Instantiate beneath an inactive holder so Awake/OnEnable do not run before renaming and placement.
        static GameObject holder;
        static Transform Holder() {
            if (holder == null) {
                holder = new GameObject("CrankyAnt Scene Patcher mod object build") { hideFlags = HideFlags.HideAndDontSave };
                holder.SetActive(false);
                Object.DontDestroyOnLoad(holder);
            }
            return holder.transform;
        }
        static Vector3 MapOf(Placement placement) =>
            new Vector3(Checked(placement.Position[0]), Checked(placement.Position[1]), Checked(placement.Position[2]));
        static Quaternion RotationOf(Placement placement) => new Quaternion(
            Checked(placement.Rotation[0]), Checked(placement.Rotation[1]), Checked(placement.Rotation[2]), Checked(placement.Rotation[3]));
        static float Checked(double value) => Math.Abs(value) <= Single.MaxValue && !Double.IsNaN(value)
            ? (float)value
            : throw new InvalidOperationException("A coordinate exceeds the game's numeric precision.");
        public override void Remove(object modObject) {
            var made = modObject as GameObject;
            modObjects.Remove(made);
            bridgeCopies.Remove(made);
            if (made != null) {
                pathNames.Remove(made);
                copiedFrom.Remove(made);
            }
            modObjects.RemoveWhere(go => go == null);
            if (made == null) return;
            if (mastControllers.TryGetValue(made, out var controller)) {
                CrossingMastBells.Unregister(made, controller);
                GroupCullers.UnregisterCrossingMast(controller, made);
                mastControllers.Remove(made);
            }
            // Disable and reparent to Holder before Destroy so registrations release immediately and the path is freed this frame.
            made.SetActive(false);
            made.name = "CrankyAnt Scene Patcher removed mod object";
            made.transform.SetParent(Holder(), true);
            Object.Destroy(made);
            NativeSceneObjects.Invalidate();
        }
    }
}
