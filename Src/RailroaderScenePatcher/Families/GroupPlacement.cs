// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Helpers;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families.Crossings;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.World;
using Scenery;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    internal static class GroupPlacement {
        internal static IReadOnlyList<GameObject> StayingTrackObjects(GameObject root, bool includeSpans) {
            var found = new List<GameObject>();
            foreach (var marker in root.GetComponentsInChildren<TrackMarker>(true))
                if (marker != null && marker.gameObject != root) found.Add(marker.gameObject);
            if (includeSpans)
                foreach (var span in root.GetComponentsInChildren<TrackSpan>(true))
                    if (span != null && span.gameObject != root) found.Add(span.gameObject);
            return found.Distinct().ToArray();
        }

        internal static bool Supports(TargetIdentity identity) =>
            identity != null && (identity.Structure == SceneObjects.Structure
                || identity.Structure == CrossingCoverageScene.Structure
                || identity.Structure == CrossingObjectScene.Structure);

        // Measured in root rigid frame using serialized bounds/transforms so culled parts are still included.
        internal static ObjectMarkingGroupPiece Read(GameObject root, TargetIdentity identity, TrackPlacedObjects trackPlaced) {
            if (root == null || !Supports(identity)) return null;
            var ordinary = identity.Structure == SceneObjects.Structure;
            var crossing = identity.Structure == CrossingCoverageScene.Structure;
            var members = NativeSceneObjects.RangeParts(root);
            if (ordinary && !members.Any(part => part != null && !NativeSceneObjects.SeparateFrom(root.transform, part.transform)
                && !trackPlaced.Contains(part))) return null;

            var frame = root.transform;
            var staying = ordinary ? null : new HashSet<GameObject>(StayingTrackObjects(root, crossing));
            bool Moves(Transform part) {
                if (Transient(part, frame) || NativeSceneObjects.SeparateFrom(frame, part)) return false;
                for (var t = part; t != null && t != frame; t = t.parent)
                    if (staying?.Contains(t.gameObject) == true || trackPlaced.Contains(t.gameObject) ||
                        t.GetComponent<TrackCurveMeshBuilder>() != null || t.GetComponent<TrackSpan>() != null) return false;
                return true;
            }
            var toLocal = Quaternion.Inverse(frame.rotation);
            var origin = frame.position;
            WorldPoint Local(Vector3 point) => Point(toLocal * (point - origin));
            bool Animated(Transform part) => NativeSceneObjects.Animated(part, frame) || crossing && CrossingDeviceWorld.AnimatedPart(part, frame);

            var parts = new List<(WorldPoint Position, IReadOnlyList<WorldPoint> Bounds, bool Moves)>();
            var hasBounds = new HashSet<Transform>();
            void Add(Transform part, IReadOnlyList<WorldPoint> bounds) {
                parts.Add((Local(part.position), bounds, true));
                for (var t = part; t != null && hasBounds.Add(t) && t != frame; t = t.parent) { }
            }
            // [DEBUG-fixf] Per-renderer decisions for groups that hold a prop.
            var trace = root.GetComponentInChildren<PropInstance>(true) != null ? new List<string>() : null;
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true)) {
                if (trace != null && renderer != null) {
                    var t = renderer.transform;
                    var why = !SceneObjectRules.GivesPresence(renderer.GetType().FullName, true, false, false) ? "skipped: no presence"
                        : Transient(t, frame) ? "skipped: runtime object"
                        : NativeSceneObjects.SeparateFrom(frame, t) ? "skipped: separate part"
                        : !Moves(t) ? "skipped: stays with track"
                        : Animated(t) ? "skipped: animated"
                        : MeshBounds(renderer, Local) is WorldPoint[] b ? "mesh bounds " + FrameTrace.Box(b) : "position only (static batch " + renderer.isPartOfStaticBatch + ")";
                    var path = new List<string>();
                    for (var u = t; u != null && u != frame; u = u.parent) path.Insert(0, u.name + ((u.gameObject.hideFlags & HideFlags.DontSave) != 0 ? "[DontSave]" : "") + (SceneryAccess.IsPropModel(u) ? "[model]" : ""));
                    trace.Add(String.Join("/", path) + " (" + renderer.GetType().Name + ", enabled " + renderer.enabled + "): " + why);
                }
                if (renderer == null || !SceneObjectRules.GivesPresence(renderer.GetType().FullName, true, false, false) ||
                    !Moves(renderer.transform) || Animated(renderer.transform)) continue;
                Add(renderer.transform, MeshBounds(renderer, Local));
            }
            foreach (var component in root.GetComponentsInChildren<BulkScenery>(true)) {
                if (component == null || (!(component is Pile) && !(component is LogPond)) || !Moves(component.transform) || Animated(component.transform)) continue;
                Add(component.transform, WorldSelectionOverlay.PileBox(component)?.Select(point => Local(Vector(point))).ToArray());
            }
            foreach (var member in members)
                if (member != null && !hasBounds.Contains(member.transform) && Moves(member.transform))
                    parts.Add((Local(member.transform.position), null, true));

            var result = ObjectMarkingGeometry.MovingGroupPiece(parts);
            if (trace != null) {
                var props = Props(root);
                var head = "Group piece read by " + FrameTrace.Reader + " for " + SceneHierarchy.PathOf(root.transform) + " (instance " + root.GetInstanceID() + "): "
                    + FrameTrace.Piece(result) + " in group space; " + parts.Count + " parts, " + props.Length + " props, " + LoadedModels(props) + " models loaded.";
                FrameTrace.Note("read|" + FrameTrace.Reader + "|" + root.GetInstanceID(), head + String.Join("|", trace), () => head + " Renderers: " + String.Join(" | ", trace));
            }
            return result;
        }

        // Runtime objects stay out of the frame, except the model a PropInstance loads near the camera: the player sees it as the object.
        // Inside that model no flag counts, whatever the game gives its descendants; above it, the usual rule applies.
        static bool Transient(Transform part, Transform frame) {
            var transient = false;
            for (var t = part; t != null && t != frame; t = t.parent) {
                if (SceneryAccess.IsPropModel(t)) { transient = false; continue; }
                if ((t.gameObject.hideFlags & HideFlags.DontSave) != 0) transient = true;
            }
            return transient;
        }
        // A group's frame changes when one of these props loads or unloads its model; see LoadedModels.
        internal static PropInstance[] Props(GameObject root) =>
            root == null ? Array.Empty<PropInstance>() : root.GetComponentsInChildren<PropInstance>(true);
        internal static int LoadedModels(IReadOnlyList<PropInstance> props) => SceneryAccess.LoadedPropModels(props);

        static WorldPoint[] MeshBounds(Renderer renderer, Func<Vector3, WorldPoint> local) {
            // Batched meshes share whole-batch bounds; fall back to transform position.
            if (renderer.isPartOfStaticBatch) return null;
            var mesh = renderer is SkinnedMeshRenderer skinned ? skinned.sharedMesh : renderer.GetComponent<MeshFilter>()?.sharedMesh;
            if (mesh == null) return null;
            var matrix = renderer.transform.localToWorldMatrix;
            return WorldSelectionOverlay.BoxCorners(mesh.bounds).Select(point => local(matrix.MultiplyPoint3x4(Vector(point)))).ToArray();
        }

        internal static ObjectMarkingGroupPiece InScene(ObjectMarkingGroupPiece piece, Transform root, Vector3 origin) {
            var rotation = root.rotation;
            var position = SceneCoordinates.ToScene(NativeInventory.MapPosition(root), origin);
            return piece.InWorld(point => Point(position + rotation * Vector(point)));
        }
        static WorldPoint Point(Vector3 point) => new WorldPoint(point.x, point.y, point.z);
        static Vector3 Vector(WorldPoint point) => new Vector3((float)point.X, (float)point.Y, (float)point.Z);
    }
}
