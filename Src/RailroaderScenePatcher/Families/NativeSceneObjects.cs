// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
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
    // Classifies loaded scene objects into families and keeps the world caches that classification reads.
    internal static class NativeSceneObjects {
        const string Span = "Track.TrackSpan";
        const string Crossing = CrossingCoverageScene.ComponentType;
        const string MastFamily = ExistingEquipmentScene.MastFamily;
        const string BellFamily = ExistingEquipmentScene.BellFamily;

        // What a component's runtime type can make it a candidate for.
        enum Candidate : byte {
            None,
            Transform,
            Milepost,
            SpawnPoint,
            Marker,
            Span,
            CrossingController,
            Mast,
            Gate,
            Bell,
            RendererCuller,
            ConstructionScenery,
            StationIcon,
        }

        // Fast runtime-type filter so FamilyOf skips ~99% of MonoBehaviours without calling .FullName or .gameObject.
        static readonly Dictionary<Type, Candidate> candidates = new Dictionary<Type, Candidate>();
        // Markers owned by BuilderPhotoController, cached once per discovery.
        static HashSet<object> photoMarkers;
        // Cached from last discovery; if setups fail to read, markers carry a note instead of starter classification.
        static StarterSetups starters = new StarterSetups(null);
        static HashSet<Transform> starterHolders = new HashSet<Transform>();
        // Each bridge construction controller and the bridge it switches, per discovery.
        static Dictionary<GameObject, GameObject> separateConstruction;

        internal static string ScopeExclusion(GameObject go, bool starterPlacement = false) =>
            SceneObjectRules.ScopeExclusion(SceneVerdicts.Facts(go), starterPlacement);

        internal static bool StationIcon(GameObject go) => SceneObjectRules.StationIcon(SceneVerdicts.Facts(go));

        static IReadOnlyDictionary<GameObject, GameObject> SeparateConstruction() {
            if (separateConstruction != null) return separateConstruction;
            var found = new Dictionary<GameObject, GameObject>();
            foreach (var controller in Resources.FindObjectsOfTypeAll<TrackConstructionScenery>()) {
                if (controller == null || !SceneHierarchy.Loaded(controller.gameObject)) continue;
                var bridge = BridgeStructure.ControlledBridge(SceneVerdicts.Facts(controller.gameObject)) as HierarchyNode;
                if (bridge != null) found[controller.gameObject] = bridge.Transform.gameObject;
            }
            separateConstruction = found;
            return found;
        }

        internal static void RefreshSeparateConstruction() => separateConstruction = null;

        internal static bool ConstructionSceneryForBridge(GameObject go) => go != null && SeparateConstruction().ContainsKey(go);

        internal static bool IsBridge(GameObject go) {
            if (go == null || ScopeExclusion(go) != null) return false;
            if (ModObjectWorld.IsBridgeCopy(go)) return true;
            return SceneHierarchy.Get(go, CullerTypes.RendererCuller) != null && SeparateConstruction().Values.Contains(go);
        }

        // The objects a bridge construction controller switches, or null when they can't be read.
        internal static GameObject[] ConstructionTargets(GameObject controller) {
            try {
                var scenery = controller.GetComponent<TrackConstructionScenery>();
                if (scenery == null) return Array.Empty<GameObject>();
                if (scenery.entries == null) return null;
                var found = new List<GameObject>();
                foreach (var entry in scenery.entries) {
                    if (entry.targets == null) return null;
                    var held = entry.targets
                        .Where(target => target != null)
                        .Select(target => WorldActivity.HeldThrough(target) ?? target);
                    found.AddRange(held);
                }
                return found.Distinct().ToArray();
            } catch (Exception e) {
                var reason = PatcherLog.Reason(e, useBaseException: true);
                GroupReads.Skip(controller, $"the patcher couldn't read which objects it controls: {reason}");
                return null;
            }
        }

        internal static string MarkerKind(Component marker) =>
            marker is TrackMarker tm ? Convert.ToString(tm.type, CultureInfo.InvariantCulture) : null;

        static HashSet<object> PhotoMarkers() => photoMarkers ?? ReadPhotoMarkers();

        internal static void RefreshPhotoMarkers() => ReadPhotoMarkers();

        static HashSet<object> ReadPhotoMarkers() {
            var found = new HashSet<object>();
            try {
                foreach (var rig in Resources.FindObjectsOfTypeAll<BuilderPhotoController>()) {
                    var held = SceneryAccess.PhotoRigMarker(rig);
                    if (held != null) found.Add(held);
                }
            } catch { }
            photoMarkers = found;
            return found;
        }

        internal static string StartersError => starters.Error;

        internal static void ReadStarters() {
            try {
                starters = StarterSetupReader.ReadLoaded();
            } catch (Exception e) {
                starters = StarterSetups.Unreadable(PatcherLog.Reason(e, useBaseException: true));
            }
            var holders = starters.Markers
                .OfType<Component>()
                .Where(marker => marker != null && marker.transform.parent != null)
                .Select(marker => marker.transform.parent);
            starterHolders = new HashSet<Transform>(holders);
        }

        internal static StarterReading StarterReading(Component marker, string kind, bool pad) => starters.Reading(marker, kind, pad);

        internal static string FamilyOf(Component c) {
            var candidate = CandidateOf(c.GetType());
            if (candidate == Candidate.None) return null;
            var go = c.gameObject;
            var starter = candidate == Candidate.Marker && starters.Use(c) == StarterUse.Used;
            if (SceneObjectRules.ScopeExclusion(SceneVerdicts.Facts(go), starter) != null) return null;
            switch (candidate) {
                case Candidate.Transform:
                    return TransformFamily(go);
                case Candidate.Milepost:
                    return SceneFamilies.Milepost;
                case Candidate.SpawnPoint:
                    return SpawnPoints.Family;
                case Candidate.Marker:
                    return MarkerFamily(c, go);
                case Candidate.Span:
                    return SpanFamily(c);
                case Candidate.CrossingController:
                    return SceneFamilies.CrossingController;
                case Candidate.Mast:
                case Candidate.Gate:
                case Candidate.Bell:
                    return CrossingEquipmentFamily(c, candidate);
                case Candidate.RendererCuller:
                    return CullerFamily(go);
                case Candidate.ConstructionScenery:
                    return ConstructionSceneryForBridge(go) ? SceneFamilies.BridgeConstruction : null;
                case Candidate.StationIcon:
                    return StationIcon(go) ? SceneFamilies.StationMapIcon : null;
                default:
                    return null;
            }
        }

        static Candidate CandidateOf(Type runtimeType) {
            if (!candidates.TryGetValue(runtimeType, out var candidate)) {
                candidate = ReadCandidate(runtimeType);
                candidates[runtimeType] = candidate;
            }
            return candidate;
        }

        static Candidate ReadCandidate(Type runtimeType) {
            if (typeof(Transform).IsAssignableFrom(runtimeType)) return Candidate.Transform;
            var fullName = runtimeType.FullName;
            if (fullName == MilepostScene.Component) return Candidate.Milepost;
            if (fullName == SpawnPoints.Component) return Candidate.SpawnPoint;
            if (fullName == SceneObjectRules.Marker) return Candidate.Marker;
            if (fullName == Span) return Candidate.Span;
            if (fullName == Crossing) return Candidate.CrossingController;
            if (fullName == ExistingEquipmentScene.MastComponent) return Candidate.Mast;
            if (fullName == ExistingEquipmentScene.GateComponent) return Candidate.Gate;
            if (fullName == ExistingEquipmentScene.BellComponent) return Candidate.Bell;
            if (fullName == CullerTypes.RendererCuller) return Candidate.RendererCuller;
            if (fullName == ConstructionSceneryScene.ComponentType) return Candidate.ConstructionScenery;
            if (fullName == StationMapIconRules.Component) return Candidate.StationIcon;
            return Candidate.None;
        }

        // Top scene objects, parts, and unprotected crossing roots are observed via their Transform.
        static string TransformFamily(GameObject go) {
            var group = TransformGroupFamily(go);
            if (group != null) return group;
            return IsListedCrossing(go) ? CrossingObjectScene.Family : null;
        }

        // Exclude signals, native map-editor anchors, builder photo markers, and milepost markers (covered by Milepost row).
        static string MarkerFamily(Component marker, GameObject go) {
            var markerKind = MarkerKind(marker);
            if (!BindingRules.Listed(markerKind, false, PhotoMarkers().Contains(marker))) return null;
            if (SceneHierarchy.Get(go, MilepostScene.Component) != null) return null;
            var onPad = SceneHierarchy.Get(go, SceneObjectRules.PadBuilder) != null;
            var family = SceneFamilies.OfMarker(markerKind, onPad);
            // Car placement refs also identify setup marker holders.
            var holdsSetup = starterHolders.Contains(marker.transform.parent);
            return starters.Family(marker, family, holdsSetup);
        }

        // Exclude runtime game spans; list only serialized and patcher-owned crossing spans.
        static string SpanFamily(Component span) {
            var serialized = !SceneHierarchy.Transient(span.transform, null);
            var owned = CoverageSpanRoots.Owns(span);
            var held = CrossingSpanHolders.HolderOf(span) != null;
            return TrackSpanListing.SpanListed(serialized, owned, held) ? SceneFamilies.TrackSpan : null;
        }

        // Collapse crossing mast light + child gate into one row; orphan gates stay listed as non-conforming.
        static string CrossingEquipmentFamily(Component device, Candidate candidate) {
            if (NativeInventory.Parent(device, Crossing) == null) return null;
            if (candidate == Candidate.Bell) return BellFamily;
            var gateOnLight = candidate == Candidate.Gate && CrossingDeviceWorld.OnLightObject(device.transform);
            return gateOnLight ? null : MastFamily;
        }

        static string CullerFamily(GameObject go) {
            if (IsBridge(go)) return SceneFamilies.Bridge;
            return SceneSigns.LocationSign(SceneVerdicts.Facts(go)) ? SceneFamilies.LocationSign : null;
        }

        internal static bool IsCrossingObject(GameObject go) {
            if (go == null || !SceneHierarchy.Loaded(go) || ScopeExclusion(go) != null) return false;
            if (go.GetComponentInParent<GradeCrossingController>() != null || go.GetComponent<TrackMarker>() != null) return false;
            return ModObjectWorld.IsModObject(go) || CrossingObjectWorld.PadMarkers(go).Any();
        }

        // Unprotected crossing root directly holds a crossing pad and is not already a listed group.
        static bool IsListedCrossing(GameObject go) =>
            IsCrossingObject(go) && CrossingObjectWorld.PadMarkers(go).Any() && TransformGroupFamily(go) == null;

        // Unprotected crossing roots are only offered via their complex.
        internal static bool OfferedOnlyByGroup(SceneObservation row) => row?.Family == CrossingObjectScene.Family;

        internal static GameObject CrossingOfCrossbuck(GameObject go) {
            if (go == null || SceneVerdicts.VerdictOf(go)?.Crossbuck != true || go.transform.parent == null) return null;
            var crossing = go.transform.parent.gameObject;
            return IsCrossingObject(crossing) ? crossing : null;
        }

        static string TransformGroupFamily(GameObject go) {
            var verdict = SceneVerdicts.VerdictOf(go);
            if (verdict == null) return SceneVerdicts.IsPart(go) ? SceneObjectRules.ChildFamily : null;
            var listed = verdict.Disposition == GroupDisposition.Group || verdict.Disposition == GroupDisposition.InspectionOnly;
            return listed ? SceneObjectRules.Family : null;
        }

        internal static IEnumerable<Component> ListedTransforms() {
            var groups = SceneVerdicts.Verdicts()
                .Where(pair => pair.Key != null && TransformGroupFamily(pair.Key) != null)
                .Select(pair => (Component)pair.Key.transform);
            var parts = SceneVerdicts.Parts().Select(part => (Component)part.transform);
            return groups
                .Concat(parts)
                .Concat(CrossingObjects())
                .ToArray();
        }

        static IEnumerable<Component> CrossingObjects() {
            return SceneVerdicts.Verdicts()
                .Where(pair => pair.Key != null && pair.Value?.Crossbuck == true && pair.Key.transform.parent != null)
                .Select(pair => pair.Key.transform.parent.gameObject)
                .Distinct()
                .Where(IsListedCrossing)
                .Select(go => (Component)go.transform)
                .ToArray();
        }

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
                    else if (SceneVerdicts.IsPart(below.gameObject)) yield return (below, SceneObjectRules.ChildFamily);
                }
            }
            if (group != null) {
                yield return (target.transform, group);
                // Top/part edits affect descendant parts; re-observe them so own consequences do not look external.
                foreach (var below in target.GetComponentsInChildren<Transform>(true)) {
                    var descendantPart = below != target.transform && SceneVerdicts.IsPart(below.gameObject);
                    if (descendantPart) yield return (below, SceneObjectRules.ChildFamily);
                }
            }
        }

        // Makes the verdicts and the caches read with them stale; called on whole discovery and on top-level hierarchy changes.
        internal static void Invalidate() {
            SceneVerdicts.Forget();
            separateConstruction = null;
            BulkSceneryStorage.Invalidate();
            SpawnPointFamily.InvalidateSetups();
            CrossingSpanHolders.Invalidate();
        }

        // Forget every cache read from the unloading world, including the ones only discovery refreshes,
        // so the next world reads its own objects.
        internal static void WorldUnloaded() {
            Invalidate();
            photoMarkers = null;
            starters = new StarterSetups(null);
            starterHolders = new HashSet<Transform>();
        }
    }
}
