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
using UnityEngine;

namespace RailroaderScenePatcher.Families.Crossings {
    // GradeCrossingController re-reads circuit sets and span references every pass; spans register in Graph on enable.
    // Added circuit sets are tracked by object identity (ConditionalWeakTable) because the native editor does not save them.
    internal sealed class CrossingCoverageWorld : ModFamily, ICrossingCoverageWorld {
        const string NoCircuitList = "The crossing controller has no circuit list";

        static readonly ConditionalWeakTable<object, string> additions = new ConditionalWeakTable<object, string>();

        internal CrossingCoverageWorld() : this(checkPrerequisites: true) { }

        CrossingCoverageWorld(bool checkPrerequisites) {
            if (checkPrerequisites) TrackMarkerAccess.RequireSpanBounds();
        }

        public override FamilyId FamilyId => FamilyId.CrossingController;
        public override bool MovesGroundMasks => false;
        public IEnumerable<string> MapIds => ModScenePatchFiles.MapIds();

        internal static CrossingCoverageWorld Descriptor() => new CrossingCoverageWorld(checkPrerequisites: false);

        internal static string AdditionOf(object circuit) => circuit != null && additions.TryGetValue(circuit, out var key) ? key : null;

        internal static Refusal ProblemRefusal(GameObject go) {
            if (!SceneHierarchy.Loaded(go)) return new Refusal(RefusalCode.Scene, "The crossing controller's scene isn't loaded");
            var controllers = go.GetComponents<GradeCrossingController>();
            if (controllers.Length != 1) return ControllerCountRefusal(controllers.Length);
            var missingScript = go.GetComponents<Component>().Any(c => c == null);
            if (missingScript) return new Refusal(RefusalCode.Structure, "Missing script on the crossing object");
            var sets = controllers[0].circuitSets;
            if (sets == null) return new Refusal(RefusalCode.Structure, NoCircuitList);
            var noCircuits = sets.Count == 0 && !ModObjectWorld.IsModObject(go);
            if (noCircuits) return new Refusal(RefusalCode.Structure, CrossingCoverageScene.NoCircuits);
            return sets
                .Select(CircuitRefusal)
                .FirstOrDefault(refusal => refusal != null);
        }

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
            var editable = coverageRefusal == null;
            details.Structure = editable ? Structure : null;
            details.Operations = editable ? CommandBand.CrossingControllerOperations : CommandBand.NotEditable(coverageRefusal.Detail);
        }

        public bool IsModObject(object target) => ModObjectWorld.IsModObject(target as GameObject);

        public IReadOnlyList<object> Resolve(TargetIdentity identity) {
            if (identity.Component != CrossingCoverageScene.ComponentType) return Array.Empty<object>();
            return SceneHierarchy.LoadedAt(identity.Scene, identity.Path)
                .Where(IsInScopeController)
                .Cast<object>()
                .ToArray();
        }

        public string PatternProblem(object target) => ProblemRefusal(target as GameObject)?.Detail;

        // Valid-but-unloaded scene indicates load/unload in progress (distinct from a destroyed object).
        public bool Unsettled(object target) => target is GameObject go && go != null && go.scene.IsValid() && !go.scene.isLoaded;

        public IReadOnlyList<object> Circuits(object target) => Sets(target).Cast<object>().ToArray();

