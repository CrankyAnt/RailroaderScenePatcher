// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using RailroaderScenePatcher.Core;
using UnityEngine;

namespace RailroaderScenePatcher {
    // Applies the scene object rules to loaded Unity objects. Inventory, target lookup and group edits share these decisions.
    internal static class NativeSceneObjects {
        const string Marker = SceneObjectRules.Marker, Span = "Track.TrackSpan", Crossing = CrossingCoverageScene.ComponentType,
            Milepost = MilepostScene.Component, ConstructionScenery = ConstructionSceneryScene.ComponentType,
            MastFamily = ExistingEquipmentScene.MastFamily, BellFamily = ExistingEquipmentScene.BellFamily;

        static Component Get(GameObject go, string type) => TrackMarkerWorld.Get(go, type);
        static HierarchyNode Facts(GameObject go) => new HierarchyNode(go.transform, driven);
        internal static IHierarchyNode ClassificationFacts(GameObject go) => go == null ? null : Facts(go);
        internal static string ScopeExclusion(GameObject go, bool starterPlacement = false) => SceneObjectRules.ScopeExclusion(Facts(go), starterPlacement);
        internal static bool StationIcon(GameObject go) => SceneObjectRules.StationIcon(Facts(go));
        static readonly Type constructionType = Native.Type(ConstructionScenery);
        static Dictionary<GameObject, GameObject> separateConstruction;
        static int constructionFrame = -1;
        static IReadOnlyDictionary<GameObject, GameObject> SeparateConstruction() {
            if (separateConstruction != null && constructionFrame == Time.frameCount) return separateConstruction;
            var found = new Dictionary<GameObject, GameObject>();
            if (constructionType != null)
                foreach (var controller in Resources.FindObjectsOfTypeAll(constructionType).OfType<Component>()) {
                    if (controller == null || !TrackMarkerWorld.Loaded(controller.gameObject)) continue;
                    if (SceneObjectRules.ControlledBridge(Facts(controller.gameObject)) is HierarchyNode root)
                        found[controller.gameObject] = root.Transform.gameObject;
                }
            constructionFrame = Time.frameCount;
            return separateConstruction = found;
        }
        internal static bool ConstructionSceneryForBridge(GameObject go) => go != null && SeparateConstruction().ContainsKey(go);
        internal static bool IsBridge(GameObject go) {
            if (go == null || ScopeExclusion(go) != null) return false;
            return ModObjectWorld.IsBridgeCopy(go) || (Get(go, BoardScene.CullerType) != null && SeparateConstruction().Values.Contains(go));
        }

