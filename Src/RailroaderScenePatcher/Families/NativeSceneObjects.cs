// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System;
using Game.Mow;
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
using RollingStock.Controls;
using RollingStock;
using Track.Crossings;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    // Shared scene-object classification and verdict cache for inventory, lookup, and group edits.
    internal static class NativeSceneObjects {
        const string Marker = SceneObjectRules.Marker, Span = "Track.TrackSpan", Crossing = CrossingCoverageScene.ComponentType,
            Milepost = MilepostScene.Component, ConstructionScenery = ConstructionSceneryScene.ComponentType,
            MastFamily = ExistingEquipmentScene.MastFamily, BellFamily = ExistingEquipmentScene.BellFamily;

        static Component Get(GameObject go, string type) => SceneHierarchy.Get(go, type);
        static HierarchyNode Facts(GameObject go) => new HierarchyNode(go.transform, driven);
        internal static IHierarchyNode ClassificationFacts(GameObject go) => go == null ? null : Facts(go);
        internal static string ScopeExclusion(GameObject go, bool starterPlacement = false) => SceneObjectRules.ScopeExclusion(Facts(go), starterPlacement);
        internal static bool StationIcon(GameObject go) => SceneObjectRules.StationIcon(Facts(go));
        static Dictionary<GameObject, GameObject> separateConstruction;
        static IReadOnlyDictionary<GameObject, GameObject> SeparateConstruction() {
            if (separateConstruction != null) return separateConstruction;
            var found = new Dictionary<GameObject, GameObject>();
            foreach (var controller in Resources.FindObjectsOfTypeAll<TrackConstructionScenery>()) {
                if (controller == null || !SceneHierarchy.Loaded(controller.gameObject)) continue;
                if (SceneObjectRules.ControlledBridge(Facts(controller.gameObject)) is HierarchyNode root)
                    found[controller.gameObject] = root.Transform.gameObject;
            }
            return separateConstruction = found;
        }
        internal static void RefreshSeparateConstruction() { separateConstruction = null; }
        internal static bool ConstructionSceneryForBridge(GameObject go) => go != null && SeparateConstruction().ContainsKey(go);
        internal static bool IsBridge(GameObject go) {
            if (go == null || ScopeExclusion(go) != null) return false;
            return ModObjectWorld.IsBridgeCopy(go) || (Get(go, CullerTypes.RendererCuller) != null && SeparateConstruction().Values.Contains(go));
        }

        internal static string MarkerKind(Component marker) => marker is TrackMarker tm ? Convert.ToString(tm.type, CultureInfo.InvariantCulture) : null;
        // Markers owned by BuilderPhotoController, cached once per discovery.
        static HashSet<object> photoMarkers;
        static HashSet<object> PhotoMarkers(bool again = false) {
            if (photoMarkers != null && !again) return photoMarkers;
            var found = new HashSet<object>();
            try {
                foreach (var rig in Resources.FindObjectsOfTypeAll<BuilderPhotoController>()) {
                    var held = SceneryAccess.PhotoRigMarker(rig);
                    if (held != null) found.Add(held);
                }
            } catch { }
            return photoMarkers = found;
        }
        // Cached from last discovery; if setups fail to read, markers carry a note instead of starter classification.
        static StarterSetups starters = new StarterSetups(null);
        static HashSet<Transform> starterHolders = new HashSet<Transform>();
        internal static string StartersError => starters.Error;
        internal static void ReadStarters() {
            try { starters = TrackMarkerWorld.StarterSetups(); }
            catch (Exception e) { starters = StarterSetups.Unreadable(PatcherLog.Reason(e, useBaseException: true)); }
            starterHolders = new HashSet<Transform>(starters.Markers.OfType<Component>()
                .Where(marker => marker != null && marker.transform.parent != null).Select(marker => marker.transform.parent));
        }
        // Fast runtime-type filter so FamilyOf skips ~99% of MonoBehaviours without calling .FullName or .gameObject.
        static readonly Dictionary<Type, byte> familyCandidates = new Dictionary<Type, byte>();
        static byte CandidateKind(Type runtimeType) {
            if (typeof(Transform).IsAssignableFrom(runtimeType)) return 1;
            var fullName = runtimeType.FullName;
            if (fullName == Milepost) return 2;
            if (fullName == SpawnPoints.Component) return 3;
            if (fullName == Marker) return 4;
            if (fullName == Span) return 5;
            if (fullName == Crossing) return 6;
            if (fullName == ExistingEquipmentScene.MastComponent) return 7;
            if (fullName == ExistingEquipmentScene.GateComponent) return 8;
            if (fullName == ExistingEquipmentScene.BellComponent) return 9;
            if (fullName == CullerTypes.RendererCuller) return 10;
            if (fullName == ConstructionScenery) return 11;
            if (fullName == StationMapIconRules.Component) return 12;
            return 0;
        }
        internal static string FamilyOf(Component c) {
            var runtimeType = c.GetType();
            if (!familyCandidates.TryGetValue(runtimeType, out var kind)) familyCandidates[runtimeType] = kind = CandidateKind(runtimeType);
            if (kind == 0) return null;
            var go = c.gameObject;
            var starter = kind == 4 && starters.Use(c) == StarterUse.Used;
            if (SceneObjectRules.ScopeExclusion(Facts(go), starter) != null) return null;
            // Top scene objects, parts, and unprotected crossing roots are observed via their Transform.
            if (kind == 1) return TransformGroupFamily(go) ?? (IsListedCrossing(go) ? CrossingObjectScene.Family : null);
            if (kind == 2) return SceneFamilies.Milepost;
            if (kind == 3) return SpawnPoints.Family;
            if (kind == 4) {
                // Exclude signals, native map-editor anchors, builder photo markers, and milepost markers (covered by Milepost row).
                var markerKind = MarkerKind(c);
                if (!BindingRules.Listed(markerKind, false, PhotoMarkers().Contains(c)) || Get(go, Milepost) != null) return null;
                // Car placement refs also identify setup marker holders.
                return starters.Family(c, SceneFamilies.OfMarker(markerKind, Get(go, SceneObjectRules.PadBuilder) != null), starterHolders.Contains(c.transform.parent));
            }
            // Exclude runtime game spans; list only serialized and patcher-owned crossing spans.
            if (kind == 5) return SceneObjectRules.SpanListed(!Transient(c.transform, null), CrossingCoverageWorld.Owns(c),
                CrossingDeviceWorld.HolderOf(c) != null) ? SceneFamilies.TrackSpan : null;
            if (kind == 6) return SceneFamilies.CrossingController;
            // Collapse crossing mast light + child gate into one row; orphan gates stay listed as non-conforming.
            if ((kind == 7 || kind == 8 || kind == 9) && NativeInventory.Parent(c, Crossing) != null) {
                if (kind == 9) return BellFamily;
                return kind == 8 && CrossingDeviceWorld.OnLightObject(c.transform) ? null : MastFamily;
            }
            if (kind == 10 && IsBridge(go)) return SceneFamilies.Bridge;
            if (kind == 10 && SceneObjectRules.LocationSign(Facts(go))) return SceneFamilies.LocationSign;
            if (kind == 11 && ConstructionSceneryForBridge(go)) return SceneFamilies.BridgeConstruction;
            if (kind == 12 && StationIcon(go)) return SceneFamilies.StationMapIcon;
            return null;
        }
        internal static void RefreshPhotoMarkers() => PhotoMarkers(true);
        internal static StarterReading StarterReading(Component marker, string kind, bool pad) => starters.Reading(marker, kind, pad);

        internal static bool IsCrossingObject(GameObject go) {
            if (go == null || !SceneHierarchy.Loaded(go) || ScopeExclusion(go) != null) return false;
            if (go.GetComponentInParent<GradeCrossingController>() != null || go.GetComponent<TrackMarker>() != null) return false;
            return ModObjectWorld.IsModObject(go) || CrossingObjectWorld.PadMarkers(go).Any();
        }
        // Unprotected crossing root directly holds a crossing pad and is not already a listed group.
        static bool IsListedCrossing(GameObject go) => IsCrossingObject(go) && CrossingObjectWorld.PadMarkers(go).Any() && TransformGroupFamily(go) == null;

        // Unprotected crossing roots are only offered via their complex.
        internal static bool OfferedOnlyByGroup(SceneObservation? row) => row?.Family == CrossingObjectScene.Family;

        internal sealed class SceneComplex {
            internal GameObject Anchor { get; }
            internal ComplexKind Kind { get; }
            internal IReadOnlyList<(SceneObservation Row, bool Stands, bool ChoiceRoot)> Members { get; }
            internal SceneObservation WholeCrossing { get; }

            internal SceneComplex(GameObject anchor, ComplexKind kind, IReadOnlyList<(SceneObservation, bool, bool)> members, SceneObservation wholeCrossing) {
                Anchor = anchor;
                Kind = kind;
                Members = members;
                WholeCrossing = wholeCrossing;
            }
        }

        internal static IEnumerable<SceneComplex> ComplexesOf(IReadOnlyList<SceneObservation> observations) {
            var all = new List<SceneObservation>(observations.Count);
            Dictionary<object, List<SceneObservation>> crossingObjects = null;
            for (var i = 0; i < observations.Count; i++) {
                var row = observations[i];
                // Track spans are no world selection candidates, so they are no complex members either.
                if (SceneObjectRules.SpanWithoutRow(row)) continue;
                // A group the range dissolved is no group in the world either; its part stands alone.
                if (OutlinerGrouping.IsDissolved(observations, row)) continue;
                // A separate part stands alone in the world too: its group's frame and marker don't reach out to it.
                if (row.SeparatePart) continue;
                if (OfferedOnlyByGroup(row)) {
                    if (crossingObjects == null) crossingObjects = new Dictionary<object, List<SceneObservation>>();
                    if (!crossingObjects.TryGetValue(row.Handle, out var list)) crossingObjects[row.Handle] = list = new List<SceneObservation>();
                    list.Add(row);
                } else all.Add(row);
            }
            var currentVerdicts = Verdicts();
            var roots = new bool[all.Count];
            var hasComplexCandidate = false;
            HashSet<Tuple<GameObject, string>> sharedPads = null;
            for (var i = 0; i < all.Count; i++) {
                var row = all[i];
                var isRoot = SceneObjectRules.InFamilies(row.Family) && row.GroupPath == null && row.Handle is GameObject rootGo && rootGo != null
                    && currentVerdicts.TryGetValue(rootGo, out var verdict) && verdict != null
                    && (verdict.Disposition == GroupDisposition.Group || (verdict.Disposition == GroupDisposition.InspectionOnly && verdict.Category != null));
                roots[i] = isRoot;
                var crossbuck = SceneObjectRules.IsCrossbuck(row);
                if (isRoot || row.Family == SceneFamilies.CrossingController || row.Family == SceneFamilies.BridgeConstruction || crossbuck)
                    hasComplexCandidate = true;
                // Shared-holder crossings use original pad marker ID to distinguish crossbucks and pads.
                if (crossbuck && row.Identity.PadMarkerId != null && row.Handle is GameObject go && go != null && go.transform.parent != null) {
                    if (sharedPads == null) sharedPads = new HashSet<Tuple<GameObject, string>>();
                    sharedPads.Add(Tuple.Create(go.transform.parent.gameObject, row.Identity.PadMarkerId));
                }
            }
            if (!hasComplexCandidate) yield break;
            var splitCrossings = sharedPads == null
                ? null
                : new HashSet<GameObject>(sharedPads.Select(pad => pad.Item1).Distinct().Where(CrossingObjectWorld.HasSeveralPads));

            object CrossingOf(SceneObservation row, Transform parent) {
                var crossbuck = SceneObjectRules.IsCrossbuck(row);
                if (!crossbuck && row.Family != SceneFamilies.CrossingPad) return null;
                if (parent == null) return null;
                var holder = parent.gameObject;
                var id = crossbuck ? row.Identity.PadMarkerId : row.OriginalPadMarkerId ?? row.MarkerId;
                return id != null && sharedPads != null && sharedPads.Contains(Tuple.Create(holder, id)) ? (object)Tuple.Create(holder, id) : holder;
            }

            // Memoize parent-chain arrays per Transform so repeated ancestor scans pay one Unity call per unique parent.
            var ancestors = new Dictionary<Transform, object[]>();
            object[] AncestorsOf(Transform parent) {
                if (parent == null) return Array.Empty<object>();
                if (ancestors.TryGetValue(parent, out var cached)) return cached;
                var chain = new List<object>();
                for (var t = parent; t != null; t = t.parent) {
                    if (ancestors.TryGetValue(t, out var tail)) { chain.AddRange(tail); break; }
                    chain.Add(t.gameObject);
                }
                var result = chain.ToArray();
                ancestors[parent] = result;
                return result;
            }

            var facts = new GroupObject[all.Count];
            for (var i = 0; i < all.Count; i++) {
                var row = all[i];
                if (!(row.Handle is GameObject go) || go == null || row.SeparatePart) continue;
                var parent = go.transform.parent;
                var targets = row.Family == SceneFamilies.BridgeConstruction ? ConstructionTargets(go) : null;
                IEnumerable<IEnumerable<object>> targetsAbove = null;
                if (targets != null) {
                    var targetChains = new object[targets.Length][];
                    for (var t = 0; t < targets.Length; t++) targetChains[t] = AncestorsOf(targets[t]?.transform.parent);
                    targetsAbove = targetChains;
                }
                facts[i] = new GroupObject(go, AncestorsOf(parent), row.Family == SceneFamilies.CrossingController, row.Family == SceneFamilies.TrackMarker,
                    roots[i], row.GroupPath != null, targets != null, targets, targetsAbove, CrossingOf(row, parent));
            }
            foreach (var group in Complexes.Of(facts)) {
                var root = group.Anchor as GameObject ?? (group.Anchor as Tuple<GameObject, string>)?.Item1;
                var members = new (SceneObservation Row, bool Stands, bool ChoiceRoot)[group.Members.Count];
                for (var m = 0; m < group.Members.Count; m++) {
                    var idx = group.Members[m];
                    var row = all[idx];
                    members[m] = (row, idx == group.Root, ReferenceEquals(row.Handle, root) && OffersComplex(row.Family));
                }
                // Pad key distinguishes whole crossings at shared paths unless split by pad.
                SceneObservation crossing = null;
                if (root != null && group.Kind == ComplexKind.GradeCrossingSetup && (splitCrossings == null || !splitCrossings.Contains(root))
                    && crossingObjects != null && crossingObjects.TryGetValue(root, out var candidates)) {
                    for (var c = 0; c < candidates.Count; c++)
                        if (candidates[c].Position.Count == 3) { crossing = candidates[c]; break; }
                }
                yield return new SceneComplex(root, group.Kind, members, crossing);
            }
        }

        static bool OffersComplex(string family) =>
            family == SceneFamilies.SceneObject || family == SceneFamilies.CrossingController || family == SceneFamilies.BridgeConstruction;

        static GameObject[] ConstructionTargets(GameObject controller) {
            try {
                var scenery = controller.GetComponent<TrackConstructionScenery>();
                if (scenery == null) return Array.Empty<GameObject>();
                var found = new List<GameObject>();
                if (scenery.entries == null) return null;
                foreach (var entry in scenery.entries) {
                    if (entry.targets == null) return null;
                    found.AddRange(entry.targets.Where(target => target != null).Select(target => GroupWorld.HeldThrough(target) ?? target));
                }
                return found.Distinct().ToArray();
            } catch (Exception e) {
                SkipGroup(controller, "the patcher couldn't read which objects it controls: " + PatcherLog.Reason(e, useBaseException: true));
                return null;
            }
        }

        static readonly GroupSkips groupSkips = new GroupSkips(PatcherLog.Debug);
        static string GroupPath(GameObject root) => root == null ? null : root.scene.name + "/" + SceneHierarchy.PathOf(root.transform);
        internal static void SkipGroup(GameObject root, string reason) => groupSkips.Skip(GroupPath(root), reason);
        internal static T? ReadGroup<T>(GameObject root, Func<T?> read) where T : class => groupSkips.Read(() => GroupPath(root), read);

        internal static IEnumerable<Component> ListedTransforms() =>
            Verdicts().Where(pair => pair.Key != null && TransformGroupFamily(pair.Key) != null).Select(pair => (Component)pair.Key.transform)
                .Concat(Parts().Select(part => (Component)part.transform)).Concat(CrossingObjects()).ToArray();
        static IEnumerable<Component> CrossingObjects() =>
            Verdicts().Where(pair => pair.Key != null && pair.Value?.Crossbuck == true && pair.Key.transform.parent != null).Select(pair => pair.Key.transform.parent.gameObject)
                .Distinct().Where(IsListedCrossing).Select(go => (Component)go.transform).ToArray();

        internal static IEnumerable<(Transform, string)> RelatedTransforms(GameObject target) {
            // Top objects and parts observe via Transform; child families via their own components.
            var group = TransformGroupFamily(target);
            // Unprotected crossing moves re-observe child crossbucks and parts too.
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
                // Top/part edits affect descendant parts; re-observe them so own consequences do not look external.
                foreach (var below in target.GetComponentsInChildren<Transform>(true))
                    if (below != target.transform && IsPart(below.gameObject)) yield return (below, SceneObjectRules.ChildFamily);
            }
        }

        // Cached verdicts per loaded World root; invalidated on whole discovery or top-level hierarchy changes.
        static Dictionary<GameObject, SceneObjectVerdict> verdicts;
        static Dictionary<GameObject, PartVerdict> partVerdicts = new Dictionary<GameObject, PartVerdict>();
        static Dictionary<GameObject, bool> crossingMembership = new Dictionary<GameObject, bool>();
        static Dictionary<GameObject, GameObject> membershipRoots = new Dictionary<GameObject, GameObject>();
        static ILookup<GameObject, GameObject> rangeParts = Enumerable.Empty<GameObject>().ToLookup(part => part);
        // Record the map membership of the unpatched state separately from patch overrides so removing a patch restores it.
        sealed class Membership {
            internal Membership(bool separate) { Separate = separate; }
            internal readonly bool Separate;
        }
        static readonly ConditionalWeakTable<GameObject, Membership> membershipOverrides = new ConditionalWeakTable<GameObject, Membership>();
        static ulong verdictHash;
        static bool hasVerdictHash;
        static int verdictFrame = -1;
        static ClassificationEvidence evidence;
        internal static ISceneEvidence Evidence => evidence;
        static readonly Func<IHierarchyNode, Transform> evidenceTransform = node => (UnpatchedState.Live(node) as HierarchyNode)?.Transform;
        // Reads the classification evidence of this load attempt one part per step, so the first stepped scan doesn't read
        // the whole track in the frame that classifies the scene. A failure leaves the reading to Verdicts, which reports it.
        internal static IEnumerable<object> PrepareEvidence() {
            if (evidence != null && evidence.Current) yield break;
            var reading = new ClassificationEvidence(evidenceTransform, inSteps: true);
            using (var steps = reading.Steps().GetEnumerator()) {
                while (true) {
                    try { if (!steps.MoveNext()) break; }
                    catch (Exception e) when (!(e is OutOfMemoryException)) { yield break; }
                    yield return null;
                }
            }
            if (evidence == null || !evidence.Current) evidence = reading;
        }
        // Whether the verdicts were read since the last invalidation; a stepped scan reads them in a step of their own first.
        internal static bool VerdictsRead => verdicts != null;
        // Map-space pose of each transform before its first Scene Patcher write (SceneHierarchy.WritePlacement), for the shape and relation rules.
        static readonly ConditionalWeakTable<Transform, StrongBox<Matrix4x4>> unpatched = new ConditionalWeakTable<Transform, StrongBox<Matrix4x4>>();
        internal static void RememberUnpatched(Transform root) {
            if (root == null) return;
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (!unpatched.TryGetValue(t, out _)) unpatched.Add(t, new StrongBox<Matrix4x4>(MapMatrix(t)));
        }
        internal static Matrix4x4 UnpatchedMatrix(Transform t) => unpatched.TryGetValue(t, out var known) ? known.Value : MapMatrix(t);
        static Matrix4x4 MapMatrix(Transform t) {
            var m = t.localToWorldMatrix;
            m.SetColumn(3, (Vector4)NativeInventory.MapPosition(t) + new Vector4(0, 0, 0, 1));
            return m;
        }
        // Keep initial map placement per Transform across verdict refreshes.
        static readonly ConditionalWeakTable<Transform, double[]> mapPositions = new ConditionalWeakTable<Transform, double[]>();
        static IReadOnlyList<double> MapPosition(IHierarchyNode node) {
            var position = mapPositions.GetValue(((HierarchyNode)node).Transform, transform => {
                var at = NativeInventory.MapPosition(transform);
                return new[] { (double)at.x, at.y, at.z };
            });
            return position.All(value => !Double.IsNaN(value) && !Double.IsInfinity(value)) ? position : null;
        }
        // Animator-driven transforms below World roots, collected with verdicts.
        static HashSet<Transform> driven = new HashSet<Transform>();
        internal static void Invalidate() {
            verdicts = null; hasVerdictHash = false; separateConstruction = null; excludedCategories.Clear(); categoryHashes.Clear();
            SceneObjectFamily.InvalidateStorage();
            SpawnPointFamily.InvalidateSetups();
            CrossingDeviceWorld.InvalidateHolders();
        }
        // Forget every cache read from the unloading world, including the ones only discovery refreshes, so the next world reads its own objects.
        internal static void WorldUnloaded() {
            Invalidate();
            photoMarkers = null;
            starters = new StarterSetups(null);
            starterHolders = new HashSet<Transform>();
        }
        internal static IReadOnlyDictionary<GameObject, SceneObjectVerdict> Verdicts() {
            // Per-frame verdict cache.
            if (verdicts != null && verdictFrame == Time.frameCount) return verdicts;
            verdictFrame = Time.frameCount;
            var worlds = new List<GameObject>();
            ulong hash = 14695981039346656037UL;
            categoryHashesNow.Clear();
            for (var i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++) {
                var scene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                if (!scene.IsValid() || !scene.isLoaded) continue;
                hash = Mix(hash, (uint)scene.handle);
                foreach (var root in scene.GetRootGameObjects())
                    if (root != null && Get(root, SceneObjectRules.WorldTransformer) != null) { worlds.Add(root); Signature(root.transform, 0, ref hash); }
                hash = Mix(hash, 0x9E3779B9U);
            }
            if (verdicts != null && hasVerdictHash && verdictHash == hash) return verdicts;
            if (verdicts != null && hasVerdictHash) LogChangedCategories();
            categoryHashes.Clear();
            foreach (var pair in categoryHashesNow) categoryHashes[pair.Key] = pair.Value;
            var found = new Dictionary<GameObject, SceneObjectVerdict>();
            var parts = new Dictionary<GameObject, PartVerdict>();
            var crossings = new Dictionary<GameObject, bool>();
            var roots = new Dictionary<GameObject, GameObject>();
            var drivenNow = new HashSet<Transform>();
            var togglesNow = new HashSet<GameObject>();
            // Share HierarchyNode instances across Classify, Parts, and crossing membership in this pass.
            var nodeCache = new Dictionary<Transform, HierarchyNode>();
            foreach (var world in worlds) AddDriven(world.transform, drivenNow);
            foreach (var world in worlds) {
                var worldNode = HierarchyNode.Get(world.transform, drivenNow, nodeCache);
                // One evidence read per load attempt.
                if (evidence == null || !evidence.Current) evidence = new ClassificationEvidence(evidenceTransform);
                var classified = SceneObjectRules.Classify(worldNode, evidence);
                foreach (var verdict in classified) found[((HierarchyNode)verdict.Node).Transform.gameObject] = verdict;
                // Groups with unreadable parts keep their root entry and log one diagnostic.
                foreach (var group in classified.Where(v => v.Disposition == GroupDisposition.Group)) {
                    var topObject = ((HierarchyNode)group.Node).Transform;
                    if (topObject.GetComponentsInChildren<KeyValuePickableToggle>(true).Length != 0) togglesNow.Add(topObject.gameObject);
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
                foreach (var controller in world.GetComponentsInChildren<GradeCrossingController>(true))
                    if (controller != null && SceneObjectRules.ScopeExclusion(HierarchyNode.Get(controller.transform, drivenNow, nodeCache)) == null)
                        ReadCrossingMembership(controller.transform, controller.GetComponentsInChildren<Transform>(true).Where(child => child != controller.transform &&
                            child.GetComponents<Component>().Any(IsCrossingEquipment)), crossings, roots, drivenNow);
            }
            verdictHash = hash; hasVerdictHash = true; partVerdicts = parts; crossingMembership = crossings; driven = drivenNow; toggleRoots = togglesNow;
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
        // Shared crossing names include their place in crossbuck names (SceneObjectRules.CrossbuckName).
        static ISet<string> sharedCrossingNames = new HashSet<string>();
        internal static ISet<string> SharedCrossingNames() { Verdicts(); return sharedCrossingNames; }
        // Track roots containing pickable toggles so interactive bindings are only read for them.
        static HashSet<GameObject> toggleRoots = new HashSet<GameObject>();
        internal static bool HoldsToggles(GameObject root) { if (root == null) return false; Verdicts(); return toggleRoots.Contains(root); }
        internal static PartVerdict PartVerdictOf(GameObject go) { if (go == null) return null; Verdicts(); return partVerdicts.TryGetValue(go, out var verdict) ? verdict : null; }
        internal static bool IsPart(GameObject go) => PartVerdictOf(go)?.Disposition == PartDisposition.Part;
        static IEnumerable<GameObject> Parts() { Verdicts(); return partVerdicts.Where(pair => pair.Key != null && pair.Value.Disposition == PartDisposition.Part).Select(pair => pair.Key).ToArray(); }
        internal static bool ResolvesGroup(GameObject go) => SceneObjectRules.ResolvesGroup(VerdictOf(go)) || PartVerdictOf(go)?.FormerBridgeGroup == true;
        internal static bool ResolvesPart(GameObject go) => SceneObjectRules.Resolves(PartVerdictOf(go), VerdictOf(go));

        internal static GameObject CrossingOfCrossbuck(GameObject go) {
            if (go == null || VerdictOf(go)?.Crossbuck != true || go.transform.parent == null) return null;
            var crossing = go.transform.parent.gameObject;
            return IsCrossingObject(crossing) ? crossing : null;
        }
        internal static GameObject TopObjectOf(GameObject part) {
            if (part == null) return null;
            var current = Verdicts();
            for (var t = part.transform.parent; t != null; t = t.parent)
                if (current.TryGetValue(t.gameObject, out var verdict) && verdict?.Disposition == GroupDisposition.Group) return t.gameObject;
            return null;
        }
        // Signature covers World down to top scene objects; deeper changes wait for whole discovery. It leaves out what
        // the list never shows: objects the game doesn't save, and everything below a child of World that a rule excludes.
        // The game builds and removes such objects (track, terrain) as the camera moves; counting them made every such
        // change read the whole classification again.
        static ulong Mix(ulong hash, uint value) => (hash ^ value) * 1099511628211UL;
        static void Signature(Transform t, int depth, ref ulong hash) {
            if (depth == 1) {
                var own = 14695981039346656037UL;
                Walk(t, 1, ref own, ExcludedCategory(t));
                categoryHashesNow[t] = own;
                hash = Mix(Mix(hash, (uint)own), (uint)(own >> 32));
                return;
            }
            Walk(t, depth, ref hash, false);
        }
        static void Walk(Transform t, int depth, ref ulong hash, bool leaf) {
            hash = Mix(hash, (uint)t.GetInstanceID());
            if (leaf || depth >= 3) return;
            var count = t.childCount; var saved = 0U;
            for (var i = 0; i < count; i++) {
                var child = t.GetChild(i);
                if ((child.gameObject.hideFlags & HideFlags.DontSave) != 0) continue;
                saved++;
                if (depth == 0) Signature(child, 1, ref hash); else Walk(child, depth + 1, ref hash, false);
            }
            hash = Mix(hash, saved);
        }
        // Per child of World: whether a rule excludes everything below it, kept until the next whole discovery.
        static readonly Dictionary<Transform, bool> excludedCategories = new Dictionary<Transform, bool>();
        static bool ExcludedCategory(Transform category) {
            if (!excludedCategories.TryGetValue(category, out var excluded))
                excludedCategories[category] = excluded = SceneObjectRules.CategoryExclusion(new HierarchyNode(category, driven)) != null;
            return excluded;
        }
        // The signature of each child of World at the last classification, and in the current frame.
        static readonly Dictionary<Transform, ulong> categoryHashes = new Dictionary<Transform, ulong>(), categoryHashesNow = new Dictionary<Transform, ulong>();
        static void LogChangedCategories() {
            if (!PatcherLog.DebugEnabled) return;
            var changed = categoryHashesNow.Where(pair => !categoryHashes.TryGetValue(pair.Key, out var before) || before != pair.Value)
                .Select(pair => pair.Key.name).ToArray();
            var removed = categoryHashes.Keys.Count(key => !categoryHashesNow.ContainsKey(key));
            PatcherLog.Debug("Checking again which scene objects the outliner lists. Objects added, removed or moved below these World children: " + (changed.Length == 0 ? "none" : String.Join(", ", changed)) + "." + (removed == 0 ? "" : " World children that no longer exist: " + removed + "."));
        }
        // dissolved(scene, path) names the groups the outliner dissolves, so the summary agrees with the outliner.
        internal static IEnumerable<KeyValuePair<string, string>> Report(Func<string, string, bool> dissolved) {
            bool DissolvedRoot(GameObject part) => MembershipRoot(part) is GameObject root && dissolved(root.scene.name, SceneHierarchy.PathOf(root.transform));
            return Verdicts().Where(p => p.Key != null).Select(p => new KeyValuePair<string, string>(p.Key.scene.name + "/" + p.Value.Path,
                (p.Value.Disposition == GroupDisposition.Group && dissolved(p.Key.scene.name, p.Value.Path) ? DissolvedGroupReport
                : p.Value.Disposition == GroupDisposition.Group ? "Listed as a group" : p.Value.Disposition == GroupDisposition.InspectionOnly ? "Listed for inspection only" : p.Value.Disposition == GroupDisposition.ExistingFamily ? ExistingFamilyReport(p.Key) : "No group row in the outliner. The patcher offers no group edits for this object") +
                Reason(p.Value.Reason) + (p.Value.Category == null ? "" : ". Category: " + p.Value.Category + (p.Value.Kind == null ? "" : " / " + p.Value.Kind))))
                .Concat(partVerdicts.Where(p => p.Key != null).Select(p => new KeyValuePair<string, string>(p.Key.scene.name + "/" + p.Value.Path,
                    (p.Value.Disposition == PartDisposition.NotListed ? "Not listed as a part"
                    : DissolvedRoot(p.Key) ? (p.Value.Disposition == PartDisposition.ExistingFamily ? ExistingFamilyReport(p.Key, false, true) : DissolvedPartReport)
                    : p.Value.Disposition == PartDisposition.Part ? "Listed as a part" : ExistingFamilyReport(p.Key, true)) +
                    Reason(p.Value.Reason))));
        }
        const string DissolvedGroupReport = "The outliner gives this group's parts their own rows because the group has one part in range and no geometry of its own";
        const string DissolvedPartReport = "This part has its own outliner row because its group has one part in range and no geometry of its own. It still moves with the object above it";
        internal static IEnumerable<string?> Checks() =>
            Verdicts().Values.Select(v => v.Disposition == GroupDisposition.Group || v.Disposition == GroupDisposition.InspectionOnly || v.Disposition == GroupDisposition.ExistingFamily ? null : v.Reason ?? v.Disposition.ToString())
                .Concat(partVerdicts.Where(p => p.Key != null).Select(p => p.Value.Disposition == PartDisposition.NotListed ? p.Value.Reason ?? p.Value.Disposition.ToString() : null)).ToArray();
        static string ExistingFamilyReport(GameObject go, bool inGroup = false, bool dissolvedGroup = false) =>
            (dissolvedGroup ? "This object is listed under its own family because its group has one part in range and no geometry of its own. It still moves with the object above it. Object family: " :
            inGroup ? "Moves with its group. Listed for inspection and supported edits through its own object family instead of as a part. Gets its own outliner row, except for native track spans, which have no row. Object family: " :
                "Listed for inspection and supported edits through its existing object family instead of as a group. Gets its own outliner row, except for native track spans, which have no row. Object family: ") + String.Join(", ",
            go.GetComponents<Component>().Where(c => c != null && !(c is Transform)).Select(FamilyOf).Where(f => f != null).Distinct().OrderBy(f => f, StringComparer.Ordinal));
        static string Reason(string reason) => reason == null ? "" : ". Reason: " + reason.TrimEnd('.');
        internal static SceneObjectVerdict VerdictOf(GameObject go) => go != null && Verdicts().TryGetValue(go, out var verdict) ? verdict : null;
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
        // Fast variant for callers that have already ensured Verdicts() on this frame.
        internal static bool? OwnSeparateBranchNoRefresh(GameObject go) {
            if (go == null) return null;
            var recorded = PartMembership(go);
            if (recorded.HasValue) return recorded;
            if (partVerdicts.TryGetValue(go, out var verdict) && verdict != null && verdict.Disposition != PartDisposition.NotListed) return verdict.Separate;
            return crossingMembership.TryGetValue(go, out var member) ? !member : (bool?)null;
        }
        internal static bool IsSeparatePart(GameObject go) => go != null && (PartMembership(go) ??
            (PartVerdictOf(go)?.Separate == true || crossingMembership.TryGetValue(go, out var member) && !member));
        internal static bool SeparateFrom(Transform root, Transform part) => GroupChecks.SeparateFromGroup(Chain(root, part));
        static IEnumerable<bool?> Chain(Transform root, Transform part) {
            for (var t = part; t != null && t != root; t = t.parent) yield return SeparateBranch(t.gameObject);
        }

        // Multiple crossbucks can share a path (e.g. Old River Rd); keyed with pad marker ID.
        internal static IReadOnlyList<KeyValuePair<object, string>> Crossbucks(string scene, string path) =>
            SceneHierarchy.LoadedAt(scene, path).Where(g => SceneHierarchy.Loaded(g) && VerdictOf(g) is SceneObjectVerdict v && v.Disposition == GroupDisposition.Group && v.Crossbuck)
                .Select(g => new KeyValuePair<object, string>(g, VerdictOf(g).PadMarkerId)).ToArray();
        // PadMarkerId is only set on targets sharing a path with other crossbucks.
        internal static string TargetPadMarkerId(GameObject go) {
            var verdict = VerdictOf(go);
            return verdict == null || !verdict.Crossbuck || Crossbucks(go.scene.name, SceneHierarchy.PathOf(go.transform)).Count < 2 ? null : verdict.PadMarkerId;
        }
        sealed class HierarchyNode : IHierarchyNode {
            internal readonly Transform Transform;
            readonly HashSet<Transform> driven;
            readonly Dictionary<Transform, HierarchyNode> cache;
            Component[] raw; string[] components; IHierarchyNode[] children; string name; bool physical, hasParent; IHierarchyNode parent; bool? family, lod, collider, directionalLight, patcherOwned;
            internal static HierarchyNode Get(Transform transform, HashSet<Transform> driven, Dictionary<Transform, HierarchyNode> cache) {
                if (transform == null) return null;
                if (cache == null) return new HierarchyNode(transform, driven, null);
                if (!cache.TryGetValue(transform, out var node)) cache[transform] = node = new HierarchyNode(transform, driven, cache);
                return node;
            }
            // Only queried for objects below a listed top scene object.
            public bool LodLevel => lod ?? (lod = IsLodLevel(Transform)).Value;
            // True when all renderers at/below t are controlled by an ancestor LODGroup.
            static bool IsLodLevel(Transform t) {
                LODGroup holder = null;
                for (var up = t.parent; up != null && holder == null; up = up.parent) holder = up.GetComponent<LODGroup>();
                if (holder == null) return false;
                var levels = new HashSet<Renderer>(holder.GetLODs().SelectMany(level => level.renderers ?? new Renderer[0]).Where(r => r != null));
                var own = t.GetComponentsInChildren<Renderer>(true).Where(r => r != null && SceneObjectRules.GivesPresence(r.GetType().FullName, true, false, false)).ToArray();
                return own.Length != 0 && own.All(levels.Contains);
            }
            internal HierarchyNode(Transform transform, HashSet<Transform> driven, Dictionary<Transform, HierarchyNode> cache = null) { Transform = transform; this.driven = driven; this.cache = cache; }
            public string Name => name ?? (name = Transform.name);
            public IHierarchyNode Parent {
                get {
                    if (!hasParent) { hasParent = true; parent = Get(Transform.parent, driven, cache); }
                    return parent;
                }
            }
            public bool DirectionalLight {
                get {
                    if (directionalLight.HasValue) return directionalLight.Value;
                    Read();
                    var found = false;
                    for (var i = 0; i < raw.Length; i++) if (raw[i] is Light light && light.type == LightType.Directional) { found = true; break; }
                    return (directionalLight = found).Value;
                }
            }
            public bool Collider {
                get {
                    if (collider.HasValue) return collider.Value;
                    Read();
                    var found = false;
                    for (var i = 0; i < raw.Length; i++) if (raw[i] is Collider) { found = true; break; }
                    return (collider = found).Value;
                }
            }
            public bool PatcherOwned => patcherOwned ?? (patcherOwned = ModObjectWorld.IsModObject(Transform.gameObject)).Value;
            public IHierarchyNode Source {
                get {
                    var source = PatcherOwned ? ModObjectWorld.SourceOf(Transform.gameObject) : null;
                    return source == null ? null : Get(source.transform, driven, cache);
                }
            }
            public override bool Equals(object obj) => obj is HierarchyNode node && Transform == node.Transform;
            public override int GetHashCode() => Transform.GetHashCode();
            public IReadOnlyList<IHierarchyNode> ConstructionTargets {
                get {
                    var targets = NativeSceneObjects.ConstructionTargets(Transform.gameObject);
                    if (targets == null || targets.Length == 0) return Array.Empty<IHierarchyNode>();
                    var result = new IHierarchyNode[targets.Length];
                    for (var i = 0; i < targets.Length; i++) result[i] = Get(targets[i].transform, driven, cache);
                    return result;
                }
            }
            void Read() {
                if (components != null) return;
                raw = Transform.GetComponents<Component>();
                var names = new List<string>(raw.Length);
                var hasPresence = false;
                for (var i = 0; i < raw.Length; i++) {
                    var c = raw[i];
                    if (c == null) continue;
                    var fullName = c.GetType().FullName;
                    names.Add(fullName);
                    // Visual effects (e.g. fireflies) have renderers but no physical presence for track conflicts.
                    if (!hasPresence && SceneObjectRules.GivesPresence(fullName, c is Renderer, c is Collider, c is Light)) hasPresence = true;
                }
                components = names.ToArray();
                physical = hasPresence;
            }
            public IReadOnlyList<string> Components { get { Read(); return components; } }
            public bool Physical { get { Read(); return physical; } }
            // Only queried for candidates and crossing children.
            public bool HasFamily {
                get {
                    if (family.HasValue) return family.Value;
                    Read();
                    var found = false;
                    for (var i = 0; i < raw.Length; i++) {
                        var c = raw[i];
                        if (c != null && !(c is Transform) && FamilyOf(c) != null) { found = true; break; }
                    }
                    return (family = found).Value;
                }
            }
            public bool Serialized => (Transform.gameObject.hideFlags & HideFlags.DontSave) == 0;
            public bool Animated => driven.Contains(Transform);
            public string MarkerId {
                get {
                    Read();
                    Component marker = null;
                    for (var i = 0; i < raw.Length; i++) if (raw[i] is TrackMarker) { marker = raw[i]; break; }
                    try { return marker == null ? null : CrossingObjectWorld.OriginalMarkerId(marker); } catch { return null; }
                }
            }
            public string MarkerType {
                get {
                    Read();
                    for (var i = 0; i < raw.Length; i++) if (raw[i] is TrackMarker) return MarkerKind(raw[i]);
                    return null;
                }
            }
            public string SynchronizedText {
                get {
                    Read();
                    for (var i = 0; i < raw.Length; i++) if (raw[i] is TextSynchronizer text) return text.text;
                    return null;
                }
            }
            public string ShownText {
                get {
                    Read();
                    for (var i = 0; i < raw.Length; i++) if (raw[i] is TMPro.TMP_Text text) return text.text;
                    return null;
                }
            }
            public int? Layer => Transform.gameObject.layer;
            public IReadOnlyList<IHierarchyNode> Children {
                get {
                    if (children == null) { children = new IHierarchyNode[Transform.childCount]; for (var i = 0; i < children.Length; i++) children[i] = Get(Transform.GetChild(i), driven, cache); }
                    return children;
                }
            }
        }

        static void AddDriven(Transform world, HashSet<Transform> found) => SceneryAccess.AddDrivenTransforms(world, found);
        // True if t or an ancestor (below root) is animated at runtime.
        internal static bool MovesWhileRunning(Transform t) => Animated(t, null);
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