        // A destroyed span reads as null.
        public IReadOnlyList<object> Spans(object circuit) {
            var set = (GradeCrossingController.CircuitSet)circuit;
            return new[] { Live(set.approachA), Live(set.island), Live(set.approachB) };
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

        public bool Registered(object value) {
            var id = SpanId(value);
            return !String.IsNullOrEmpty(id) && ReferenceEquals(Lookup(id), value);
        }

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

        // Create disabled (matching native loader) and enable after setting ID and endpoints so OnEnable registers it.
        public object CreateSpan(object target, string id, SpanRange range) {
            var owner = (GameObject)target;
            if (IdRegistered(id)) throw new InvalidOperationException($"Span ID {id} is already registered");
            var go = new GameObject(id) { hideFlags = HideFlags.DontSave };
            go.SetActive(false);
            try {
                go.transform.SetParent(CoverageSpanRoots.Root(owner.scene).transform, false);
                var created = go.AddComponent<TrackSpan>();
                created.id = id;
                TrackMarkerAccess.SetSpanBounds(created, Serializable(range.From), Serializable(range.To));
                created.InvalidateCache();
                go.SetActive(true);
                var registered = Lookup(id);
                if (!ReferenceEquals(registered, created)) throw new InvalidOperationException($"The owned span {id} did not register");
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
            var heldByAnother = Lookup(component.id) is TrackSpan registered && !ReferenceEquals(registered, component);
            if (heldByAnother) {
                var message = $"Span ID {component.id} belongs to another span. The patcher kept that span";
                throw new InvalidOperationException(message);
            }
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

        public void SetSpans(object circuit, object approachA, object island, object approachB) {
            var a = approachA as TrackSpan;
            var mid = island as TrackSpan;
            var b = approachB as TrackSpan;
            if (a == null || mid == null || b == null) throw new InvalidOperationException("A circuit needs three spans");
            var set = (GradeCrossingController.CircuitSet)circuit;
            set.approachA = a;
            set.island = mid;
            set.approachB = b;
            CrossingSpanHolders.Invalidate();
        }

        // Mutate the controller's existing list instance because its loop indexes it directly.
        public void SetCircuits(object target, IReadOnlyList<object> circuits) {
            var sets = Sets(target);
            sets.Clear();
            foreach (var circuit in circuits) sets.Add((GradeCrossingController.CircuitSet)circuit);
            CrossingSpanHolders.Invalidate();
        }

        public double[] Position(object target) {
            SceneCoordinates.RequireShared();
            return SceneHierarchy.Coordinates(SceneCoordinates.ToMap(((GameObject)target).transform.position));
        }

        public double[] Rotation(object target) => SceneHierarchy.Coordinates(((GameObject)target).transform.rotation);

        public bool Active(object target) => ((GameObject)target).activeSelf;

        static Refusal ControllerCountRefusal(int count) {
            var detail = count == 0 ? "The object has no crossing controller" : "The object has several crossing controllers";
            return new Refusal(RefusalCode.Structure, detail);
        }

        static Refusal CircuitRefusal(GradeCrossingController.CircuitSet set) {
            if (set == null) return new Refusal(RefusalCode.Structure, "The crossing has an empty circuit entry");
            var spans = new[] { set.approachA, set.island, set.approachB };
            for (var i = 0; i < CircuitCoverage.Roles.Length; i++) {
                var value = spans[i];
                var role = CircuitCoverage.RoleCaption(CircuitCoverage.Roles[i]);
                if (value == null) return new Refusal(RefusalCode.Structure, $"A circuit is missing its {role} span");
                if (String.IsNullOrWhiteSpace(value.id)) {
                    return new Refusal(RefusalCode.Structure, $"The {role} span of a circuit has no ID");
                }
            }
            return null;
        }

        static bool IsInScopeController(GameObject g) {
            return SceneHierarchy.Loaded(g)
                && g.GetComponent<GradeCrossingController>() != null
                && NativeSceneObjects.ScopeExclusion(g) == null;
        }

        static Graph Graph() => Track.Graph.Shared ?? throw new InvalidOperationException("The track graph is unavailable");

        static object Live(TrackSpan span) => span == null ? null : span;

        // The registered span with this ID; a destroyed span reads as null.
        static TrackSpan Lookup(string id) {
            var found = Graph().SpanForId(id);
            return found == null ? null : found;
        }

        static TrackLocation Location(SerializableLocation serialized) {
            var end = serialized.end == TrackSegment.End.A ? "a" : "b";
            return new TrackLocation(serialized.segmentId, end, serialized.distance);
        }

        static SerializableLocation Serializable(TrackLocation value) {
            if (value.End != "a" && value.End != "b") throw new InvalidOperationException("End must be a or b");
            var distance = (float)value.Distance;
            var representable = !Single.IsNaN(distance) && !Single.IsInfinity(distance);
            if (!representable) throw new InvalidOperationException("The distance exceeds the game's numeric precision");
            var end = value.End == "a" ? TrackSegment.End.A : TrackSegment.End.B;
            return new SerializableLocation(value.Segment, distance, end);
        }

        static GradeCrossingController ControllerOf(object target) {
            var controller = ((GameObject)target).GetComponent<GradeCrossingController>();
            return controller ?? throw new InvalidOperationException("The object no longer has a crossing controller");
        }

        static List<GradeCrossingController.CircuitSet> Sets(object target) {
            return ControllerOf(target).circuitSets ?? throw new InvalidOperationException(NoCircuitList);
        }
    }
}