        internal static string MarkerKind(Component marker) { try { return Convert.ToString(NativeInventory.Field(marker, "type"), CultureInfo.InvariantCulture); } catch { return null; } }
        // The markers a builder photo rig holds, read once per discovery.
        static HashSet<object> photoMarkers;
        static HashSet<object> PhotoMarkers(bool again = false) {
            if (photoMarkers != null && !again) return photoMarkers;
            var found = new HashSet<object>();
            try {
                var type = Native.Type(SceneObjectRules.PhotoController);
                if (type != null) foreach (var rig in Resources.FindObjectsOfTypeAll(type)) {
                    var held = rig == null ? null : NativeInventory.Field(rig, "marker") as Component;
                    if (held != null) found.Add(held);
                }
            } catch { }
            return photoMarkers = found;
        }
        // The car placements of the loaded setups as the last discovery read them. A single object observed later is
        // classified by them, as it takes the reference scan of that discovery. Setups that could not be read classify
        // no marker as a starter placement marker; every marker then carries a note that says so.
        static StarterSetups starters = new StarterSetups(null);
        static HashSet<Transform> starterHolders = new HashSet<Transform>();
        // Why the last discovery could not read the setups, or null: the Refresh reports it.
        internal static string StartersError => starters.Error;
        internal static void ReadStarters() {
            try { starters = TrackMarkerWorld.StarterSetups(); }
            catch (Exception e) { starters = StarterSetups.Unreadable(PatcherLog.Reason(e, useBaseException: true)); }
            starterHolders = new HashSet<Transform>(starters.Markers.OfType<Component>()
                .Where(marker => marker != null && marker.transform.parent != null).Select(marker => marker.transform.parent));
        }
        internal static string FamilyOf(Component c) {
            var type = c.GetType().FullName; var go = c.gameObject;
            if (!(c is Transform) && type != Milepost && type != SpawnPoints.Component && type != Marker && type != Span
                && type != Crossing && type != ExistingEquipmentScene.MastComponent && type != ExistingEquipmentScene.GateComponent
                && type != ExistingEquipmentScene.BellComponent && type != BoardScene.CullerType
                && type != ConstructionScenery && type != StationMapIconRules.Component) return null;
            var starter = type == Marker && starters.Use(c) == StarterUse.Used;
            if (SceneObjectRules.ScopeExclusion(Facts(go), starter) != null) return null;
            // A top scene object of the scene object rule, and a part of a listed group, is listed through its transform, and
            // so is the crossing object of a crossing without signals, which its outliner node stands for.
            if (c is Transform) return TransformGroupFamily(go) ?? (IsListedCrossing(go) ? CrossingObjectScene.Family : null);
            if (type == Milepost) return SceneFamilies.Milepost;
            if (type == SpawnPoints.Component) return SpawnPoints.Family;
            if (type == Marker) {
                // Kinds the inventory does not list: signals, map objects whose track anchor the native map editor owns, and
                // the builder photo marker. A milepost's marker is part of the Milepost row.
                var kind = MarkerKind(c);
                if (!BindingRules.Listed(kind, false, PhotoMarkers().Contains(c)) || Get(go, Milepost) != null) return null;
                // A car placement's reference also identifies the holder of its setup's markers.
                return starters.Family(c, SceneFamilies.OfMarker(kind, Get(go, SceneObjectRules.PadBuilder) != null), starterHolders.Contains(c.transform.parent));
            }
            // A span the game builds from the map's operations data is not serialized and stays with the native map
            // editor; the spans this patcher adds for a crossing are listed.
            if (type == Span) return SceneObjectRules.SpanListed(!Transient(c.transform, null), CrossingCoverageWorld.Owns(c),
                CrossingDeviceWorld.HolderOf(c) != null) ? SceneFamilies.TrackSpan : null;
            if (type == Crossing) return SceneFamilies.CrossingController;
            // A crossing mast is one entry: its light object. The gate on a child of that object is a part of the
            // entry and gets no row. A gate that stands on no light object stays visible as a mast that does not
            // conform, with its reason.
            if ((type == ExistingEquipmentScene.MastComponent || type == ExistingEquipmentScene.GateComponent || type == ExistingEquipmentScene.BellComponent) && NativeInventory.Parent(c, Crossing) != null) {
                if (type == ExistingEquipmentScene.BellComponent) return BellFamily;
                return type == ExistingEquipmentScene.GateComponent && CrossingDeviceWorld.OnLightObject(c.transform) ? null : MastFamily;
            }
            if (type == BoardScene.CullerType && IsBridge(go)) return SceneFamilies.Bridge;
            if (type == BoardScene.CullerType && SceneObjectRules.LocationSign(Facts(go))) return SceneFamilies.LocationSign;
            if (type == ConstructionScenery && ConstructionSceneryForBridge(go)) return SceneFamilies.BridgeConstruction;
            if (type == StationMapIconRules.Component && StationIcon(go)) return SceneFamilies.StationMapIcon;
            return null;
        }
        internal static void RefreshPhotoMarkers() => PhotoMarkers(true);
        internal static StarterReading StarterReading(Component marker, string kind, bool pad) => starters.Reading(marker, kind, pad);

        internal static bool IsCrossingObject(GameObject go) {
            if (go == null || !TrackMarkerWorld.Loaded(go) || ScopeExclusion(go) != null) return false;
            var controller = Native.Type(CrossingCoverageScene.ComponentType); var marker = Native.Type(TrackMarkerWorld.MarkerType);
            if ((controller != null && go.GetComponentInParent(controller) != null) || (marker != null && go.GetComponent(marker) != null)) return false;
            return ModObjectWorld.IsModObject(go) || CrossingObjectWorld.PadMarkers(go).Any();
        }
        // Whether the inventory lists the object as the crossing object of a crossing without signals: it holds a crossing
        // pad directly and is no listed group of its own. A mod object built from one holds its own pads.
        static bool IsListedCrossing(GameObject go) => IsCrossingObject(go) && CrossingObjectWorld.PadMarkers(go).Any() && TransformGroupFamily(go) == null;

        // A crossing without signals offers its crossing object through its complex.
        internal static bool OfferedOnlyByGroup(SceneObservation row) => row?.Family == CrossingObjectScene.Family;

        internal sealed class SceneComplex {
            internal GameObject Anchor { get; }
            internal ComplexKind Kind { get; }
            internal IReadOnlyList<(SceneObservation Row, bool Listed, bool Stands, bool ChoiceRoot)> Members { get; }
            internal SceneObservation WholeCrossing { get; }

            internal SceneComplex(GameObject anchor, ComplexKind kind, IReadOnlyList<(SceneObservation, bool, bool, bool)> members, SceneObservation wholeCrossing) {
                Anchor = anchor;
                Kind = kind;
                Members = members;
                WholeCrossing = wholeCrossing;
            }
        }

