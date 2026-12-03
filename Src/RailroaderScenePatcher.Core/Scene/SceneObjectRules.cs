// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Scene {
    // One loaded scene object as the scene object rule reads it: its name, the components on it, and its children.
    public interface IHierarchyNode {
        string Name { get; }
        IHierarchyNode Parent { get; }
        // Full type names of the components on this object itself.
        IReadOnlyList<string> Components { get; }
        // A renderer, collider or light on this object itself.
        bool Physical { get; }
        // False for an object the game created while running, which the scene does not serialize.
        bool Serialized { get; }
        // An existing inventory family lists a component of this object.
        bool HasFamily { get; }
        // A level of a LOD group on an object above it: every renderer at and below this object is one the LOD group
        // switches by camera distance.
        bool LodLevel { get; }
        // The game turns or moves this object's transform while it runs, such as the clock hand a gauge needle turns.
        bool Animated { get; }
        bool DirectionalLight { get; }
        bool Collider { get; }
        bool PatcherOwned { get; }
        IReadOnlyList<IHierarchyNode> ConstructionTargets { get; }
        // The id of the track marker on this object itself, or null without one. Read only for the crossing pads of an
        // unprotected crossing.
        string MarkerId { get; }
        string MarkerType { get; }
        string SynchronizedText { get; }
        int? Layer { get; }
        IReadOnlyList<IHierarchyNode> Children { get; }
    }
    public enum PartDisposition { Part, ExistingFamily, NotListed }
    // What the part rule decided for one scene object below a listed top scene object.
    public sealed class PartVerdict {
        internal PartVerdict(IHierarchyNode node, string path, string groupPath, PartDisposition disposition, string reason) {
            Node = node; Path = path; GroupPath = groupPath; Disposition = disposition; Reason = reason;
        }
        public IHierarchyNode Node { get; }
        public string Path { get; }
        // The path of the top scene object the part stands in.
        public string GroupPath { get; }
        public PartDisposition Disposition { get; }
        // Which coverage rule keeps the object out; null for a listed part and for an object an existing family lists.
        public string Reason { get; }
        public bool Separate => Disposition != PartDisposition.NotListed && GroupPath == null;
        public bool FormerBridgeGroup { get; internal set; }
    }
    // A rail bridge can follow native track and may hold a construction controller. A road bridge uses fixed placement.
    // The outliner's category does not decide the kind.
    public enum BridgeKind { None, Rail, Road, Plain }
    public enum GroupDisposition { Group, InspectionOnly, ExistingFamily, NotListed, GroupHolder }
    // What the rule decided for one candidate: a top scene object of the Scene object family, a top scene object that is
    // listed for inspection only, an object an existing family lists, or an object a coverage rule keeps out.
    public sealed class SceneObjectVerdict {
        internal SceneObjectVerdict(IHierarchyNode node, string path, GroupDisposition disposition, string reason, bool sentence = false, RefusalCode refusalCode = RefusalCode.None) {
            Node = node; Path = path; Disposition = disposition; Reason = reason; ReasonIsSentence = sentence; RefusalCode = refusalCode;
        }
        // The reason of an inspection-only group is a whole clause, not the kind of group the patcher has no edit for.
        public bool ReasonIsSentence { get; }
        public RefusalCode RefusalCode { get; }
        public IHierarchyNode Node { get; }
        public string Path { get; }
        public GroupDisposition Disposition { get; }
        // Why the group is inspection only, or which coverage rule keeps it out; null for a listed group.
        public string Reason { get; }
        // The category the outliner lists the group under, and its subgroup there, such as Bridge and Rail bridges.
        // A listed group no rule recognises stands under Unclassified. Null for an inspection-only group no rule
        // recognises, and for an object that is no group.
        public string Category { get; internal set; }
        public string Subcategory { get; internal set; }
        // The bridge evidence for the group's edits. Its outliner kind can also come from a name.
        public BridgeKind Bridge { get; internal set; }
        // A crossbuck of an unprotected crossing: a group of its own under Grade crossing, whose models are no parts.
        public bool Crossbuck { get; internal set; }
        // For a crossbuck, the marker ID of its crossing's pad, or null when the crossing has no pad with one id.
        public string PadMarkerId { get; internal set; }
        // A track marker stands at or below the group (SceneObjectRules.HoldsTrackMarker): the group moves as a whole,
        // but its activity is refused (SceneObjectRules.MarkerActivityRefusal).
        public bool HoldsTrackMarkers { get; internal set; }
    }
    // The categories the outliner lists objects under. Which category an object takes is decided by generic rules
    // from what the object provides (SceneClassification); no table names objects.
    public static class SceneObjectCategories {
        public const string StationBuilding = "Station building", Platform = "Platform", Lights = "Lights", Sign = "Sign", GradeCrossing = "Grade crossing", Bridge = "Bridge",
            IndustryBuilding = "Industry building", StorageDisplay = "Storage display", RailroadServiceBuilding = "Railroad service building", Water = "Water", RoadScenery = "Road scenery",
            // The category of last resort, for a listed group that no rule recognises.
            Unclassified = "Unclassified";
        public const string RailBridges = "Rail bridges", RoadBridges = "Road bridges";
        // The families of the bridge and of the construction controller of the Ela rail bridge construction.
        public const string BridgeFamily = "Bridge", ConstructionFamily = "Bridge construction scenery";
        // The scene objects in a top scene object's position that have no model or function in the game: an inactive default
        // cube and a folder of lights without a model. They are not supported and stay out of the inventory.
        public static readonly IReadOnlyList<string> WithoutFunction = Array.AsReadOnly(new[] { "World/Large Scenery/Almond/Cube", "World/Large Scenery/Bryson/Bryson Appalachian Hardwoods" });
    }
    // Which scene objects below World are the top scene objects.
    public static class SceneObjectRules {
        // The families of a top scene object and of its child objects, split by structure id.
        public const string Family = "Scene object", ChildFamily = "Child object";
        public static bool InFamilies(string family) => family == Family || family == ChildFamily;
        public const string WorldRoot = "World";
        public const string MapLabels = "Map Labels", StationIcons = "Station Icons";
        // The coverage rules that keep a candidate out, by the name of their row in the coverage statement.
        public const string NoPhysicalPresence = "Objects without physical presence", RuntimeObject = "Objects the game creates while running",
            NativeMapData = "Native track spans, passenger stops, industries, native spawns, turntables, and other native map data", MapLabel = "Map labels",
            BuilderPhotoRig = "Builder photo rig", NoFunction = "Objects without a model or function in the game";
        // The renderers of visual effects, which draw particles that nothing can run into: a particle system and a VFX
        // Graph effect, such as the fireflies under World/Environment Effects.
        public static readonly IReadOnlyList<string> EffectRenderers = Array.AsReadOnly(new[] { "UnityEngine.ParticleSystemRenderer", "UnityEngine.VFX.VFXRenderer" });
        // Whether a component gives its object physical presence: a collider, a light, or a renderer that is no effect's.
        public static bool GivesPresence(string type, bool renderer, bool collider, bool light) => collider || light || (renderer && !EffectRenderers.Contains(type));
        // A component the game spawns from Map.json carries; the native map editor edits such an object.
        public const string MapObject = "Game.MapObjectActivation";
        public const string WorldTransformer = "Helpers.WorldTransformer";
        public const string SetupDescriptor = "Game.Progression.SetupDescriptor";
        public const string Milepost = "Helpers.MilePost";
        public const string PhotoController = "RollingStock.BuilderPhotoController";
        public const string MapLabelComponent = "UI.Map.MapLabel";
        public const string AreaProgression = "Game.Progression.ProgressionEntityObjectController";
        public const string SystemObject = "Game systems, CTC and interlocking";
        public const string GroupContainsNativeData = "This group contains native map data. Edit the native objects in the Map Editor.";
        // Components of a World category holder whose children the game builds while it runs: track geometry with its
        // trestles and pads, objects spawned from map data, and telegraph poles.
        public static readonly IReadOnlyList<string> Generators = Array.AsReadOnly(new[] { "Track.TrackObjectManager", "Game.MapLoader", "TelegraphPoles.TelegraphPoleManager" });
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
        public static string ScopeExclusion(IHierarchyNode node, bool starterPlacement = false) {
            string exclusion = null;
            for (var current = node; current != null; current = current.Parent) {
                var types = current.Components;
                if (types.Any(NativeComponents.Contains)) return NativeMapData;
                if (exclusion != null) continue;
                if ((current.Name == "Cube" || current.Name == "Bryson Appalachian Hardwoods") &&
                    SceneObjectCategories.WithoutFunction.Any(path => MatchesPath(current, path.Split('/')))) exclusion = NoFunction;
                else if (types.Any(Generators.Contains)) exclusion = RuntimeObject;
                else if (types.Contains(PhotoController)) exclusion = BuilderPhotoRig;
                else if (types.Contains(MapLabelComponent)) exclusion = MapLabel;
                else if (types.Any(type => type != null && (type.StartsWith("Track.Signals.", StringComparison.Ordinal)
                    || (SystemComponents.Contains(type) && (type != SetupDescriptor || !starterPlacement)))) || current.DirectionalLight)
                    exclusion = SystemObject;
                else if (!Equals(current, node) && types.Contains(Milepost)) exclusion = SystemObject;
            }
            return exclusion;
        }
        static bool MatchesPath(IHierarchyNode node, string[] names) {
            for (var i = names.Length - 1; i >= 0; i--) {
                if (node == null || node.Name != names[i]) return false;
                node = node.Parent;
            }
            return node == null;
        }

        public static bool StationIcon(IHierarchyNode node) =>
            node.Serialized && node.Components.Contains(StationMapIconRules.Component) && node.Components.Contains("UnityEngine.Canvas")
            && ScopeExclusion(node) == null && Ancestors(node).Any(parent => parent.Components.Contains(WorldTransformer));

        static IEnumerable<IHierarchyNode> Ancestors(IHierarchyNode node) {
            for (var parent = node.Parent; parent != null; parent = parent.Parent) yield return parent;
        }
        static bool ContainsCollider(IHierarchyNode node) =>
            node.Serialized && (node.Collider || node.Children.Any(ContainsCollider));

        // A separate construction controller refers to parts below one renderer culler with physical colliders.
        // A group that carries its own controller, such as Almond Bridge, keeps the group's construction edits.
        public static IHierarchyNode ControlledBridge(IHierarchyNode controller) {
            if (!controller.Components.Contains(ConstructionController) || ScopeExclusion(controller) != null) return null;
            var targets = controller.ConstructionTargets;
            if (targets.Count == 0) return null;
            foreach (var root in Ancestors(targets[0])) {
                if (Equals(root, controller) || !root.Components.Contains(RendererCuller) || ScopeExclusion(root) != null ||
                    Ancestors(root).Any(parent => Equals(parent, controller)) || Ancestors(controller).Any(parent => Equals(parent, root))) continue;
                if (targets.All(target => Ancestors(target).Any(parent => Equals(parent, root))) && ContainsCollider(root)) return root;
            }
            return null;
        }
        // Every group candidate under the map's world transform, with its verdict.
        public static IReadOnlyList<SceneObjectVerdict> Classify(IHierarchyNode world) {
            if (world == null) throw new ArgumentNullException(nameof(world));
            var verdicts = new List<SceneObjectVerdict>();
            foreach (var category in world.Children) {
                var categoryPath = world.Name + "/" + category.Name;
                var rule = !category.Serialized || category.Components.Any(Generators.Contains) ? RuntimeObject : ScopeExclusion(category);
                if (rule == null && GroupItself(category)) {
                    Candidate(category, categoryPath, verdicts);
                    continue;
                }
                foreach (var (root, path) in Roots(category, categoryPath)) {
                    if (rule != null) verdicts.Add(new SceneObjectVerdict(root, path, GroupDisposition.NotListed, rule));
                    else Candidate(root, path, verdicts);
                }
            }
            // A group stands under the category the generic rules give it, whatever supports it. A listed group that
            // no rule recognises stands under the category of last resort; an inspection-only group that no rule
            // recognises has no category.
            foreach (var verdict in verdicts) {
                if (verdict.Category != null || (verdict.Disposition != GroupDisposition.Group && verdict.Disposition != GroupDisposition.InspectionOnly)) continue;
                var found = ClassOf(verdict.Node, verdict.Path);
                if (found.Recognised || verdict.Disposition == GroupDisposition.Group) {
                    verdict.Category = found.Category;
                    verdict.Subcategory = found.Category == SceneObjectCategories.Bridge ? found.Kind : null;
                    if (verdict.Disposition == GroupDisposition.Group && verdict.Bridge == BridgeKind.None && found.Category == SceneObjectCategories.Bridge)
                        verdict.Bridge = BridgeKind.Plain;
                }
            }
            return verdicts;
        }
        public static SceneClass ClassOf(IHierarchyNode node, string path, Func<string, string> stripPlaces = null) =>
            ClassOf(node, path, Family, false, stripPlaces);

        static SceneClass BridgeClass(BridgeKind bridge) {
            switch (bridge) {
                case BridgeKind.Rail: return SceneClassification.Class(SceneObjectCategories.Bridge, SceneObjectCategories.RailBridges);
                case BridgeKind.Road: return SceneClassification.Class(SceneObjectCategories.Bridge, SceneObjectCategories.RoadBridges);
                case BridgeKind.Plain: return SceneClassification.Class(SceneObjectCategories.Bridge, null);
                default: return null;
            }
        }

        public static SceneClass ClassOf(SceneObservation row, IHierarchyNode node, Func<string, string> stripPlaces = null) {
            var found = BridgeClass(row.Bridge) ?? ClassOf(node, row.Identity.Path, row.Family, row.HolderPath != null || row.PatcherOwnedSpan, stripPlaces);
            return row.Category != null && (row.Category != found.Category || node == null && row.Subcategory != null)
                ? SceneClassification.Class(row.Category, row.Subcategory) : found;
        }

        public const string TextSynchronizer = "Helpers.TextSynchronizer";
        public const string CircleMask = "Map.Runtime.MaskComponents.CircleMapMask";
        const string StorageSynchronizer = "Scenery.BulkIndustryStorageSynchronizer", CarLoader = "RollingStock.CarContentSwapper", Light = "UnityEngine.Light";
        const string SpeedSigns = "Speed signs", WhistleSigns = "Whistle signs", StationSigns = "Station signs";

        public static bool LocationSign(IHierarchyNode node) => node.Components.Contains(RendererCuller)
            && node.Components.Contains(CircleMask) && !node.Components.Contains(Marker);

        static SceneClass OwnSign(IHierarchyNode node) {
            if (LocationSign(node)) return SceneClassification.Class(SceneObjectCategories.Sign, SceneClassification.LocationSigns);
            var own = node.Components;
            if (own.Contains(TextSynchronizer) && !String.IsNullOrWhiteSpace(node.SynchronizedText)) {
                if (!own.Contains(Marker) && !HoldsGroundMask(own)) return SceneClassification.Class(SceneObjectCategories.Sign, StationSigns);
                if (own.Contains(Marker) && node.MarkerType == "Generic" && own.Contains(RendererCuller) && !HoldsGroundMask(own)
                    && Int32.TryParse(node.SynchronizedText, NumberStyles.None, CultureInfo.InvariantCulture, out _))
                    return SceneClassification.Class(SceneObjectCategories.Sign, SpeedSigns);
            }
            // Layer 4 is weak evidence. The base-map whistle signs are Generic track-relative markers on this layer.
            // This rule supplies a category and kind only.
            return node.Layer == 4 && own.Contains(Marker) && node.MarkerType == "Generic" && own.Contains("Track.TrackRelativePosition") && !own.Contains(TextSynchronizer)
                ? SceneClassification.Class(SceneObjectCategories.Sign, WhistleSigns) : null;
        }

        static SceneClass OwnClass(IHierarchyNode node) {
            var own = node.Components;
            if (own.Contains(CrossingController)) return SceneClassification.Class(SceneObjectCategories.GradeCrossing, null);
            if (own.Contains(LakeSurface)) return SceneClassification.Class(SceneObjectCategories.Water, SceneClassification.LakeSurfaces);
            return BridgeClass(BridgeOf(node)) ?? OwnSign(node);
        }

        static SceneClass FamilyClass(string family, bool crossingSpan) {
            switch (family) {
                case SceneFamilies.Milepost: return SceneClassification.Class(SceneClassification.Mileposts, null);
                case SceneFamilies.SpawnPoint: return SceneClassification.Class(SceneClassification.SpawnPoint, null);
                case SceneFamilies.StationMapIcon: return SceneClassification.Class(SceneClassification.StationMapIcon, null);
                case SceneFamilies.StarterPlacement: return SceneClassification.Class(SceneClassification.StarterPlacement, null);
                case SceneFamilies.LocationSign: return SceneClassification.Class(SceneObjectCategories.Sign, SceneClassification.LocationSigns);
                case SceneFamilies.Bridge: case SceneFamilies.BridgeConstruction: return BridgeClass(BridgeKind.Rail);
                case SceneFamilies.CrossingController: case SceneFamilies.CrossingMast: case SceneFamilies.CrossingBell:
                case SceneFamilies.CrossingPad: case CrossingObjectScene.Family:
                    return SceneClassification.Class(SceneObjectCategories.GradeCrossing, null);
                case SceneFamilies.TrackSpan:
                    return SceneClassification.Class(crossingSpan ? SceneObjectCategories.GradeCrossing : SceneFamilies.TrackSpan, null);
                default: return null;
            }
        }

        public static SceneClass ClassOf(IHierarchyNode node, string path, string family, bool crossingSpan, Func<string, string> stripPlaces = null) {
            var certain = FamilyClass(family, crossingSpan) ?? (node == null ? null : OwnClass(node));
            if (certain != null) return certain;
            var types = new HashSet<string>(StringComparer.Ordinal);
            if (node != null) Collect(node, types);
            var scenery = InFamilies(family);
            if (scenery && types.Contains(LogPond)) return SceneClassification.Class(SceneObjectCategories.StorageDisplay, SceneClassification.LogPonds);
            if (scenery && (types.Contains(StoragePile) || types.Contains(StorageSynchronizer))) return SceneClassification.Class(SceneObjectCategories.StorageDisplay, SceneClassification.StoragePiles);

            path = ModObjects.Plain(path);
            var name = node != null ? ModObjects.Plain(node.Name) : path?.Substring(path.LastIndexOf('/') + 1);
            if (node != null && node.Components.Contains(CarLoader)) return SceneClassification.Fallback(name, types, family, node, stripPlaces, SceneObjectCategories.IndustryBuilding);
            if (node != null && (node.Components.Contains(Light) || scenery && HoldsOnlyLights(node)))
                return SceneClassification.Fallback(name, types, family, node, stripPlaces, SceneObjectCategories.Lights);
            if (node != null && scenery) {
                var parent = node.Parent;
                if (parent != null && Unprotected(parent) && Crossbuck(node)) return SceneClassification.Class(SceneObjectCategories.GradeCrossing, null);
                var signs = node.Children.Where(child => child.Serialized).Select(OwnSign).ToArray();
                if (signs.Length != 0 && signs.All(sign => sign != null)) {
                    var kinds = signs.Select(sign => sign.Kind).Distinct().ToArray();
                    return kinds.Length == 1 ? SceneClassification.Class(SceneObjectCategories.Sign, kinds[0])
                        : SceneClassification.Fallback(name, types, family, node, stripPlaces, SceneObjectCategories.Sign);
                }
            }
            if (family == SceneFamilies.TrackMarker && node != null && Ancestors(node).Any(parent => parent.Components.Contains(SetupDescriptor)))
                return SceneClassification.Class(SceneClassification.TrackMarker, SceneClassification.SetupMarkers);
            return SceneClassification.Fallback(name, types, family, node, stripPlaces);
        }

        static bool HoldsOnlyLights(IHierarchyNode node) => !node.Physical && node.Children.Any(child => child.Serialized && child.Components.Contains(Light))
            && node.Children.Where(Physical).All(child => child.Components.Contains(Light));

        public static bool IsCrossbuck(SceneObservation row) => row?.Crossbuck == true;

        public static bool CrossingMayShareHolder(IHierarchyNode controller) {
            var holder = controller?.Parent;
            return holder == null || (!holder.Components.Contains(WorldTransformer) && !holder.Components.Contains(AreaProgression)
                && holder.Parent?.Components.Contains(WorldTransformer) != true);
        }

        public static string CrossingKind(string family) =>
            family == SceneFamilies.CrossingController ? SceneClassification.ProtectedCrossings : SceneClassification.UnprotectedCrossings;

        // A span the game builds from the map's operations data is not serialized and not listed; the spans the patcher
        // adds for a crossing are listed.
        public static bool SpanListed(bool serialized, bool patcherOwned, bool crossingHeld) => serialized || patcherOwned || crossingHeld;
        public const string CrossingCoverageRoot = "CrankyAnt Scene Patcher crossing coverage";
        // A serialized span can be inspected in the inventory. It belongs to the native editor when no crossing
        // controller holds it and this patcher did not create it.
        public static bool NativeSpanInOutliner(SceneObservation row) =>
            row.Family == SceneFamilies.TrackSpan && row.HolderPath == null && !row.PatcherOwnedSpan;
        // Place folders have area progression controllers among their peers. Objects that carry their own scenery
        // and copied objects can stand beside those folders and are candidates in their own right.
        static IEnumerable<(IHierarchyNode, string)> Roots(IHierarchyNode category, string categoryPath) {
            if (!category.Children.Any(child => child.Components.Contains(AreaProgression))) {
                foreach (var root in category.Children) yield return (root, categoryPath + "/" + root.Name);
                yield break;
            }
            foreach (var town in category.Children) {
                // A scene object there that is itself an object of the game, such as Almond Bridge, is the top scene object,
                // and so is a mod object there, such as a part copied from Almond Bridge: it is never a folder of a place.
                if (GroupItself(town) || town.PatcherOwned) { yield return (town, categoryPath + "/" + town.Name); continue; }
                foreach (var root in town.Children) yield return (root, categoryPath + "/" + town.Name + "/" + root.Name);
            }
        }
        // A scene object directly below World/Large Scenery that is an object of the game itself and no folder of a
        // place: it carries a culler or a construction controller, or has a renderer, collider or light of its own, as
        // the Almond Bridge object carries the culler and the construction controller of its bridge.
        static bool GroupItself(IHierarchyNode town) =>
            (Present(town) || town.Components.Any(type => Cullers.Contains(type) || type == ConstructionController)) && !town.HasFamily;
        const string TransformType = "UnityEngine.Transform";
        // A holder has several prefab roots that cull themselves and no components of its own. A wrapper around
        // one prefab can move it as a group, as with the single lamp at Bryson Oil.
        public static bool GroupHolder(IHierarchyNode node) =>
            node != null && !node.HasFamily && node.Children.Count > 1 && node.Components.All(type => type == TransformType)
            && node.Children.All(child => !child.HasFamily && child.Components.Contains(RendererCuller));
        // A component anywhere in a group that keeps the group from being edited as a whole, with the kind it stands for
        // and the whole reason the group is listed for inspection only.
        public sealed class Exclusion {
            internal Exclusion(string component, string kind, string reason, RefusalCode refusalCode, bool prefix = false) { Component = component; Kind = kind; Reason = reason; RefusalCode = refusalCode; Prefix = prefix; }
            public string Reason { get; }
            public RefusalCode RefusalCode { get; }
            public string Component { get; }
            public string Kind { get; }
            // The component names every type whose full name starts with it.
            public bool Prefix { get; }
            internal bool Matches(string type) => Prefix ? type.StartsWith(Component, StringComparison.Ordinal) : type == Component;
        }
        public static readonly IReadOnlyList<Exclusion> Exclusions = Array.AsReadOnly(new[] {
            new Exclusion(PadBuilder, "crossing pad", CrossingPadReason, RefusalCode.CrossingPad),
            new Exclusion("Model.StationAgent", "station click spot", StationAgentReason, RefusalCode.StationClickSpots),
            new Exclusion(ConstructionController, "construction controller", ConstructionOutsideBridge, RefusalCode.ConstructionController),
            new Exclusion(SpawnPoints.Component, "spawn point", SpawnPointReason, RefusalCode.SpawnPoints),
            new Exclusion("UI.Map.MapIcon", "map icon", MapIconReason, RefusalCode.MapIcon),
        });
        // Why a group with a map icon is left out. Station map icons, in the Station Icons holder, have their own family;
        // a map icon elsewhere is in no family and has no edit.
        public const string MapIconReason = "This group contains a map icon, which the patcher can't move with the group.";
        // The native map editor edits station click spots. The group's Placement tab gives this reason instead of its controls.
        public const string StationAgentReason = "This group can't be moved as a whole because it contains a station click spot. " + WindowGuidance.EditStationClickSpots;
        // Why a group with a crossing pad outside a crossing is left out: its track binding places the pad, so the pad
        // can't move with the group. A track marker without a pad moves with its group and keeps its binding.
        public const string CrossingPadReason = "This group can't be moved as a whole because it contains a crossing pad, which its track binding places. " + WindowGuidance.EditCrossingPadSeparately;
        // Why a group with a spawn point is left out: its spawn points are edited one by one in their own family.
        public const string SpawnPointReason = "This group can't be moved as a whole because it contains spawn points. " + WindowGuidance.EditSpawnPointsIndividually;
        // Why a group or part that holds track markers takes no activity: disabling it would deactivate its markers, which
        // then leave the track's registrations, so its markers stop working. It moves and rotates as a whole.
        public const string MarkerActivityRefusal = "This object contains track markers, so you can't enable or disable it. Disabling it would take its markers off the track.";
        // Whether a track marker stands at or below the node, on an object the scene serializes.
        public static bool HoldsTrackMarker(IHierarchyNode node) {
            if (node == null) return false;
            var types = new HashSet<string>(StringComparer.Ordinal);
            Collect(node, types);
            return types.Contains(Marker);
        }
        // The construction controller of a rail bridge (Game.Mow.TrackConstructionScenery): it switches the objects of
        // its entries on and off by the construction state of the track segments it names, wherever it stands.
        public const string ConstructionController = "Game.Mow.TrackConstructionScenery";
        // Why a group that holds a construction controller but is no supported rail bridge construction is left out. The
        // group's Placement tab gives this reason instead of its controls.
        public const string ConstructionOutsideBridge = "This group can't be moved as a whole because it contains a construction controller and isn't a supported rail bridge.";
        // Why a road bridge or a part of one takes no track-following placement: it stands where its road
        // goes, which is native map data, and track following follows track.
        public const string RoadBridgeNoFollowing = "Road bridges use fixed placement. They don't support track-following placement.";
        const string PlainBridgeNoFollowing = "This bridge uses fixed placement. Track-following placement requires a rail bridge.";
        public static string FollowingRefusal(BridgeKind bridge) =>
            bridge == BridgeKind.Road ? RoadBridgeNoFollowing : bridge == BridgeKind.Plain ? PlainBridgeNoFollowing : null;
        // Why a rail bridge with track-owned components in its hierarchy cannot be edited: the track and
        // what the game builds for it belong to the native map data, which a bridge move must leave in place. A track
        // marker and its relative position are no part of the track: a marker moves with its group and keeps its binding.
        static readonly string[] MarkerComponents = { "Track.TrackMarker", "Track.TrackRelativePosition" };
        public static string TrackOwnedRefusal(IEnumerable<string> types) {
            var owned = (types ?? Enumerable.Empty<string>()).FirstOrDefault(type => type != null && !MarkerComponents.Contains(type) && (type.StartsWith("Track.", StringComparison.Ordinal) || type.StartsWith("AutoTrestle.", StringComparison.Ordinal)));
            return owned == null ? null : "This rail bridge contains the track-owned component " + owned + ", which belongs to the native track. The bridge can't be moved, enabled, or disabled.";
        }
        public const string CrossingController = "Track.Crossings.GradeCrossingController", PadBuilder = "Track.TrackCurveMeshBuilder", Marker = "Track.TrackMarker",
            RendererCuller = CullerTypes.RendererCuller, GroupHolderRule = "Objects that only hold other scene objects";
        // Crossbucks at unprotected crossings: each crossbuck is a group of its own under Grade crossing, wherever it
        // stands below World. Its models, the LOD levels below it, belong to its entry and are no parts.
        public const string CrossbuckModels = "A crossbuck's models belong to its entry.";
        // The name of a crossbuck's entry: the crossbuck's own name at its crossing, as a crossing mast is named, so the
        // crossbucks of the base-game map read apart and a search finds them by crossing name. Where crossings at other paths
        // share the crossing's name, such as the two Crossing Unprotected - Robbinsville crossings, the name adds the
        // place the crossing stands at (ExistingEquipmentPattern.CrossingPlace). A crossbuck that the pad marker ID identifies names
        // that id. The full path stays in the tooltip.
        public static string CrossbuckName(string path, string padMarkerId = null, ISet<string> sharedCrossingNames = null) {
            if (path == null) return null;
            var last = path.LastIndexOf('/');
            if (last <= 0) return path;
            var crossing = path.LastIndexOf('/', last - 1);
            var name = path.Substring(crossing + 1, last - crossing - 1);
            var place = sharedCrossingNames != null && sharedCrossingNames.Contains(name) && crossing > 0
                ? " in " + ExistingEquipmentPattern.CrossingPlace(null, path.Substring(0, crossing).Split('/').Reverse().ToArray()) : "";
            return path.Substring(last + 1) + " at " + name + place + (padMarkerId == null ? "" : " (pad marker " + padMarkerId + ")");
        }
        // The crossing names that crossings at two or more hierarchy paths hold, from the paths of the listed crossbucks.
        // The crossings that share one path, as below Old River Rd, are told apart by their pad marker ID instead.
        public static ISet<string> SharedCrossingNames(IEnumerable<string> crossbuckPaths) {
            var crossings = (crossbuckPaths ?? Enumerable.Empty<string>()).Where(path => path != null && path.LastIndexOf('/') > 0)
                .Select(path => path.Substring(0, path.LastIndexOf('/'))).Distinct(StringComparer.Ordinal);
            return new HashSet<string>(crossings.GroupBy(crossing => crossing.Substring(crossing.LastIndexOf('/') + 1), StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key), StringComparer.Ordinal);
        }
        // Why a target with a pad marker ID cannot name a crossbuck, from the crossbucks listed at its path, or null. The
        // id identifies a crossbuck only where several crossbucks share the path: a crossbuck with a path of its own is
        // named by its path alone, so the identity holds one identifier, never two.
        public const string PadMarkerUnshared = "This crossbuck's path identifies it uniquely, so its target doesn't accept padMarkerId. " + WindowGuidance.RemovePadMarkerId;
        public static string PadMarkerRefusal(int crossbucksAtPath) =>
            crossbucksAtPath == 0 ? TargetIdentity.PadMarkerNotAccepted : crossbucksAtPath == 1 ? PadMarkerUnshared : null;
        static bool Protected(IHierarchyNode node) => node.Components.Contains(CrossingController);
        static bool Pad(IHierarchyNode node) => node.Components.Contains(PadBuilder);
        static bool MarkerObject(IHierarchyNode node) => node.Components.Contains(Marker);
        // A crossbuck carries its own renderer culler and no component of an existing family.
        static bool Crossbuck(IHierarchyNode node) => !node.HasFamily && node.Components.Contains(RendererCuller);
        // An unprotected crossing: one or more crossing pads, and otherwise only whistle signs and crossbucks.
        static bool Unprotected(IHierarchyNode node) =>
            node.Children.Any(Pad) && node.Children.All(child => Pad(child) || MarkerObject(child) || Crossbuck(child));
        static bool Crossing(IHierarchyNode node) => Protected(node) || Unprotected(node);
        // The marker ID of the crossing's pad: the one id its pads hold, or null.
        static string PadMarkerId(IHierarchyNode crossing) {
            var ids = crossing.Children.Where(Pad).Select(pad => pad.MarkerId).Where(id => !String.IsNullOrEmpty(id)).Distinct(StringComparer.Ordinal).ToArray();
            return ids.Length == 1 ? ids[0] : null;
        }
        const string RectangleMask = "Map.Runtime.MaskComponents.RectangleMapMask";
        static bool RoadStructure(IHierarchyNode node) => node.Components.Contains(RendererCuller) && node.Components.Contains(RectangleMask)
            && !node.Components.Contains(ConstructionController);
        // The controller and culler can share their root. When targets are present, that root must hold them all.
        static bool OwnBridgeController(IHierarchyNode node) => node.Components.Contains(ConstructionController) && node.Components.Any(Cullers.Contains)
            && node.ConstructionTargets.All(target => Ancestors(target).Any(parent => Equals(parent, node)));
        static BridgeKind BridgeOf(IHierarchyNode node) => OwnBridgeController(node) || BridgeDeck(node) ? BridgeKind.Rail : RoadStructure(node) ? BridgeKind.Road : BridgeKind.None;
        // The serialized plate girder deck has one box collider, five mesh panels and two assembled end sections.
        // The collider-bearing object is the bridge; the panels and ends are its parts.
        static bool BridgeDeck(IHierarchyNode node) {
            if (!node.Components.Contains("UnityEngine.BoxCollider") || node.Components.Any(type => type != TransformType && type != "UnityEngine.BoxCollider")) return false;
            var children = node.Children.Where(child => child.Serialized).ToArray();
            bool MeshPanel(IHierarchyNode child) => child.Components.Contains("UnityEngine.MeshRenderer") && child.Components.Contains("UnityEngine.MeshFilter") && !child.Children.Any(c => c.Serialized);
            bool EndSection(IHierarchyNode child) => child.Components.All(type => type == TransformType) && child.Children.Count(c => c.Serialized && MeshPanel(c)) == 6;
            return children.Length == 7 && children.Count(MeshPanel) == 5 && children.Count(EndSection) == 2;
        }
        // One or more crossings, or crossings and road bridges.
        static bool CrossingGroupHolder(IHierarchyNode node) =>
            !node.HasFamily && node.Children.Any(Crossing) && node.Children.All(child => Crossing(child) || RoadStructure(child));
        static void Candidate(IHierarchyNode node, string path, List<SceneObjectVerdict> verdicts) {
            if (!node.Serialized) { verdicts.Add(new SceneObjectVerdict(node, path, GroupDisposition.NotListed, RuntimeObject)); return; }
            var scope = ScopeExclusion(node);
            if (scope != null) { verdicts.Add(new SceneObjectVerdict(node, path, GroupDisposition.NotListed, scope)); return; }
            if (node.HasFamily) { verdicts.Add(new SceneObjectVerdict(node, path, GroupDisposition.ExistingFamily, null)); return; }
            if (node.Children.Count != 0 && node.Children.All(StationIcon)) {
                foreach (var icon in node.Children) verdicts.Add(new SceneObjectVerdict(icon, path + "/" + icon.Name, GroupDisposition.ExistingFamily, null));
                return;
            }
            // A holder, such as Bryson Yard, is no group: its children are. It keeps a verdict of its own, so
            // a modification that names it fails with its reason.
            var container = GroupHolder(node);
            if (container) verdicts.Add(new SceneObjectVerdict(node, path, GroupDisposition.GroupHolder, GroupHolderRule, refusalCode: RefusalCode.Groups));
            if (container || CrossingGroupHolder(node)) { foreach (var child in node.Children) Candidate(child, path + "/" + child.Name, verdicts); return; }
            if (Unprotected(node)) {
                var pad = PadMarkerId(node);
                foreach (var child in node.Children) {
                    var at = path + "/" + child.Name;
                    var childScope = ScopeExclusion(child);
                    if (!child.Serialized) verdicts.Add(new SceneObjectVerdict(child, at, GroupDisposition.NotListed, RuntimeObject));
                    else if (childScope != null) verdicts.Add(new SceneObjectVerdict(child, at, GroupDisposition.NotListed, childScope));
                    else if (child.HasFamily) verdicts.Add(new SceneObjectVerdict(child, at, GroupDisposition.ExistingFamily, null));
                    else if (MarkerObject(child)) verdicts.Add(new SceneObjectVerdict(child, at, GroupDisposition.NotListed, GroupHolderRule));
                    // Every other child is a crossbuck: a group of its own under Grade crossing, wherever the crossing stands.
                    else verdicts.Add(new SceneObjectVerdict(child, at, GroupDisposition.Group, null) { Category = SceneObjectCategories.GradeCrossing, Crossbuck = true, PadMarkerId = pad });
                }
                return;
            }
            // Physical presence comes first: an object without a renderer, collider or light is not listed, whatever it holds.
            if (!Physical(node)) { verdicts.Add(new SceneObjectVerdict(node, path, GroupDisposition.NotListed, NoPhysicalPresence)); return; }
            // A supported rail bridge construction holds its own construction controller; any other group holding one is left out.
            var bridge = BridgeOf(node);
            var excluded = FirstExclusion(node, bridge == BridgeKind.Rail ? ConstructionController : null);
            var reason = excluded?.Reason ?? (HasNativeDescendant(node) ? GroupContainsNativeData : null);
            var code = excluded != null ? excluded.RefusalCode : reason != null ? RefusalCode.Structure : RefusalCode.None;
            var verdict = reason == null ? new SceneObjectVerdict(node, path, GroupDisposition.Group, null)
                : new SceneObjectVerdict(node, path, GroupDisposition.InspectionOnly, reason, true, code);
            verdict.HoldsTrackMarkers = HoldsTrackMarker(node);
            verdict.Bridge = bridge;
            verdicts.Add(verdict);
        }
        // A renderer, collider or light at or below the node, or a storage pile, on an object the scene serializes. What
        // the game builds while it runs does not count: a storage pile builds its collider only while the camera is
        // near, so counting that collider would list its group by camera distance. The pile itself counts.
        static bool Physical(IHierarchyNode node) => node.Serialized && (Present(node) || node.Children.Any(Physical));
        static bool HasNativeDescendant(IHierarchyNode node) =>
            node.Children.Any(child => child.Components.Any(NativeComponents.Contains) || HasNativeDescendant(child));
        // A storage pile of an industry (Scenery.Pile) draws its logs through the game's instancer and builds its
        // collider only near the camera: the scene gives it no renderer or collider, but a track change runs into it.
        public const string StoragePile = "Scenery.Pile";
        // The kind of a bulk scenery object (Scenery.BulkScenery) for refusal and failure texts, by its type's full name.
        public static string BulkKind(string type) => type == LogPond ? "log pond" : "storage pile";
        // Why a group with storage piles or a log pond cannot be edited while the game's bulk scenery members that the
        // refresh uses are unavailable, naming the kinds the group holds.
        public static string BulkMembersRefusal(bool piles, bool ponds) =>
            piles && ponds ? "The game's storage pile and log pond members are unavailable. This group, its piles, and its log pond can't be moved, enabled, or disabled."
            : ponds ? "The game's log pond members are unavailable. This group and its log pond can't be moved, enabled, or disabled."
            : "The game's storage pile members are unavailable. This group and its piles can't be moved, enabled, or disabled.";
        // The box a log pond lays its logs out in, in its own coordinates, as centre and half extents: its width across
        // (X), its length plus width along (Z, the capsule's straight section and its two round ends), and one log's
        // radius up and down from the water line where the logs float (LogPond.ComputeLayout places them at height 0).
        public static Tuple<double[], double[]> LogPondBox(double width, double length, double radius) =>
            Tuple.Create(new[] { 0.0, 0, 0 }, new[] { width / 2, radius, (Math.Max(length, 0) + width) / 2 });
        // Why the move of a lake surface whose water mesh is part of a static batch is refused: the game draws the
        // batched mesh where the scene had it, whatever the transform says.
        public static string StaticBatchRefusal(string lake) =>
            "The lake surface " + lake + " is part of a static batch. The game would keep drawing it at its old position, so this lake surface can't be moved.";
        // The logs of a log pond (Scenery.LogPond) are drawn the same way, without a collider: the scene gives the
        // object no renderer, but it shows the logs of the sawmill's storage inside the pond's water surface.
        public const string LogPond = "Scenery.LogPond";
        // A lake surface (LakePolygon) is a water mesh the scene saves with its object: native lake masks and rivers
        // shape and color the terrain, and the lake surface is this scene object.
        public const string LakeSurface = "LakePolygon";
        // The object itself has physical presence: a renderer, collider or light on it, or it is a storage pile or the
        // logs of a log pond.
        public static bool Present(IHierarchyNode node) => node.Physical || node.Components.Contains(StoragePile) || node.Components.Contains(LogPond);
        // The coverage rules that keep an object below a listed top scene object out of the part entries.
        public const string AmbiguousParts = "Child objects with the same name and parent share a path", LodLevels = "LOD levels belong to the object with the LOD group",
            AnimatedParts = "Child objects the game moves while running", CullerOnlyChildren = "Child objects that only carry a simple culler";
        // The game's cullers: a simple culler switches its own object, a renderer culler the renderers below it and a
        // game-object culler the objects on its list. Only a simple culler makes a child object one that only carries a simple culler: a renderer
        // culler sits on the root of a prefab that culls its own children, such as a lamp post (Tall Post Shade), a
        // crossbuck or a sign, and that root is the object a modder moves: a child object where it stands below a top
        // scene object, and a top scene object where it stands in a top scene object's position, as the yard lamp posts of Bryson Yard do.
        public const string SimpleCuller = CullerTypes.SimpleCuller, GameObjectCuller = CullerTypes.GameObjectCuller;
        public static readonly IReadOnlyList<string> Cullers = Array.AsReadOnly(new[] { SimpleCuller, RendererCuller, GameObjectCuller });
        // A child object that only carries a simple culler, such as Bryson House Track/Culled, is a scene object below a top scene object that only holds
        // other objects for a simple culler: it carries a simple culler, has no renderer, collider or light of its own
        // and has children. It is no object a modder moves; its parts stay listed under their group. A top scene object that
        // carries the culler itself, such as Sylva Culled, stays the top scene object.
        public static bool CullerOnlyChild(IHierarchyNode node) =>
            node != null && !Present(node) && node.Children.Count != 0 && node.Components.Contains(SimpleCuller);
        // Why a modification cannot edit the object at a path the part rule did not list, or null for a listed part.
        public const string CullerOnlyRefusal = "This path names an object that only carries a simple culler, which isn't an editable part. " + WindowGuidance.EditCulledParts;
        // Whether a path resolves to the object the part rule decided this for: a listed part, and a child object that only carries a simple culler,
        // so that its modification fails with the container's reason instead of finding nothing.
        public static bool Resolves(PartVerdict verdict) => verdict?.Disposition == PartDisposition.Part || PartRefusal(verdict) != null;
        public const string BridgePartIsGrouped = "This path names a part of a rail bridge. Edit the bridge or select the part under it in the outliner.";
        public const string BridgeModelRefusal = "This path names a model of a rail bridge part. Edit the part that holds it.";
        public static Refusal PartRefusalDetail(PartVerdict verdict) => verdict?.Reason == CullerOnlyChildren ? new Refusal(RefusalCode.Parts, CullerOnlyRefusal)
            : verdict?.Reason == BridgeModelRefusal ? new Refusal(RefusalCode.Structure, BridgeModelRefusal) : null;
        public static string PartRefusal(PartVerdict verdict) => PartRefusalDetail(verdict)?.Detail;
        // Why a modification cannot edit, as a group, the object the group rule did not list, or null: the object is
        // a holder, such as Bryson Yard.
        public const string GroupHolderRefusal = "This path names an object that only contains other groups, which isn't a group itself. " + WindowGuidance.EditHeldGroups;
        public static Refusal GroupRefusalDetail(SceneObjectVerdict verdict) => verdict?.Disposition == GroupDisposition.GroupHolder ? new Refusal(RefusalCode.Groups, GroupHolderRefusal) : null;
        public static Refusal GroupRefusalDetail(SceneObjectVerdict verdict, PartVerdict part) => part?.FormerBridgeGroup == true ? new Refusal(RefusalCode.Structure, BridgePartIsGrouped) : GroupRefusalDetail(verdict);
        public static string GroupRefusal(SceneObjectVerdict verdict) => GroupRefusalDetail(verdict)?.Detail;
        public static string GroupRefusal(SceneObjectVerdict verdict, PartVerdict part) => GroupRefusalDetail(verdict, part)?.Detail;
        // Whether an object resolves as a group target: a listed top scene object and a holder, so that a
        // holder's modification fails with its reason instead of finding nothing.
        public static bool ResolvesGroup(SceneObjectVerdict verdict) => verdict?.Disposition == GroupDisposition.Group || GroupRefusal(verdict) != null;
        // Why a modification cannot edit, as a part, the object at a path: a listed top scene object, such as a yard lamp
        // post of Bryson Yard, is edited as a group; otherwise the part rule's own reason, or null for a listed part.
        public const string TopObjectRefusal = "This path names a group, not a part. " + WindowGuidance.EditAsGroup;
        public static Refusal PartRefusalDetail(PartVerdict verdict, SceneObjectVerdict group) =>
            group?.Disposition == GroupDisposition.Group ? new Refusal(RefusalCode.WholeGroup, TopObjectRefusal) : PartRefusalDetail(verdict);
        public static string PartRefusal(PartVerdict verdict, SceneObjectVerdict group) => PartRefusalDetail(verdict, group)?.Detail;
        public static bool Resolves(PartVerdict verdict, SceneObjectVerdict group) => verdict?.Disposition == PartDisposition.Part || PartRefusal(verdict, group) != null;
        // Every scene object below the roots of the listed groups, at any depth, with what the part rule decided for it.
        // A part is one scene object, not a renderer or a component. An inspection-only group has no part entries.
        public static IReadOnlyList<PartVerdict> Parts(IEnumerable<SceneObjectVerdict> verdicts, Func<IHierarchyNode, IReadOnlyList<double>> mapPosition = null) {
            if (verdicts == null) throw new ArgumentNullException(nameof(verdicts));
            var found = new List<PartVerdict>();
            foreach (var group in verdicts.Where(v => v.Disposition == GroupDisposition.Group)) {
                var parts = new List<PartVerdict>();
                if (group.Bridge == BridgeKind.Rail && BridgeDeck(group.Node)) {
                    foreach (var child in group.Node.Children.Where(child => child.Serialized)) {
                        var path = group.Path + "/" + child.Name;
                        parts.Add(new PartVerdict(child, path, group.Path, PartDisposition.Part, null) { FormerBridgeGroup = true });
                        Walk(child, path, group.Path, BridgeModelRefusal, parts);
                    }
                } else Walk(group.Node, group.Path, group.Path, group.Crossbuck ? CrossbuckModels : null, parts);
                if (mapPosition == null) { found.AddRange(parts); continue; }
                var moving = parts.Where(part => part.Disposition != PartDisposition.NotListed && !StaysInPlace(part.Node)).ToArray();
                var members = GroupMembers(moving.Select(part => part.Node).ToArray(), mapPosition);
                foreach (var part in parts)
                    found.Add(part.Disposition == PartDisposition.NotListed || members.Contains(part.Node) ? part
                        : new PartVerdict(part.Node, part.Path, null, part.Disposition, part.Reason) { FormerBridgeGroup = part.FormerBridgeGroup });
            }
            return found;
        }
        public static bool StaysInPlace(IHierarchyNode node) {
            for (var at = node; at != null; at = at.Parent)
                if (at.Components.Contains(PadBuilder) || at.Components.Contains("Track.TrackSpan")) return true;
            return false;
        }
        // The diagonal of a 1920 × 1080 view looking straight down at a strategy camera orbit distance of 250 m.
        public static bool WithinGroupRange(IReadOnlyList<double> a, IReadOnlyList<double> b) {
            if (a == null || b == null) return false;
            var x = a[0] - b[0]; var y = a[1] - b[1]; var z = a[2] - b[2];
            return x * x + y * y + z * z <= 373.0 * 373.0;
        }
        public static ISet<IHierarchyNode> GroupMembers(IReadOnlyList<IHierarchyNode> parts, Func<IHierarchyNode, IReadOnlyList<double>> mapPosition) {
            var positions = parts.Select(mapPosition).ToArray();
            var located = Enumerable.Range(0, parts.Count).Where(i => positions[i] != null).ToArray();
            var near = new bool[parts.Count, parts.Count];
            var allNear = true;
            for (var i = 0; i < located.Length; i++)
                for (var j = 0; j < i; j++) {
                    var a = located[i]; var b = located[j];
                    near[a, b] = near[b, a] = WithinGroupRange(positions[a], positions[b]);
                    allNear &= near[a, b];
                }
            if (allNear) return new HashSet<IHierarchyNode>(located.Select(i => parts[i]));

            var chosen = new List<int>();
            var best = Array.Empty<int>();
            // Each branch adds parts in hierarchy order. The first maximum is the tie winner.
            void Search(IReadOnlyList<int> candidates) {
                if (chosen.Count > best.Length) best = chosen.ToArray();
                if (chosen.Count + candidates.Count <= best.Length) return;
                // Parts in one bucket are mutually out of range, so any answer can take at most one per bucket.
                var buckets = new List<List<int>>();
                foreach (var candidate in candidates) {
                    var bucket = buckets.FirstOrDefault(b => b.All(other => !near[candidate, other]));
                    if (bucket == null) { bucket = new List<int>(); buckets.Add(bucket); }
                    bucket.Add(candidate);
                }
                if (chosen.Count + buckets.Count <= best.Length) return;
                for (var i = 0; i < candidates.Count && chosen.Count + candidates.Count - i > best.Length; i++) {
                    var candidate = candidates[i];
                    chosen.Add(candidate);
                    Search(candidates.Skip(i + 1).Where(other => near[candidate, other]).ToArray());
                    chosen.RemoveAt(chosen.Count - 1);
                }
            }
            Search(located);
            return new HashSet<IHierarchyNode>(best.Select(i => parts[i]));
        }
        // rule is set below an object that a sibling shares its path with: every object below it shares a path prefix
        // that names two objects, so it is no part either.
        static void Walk(IHierarchyNode parent, string parentPath, string groupPath, string rule, List<PartVerdict> found) {
            var shared = new HashSet<string>(parent.Children.GroupBy(c => c.Name, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key), StringComparer.Ordinal);
            foreach (var child in parent.Children) {
                var path = parentPath + "/" + child.Name;
                if (rule != null) { found.Add(new PartVerdict(child, path, groupPath, PartDisposition.NotListed, rule)); Walk(child, path, groupPath, rule, found); continue; }
                var scope = ScopeExclusion(child);
                if (scope != null) { found.Add(new PartVerdict(child, path, groupPath, PartDisposition.NotListed, scope)); continue; }
                if (!child.Serialized) { found.Add(new PartVerdict(child, path, groupPath, PartDisposition.NotListed, RuntimeObject)); continue; }
                // A transform the game animates, such as a clock hand, changes while nothing edits it, and so does
                // everything below it: as a part it would make the inventory stale by itself. It moves with its group.
                if (child.Animated || Animates(child.Components)) { found.Add(new PartVerdict(child, path, groupPath, PartDisposition.NotListed, AnimatedParts)); Walk(child, path, groupPath, AnimatedParts, found); continue; }
                if (shared.Contains(child.Name)) { found.Add(new PartVerdict(child, path, groupPath, PartDisposition.NotListed, AmbiguousParts)); Walk(child, path, groupPath, AmbiguousParts, found); continue; }
                // A level of a LOD group belongs to the entry of the object that holds the LOD group.
                if (child.LodLevel) { found.Add(new PartVerdict(child, path, groupPath, PartDisposition.NotListed, LodLevels)); continue; }
                if (child.HasFamily) { found.Add(new PartVerdict(child, path, groupPath, PartDisposition.ExistingFamily, null)); continue; }
                // A child object that only carries a simple culler is no part, but the objects in it are: they stay listed under their group.
                if (CullerOnlyChild(child)) { found.Add(new PartVerdict(child, path, groupPath, PartDisposition.NotListed, CullerOnlyChildren)); Walk(child, path, groupPath, null, found); continue; }
                // The object that holds a scene ground mask is a part without a renderer, collider or light: moving it
                // moves the terrain shaping.
                if (!Physical(child) && !HoldsGroundMask(child.Components)) { found.Add(new PartVerdict(child, path, groupPath, PartDisposition.NotListed, NoPhysicalPresence)); continue; }
                found.Add(new PartVerdict(child, path, groupPath, PartDisposition.Part, null));
                Walk(child, path, groupPath, null, found);
            }
        }
        // The components that animate the object they stand on, and everything below it, while the game runs. Railroader
        // 0.6.3: a KeyValueBoolAnimator plays its clip on its own Animator whenever its key changes, as the doors of a
        // roundhouse stall do when they open. The game's adapter adds these objects to
        // the transforms it treats as animated (GroupWorld.AddDriven), so the part rule and the group observation agree.
        public static readonly IReadOnlyList<string> Animators = Array.AsReadOnly(new[] { "RollingStock.Controls.KeyValueBoolAnimator" });
        public static bool Animates(IEnumerable<string> components) => components != null && components.Any(type => type != null && Animators.Contains(type));
        // A component field that names a transform the game turns or moves every frame, wherever it stands relative to the
        // component: a gauge's needle (the clock hand at Bryson depot), and the filament renderer that a lantern's
        // LanternController turns to the camera and scales (Railroader 0.6.3, Effects.LanternController.Update). The
        // field holds the transform itself or a component on it. The game's adapter (GroupWorld.AddDriven) marks these
        // transforms animated, so they and everything below them are no parts.
        public sealed class DrivenField {
            internal DrivenField(string component, string field) { Component = component; Field = field; }
            public string Component { get; }
            public string Field { get; }
        }
        public static readonly IReadOnlyList<DrivenField> DrivenFields = Array.AsReadOnly(new[] {
            new DrivenField("RollingStock.GaugeNeedle", "needle"), new DrivenField("Effects.LanternController", "filamentRenderer") });
        // The name of a part entry: the top scene object's name, then the path from the top scene object to the part.
        public static string PartName(string groupPath, string path) {
            if (groupPath == null || path == null || !path.StartsWith(groupPath + "/", StringComparison.Ordinal)) return path?.Substring(path.LastIndexOf('/') + 1);
            return groupPath.Substring(groupPath.LastIndexOf('/') + 1) + " / " + path.Substring(groupPath.Length + 1).Replace("/", " / ");
        }
        // What the inspector says about the culling of a part.
        public const string PartCullingDependency = "Culling and colliders move with the part. A part moved outside the sphere of a culler above it keeps its own culling, and that culler keeps its radius.";
        // The inventory note for a simple culler whose handler other code replaced while the patcher listened to it: the
        // patcher's handler stays in the chain and only passes the game's events on. Information, not a warning.
        // A failed update of own culling, for the group it names, or for moved parts in general when no group is known.
        public static string CullingUpdateFailure(string group) =>
            "The patcher couldn't update visibility for " + (String.IsNullOrEmpty(group) ? "moved parts" : "moved parts of " + group) + ". " + PatcherLog.ReportToAuthor;
        public static string LeftoverWrapper(string culler) => "Released visibility rules for game culler " + culler + "; another component replaced its handler; replacement handler retained";
        // A scene ground mask is a component in this namespace (Map.Runtime.MaskComponents): it registers a shape in
        // the game's terrain system where its object stands, which shapes the ground and the vegetation there. A group
        // that holds one is a group of the family, and the object that holds it is a part.
        public const string GroundMasks = "Map.Runtime.MaskComponents.";
        public static bool HoldsGroundMask(IEnumerable<string> components) => components != null && components.Any(type => type != null && type.StartsWith(GroundMasks, StringComparison.Ordinal));
        // The first exclusion, in the order of the list, that a component at or below the node matches.
        static Exclusion FirstExclusion(IHierarchyNode node, string allowedOnRoot) {
            var types = new HashSet<string>(StringComparer.Ordinal);
            foreach (var type in node.Components) if (type != null && type != allowedOnRoot) types.Add(type);
            foreach (var child in node.Children) Collect(child, types);
            return Exclusions.FirstOrDefault(e => types.Any(e.Matches));
        }
        // Only the scene's own objects count, so a group's reason does not change with what the game builds while it runs.
        static void Collect(IHierarchyNode node, HashSet<string> types) {
            if (!node.Serialized) return;
            foreach (var type in node.Components) if (type != null) types.Add(type);
            foreach (var child in node.Children) Collect(child, types);
        }
    }

    // The debug summary of the scene object rule's verdicts for one load attempt. The objects that share a verdict are
    // counted, and only a verdict with few objects names them, so a player's debug log stays readable.
    public static class SceneObjectChecks {
        public const int ListLimit = 30;
        // checks holds each candidate object's path with its verdict text.
        public static IEnumerable<string> Summary(IEnumerable<KeyValuePair<string, string>> checks, int listLimit = ListLimit) {
            var all = (checks ?? Enumerable.Empty<KeyValuePair<string, string>>()).ToArray();
            yield return "Checked " + all.Length + " candidate scene objects. Counts by result:";
            foreach (var verdict in all.GroupBy(c => c.Value, StringComparer.Ordinal).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)) {
                var count = verdict.Count();
                yield return count + (count == 1 ? " object: " : " objects: ") + verdict.Key;
                if (count > listLimit) continue;
                foreach (var path in verdict.Select(c => c.Key).OrderBy(p => p, StringComparer.Ordinal)) yield return "  " + path;
            }
        }
    }
}
