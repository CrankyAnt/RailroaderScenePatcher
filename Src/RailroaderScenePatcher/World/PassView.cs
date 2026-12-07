// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using UnityEngine;

namespace RailroaderScenePatcher.World {
    // The camera of one pass, read once so that every shape of the pass is projected with the same view.
    // Screen points have their origin at the top left, like the pointer positions the overlay compares them with.
    internal sealed class PassView {
        // How far outside the screen a far object's position may lie and still be projected.
        const float ScreenMargin = 64f;

        internal PassView(Camera camera, Vector3 origin) {
            Camera = camera;
            Origin = origin;
            At = camera.transform.position;
            Eye = WorldSpace.Point(At);
            Projection = ProjectionOf(camera);
            View = ViewOf(camera);
        }

        internal Camera Camera { get; }
        // The offset from map positions to scene positions.
        internal Vector3 Origin { get; }
        // The camera position in the scene.
        internal Vector3 At { get; }
        internal WorldPoint Eye { get; }
        internal Func<WorldPoint, ClipPoint> Projection { get; }
        internal ScreenRect View { get; }

        internal Vector3 SceneOf(SpatialCandidate candidate) => SceneCoordinates.ToScene(candidate.Position, Origin);
        internal float DistanceTo(SpatialCandidate candidate) => (At - SceneOf(candidate)).magnitude;
        internal bool IsBeyond(Vector3 scenePoint, float range) => (scenePoint - At).sqrMagnitude > range * range;

        internal Vector3 ScreenAt(Vector3 scenePoint) {
            var projected = Camera.WorldToScreenPoint(scenePoint);
            projected.y = Screen.height - projected.y;
            return projected;
        }

        internal Vector3 ScreenAtMap(Vector3 mapPoint) => ScreenAt(SceneCoordinates.ToScene(mapPoint, Origin));

        internal bool InFront(Vector3 screenPoint) => screenPoint.z >= Camera.nearClipPlane && screenPoint.z <= Camera.farClipPlane;

        internal static bool FarOffScreen(Vector3 screenPoint) {
            var pastSide = screenPoint.x < -ScreenMargin || screenPoint.x > Screen.width + ScreenMargin;
            var pastTopOrBottom = screenPoint.y < -ScreenMargin || screenPoint.y > Screen.height + ScreenMargin;
            return pastSide || pastTopOrBottom;
        }

        static Func<WorldPoint, ClipPoint> ProjectionOf(Camera camera) {
            var toClip = camera.projectionMatrix * camera.worldToCameraMatrix;
            return p => {
                var clip = toClip * new Vector4((float)p.X, (float)p.Y, (float)p.Z, 1);
                return new ClipPoint(clip.x, clip.y, clip.z, clip.w);
            };
        }

        static ScreenRect ViewOf(Camera camera) {
            var view = camera.pixelRect;
            return ScreenRect.FromEdges(view.xMin, Screen.height - view.yMax, view.xMax, Screen.height - view.yMin);
        }
    }
}