        internal static IEnumerable<SceneComplex> ComplexesOf(IReadOnlyList<SceneObservation> observations) {
            var all = observations.Where(row => !OfferedOnlyByGroup(row)).ToArray();
            var crossingObjects = observations.Where(OfferedOnlyByGroup).ToLookup(row => row.Handle);
            var roots = all.Select(IsComplexRoot).ToArray();

            // Crossings that share a holder use the original pad marker ID to tell their crossbucks and pads apart.
            var sharedPads = new HashSet<Tuple<GameObject, string>>(all.Where(row =>
                    SceneObjectRules.IsCrossbuck(row) && row.Identity.PadMarkerId != null && row.Handle is GameObject go && go != null && go.transform.parent != null)
                .Select(row => Tuple.Create(((GameObject)row.Handle).transform.parent.gameObject, row.Identity.PadMarkerId)));
            var splitCrossings = new HashSet<GameObject>(sharedPads.Select(pad => pad.Item1).Distinct().Where(CrossingObjectWorld.HasSeveralPads));
            if (!roots.Any(root => root) && !all.Any(row => row.Family == SceneFamilies.CrossingController ||
                    row.Family == SceneFamilies.BridgeConstruction || SceneObjectRules.IsCrossbuck(row))) yield break;

            object CrossingOf(SceneObservation row, GameObject go) {
                var crossbuck = SceneObjectRules.IsCrossbuck(row);
                if (!crossbuck && row.Family != SceneFamilies.CrossingPad) return null;
                var holder = go.transform.parent == null ? null : go.transform.parent.gameObject;
                if (holder == null) return null;
                var id = crossbuck ? row.Identity.PadMarkerId : row.OriginalPadMarkerId ?? row.MarkerId;
                return id != null && sharedPads.Contains(Tuple.Create(holder, id)) ? (object)Tuple.Create(holder, id) : holder;
            }

            var facts = all.Select((row, i) => {
                if (!(row.Handle is GameObject go) || go == null || row.SeparatePart) return null;
                var targets = row.Family == SceneFamilies.BridgeConstruction ? ConstructionTargets(go) : null;
                return new GroupObject(go, Above(go), row.Family == SceneFamilies.CrossingController, row.Family == SceneFamilies.TrackMarker,
                    row.Family == SceneFamilies.TrackSpan, roots[i], row.GroupPath != null, targets != null, targets, targets?.Select(Above), CrossingOf(row, go));
            }).ToArray();
            foreach (var group in Complexes.Of(facts)) {
                var root = group.Anchor as GameObject ?? (group.Anchor as Tuple<GameObject, string>)?.Item1;
                var members = group.Members.Select(i => {
                    var row = all[i];
                    var listed = group.Listed.Contains(i);
                    return (row, listed, i == group.Root, listed && ReferenceEquals(row.Handle, root) && OffersComplex(row.Family));
                }).ToArray();
                // A pad key can distinguish a whole crossing at a shared path. Only a group split by pad omits the crossing object.
                var crossing = root != null && group.Kind == ComplexKind.GradeCrossingSetup && !splitCrossings.Contains(root)
                    ? crossingObjects[root].FirstOrDefault(row => row.Position.Count == 3)
                    : null;
                yield return new SceneComplex(root, group.Kind, members, crossing);
            }
        }

        static bool IsComplexRoot(SceneObservation row) =>
            SceneObjectRules.InFamilies(row.Family) && row.GroupPath == null && row.Handle is GameObject go && go != null && IsTopObject(go);

        static bool OffersComplex(string family) =>
            family == SceneFamilies.SceneObject || family == SceneFamilies.CrossingController || family == SceneFamilies.BridgeConstruction;

        static IEnumerable<object> Above(GameObject go) {
            for (var parent = go == null ? null : go.transform.parent; parent != null; parent = parent.parent) yield return parent.gameObject;
        }

        // The targets of the construction controller's visibility switches.
        static GameObject[] ConstructionTargets(GameObject controller) {
            try {
                var scenery = Get(controller, ConstructionScenery);
                if (scenery == null) return Array.Empty<GameObject>();
                var found = new List<GameObject>();
                if (!(NativeInventory.Field(scenery, "entries") is IEnumerable entries)) return null;
                foreach (var entry in entries) {
                    if (entry == null || !(NativeInventory.Field(entry, "targets") is GameObject[] targets)) return null;
                    found.AddRange(targets.Where(target => target != null).Select(target => GroupWorld.HeldThrough(target) ?? target));
                }
                return found.Distinct().ToArray();
            } catch (Exception e) {
                SkipGroup(controller, "its construction targets could not be read: " + PatcherLog.Reason(e, useBaseException: true));
                return null;
            }
        }

        static readonly GroupSkips groupSkips = new GroupSkips(PatcherLog.Debug);
        static string GroupPath(GameObject root) => root == null ? null : root.scene.name + "/" + BoardScene.PathOf(root.transform);
        internal static void SkipGroup(GameObject root, string reason) => groupSkips.Skip(GroupPath(root), reason);
        internal static T ReadGroup<T>(GameObject root, Func<T> read) where T : class => groupSkips.Read(() => GroupPath(root), read);

