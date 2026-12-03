// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.World;
using Track.Crossings;
using Track;
using UnityEngine.SceneManagement;
using UnityEngine;

namespace RailroaderScenePatcher.Families.Crossings {
    // GradeCrossingController re-reads circuit sets and span references every pass; spans register in Graph on enable.
    // Added circuit sets are tracked by object identity (ConditionalWeakTable) because the native editor does not save them.
    internal sealed class CrossingCoverageWorld : ModFamily, ICrossingCoverageWorld {
        public override FamilyId FamilyId => FamilyId.CrossingController;
        public override string Structure => CrossingCoverageScene.Structure;
        public override string UnavailableLogPrefix => "The patcher couldn't prepare to change crossing detection coverage: ";
        public override bool MovesGroundMasks => false;

        public bool IsModObject(object target) => ModObjectWorld.IsModObject(target as GameObject);
        internal const string RootName = InventoryPresentationState.CoverageRoot;
        static readonly ConditionalWeakTable<object, string> additions = new ConditionalWeakTable<object, string>();
        static readonly Dictionary<Scene, GameObject> roots = new Dictionary<Scene, GameObject>();
        internal static GameObject OwnedRoot(Scene scene) => roots.TryGetValue(scene, out var root) && root != null ? root : null;
        internal static bool Owns(Component value) => value != null && OwnedRoot(value.gameObject.scene) == value.transform.root.gameObject;
        internal CrossingCoverageWorld() : this(checkPrerequisites: true) { }
        CrossingCoverageWorld(bool checkPrerequisites) {
            if (checkPrerequisites) TrackMarkerAccess.RequireSpanBounds();
        }
        internal static CrossingCoverageWorld Descriptor() => new CrossingCoverageWorld(checkPrerequisites: false);
        public override SceneTargetHandler CreateHandler(FamilyRegistrationContext context) {
            context.EnsureCrossingEquipment();
            var whole = context.MastWorld == null ? null : new WholeMove(context.MastWorld, context.CrossingHolds, context.GroundMasks);
            var handler = new CrossingCoverageScene(new CrossingCoverageWorld(), Capability.Unchecked, whole, context.BellChoiceWorld);
            context.CrossingCoverageScene = handler;
            return handler;
        }
        public override void Observe(Component target, FamilyObservationContext context, FamilyObservationDetails details) {
            var go = target.gameObject;
            var coverageRefusal = new Refusal(RefusalCode.State, "Crossing coverage editing is unavailable");
            context.Read(() => coverageRefusal = ProblemRefusal(go));
            details.Refusal = coverageRefusal;
            details.Structure = coverageRefusal == null ? Structure : null;
            details.Operations = coverageRefusal == null ? CommandBand.CrossingControllerOperations : CommandBand.NotEditable(coverageRefusal.Detail);
        }
        public IEnumerable<string> MapIds => ModScenePatchFiles.MapIds();
        static bool Loaded(GameObject g) => SceneHierarchy.Loaded(g);
        static Graph Graph() => Track.Graph.Shared ?? throw new InvalidOperationException("The track graph is unavailable");
        GradeCrossingController ControllerOf(object target) => ((GameObject)target).GetComponent<GradeCrossingController>() ?? throw new InvalidOperationException("The object no longer has a crossing controller");
        public IReadOnlyList<object> Resolve(TargetIdentity identity) {
            if (identity.Component != CrossingCoverageScene.ComponentType) return Array.Empty<object>();
            return SceneHierarchy.LoadedAt(identity.Scene, identity.Path).Where(g => Loaded(g) && g.GetComponent<GradeCrossingController>() != null
                && NativeSceneObjects.ScopeExclusion(g) == null).Cast<object>().ToArray();
        }
        public string PatternProblem(object target) => Problem(target as GameObject);
        // Valid-but-unloaded scene indicates load/unload in progress (distinct from a destroyed object).
        public bool Unsettled(object target) => target is GameObject go && go != null && go.scene.IsValid() && !go.scene.isLoaded;
        internal static Refusal ProblemRefusal(GameObject go) {
            if (!Loaded(go)) return new Refusal(RefusalCode.Scene, "The crossing controller's scene isn't loaded");
            var controllers = go.GetComponents<GradeCrossingController>();
            if (controllers.Length != 1) return new Refusal(RefusalCode.Structure, controllers.Length == 0 ? "The object has no crossing controller" : "The object has several crossing controllers");
            if (go.GetComponents<Component>().Any(c => c == null)) return new Refusal(RefusalCode.Structure, "Missing script on the crossing object");
            var sets = controllers[0].circuitSets;
            if (sets == null) return new Refusal(RefusalCode.Structure, "The crossing controller has no circuit list");
            if (sets.Count == 0 && !ModObjectWorld.IsModObject(go)) return new Refusal(RefusalCode.Structure, CrossingCoverageScene.NoCircuits);
            foreach (var set in sets) {
                if (set == null) return new Refusal(RefusalCode.Structure, "The crossing has an empty circuit entry");
                var spans = new[] { set.approachA, set.island, set.approachB };
                for (var i = 0; i < CircuitCoverage.Roles.Length; i++) {
                    var value = spans[i];
                    if (value == null) return new Refusal(RefusalCode.Structure, "A circuit lacks its " + CircuitCoverage.Roles[i] + " span");
                    if (String.IsNullOrWhiteSpace(value.id)) return new Refusal(RefusalCode.Structure, "The " + CircuitCoverage.Roles[i] + " span of a circuit has no ID");
                }
            }
            return null;
        }
        internal static string Problem(GameObject go) => ProblemRefusal(go)?.Detail;
        List<GradeCrossingController.CircuitSet> Sets(object target) => ControllerOf(target).circuitSets ?? throw new InvalidOperationException("The crossing controller has no circuit list");
        public IReadOnlyList<object> Circuits(object target) => Sets(target).Cast<object>().ToArray();
        public IReadOnlyList<object> Spans(object circuit) {
            var set = (GradeCrossingController.CircuitSet)circuit;
            return new object[] {
                set.approachA == null ? null : set.approachA,
                set.island == null ? null : set.island,
                set.approachB == null ? null : set.approachB
            };
        }
        public string SpanId(object value) => ((TrackSpan)value).id;
        public SpanRange Range(object value) {
            var span = (TrackSpan)value;
            return new SpanRange(Location(TrackMarkerAccess.SpanLower(span)), Location(TrackMarkerAccess.SpanUpper(span)));
        }
        public IReadOnlyList<string> SegmentIds(object value) {
            if (!(value is TrackSpan span) || span == null || !Covers(span)) return Array.Empty<string>();
            var route = span.GetSegments() ?? throw new InvalidOperationException("The track span's route is unavailable");
            return route.Select(segment => segment.id).ToArray();
        }
        static TrackLocation Location(SerializableLocation serialized) =>
            new TrackLocation(serialized.segmentId, serialized.end == TrackSegment.End.A ? "a" : "b", serialized.distance);
        TrackSpan Lookup(string id) { var found = Graph().SpanForId(id); return found == null ? null : found; }
        public bool Registered(object value) { var id = SpanId(value); return !String.IsNullOrEmpty(id) && ReferenceEquals(Lookup(id), value); }
        public bool IdRegistered(string id) => Lookup(id) != null;
        public bool Covers(object value) {
            if (!(value is TrackSpan span) || span == null || !span.IsValid) return false;
            var covered = span.Length;
            return covered > 0 && !Single.IsNaN(covered) && !Single.IsInfinity(covered);
        }
        public IReadOnlyList<double> SegmentLengths(string id) {
            var found = Graph().GetSegment(id);
            return found == null ? Array.Empty<double>() : new double[] { found.GetLength() };
        }
        static SerializableLocation Serializable(TrackLocation value) {
            if (value.End != "a" && value.End != "b") throw new InvalidOperationException("End must be a or b");
            var distance = (float)value.Distance;
            if (Single.IsNaN(distance) || Single.IsInfinity(distance)) throw new InvalidOperationException("Distance exceeds native precision");
            return new SerializableLocation(value.Segment, distance, value.End == "a" ? TrackSegment.End.A : TrackSegment.End.B);
        }
        // Host owned spans under one root per map scene so they unload with the map without being saved.
        GameObject Root(Scene scene) {
            var root = OwnedRoot(scene);
            if (root != null) return root;
            foreach (var stale in roots.Where(pair => pair.Value == null).Select(pair => pair.Key).ToArray()) roots.Remove(stale);
            root = new GameObject(RootName) { hideFlags = HideFlags.DontSave };
            SceneManager.MoveGameObjectToScene(root, scene);
            roots[scene] = root;
            return root;
        }
        // Create disabled (matching native loader) and enable after setting ID and endpoints so OnEnable registers it.
        public object CreateSpan(object target, string id, SpanRange range) {
            var owner = (GameObject)target;
            if (IdRegistered(id)) throw new InvalidOperationException("Span ID " + id + " is already registered");
            var go = new GameObject(id) { hideFlags = HideFlags.DontSave };
            go.SetActive(false);
            try {
                go.transform.SetParent(Root(owner.scene).transform, false);
                var created = go.AddComponent<TrackSpan>();
                created.id = id;
                TrackMarkerAccess.SetSpanBounds(created, Serializable(range.From), Serializable(range.To));
                created.InvalidateCache();
                go.SetActive(true);
                var registered = Lookup(id);
                if (!ReferenceEquals(registered, created)) throw new ReferenceCheckException("The owned span " + id + " did not register",
                    "The game could not register the patcher's " + ReferenceReadout.Id(ReferenceKind.Span, id,
                        registered == null ? ReferenceStatus.Missing : ReferenceStatus.Ambiguous) + ".");
                return created;
            } catch {
                go.SetActive(false);
                UnityEngine.Object.Destroy(go);
                throw;
            }
        }
        // Disabling removes the graph ID immediately; Destroy runs at end of frame.
        public void DestroySpan(object value) {
            var component = (TrackSpan)value;
            if (component == null) return;
            var go = component.gameObject;
            if (Lookup(component.id) is TrackSpan registered && !ReferenceEquals(registered, component)) throw new InvalidOperationException("Span ID " + component.id + " belongs to another span; it is not removed");
            go.SetActive(false);
            UnityEngine.Object.Destroy(go);
        }
        public object CreateCircuit(object target, string key) {
            ControllerOf(target);
            var set = new GradeCrossingController.CircuitSet();
            additions.Add(set, key);
            return set;
        }
        public string AdditionKey(object circuit) => AdditionOf(circuit);
        internal static string AdditionOf(object circuit) => circuit != null && additions.TryGetValue(circuit, out var key) ? key : null;
        public void SetSpans(object circuit, object approachA, object island, object approachB) {
            var a = approachA as TrackSpan;
            var mid = island as TrackSpan;
            var b = approachB as TrackSpan;
            if (a == null || mid == null || b == null) throw new InvalidOperationException("A circuit needs three spans");
            var set = (GradeCrossingController.CircuitSet)circuit;
            set.approachA = a;
            set.island = mid;
            set.approachB = b;
        }
        // Mutate the controller's existing list instance because its loop indexes it directly.
        public void SetCircuits(object target, IReadOnlyList<object> circuits) {
            var sets = Sets(target);
            sets.Clear();
            foreach (var circuit in circuits) sets.Add((GradeCrossingController.CircuitSet)circuit);
        }
        public double[] Position(object target) {
            SceneCoordinates.RequireShared();
            return SceneHierarchy.Coordinates(SceneCoordinates.ToMap(((GameObject)target).transform.position));
        }
        public double[] Rotation(object target) => SceneHierarchy.Coordinates(((GameObject)target).transform.rotation);
        public bool Active(object target) => ((GameObject)target).activeSelf;
    }

    internal sealed class TrackSpanFamily : ModFamily {
        public override FamilyId FamilyId => FamilyId.TrackSpan;
        public override string Structure => null;
        public override bool MovesGroundMasks => false;

        public override SceneTargetHandler CreateHandler(FamilyRegistrationContext context) => null;

        public override void Observe(Component target, FamilyObservationContext context, FamilyObservationDetails details) {
            GameObject spanHolder = null;
            context.Read(() => spanHolder = CrossingDeviceWorld.HolderOf(target));
            details.HolderPath = spanHolder == null ? null : SceneHierarchy.PathOf(spanHolder.transform);
            details.PatcherOwnedSpan = CrossingCoverageWorld.Owns(target);
            details.InspectionOnly = CommandBand.SpanInspectionOnlyRefusal(spanHolder != null);
            if (spanHolder != null) {
                details.Refusal = new Refusal(RefusalCode.Crossing, CommandBand.DetectionSpanOperations);
                details.Operations = CommandBand.DetectionSpanOperations;
            }
        }
    }
}
