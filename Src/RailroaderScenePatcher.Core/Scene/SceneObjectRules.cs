// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;

namespace RailroaderScenePatcher.Core.Scene {
    // Which scene objects the inventory lists as groups, the rules that keep the others out, and the game's component names
    // those rules read.
    public static class SceneObjectRules {
        public const string Family = "Scene object";
        public const string ChildFamily = "Child object";
        public const string WorldRoot = "World";
        public const string MapLabels = "Map Labels";
        public const string StationIcons = "Station Icons";

        // The rules that keep scene objects out of the inventory.
        public const string NoPhysicalPresence = "Objects without physical presence";
        public const string RuntimeObject = "Objects the game creates while running";
        public const string NativeMapData =
            "Native track spans, passenger stops, industries, native spawns, turntables, and other native map data";
        public const string MapLabel = "Map labels";
        public const string BuilderPhotoRig = "Builder photo rig";
        public const string NoFunction = "Objects without a model or function in the game";
        public const string SystemObject = "Game systems, CTC and interlocking";
        public const string GroupHolderRule = "Objects that only hold other scene objects";

        // Game-spawned objects from Map.json; edited by the native map editor.
        public const string MapObject = "Game.MapObjectActivation";
        public const string WorldTransformer = "Helpers.WorldTransformer";
        public const string SetupDescriptor = "Game.Progression.SetupDescriptor";
        public const string Milepost = "Helpers.MilePost";
        public const string PhotoController = "RollingStock.BuilderPhotoController";
        public const string MapLabelComponent = "UI.Map.MapLabel";
        public const string AreaProgression = "Game.Progression.ProgressionEntityObjectController";
        public const string ConstructionController = "Game.Mow.TrackConstructionScenery";
        public const string CrossingController = "Track.Crossings.GradeCrossingController";
        public const string PadBuilder = "Track.TrackCurveMeshBuilder";
        public const string Marker = "Track.TrackMarker";
        public const string TextSynchronizer = "Helpers.TextSynchronizer";
        public const string CircleMask = "Map.Runtime.MaskComponents.CircleMapMask";
        public const string LakeSurface = "LakePolygon";
        // Terrain and vegetation shaping masks under Map.Runtime.MaskComponents.
        public const string GroundMasks = "Map.Runtime.MaskComponents.";
        public const string RendererCuller = CullerTypes.RendererCuller;
        // Only SimpleCuller triggers CullerOnlyChild; RendererCuller marks editable prefab roots (lamps, crossbucks, signs).
        public const string SimpleCuller = CullerTypes.SimpleCuller;
        public const string GameObjectCuller = CullerTypes.GameObjectCuller;
        public static readonly IReadOnlyList<string> Cullers = Array.AsReadOnly(new[] { SimpleCuller, RendererCuller, GameObjectCuller });
        internal const string TransformType = "UnityEngine.Transform";
        internal const string Light = "UnityEngine.Light";

        // Visual effects (particles, VFX Graph fireflies) draw non-physical geometry and do not grant presence.
        public static readonly IReadOnlyList<string> EffectRenderers =
            Array.AsReadOnly(new[] { "UnityEngine.ParticleSystemRenderer", "UnityEngine.VFX.VFXRenderer" });

        // Runtime world generators whose children are built dynamically (track, map-spawned objects, telegraph poles).
        public static readonly IReadOnlyList<string> Generators =
            Array.AsReadOnly(new[] { "Track.TrackObjectManager", "Game.MapLoader", "TelegraphPoles.TelegraphPoleManager" });

        static readonly HashSet<string> NativeComponents = new HashSet<string>(StringComparer.Ordinal) {
            MapObject, "Track.TurntableController", "Track.TrackObjectManager", "Track.TrackRebuilder",
            "Track.TrackLodController", "Track.SwitchStand", "Track.SwitchPointRails", "Track.TrackSegment",
            "Track.TrackNode", "AutoTrestle.AutoTrestle", "Model.StationAgent", "Game.MapLoader",
        };

        static readonly HashSet<string> SystemComponents = new HashSet<string>(StringComparer.Ordinal) {
            SetupDescriptor, "Model.Ops.OpsController", "Game.Progression.MapFeature",
            "Game.Progression.MapFeatureManager", "Game.Progression.ProgressionManager",
            "Map.Runtime.MapManager", "Cameras.MapCameraUpdater", "Cameras.StationaryCameraController",
            "UI.Map.MapBuilder", "UnityEngine.LightProbeGroup", CullerTypes.CullingManager,
        };

