// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;

namespace RailroaderScenePatcher.Core.Scene {
    // The category and kind the outliner lists an object under. Recognised is false when no rule recognised the object
    // and it took the category of last resort.
    public sealed class SceneClass {
        internal SceneClass(string category, string kind, bool recognised = true) { Category = category; Kind = kind; Recognised = recognised; }
        public string Category { get; }
        // The kind inside the category, or null for a category without kinds.
        public string Kind { get; }
        public bool Recognised { get; }
        public override string ToString() => Kind == null ? Category : Category + " / " + Kind;
    }

    // The families the inventory lists objects in, by their names: one place for the code that asks which family an
    // object is in. A family is the object's technical kind, which its edits follow.
    public static class SceneFamilies {
        public const string SceneObject = SceneObjectRules.Family, ChildObject = SceneObjectRules.ChildFamily, TrackMarker = "Generic track marker", Milepost = "Milepost", LocationSign = "Location sign",
            CrossingController = ObjectMarkingGeometry.ControllerFamily, CrossingPad = "Crossing pad marker", CrossingMast = ExistingEquipmentScene.MastFamily, CrossingBell = ExistingEquipmentScene.BellFamily,
            TrackSpan = FocusTarget.Span, Bridge = SceneObjectCategories.BridgeFamily, BridgeConstruction = SceneObjectCategories.ConstructionFamily,
            SpawnPoint = SpawnPoints.Family, StarterPlacement = StarterPlacements.Family, StationMapIcon = StationMapIconRules.Family;
        // The families of a crossing's own objects: its controller, its equipment and its detection spans.
        public static readonly IReadOnlyList<string> Crossing = Array.AsReadOnly(new[] { CrossingController, CrossingMast, CrossingBell, CrossingPad, TrackSpan });
        // Central conversion between serialized/display family names and FamilyId.
        public static string Name(FamilyId family) => family.ToFamilyName();
        public static FamilyId Parse(string family) {
            if (String.IsNullOrEmpty(family)) return FamilyId.None;
            switch (family) {
                case SceneObject: return FamilyId.SceneObject;
                case ChildObject: return FamilyId.ChildObject;
                case TrackMarker: return FamilyId.TrackMarker;
                case Milepost: return FamilyId.Milepost;
                case LocationSign: return FamilyId.LocationSign;
                case CrossingController: return FamilyId.CrossingController;
                case CrossingPad: return FamilyId.CrossingPad;
                case CrossingMast: return FamilyId.CrossingMast;
                case CrossingBell: return FamilyId.CrossingBell;
                case TrackSpan: return FamilyId.TrackSpan;
                case Bridge: return FamilyId.Bridge;
                case BridgeConstruction: return FamilyId.BridgeConstruction;
                case SpawnPoint: return FamilyId.SpawnPoint;
                case StarterPlacement: return FamilyId.StarterPlacement;
                case StationMapIcon: return FamilyId.StationMapIcon;
                case CrossingObjectScene.Family: return FamilyId.CrossingObject;
                default: return FamilyId.None;
            }
        }
        // The family of a track marker that neither a milepost nor a starter placement claims, by the game's marker
        // type: a crossing pad's marker is a Crossing pad marker, a Generic marker a Generic track marker. A marker of
        // another type, such as Signal, Crossing, Flare or PassengerStop, is not listed. A marker whose type could not be
        // read stays a Generic track marker, so the inventory shows it with the reason it cannot be edited.
        public static string OfMarker(string markerType, bool crossingPad) =>
            crossingPad ? CrossingPad : markerType == null || markerType == "Generic" ? TrackMarker : null;
    }

    // Category and kind fallback after the rules for characteristics and relationships, using the object's own name first.
    public static class SceneClassification {
        // The categories of the families whose objects are a kind of their own: each is named as its family, except
        // Starter placement, whose family is Starter placement marker, and Track marker, whose family is Generic track
        // marker.
        public const string TrackMarker = "Track marker", SpawnPoint = SceneFamilies.SpawnPoint, StarterPlacement = "Starter placement", StationMapIcon = SceneFamilies.StationMapIcon;
        // The category of the mileposts, which has no kinds.
        public const string Mileposts = "Mileposts";
        public const string LocationSigns = "Location signs", LocationMarkers = "Location markers", OtherSigns = "Other signs", SetupMarkers = "Setup markers";
        public const string ProtectedCrossings = "Crossings with signals", UnprotectedCrossings = "Crossings without signals";
        public const string LakeSurfaces = "Lake surfaces", StoragePiles = "Storage piles", LogPonds = "Log ponds";
        public const string LocPrefix = "Loc:";

