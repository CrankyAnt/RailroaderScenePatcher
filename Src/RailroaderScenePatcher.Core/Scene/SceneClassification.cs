// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Linq;

namespace RailroaderScenePatcher.Core.Scene {
    // The category and kind of a scene object. Category and kind come from the unpatched state, so no edit changes them
    // and a mod object has its source's.
    public static class SceneClassification {
        public const string TrackMarker = "Track marker";
        public const string SpawnPoint = SceneFamilies.SpawnPoint;
        public const string StarterPlacement = "Starter placement";
        public const string StationMapIcon = SceneFamilies.StationMapIcon;
        public const string Mileposts = "Mileposts";
        public const string LocationSigns = "Location signs";
        public const string OtherSigns = "Other signs";
        public const string ProtectedCrossings = "Crossings with signals";
        public const string UnprotectedCrossings = "Crossings without signals";
        public const string LakeSurfaces = "Lake surfaces";
        public const string StoragePiles = "Storage piles";
        public const string LogPonds = "Log ponds";
        public const string LocPrefix = "Loc:";

        public static SceneClass Class(string category, string kind) =>
            new SceneClass(category, kind, category != SceneObjectCategories.Unclassified);

        public static SceneClass ClassOf(IHierarchyNode node, string path, ISceneEvidence evidence = null) =>
            ClassOf(node, path, SceneObjectRules.Family, false, evidence);

        // A classified row keeps the class its verdict holds; the trait rules need evidence only Classify has.
        public static SceneClass ClassOf(SceneObservation row, IHierarchyNode node, ISceneEvidence evidence = null) {
            if (row.Category != null) return Class(row.Category, row.Kind);
            var crossingSpan = row.HolderPath != null || row.PatcherOwnedSpan;
            return BridgeClass(row.Bridge) ?? ClassOf(node, row.Identity.Path, row.Family, crossingSpan, evidence);
        }

        // A grade crossing's kind is whether a crossing controller drives it: every object of a crossing shares its kind.
        public static SceneClass ClassOf(
            IHierarchyNode node,
            string path,
            string family,
            bool crossingSpan,
            ISceneEvidence evidence = null) {
            node = UnpatchedState.Of(node);
            var found = OwnOrFallbackClass(node, family, crossingSpan, evidence);
            var crossingWithoutKind = found?.Category == SceneObjectCategories.GradeCrossing && found.Kind == null;
            if (!crossingWithoutKind || node == null) return found;
            var kind = CrossingStructure.Signalled(node) ? ProtectedCrossings : UnprotectedCrossings;
            return Class(SceneObjectCategories.GradeCrossing, kind);
        }

        // A separate child object keeps its complex's category: on its own characteristics a piece of a building or bridge is
        // rarely what its complex is. It keeps its own kind only where its own class has that same category, as a yard limit
        // board split from a mixed sign group; otherwise it takes the complex's kind. Without a complex it keeps its own class.
        public static SceneClass SeparatePartClass(SceneClass complex, SceneClass own) =>
            complex == null || own?.Category == complex.Category ? own : complex;

        // Name-free fallback: a visible generic track marker is a sign, a scene object goes through the trait rules.
        internal static SceneClass Fallback(IHierarchyNode node, string family, SceneTraits traits) {
            if (SceneFamilies.Parse(family) == FamilyId.TrackMarker) {
                return (node == null ? null : SceneSigns.MarkerSign(node)) ?? Class(TrackMarker, null);
            }
            return (traits == null ? null : TraitRules.Decide(traits).Class) ?? Class(SceneObjectCategories.Unclassified, null);
        }

        static SceneClass BridgeClass(BridgeKind bridge) => bridge switch {
            BridgeKind.Rail => Class(SceneObjectCategories.Bridge, SceneObjectCategories.RailBridges),
            BridgeKind.Road => Class(SceneObjectCategories.Bridge, SceneObjectCategories.RoadBridges),
            _ => null,
        };

