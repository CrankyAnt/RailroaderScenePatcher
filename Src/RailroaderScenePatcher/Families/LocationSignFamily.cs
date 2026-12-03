// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Helpers.Culling;
using Map.Runtime;
using Map.Runtime.MaskComponents;
using RailroaderScenePatcher.Core;
using UnityEngine;

namespace RailroaderScenePatcher {
    // Native operations, terrain tile subscription, and inventory registration for the Location sign family.
    // The capability rules live in Core's LocationSigns.
    internal sealed class LocationSignFamily : UnityTargetWorld<BoardObservation>, ITerrainWorld, IDisposable {
        MapManager terrain;
        Action<Bounds> tileHandler;
        InstanceSubscription tiles;

        public event Action<double[], double[]> TileBuilt;

        public override FamilyId FamilyId => FamilyId.LocationSign;
        public override string Structure => LocationSigns.Structure;
        public override string UnavailableLogPrefix => "The patcher couldn't prepare to change location signs: ";
        public override bool MovesGroundMasks => false;
        protected override string DependencyText => null;
        protected override string OperationsText => "Move, rotate, enable, or disable this board.";
        protected override bool KeepStructureWhenRefused => true;
        protected override string UnavailableRefusalText => "Board editing is unavailable";
        protected override string ExpectedComponent => LocationSigns.CullerType;
        protected override string MissingTargetMessage => "The board no longer exists";
        protected override bool FloatingOriginOnly => true;
        protected override bool SyncPhysics => false;

        internal LocationSignFamily() { }

        LocationSignFamily(bool bindTerrain) {
            if (!bindTerrain) return;
            _ = ModScenePatchFiles.MapIds();
            terrain = MapManager.Instance;
            if (!SceneCoordinates.Available || terrain == null) throw new InvalidOperationException("Location sign prerequisites unavailable");
            SceneCoordinates.CheckHooks();
            CullingAccess.RequireRendererCuller();
            CullingAccess.RequireManagerSpheres();
            TerrainMaskAccess.RequireBoardTerrainMembers();
            _ = terrain.PendingInvalidationCount;
            _ = terrain.IsTerrainWorkIdle();
            tileHandler = OnTileBuilt;
            tiles = new InstanceSubscription(t => ((MapManager)t).OnTileBuilt += tileHandler, t => ((MapManager)t).OnTileBuilt -= tileHandler);
            tiles.Bind(terrain);
        }

        public override SceneTargetHandler CreateHandler(FamilyRegistrationContext context) {
            var world = new LocationSignFamily(bindTerrain: true);
            try {
                var handler = new LocationSigns(world, context.Discover);
                context.LocationSignWorld = world;
                context.LocationSigns = handler;
                return handler;
            } catch {
                world.Dispose();
                throw;
            }
        }

        public override void OnUnavailable(FamilyRegistrationContext context, string reason) {
            var message = UnavailableLogPrefix + reason;
            context.SetStatus?.Invoke(message);
            context.Report?.Invoke("capability", message + ". " + PatcherLog.ReportToAuthor);
            context.Capabilities.AddUnavailable(Structure, message);
        }

        protected override bool MatchesTarget(GameObject go) =>
            go.GetComponent<RendererCuller>() != null && go.GetComponent<CircleMapMask>() != null && NativeSceneObjects.ScopeExclusion(go) == null;

        protected override Refusal ObserveRefusal(GameObject target, FamilyObservationContext context) {
            if (context.LocationSignAvailable != null && !context.LocationSignAvailable())
                return new Refusal(RefusalCode.State, "Location sign editing is unavailable");
            return base.ObserveRefusal(target, context);
        }

        protected override Refusal CheckTarget(GameObject board) =>
            board == null ? new Refusal(RefusalCode.Scene, "The board's scene is not loaded") : LocationSigns.RefusalDetail(ReadFacts(board));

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
            return new BoardFacts(board.scene.name, SceneHierarchy.PathOf(board.transform), Loaded(board),
                board.transform.parent == null || board.transform.parent.gameObject.activeInHierarchy, cull != null, cull != null && cull.enabled,
                masks.Length, masks.Length != 0 && masks.All(m => m.enabled), masks.Any(m => m.flattenHeightmap), Unexpected(board, cull, masks), board.transform.parent);
        }

        // Components in the hierarchy whose dependent state a move would leave stale.
        static string Unexpected(GameObject board, RendererCuller cull, CircleMapMask[] masks) {
            foreach (var component in board.GetComponentsInChildren<Component>(true)) {
                if (component == null) return "a missing script";
                if (ReferenceEquals(component, cull) || masks.Contains(component) || component is Transform) continue;
                var type = component.GetType();
                if ((type.FullName ?? "").StartsWith("Track.", StringComparison.Ordinal)) return type.FullName;
                if (component is MaskComponentBase || component is RendererCuller || component is CullingManager.ICullingEventHandler) return type.FullName;
            }
            return null;
        }

        BoardRegistration ReadRegistration(GameObject board) {
            double[] sphere = null;
            var current = CullingAccess.Token(board.GetComponent<RendererCuller>());
            if (current != null && !current.IsRemoved) {
                var index = current.Index;
                var all = CullingAccess.Spheres(current.Manager);
                if (all == null || index < 0 || index >= all.Length) throw new InvalidOperationException("Culling sphere index out of range");
                var center = SceneCoordinates.CheckedMap(all[index].position);
                sphere = new double[] { center.x, center.y, center.z };
            }
            var centers = new List<double[]>();
            var missing = 0;
            foreach (var component in board.GetComponents<CircleMapMask>()) {
                foreach (var key in TerrainMaskAccess.ModifierKeys(component).ToArray()) {
                    var found = StoredMask(key);
                    if (found == null) { missing++; continue; }
                    var bounds = found.Bounds;
                    centers.Add(new double[] { bounds.center.x, bounds.center.y, bounds.center.z });
                }
            }
            return new BoardRegistration(sphere, centers, missing);
        }

        internal static string Label(object board) =>
            board is GameObject go && go != null ? SceneHierarchy.Label(go) : "missing board";

        internal IMaskDescriptor StoredMask(string key) => TerrainMaskAccess.StoredMask(terrain, key);
        Vector2Int Tile(double[] position) => terrain.TilePositionFromPoint(new Vector3((float)position[0], (float)position[1], (float)position[2]));
        public bool TileLoaded(double[] position) => terrain.IsTileHeld(Tile(position));
        public void InvalidateTile(double[] position) => terrain.Invalidate(Tile(position));
        public bool TerrainIdle => terrain.IsTerrainWorkIdle() && terrain.PendingInvalidationCount == 0;
        public double Now => Time.realtimeSinceStartup;
        void OnTileBuilt(Bounds bounds) => TileBuilt?.Invoke(new double[] { bounds.min.x, bounds.min.y, bounds.min.z }, new double[] { bounds.max.x, bounds.max.y, bounds.max.z });

        // A load attempt over a retained world can find a replaced map manager.
        internal void Rebind() {
            var current = MapManager.Instance;
            if (current == null || ReferenceEquals(current, terrain)) return;
            tiles.Bind(current);
            terrain = current;
        }

        public void Dispose() { tiles?.Dispose(); }
    }
}