        // The transforms of the top scene objects the scene object rule lists, in the family or as inspection only, and of the
        // parts of the listed groups.
        internal static IEnumerable<Component> ListedTransforms() =>
            Verdicts().Where(pair => pair.Key != null && TransformGroupFamily(pair.Key) != null).Select(pair => (Component)pair.Key.transform)
                .Concat(Parts().Select(part => (Component)part.transform)).Concat(CrossingObjects()).ToArray();
        // The crossing objects of the crossings without signals: the objects that hold the listed crossbucks.
        static IEnumerable<Component> CrossingObjects() =>
            Verdicts().Where(pair => pair.Key != null && pair.Value?.Crossbuck == true && pair.Key.transform.parent != null).Select(pair => pair.Key.transform.parent.gameObject)
                .Distinct().Where(IsListedCrossing).Select(go => (Component)go.transform).ToArray();

        internal static IEnumerable<(Transform, string)> RelatedTransforms(GameObject target) {
            // A top scene object or a part is observed through its transform; the families below it through their own components.
            var group = TransformGroupFamily(target);
            // A whole move of a crossing without signals moves its crossbucks and their parts: they take their new
            // observations too, with the crossing object itself.
            if (group == null && IsListedCrossing(target)) {
                yield return (target.transform, CrossingObjectScene.Family);
                foreach (var below in target.GetComponentsInChildren<Transform>(true)) {
                    if (below == target.transform) continue;
                    var held = TransformGroupFamily(below.gameObject);
                    if (held != null) yield return (below, held);
                    else if (IsPart(below.gameObject)) yield return (below, SceneObjectRules.ChildFamily);
                }
            }
            if (group != null) {
                yield return (target.transform, group);
                // An edit of a top scene object or a part moves or switches every part below it with it: those parts are
                // entries of their own, and they take their new observations too, so the edit's own consequence never
                // reads as a change by another hand.
                foreach (var below in target.GetComponentsInChildren<Transform>(true))
                    if (below != target.transform && IsPart(below.gameObject)) yield return (below, SceneObjectRules.ChildFamily);
            }
        }

