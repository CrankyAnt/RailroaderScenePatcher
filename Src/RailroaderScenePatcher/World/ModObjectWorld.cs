// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System;
using Effects;
using Game.Mow;
using Game.Progression;
using Game;
using Helpers.Culling;
using Helpers;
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

namespace RailroaderScenePatcher.World {
    // Builds mod objects in the loaded scene (IModObjectScene). A mod object is a runtime copy of its source that stands
    // beside its source, in the source's parent, under the name its modification's target gives it: beside its original,
    // or beside the identical instance that stands in for a missing original. The inventory and the capability of its
    // family then find it at that path like any object of the map. The scene asset is never
    // changed: the copy lives until its scene unloads or its modification leaves, and each load builds it again.
    internal sealed class ModObjectWorld : ModObjectHost {
        internal CrossingPadWorld PadWorld { get; set; }
        public override bool SupportsSources => true;
        public override bool SupportsPads => true;
        public override bool SupportsMasts => true;
        public override bool SupportsNames => true;
        // The mod objects that stand now. Unity reports a destroyed object as null, so an unloaded world leaves none.
        static readonly HashSet<GameObject> standing = new HashSet<GameObject>();
        static readonly HashSet<GameObject> bridgeCopies = new HashSet<GameObject>();
        readonly Dictionary<GameObject, GameObject> mastControllers = new Dictionary<GameObject, GameObject>();
        // Whether this patcher built the object as a mod object.
        internal static bool IsModObject(GameObject go) => go != null && standing.Contains(go);
        internal static bool IsBridgeCopy(GameObject go) => IsModObject(go) && bridgeCopies.Contains(go);
        // Whether the object is a mod object or stands in one, as a pad of a duplicated crossing does.
        internal static bool Within(GameObject go) {
            for (var t = go == null ? null : go.transform; t != null; t = t.parent) if (standing.Contains(t.gameObject)) return true;
            return false;
        }
        // The mod objects with an object name of their own, with the name their target path gives them.
        static readonly Dictionary<GameObject, string> pathNames = new Dictionary<GameObject, string>();
        // The name of the object in a hierarchy path: for a mod object with an object name of its own, the name its target
        // path gives it; for any other object its name.
        internal static string PathName(Transform t) => pathNames.Count != 0 && pathNames.TryGetValue(t.gameObject, out var name) ? name : t.name;
        // Gives a mod object this patcher built its object name in the game, or with null its path name again. The game's
        // teleport command reads the object name; the patcher keeps finding the object by its path.
        public override void Name(object modObject, string name) {
            var made = modObject as GameObject;
            if (made == null || !standing.Contains(made)) throw new InvalidOperationException("This object is not a mod object of this patcher.");
            pathNames.Keys.Where(go => go == null).ToList().ForEach(go => pathNames.Remove(go));
            if (!pathNames.TryGetValue(made, out var pathName)) pathName = made.name;
            if (name == null || name == pathName) { pathNames.Remove(made); made.name = pathName; }
            else { pathNames[made] = pathName; made.name = name; }
            NativeSceneObjects.Invalidate();
        }
        public override string NameOf(object modObject) => (modObject as GameObject)?.name;
        // A copy is made below an inactive holder, so none of its components starts before the copy has its name and
        // stands at its placement.
        static GameObject holder;
        static Transform Holder() {
            if (holder == null) {
                holder = new GameObject("CrankyAnt Scene Patcher mod object build") { hideFlags = HideFlags.HideAndDontSave };
                holder.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(holder);
            }
            return holder.transform;
        }
        static float Checked(double value) => Math.Abs(value) <= Single.MaxValue && !Double.IsNaN(value) ? (float)value : throw new InvalidOperationException("A coordinate exceeds the game's numeric precision.");