        // One word rule: a word the game's names use for a kind of object, the category it stands for, and the kind
        // inside that category. A rule without a kind takes the object's type name (TypeName) as its kind, unless it
        // gives no kind at all (Kindless), as a milepost and a pavilion do.
        sealed class NameRule {
            internal NameRule(string pattern, string category, string kind = null, bool kindless = false) { Pattern = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant); Category = category; Kind = kind; Kindless = kindless; }
            internal readonly Regex Pattern; internal readonly string Category, Kind; internal readonly bool Kindless;
        }
        // In order: the first rule whose word the name holds decides. A crossing and a sign come first, because their
        // names also hold the word of what they stand at, as "Speed - Ela Bridge" and "Sign-Station" do.
        static readonly NameRule[] NameRules = {
            new NameRule(@"\bcrossing", SceneObjectCategories.GradeCrossing),
            new NameRule(@"\bmile\s*posts?\b", Mileposts, kindless: true),
            new NameRule(@"\b(speed(\s*sign)?|speedlimit)\b", SceneObjectCategories.Sign, "Speed signs"),
            new NameRule(@"\byard\s+limit\b", SceneObjectCategories.Sign, "Yard limits"),
            new NameRule(@"\b(station\s+signs?|sign[-_\s]*station)\b", SceneObjectCategories.Sign, "Station signs"),
            new NameRule(@"\bwhistle\b", SceneObjectCategories.Sign, "Whistle signs"),
            new NameRule(@"\bctc\b|\bcircuit\b.*\bsigns?\b|\bsigns?\b.*\bcircuit\b", SceneObjectCategories.Sign, "CTC signs"),
            new NameRule(@"\bsigns?\b", SceneObjectCategories.Sign, OtherSigns),
            new NameRule(@"\b(bridge|trestle|viaduct)\b", SceneObjectCategories.Bridge, kindless: true),
            new NameRule(@"\b(piles?|log\s+pond)\b", SceneObjectCategories.StorageDisplay),
            new NameRule(@"\b(truck|pickup)\b", SceneObjectCategories.RoadScenery),
            new NameRule(@"flag\s*stop\s*station\b", SceneObjectCategories.StationBuilding, "Flag stop stations"),
            new NameRule(@"\bdepot\b", SceneObjectCategories.StationBuilding, "Depots"),
            new NameRule(@"\bstation\b", SceneObjectCategories.StationBuilding, "Stations"),
            new NameRule(@"\bplatforms?\b", SceneObjectCategories.Platform),
            new NameRule(@"\b(roundhouse|turntable|tower|section\s+house|tool\s+house|engine\s+house|sand\s+house|water\s+tank|coaling)\b", SceneObjectCategories.RailroadServiceBuilding),
            new NameRule(@"\b(shade|spotlight|spot\s+light|lamps?|lanterns?|lights?)\b", SceneObjectCategories.Lights),
            new NameRule(@"\b(mine|mill|elevator|dealer|oil|coal|loader|quarry|tannery|lumber|factory|plant|warehouse|shed|supply|works)\b", SceneObjectCategories.IndustryBuilding),
            // A pavilion is an industry building of no kind of its own.
            new NameRule(@"\bpavilions?\b", SceneObjectCategories.IndustryBuilding, kindless: true),
        };
        static readonly Regex Ordinal = new Regex(@"(\s*\(\d+\)|(?<![xX])\s+\d+)\z"), Culled = new Regex(@"\s+culled\z", RegexOptions.IgnoreCase), Edge = new Regex(@"\A[\s\-:,&]+|[\s\-:,&]+\z"),
            Spaces = new Regex(@"\s{2,}");

        // A category and kind decided elsewhere, such as the category the inventory gave a top scene object.
        public static SceneClass Class(string category, string kind) => new SceneClass(category, kind, category != SceneObjectCategories.Unclassified);