        // The rule's verdicts for every loaded World root. They are read again after Invalidate, which a whole discovery
        // calls, and when the loaded scenes, their World roots or the objects down to the top scene objects change; a change
        // deeper inside a group waits for the next whole discovery.
        static Dictionary<GameObject, SceneObjectVerdict> verdicts;
        // The part rule's verdicts for the scene objects below the listed top scene objects, read with the group verdicts.
        static Dictionary<GameObject, PartVerdict> partVerdicts = new Dictionary<GameObject, PartVerdict>();
        static Dictionary<GameObject, bool> crossingMembership = new Dictionary<GameObject, bool>();
        static Dictionary<GameObject, GameObject> membershipRoots = new Dictionary<GameObject, GameObject>();
        static ILookup<GameObject, GameObject> rangeParts = Enumerable.Empty<GameObject>().ToLookup(part => part);
        // A scene patch records membership apart from the map's verdict. Reclassifying the hierarchy still reads that
        // verdict from the map positions, so removing the modification can restore it.
        sealed class Membership {
            internal Membership(bool separate) { Separate = separate; }
            internal readonly bool Separate;
        }
        static readonly ConditionalWeakTable<GameObject, Membership> membershipOverrides = new ConditionalWeakTable<GameObject, Membership>();
        static string verdictKey;
        static int verdictFrame = -1;
        // A refresh rebuilds the hierarchy verdicts. The same loaded transform keeps the placement the map gave it.
        static readonly ConditionalWeakTable<Transform, double[]> mapPositions = new ConditionalWeakTable<Transform, double[]>();
        static IReadOnlyList<double> MapPosition(IHierarchyNode node) {
            var position = mapPositions.GetValue(((HierarchyNode)node).Transform, transform => {
                var at = NativeInventory.MapPosition(transform);
                return new[] { (double)at.x, at.y, at.z };
            });
            return position.All(value => !Double.IsNaN(value) && !Double.IsInfinity(value)) ? position : null;
        }
        // The transforms the game animates below the loaded World roots, read with the verdicts.
        static HashSet<Transform> driven = new HashSet<Transform>();
        internal static void Invalidate() { verdicts = null; verdictKey = null; separateConstruction = null; }
        internal static IReadOnlyDictionary<GameObject, SceneObjectVerdict> Verdicts() {
            // One check of the hierarchy per frame serves every question asked in it.
            if (verdicts != null && verdictFrame == Time.frameCount) return verdicts;
            verdictFrame = Time.frameCount;
            var worlds = new List<GameObject>();
            var key = new System.Text.StringBuilder();
            for (var i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++) {
                var scene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                if (!scene.IsValid() || !scene.isLoaded) continue;
                key.Append(scene.handle).Append(':');
                foreach (var root in scene.GetRootGameObjects())
                    if (root != null && Get(root, SceneObjectRules.WorldTransformer) != null) { worlds.Add(root); Signature(root.transform, 0, key); }
                key.Append(';');
            }
            var text = key.ToString();
            if (verdicts != null && verdictKey == text) return verdicts;
            var found = new Dictionary<GameObject, SceneObjectVerdict>();
            var parts = new Dictionary<GameObject, PartVerdict>();
            var crossings = new Dictionary<GameObject, bool>();
            var roots = new Dictionary<GameObject, GameObject>();
            var drivenNow = new HashSet<Transform>();
            var togglesNow = new HashSet<GameObject>();
            foreach (var world in worlds) AddDriven(world.transform, drivenNow);
            foreach (var world in worlds) {
                var classified = SceneObjectRules.Classify(new HierarchyNode(world.transform, drivenNow));
                foreach (var verdict in classified) found[((HierarchyNode)verdict.Node).Transform.gameObject] = verdict;
                // A group whose parts cannot be read keeps its root entry without parts; one developer diagnostic line
                // says so.
                foreach (var group in classified.Where(v => v.Disposition == GroupDisposition.Group)) {
                    var topObject = ((HierarchyNode)group.Node).Transform;
                    if (pickableToggle != null && topObject.GetComponentsInChildren(pickableToggle, true).Length != 0) togglesNow.Add(topObject.gameObject);
                    groupSkips.ReadParts(() => GroupPath(topObject.gameObject), () => {
                        foreach (var part in SceneObjectRules.Parts(new[] { group }, MapPosition)) {
                            var go = ((HierarchyNode)part.Node).Transform.gameObject;
                            parts[go] = part;
                            if (part.Disposition != PartDisposition.NotListed && !SceneObjectRules.StaysInPlace(part.Node)) roots[go] = topObject.gameObject;
                        }
                    });
                }
                foreach (var holder in classified.Where(v => v.Crossbuck).Select(v => ((HierarchyNode)v.Node).Transform.parent).Distinct())
                    ReadCrossingMembership(holder, holder.Cast<Transform>().Where(child => found.TryGetValue(child.gameObject, out var verdict) && verdict.Crossbuck), crossings, roots, drivenNow);
                var crossingType = Native.Type(Crossing);
                if (crossingType != null)
                    foreach (var controller in world.GetComponentsInChildren(crossingType, true).OfType<Component>())
                        if (controller != null && ScopeExclusion(controller.gameObject) == null)
                            ReadCrossingMembership(controller.transform, controller.GetComponentsInChildren<Transform>(true).Where(child => child != controller.transform &&
                                child.GetComponents<Component>().Any(IsCrossingEquipment)), crossings, roots, drivenNow);
            }
            verdictKey = text; partVerdicts = parts; crossingMembership = crossings; driven = drivenNow; toggleRoots = togglesNow;
            membershipRoots = roots; rangeParts = roots.ToLookup(pair => pair.Value, pair => pair.Key);
            sharedCrossingNames = SceneObjectRules.SharedCrossingNames(found.Values.Where(v => v.Disposition == GroupDisposition.Group && v.Crossbuck).Select(v => v.Path));
            return verdicts = found;
        }
        static bool IsCrossingEquipment(Component component) {
            if (component == null || component is Transform) return false;
            var family = FamilyOf(component);
            return family == MastFamily || family == BellFamily;
        }
        static void ReadCrossingMembership(Transform root, IEnumerable<Transform> eligible, Dictionary<GameObject, bool> crossings,
            Dictionary<GameObject, GameObject> roots, HashSet<Transform> drivenNow) {
            groupSkips.ReadParts(() => GroupPath(root.gameObject), () => {
                var parts = eligible.Where(child => !Transient(child, root)).Select(child => new HierarchyNode(child, drivenNow)).ToArray();
                var members = SceneObjectRules.GroupMembers(parts, MapPosition);
                foreach (var part in parts) {
                    var go = part.Transform.gameObject;
                    crossings[go] = members.Contains(part);
                    roots[go] = root.gameObject;
                }
            });
        }
        // The crossing names that crossings at two or more paths hold, read with the verdicts, so that a crossbuck's
        // entry name adds its crossing's place (SceneObjectRules.CrossbuckName).
        static ISet<string> sharedCrossingNames = new HashSet<string>();
        internal static ISet<string> SharedCrossingNames() { Verdicts(); return sharedCrossingNames; }
        // The listed top scene objects that hold a pickable toggle at any depth, read once with the verdicts: only their entries
        // read the toggles, key-value objects and name texts they own (NativeInventory.InteractiveBindings).
        static readonly Type pickableToggle = Native.Type(CommandBand.PickableToggle);
        static HashSet<GameObject> toggleRoots = new HashSet<GameObject>();
        internal static bool HoldsToggles(GameObject root) { if (root == null) return false; Verdicts(); return toggleRoots.Contains(root); }
        internal static PartVerdict PartVerdictOf(GameObject go) { if (go == null) return null; Verdicts(); return partVerdicts.TryGetValue(go, out var verdict) ? verdict : null; }
        // Whether the object is a top scene object for world marking: a listed top scene object, or an
        // inspection-only one that has a category. The inventory objects below it are the group's objects.
        static bool IsTopObject(GameObject go) {
            var verdict = VerdictOf(go);
            return verdict != null && (verdict.Disposition == GroupDisposition.Group || (verdict.Disposition == GroupDisposition.InspectionOnly && verdict.Category != null));
        }
        internal static bool IsPart(GameObject go) => PartVerdictOf(go)?.Disposition == PartDisposition.Part;
        // The listed parts of the listed top scene objects, for the inventory.
        static IEnumerable<GameObject> Parts() { Verdicts(); return partVerdicts.Where(pair => pair.Key != null && pair.Value.Disposition == PartDisposition.Part).Select(pair => pair.Key).ToArray(); }
        internal static bool ResolvesGroup(GameObject go) => SceneObjectRules.ResolvesGroup(VerdictOf(go)) || PartVerdictOf(go)?.FormerBridgeGroup == true;
        internal static bool ResolvesPart(GameObject go) => SceneObjectRules.Resolves(PartVerdictOf(go), VerdictOf(go));