        // Components anywhere in a group's serialized hierarchy that force inspection-only status.
        public static readonly IReadOnlyList<GroupExclusion> Exclusions = Array.AsReadOnly(new[] {
            new GroupExclusion(PadBuilder, SceneObjectRefusals.CrossingPadReason, RefusalCode.CrossingPad),
            new GroupExclusion("Model.StationAgent", SceneObjectRefusals.StationAgentReason, RefusalCode.StationClickSpots),
            new GroupExclusion(ConstructionController, SceneObjectRefusals.ConstructionOutsideBridge, RefusalCode.ConstructionController),
            new GroupExclusion(SpawnPoints.Component, SceneObjectRefusals.SpawnPointReason, RefusalCode.SpawnPoints),
            new GroupExclusion("UI.Map.MapIcon", SceneObjectRefusals.MapIconReason, RefusalCode.MapIcon),
        });

        public static bool InFamilies(string family) => family == Family || family == ChildFamily;

        // Colliders, lights, or non-effect renderers give an object physical presence.
        public static bool GivesPresence(string type, bool renderer, bool collider, bool light) =>
            collider || light || (renderer && !EffectRenderers.Contains(type));

        public static bool Present(IHierarchyNode node) => node.Physical || HoldsBulkStorage(node.Components);

        // Ignore runtime-generated colliders (e.g., StoragePile builds colliders only near camera) so distance never changes listing.
        internal static bool Physical(IHierarchyNode node) => node.Serialized && (Present(node) || node.Children.Any(Physical));

        public static bool HoldsGroundMask(IEnumerable<string> components) => components != null && components.Any(IsGroundMask);

        public static bool HoldsTrackMarker(IHierarchyNode node) => node != null && SerializedComponents(node).Contains(Marker);

        // The components of the node's serialized subtree. Runtime objects are left out, so inspection-only reasons and
        // classes don't vary with camera distance.
        internal static HashSet<string> SerializedComponents(IHierarchyNode node) {
            var types = new HashSet<string>(StringComparer.Ordinal);
            Collect(node, types);
            return types;
        }

        internal static IEnumerable<IHierarchyNode> Ancestors(IHierarchyNode node) {
            for (var parent = node.Parent; parent != null; parent = parent.Parent) yield return parent;
        }

        // The rule that keeps the node out of the inventory, read from the node and every object above it, or null.
        // Native map data anywhere above wins over every other rule; otherwise the nearest rule holds.
        public static string ScopeExclusion(IHierarchyNode node, bool starterPlacement = false) {
            string exclusion = null;
            for (var current = node; current != null; current = current.Parent) {
                if (current.Components.Any(NativeComponents.Contains)) return NativeMapData;
                if (exclusion == null) exclusion = OwnExclusion(current, node, starterPlacement);
            }
            return exclusion;
        }

        public static bool StationIcon(IHierarchyNode node) {
            if (!node.Serialized || !IconCanvas(node) || ScopeExclusion(node) != null) return false;
            return Ancestors(node).Any(parent => parent.Components.Contains(WorldTransformer));
        }

        // The rule that keeps everything below a child of World out of the list, or null when its objects are candidates.
        public static string CategoryExclusion(IHierarchyNode category) {
            var runtime = !category.Serialized || category.Components.Any(Generators.Contains);
            return runtime ? RuntimeObject : ScopeExclusion(category);
        }

        public static IReadOnlyList<SceneObjectVerdict> Classify(IHierarchyNode world, ISceneEvidence evidence = null) {
            if (world == null) throw new ArgumentNullException(nameof(world));
            var verdicts = new List<SceneObjectVerdict>();
            foreach (var category in world.Children) AddCategory(category, $"{world.Name}/{category.Name}", verdicts);
            foreach (var verdict in verdicts) ClassifyListed(verdict, evidence);
            return verdicts;
        }

        // Wrapper of multiple self-culled prefabs with only a Transform; single-prefab wrappers remain editable groups.
        public static bool GroupHolder(IHierarchyNode node) {
            if (node == null || node.HasFamily || node.Children.Count <= 1) return false;
            if (!node.Components.All(type => type == TransformType)) return false;
            return node.Children.All(child => !child.HasFamily && child.Components.Contains(RendererCuller));
        }

        static bool HoldsBulkStorage(IReadOnlyList<string> own) =>
            own.Contains(StorageDisplays.StoragePile) || own.Contains(StorageDisplays.LogPond);

        static void Collect(IHierarchyNode node, HashSet<string> types) {
            if (!node.Serialized) return;
            foreach (var type in node.Components) {
                if (type != null) types.Add(type);
            }
            foreach (var child in node.Children) Collect(child, types);
        }