        // The name of the kind of thing an object is, as the game names it: its own name without the number that tells
        // copies apart, without the mark of a culling group, and without the place it stands at. stripPlaces takes the
        // place names out of a name (ScenePlaces.StripPlaces); without it the place stays.
        public static string TypeName(string name, Func<string, string> stripPlaces = null) {
            if (String.IsNullOrWhiteSpace(name)) return null;
            var text = Culled.Replace(Ordinal.Replace(name.Trim(), ""), "");
            var stripped = stripPlaces == null ? text : stripPlaces(text);
            // A name that is only a place keeps it: it has no other word to go by.
            if (!String.IsNullOrWhiteSpace(stripped)) text = stripped;
            text = Spaces.Replace(Edge.Replace(Edge.Replace(text, ""), ""), " ");
            return text.Length == 0 ? null : text;
        }

        // What an object's own name says it is, or null when its name holds none of the words.
        public static SceneClass ByName(string name, Func<string, string> stripPlaces = null) {
            if (String.IsNullOrEmpty(name)) return null;
            var rule = RuleOf(name);
            return rule == null ? null : new SceneClass(rule.Category, rule.Kindless ? null : rule.Kind ?? KindOf(rule.Category, name, stripPlaces));
        }
        static NameRule RuleOf(string name) => String.IsNullOrEmpty(name) ? null : NameRules.FirstOrDefault(rule => rule.Pattern.IsMatch(name));
        // A grade crossing has no kinds by name: its kind comes from what it holds (signals or none).
        static string KindOf(string category, string name, Func<string, string> stripPlaces) {
            var kind = TypeName(name, stripPlaces);
            return category == SceneObjectCategories.GradeCrossing || String.Equals(category, kind, StringComparison.OrdinalIgnoreCase) ? null : kind;
        }

        internal static SceneClass Fallback(string name, IEnumerable<string> types, string family, IHierarchyNode node,
            Func<string, string> stripPlaces, string category = null) {
            if (category == null && name?.StartsWith(LocPrefix, StringComparison.Ordinal) == true) {
                var visible = types.Any(t => t == SceneObjectRules.RendererCuller || (t != null && t.EndsWith("Renderer", StringComparison.Ordinal) && !SceneObjectRules.EffectRenderers.Contains(t)));
                return visible ? Class(SceneObjectCategories.Sign, LocationSigns) : Class(TrackMarker, LocationMarkers);
            }

            var named = ByName(name, stripPlaces);
            if (category != null && named?.Category != category) named = null;
            category = category ?? named?.Category;
            if (named != null && (named.Kind != null && named.Kind != OtherSigns || RuleOf(name).Kindless)) return named;

            var familyId = SceneFamilies.Parse(family);
            if (node != null && familyId.IsSceneObjectGroup() && category != SceneObjectCategories.GradeCrossing) {
                var held = ByHeldNames(node, category, stripPlaces);
                if (held != null && (category == null || held.Kind != null)) return held;
            }
            return named ?? Class(category ?? (familyId == FamilyId.TrackMarker ? TrackMarker : SceneObjectCategories.Unclassified), null);
        }

        static SceneClass ByHeldNames(IHierarchyNode node, string category, Func<string, string> stripPlaces) {
            var votes = HeldNames(node).Select(name => ByName(name, stripPlaces)).Where(named => named != null
                && named.Category != SceneObjectCategories.GradeCrossing && (category == null || named.Category == category)).ToArray();
            if (votes.Length == 0) return null;
            if (category == null) {
                // Signs and lights are often attached to structures. Their names describe the holder only when
                // the held names give no structure category.
                var structures = votes.Where(named => named.Category != SceneObjectCategories.Lights && named.Category != SceneObjectCategories.Sign && named.Category != Mileposts).ToArray();
                if (structures.Length != 0) votes = structures;
            }
            var mostCommon = votes.GroupBy(named => named.Category).OrderByDescending(group => group.Count())
                .ThenBy(group => Array.FindIndex(NameRules, rule => rule.Category == group.Key)).First();
            var kind = mostCommon.Where(named => named.Kind != null).GroupBy(named => named.Kind).OrderByDescending(group => group.Count())
                .ThenBy(group => group.Key, StringComparer.OrdinalIgnoreCase).Select(group => group.Key).FirstOrDefault();
            return Class(mostCommon.Key, kind);
        }

        static IEnumerable<string> HeldNames(IHierarchyNode node) {
            foreach (var child in node.Children) {
                if (!child.Serialized) continue;
                yield return ModObjects.Plain(child.Name);
                foreach (var name in HeldNames(child)) yield return name;
            }
        }

        // An object below World/Large Scenery that is named as a structure, such as Almond Bridge or Alarka Signs: it
        // is no place of its own, though its name may hold one.
        public static bool NamesStructure(string name) => ByName(name) != null;
    }
}