        internal static GameObject CrossingOfCrossbuck(GameObject go) {
            if (go == null || VerdictOf(go)?.Crossbuck != true || go.transform.parent == null) return null;
            var crossing = go.transform.parent.gameObject;
            return IsCrossingObject(crossing) ? crossing : null;
        }
        // The listed top scene object a part stands in, or null.
        internal static GameObject TopObjectOf(GameObject part) {
            if (part == null) return null;
            for (var t = part.transform.parent; t != null; t = t.parent) if (VerdictOf(t.gameObject)?.Disposition == GroupDisposition.Group) return t.gameObject;
            return null;
        }
        // The identity of the objects from World down to the top scene objects: World, its holders, the objects for each place below
        // World/Large Scenery and the candidates below them.
        // Objects below the candidates, such as the children of a crossing holder, are read again at the next whole discovery.
        static void Signature(Transform t, int depth, System.Text.StringBuilder key) {
            key.Append(t.GetInstanceID()).Append(',');
            if (depth >= 3) return;
            for (var i = 0; i < t.childCount; i++) Signature(t.GetChild(i), depth + 1, key);
            key.Append('/');
        }
        // Each candidate of the rule and each scene object below a listed top scene object, as its scene path with its verdict,
        // for the debug summary (SceneObjectChecks.Summary) that compares the listed and unlisted top scene objects and parts.
        internal static IEnumerable<KeyValuePair<string, string>> Report() =>
            Verdicts().Select(p => new KeyValuePair<string, string>(p.Key.scene.name + "/" + p.Value.Path,
                (p.Value.Disposition == GroupDisposition.Group ? "Listed as a group" : p.Value.Disposition == GroupDisposition.InspectionOnly ? "Listed for inspection only" : p.Value.Disposition == GroupDisposition.ExistingFamily ? ExistingFamilyReport(p.Key) : "No group row in the outliner. The patcher offers no group edits for this object") +
                Reason(p.Value.Reason) + (p.Value.Category == null ? "" : ". Category: " + p.Value.Category + (p.Value.Subcategory == null ? "" : " / " + p.Value.Subcategory))))
                .Concat(partVerdicts.Where(p => p.Key != null).Select(p => new KeyValuePair<string, string>(p.Key.scene.name + "/" + p.Value.Path,
                    (p.Value.Disposition == PartDisposition.Part ? "Listed as a part" : p.Value.Disposition == PartDisposition.ExistingFamily ? ExistingFamilyReport(p.Key, true) : "Not listed as a part") +
                    Reason(p.Value.Reason))));
        // The same candidates and parts for the inventory (ICheckedObjectsScene): null for an object that is listed, as a
        // group, for inspection only, as a part or through its own object family, otherwise the rule's reason.
        internal static IEnumerable<string> Checks() =>
            Verdicts().Values.Select(v => v.Disposition == GroupDisposition.Group || v.Disposition == GroupDisposition.InspectionOnly || v.Disposition == GroupDisposition.ExistingFamily ? null : v.Reason ?? v.Disposition.ToString())
                .Concat(partVerdicts.Where(p => p.Key != null).Select(p => p.Value.Disposition == PartDisposition.NotListed ? p.Value.Reason ?? p.Value.Disposition.ToString() : null)).ToArray();
        static string ExistingFamilyReport(GameObject go, bool inGroup = false) =>
            (inGroup ? "Moves with its group. Listed for inspection and supported edits through its own object family instead of as a part. Gets its own outliner row, except for native track spans, which have no row. Object family: " :
                "Listed for inspection and supported edits through its existing object family instead of as a group. Gets its own outliner row, except for native track spans, which have no row. Object family: ") + String.Join(", ",
            go.GetComponents<Component>().Where(c => c != null && !(c is Transform)).Select(FamilyOf).Where(f => f != null).Distinct().OrderBy(f => f, StringComparer.Ordinal));
        // A reason that is a sentence keeps one full stop before the clause that follows it.
        static string Reason(string reason) => reason == null ? "" : ". Reason: " + reason.TrimEnd('.');
        internal static SceneObjectVerdict VerdictOf(GameObject go) => go != null && Verdicts().TryGetValue(go, out var verdict) ? verdict : null;
        // The family an inspection-only candidate of the rule is listed under, or null when the rule lists none. A listed
        // part stands in the family of its group.
        static string TransformGroupFamily(GameObject go) {
            var verdict = VerdictOf(go);
            if (verdict == null) return IsPart(go) ? SceneObjectRules.ChildFamily : null;
            if (verdict.Disposition == GroupDisposition.Group) return SceneObjectRules.Family;
            return verdict.Disposition == GroupDisposition.InspectionOnly ? SceneObjectRules.Family : null;
        }
        internal static GameObject MembershipRoot(GameObject part) {
            if (part == null) return null;
            Verdicts();
            return membershipRoots.TryGetValue(part, out var root) ? root : null;
        }
        internal static IEnumerable<GameObject> RangeParts(GameObject root) => rangeParts[root];
        internal static bool? PartMembership(GameObject part) =>
            part != null && membershipOverrides.TryGetValue(part, out var recorded) ? recorded.Separate : (bool?)null;
        internal static void RecordPartMembership(GameObject part, bool? separate) {
            membershipOverrides.Remove(part);
            if (separate.HasValue) membershipOverrides.Add(part, new Membership(separate.Value));
        }
        static bool? SeparateBranch(GameObject go) {
            var verdict = PartVerdictOf(go);
            return PartMembership(go) ?? (verdict != null && verdict.Disposition != PartDisposition.NotListed ? verdict.Separate :
                crossingMembership.TryGetValue(go, out var member) ? !member : (bool?)null);
        }
        internal static bool IsSeparatePart(GameObject go) => go != null && (PartMembership(go) ??
            (PartVerdictOf(go)?.Separate == true || crossingMembership.TryGetValue(go, out var member) && !member));
        internal static bool SeparateFrom(Transform root, Transform part) {
            for (var t = part; t != null && t != root; t = t.parent) {
                var separate = SeparateBranch(t.gameObject);
                if (separate.HasValue) return separate.Value;
            }
            return false;
        }