        static bool IsGroundMask(string type) => type != null && type.StartsWith(GroundMasks, StringComparison.Ordinal);

        static bool IconCanvas(IHierarchyNode node) =>
            node.Components.Contains(StationMapIconRules.Component) && node.Components.Contains("UnityEngine.Canvas");

        // The rule one object on the way up keeps out by itself, or null. A milepost keeps out only the objects below it.
        static string OwnExclusion(IHierarchyNode current, IHierarchyNode inspected, bool starterPlacement) {
            var types = current.Components;
            if (current.Name == "Cube" && WithoutFunction(current)) return NoFunction;
            if (types.Any(Generators.Contains)) return RuntimeObject;
            if (types.Contains(PhotoController)) return BuilderPhotoRig;
            if (types.Contains(MapLabelComponent)) return MapLabel;
            if (types.Any(type => SystemComponent(type, starterPlacement)) || current.DirectionalLight) return SystemObject;
            if (!Equals(current, inspected) && types.Contains(Milepost)) return SystemObject;
            return null;
        }

        static bool WithoutFunction(IHierarchyNode node) =>
            SceneObjectCategories.WithoutFunction.Any(path => MatchesPath(node, path.Split('/')));

        // A signal component, or a game system; a starter placement's own setup descriptor is no system.
        static bool SystemComponent(string type, bool starterPlacement) {
            if (type == null) return false;
            if (type.StartsWith("Track.Signals.", StringComparison.Ordinal)) return true;
            return SystemComponents.Contains(type) && (type != SetupDescriptor || !starterPlacement);
        }

        static bool MatchesPath(IHierarchyNode node, string[] names) {
            for (var i = names.Length - 1; i >= 0; i--) {
                if (node == null || node.Name != names[i]) return false;
                node = node.Parent;
            }
            return node == null;
        }

        static void AddCategory(IHierarchyNode category, string categoryPath, List<SceneObjectVerdict> verdicts) {
            var rule = CategoryExclusion(category);
            if (rule == null && GroupItself(category)) {
                Candidate(category, categoryPath, verdicts);
                return;
            }
            foreach (var (root, path) in Roots(category, categoryPath)) {
                if (rule != null) verdicts.Add(NotListed(root, path, rule));
                else Candidate(root, path, verdicts);
            }
        }

        // Listed unrecognised groups fall back to Unclassified; unrecognised inspection-only groups keep Category null.
        static void ClassifyListed(SceneObjectVerdict verdict, ISceneEvidence evidence) {
            var group = verdict.Disposition == GroupDisposition.Group;
            var listed = group || verdict.Disposition == GroupDisposition.InspectionOnly;
            if (verdict.Category != null || !listed) return;
            var found = SceneClassification.ClassOf(verdict.Node, verdict.Path, evidence);
            if (!found.Recognised && !group) return;
            verdict.Category = found.Category;
            verdict.Kind = found.Kind;
        }

        // Place folders sit beside AreaProgression peers; direct scenery objects (e.g., Almond Bridge) and copied parts are
        // candidates themselves.
        static IEnumerable<(IHierarchyNode, string)> Roots(IHierarchyNode category, string categoryPath) {
            var places = category.Children.Any(child => child.Components.Contains(AreaProgression));
            foreach (var child in category.Children) {
                var path = $"{categoryPath}/{child.Name}";
                var placeFolder = places && !GroupItself(child) && !child.PatcherOwned;
                if (!placeFolder) {
                    yield return (child, path);
                    continue;
                }
                foreach (var root in child.Children) yield return (root, $"{path}/{root.Name}");
            }
        }

        // Direct child of World/Large Scenery with its own culler, controller, or physical presence is a group, not a place folder.
        static bool GroupItself(IHierarchyNode town) => (Present(town) || CulledOrControlled(town)) && !town.HasFamily;

        static bool CulledOrControlled(IHierarchyNode node) =>
            node.Components.Any(type => Cullers.Contains(type) || type == ConstructionController);

        static void Candidate(IHierarchyNode node, string path, List<SceneObjectVerdict> verdicts) {
            var own = OwnVerdict(node, path);
            if (own != null) {
                verdicts.Add(own);
                return;
            }
            if (node.Children.Count != 0 && node.Children.All(StationIcon)) {
                foreach (var icon in node.Children) verdicts.Add(Existing(icon, $"{path}/{icon.Name}"));
                return;
            }
            // Keep a GroupHolder verdict so mods targeting it fail with a clear reason.
            var holder = GroupHolder(node);
            if (holder) verdicts.Add(HolderVerdict(node, path));
            if (holder || CrossingStructure.GroupHolder(node)) {
                foreach (var child in node.Children) Candidate(child, $"{path}/{child.Name}", verdicts);
                return;
            }
            if (CrossingStructure.Unprotected(node)) {
                AddUnprotectedCrossing(node, path, verdicts);
                return;
            }
            if (!Physical(node)) {
                verdicts.Add(NotListed(node, path, NoPhysicalPresence));
                return;
            }
            verdicts.Add(GroupVerdict(node, path));
        }