        public override object Build(TargetIdentity identity, object source, Placement placement, string markerId) => Build(identity, source, placement, markerId, null);
        // The crossing pads below a crossing, in hierarchy order: the scene markers a copy of the crossing holds. A pad
        // in something a mod added to the crossing is not among them, as the copy does not hold it. The crossing is a
        // crossing controller's object or the crossing object of a crossing without signals; no other source that can
        // be duplicated holds a pad below it.
        static List<TrackMarker> Pads(GameObject crossing) =>
            crossing.GetComponentsInChildren<TrackMarker>(true).Where(m => m != null && m.gameObject != crossing && IsPad(m)).ToList();
        static bool IsPad(TrackMarker marker) => marker.GetComponent<TrackCurveMeshBuilder>() != null;
        public override IReadOnlyList<object> PartMarkers(object source) => source is GameObject go && go != null ? Pads(go).Select(m => (object)m.gameObject).ToArray() : Array.Empty<object>();
        public override double[] PlacedPadPosition(object crossing, object pad, Placement placement) {
            var root = ((GameObject)crossing).transform;
            var relative = Quaternion.Inverse(root.rotation) * (((GameObject)pad).transform.position - root.position);
            var rotation = CopyRotation(placement);
            var offset = rotation * relative;
            return new[] { placement.Position[0] + offset.x, placement.Position[1] + offset.y, placement.Position[2] + offset.z };
        }
        static Quaternion CopyRotation(Placement placement) =>
            new Quaternion(Checked(placement.Rotation[0]), Checked(placement.Rotation[1]), Checked(placement.Rotation[2]), Checked(placement.Rotation[3]));
        public override object BuildPad(TargetIdentity identity, object source, Placement placement, string id, TrackLocation location) =>
            Build(identity, source, placement, id, null, null, location);
        public override object BuildCrossing(TargetIdentity identity, object source, Placement placement, IReadOnlyList<string> ids, IReadOnlyList<TrackLocation> locations) =>
            Build(identity, source, placement, null, ids, locations);
        public override IEnumerable<(TargetIdentity Identity, double[] Position)> MastControllers() {
            var controllers = Resources.FindObjectsOfTypeAll<GradeCrossingController>()
                .Where(c => c != null && c.gameObject.scene.IsValid() && c.gameObject.scene.isLoaded)
                .Select(c => c.gameObject).Distinct()
                .GroupBy(go => (Scene: go.scene.name, Path: SceneHierarchy.PathOf(go.transform)));
            foreach (var group in controllers) {
                var count = group.Count();
                foreach (var go in group) {
                    var key = count > 1 ? TargetKeyCache.Of(go) : null;
                    var identity = TargetKeys.For(group.Key.Scene, group.Key.Path, CrossingCoverageScene.ComponentType, key?.MarkerId, key?.MapPosition, count, CrossingCoverageScene.Structure);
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
            var problem = CrossingDeviceWorld.MastProblem(from);
            if (problem != null) throw new InvalidOperationException(problem);
            if (SceneHierarchy.LoadedAt(identity.Scene, identity.Path).Count != 0) throw new InvalidOperationException(ModObjects.Taken);
            var map = new Vector3(Checked(placement.Position[0]), Checked(placement.Position[1]), Checked(placement.Position[2]));
            var at = NativeInventory.ScenePosition(map, NativeInventory.MovesWithOrigin(controller.transform));
            var made = UnityEngine.Object.Instantiate(from, Holder(), true);
            try {
                made.name = ModObjects.NameOf(identity.Path);
                Prepare(from, made);
                made.SetActive(false);
                if (made.scene != controller.scene) {
                    made.transform.SetParent(null, true);
                    UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(made, controller.scene);
                }
                made.transform.SetParent(controller.transform, true);
                made.transform.SetPositionAndRotation(at, CopyRotation(placement));
                if (made.scene.name != identity.Scene || SceneHierarchy.PathOf(made.transform) != identity.Path
                    || CrossingDeviceWorld.ControllerOf(made) != controller)
                    throw new InvalidOperationException("The mod object didn't join the recorded crossing controller.");
                problem = CrossingDeviceWorld.MastProblem(made);
                if (problem != null) throw new InvalidOperationException(problem);
                made.SetActive(GroupWorld.RegisterCrossingMast(controller, made));
                Physics.SyncTransforms();
                standing.RemoveWhere(go => go == null);
                standing.Add(made);
                foreach (var retired in mastControllers.Keys.Where(go => go == null).ToArray()) mastControllers.Remove(retired);
                mastControllers.Add(made, controller);
                CrossingMastBells.Register(made, controller);
                NativeSceneObjects.Invalidate();
                return made;
            } catch {
                GroupWorld.UnregisterCrossingMast(controller, made);
                Remove(made);
                throw;
            }
        }
        public override object Build(TargetIdentity identity, object source, Placement placement, string markerId, IReadOnlyList<string> partMarkerIds) =>
            Build(identity, source, placement, markerId, partMarkerIds, null);
        object Build(TargetIdentity identity, object source, Placement placement, string markerId, IReadOnlyList<string> partMarkerIds, IReadOnlyList<TrackLocation> locations, TrackLocation padLocation = null) {
            var from = source as GameObject;
            if (from == null) throw new InvalidOperationException("The source of this mod object is not a scene object.");
            if (placement?.Position == null || placement.Rotation == null || placement.Position.Length != 3 || placement.Rotation.Length != 4) throw new InvalidOperationException(ModObjects.NeedsPlacement);
            if (SceneHierarchy.LoadedAt(identity.Scene, identity.Path).Count != 0) throw new InvalidOperationException(ModObjects.Taken);
            // The mod object stands in the parent its path names, which the engine gives: its source's parent, or for a
            // part's copy the parent of the part's group, an object above the source, also when the source is an
            // identical instance in another parent than the original's. Its path is that parent's path and its own name.
            var within = ModObjects.ParentOf(identity.Path);
            var parent = from.transform.parent;
            while (parent != null && SceneHierarchy.PathOf(parent) != within) parent = parent.parent;
            var above = parent == null ? null : SceneHierarchy.PathOf(parent);
            if (from.scene.name != identity.Scene || above != within)
                throw new InvalidOperationException("The target of this mod object doesn't stand beside its source. " + ModObjects.TargetShape);
            var name = above == null ? identity.Path : identity.Path.Substring(above.Length + 1);
            var map = new Vector3(Checked(placement.Position[0]), Checked(placement.Position[1]), Checked(placement.Position[2]));
            var rotation = CopyRotation(placement);
            // The structure comes from the resolved source or its identical model and build.
            var bridge = identity.Structure == BridgeScene.Structure;
            // Whether it moves with the world origin follows the parent it stands in; a root object follows its source.
            var scene = NativeInventory.ScenePosition(map, NativeInventory.MovesWithOrigin(parent != null ? parent : from.transform));
            GameObject made = null;
            try {
                made = UnityEngine.Object.Instantiate(from, Holder(), true);
                made.name = name;
                made.transform.SetPositionAndRotation(scene, rotation);
                // No switch of the game names a mod object, so nothing switches it: it starts enabled, whatever
                // progression or an explicit disable made of its source.
                if (!made.activeSelf) made.SetActive(true);
                // The bell player the source's controller made while it ran is found by its place in the hierarchy,
                // before the preparation changes the copy.
                var bell = SourceBell(from, made);
                Prepare(from, made);
                StandAlone(made, bell, partMarkerIds ?? Array.Empty<string>());
                var boundPads = locations == null ? new List<TrackMarker>() : Pads(made);
                for (var i = 0; i < boundPads.Count; i++) BindPad(boundPads[i].gameObject, locations[i]);
                OwnGlobalIds(made, identity.Path);
                // A scene marker takes its own marker ID before it starts: under its source's ID its start would replace
                // the source's registration in the track graph, which holds one entry per ID and segment.
                if (markerId != null) {
                    var marker = made.GetComponent<TrackMarker>() ?? throw new InvalidOperationException("The source of this mod object has no track marker for its marker ID.");
                    marker.id = markerId;
                    if (IsPad(marker)) {
                        ClearPadMesh(marker);
                        if (padLocation != null) BindPad(made, padLocation);
                        else marker.Location = null;
                    }
                }
                // Entering its parent starts its components, at its placement.
                made.transform.SetParent(parent, true);
                if (parent == null) UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(made, from.scene);
                foreach (var pad in boundPads) {
                    PadWorld.Generate(pad.gameObject);
                    if (!PadWorld.Geometry(pad.gameObject).Generated)
                        throw new InvalidOperationException("The game couldn't build a crossing pad at its track location.");
                }
                Physics.SyncTransforms();
                if (SceneHierarchy.PathOf(made.transform) != identity.Path) throw new InvalidOperationException("The mod object did not get its target path.");
                standing.RemoveWhere(go => go == null);
                standing.Add(made);
                if (bridge) {
                    bridgeCopies.RemoveWhere(go => go == null);
                    bridgeCopies.Add(made);
                }
                // The rules read the hierarchy again, so the mod object gets its verdict and its key.
                NativeSceneObjects.Invalidate();
                return made;
            } catch {
                if (made != null) { made.SetActive(false); UnityEngine.Object.Destroy(made); }
                throw;
            }
        }

        void BindPad(GameObject pad, TrackLocation location) {
            var world = PadWorld ?? throw new InvalidOperationException(ModObjects.Unavailable);
            var lengths = world.SegmentLengths(location.Segment);
            if (lengths.Count != 1 || location.Distance > lengths[0] + 0.001)
                throw new InvalidOperationException("The patcher can't rebuild the mod object because the crossing pad's saved location is no longer on the track. Correct the location in the scene patch file and reload the map. Once the pad loads, you can rebind it on the Connections tab.");
            var fromA = location.End == "a" ? location.Distance : lengths[0] - location.Distance;
            world.SetLocation(pad, PadDistance.Along(location.Segment, fromA, lengths[0]));
        }

        // The model and build of an object: its components and the components of its parts in hierarchy order, with the
        // meshes and materials they show, by asset name. Names of objects are left out: identical objects carry the
        // names of their places. Below a prop instance nothing is read: the game loads that model itself, named by the
        // prop instance's identifier. The signature starts with its version and the number of objects it read, so
        // Identical passes over every object of another size without reading it.
        public override string BuildOf(object source) {
            var from = source as GameObject;
            if (from == null) return null;
            try {
                var text = new StringBuilder();
                var count = Describe(from.transform, 0, text);
                using (var sha = SHA256.Create()) {
                    var digest = sha.ComputeHash(Encoding.UTF8.GetBytes(text.ToString()));
                    return BuildVersion + count.ToString(CultureInfo.InvariantCulture) + ":" + BitConverter.ToString(digest, 0, 16).Replace("-", "").ToLowerInvariant();
                }
            } catch (Exception e) {
                PatcherLog.Debug("Couldn't read the model and build of the mod object's source: " + PatcherLog.Reason(e, useBaseException: true));
                return null;
            }
        }
        const string BuildVersion = "v1:";
        static int Describe(Transform t, int depth, StringBuilder text) {
            text.Append(depth).Append('|');
            var prop = false;
            foreach (var component in t.GetComponents<Component>()) {
                if (component == null) { text.Append("?;"); continue; }
                var type = component.GetType().FullName;
                text.Append(type);
                if (component is MeshFilter filter) text.Append('=').Append(AssetName(filter.sharedMesh));
                else if (component is SkinnedMeshRenderer skinned) text.Append('=').Append(AssetName(skinned.sharedMesh));
                if (component is Renderer renderer) { text.Append('='); foreach (var material in renderer.sharedMaterials) text.Append(AssetName(material)).Append(','); }
                if (component is PropInstance propInstance) { prop = true; text.Append('=').Append(propInstance.identifier); }
                text.Append(';');
            }
            text.Append('\n');
            var count = 1;
            if (!prop) for (var i = 0; i < t.childCount; i++) if (!MadeWhileRunning(t.GetChild(i))) count += Describe(t.GetChild(i), depth + 1, text);
            return count;
        }
        // The name of a mesh or material asset. A mesh the game makes while it runs, such as the mesh of a text, has none
        // that stays the same; a material the game copies keeps its asset's name with " (Instance)".
        static string AssetName(UnityEngine.Object asset) {
            if (asset == null) return "";
            if (asset is Mesh && (asset.hideFlags & HideFlags.DontSave) != 0) return "runtime";
            var name = asset.name ?? "";
            const string Instance = " (Instance)";
            while (name.EndsWith(Instance, StringComparison.Ordinal)) name = name.Substring(0, name.Length - Instance.Length);
            return name;
        }
        // What the running game or a mod put below an object is no part of its model and build, so the signature of an
        // object is the same whatever the game has done with it: a mesh the game generated, such as the mesh of a
        // crossing pad, which the game marks as not saved; the bell player a crossing controller made beneath itself;
        static bool MadeWhileRunning(Transform child) {
            var go = child.gameObject;
            if ((go.hideFlags & HideFlags.DontSave) != 0) return true;
            var parent = child.parent;
            var controller = parent == null ? null : parent.GetComponent<GradeCrossingController>();
            return controller != null && CrossingAccess.BellPlayer(controller)?.gameObject == go;
        }
        // The number of objects Describe reads below and at the object, without building the description.
        static int Size(Transform t, Dictionary<Transform, int> sizes) {
            var count = 1;
            var prop = t.GetComponent<PropInstance>() != null;
            for (var i = 0; i < t.childCount; i++) { var below = Size(t.GetChild(i), sizes); if (!prop && !MadeWhileRunning(t.GetChild(i))) count += below; }
            sizes[t] = count;
            return count;
        }
        // The loaded objects of the source's scene with its component and the build, in the fixed order: by hierarchy
        // path in ordinal order, then by sibling index. Mod objects and what stands below them are not listed.
        public override IReadOnlyList<SourceInstance> Identical(TargetIdentity source, string build) {
            if (source == null || build == null || !build.StartsWith(BuildVersion, StringComparison.Ordinal)) return Array.Empty<SourceInstance>();
            var sizeText = build.Substring(BuildVersion.Length).Split(':')[0];
            if (!Int32.TryParse(sizeText, NumberStyles.None, CultureInfo.InvariantCulture, out var size)) return Array.Empty<SourceInstance>();
            return Loaded(source, (go, objects) => objects == size && BuildOf(go) == build);
        }
        // Every loaded object of the source's scene with its component, whatever its build, in the same fixed order.
        public override IReadOnlyList<SourceInstance> Instances(TargetIdentity source) => source == null ? Array.Empty<SourceInstance>() : Loaded(source, (go, objects) => true);
        IReadOnlyList<SourceInstance> Loaded(TargetIdentity source, Func<GameObject, int, bool> keep) {
            var found = new List<KeyValuePair<Transform, string>>();
            var component = SceneryAccess.ResolveComponentType(source.Component);
            if (component == null) return Array.Empty<SourceInstance>();
            for (var i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++) {
                var loaded = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                if (!loaded.IsValid() || !loaded.isLoaded || loaded.name != source.Scene) continue;
                var sizes = new Dictionary<Transform, int>();
                foreach (var root in loaded.GetRootGameObjects()) if (root != null) Size(root.transform, sizes);
                foreach (var pair in sizes) {
                    var go = pair.Key.gameObject;
                    if (go.GetComponent(component) == null || IsModObject(go)) continue;
                    var path = SceneHierarchy.PathOf(pair.Key);
                    if (ModObjects.Within(path) || NativeSceneObjects.ScopeExclusion(go) != null || !keep(go, pair.Value)) continue;
                    found.Add(new KeyValuePair<Transform, string>(pair.Key, path));
                }
            }
            return found.OrderBy(p => p.Value, StringComparer.Ordinal).ThenBy(p => p.Key.GetSiblingIndex()).Select(p => new SourceInstance(p.Value, p.Key.gameObject)).ToArray();
        }

        // Discards the mesh the source's builder generated along the source's track.
        static void ClearPadMesh(TrackMarker marker) {
            var builder = marker.GetComponent<TrackCurveMeshBuilder>();
            var container = CrossingAccess.MeshContainer(builder);
            if (container == null) return;
            for (var child = container.childCount - 1; child >= 0; child--) UnityEngine.Object.DestroyImmediate(container.GetChild(child).gameObject);
        }
        // The copy's object at the place in the hierarchy where the source has the item, or null.
        static Transform TwinOf(Transform root, Transform item, Transform copy) {
            var steps = new List<int>();
            for (var t = item; t != root; t = t.parent) { if (t == null) return null; steps.Add(t.GetSiblingIndex()); }
            var at = copy;
            for (var i = steps.Count - 1; i >= 0; i--) { if (steps[i] >= at.childCount) return null; at = at.GetChild(steps[i]); }
            return at;
        }
        // The copy of the bell player that the source's crossing controller made beneath itself when it started
        // (GradeCrossingController.CreateBellPlayer), or null. The copy's controller makes its own when it starts.
        static GameObject SourceBell(GameObject from, GameObject made) {
            var controller = from.GetComponent<GradeCrossingController>();
            if (controller == null) return null;
            var player = CrossingAccess.BellPlayer(controller);
            if (player == null || !player.transform.IsChildOf(from.transform) || player.transform == from.transform) return null;
            var twin = TwinOf(from.transform, player.transform, made.transform);
            return twin == null || twin.name != player.name ? null : twin.gameObject;
        }
        // The objects at and below a crossing, or a crossing pad, that a mod object made from it does not hold: the
        // whistle signs, which are track markers other than pads and no members of the crossing, the lights, gates and
        // bells a mod added, and the surface each pad's builder generated along its track, which a pad shows again once
        // it is bound. Empty for any other object. The placing ghost keeps the generated surface as a visual.
        internal static List<GameObject> NotHeld(GameObject root, bool includePadMeshes = false) {
            var left = new List<GameObject>();
            if (root == null) return left;
            var markers = root.GetComponentsInChildren<TrackMarker>(true).Where(m => m != null).ToArray();
            var pads = markers.Where(IsPad).ToArray();
            if (root.GetComponent<GradeCrossingController>() == null && pads.Length == 0) return left;
            foreach (var marker in markers) if (marker.gameObject != root && !IsPad(marker)) left.Add(marker.gameObject);
            foreach (var node in root.GetComponentsInChildren<Transform>(true))
                if (node != root.transform && ModObjects.IsPath(node.name)) left.Add(node.gameObject);
            if (includePadMeshes) return left;
            foreach (var pad in pads) {
                var builder = pad.GetComponent<TrackCurveMeshBuilder>();
                var container = CrossingAccess.MeshContainer(builder);
                if (container != null)
                    for (var child = 0; child < container.childCount; child++) left.Add(container.GetChild(child).gameObject);
            }
            return left;
        }
        // Makes the copy of a crossing independent of its source (Railroader 0.6.3). A crossing controller evaluates the
        // track spans of its circuit sets on every pass (GradeCrossingController.LoopCoroutine). A span registers under
        // its ID when it is enabled and removes that ID when it is disabled (TrackSpan.OnEnable, OnDisable), and a track
        // marker does the same with its marker ID (TrackMarker.OnEnable, OnDisable), so a copy that started with its
        // source's spans or marker IDs would take the source's registrations and remove them when it leaves. The copy
        // therefore holds no circuit and no span: its detection starts empty and is what its mod adds. The whistle signs
        // and separately duplicated masts stay with the source, as does the source controller's bell player. Each pad of the copy takes the
        // marker ID given for it and no track location. Nothing here runs for a source that is no crossing.
        static void StandAlone(GameObject made, GameObject sourceBell, IReadOnlyList<string> partMarkerIds) {
            var controller = made.GetComponent<GradeCrossingController>();
            // A crossing without signals has no controller: its crossing object holds its pads.
            if (controller == null && Pads(made).Count == 0) {
                if (partMarkerIds.Count != 0) throw new InvalidOperationException(ModObjects.PartMarkerIdCount(0, partMarkerIds.Count));
                return;
            }
            if (controller != null) controller.circuitSets = new List<GradeCrossingController.CircuitSet>();
            var leaving = new List<GameObject>();
            foreach (var span in made.GetComponentsInChildren<TrackSpan>(true)) {
                // A span stands on an object of its own; one that shares its object leaves alone.
                var go = span.gameObject;
                if (go == made || go.transform.childCount != 0 || go.GetComponents<Component>().Length != 2) UnityEngine.Object.DestroyImmediate(span);
                else leaving.Add(go);
            }
            leaving.AddRange(NotHeld(made));
            if (sourceBell != null) leaving.Add(sourceBell);
            foreach (var go in leaving) if (go != null) UnityEngine.Object.DestroyImmediate(go);
            // A game-object culler switches the objects on its list; what left the copy leaves the list.
            foreach (var culler in made.GetComponentsInChildren<GameObjectCuller>(true))
                culler.gameObjects?.RemoveAll(item => item == null);
            var pads = Pads(made);
            if (pads.Count != partMarkerIds.Count) throw new InvalidOperationException(ModObjects.PartMarkerIdCount(pads.Count, partMarkerIds.Count));
            for (var i = 0; i < pads.Count; i++) { pads[i].id = partMarkerIds[i]; pads[i].Location = null; ClearPadMesh(pads[i]); }
        }
        // A key-value object with a global ID registers under that ID while it is enabled, and the game keeps its
        // values under the ID in the save and between the peers of a multiplayer game (GlobalKeyValueObject.OnEnable,
        // StateManager.RegisterPropertyObject). A crossing controller publishes its lights, gates and bell there. Each
        // such object of the copy takes an ID of its own before it starts, so the copy never shares that state with
        // its source and never removes the source's registration.
        static void OwnGlobalIds(GameObject made, string path) {
            foreach (var global in made.GetComponentsInChildren<GlobalKeyValueObject>(true))
                global.globalObjectId = ModObjects.OwnGlobalId(global.globalObjectId, path);
        }
        const string OriginTargetType = "Helpers.WorldTransformerTarget";
        // Brings the copy, still inactive below the holder, to the state a scene object has before the game starts it.
        // A copy takes what the game made of its source while it ran: renderers and objects a culler hid because the
        // camera is far from the source, a light the night light controller dimmed, and the model a prop instance
        // loaded. The copy's own components start from that state, so what the game hid at the source would stay
        // hidden at the copy. Each step is independent: one that fails is logged and the others still run.
        static void Prepare(GameObject from, GameObject made) {
            var sources = from.GetComponentsInChildren<Component>(true);
            var copies = made.GetComponentsInChildren<Component>(true);
            // The copy holds the source's components in the same order, so a component of the source has its twin.
            var paired = sources.Length == copies.Length;
            for (var i = 0; paired && i < sources.Length; i++) paired = (sources[i] == null) == (copies[i] == null) && (sources[i] == null || sources[i].GetType() == copies[i].GetType());
            Component Twin(Component source) { var at = paired && source != null ? Array.IndexOf(sources, source) : -1; return at < 0 ? null : copies[at]; }
            void Step(string what, Action run) {
                try { run(); } catch (Exception e) { PatcherLog.Debug("A mod object could not be prepared (" + what + "): " + PatcherLog.Reason(e, useBaseException: true)); }
            }
            string TypeOf(Component component) => component == null ? null : component.GetType().FullName;
            // A renderer culler keeps only the renderers that are enabled when it starts: the ones its source culler
            // switched off are switched on again in the copy.
            Step("renderer cullers", () => {
                void Restore(RendererCuller culler) {
                    var held = CullingAccess.Renderers(culler);
                    if (held == null) return;
                    foreach (var renderer in held) if (Twin(renderer) is Renderer twin) twin.enabled = true;
                }
                for (var i = 0; i < copies.Length; i++) {
                    if (!(copies[i] is RendererCuller)) continue;
                    if (paired) Restore((RendererCuller)sources[i]);
                    else foreach (var renderer in copies[i].GetComponentsInChildren<Renderer>(true)) renderer.enabled = true;
                }
                // A part can leave its group's culler behind. Restore only the renderers that culler held within the
                // source. Renderers that were already disabled when the culler started are absent from its list.
                if (paired)
                    for (var parent = from.transform.parent; parent != null; parent = parent.parent)
                        foreach (var culler in parent.GetComponents<RendererCuller>()) Restore(culler);
            });
            // A game-object culler switches the objects on its list, and a simple culler its own object: each is on
            // until its culler in the copy decides.
            Step("object cullers", () => {
                foreach (var culler in copies) {
                    if (culler is GameObjectCuller switcher && switcher.gameObjects != null)
                        foreach (var switched in switcher.gameObjects) if (switched != null && switched.transform.IsChildOf(made.transform)) switched.SetActive(true);
                    if (culler is SimpleCuller) culler.gameObject.SetActive(true);
                }
            });
            // The night light controller takes the light's intensity at its start as the full intensity.
            Step("night lights", () => {
                for (var i = 0; paired && i < copies.Length; i++) {
                    if (!(copies[i] is NightLightController copyLight) || !(sources[i] is NightLightController sourceLight)) continue;
                    if (copyLight.light != null && SceneryAccess.TryLightIntensityMultiplier(sourceLight, out var full)) copyLight.light.intensity = full;
                }
            });
            // A copy takes no game role of its source: a milepost copy is never the origin of its prefix.
            Step("game roles", () => {
                foreach (var copy in copies) SceneryAccess.ClearNotCopiedRoleFlags(copy);
            });
            // The copy moves with the origin through its parent; a registration of its own would shift it twice.
            Step("origin targets", () => { foreach (var target in copies) if (TypeOf(target) == OriginTargetType) UnityEngine.Object.DestroyImmediate(target); });
            // A prop instance loads its model itself: the copied model goes, and the copy keeps the source's styles.
            Step("prop instances", () => {
                for (var i = 0; i < copies.Length; i++) {
                    if (!(copies[i] is PropInstance copyProp)) continue;
                    if (paired && sources[i] is PropInstance sourceProp) copyProp.PlacementStyles = sourceProp.PlacementStyles;
                    var prop = copyProp.transform;
                    for (var child = prop.childCount - 1; child >= 0; child--) UnityEngine.Object.DestroyImmediate(prop.GetChild(child).gameObject);
                }
            });
            // Unlike the steps above, this one must hold: a copy that a switch of the game still followed would not
            // be standalone, so a failure refuses the build.
            StandBuilt(from, made, source => paired && Array.IndexOf(sources, source.transform) is int at && at >= 0 ? ((Transform)copies[at]).gameObject : null);
        }

        // The switches of the game that set objects active or inactive (Railroader 0.6.3). A construction controller
        // (Game.Mow.TrackConstructionScenery.UpdateVisibility) sets the targets of its entries by the construction state of
        // its track segments, which base-game progression drives: a map feature enables their track groups
        // (MapFeatureManager.UpdateGraphGroups, Graph.SetGroupEnabled) and a construction milestone sets their state
        // (TrackConstructionMilestone). A map feature also sets gameObjectsEnableOnUnlock by whether it is unlocked
        // (MapFeatureManager.UpdateFeatureForUnlocked), a progression controller its two lists by its progression state
        // (ProgressionEntityObjectController), and a map object activation its own object by its unlock key.
        // A mod object stands built and active from its placement, whatever the progression and the construction state,
        // and no switch of the game ever sets it: every object of the copy that a switch names takes the activity it has
        // with all track complete, every feature unlocked and every progression enabled, and the switches inside the
        // copy, whose lists Unity pointed at the copy's own objects, are removed. Switches elsewhere keep naming the source.
        // twin gives the copy's object for an object of the source, or null.
        static void StandBuilt(GameObject from, GameObject made, Func<GameObject, GameObject> twin) {
            GameObject Copied(GameObject target, bool inside) {
                if (target == null) return null;
                if (inside) return target.transform.IsChildOf(made.transform) ? target : null;
                return target.transform.IsChildOf(from.transform) ? twin(target) ?? throw new InvalidOperationException("Couldn't find a match for " + target.name + " in the mod object.") : null;
            }
            void Set(IEnumerable<GameObject> list, bool inside, bool active) {
                if (list == null) return;
                foreach (var item in list) Copied(item, inside)?.SetActive(active);
            }
            IEnumerable<T> Switches<T>(bool inside) where T : Component =>
                inside ? made.GetComponentsInChildren<T>(true)
                : Resources.FindObjectsOfTypeAll<T>().Where(c => c != null && c.gameObject.scene.IsValid() && c.gameObject.scene.isLoaded && !c.transform.IsChildOf(made.transform));
            foreach (var inside in new[] { false, true }) {
                foreach (var controller in Switches<TrackConstructionScenery>(inside))
                    if (controller.entries != null)
                        foreach (var entry in controller.entries)
                            Set(entry.targets, inside, ConstructionSegmentRule.ShownWhenComplete(entry.condition.ToString(), (int)entry.trackConstructionState));
                foreach (var feature in Switches<MapFeature>(inside)) Set(feature.gameObjectsEnableOnUnlock, inside, true);
                foreach (var controller in Switches<ProgressionEntityObjectController>(inside)) {
                    if (!SceneryAccess.HasProgressionLists) throw new MissingFieldException(typeof(ProgressionEntityObjectController).FullName, "activeOnProgressionEnabled");
                    Set(SceneryAccess.ActiveOnProgressionEnabled(controller), inside, true);
                    Set(SceneryAccess.InactiveOnProgressionEnabled(controller), inside, false);
                }
            }
            foreach (var own in Switches<TrackConstructionScenery>(true)) UnityEngine.Object.DestroyImmediate(own);
            foreach (var own in Switches<MapFeature>(true)) UnityEngine.Object.DestroyImmediate(own);
            foreach (var own in Switches<ProgressionEntityObjectController>(true)) UnityEngine.Object.DestroyImmediate(own);
            foreach (var own in Switches<MapObjectActivation>(true)) UnityEngine.Object.DestroyImmediate(own);
            // The copy itself starts active, whatever a switch did to its source.
            if (!made.activeSelf) made.SetActive(true);
        }

        public override void Remove(object modObject) {
            var made = modObject as GameObject;
            standing.Remove(made);
            bridgeCopies.Remove(made);
            if (made != null) pathNames.Remove(made);
            standing.RemoveWhere(go => go == null);
            if (made == null) return;
            if (mastControllers.TryGetValue(made, out var controller)) {
                CrossingMastBells.Unregister(made, controller);
                GroupWorld.UnregisterCrossingMast(controller, made);
                mastControllers.Remove(made);
            }
            // Disabling first lets its components leave what they registered with, such as the map and the cullers;
            // the game destroys the object at the end of the frame.
            // Until then it stands under no path of the map, so its target path is free again at once.
            made.SetActive(false);
            made.name = "CrankyAnt Scene Patcher removed mod object";
            made.transform.SetParent(Holder(), true);
            UnityEngine.Object.Destroy(made);
            NativeSceneObjects.Invalidate();
        }
    }
}