        // The listed crossbucks at a hierarchy path, each with the marker ID of its crossing's pad. Several stand at one
        // path where crossings share it, as the three crossings below World/Roads Bryson/Old River Rd do.
        internal static IReadOnlyList<KeyValuePair<object, string>> Crossbucks(string scene, string path) =>
            BoardScene.LoadedAt(scene, path).Where(g => TrackMarkerWorld.Loaded(g) && VerdictOf(g) is SceneObjectVerdict v && v.Disposition == GroupDisposition.Group && v.Crossbuck)
                .Select(g => new KeyValuePair<object, string>(g, VerdictOf(g).PadMarkerId)).ToArray();
        // The pad marker ID a crossbuck's target carries: only where other crossbucks share its path, so its path alone
        // does not name it. Null for every other object.
        internal static string TargetPadMarkerId(GameObject go) {
            var verdict = VerdictOf(go);
            return verdict == null || !verdict.Crossbuck || Crossbucks(go.scene.name, BoardScene.PathOf(go.transform)).Count < 2 ? null : verdict.PadMarkerId;
        }
        // The rule's view of one loaded object; components and children are read once.
        sealed class HierarchyNode : IHierarchyNode {
            internal readonly Transform Transform;
            readonly HashSet<Transform> driven;
            string[] components; IHierarchyNode[] children; bool physical; bool? family, lod;
            // Read only for the objects below a listed top scene object.
            public bool LodLevel => lod ?? (lod = IsLodLevel(Transform)).Value;
            // Every renderer at and below the object is one a LOD group on an object above it switches.
            static bool IsLodLevel(Transform t) {
                LODGroup holder = null;
                for (var up = t.parent; up != null && holder == null; up = up.parent) holder = up.GetComponent<LODGroup>();
                if (holder == null) return false;
                var levels = new HashSet<Renderer>(holder.GetLODs().SelectMany(level => level.renderers ?? new Renderer[0]).Where(r => r != null));
                var own = t.GetComponentsInChildren<Renderer>(true).Where(r => r != null && SceneObjectRules.GivesPresence(r.GetType().FullName, true, false, false)).ToArray();
                return own.Length != 0 && own.All(levels.Contains);
            }
            internal HierarchyNode(Transform transform, HashSet<Transform> driven) { Transform = transform; this.driven = driven; }
            public string Name => Transform.name;
            public IHierarchyNode Parent => Transform.parent == null ? null : new HierarchyNode(Transform.parent, driven);
            public bool DirectionalLight => Transform.GetComponents<Light>().Any(light => light.type == LightType.Directional);
            public bool Collider => Transform.GetComponent<Collider>() != null;
            public bool PatcherOwned => ModObjectWorld.IsModObject(Transform.gameObject);
            public override bool Equals(object obj) => obj is HierarchyNode node && Transform == node.Transform;
            public override int GetHashCode() => Transform.GetHashCode();
            public IReadOnlyList<IHierarchyNode> ConstructionTargets {
                get {
                    var targets = NativeSceneObjects.ConstructionTargets(Transform.gameObject);
                    return targets == null ? Array.Empty<IHierarchyNode>() : targets.Select(target => (IHierarchyNode)new HierarchyNode(target.transform, driven)).ToArray();
                }
            }
            void Read() {
                if (components != null) return;
                var own = Transform.GetComponents<Component>();
                components = own.Where(c => c != null).Select(c => c.GetType().FullName).ToArray();
                // A visual effect, such as the fireflies under World/Environment Effects, has a renderer but nothing a
                // track change can run into: it gives no physical presence.
                physical = own.Any(c => c != null && SceneObjectRules.GivesPresence(c.GetType().FullName, c is Renderer, c is Collider, c is Light));
            }
            public IReadOnlyList<string> Components { get { Read(); return components; } }
            public bool Physical { get { Read(); return physical; } }
            // Read only where the rule asks: for candidates and the children of crossings.
            public bool HasFamily => family ?? (family = Transform.GetComponents<Component>().Any(c => c != null && !(c is Transform) && FamilyOf(c) != null)).Value;
            public bool Serialized => (Transform.gameObject.hideFlags & HideFlags.DontSave) == 0;
            public bool Animated => driven.Contains(Transform);
            public string MarkerId {
                get {
                    var marker = Transform.GetComponents<Component>().FirstOrDefault(c => c != null && c.GetType().FullName == SceneObjectRules.Marker);
                    try { return marker == null ? null : CrossingObjectWorld.OriginalMarkerId(marker); } catch { return null; }
                }
            }
            public string MarkerType {
                get {
                    var marker = Get(Transform.gameObject, Marker);
                    return marker == null ? null : MarkerKind(marker);
                }
            }
            public string SynchronizedText {
                get {
                    var text = Get(Transform.gameObject, SceneObjectRules.TextSynchronizer);
                    try { return text == null ? null : NativeInventory.Field(text, "text") as string; }
                    catch { return null; }
                }
            }
            public int? Layer => Transform.gameObject.layer;
            public IReadOnlyList<IHierarchyNode> Children {
                get {
                    if (children == null) { children = new IHierarchyNode[Transform.childCount]; for (var i = 0; i < children.Length; i++) children[i] = new HierarchyNode(Transform.GetChild(i), driven); }
                    return children;
                }
            }
        }