        // The verdict for an object that is no candidate by itself: created at runtime, out of scope, or of a family; else null.
        static SceneObjectVerdict OwnVerdict(IHierarchyNode node, string path) {
            if (!node.Serialized) return NotListed(node, path, RuntimeObject);
            var scope = ScopeExclusion(node);
            if (scope != null) return NotListed(node, path, scope);
            return node.HasFamily ? Existing(node, path) : null;
        }

        // Each crossbuck beside an unprotected crossing's pads is a group of its own; its whistle signs are not listed.
        static void AddUnprotectedCrossing(IHierarchyNode crossing, string path, List<SceneObjectVerdict> verdicts) {
            var pad = CrossingStructure.PadMarkerId(crossing);
            foreach (var child in crossing.Children) {
                var at = $"{path}/{child.Name}";
                var own = OwnVerdict(child, at);
                if (own != null) verdicts.Add(own);
                else if (CrossingStructure.MarkerObject(child)) verdicts.Add(NotListed(child, at, GroupHolderRule));
                else verdicts.Add(CrossbuckVerdict(child, at, pad));
            }
        }

        static SceneObjectVerdict CrossbuckVerdict(IHierarchyNode crossbuck, string path, string padMarkerId) =>
            new SceneObjectVerdict(crossbuck, path, GroupDisposition.Group, null) {
                Category = SceneObjectCategories.GradeCrossing,
                Kind = SceneClassification.UnprotectedCrossings,
                Crossbuck = true,
                PadMarkerId = padMarkerId,
            };

        static SceneObjectVerdict GroupVerdict(IHierarchyNode node, string path) {
            // A bridge's kind comes from its unpatched state, like its category.
            var bridge = BridgeStructure.KindOf(UnpatchedState.Of(node));
            var verdict = ListedVerdict(node, path, bridge);
            verdict.HoldsTrackMarkers = HoldsTrackMarker(node);
            verdict.Bridge = bridge;
            return verdict;
        }

        // A group, or inspection-only when its hierarchy holds an excluded component or native map data.
        static SceneObjectVerdict ListedVerdict(IHierarchyNode node, string path, BridgeKind bridge) {
            var allowedOnRoot = bridge == BridgeKind.Rail ? ConstructionController : null;
            var excluded = FirstExclusion(node, allowedOnRoot);
            if (excluded != null) return InspectionOnly(node, path, excluded.Reason, excluded.RefusalCode);
            if (HasNativeDescendant(node)) {
                return InspectionOnly(node, path, SceneObjectRefusals.GroupContainsNativeData, RefusalCode.Structure);
            }
            return new SceneObjectVerdict(node, path, GroupDisposition.Group, null);
        }

        static GroupExclusion FirstExclusion(IHierarchyNode node, string allowedOnRoot) {
            var own = node.Components.Where(type => type != null && type != allowedOnRoot);
            var types = new HashSet<string>(own, StringComparer.Ordinal);
            foreach (var child in node.Children) Collect(child, types);
            return Exclusions.FirstOrDefault(exclusion => types.Contains(exclusion.Component));
        }

        static bool HasNativeDescendant(IHierarchyNode node) =>
            node.Children.Any(child => child.Components.Any(NativeComponents.Contains) || HasNativeDescendant(child));

        static SceneObjectVerdict NotListed(IHierarchyNode node, string path, string rule) =>
            new SceneObjectVerdict(node, path, GroupDisposition.NotListed, rule);

        static SceneObjectVerdict Existing(IHierarchyNode node, string path) =>
            new SceneObjectVerdict(node, path, GroupDisposition.ExistingFamily, null);

        static SceneObjectVerdict HolderVerdict(IHierarchyNode node, string path) =>
            new SceneObjectVerdict(node, path, GroupDisposition.GroupHolder, GroupHolderRule, refusalCode: RefusalCode.Groups);

        static SceneObjectVerdict InspectionOnly(IHierarchyNode node, string path, string reason, RefusalCode code) =>
            new SceneObjectVerdict(node, path, GroupDisposition.InspectionOnly, reason, true, code);
    }
}
