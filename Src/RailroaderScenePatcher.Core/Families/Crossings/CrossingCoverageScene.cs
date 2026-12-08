// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Families.Crossings {
    public interface ICrossingCoverageWorld {
        IEnumerable<string> MapIds { get; }
        IReadOnlyList<object> Resolve(TargetIdentity identity);
        string PatternProblem(object controller);
        bool Unsettled(object controller);
        IReadOnlyList<object> Circuits(object controller);
        IReadOnlyList<object> Spans(object circuit);
        string SpanId(object span);
        SpanRange Range(object span);
        // Full native route between endpoints, including intermediate segments.
        IReadOnlyList<string> SegmentIds(object span);
        bool Registered(object span);
        bool IdRegistered(string id);
        bool Covers(object span);
        IReadOnlyList<double> SegmentLengths(string segment);
        object CreateSpan(object controller, string id, SpanRange range);
        void DestroySpan(object span);
        object CreateCircuit(object controller, string key);
        string AdditionKey(object circuit);
        void SetSpans(object circuit, object approachA, object island, object approachB);
        void SetCircuits(object controller, IReadOnlyList<object> circuits);
        double[] Position(object controller);
        double[] Rotation(object controller);
        bool Active(object controller);
        bool IsModObject(object controller);
    }
    // Patches crossing coverage using owned spans/circuits while leaving native spans registered for other consumers.
    public sealed class CrossingCoverageScene : SceneTargetHandler, IDisposable {
        public const string Structure = "crossing-coverage-v1", RequiredVersion = VersionRequirement.Delivery;
        public const string ComponentType = "Track.Crossings.GradeCrossingController";
        internal const string OwnedPrefix = "CrankyAnt.ScenePatcher.";
        public const string NoActivity = "A crossing controller can't be enabled or disabled. "
            + "Switched off during a crossing cycle, it can leave its gates down";
        public const string NoCircuits = "The crossing has no circuits";
        sealed class Snapshot {
            internal CrossingCoverage Coverage;
            internal object Setup;
            internal string Bell;
        }
        readonly ICrossingCoverageWorld world;
        readonly Dictionary<object, CrossingCircuits> crossings = new Dictionary<object, CrossingCircuits>(ByIdentity.Instance);
        readonly ICrossingBellChoiceWorld bellChoice;
        readonly WholeMove setup;
        public CrossingCoverageScene(ICrossingCoverageWorld world, Capability capability, WholeMove setup = null,
            ICrossingBellChoiceWorld bellChoice = null) {
            this.world = world ?? throw new ArgumentNullException(nameof(world));
            Capability = capability;
            this.setup = setup;
            this.bellChoice = bellChoice;
        }
        public override bool SupportsCrossingBellChoice => true;
        public override IReadOnlyList<CrossingBellOption> BellOptions(object target) =>
            bellChoice?.BellOptions(target) ?? Array.Empty<CrossingBellOption>();
        public override DependentOutput Output(object target) => setup?.Output(target) ?? DependentOutput.None;
        public override void RetryOutput(object target) => setup?.RetryOutput(target);
        public bool MovesSetup => setup != null;
        public override IEnumerable<string> MapIds => world.MapIds;
        public override Capability Capability { get; }
        public override IReadOnlyList<object> Resolve(TargetIdentity identity) {
            if (identity.Structure != null && identity.Structure != Structure) return Array.Empty<object>();
            return world.Resolve(identity) ?? Array.Empty<object>();
        }
        public override FamilyId FamilyId => FamilyId.CrossingController;
        public IReadOnlyList<object> OwnedSpans(object target) =>
            crossings.TryGetValue(target, out var circuits) ? circuits.Owned.ToArray() : Array.Empty<object>();
        public IReadOnlyList<string> CoveredSegments(object target, string circuit = null) {
            var spans = circuit == null ? world.Circuits(target).SelectMany(world.Spans) : CircuitSpans(target, circuit);
            return spans
                .Where(span => span != null)
                .SelectMany(world.SegmentIds)
                .Where(id => !String.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
        }
        public IReadOnlyList<object> CircuitSpans(object target, string circuit) {
            foreach (var set in world.Circuits(target)) {
                var spans = world.Spans(set);
                var island = spans.ElementAtOrDefault(1);
                var key = CircuitSpanProblems.CircuitKey(island == null ? null : world.SpanId(island), world.AdditionKey(set));
                if (key == circuit) return spans;
            }
            return Array.Empty<object>();
        }
        public IReadOnlyList<(object Handle, string Id)> CircuitSpanReferences(object target, string circuit, bool map) {
            var spans = map ? CircuitsOf(target).Native.FirstOrDefault(value => value.Key == circuit)?.Original
                : CircuitSpans(target, circuit);
            return (spans ?? Array.Empty<object>()).Select(span => (span, span == null ? null : world.SpanId(span))).ToArray();
        }
        Placement Placed(object target) => new Placement(world.Position(target), world.Rotation(target));
        // Duplicated crossings carry their build placement in JSON; coverage still refuses actual moves.
        bool BuiltAt(object target, Placement placement) =>
            world.IsModObject(target) && placement.Following == null && Placements.Same(placement, Placed(target));
        CrossingCircuits CircuitsOf(object target) {
            if (crossings.TryGetValue(target, out var known)) return known;
            var circuits = CrossingCircuits.Read(world, target);
            crossings.Add(target, circuits);
            return circuits;
        }
        // Release owned spans on identity loss while keeping native circuits/spans intact; retries on next release if still registered.
        public override void Release(object target) {
            if (!crossings.TryGetValue(target, out var circuits)) return;
            circuits.RetireOwned();
            bellChoice?.SetBellDefinition(target, null);
            crossings.Remove(target);
        }
        public override bool Unsettled(object target) => world.Unsettled(target);
        // Restore native circuits and retire owned spans on Dispose (best-effort, non-throwing) so mod reloads observe clean native state.
        public void Dispose() {
            foreach (var entry in crossings.ToArray()) {
                entry.Value.RestoreNative();
                try {
                    bellChoice?.SetBellDefinition(entry.Key, null);
                } catch {
                    // Dispose is best effort; the bell keeps its patched definition.
                }
            }
            crossings.Clear();
        }
        // Refuses edits if live circuits diverged from the adapter's native/patched baseline.
        public override void Preflight(object target) {
            var problem = world.PatternProblem(target);
            if (problem != null) throw new InvalidOperationException(problem);
            var difference = CircuitsOf(target).Coherence(false);
            if (difference != null)
                throw CrossingCircuits.Reload($"The crossing's circuits differ from their native or patched coverage: {difference}.");
        }
        public override void CheckRelationships(object target, ObjectState state) {
            if (state == null) return;
            if (state.CrossingBell != null) {
                if (bellChoice == null) throw new InvalidPatchDefinitionException(CrossingBellChoice.Unavailable);
                bellChoice.CheckBellDefinition(target, state.CrossingBell);
            }
            if (setup == null) {
                if ((state.Placement != null && !BuiltAt(target, state.Placement)) || state.Active != null) {
                    throw new InvalidOperationException(
                        "This controller supports crossing relationships only. The game controls its placement and activity.");
                }
            } else {
                if (state.Active != null) throw new RefusalException(RefusalCode.CrossingNoActivity, NoActivity);
                var refusal = state.Placement == null ? null : setup.Refusal(target);
                if (refusal != null) throw new InvalidOperationException(refusal);
            }
            if (state.Marker != null) throw new InvalidOperationException("This object has no supported track-marker relationship");
            if (state.Starter != null) throw new InvalidPatchDefinitionException(StarterPlacements.NotAStarter);
            if (state.Coverage == null) return;
            Validate(CircuitsOf(target), state.Coverage, state.Coverage.Complete);
        }
        // Rejects unknown circuits, unresolvable track ends, zero-length spans, and detaching all circuits.
        void Validate(CrossingCircuits circuits, CrossingCoverage coverage, bool allowNative) {
            foreach (var circuit in coverage.Circuits) ValidateCircuit(circuits, circuit.Key, circuit.Value, allowNative);
            var effective = Effective(circuits, coverage);
            // Duplicated crossings start with no native circuits and may have zero non-detached circuits.
            if (effective.Circuits.Count != 0 && effective.Circuits.All(c => c.Value.Kind == CircuitKind.Detached)) {
                throw new InvalidOperationException("Detaching every circuit would leave the crossing without detection. "
                    + "Keep or select coverage for at least one circuit.");
            }
        }
        void ValidateCircuit(CrossingCircuits circuits, string key, CircuitCoverage value, bool allowNative) {
            var own = circuits.Native.FirstOrDefault(c => c.Key == key);
            var name = DetectionAddition.Name(key);
            if (value.Kind == CircuitKind.Added) {
                if (own != null) throw new InvalidOperationException($"{name} shares its name with a native circuit of this crossing");
            } else if (own == null) {
                throw new InvalidOperationException(
                    $"Circuit {key} doesn't belong to this crossing. It may have changed or belong to another map");
            }
            if (value.Kind == CircuitKind.Native
                && (!allowNative || !value.SpanIds.SequenceEqual(own.Original.Select(world.SpanId), StringComparer.Ordinal)))
                throw new InvalidOperationException($"Circuit {key} needs selected tracks or an explicit detach");
            if (value.Ranges == null) return;
            for (var i = 0; i < 3; i++) {
                var problem = Unresolved(value.Ranges[i]);
                if (problem == null) continue;
                var role = CircuitCoverage.RoleCaption(CircuitCoverage.Roles[i]);
                throw new InvalidOperationException($"{name} {role}: {problem}");
            }
        }
        static CrossingCoverage Effective(CrossingCircuits circuits, CrossingCoverage coverage) =>
            coverage.Complete ? coverage : CrossingCoverage.Overlay(circuits.Observed(), coverage);
        string Unresolved(SpanRange range) {
            foreach (var location in new[] { range.From, range.To }) {
                if (location.End != "a" && location.End != "b") return "end must be \"a\" or \"b\"";
                var lengths = world.SegmentLengths(location.Segment) ?? Array.Empty<double>();
                if (lengths.Count == 0) return $"track segment {location.Segment} is missing";
                if (lengths.Count > 1) return $"track segment {location.Segment} is ambiguous";
                var distance = location.Distance;
                if (Double.IsNaN(distance) || distance < 0 || distance > lengths[0] + TrackLocation.DistanceTolerance)
                    return $"distance {ShownNumber.Text(distance)} lies outside segment {location.Segment}";
            }
            if (TrackLocation.Same(range.From, range.To)) return "the selected track has no length";
            return null;
        }
        public override object Capture(object target) {
            var coverage = CircuitsOf(target).Observed();
            return new Snapshot { Coverage = coverage, Setup = setup?.Capture(target), Bell = bellChoice?.BellDefinition(target) };
        }
        public override ObjectState Read(object target) {
            var circuits = CircuitsOf(target);
            return new ObjectState(Placed(target), world.Active(target), null, circuits.Observed(), null,
                bellChoice?.BellDefinition(target));
        }
        public override void Apply(object target, ObjectState state) {
            if (state.Marker != null) throw new InvalidOperationException("This object has no supported track-marker relationship");
            if (setup == null && state.Placement != null && !Placements.Same(state.Placement, Placed(target)))
                throw new InvalidOperationException("Crossing coverage does not move the crossing");
            if (state.Active != null && state.Active.Value != world.Active(target))
                throw new InvalidOperationException("Crossing coverage does not change the crossing's activity");
            var circuits = CircuitsOf(target);
            if (setup != null && state.Placement != null && !setup.At(target, state.Placement)) setup.Move(target, state.Placement);
            if (state.Coverage != null) {
                var desired = Effective(circuits, state.Coverage);
                Validate(circuits, state.Coverage, true);
                circuits.Write(desired);
                var difference = circuits.Verify(desired);
                if (difference != null)
                    throw new InvalidOperationException($"The crossing's coverage didn't match the new setting: {difference}");
            }
            if (state.CrossingBell != null && state.CrossingBell != bellChoice?.BellDefinition(target)) {
                if (bellChoice == null) throw new InvalidPatchDefinitionException(CrossingBellChoice.Unavailable);
                bellChoice.SetBellDefinition(target, state.CrossingBell);
            }
        }
        public override bool Restore(object target, object snapshot) {
            try {
                var circuits = CircuitsOf(target);
                var captured = (Snapshot)snapshot;
                var restored = setup == null || captured.Setup == null || setup.Restore(target, captured.Setup);
                var bellChanged = captured.Bell != null && captured.Bell != bellChoice.BellDefinition(target);
                if (bellChanged) restored &= RestoreBell(target, captured.Bell);
                circuits.Write(captured.Coverage);
                var coverageRestored = circuits.Verify(captured.Coverage) == null;
                return coverageRestored && restored;
            } catch {
                return false;
            }
        }
        bool RestoreBell(object target, string bell) {
            try {
                bellChoice.SetBellDefinition(target, bell);
                return true;
            } catch {
                return false;
            }
        }
    }
    internal static class Placements {
        internal static bool Same(Placement a, Placement b) {
            if (a?.Position == null || b?.Position == null || a.Rotation == null || b.Rotation == null) return false;
            for (var i = 0; i < 3; i++) if (Math.Abs(a.Position[i] - b.Position[i]) > 0.01) return false;
            double dot = 0, la = 0, lb = 0;
            for (var i = 0; i < 4; i++) {
                dot += a.Rotation[i] * b.Rotation[i];
                la += a.Rotation[i] * a.Rotation[i];
                lb += b.Rotation[i] * b.Rotation[i];
            }
            return la > 0 && lb > 0 && Math.Abs(dot) / Math.Sqrt(la * lb) > 0.99999;
        }
    }
}