        // A gauge, lantern or clock controller can name a separate transform it moves.
        static readonly Tuple<Type, FieldInfo>[] drivenFields = SceneObjectRules.DrivenFields
            .Select(d => { var type = Native.Type(d.Component); return Tuple.Create(type, type?.GetField(d.Field, Native.Flags)); })
            .Where(d => d.Item1 != null && d.Item2 != null && typeof(Component).IsAssignableFrom(d.Item2.FieldType)).ToArray();
        // A component of SceneObjectRules.Animators, such as the KeyValueBoolAnimator of a stall's doors,
        // animates the object it stands on.
        static readonly Type[] animators = SceneObjectRules.Animators.Select(Native.Type).Where(type => type != null).ToArray();
        static void AddDriven(Transform world, HashSet<Transform> found) {
            foreach (var type in animators)
                foreach (var animator in world.GetComponentsInChildren(type, true)) if (animator is Component c && c != null) found.Add(c.transform);
            foreach (var driven in drivenFields)
                foreach (var owner in world.GetComponentsInChildren(driven.Item1, true))
                    if (owner != null && driven.Item2.GetValue(owner) is Component target && target != null) found.Add(target.transform);
        }
        // The object or one above it is a transform the game animates, as of the last classification.
        internal static bool MovesWhileRunning(Transform t) => Animated(t, null);
        // The part or an object above it, below the root, is a transform the game animates.
        internal static bool Animated(Transform part, Transform root) {
            if (driven.Count == 0) return false;
            for (var t = part; t != null && t != root; t = t.parent) if (driven.Contains(t)) return true;
            return false;
        }
        internal static bool Transient(Transform child, Transform root) {
            for (var t = child; t != null && t != root; t = t.parent) if ((t.gameObject.hideFlags & HideFlags.DontSave) != 0) return true;
            return false;
        }
    }
}
