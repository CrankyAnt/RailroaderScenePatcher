// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Scene {
    public interface IHierarchyNode {
        string Name { get; }
        IHierarchyNode Parent { get; }
        IReadOnlyList<string> Components { get; }
        bool Physical { get; }
        // False for runtime-created objects not serialized in the scene.
        bool Serialized { get; }
        bool HasFamily { get; }
        bool LodLevel { get; }
        // Animated transforms (e.g., clock hands, gauge needles) move every frame.
        bool Animated { get; }
        bool DirectionalLight { get; }
        bool Collider { get; }
        bool PatcherOwned { get; }
        // The scene object a mod object was duplicated from; null for every other object.
        IHierarchyNode Source { get; }
        IReadOnlyList<IHierarchyNode> ConstructionTargets { get; }
        // Read only for crossing pads of an unprotected crossing.
        string MarkerId { get; }
        string MarkerType { get; }
        string SynchronizedText { get; }
        // Text the node's own text renderer shows, or null.
        string ShownText { get; }
        int? Layer { get; }
        IReadOnlyList<IHierarchyNode> Children { get; }
    }
    public enum PartDisposition { Part, ExistingFamily, NotListed }
    public sealed class PartVerdict {
        internal PartVerdict(IHierarchyNode node, string path, string groupPath, PartDisposition disposition, string reason) {
            Node = node; Path = path; GroupPath = groupPath; Disposition = disposition; Reason = reason;
        }
        public IHierarchyNode Node { get; }
        public string Path { get; }
        public string GroupPath { get; }
        public PartDisposition Disposition { get; }
        public string Reason { get; }
        public bool Separate => Disposition != PartDisposition.NotListed && GroupPath == null;
        public bool FormerBridgeGroup { get; internal set; }
    }
    // Rail bridges can follow track and hold a construction controller; road bridges use fixed placement.
    public enum BridgeKind { None, Rail, Road }
    public enum GroupDisposition { Group, InspectionOnly, ExistingFamily, NotListed, GroupHolder }
    public sealed class SceneObjectVerdict {
        internal SceneObjectVerdict(IHierarchyNode node, string path, GroupDisposition disposition, string reason, bool sentence = false, RefusalCode refusalCode = RefusalCode.None) {
            Node = node; Path = path; Disposition = disposition; Reason = reason; ReasonIsSentence = sentence; RefusalCode = refusalCode;
        }
        public bool ReasonIsSentence { get; }
        public RefusalCode RefusalCode { get; }
        public IHierarchyNode Node { get; }
        public string Path { get; }
        public GroupDisposition Disposition { get; }
        public string Reason { get; }
        // Null for an unrecognised inspection-only group or non-group; listed unrecognised groups use Unclassified.
        public string Category { get; internal set; }
        public string Kind { get; internal set; }
        public BridgeKind Bridge { get; internal set; }
        // Unprotected-crossing crossbuck: its own group under Grade crossing whose LOD models are not parts.
        public bool Crossbuck { get; internal set; }
        public string PadMarkerId { get; internal set; }
        // Group moves as a whole, but enabling/disabling is refused to keep track marker registrations intact.
        public bool HoldsTrackMarkers { get; internal set; }
    }
    public static class SceneObjectCategories {
        public const string Stations = "Stations", Platform = "Platform", Lights = "Lights", Signs = "Signs", GradeCrossing = "Grade crossing", Bridge = "Bridge",
            StorageDisplay = "Storage display", Water = "Water", IndustryProps = "Industry props", LoadingDocks = "Loading docks", TracksideProps = "Trackside props", OtherProps = "Other props", Unclassified = "Unclassified";
        public const string RailBridges = "Rail bridges", RoadBridges = "Road bridges";
        public const string BridgeFamily = "Bridge", ConstructionFamily = "Bridge construction scenery";
        // Scene objects in group position with no model or function in the game.
        public static readonly IReadOnlyList<string> WithoutFunction = Array.AsReadOnly(new[] { "World/Large Scenery/Almond/Cube" });
    }
    public static class SceneObjectRules {
        public const string Family = "Scene object", ChildFamily = "Child object";
        public static bool InFamilies(string family) => family == Family || family == ChildFamily;
        public const string WorldRoot = "World";
        public const string MapLabels = "Map Labels", StationIcons = "Station Icons";
        public const string NoPhysicalPresence = "Objects without physical presence", RuntimeObject = "Objects the game creates while running",
            NativeMapData = "Native track spans, passenger stops, industries, native spawns, turntables, and other native map data", MapLabel = "Map labels",
            BuilderPhotoRig = "Builder photo rig", NoFunction = "Objects without a model or function in the game";
        // Visual effects (particles, VFX Graph fireflies) draw non-physical geometry and do not grant presence.
        public static readonly IReadOnlyList<string> EffectRenderers = Array.AsReadOnly(new[] { "UnityEngine.ParticleSystemRenderer", "UnityEngine.VFX.VFXRenderer" });
        // Colliders, lights, or non-effect renderers give an object physical presence.
        public static bool GivesPresence(string type, bool renderer, bool collider, bool light) => collider || light || (renderer && !EffectRenderers.Contains(type));
        // Game-spawned objects from Map.json; edited by the native map editor.
        public const string MapObject = "Game.MapObjectActivation";
        public const string WorldTransformer = "Helpers.WorldTransformer";
        public const string SetupDescriptor = "Game.Progression.SetupDescriptor";
        public const string Milepost = "Helpers.MilePost";
        public const string PhotoController = "RollingStock.BuilderPhotoController";
        public const string MapLabelComponent = "UI.Map.MapLabel";
        public const string AreaProgression = "Game.Progression.ProgressionEntityObjectController";
        public const string SystemObject = "Game systems, CTC and interlocking";
        public const string GroupContainsNativeData = "This group contains native map data. Edit the native objects in the Map Editor.";
        // Runtime world generators whose children are built dynamically (track, map-spawned objects, telegraph poles).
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
                if (current.Name == "Cube" &&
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

        // Separate construction controller references parts under an external RendererCuller with colliders; self-contained groups (e.g., Almond Bridge) keep group edits.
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
        // The rule that keeps everything below a child of World out of the list, or null when its objects are candidates.
        public static string CategoryExclusion(IHierarchyNode category) =>
            !category.Serialized || category.Components.Any(Generators.Contains) ? RuntimeObject : ScopeExclusion(category);
        public static IReadOnlyList<SceneObjectVerdict> Classify(IHierarchyNode world, ISceneEvidence evidence = null) {
            if (world == null) throw new ArgumentNullException(nameof(world));
            var verdicts = new List<SceneObjectVerdict>();
            foreach (var category in world.Children) {
                var categoryPath = world.Name + "/" + category.Name;
                var rule = CategoryExclusion(category);
                if (rule == null && GroupItself(category)) {
                    Candidate(category, categoryPath, verdicts);
                    continue;
                }
                foreach (var (root, path) in Roots(category, categoryPath)) {
                    if (rule != null) verdicts.Add(new SceneObjectVerdict(root, path, GroupDisposition.NotListed, rule));
                    else Candidate(root, path, verdicts);
                }
            }
            // Listed unrecognised groups fall back to Unclassified; unrecognised inspection-only groups keep Category null.
            foreach (var verdict in verdicts) {
                if (verdict.Category != null || (verdict.Disposition != GroupDisposition.Group && verdict.Disposition != GroupDisposition.InspectionOnly)) continue;
                var found = ClassOf(verdict.Node, verdict.Path, Family, false, evidence);
                if (found.Recognised || verdict.Disposition == GroupDisposition.Group) {
                    verdict.Category = found.Category;
                    verdict.Kind = found.Kind;
                }
            }
            return verdicts;
        }
        public static SceneClass ClassOf(IHierarchyNode node, string path, ISceneEvidence evidence = null) => ClassOf(node, path, Family, false, evidence);

        static SceneClass BridgeClass(BridgeKind bridge) {
            switch (bridge) {
                case BridgeKind.Rail: return SceneClassification.Class(SceneObjectCategories.Bridge, SceneObjectCategories.RailBridges);
                case BridgeKind.Road: return SceneClassification.Class(SceneObjectCategories.Bridge, SceneObjectCategories.RoadBridges);
                default: return null;
            }
        }

        // A classified row keeps the class its verdict holds; the trait rules need evidence only Classify has.
        public static SceneClass ClassOf(SceneObservation row, IHierarchyNode node, ISceneEvidence evidence = null) => row.Category != null ? SceneClassification.Class(row.Category, row.Kind)
            : BridgeClass(row.Bridge) ?? ClassOf(node, row.Identity.Path, row.Family, row.HolderPath != null || row.PatcherOwnedSpan, evidence);

        public const string TextSynchronizer = "Helpers.TextSynchronizer";
        public const string CircleMask = "Map.Runtime.MaskComponents.CircleMapMask";
        const string StorageSynchronizer = "Scenery.BulkIndustryStorageSynchronizer", Light = "UnityEngine.Light";
        public const string StationSigns = "Station signs", YardLimitSigns = "Yard limit signs", CtcSigns = "CTC signs";
        const string SpeedSigns = "Speed signs", TextSigns = "Text signs", PaintedSigns = "Painted signs", WhistleSigns = "Whistle signs", TextRenderer = "TMPro.TextMeshPro";

        public static bool LocationSign(IHierarchyNode node) => node.Components.Contains(RendererCuller)
            && node.Components.Contains(CircleMask) && !node.Components.Contains(Marker);

        static SceneClass OwnSign(IHierarchyNode node) {
            if (LocationSign(node)) return SceneClassification.Class(SceneObjectCategories.Signs, SceneClassification.LocationSigns);
            var own = node.Components;
            if (own.Contains(TextSynchronizer) && !String.IsNullOrWhiteSpace(node.SynchronizedText)) {
                if (!own.Contains(Marker) && !HoldsGroundMask(own)) return SceneClassification.Class(SceneObjectCategories.Signs, StationSigns);
                if (own.Contains(Marker) && node.MarkerType == "Generic" && own.Contains(RendererCuller) && !HoldsGroundMask(own)
                    && Int32.TryParse(node.SynchronizedText, NumberStyles.None, CultureInfo.InvariantCulture, out _))
                    return SceneClassification.Class(SceneObjectCategories.Signs, SpeedSigns);
            }
            return own.Contains(Marker) && node.MarkerType == "Generic" ? MarkerSign(node) : null;
        }
        // A visible track marker is a sign: with a text renderer its text is live, without one its face is painted.
        // A painted board that a grade crossing holds is that crossing's whistle board; elsewhere its words may tell its kind.
        internal static SceneClass MarkerSign(IHierarchyNode node) {
            var types = new HashSet<string>(StringComparer.Ordinal);
            Collect(node, types);
            if (!types.Any(t => t == RendererCuller || (t != null && t.EndsWith("Renderer", StringComparison.Ordinal) && !EffectRenderers.Contains(t)))) return null;
            var text = types.Contains(TextRenderer);
            if (!text && node.Parent != null && Crossing(node.Parent)) return SceneClassification.Class(SceneObjectCategories.Signs, WhistleSigns);
            return SceneClassification.Class(SceneObjectCategories.Signs, WordKind(node) ?? (text ? TextSigns : PaintedSigns));
        }
        // The one word rule: it sets only a sign's kind, where the properties left it loose, and never a category or an edit.
        // It reads the text the boards in the object's serialized subtree show and, only where they show none, their names;
        // each string is split into words at non-letters and case changes, and a kind needs all its words in one string.
        static readonly (string Kind, string[] Words)[] SignWords = {
            (StationSigns, new[] { "station", "sign" }), (YardLimitSigns, new[] { "yard", "limit" }), (CtcSigns, new[] { "ctc" }),
        };
        static readonly Regex WordBreak = new Regex("[^A-Za-z]+|(?<=[a-z])(?=[A-Z])", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        // Called only where a sign's kind is read: a painted or text marker, and the single-board rule.
        internal static string WordKind(IHierarchyNode node) {
            var texts = new List<string>();
            var names = new List<string>();
            Strings(node, texts, names);
            return WordKind(texts.Count != 0 ? texts : names);
        }
        static void Strings(IHierarchyNode node, List<string> texts, List<string> names) {
            if (!node.Serialized) return;
            var shown = node.ShownText;
            if (!String.IsNullOrWhiteSpace(shown)) texts.Add(shown);
            names.Add(node.Name);
            foreach (var child in node.Children) Strings(child, texts, names);
        }
        internal static string WordKind(IEnumerable<string> strings) {
            foreach (var s in strings) {
                var words = WordBreak.Split(s ?? "").Select(word => word.ToLowerInvariant().TrimEnd('s')).ToArray();
                var found = SignWords.FirstOrDefault(kind => kind.Words.All(words.Contains)).Kind;
                if (found != null) return found;
            }
            return null;
        }
        // A track marker holding a station prop (a flag stop placed as a marker) is a station building.
        static SceneClass StationMarker(IHierarchyNode node, string family, ISceneEvidence evidence) {
            if (family != SceneFamilies.TrackMarker || node == null || evidence == null) return null;
            var traits = SceneTraits.Of(node, evidence, relations: false);
            return traits.StationProp ? TraitRules.Station(traits) : null;
        }

        static SceneClass OwnClass(IHierarchyNode node) {
            var own = node.Components;
            if (own.Contains(CrossingController)) return SceneClassification.Class(SceneObjectCategories.GradeCrossing, null);
            if (own.Contains(LakeSurface)) return SceneClassification.Class(SceneObjectCategories.Water, SceneClassification.LakeSurfaces);
            return BridgeClass(BridgeOf(node)) ?? OwnSign(node);
        }

        static SceneClass FamilyClass(string family, bool crossingSpan) {
            var descriptor = FamilyDescriptors.ByName(family);
            if (descriptor == null) return null;
            if (descriptor.Id == FamilyId.TrackSpan)
                return SceneClassification.Class(crossingSpan ? SceneObjectCategories.GradeCrossing : SceneFamilies.TrackSpan, null);
            return descriptor.SceneCategory == null ? null : SceneClassification.Class(descriptor.SceneCategory, descriptor.SceneKind);
        }

        // A separate child object keeps its complex's category: on its own characteristics a piece of a building or bridge is
        // rarely what its complex is. It keeps its own kind only where its own class has that same category, as a yard limit
        // board split from a mixed sign group; otherwise it takes the complex's kind. Without a complex it keeps its own class.
        public static SceneClass SeparatePartClass(SceneClass complex, SceneClass own) => complex == null || own?.Category == complex.Category ? own : complex;

        // Category and kind come from the unpatched state, so no edit changes them and a mod object has its source's.
        // A grade crossing's kind is whether a crossing controller drives it: every object of a crossing shares its kind.
        public static SceneClass ClassOf(IHierarchyNode node, string path, string family, bool crossingSpan, ISceneEvidence evidence = null) {
            node = UnpatchedState.Of(node);
            var found = OwnOrFallbackClass(node, path, family, crossingSpan, evidence);
            if (found?.Category != SceneObjectCategories.GradeCrossing || found.Kind != null || node == null) return found;
            return SceneClassification.Class(SceneObjectCategories.GradeCrossing, Signalled(node) ? SceneClassification.ProtectedCrossings : SceneClassification.UnprotectedCrossings);
        }
        // Under a controller, or beside the one controller of a folder it may share (as OutlinerGrouping joins crossing parts).
        static bool Signalled(IHierarchyNode node) {
            for (var at = node; at != null; at = at.Parent)
                if (at.Components.Contains(CrossingController)) return true;
            var controllers = node.Parent?.Children.Where(child => child.Components.Contains(CrossingController)).Take(2).ToArray();
            return controllers?.Length == 1 && CrossingMayShareHolder(controllers[0]);
        }

        static SceneClass OwnOrFallbackClass(IHierarchyNode node, string path, string family, bool crossingSpan, ISceneEvidence evidence) {
            var certain = FamilyClass(family, crossingSpan) ?? StationMarker(node, family, evidence) ?? (node == null ? null : OwnClass(node));
            if (certain != null) return certain;
            var types = new HashSet<string>(StringComparer.Ordinal);
            if (node != null) Collect(node, types);
            var scenery = InFamilies(family);
            if (scenery && types.Contains(LogPond)) return SceneClassification.Class(SceneObjectCategories.StorageDisplay, SceneClassification.LogPonds);
            if (scenery && (types.Contains(StoragePile) || types.Contains(StorageSynchronizer))) return SceneClassification.Class(SceneObjectCategories.StorageDisplay, SceneClassification.StoragePiles);
            if (node != null && (node.Components.Contains(Light) || scenery && HoldsOnlyLights(node))) return TraitRules.Lights(SceneTraits.Of(node, evidence, relations: false));
            if (node != null && scenery) {
                var parent = node.Parent;
                if (parent != null && Unprotected(parent) && Crossbuck(node)) return SceneClassification.Class(SceneObjectCategories.GradeCrossing, null);
                var signs = node.Children.Where(child => child.Serialized).Select(OwnSign).ToArray();
                if (signs.Length != 0 && signs.All(sign => sign != null)) {
                    var kinds = signs.Select(sign => sign.Kind).Distinct().ToArray();
                    return SceneClassification.Class(SceneObjectCategories.Signs, kinds.Length == 1 ? kinds[0] : SceneClassification.OtherSigns);
                }
            }
            return SceneClassification.Fallback(node, family, node != null && scenery ? SceneTraits.Of(node, evidence) : null);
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

        // Runtime ops-data spans are not serialized and stay out of the inventory; serialized and patcher-added crossing spans enter it.
        public static bool SpanListed(bool serialized, bool patcherOwned, bool crossingHeld) => serialized || patcherOwned || crossingHeld;
        public const string CrossingCoverageRoot = "CrankyAnt Scene Patcher crossing coverage";
        // Track spans stay in the inventory for crossing coverage, but get no outliner row, marker or world selection candidate:
        // the modder reaches a detection span only through its controller's circuits.
        public static bool SpanWithoutRow(SceneObservation row) => row?.Family == SceneFamilies.TrackSpan;
        // Place folders sit beside AreaProgression peers; direct scenery objects (e.g., Almond Bridge) and copied parts are candidates themselves.
        static IEnumerable<(IHierarchyNode, string)> Roots(IHierarchyNode category, string categoryPath) {
            if (!category.Children.Any(child => child.Components.Contains(AreaProgression))) {
                foreach (var root in category.Children) yield return (root, categoryPath + "/" + root.Name);
                yield break;
            }
            foreach (var town in category.Children) {
                if (GroupItself(town) || town.PatcherOwned) { yield return (town, categoryPath + "/" + town.Name); continue; }
                foreach (var root in town.Children) yield return (root, categoryPath + "/" + town.Name + "/" + root.Name);
            }
        }
        // Direct child of World/Large Scenery with its own culler, controller, or physical presence is a group, not a place folder.
        static bool GroupItself(IHierarchyNode town) =>
            (Present(town) || town.Components.Any(type => Cullers.Contains(type) || type == ConstructionController)) && !town.HasFamily;
        const string TransformType = "UnityEngine.Transform";
        // Wrapper of multiple self-culled prefabs with only a Transform; single-prefab wrappers remain editable groups.
        public static bool GroupHolder(IHierarchyNode node) =>
            node != null && !node.HasFamily && node.Children.Count > 1 && node.Components.All(type => type == TransformType)
            && node.Children.All(child => !child.HasFamily && child.Components.Contains(RendererCuller));
        // Components anywhere in a group's serialized hierarchy that force inspection-only status.
        public sealed class Exclusion {
            internal Exclusion(string component, string kind, string reason, RefusalCode refusalCode, bool prefix = false) { Component = component; Kind = kind; Reason = reason; RefusalCode = refusalCode; Prefix = prefix; }
            public string Reason { get; }
            public RefusalCode RefusalCode { get; }
            public string Component { get; }
            public string Kind { get; }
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
        public const string MapIconReason = "This group contains a map icon, which the patcher can't move with the group.";
        public const string StationAgentReason = "This group can't be moved as a whole because it contains a station click spot. Edit station click spots in the Map Editor.";
        public const string CrossingPadReason = "This group can't be moved as a whole because it contains a crossing pad, which its track binding places. Edit its crossing pad in the Crossing pad marker family.";
        public const string SpawnPointReason = "This group can't be moved as a whole because it contains spawn points. Edit its spawn points individually in the Spawn point family.";
        // Disabling a group with track markers would deactivate the markers and drop their track registrations.
        public const string MarkerActivityRefusal = "This object contains track markers, so you can't enable or disable it. Disabling it would take its markers off the track.";
        public static bool HoldsTrackMarker(IHierarchyNode node) {
            if (node == null) return false;
            var types = new HashSet<string>(StringComparer.Ordinal);
            Collect(node, types);
            return types.Contains(Marker);
        }
        public const string ConstructionController = "Game.Mow.TrackConstructionScenery";
        public const string ConstructionOutsideBridge = "This group can't be moved as a whole because it contains a construction controller and isn't a supported rail bridge.";
        // Track-owned components cannot move with a bridge; TrackMarker and TrackRelativePosition move and keep their bindings.
        static readonly string[] MarkerComponents = { "Track.TrackMarker", "Track.TrackRelativePosition" };
        public static string TrackOwnedRefusal(IEnumerable<string> types) {
            var owned = (types ?? Enumerable.Empty<string>()).FirstOrDefault(type => type != null && !MarkerComponents.Contains(type) && (type.StartsWith("Track.", StringComparison.Ordinal) || type.StartsWith("AutoTrestle.", StringComparison.Ordinal)));
            return owned == null ? null : "This rail bridge contains the track-owned component " + owned + ", which belongs to the native track. The bridge can't be moved, enabled, or disabled.";
        }
        public const string CrossingController = "Track.Crossings.GradeCrossingController", PadBuilder = "Track.TrackCurveMeshBuilder", Marker = "Track.TrackMarker",
            RendererCuller = CullerTypes.RendererCuller, GroupHolderRule = "Objects that only hold other scene objects";
        public const string CrossbuckModels = "A crossbuck's models belong to its entry.";
        // Disambiguate crossbucks by crossing name, place (when crossing names collide), and pad marker ID.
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
        public static ISet<string> SharedCrossingNames(IEnumerable<string> crossbuckPaths) {
            var crossings = (crossbuckPaths ?? Enumerable.Empty<string>()).Where(path => path != null && path.LastIndexOf('/') > 0)
                .Select(path => path.Substring(0, path.LastIndexOf('/'))).Distinct(StringComparer.Ordinal);
            return new HashSet<string>(crossings.GroupBy(crossing => crossing.Substring(crossing.LastIndexOf('/') + 1), StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key), StringComparer.Ordinal);
        }
        // Reject padMarkerId on uniquely-pathed crossbucks so identity never carries two identifiers.
        public const string PadMarkerUnshared = "This crossbuck's path identifies it uniquely, so its target doesn't accept padMarkerId. " + WindowGuidance.RemovePadMarkerId;
        public static string PadMarkerRefusal(int crossbucksAtPath) =>
            crossbucksAtPath == 0 ? TargetIdentity.PadMarkerNotAccepted : crossbucksAtPath == 1 ? PadMarkerUnshared : null;
        static bool Protected(IHierarchyNode node) => node.Components.Contains(CrossingController);
        static bool Pad(IHierarchyNode node) => node.Components.Contains(PadBuilder);
        static bool MarkerObject(IHierarchyNode node) => node.Components.Contains(Marker);
        static bool Crossbuck(IHierarchyNode node) => !node.HasFamily && node.Components.Contains(RendererCuller);
        // Unprotected crossing: >=1 crossing pad and only whistle signs or crossbucks beside it.
        static bool Unprotected(IHierarchyNode node) =>
            node.Children.Any(Pad) && node.Children.All(child => Pad(child) || MarkerObject(child) || Crossbuck(child));
        static bool Crossing(IHierarchyNode node) => Protected(node) || Unprotected(node);
        // Single distinct pad marker ID across the crossing's pads, or null if missing/ambiguous.
        static string PadMarkerId(IHierarchyNode crossing) {
            var ids = crossing.Children.Where(Pad).Select(pad => pad.MarkerId).Where(id => !String.IsNullOrEmpty(id)).Distinct(StringComparer.Ordinal).ToArray();
            return ids.Length == 1 ? ids[0] : null;
        }
        const string RectangleMask = "Map.Runtime.MaskComponents.RectangleMapMask";
        static bool RoadStructure(IHierarchyNode node) => node.Components.Contains(RendererCuller) && node.Components.Contains(RectangleMask)
            && !node.Components.Contains(ConstructionController);
        // Controller and culler on the same root must enclose all construction targets.
        static bool OwnBridgeController(IHierarchyNode node) => node.Components.Contains(ConstructionController) && node.Components.Any(Cullers.Contains)
            && node.ConstructionTargets.All(target => Ancestors(target).Any(parent => Equals(parent, node)));
        // Edit rules read only this structural kind, never the category.
        static BridgeKind BridgeOf(IHierarchyNode node) => OwnBridgeController(node) || BridgeDeck(node) ? BridgeKind.Rail : RoadStructure(node) ? BridgeKind.Road : BridgeKind.None;
        // Plate girder deck: BoxCollider root with 5 mesh panels and 2 six-panel end sections.
        static bool BridgeDeck(IHierarchyNode node) {
            if (!node.Components.Contains("UnityEngine.BoxCollider") || node.Components.Any(type => type != TransformType && type != "UnityEngine.BoxCollider")) return false;
            var children = node.Children.Where(child => child.Serialized).ToArray();
            bool MeshPanel(IHierarchyNode child) => child.Components.Contains("UnityEngine.MeshRenderer") && child.Components.Contains("UnityEngine.MeshFilter") && !child.Children.Any(c => c.Serialized);
            bool EndSection(IHierarchyNode child) => child.Components.All(type => type == TransformType) && child.Children.Count(c => c.Serialized && MeshPanel(c)) == 6;
            return children.Length == 7 && children.Count(MeshPanel) == 5 && children.Count(EndSection) == 2;
        }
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
            // Keep a GroupHolder verdict so mods targeting it fail with a clear reason.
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
                    else verdicts.Add(new SceneObjectVerdict(child, at, GroupDisposition.Group, null) { Category = SceneObjectCategories.GradeCrossing, Kind = SceneClassification.UnprotectedCrossings, Crossbuck = true, PadMarkerId = pad });
                }
                return;
            }
            if (!Physical(node)) { verdicts.Add(new SceneObjectVerdict(node, path, GroupDisposition.NotListed, NoPhysicalPresence)); return; }
            // A bridge's kind comes from its unpatched state, like its category.
            var bridge = BridgeOf(UnpatchedState.Of(node));
            var excluded = FirstExclusion(node, bridge == BridgeKind.Rail ? ConstructionController : null);
            var reason = excluded?.Reason ?? (HasNativeDescendant(node) ? GroupContainsNativeData : null);
            var code = excluded != null ? excluded.RefusalCode : reason != null ? RefusalCode.Structure : RefusalCode.None;
            var verdict = reason == null ? new SceneObjectVerdict(node, path, GroupDisposition.Group, null)
                : new SceneObjectVerdict(node, path, GroupDisposition.InspectionOnly, reason, true, code);
            verdict.HoldsTrackMarkers = HoldsTrackMarker(node);
            verdict.Bridge = bridge;
            verdicts.Add(verdict);
        }
        // Ignore runtime-generated colliders (e.g., StoragePile builds colliders only near camera) so distance never changes listing.
        static bool Physical(IHierarchyNode node) => node.Serialized && (Present(node) || node.Children.Any(Physical));
        static bool HasNativeDescendant(IHierarchyNode node) =>
            node.Children.Any(child => child.Components.Any(NativeComponents.Contains) || HasNativeDescendant(child));
        // StoragePile renders instanced logs and builds colliders only near camera, so it counts as present despite no serialized renderer/collider.
        public const string StoragePile = "Scenery.Pile";
        public static string BulkKind(string type) => type == LogPond ? "log pond" : "storage pile";
        public static string BulkMembersRefusal(bool piles, bool ponds) =>
            piles && ponds ? "The game's storage pile and log pond members are unavailable. This group, its piles, and its log pond can't be moved, enabled, or disabled."
            : ponds ? "The game's log pond members are unavailable. This group and its log pond can't be moved, enabled, or disabled."
            : "The game's storage pile members are unavailable. This group and its piles can't be moved, enabled, or disabled.";
        // LogPond.ComputeLayout places logs at water height 0; capsule extents span X=width, Z=length+width, Y=+-radius.
        public static Tuple<double[], double[]> LogPondBox(double width, double length, double radius) =>
            Tuple.Create(new[] { 0.0, 0, 0 }, new[] { width / 2, radius, (Math.Max(length, 0) + width) / 2 });
        public static string StaticBatchRefusal(string lake) =>
            "The lake surface " + lake + " is part of a static batch. The game would keep drawing it at its old position, so this lake surface can't be moved.";
        // LogPond renders instanced logs without a serialized renderer or collider.
        public const string LogPond = "Scenery.LogPond";
        public const string LakeSurface = "LakePolygon";
        public static bool Present(IHierarchyNode node) => node.Physical || node.Components.Contains(StoragePile) || node.Components.Contains(LogPond);
        public const string AmbiguousParts = "Child objects with the same name and parent share a path", LodLevels = "LOD levels belong to the object with the LOD group",
            AnimatedParts = "Child objects the game moves while running", CullerOnlyChildren = "Child objects that only carry a simple culler";
        // Only SimpleCuller triggers CullerOnlyChild; RendererCuller marks editable prefab roots (lamps, crossbucks, signs).
        public const string SimpleCuller = CullerTypes.SimpleCuller, GameObjectCuller = CullerTypes.GameObjectCuller;
        public static readonly IReadOnlyList<string> Cullers = Array.AsReadOnly(new[] { SimpleCuller, RendererCuller, GameObjectCuller });
        // Hides culler-only wrappers inside a group while preserving top-level SimpleCuller roots (e.g., Sylva Culled).
        public static bool CullerOnlyChild(IHierarchyNode node) =>
            node != null && !Present(node) && node.Children.Count != 0 && node.Components.Contains(SimpleCuller);
        public const string CullerOnlyRefusal = "This path names an object that only carries a simple culler, which isn't an editable part. Edit its parts directly.";
        public static bool Resolves(PartVerdict verdict) => verdict?.Disposition == PartDisposition.Part || PartRefusal(verdict) != null;
        public const string BridgePartIsGrouped = "This path names a part of a rail bridge. Edit the bridge or select the part under it in the outliner.";
        public const string BridgeModelRefusal = "This path names a model of a rail bridge part. Edit the part that holds it.";
        public static Refusal PartRefusalDetail(PartVerdict verdict) => verdict?.Reason == CullerOnlyChildren ? new Refusal(RefusalCode.Parts, CullerOnlyRefusal)
            : verdict?.Reason == BridgeModelRefusal ? new Refusal(RefusalCode.Structure, BridgeModelRefusal) : null;
        public static string PartRefusal(PartVerdict verdict) => PartRefusalDetail(verdict)?.Detail;
        public const string GroupHolderRefusal = "This path names an object that only contains other groups, which isn't a group itself. Edit the groups inside it.";
        public static Refusal GroupRefusalDetail(SceneObjectVerdict verdict) => verdict?.Disposition == GroupDisposition.GroupHolder ? new Refusal(RefusalCode.Groups, GroupHolderRefusal) : null;
        public static Refusal GroupRefusalDetail(SceneObjectVerdict verdict, PartVerdict part) => part?.FormerBridgeGroup == true ? new Refusal(RefusalCode.Structure, BridgePartIsGrouped) : GroupRefusalDetail(verdict);
        public static string GroupRefusal(SceneObjectVerdict verdict) => GroupRefusalDetail(verdict)?.Detail;
        public static string GroupRefusal(SceneObjectVerdict verdict, PartVerdict part) => GroupRefusalDetail(verdict, part)?.Detail;
        public static bool ResolvesGroup(SceneObjectVerdict verdict) => verdict?.Disposition == GroupDisposition.Group || GroupRefusal(verdict) != null;
        public const string TopObjectRefusal = "This path names a group, not a part. Edit it as a group.";
        public static Refusal PartRefusalDetail(PartVerdict verdict, SceneObjectVerdict group) =>
            group?.Disposition == GroupDisposition.Group ? new Refusal(RefusalCode.WholeGroup, TopObjectRefusal) : PartRefusalDetail(verdict);
        public static string PartRefusal(PartVerdict verdict, SceneObjectVerdict group) => PartRefusalDetail(verdict, group)?.Detail;
        public static bool Resolves(PartVerdict verdict, SceneObjectVerdict group) => verdict?.Disposition == PartDisposition.Part || PartRefusal(verdict, group) != null;
        // Splits out-of-range parts from a group into separate parts when mapPosition is supplied.
        public static IReadOnlyList<PartVerdict> Parts(IEnumerable<SceneObjectVerdict> verdicts, Func<IHierarchyNode, IReadOnlyList<double>> mapPosition = null) {
            if (verdicts == null) throw new ArgumentNullException(nameof(verdicts));
            var found = new List<PartVerdict>();
            foreach (var group in verdicts.Where(v => v.Disposition == GroupDisposition.Group)) {
                var parts = new List<PartVerdict>();
                if (group.Bridge == BridgeKind.Rail && BridgeDeck(group.Node)) {
                    // Deck pieces that share a name share a path, so no target could single one out: excluded, as in Walk.
                    var shared = new HashSet<string>(group.Node.Children.GroupBy(c => c.Name, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key), StringComparer.Ordinal);
                    foreach (var child in group.Node.Children.Where(child => child.Serialized)) {
                        var path = group.Path + "/" + child.Name;
                        if (shared.Contains(child.Name)) {
                            parts.Add(new PartVerdict(child, path, group.Path, PartDisposition.NotListed, AmbiguousParts));
                            Walk(child, path, group.Path, AmbiguousParts, parts);
                            continue;
                        }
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
        // 373 m = diagonal of a 1920 x 1080 view looking straight down from 250 m strategy camera orbit distance.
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
        // Stops recursion on ScopeExclusion/non-serialized/LOD/existing-family; propagates rule on animated/shared-path.
        static void Walk(IHierarchyNode parent, string parentPath, string groupPath, string rule, List<PartVerdict> found) {
            var shared = new HashSet<string>(parent.Children.GroupBy(c => c.Name, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key), StringComparer.Ordinal);
            foreach (var child in parent.Children) {
                var path = parentPath + "/" + child.Name;
                if (rule != null) { found.Add(new PartVerdict(child, path, groupPath, PartDisposition.NotListed, rule)); Walk(child, path, groupPath, rule, found); continue; }
                var scope = ScopeExclusion(child);
                if (scope != null) { found.Add(new PartVerdict(child, path, groupPath, PartDisposition.NotListed, scope)); continue; }
                if (!child.Serialized) { found.Add(new PartVerdict(child, path, groupPath, PartDisposition.NotListed, RuntimeObject)); continue; }
                // Animated transforms move at runtime and would falsely mark the inventory stale if listed as parts.
                if (child.Animated || Animates(child.Components)) { found.Add(new PartVerdict(child, path, groupPath, PartDisposition.NotListed, AnimatedParts)); Walk(child, path, groupPath, AnimatedParts, found); continue; }
                if (shared.Contains(child.Name)) { found.Add(new PartVerdict(child, path, groupPath, PartDisposition.NotListed, AmbiguousParts)); Walk(child, path, groupPath, AmbiguousParts, found); continue; }
                if (child.LodLevel) { found.Add(new PartVerdict(child, path, groupPath, PartDisposition.NotListed, LodLevels)); continue; }
                if (child.HasFamily) { found.Add(new PartVerdict(child, path, groupPath, PartDisposition.ExistingFamily, null)); continue; }
                if (CullerOnlyChild(child)) { found.Add(new PartVerdict(child, path, groupPath, PartDisposition.NotListed, CullerOnlyChildren)); Walk(child, path, groupPath, null, found); continue; }
                // Ground masks have no renderer/collider/light but still shape terrain when moved.
                if (!Physical(child) && !HoldsGroundMask(child.Components)) { found.Add(new PartVerdict(child, path, groupPath, PartDisposition.NotListed, NoPhysicalPresence)); continue; }
                found.Add(new PartVerdict(child, path, groupPath, PartDisposition.Part, null));
                Walk(child, path, groupPath, null, found);
            }
        }
        // KeyValueBoolAnimator animates at runtime (Railroader 0.6.3); matches GroupWorld.AddDriven.
        public static readonly IReadOnlyList<string> Animators = Array.AsReadOnly(new[] { "RollingStock.Controls.KeyValueBoolAnimator" });
        public static bool Animates(IEnumerable<string> components) => components != null && components.Any(type => type != null && Animators.Contains(type));
        // Component fields referencing transforms driven every frame (Railroader 0.6.3, matches GroupWorld.AddDriven).
        public sealed class DrivenField {
            internal DrivenField(string component, string field) { Component = component; Field = field; }
            public string Component { get; }
            public string Field { get; }
        }
        public static readonly IReadOnlyList<DrivenField> DrivenFields = Array.AsReadOnly(new[] {
            new DrivenField("RollingStock.GaugeNeedle", "needle"), new DrivenField("Effects.LanternController", "filamentRenderer") });
        // Prepends the top scene object name before the relative part path.
        public static string PartName(string groupPath, string path) {
            if (groupPath == null || path == null || !path.StartsWith(groupPath + "/", StringComparison.Ordinal)) return path?.Substring(path.LastIndexOf('/') + 1);
            return groupPath.Substring(groupPath.LastIndexOf('/') + 1) + " / " + path.Substring(groupPath.Length + 1).Replace("/", " / ");
        }
        public const string PartCullingDependency = "Culling and colliders move with the part. A part moved outside the sphere of a culler above it keeps its own culling, and that culler keeps its radius.";
        public static string CullingUpdateFailure(string group) =>
            "The patcher couldn't update visibility for " + (String.IsNullOrEmpty(group) ? "moved parts" : "moved parts of " + group) + ". " + PatcherLog.ReportToAuthor;
        public static string LeftoverWrapper(string culler) => "Released visibility rules for game culler " + culler + "; another component replaced its handler; replacement handler retained";
        // Terrain and vegetation shaping masks under Map.Runtime.MaskComponents.
        public const string GroundMasks = "Map.Runtime.MaskComponents.";
        public static bool HoldsGroundMask(IEnumerable<string> components) => components != null && components.Any(type => type != null && type.StartsWith(GroundMasks, StringComparison.Ordinal));
        static Exclusion FirstExclusion(IHierarchyNode node, string allowedOnRoot) {
            var types = new HashSet<string>(StringComparer.Ordinal);
            foreach (var type in node.Components) if (type != null && type != allowedOnRoot) types.Add(type);
            foreach (var child in node.Children) Collect(child, types);
            return Exclusions.FirstOrDefault(e => types.Any(e.Matches));
        }
        // Ignore runtime objects so inspection-only reasons don't vary with camera distance.
        static void Collect(IHierarchyNode node, HashSet<string> types) {
            if (!node.Serialized) return;
            foreach (var type in node.Components) if (type != null) types.Add(type);
            foreach (var child in node.Children) Collect(child, types);
        }
    }

    public static class SceneObjectChecks {
        public const int ListLimit = 30;
        // Collapses verdicts exceeding listLimit to counts so debug logs stay readable.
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