        static SceneClass OwnOrFallbackClass(IHierarchyNode node, string family, bool crossingSpan, ISceneEvidence evidence) {
            var certain = FamilyClass(family, crossingSpan) ?? StationMarker(node, family, evidence);
            if (certain == null && node != null) certain = OwnClass(node);
            if (certain != null) return certain;
            var scenery = SceneObjectRules.InFamilies(family);
            var storage = scenery ? StorageClass(node) : null;
            if (storage != null) return storage;
            if (node == null) return Fallback(null, family, null);
            if (node.Components.Contains(SceneObjectRules.Light) || (scenery && HoldsOnlyLights(node))) {
                return TraitRules.Lights(SceneTraits.Of(node, evidence, relations: false));
            }
            if (!scenery) return Fallback(node, family, null);
            return HeldClass(node) ?? Fallback(node, family, SceneTraits.Of(node, evidence));
        }

        static SceneClass FamilyClass(string family, bool crossingSpan) {
            var descriptor = FamilyDescriptors.ByName(family);
            if (descriptor == null) return null;
            if (descriptor.Id == FamilyId.TrackSpan) {
                return Class(crossingSpan ? SceneObjectCategories.GradeCrossing : SceneFamilies.TrackSpan, null);
            }
            return descriptor.SceneCategory == null ? null : Class(descriptor.SceneCategory, descriptor.SceneKind);
        }

        // A track marker holding a station prop (a flag stop placed as a marker) is a station building.
        static SceneClass StationMarker(IHierarchyNode node, string family, ISceneEvidence evidence) {
            if (family != SceneFamilies.TrackMarker || node == null || evidence == null) return null;
            var traits = SceneTraits.Of(node, evidence, relations: false);
            return traits.StationProp ? TraitRules.Station(traits) : null;
        }

        static SceneClass OwnClass(IHierarchyNode node) {
            var own = node.Components;
            if (own.Contains(SceneObjectRules.CrossingController)) return Class(SceneObjectCategories.GradeCrossing, null);
            if (own.Contains(SceneObjectRules.LakeSurface)) return Class(SceneObjectCategories.Water, LakeSurfaces);
            return BridgeClass(BridgeStructure.KindOf(node)) ?? SceneSigns.OwnSign(node);
        }

        static SceneClass StorageClass(IHierarchyNode node) {
            if (node == null) return null;
            var types = SceneObjectRules.SerializedComponents(node);
            if (types.Contains(StorageDisplays.LogPond)) return Class(SceneObjectCategories.StorageDisplay, LogPonds);
            var pile = types.Contains(StorageDisplays.StoragePile) || types.Contains(StorageDisplays.StorageSynchronizer);
            return pile ? Class(SceneObjectCategories.StorageDisplay, StoragePiles) : null;
        }

        static bool HoldsOnlyLights(IHierarchyNode node) {
            if (node.Physical) return false;
            if (!node.Children.Any(child => child.Serialized && child.Components.Contains(SceneObjectRules.Light))) return false;
            return node.Children
                .Where(SceneObjectRules.Physical)
                .All(child => child.Components.Contains(SceneObjectRules.Light));
        }

        // A crossbuck beside an unprotected crossing's pads, or an object whose serialized children are all signs.
        static SceneClass HeldClass(IHierarchyNode node) {
            var parent = node.Parent;
            var crossbuck = parent != null && CrossingStructure.Unprotected(parent) && CrossingStructure.Crossbuck(node);
            if (crossbuck) return Class(SceneObjectCategories.GradeCrossing, null);
            var signs = node.Children
                .Where(child => child.Serialized)
                .Select(SceneSigns.OwnSign)
                .ToArray();
            if (signs.Length == 0 || signs.Any(sign => sign == null)) return null;
            var kinds = signs
                .Select(sign => sign.Kind)
                .Distinct()
                .ToArray();
            return Class(SceneObjectCategories.Signs, kinds.Length == 1 ? kinds[0] : OtherSigns);
        }
    }

    // A scene object's category and kind; Recognised is false for Unclassified.
    public sealed class SceneClass {
        internal SceneClass(string category, string kind, bool recognised = true) {
            Category = category;
            Kind = kind;
            Recognised = recognised;
        }

        public string Category { get; }
        public string Kind { get; }
        public bool Recognised { get; }

        public override string ToString() => Kind == null ? Category : $"{Category} / {Kind}";
    }
}
