// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Helpers.Culling;
using Map.Runtime.MaskComponents;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    // Location sign family (rules in Core LocationSigns, terrain tiles via NativeTerrainWorld).
    internal sealed class LocationSignFamily : UnityTargetWorld<BoardObservation> {
        readonly NativeTerrainWorld terrain;

        public override FamilyId FamilyId => FamilyId.LocationSign;
        public override bool MovesGroundMasks => false;
        protected override string DependencyText => null;
        protected override string OperationsText => "Move, rotate, enable, or disable this location sign.";
        protected override bool KeepStructureWhenRefused => true;
        protected override string UnavailableRefusalText => "Location sign editing is unavailable";
        protected override string ExpectedComponent => LocationSigns.CullerType;
        protected override string MissingTargetMessage => "The location sign no longer exists";
        protected override bool FloatingOriginOnly => true;
        protected override bool SyncPhysics => false;

        internal LocationSignFamily() { }

        LocationSignFamily(NativeTerrainWorld terrain) {
            this.terrain = terrain ?? throw new ArgumentNullException(nameof(terrain));
        }

        public override SceneTargetHandler CreateHandler(FamilyRegistrationContext context) {
            _ = ModScenePatchFiles.MapIds();
            if (!SceneCoordinates.Available) throw new InvalidOperationException("Location sign prerequisites unavailable");
            SceneCoordinates.CheckHooks();
            CullingAccess.RequireRendererCuller();
            CullingAccess.RequireManagerSpheres();
            TerrainMaskAccess.RequireBoardTerrainMembers();
            if (context.TerrainWorld == null) throw new InvalidOperationException("Location sign prerequisites unavailable");
            var world = new LocationSignFamily(context.TerrainWorld);
            var handler = new LocationSigns(world, context.TerrainWorld);
            context.LocationSigns = handler;
            return handler;
        }

        public override void OnUnavailable(FamilyRegistrationContext context, string reason) {
            var message = $"The patcher couldn't prepare to change location signs: {reason}";
            context.SetStatus?.Invoke(message);
            context.Report?.Invoke("capability", $"{message}. {PatcherLog.ReportToAuthor}");
            context.Capabilities.AddUnavailable(Structure, message);
        }

        protected override bool MatchesTarget(GameObject go) {
            var signParts = go.GetComponent<RendererCuller>() != null && go.GetComponent<CircleMapMask>() != null;
            return signParts && NativeSceneObjects.ScopeExclusion(go) == null;
        }

        protected override Refusal ObserveRefusal(GameObject target, FamilyObservationContext context) {
            if (context.LocationSignAvailable != null && !context.LocationSignAvailable())
                return new Refusal(RefusalCode.State, "Location sign editing is unavailable");
            return base.ObserveRefusal(target, context);
        }

        protected override Refusal CheckTarget(GameObject board) {
            if (board == null) return new Refusal(RefusalCode.Scene, "The location sign's scene isn't loaded");
            return LocationSigns.RefusalDetail(ReadFacts(board));
        }

        protected override BoardObservation ObserveObject(GameObject board) =>
            new BoardObservation(ReadRootState(board), ReadFacts(board), ReadRegistration(board));

        protected override void AfterSetPlacement(GameObject board) {
            if (!board.activeSelf) return;
            board.GetComponent<RendererCuller>().RequestUpdateCullingPosition();
            board.GetComponent<CircleMapMask>().Rebuild();
        }

        static BoardFacts ReadFacts(GameObject board) {
            var cull = board.GetComponent<RendererCuller>();
            var masks = board.GetComponents<CircleMapMask>();
            var parent = board.transform.parent;
            var parentActive = parent == null || parent.gameObject.activeInHierarchy;
            var masksEnabled = masks.Length != 0 && masks.All(m => m.enabled);
            var flattens = masks.Any(m => m.flattenHeightmap);
            return new BoardFacts(board.scene.name, SceneHierarchy.PathOf(board.transform), Loaded(board),
                parentActive, cull != null, cull != null && cull.enabled,
                masks.Length, masksEnabled, flattens, Unexpected(board, cull, masks), parent);
        }

        // The first component in the sign's hierarchy that the patcher can't move with the sign.
        static string Unexpected(GameObject board, RendererCuller cull, CircleMapMask[] masks) {
            foreach (var component in board.GetComponentsInChildren<Component>(true)) {
                if (component == null) return "a missing script";
                if (ReferenceEquals(component, cull) || masks.Contains(component) || component is Transform) continue;
                var type = component.GetType();
                if ((type.FullName ?? "").StartsWith("Track.", StringComparison.Ordinal)) return type.FullName;
                var maskOrCuller = component is MaskComponentBase || component is RendererCuller;
                if (maskOrCuller || component is CullingManager.ICullingEventHandler) return type.FullName;
            }
            return null;
        }

        BoardRegistration ReadRegistration(GameObject board) {
            var sphere = CullingSphereCenter(board);
            var centers = new List<double[]>();
            var missing = 0;
            foreach (var component in board.GetComponents<CircleMapMask>()) {
                foreach (var key in TerrainMaskAccess.ModifierKeys(component).ToArray()) {
                    var found = terrain.StoredMask(key);
                    if (found == null) {
                        missing++;
                        continue;
                    }
                    var center = found.Bounds.center;
                    centers.Add(new double[] { center.x, center.y, center.z });
                }
            }
            return new BoardRegistration(sphere, centers, missing);
        }

        // The map position of the sign's registered culling sphere, or null when the culler holds none.
        static double[] CullingSphereCenter(GameObject board) {
            var token = CullingAccess.Token(board.GetComponent<RendererCuller>());
            if (token == null || token.IsRemoved) return null;
            var index = token.Index;
            var all = CullingAccess.Spheres(token.Manager);
            if (all == null || index < 0 || index >= all.Length) throw new InvalidOperationException("Culling sphere index out of range");
            var center = SceneCoordinates.CheckedMap(all[index].position);
            return new double[] { center.x, center.y, center.z };
        }

        internal static string Label(object board) =>
            board is GameObject go && go != null ? SceneHierarchy.Label(go) : "missing location sign";
    }
}
