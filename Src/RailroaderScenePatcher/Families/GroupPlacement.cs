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
    // The moving piece of a group for the placement frame: the bounds of the parts that move with the top object.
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
            var members = GroupMembership.RangeParts(root);
            bool MovesWithGroup(GameObject part) =>
                part != null && !GroupMembership.SeparateFrom(root.transform, part.transform) && !trackPlaced.Contains(part);
            if (ordinary && !members.Any(MovesWithGroup)) return null;

            var frame = root.transform;
            var staying = ordinary ? null : new HashSet<GameObject>(StayingTrackObjects(root, crossing));
            bool Moves(Transform part) {
                if (Transient(part, frame) || GroupMembership.SeparateFrom(frame, part)) return false;
                for (var t = part; t != null && t != frame; t = t.parent) {
                    if (Stays(t)) return false;
                }
                return true;
            }
            bool Stays(Transform t) =>
                staying?.Contains(t.gameObject) == true
                || trackPlaced.Contains(t.gameObject)
                || t.GetComponent<TrackCurveMeshBuilder>() != null
                || t.GetComponent<TrackSpan>() != null;
            var toLocal = Quaternion.Inverse(frame.rotation);
            var origin = frame.position;
            WorldPoint Local(Vector3 point) => Point(toLocal * (point - origin));
            bool Animated(Transform part) =>
                SceneVerdicts.Animated(part, frame) || crossing && CrossingDeviceWorld.AnimatedPart(part, frame);
            bool Counts(Transform part) => Moves(part) && !Animated(part);

            var parts = new List<(WorldPoint Position, IReadOnlyList<WorldPoint> Bounds, bool Moves)>();
            var hasBounds = new HashSet<Transform>();
            void Add(Transform part, IReadOnlyList<WorldPoint> bounds) {
                parts.Add((Local(part.position), bounds, true));
                for (var t = part; t != null && hasBounds.Add(t) && t != frame; t = t.parent) { }
            }
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true)) {
                if (renderer == null) continue;
                var givesPresence = SceneObjectRules.GivesPresence(renderer.GetType().FullName, true, false, false);
                if (givesPresence && Counts(renderer.transform)) Add(renderer.transform, MeshBounds(renderer, Local));
            }
            foreach (var component in root.GetComponentsInChildren<BulkScenery>(true)) {
                var pile = component is Pile || component is LogPond;
                if (component == null || !pile || !Counts(component.transform)) continue;
                var corners = ObjectPiles.Box(component);
                Add(component.transform, corners?.Select(point => Local(Vector(point))).ToArray());
            }
            foreach (var member in members) {
                if (member == null || hasBounds.Contains(member.transform) || !Moves(member.transform)) continue;
                parts.Add((Local(member.transform.position), null, true));
            }

            return GroupMarkingGeometry.MovingGroupPiece(parts);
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

        // A piece read for a group, kept until one of the group's props loads or unloads its model,
        // because the frame encloses that model only while it is loaded.
        internal sealed class KeptPiece {
            readonly PropInstance[] props;
            readonly int models;

            internal KeptPiece(GameObject root, Func<ObjectMarkingGroupPiece> read) {
                props = root == null ? Array.Empty<PropInstance>() : root.GetComponentsInChildren<PropInstance>(true);
                Piece = read();
                models = SceneryAccess.LoadedPropModels(props);
            }
            internal ObjectMarkingGroupPiece Piece { get; }

            internal bool Current => models == SceneryAccess.LoadedPropModels(props);
        }

        static WorldPoint[] MeshBounds(Renderer renderer, Func<Vector3, WorldPoint> local) {
            // Batched meshes share whole-batch bounds; fall back to transform position.
            if (renderer.isPartOfStaticBatch) return null;
            var mesh = renderer is SkinnedMeshRenderer skinned ? skinned.sharedMesh : renderer.GetComponent<MeshFilter>()?.sharedMesh;
            if (mesh == null) return null;
            var matrix = renderer.transform.localToWorldMatrix;
            return WorldSpace
                .BoxCorners(mesh.bounds)
                .Select(point => local(matrix.MultiplyPoint3x4(Vector(point))))
                .ToArray();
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
