// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RailroaderScenePatcher.Core {
    // The track a detection span covers: the route between two track locations.
    public sealed class SpanRange {
        public SpanRange(TrackLocation from, TrackLocation to) { From = from ?? throw new ArgumentNullException(nameof(from)); To = to ?? throw new ArgumentNullException(nameof(to)); }
        public TrackLocation From { get; }
        public TrackLocation To { get; }
        internal static bool Same(SpanRange a, SpanRange b) => a == null ? b == null : b != null && TrackLocation.Same(a.From, b.From) && TrackLocation.Same(a.To, b.To);
        // A range whose two ends lie on different segments, or are measured from different ends, names each end.
        public override string ToString() => From.Segment == To.Segment && From.End == To.End
            ? From.Segment + " end " + From.End + " " + Number(From.Distance) + " to " + Number(To.Distance) + " m"
            : End(From) + " to " + End(To);
        static string End(TrackLocation location) => location.Segment + " end " + location.End + " " + Number(location.Distance) + " m";
        static string Number(double value) => ShownNumber.Text(value);
    }
    public enum CircuitKind { Native, Tracks, Detached, Added }
    // What a crossing controller reports about the detection spans its circuits hold.
    public static class CircuitSpanProblems {
        // The key of a circuit as the Connections tab names it, from its island span's ID and the key of the detection
        // addition the patcher built the circuit for, or null for another circuit. An addition is keyed by its addition
        // key. A circuit with selected tracks holds owned spans whose IDs are the owned prefix, the circuit's key and
        // the role, perhaps numbered: its key is what lies between. A native circuit is keyed by its island span's ID.
        public static string CircuitKey(string island, string addition) {
            if (addition != null) return addition;
            if (island == null || !island.StartsWith(CrossingCoverageScene.OwnedPrefix, StringComparison.Ordinal)) return island;
            var key = island.Substring(CrossingCoverageScene.OwnedPrefix.Length);
            var dot = key.LastIndexOf('.');
            if (dot > 0 && dot < key.Length - 1 && key.Skip(dot + 1).All(Char.IsDigit)) key = key.Substring(0, dot);
            const string role = ".island";
            return key.EndsWith(role, StringComparison.Ordinal) ? key.Substring(0, key.Length - role.Length) : key;
        }
        // The problem of a circuit's span whose two ends do not both lie on an existing track segment, or null. circuit
        // is the circuit's key (CircuitKey); role is the span's role in the circuit; segments holds the IDs of the
        // existing track segments, or is null when the track graph could not be read: then only an end without a
        // segment is a problem, and the controller has one note (Unknown). The recovery is the one the controller's
        // Connections tab offers for the kind of circuit.
        public static string Unresolved(string circuit, string role, string span, string lower, string upper, ISet<string> segments) {
            var fault = UnresolvedFault(circuit, role, span, lower, upper, segments);
            if (fault == null) return null;
            return fault + " " + Recovery(circuit);
        }
        // The one recovery of a circuit's span finding: the edit on the controller's Connections tab that sets the
        // circuit's tracks or detaches it, or that sets an addition's tracks or deletes it.
        internal static string Recovery(string circuit) {
            var addition = DetectionAddition.Id(circuit);
            return addition == null ? RecoveryStart + "circuit " + ReferenceReadout.Id(ReferenceKind.Span, circuit, ReferenceStatus.Observed, captionNamesKind: true) + " and select tracks for this circuit or detach it."
                : RecoveryStart + "detection addition " + addition + " and select other tracks for this addition or delete it.";
        }
        const string RecoveryStart = "On the controller's Connections tab, click Edit ";
        // The problem of a crossing that no train triggers: no circuit of it detects. A duplicated crossing starts so,
        // until detection is added on its controller's Connections tab.
        public const string NoDetection = "Trains can't trigger this crossing until you add detection. On the controller's Connections tab, click Add detection.";
        public static InspectionProblem NoDetectionProblem() => new InspectionProblem(NoDetection, InspectionProblemKind.CrossingDetection);
        public static string Undetected(CrossingCoverage coverage) => coverage != null && coverage.Circuits.All(c => c.Value.Kind == CircuitKind.Detached) ? NoDetection : null;
        // What Unresolved reports, without its recovery.
        internal static string UnresolvedFault(string circuit, string role, string span, string lower, string upper, ISet<string> segments) {
            var name = SpanName(circuit, role, span);
            if (String.IsNullOrWhiteSpace(lower) || String.IsNullOrWhiteSpace(upper)) return name + " has an end with no track segment assigned.";
            if (segments == null) return null;
            var missing = new[] { lower, upper }.Where(id => !segments.Contains(id)).Distinct(StringComparer.Ordinal).ToArray();
            return missing.Length == 0 ? null : name + " refers to track that no longer exists. "
                + String.Join(", ", missing.Select(id => ReferenceReadout.Id(ReferenceKind.Segment, id, ReferenceStatus.Missing))) + ".";
        }
        // A circuit's span as the Connections tab names it: the circuit or addition, the span's role caption and its ID.
        internal static string SpanName(string circuit, string role, string span) {
            return ReferenceReadout.Circuit(circuit, ReferenceStatus.Observed) + " " + CircuitCoverage.RoleCaption(role) + " "
                + ReferenceReadout.Id(ReferenceKind.Span, span, ReferenceStatus.Observed);
        }
        // The one inspection note of a controller whose circuit spans could not be checked against the track graph.
        public static string Unknown(string graphError) => "Circuit span validity unknown. The track graph could not be read: " + graphError;
    }
    // The identity of a detection addition. Its ID is unique in the scene patch file of its supplying mod, and the
    // key joins it with that scene patch file's key, so additions of different mods never share an identity.
    public static class DetectionAddition {
        const string Prefix = "addition:";
        public static string Key(string owner, string id) {
            if (owner == null) throw new ArgumentNullException(nameof(owner));
            if (String.IsNullOrWhiteSpace(id)) throw new ArgumentException("An addition needs an ID", nameof(id));
            return Prefix + owner.Length.ToString(CultureInfo.InvariantCulture) + ":" + owner + id;
        }
        public static bool TryRead(string key, out string owner, out string id) {
            owner = id = null;
            if (key == null || !key.StartsWith(Prefix, StringComparison.Ordinal)) return false;
            var colon = key.IndexOf(':', Prefix.Length);
            if (colon < 0 || !Int32.TryParse(key.Substring(Prefix.Length, colon - Prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var length) || key.Length <= colon + 1 + length) return false;
            owner = key.Substring(colon + 1, length); id = key.Substring(colon + 1 + length);
            return true;
        }
        // The addition's ID, or null when the key names a native circuit.
        public static string Id(string key) => TryRead(key, out _, out var id) ? id : null;
        // How a circuit is named to the modder: a native circuit by its island span, an addition by its ID.
        public static string Name(string key) => TryRead(key, out _, out var id) ? "Added detection " + id : "Circuit " + key;
        // The stem of the IDs of the spans the patcher owns for the addition.
        internal static string SpanStem(string key) { TryRead(key, out var owner, out var id); return "added." + (owner.Length == 0 ? "" : owner + ".") + id; }
    }
    // The coverage of one circuit of a crossing: the map's own detection spans, explicitly selected tracks, detached from the crossing, or
    // a detection addition with its own tracks.
    public sealed class CircuitCoverage {
        public static readonly string[] Roles = { "approachA", "island", "approachB" };
        // The caption of a role, in words, as the Connections tab shows it: "approachA" reads "Approach A".
        public static string RoleCaption(string role) => role == "approachA" ? "Approach A" : role == "approachB" ? "Approach B" : role == "island" ? "Island" : role;
        public static readonly CircuitCoverage Detached = new CircuitCoverage(CircuitKind.Detached, null, null);
        CircuitCoverage(CircuitKind kind, SpanRange[] ranges, string[] spans) { Kind = kind; this.ranges = ranges; this.spans = spans; }
        readonly SpanRange[] ranges;
        readonly string[] spans;
        public CircuitKind Kind { get; }
        // The explicitly selected tracks in role order: approach A, island, approach B.
        public static CircuitCoverage Tracks(SpanRange approachA, SpanRange island, SpanRange approachB) =>
            new CircuitCoverage(CircuitKind.Tracks, new[] { approachA ?? throw new ArgumentNullException(nameof(approachA)), island ?? throw new ArgumentNullException(nameof(island)), approachB ?? throw new ArgumentNullException(nameof(approachB)) }, null);
        // A detection addition: a circuit the patcher adds to the crossing for explicitly selected tracks, in role order.
        public static CircuitCoverage Added(SpanRange approachA, SpanRange island, SpanRange approachB) =>
            new CircuitCoverage(CircuitKind.Added, new[] { approachA ?? throw new ArgumentNullException(nameof(approachA)), island ?? throw new ArgumentNullException(nameof(island)), approachB ?? throw new ArgumentNullException(nameof(approachB)) }, null);
        // The circuit's own spans, by ID in role order, as the map defines them, with the track each covers when it was read.
        public static CircuitCoverage Native(IReadOnlyList<string> spanIds, IReadOnlyList<SpanRange> spanRanges = null) {
            if (spanIds == null || spanIds.Count != 3) throw new ArgumentException("A circuit has three spans", nameof(spanIds));
            if (spanRanges != null && (spanRanges.Count != 3 || spanRanges.Any(r => r == null))) throw new ArgumentException("A circuit has three spans", nameof(spanRanges));
            return new CircuitCoverage(CircuitKind.Native, null, spanIds.ToArray()) { nativeRanges = spanRanges?.ToArray() };
        }
        // A detached circuit as read from the scene, with the track the map's own spans of the circuit cover, the track it
        // covered before it was detached. Those ranges are not part of its identity: every detach is the same coverage.
        internal static CircuitCoverage DetachedFrom(IReadOnlyList<SpanRange> spanRanges) =>
            spanRanges == null ? Detached : new CircuitCoverage(CircuitKind.Detached, null, null) { nativeRanges = spanRanges.ToArray() };
        SpanRange[] nativeRanges;
        // Null unless Kind is Tracks or Added.
        public IReadOnlyList<SpanRange> Ranges => ranges;
        // Null unless Kind is Native.
        public IReadOnlyList<string> SpanIds => spans;
        // The track the map's own spans cover in role order, each from its lower to its upper end; null unless Kind is
        // Native or Detached and the spans were read from the scene. It is not part of the coverage's identity.
        public IReadOnlyList<SpanRange> SpanRanges => nativeRanges;
        // The track each role covers now: the selected tracks, or the map's own spans as read. Null for a detached
        // circuit and for native spans that were not read.
        public IReadOnlyList<SpanRange> CurrentRanges => Kind == CircuitKind.Detached ? null : ranges ?? nativeRanges;
        // Whether these selected tracks are the track the map's own spans of the native circuit cover.
        internal static bool CoversNativeTrack(CircuitCoverage selected, CircuitCoverage native) =>
            selected?.Kind == CircuitKind.Tracks && native?.Kind == CircuitKind.Native && native.nativeRanges != null && selected.ranges.Zip(native.nativeRanges, SpanRange.Same).All(x => x);
        internal static bool Same(CircuitCoverage a, CircuitCoverage b) {
            if (a == null || b == null) return a == b;
            if (a.Kind != b.Kind) return false;
            if (a.ranges != null) return a.ranges.Zip(b.ranges, SpanRange.Same).All(x => x);
            if (a.Kind == CircuitKind.Native) return a.spans.SequenceEqual(b.spans, StringComparer.Ordinal);
            return true;
        }
        public override string ToString() {
            switch (Kind) {
                case CircuitKind.Detached: return "detached; it does not trigger the crossing";
                case CircuitKind.Native: return "the map's own detection spans: approach A " + spans[0] + ", island " + spans[1] + ", approach B " + spans[2];
                default: return (Kind == CircuitKind.Added ? "added for tracks approach A " : "selected tracks approach A ") + ranges[0] + "; island " + ranges[1] + "; approach B " + ranges[2];
            }
        }
    }
    // The detection coverage of a crossing by circuit. A circuit is named by the ID of the map's own island span, which identifies
    // it in the map. A mod's coverage lists only explicitly selected or detached circuits; an omitted circuit keeps its
    // effective coverage. An observed coverage lists every circuit of the crossing in its native order, followed by every
    // addition. An addition is named by its DetectionAddition key and exists only while a coverage lists it.
    public sealed class CrossingCoverage {
        readonly List<KeyValuePair<string, CircuitCoverage>> circuits;
        public CrossingCoverage(IEnumerable<KeyValuePair<string, CircuitCoverage>> circuits) : this(circuits, null) { }
        internal CrossingCoverage(IEnumerable<KeyValuePair<string, CircuitCoverage>> circuits, IEnumerable<string> residue) {
            Residue = (residue ?? Enumerable.Empty<string>()).ToArray();
            this.circuits = (circuits ?? throw new ArgumentNullException(nameof(circuits))).ToList();
            if (this.circuits.Any(c => String.IsNullOrWhiteSpace(c.Key) || c.Value == null)) throw new ArgumentException("Every circuit needs a name and a coverage");
            if (this.circuits.Select(c => c.Key).Distinct(StringComparer.Ordinal).Count() != this.circuits.Count) throw new ArgumentException("Circuit names must be unique");
            if (this.circuits.Any(c => (c.Value.Kind == CircuitKind.Added) != DetectionAddition.TryRead(c.Key, out _, out _))) throw new ArgumentException("An addition is named by its addition key, and only an addition");
        }
        // Whether the coverage lists every circuit and addition of its crossing, as an observation does. Applying a complete
        // coverage removes the additions it does not list; applying any other coverage keeps them.
        internal bool Complete { get; private set; }
        internal CrossingCoverage AsComplete() { Complete = true; return this; }
        // The coverage with every addition that has no owner yet given to the scene patch file that sets it.
        internal CrossingCoverage OwnedBy(string owner) {
            if (String.IsNullOrEmpty(owner) || !circuits.Any(c => c.Value.Kind == CircuitKind.Added)) return this;
            return new CrossingCoverage(circuits.Select(c => DetectionAddition.TryRead(c.Key, out var o, out var id) && o.Length == 0 ? new KeyValuePair<string, CircuitCoverage>(DetectionAddition.Key(owner, id), c.Value) : c), Residue) { Complete = Complete };
        }
        public IReadOnlyList<KeyValuePair<string, CircuitCoverage>> Circuits => circuits;
        // IDs of spans the patcher owns that stay registered without a circuit after an incomplete cleanup. Only observed
        // coverage holds them; any application removes them.
        public IReadOnlyList<string> Residue { get; }
        public CircuitCoverage this[string circuit] => circuits.FirstOrDefault(c => c.Key == circuit).Value;
        // The mod's circuits laid over the observed ones; an omitted circuit keeps its coverage.
        internal static CrossingCoverage Overlay(CrossingCoverage observed, CrossingCoverage modCoverage) {
            if (modCoverage == null) return observed;
            if (observed == null) return modCoverage;
            var result = observed.circuits.Select(c => new KeyValuePair<string, CircuitCoverage>(c.Key, modCoverage[c.Key] ?? c.Value)).ToList();
            result.AddRange(modCoverage.circuits.Where(c => observed[c.Key] == null));
            return new CrossingCoverage(result) { Complete = observed.Complete };
        }
        // Whether the circuit is the only one that still detects trains, so detaching it would be refused.
        public static bool LastCovered(CrossingCoverage coverage, string circuit) {
            if (coverage == null) return false;
            var covered = coverage.circuits.Where(c => c.Value.Kind != CircuitKind.Detached).ToList();
            return covered.Count == 1 && covered[0].Key == circuit;
        }
        // One line per circuit: what it covers now and what it would cover.
        internal static IReadOnlyList<string> Describe(CrossingCoverage current, CrossingCoverage desired) {
            if (current == null || desired == null) throw new InvalidOperationException("This object has no crossing coverage");
            var lines = new List<string>();
            string Before(CircuitCoverage value) => ReferenceReadout.Coverage(value, _ => ReferenceStatus.Unverified, _ => ReferenceStatus.Unverified);
            string Proposed(CircuitCoverage value) => ReferenceReadout.Coverage(value, _ => ReferenceStatus.Observed, _ => ReferenceStatus.Unverified);
            foreach (var circuit in desired.circuits) {
                var now = current[circuit.Key];
                var next = circuit.Value;
                var name = ReferenceReadout.Circuit(circuit.Key, ReferenceStatus.Unverified);
                if (CircuitCoverage.Same(now, next)) { lines.Add(name + ": retained, " + Proposed(next) + "."); continue; }
                if (next.Kind == CircuitKind.Added) {
                    lines.Add(name + ": " + (now == null ? "new, " + Proposed(next) + ". The patcher adds a circuit with three spans it owns; the native circuits stay as they are."
                        : Before(now) + " -> " + Proposed(next) + ". The spans the patcher owns for its previous tracks are removed."));
                    continue;
                }
                var line = name + ": " + Before(now) + " -> " + Proposed(next) + ".";
                if (now?.Kind == CircuitKind.Native) line += " The map's own detection spans "
                    + String.Join(", ", now.SpanIds.Select(id => ReferenceReadout.Id(ReferenceKind.Span, id, ReferenceStatus.Unverified)))
                    + " stay registered and stop triggering this crossing.";
                if (now?.Kind == CircuitKind.Tracks) line += " The spans the patcher owns for its previous tracks are removed.";
                lines.Add(line);
            }
            foreach (var circuit in current.circuits.Where(c => c.Value.Kind == CircuitKind.Added && desired[c.Key] == null))
                lines.Add(ReferenceReadout.Circuit(circuit.Key, ReferenceStatus.Unverified) + ": " + Before(circuit.Value)
                    + " -> deleted. Its circuit leaves the crossing and the spans the patcher owns for it are removed.");
            return lines;
        }
        internal static bool Same(CrossingCoverage a, CrossingCoverage b) {
            if (a == null || b == null) return a == b;
            return a.circuits.Count == b.circuits.Count && a.circuits.All(c => CircuitCoverage.Same(c.Value, b[c.Key])) && a.Residue.SequenceEqual(b.Residue, StringComparer.Ordinal);
        }
    }
    // The game-facing operations of the crossing-coverage capability.
    public interface ICrossingCoverageWorld {
        IEnumerable<string> MapIds { get; }
        IReadOnlyList<object> Resolve(TargetIdentity identity);
        // Why the controller does not conform to the supported crossing pattern, or null.
        string PatternProblem(object controller);
        // The controller still exists, but its scene is not reported as loaded, so it cannot be checked against its identity yet.
        bool Unsettled(object controller);
        // The circuits the controller currently evaluates, in order.
        IReadOnlyList<object> Circuits(object controller);
        // A circuit's three span references in role order.
        IReadOnlyList<object> Spans(object circuit);
        string SpanId(object span);
        SpanRange Range(object span);
        // The native route of a span, including any segments between its endpoints.
        IReadOnlyList<string> SegmentIds(object span);
        // The graph's span registered under the span's ID is this span.
        bool Registered(object span);
        // Some span is registered under the ID.
        bool IdRegistered(string id);
        // The span resolves both ends and covers track of positive length.
        bool Covers(object span);
        // The lengths of every loaded segment with this ID; one entry for a unique segment.
        IReadOnlyList<double> SegmentLengths(string segment);
        // Creates a span owned by the patcher for the controller, registered under the ID. Throws, leaving nothing behind, when it cannot.
        object CreateSpan(object controller, string id, SpanRange range);
        // Unregisters and destroys an owned span.
        void DestroySpan(object span);
        // Creates a circuit set for a detection addition, not yet evaluated by any controller and without spans.
        object CreateCircuit(object controller, string key);
        // The addition key of a circuit set the patcher created in this world, or null for a native set.
        string AdditionKey(object circuit);
        void SetSpans(object circuit, object approachA, object island, object approachB);
        void SetCircuits(object controller, IReadOnlyList<object> circuits);
        double[] Position(object controller);
        double[] Rotation(object controller);
        bool Active(object controller);
    }
    // Corrects and extends the detection coverage of an existing grade crossing. A circuit keeps the map's own detection spans, uses explicitly
    // selected tracks covered by spans the patcher owns, or is detached from the crossing. A detection addition is a further
    // circuit the patcher owns, with owned spans for explicitly selected extra tracks, evaluated after the native circuits. The map's own detection spans stay registered
    // and unchanged, so another consumer keeps them; the crossing simply stops evaluating them. Proximity never assigns
    // coverage, and the crossing is never disabled by this capability. A placement moves the grade-crossing setup as a
    // whole (WholeMove): its masts with their lights and gates and its bell move together, and its pads and detection
    // spans stay where they are, so the coverage is the same before and after. Without a whole move the capability
    // moves no crossing.
    public sealed class CrossingCoverageScene : IScene, IRelationshipScene, IVersionedScene, IRetainedScene, IDisposable, ICrossingEquipmentScene, ICrossingBellChoiceScene, IDependentOutputScene {
        public const string Structure = "crossing-coverage-v1", RequiredVersion = VersionRequirement.Delivery, ComponentType = "Track.Crossings.GradeCrossingController";
        // The start of the ID of every span the patcher owns (NewId); CircuitSpanProblems.CircuitKey reads it back.
        internal const string OwnedPrefix = "CrankyAnt.ScenePatcher.";
        sealed class Circuit { internal string Key; internal object Set; internal object[] Original; }
        // The native circuits of a controller as first observed in this load, and every span the patcher owns for it.
        // Added holds the circuits the patcher owns for detection additions; their Original is null.
        sealed class Baseline { internal List<Circuit> Circuits = new List<Circuit>(); internal List<Circuit> Added = new List<Circuit>(); internal List<object> Owned = new List<object>(); internal List<object> Equipment = new List<object>(); }
        // The coverage, equipment, layout, and bell sound a failed application restores.
        sealed class Snapshot { internal CrossingCoverage Coverage; internal CrossingEquipment Equipment; internal object Setup; internal string Bell; }
        sealed class ByReference : IEqualityComparer<object> {
            public new bool Equals(object a, object b) => ReferenceEquals(a, b);
            public int GetHashCode(object value) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(value);
        }
        readonly ICrossingCoverageWorld world;
        readonly Dictionary<object, Baseline> baselines = new Dictionary<object, Baseline>(new ByReference());
        readonly CrossingEquipmentPart equipment;
        readonly ICrossingBellChoiceWorld bellChoice;
        // The whole move of the setup, or null: the capability then moves no crossing.
        readonly WholeMove setup;
        // Without an equipment world the crossing-equipment relationship is refused; without a whole move, a placement.
        public CrossingCoverageScene(ICrossingCoverageWorld world, Capability capability, ICrossingEquipmentWorld equipment = null, WholeMove setup = null, ICrossingBellChoiceWorld bellChoice = null) {
            this.world = world ?? throw new ArgumentNullException(nameof(world)); Capability = capability; this.setup = setup;
            this.bellChoice = bellChoice ?? equipment as ICrossingBellChoiceWorld;
            if (equipment != null) this.equipment = new CrossingEquipmentPart(equipment, setup);
        }
        IReadOnlyList<CrossingBellOption> ICrossingBellChoiceScene.BellOptions(object target) =>
            bellChoice?.BellOptions(target) ?? Array.Empty<CrossingBellOption>();
        // The terrain output that follows a ground mask of the setup after a whole move, by the crossing controller.
        public DependentOutput Output(object target) => setup?.Output(target) ?? DependentOutput.None;
        public void RetryOutput(object target) => setup?.RetryOutput(target);
        // Why a track-following placement of a crossing controller is refused before any change.
        public const string NoFollowing = "A grade-crossing setup uses fixed placement. Track-following placement does not apply to it";
        public const string NoActivity = "A crossing controller can't be enabled or disabled. Its modification takes a placement and crossing relationships";
        // Whether a placement of a controller moves its setup as a whole; without it this capability moves no crossing.
        public bool MovesSetup => setup != null;
        public string DistanceRefusal(object target) => setup?.DistanceRefusal(target);
        // Whether this crossing capability can add equipment.
        public bool EquipmentAvailable => equipment != null;
        // The loaded devices scene patch editing offers as equipment sources for the controller, eligible or with their rejection reason.
        public IReadOnlyList<SourceCandidate> EquipmentCandidates(object target) {
            if (equipment == null) throw new InvalidOperationException("Crossing equipment editing is unavailable");
            BaselineOf(target);
            return equipment.Candidates(target);
        }
        // The initialization and culling state of one addition, or null when it is not present.
        public string EquipmentStatus(object target, string scope, string id) => equipment?.Status(BaselineOf(target).Equipment, scope ?? "", id);
        public Placement EquipmentInMap(object target, Placement recorded) => equipment == null ? recorded : equipment.InMap(target, recorded);
        public Placement RecordEquipment(object target, Placement inMap) => equipment == null ? inMap : equipment.Recorded(target, inMap);
        public bool EquipmentLeftover(object target, ObjectState desired) {
            if (equipment == null || desired?.Equipment == null) return false;
            var baseline = BaselineOf(target);
            var state = desired.Equipment.Complete ? desired.Equipment : CrossingEquipment.Overlay(equipment.Observed(target, baseline.Equipment), desired.Equipment);
            return equipment.Clears(baseline.Equipment, state);
        }
        public IEnumerable<string> MapIds => world.MapIds;
        public Capability Capability { get; }
        public IReadOnlyList<object> Resolve(TargetIdentity identity) {
            if (identity.Structure != null && identity.Structure != Structure) return Array.Empty<object>();
            return world.Resolve(identity) ?? Array.Empty<object>();
        }
        public string MinimumPatcherVersion(TargetIdentity target) => VersionRequirement.For(target, Structure, ComponentType, RequiredVersion);
        // Spans the patcher owns for the controller in this load, for inspection.
        public IReadOnlyList<object> OwnedSpans(object target) => baselines.TryGetValue(target, out var b) ? b.Owned.ToArray() : Array.Empty<object>();
        public IReadOnlyList<string> CoveredSegments(object target) {
            return world.Circuits(target).SelectMany(world.Spans).Where(span => span != null)
                .SelectMany(world.SegmentIds).Where(id => !String.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).ToArray();
        }
        // The segment the selected role's From end, or with to its To end, currently lies on, or null when the circuit or
        // role has no span.
        public SelectionIdentity RoleSegment(object target, string circuit, int role, bool to = false) {
            var span = CircuitSpans(target, circuit).ElementAtOrDefault(role);
            var range = span == null ? null : world.Range(span);
            var segment = range == null ? null : to ? range.To.Segment : range.From.Segment;
            return String.IsNullOrWhiteSpace(segment) ? null : SelectionIdentity.Graph(SelectionKind.TrackSegment, segment);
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
        public const string NoCircuits = "The crossing has no circuits";
        bool IsModObject(object target) => world is IModObjectCrossings made && made.IsModObject(target);
        // A duplicated crossing's modification holds the placement it was built at; the capability still moves no crossing.
        bool BuiltAt(object target, Placement placement) => IsModObject(target) && placement.Following == null && Placements.Same(placement, new Placement(world.Position(target), world.Rotation(target)));
        Baseline BaselineOf(object target) {
            if (baselines.TryGetValue(target, out var known)) return known;
            var problem = world.PatternProblem(target);
            if (problem != null) throw new InvalidOperationException(problem);
            var baseline = new Baseline();
            foreach (var set in world.Circuits(target) ?? Array.Empty<object>()) {
                var spans = (world.Spans(set) ?? Array.Empty<object>()).ToArray();
                if (set == null || spans.Length != 3 || spans.Any(s => s == null)) throw new InvalidOperationException("A circuit of this crossing lacks one of its three spans");
                // A retained world still holds the additions an earlier load built; they stay owned and are reconciled, not taken for native circuits.
                var addition = world.AdditionKey(set);
                if (addition != null) {
                    if (!DetectionAddition.TryRead(addition, out _, out _) || baseline.Added.Any(c => c.Key == addition)) throw new InvalidOperationException("The crossing has an added circuit this patcher cannot identify. " + WindowGuidance.ReloadBeforeEditing);
                    baseline.Added.Add(new Circuit { Key = addition, Set = set });
                    baseline.Owned.AddRange(spans.Where(s => !baseline.Owned.Any(o => ReferenceEquals(o, s))));
                    continue;
                }
                if (spans.Any(s => !world.Registered(s))) throw new InvalidOperationException("A span of this crossing is not registered in the track graph under its ID. " + WindowGuidance.ReloadBeforeEditing);
                // Spans under the patcher's prefix are never native: an earlier patcher state left this circuit patched.
                if (spans.Any(s => (world.SpanId(s) ?? "").StartsWith(OwnedPrefix, StringComparison.Ordinal))) throw new InvalidOperationException("A circuit of this crossing uses spans an earlier patcher state created, so its native coverage is unknown. " + WindowGuidance.ReloadBeforeEditing);
                var key = world.SpanId(spans[1]);
                if (String.IsNullOrWhiteSpace(key)) throw new InvalidOperationException("The island span of a circuit has no ID; the circuit cannot be identified");
                if (baseline.Circuits.Any(c => c.Key == key || ReferenceEquals(c.Set, set)))
                    throw new ReferenceCheckException("Two circuits of this crossing share island span " + key + "; they cannot be told apart",
                        "Two circuits of this crossing share their island " + ReferenceReadout.Id(ReferenceKind.Span, key, ReferenceStatus.Ambiguous) + ".");
                baseline.Circuits.Add(new Circuit { Key = key, Set = set, Original = spans });
            }
            // A duplicated crossing starts without a circuit: its detection is what its mod adds.
            if (baseline.Circuits.Count == 0 && !IsModObject(target)) throw new InvalidOperationException(NoCircuits);
            // Additions an earlier application left in this world are adopted, so a repeated application reconciles them.
            equipment?.Adopt(target, baseline.Equipment);
            baselines.Add(target, baseline);
            return baseline;
        }
        // Removes the spans and equipment the patcher owns for a crossing that no longer stands under its identity, and forgets the crossing.
        // The map's own detection spans and circuits stay in place. The next release retries any owned spans still registered.
        public void Release(object target) {
            if (!baselines.TryGetValue(target, out var baseline)) return;
            string problem = null;
            foreach (var span in baseline.Owned.ToList()) {
                try { Retire(baseline, span); } catch (Exception e) { problem = problem ?? PatcherLog.Reason(e); }
            }
            if (equipment != null) problem = equipment.ReleaseAll(baseline.Equipment) ?? problem;
            if (baseline.Owned.Count > 0) throw new InvalidOperationException("owned span " + String.Join(", ", baseline.Owned.Select(world.SpanId)) + " remains registered" + (problem == null ? "" : ": " + problem));
            if (baseline.Equipment.Count > 0) throw new InvalidOperationException("added equipment remains" + (problem == null ? "" : ": " + problem));
            bellChoice?.SetBellDefinition(target, null);
            baselines.Remove(target);
        }
        public bool Unsettled(object target) => world.Unsettled(target);
        // Ends this state while the scene may stay, as a mod reload or unload without a scene unload would: every crossing it changed returns to
        // the map's own circuits and detection spans for that crossing, and the spans the patcher owns are removed, so a later state records the true native
        // coverage. A crossing that is gone or no longer conforms has nothing to return to; its owned spans are still removed.
        // Nothing here throws: what cannot be restored stays, and a later state refuses to take it for native coverage.
        public void Dispose() {
            foreach (var entry in baselines.ToArray()) {
                var target = entry.Key; var baseline = entry.Value;
                try {
                    if (world.PatternProblem(target) == null) {
                        var native = baseline.Circuits.Select(c => new KeyValuePair<string, CircuitCoverage>(c.Key, CircuitCoverage.Native(c.Original.Select(world.SpanId).ToArray())));
                        Write(target, baseline, new CrossingCoverage(native).AsComplete());
                    }
                } catch { /* The remaining patched state stays recognisable by its owned span IDs. */ }
                foreach (var span in baseline.Owned.ToList()) { try { Retire(baseline, span); } catch { } }
                try { equipment?.ReleaseAll(baseline.Equipment); } catch { }
                try { bellChoice?.SetBellDefinition(target, null); } catch { }
            }
            baselines.Clear();
        }
        public void Preflight(object target) {
            var problem = world.PatternProblem(target);
            if (problem != null) throw new InvalidOperationException(problem);
            var baseline = BaselineOf(target);
            var difference = Coherence(target, baseline, false, out var readout);
            if (difference != null) {
                const string context = "The crossing's circuits differ from their native or patched coverage: ";
                throw new ReferenceCheckException(context + difference + ". " + WindowGuidance.ReloadBeforeEditing,
                    context + (readout ?? difference) + ". " + WindowGuidance.ReloadBeforeEditing);
            }
        }
        // The equipment an application converges on, or null when it leaves the additions as they are. An operation that leaves
        // them alone neither checks nor touches them, so a faulty addition does not block coverage edits of the same crossing.
        // A wrapper whose copy is gone is not built, so it is not observed: its own mod's set builds it fresh or removes it.
        CrossingEquipment EquipmentChange(object target, Baseline baseline, CrossingEquipment state) {
            if (state == null) return null;
            var observed = equipment.Observed(target, baseline.Equipment);
            var desired = state.Complete ? state : CrossingEquipment.Overlay(observed, state);
            return CrossingEquipment.Same(desired, observed) && !equipment.Clears(baseline.Equipment, desired) ? null : desired;
        }
        public void CheckRelationships(object target, ObjectState state) {
            if (state == null) return;
            if (state.CrossingBell != null) {
                if (bellChoice == null) throw new InvalidPatchDefinitionException(CrossingBellChoice.Unavailable);
                bellChoice.CheckBellDefinition(target, state.CrossingBell);
            }
            if (setup == null) {
                if ((state.Placement != null && !BuiltAt(target, state.Placement)) || state.Active != null) throw new InvalidOperationException("This controller supports crossing relationships only. The game controls its placement and activity.");
            } else {
                if (state.Active != null) throw new InvalidOperationException(NoActivity);
                var refusal = state.Placement == null ? null : state.Placement.Following != null ? NoFollowing : setup.Refusal(target, state.Placement);
                if (refusal != null) throw new InvalidOperationException(refusal);
            }
            if (state.Marker != null) throw new InvalidOperationException("This object has no supported track-marker relationship");
            if (state.Equipment != null) {
                if (equipment == null) throw new InvalidOperationException("Crossing equipment editing is unavailable");
                var baseline = BaselineOf(target);
                equipment.Check(target, state.Equipment, baseline.Equipment);
                var change = EquipmentChange(target, baseline, state.Equipment);
                if (change != null) {
                    var refusal = equipment.Refusal(baseline.Equipment, change);
                    if (refusal != null) throw new InvalidOperationException(refusal);
                }
            }
            if (state.Starter != null) throw new InvalidPatchDefinitionException(StarterPlacements.NotAStarter);
            if (state.Coverage == null) return;
            // A complete coverage is an effective state, which may hold circuits on the map's own detection spans.
            Validate(target, BaselineOf(target), state.Coverage, state.Coverage.Complete);
        }
        // This mod's coverage names circuits of this crossing with selected tracks or a detach, and additions with their tracks; an
        // applied coverage may also return a circuit to the map's own detection spans. At least one circuit or addition must keep detection.
        void Validate(object target, Baseline baseline, CrossingCoverage coverage, bool allowNative) {
            foreach (var circuit in coverage.Circuits) {
                var own = baseline.Circuits.FirstOrDefault(c => c.Key == circuit.Key);
                if (circuit.Value.Kind == CircuitKind.Added) { if (own != null) throw new InvalidOperationException(DetectionAddition.Name(circuit.Key) + " shares its name with a native circuit of this crossing"); }
                else if (own == null) throw new ReferenceCheckException("Circuit " + circuit.Key + " is not a circuit of this crossing; the reference is obsolete or names another map",
                    ReferenceReadout.Circuit(circuit.Key, ReferenceStatus.Missing) + " is absent from this crossing.");
                if (circuit.Value.Kind == CircuitKind.Native && (!allowNative || !circuit.Value.SpanIds.SequenceEqual(own.Original.Select(world.SpanId), StringComparer.Ordinal)))
                    throw new ReferenceCheckException("Circuit " + circuit.Key + " needs selected tracks or an explicit detach",
                        ReferenceReadout.Circuit(circuit.Key, ReferenceStatus.Observed) + " needs selected tracks or an explicit detach.");
                if (circuit.Value.Ranges == null) continue;
                for (var i = 0; i < 3; i++) {
                    var problem = Unresolved(circuit.Value.Ranges[i], out var readout);
                    if (problem != null) throw new ReferenceCheckException(DetectionAddition.Name(circuit.Key) + " " + CircuitCoverage.Roles[i] + ": " + problem,
                        ReferenceReadout.Circuit(circuit.Key, ReferenceStatus.Observed) + " " + CircuitCoverage.RoleCaption(CircuitCoverage.Roles[i]) + ": " + (readout ?? problem));
                }
            }
            var effective = Effective(target, baseline, coverage);
            // A duplicated crossing has no circuit of the map: without an addition it detects nothing, as it started.
            if (effective.Circuits.Count != 0 && effective.Circuits.All(c => c.Value.Kind == CircuitKind.Detached)) throw new InvalidOperationException("Detaching every circuit would leave the crossing without detection. " + WindowGuidance.KeepOneCircuit);
        }
        // The coverage an application converges on: a complete coverage as it stands, any other laid over the observed one.
        CrossingCoverage Effective(object target, Baseline baseline, CrossingCoverage coverage) => coverage.Complete ? coverage : CrossingCoverage.Overlay(Observed(target, baseline), coverage);
        string Unresolved(SpanRange range, out string readout) {
            readout = null;
            foreach (var location in new[] { range.From, range.To }) {
                if (location.End != "a" && location.End != "b") return "end must be \"a\" or \"b\"";
                var lengths = world.SegmentLengths(location.Segment) ?? Array.Empty<double>();
                if (lengths.Count == 0) {
                    readout = ReferenceReadout.Location(location, ReferenceStatus.Missing);
                    return "track segment " + location.Segment + " is missing";
                }
                if (lengths.Count > 1) {
                    readout = ReferenceReadout.Location(location, ReferenceStatus.Ambiguous);
                    return "track segment " + location.Segment + " is ambiguous";
                }
                if (Double.IsNaN(location.Distance) || location.Distance < 0 || location.Distance > lengths[0] + TrackLocation.DistanceTolerance) {
                    readout = ReferenceReadout.Location(location, ReferenceStatus.Observed) + " is outside the segment's " + ReferenceReadout.Metres(lengths[0]) + " length";
                    return "distance " + ShownNumber.Text(location.Distance) + " lies outside segment " + location.Segment;
                }
            }
            if (TrackLocation.Same(range.From, range.To)) return "the selected track has no length";
            return null;
        }
        public object Capture(object target) { var baseline = BaselineOf(target); return new Snapshot { Coverage = Observed(target, baseline), Equipment = equipment?.Observed(target, baseline.Equipment), Setup = setup?.Capture(target), Bell = bellChoice?.BellDefinition(target) }; }
        public ObjectState Read(object target) {
            var baseline = BaselineOf(target);
            return new ObjectState(new Placement(world.Position(target), world.Rotation(target)), world.Active(target), null, Observed(target, baseline), equipment?.Observed(target, baseline.Equipment), null, bellChoice?.BellDefinition(target));
        }
        CrossingCoverage Observed(object target, Baseline baseline) {
            var members = world.Circuits(target) ?? Array.Empty<object>();
            var circuits = baseline.Circuits.Select(c => new KeyValuePair<string, CircuitCoverage>(c.Key, Classify(c, members, baseline))).ToList();
            foreach (var added in baseline.Added.Where(c => members.Any(m => ReferenceEquals(m, c.Set))))
                circuits.Add(new KeyValuePair<string, CircuitCoverage>(added.Key, Classify(added, members, baseline)));
            var inUse = baseline.Circuits.Concat(baseline.Added).Where(c => members.Any(m => ReferenceEquals(m, c.Set))).SelectMany(c => world.Spans(c.Set) ?? Array.Empty<object>()).ToList();
            return new CrossingCoverage(circuits, baseline.Owned.Where(o => !inUse.Any(u => ReferenceEquals(u, o)) && world.Registered(o)).Select(world.SpanId)).AsComplete();
        }
        CircuitCoverage Classify(Circuit circuit, IReadOnlyList<object> members, Baseline baseline) {
            if (!members.Any(m => ReferenceEquals(m, circuit.Set))) return circuit.Original == null ? CircuitCoverage.Detached : CircuitCoverage.DetachedFrom(NativeRanges(circuit.Original));
            var spans = (world.Spans(circuit.Set) ?? Array.Empty<object>()).ToArray();
            var owned = spans.Length == 3 && spans.All(s => s != null && baseline.Owned.Any(o => ReferenceEquals(o, s)));
            if (circuit.Original == null) return owned ? CircuitCoverage.Added(world.Range(spans[0]), world.Range(spans[1]), world.Range(spans[2])) : throw new InvalidOperationException(DetectionAddition.Name(circuit.Key) + " uses spans this patcher does not own");
            if (spans.Length == 3 && spans.Zip(circuit.Original, ReferenceEquals).All(x => x)) return CircuitCoverage.Native(circuit.Original.Select(world.SpanId).ToArray(), NativeRanges(circuit.Original));
            if (owned) return CircuitCoverage.Tracks(world.Range(spans[0]), world.Range(spans[1]), world.Range(spans[2]));
            const string mismatch = " uses spans other than the map's own detection spans for this circuit or spans this patcher owns";
            throw new ReferenceCheckException("Circuit " + circuit.Key + mismatch, ReferenceReadout.Circuit(circuit.Key, ReferenceStatus.Observed) + mismatch);
        }
        // The track the map's own spans cover, or null when a span's ends cannot be read.
        SpanRange[] NativeRanges(object[] spans) {
            try { var read = spans.Select(world.Range).ToArray(); return read.Any(r => r == null) ? null : read; } catch (Exception) { return null; }
        }
        public void Apply(object target, ObjectState state) {
            if (state.Marker != null) throw new InvalidOperationException("This object has no supported track-marker relationship");
            if (setup == null && state.Placement != null && !Placements.Same(state.Placement, new Placement(world.Position(target), world.Rotation(target)))) throw new InvalidOperationException("Crossing coverage does not move the crossing");
            if (state.Active != null && state.Active.Value != world.Active(target)) throw new InvalidOperationException("Crossing coverage does not change the crossing's activity");
            if (state.Equipment != null && equipment == null) throw new InvalidOperationException("Crossing equipment editing is unavailable");
            var baseline = BaselineOf(target);
            if (setup != null && state.Placement != null && !setup.At(target, state.Placement)) MoveSetup(target, baseline, state.Placement);
            if (state.Coverage != null) {
                var desired = Effective(target, baseline, state.Coverage);
                Validate(target, baseline, state.Coverage, true);
                Write(target, baseline, desired);
                var difference = Verify(target, baseline, desired, out var readout);
                if (difference != null) throw new ReferenceCheckException("Applied crossing coverage did not verify: " + difference,
                    "Applied crossing coverage did not verify: " + (readout ?? difference));
            }
            // A complete set replaces the additions; a mod's set adds or replaces its own and leaves the others.
            var change = EquipmentChange(target, baseline, state.Equipment);
            if (change != null) {
                var desired = change;
                equipment.Write(target, baseline.Equipment, desired);
                var difference = equipment.Verify(target, baseline.Equipment, desired);
                if (difference != null) throw new InvalidOperationException("Applied crossing equipment did not verify: " + difference);
            }
            if (state.CrossingBell != null && state.CrossingBell != bellChoice?.BellDefinition(target)) {
                if (bellChoice == null) throw new InvalidPatchDefinitionException(CrossingBellChoice.Unavailable);
                bellChoice.SetBellDefinition(target, state.CrossingBell);
            }
        }
        void MoveSetup(object target, Baseline baseline, Placement placement) {
            var before = equipment?.Observed(target, baseline.Equipment);
            setup.Move(target, placement);
            if (before != null && !equipment.Carried(target, baseline.Equipment, before))
                throw new InvalidOperationException("Added crossing equipment did not move with the setup");
        }
        public bool Restore(object target, object snapshot) {
            try {
                var baseline = BaselineOf(target);
                var captured = (Snapshot)snapshot;
                // The setup returns first: the equipment then stands in the controller as it was captured.
                var restored = setup == null || captured.Setup == null || setup.Restore(target, captured.Setup);
                if (captured.Bell != null && captured.Bell != bellChoice.BellDefinition(target)) {
                    try { bellChoice.SetBellDefinition(target, captured.Bell); }
                    catch { restored = false; }
                }
                EmptyEquipmentObjectException leftover = null;
                // Equipment first: an addition rebuilt from its source does not depend on the coverage, and a failure of one
                // part still lets the other restore.
                // The captured equipment holds the built additions. An addition whose copy was already gone ends not built: a
                // copy the failed attempt built for it is retired, and a wrapper the attempt left stays.
                if (captured.Equipment != null && equipment != null && EquipmentChange(target, baseline, captured.Equipment) != null) {
                    try { equipment.Write(target, baseline.Equipment, captured.Equipment); restored &= equipment.Verify(target, baseline.Equipment, captured.Equipment) == null; }
                    catch (EmptyEquipmentObjectException e) { leftover = e; restored = false; }
                    catch { restored = false; }
                }
                Write(target, baseline, captured.Coverage);
                var coverageRestored = Verify(target, baseline, captured.Coverage, out _) == null;
                // Preserve the typed failure only when coverage and all other equipment checks passed.
                if (coverageRestored && leftover != null) throw leftover;
                return coverageRestored && restored;
            } catch (EmptyEquipmentObjectException) { throw; }
            catch { return false; }
        }
        // Converges the controller on the complete coverage from any state this adapter can leave: every circuit holds its native
        // spans or owned spans covering exactly its selected tracks, every listed addition has one owned circuit with such spans,
        // the controller evaluates the circuits that are not detached in their native order followed by the additions in key
        // order, and no other owned circuit or span remains. Matching owned circuits and spans are reused, so repeating an
        // application creates nothing, and the order of the additions never depends on the order they were written in.
        void Write(object target, Baseline baseline, CrossingCoverage coverage) {
            var used = new List<object>();
            var created = new List<object>();
            var assignment = new Dictionary<Circuit, object[]>();
            var additions = new List<Circuit>();
            try {
                foreach (var entry in coverage.Circuits.Where(c => c.Value.Kind == CircuitKind.Added).OrderBy(c => c.Key, StringComparer.Ordinal))
                    additions.Add(baseline.Added.FirstOrDefault(c => c.Key == entry.Key) ?? new Circuit { Key = entry.Key });
                foreach (var circuit in baseline.Circuits.Concat(additions)) {
                    var wanted = coverage[circuit.Key] ?? throw new InvalidOperationException("Circuit " + circuit.Key + " has no coverage to apply");
                    if (wanted.Ranges == null) { assignment[circuit] = circuit.Original; continue; }
                    var current = circuit.Set == null ? Array.Empty<object>() : (world.Spans(circuit.Set) ?? Array.Empty<object>()).ToArray();
                    var spans = new object[3];
                    for (var i = 0; i < 3; i++) {
                        var range = wanted.Ranges[i];
                        bool Fits(object s) => s != null && baseline.Owned.Any(o => ReferenceEquals(o, s)) && !used.Any(u => ReferenceEquals(u, s)) && world.Registered(s) && SpanRange.Same(world.Range(s), range);
                        var reuse = current.Length == 3 && Fits(current[i]) ? current[i] : baseline.Owned.FirstOrDefault(Fits);
                        if (reuse == null) {
                            reuse = world.CreateSpan(target, NewId(circuit.Original == null ? DetectionAddition.SpanStem(circuit.Key) : circuit.Key, CircuitCoverage.Roles[i]), range) ?? throw new InvalidOperationException("The owned span was not created");
                            created.Add(reuse); baseline.Owned.Add(reuse);
                        }
                        used.Add(reuse); spans[i] = reuse;
                    }
                    assignment[circuit] = spans;
                }
                // New spans must be registered and cover their track before any circuit refers to them.
                foreach (var span in created) if (!world.Registered(span) || !world.Covers(span)) throw new InvalidOperationException("The owned span " + world.SpanId(span) + " did not register or covers no track");
#if SCENE_PATCHER_FAULTS
                if (created.Count > 0 && additions.Any(a => a.Set == null)) FaultInjection.TripBetweenAdditionSteps();
#endif
                // A new circuit set stays outside the controller until its spans are set.
                foreach (var addition in additions.Where(a => a.Set == null)) addition.Set = world.CreateCircuit(target, addition.Key) ?? throw new InvalidOperationException("The added circuit was not created");
#if SCENE_PATCHER_FAULTS
            // An injected interruption leaves the spans it built, as a stopped attempt would.
            } catch (Exception e) when (!FaultInjection.IsInterruption(e)) {
#else
            } catch {
#endif
                foreach (var span in created) { try { Retire(baseline, span); } catch { } }
                throw;
            }
            // From here the additions are owned state: a failure leaves them for the restoration to remove.
            foreach (var addition in additions.Where(a => !baseline.Added.Contains(a))) baseline.Added.Add(addition);
            foreach (var circuit in baseline.Circuits.Concat(additions)) {
                var spans = assignment[circuit];
                var current = (world.Spans(circuit.Set) ?? Array.Empty<object>()).ToArray();
                if (current.Length != 3 || !current.Zip(spans, ReferenceEquals).All(x => x)) world.SetSpans(circuit.Set, spans[0], spans[1], spans[2]);
            }
            var members = baseline.Circuits.Where(c => coverage[c.Key].Kind != CircuitKind.Detached).Concat(additions).Select(c => c.Set).ToList();
            var now = world.Circuits(target) ?? Array.Empty<object>();
            if (now.Count != members.Count || !now.Zip(members, ReferenceEquals).All(x => x)) world.SetCircuits(target, members);
            // A deleted addition's circuit has left the controller; its spans are retired below.
            baseline.Added.RemoveAll(c => !additions.Contains(c));
            foreach (var span in baseline.Owned.Where(o => !used.Any(u => ReferenceEquals(u, o))).ToList()) {
                Retire(baseline, span);
            }
        }
        // An owned span that stays registered after its destruction remains owned, so the next check reports it as residue.
        void Retire(Baseline baseline, object span) {
            world.DestroySpan(span);
            if (!world.Registered(span)) baseline.Owned.Remove(span);
        }
        string NewId(string key, string role) {
            var stem = OwnedPrefix + key + "." + role;
            var id = stem;
            for (var n = 2; world.IdRegistered(id); n++) id = stem + "." + n;
            return id;
        }
        string Verify(object target, Baseline baseline, CrossingCoverage coverage, out string readout) {
            readout = null;
            CrossingCoverage observed;
            try { observed = Observed(target, baseline); } catch (InvalidOperationException e) { readout = ReferenceReadout.WindowReason(e); return PatcherLog.Reason(e); }
            string Show(CircuitCoverage circuit) => ReferenceReadout.Coverage(circuit, _ => ReferenceStatus.Unverified, _ => ReferenceStatus.Unverified);
            foreach (var circuit in coverage.Circuits) {
                var actual = observed[circuit.Key];
                if (CircuitCoverage.Same(actual, circuit.Value)) continue;
                readout = ReferenceReadout.Circuit(circuit.Key, actual == null ? ReferenceStatus.Missing : ReferenceStatus.Observed)
                    + " shows " + Show(actual) + ". Expected " + Show(circuit.Value);
                return DetectionAddition.Name(circuit.Key) + " is " + (actual?.ToString() ?? "absent") + ", expected " + circuit.Value;
            }
            var left = observed.Circuits.FirstOrDefault(c => coverage[c.Key] == null);
            if (left.Key != null) {
                readout = ReferenceReadout.Circuit(left.Key, ReferenceStatus.Observed) + " remains on the crossing";
                return DetectionAddition.Name(left.Key) + " remains on the crossing";
            }
            return Coherence(target, baseline, true, out readout);
        }
        // Null when the controller evaluates only its own circuits in native order, each holding the map's own detection spans or owned
        // spans, followed by the additions the patcher owns in key order, every one of the map's own detection spans stays registered, and exactly the
        // owned spans in use are registered and cover track.
        // Residue left by an incomplete cleanup does not refuse an edit: the next application removes it, and until then the
        // observed coverage differs from any scene patch file so a recheck applies it.
        string Coherence(object target, Baseline baseline, bool residue, out string readout) {
            readout = null;
            var members = world.Circuits(target) ?? Array.Empty<object>();
            if (members.Any(m => !baseline.Circuits.Concat(baseline.Added).Any(c => ReferenceEquals(c.Set, m)))) return "the crossing evaluates a circuit that is not one of its own";
            if (members.Distinct(new ByReference()).Count() != members.Count) return "the crossing evaluates a circuit twice";
            var order = baseline.Circuits.Concat(baseline.Added.OrderBy(c => c.Key, StringComparer.Ordinal)).Where(c => members.Any(m => ReferenceEquals(m, c.Set))).Select(c => c.Set);
            if (!order.SequenceEqual(members, new ByReference())) return "the crossing's circuits are out of their native order";
            var inUse = new List<object>();
            foreach (var circuit in baseline.Circuits.Concat(baseline.Added)) {
                var member = members.Any(m => ReferenceEquals(m, circuit.Set));
                // An addition outside the controller is one a failed application left behind; its spans count as residue below.
                if (circuit.Original == null && !member) continue;
                try { Classify(circuit, members, baseline); } catch (InvalidOperationException e) { readout = ReferenceReadout.WindowReason(e); return PatcherLog.Reason(e); }
                if (member) inUse.AddRange((world.Spans(circuit.Set) ?? Array.Empty<object>()).Where(s => baseline.Owned.Any(o => ReferenceEquals(o, s))));
                var lost = circuit.Original?.FirstOrDefault(s => !world.Registered(s));
                if (lost != null) {
                    var id = world.SpanId(lost);
                    readout = "The map's " + ReferenceReadout.Id(ReferenceKind.Span, id, ReferenceStatus.Missing) + " has no registration";
                    return "detection span " + id + " from the map is no longer registered";
                }
            }
            foreach (var span in baseline.Owned) {
                if (!inUse.Any(u => ReferenceEquals(u, span))) {
                    if (!residue) continue;
                    var id = world.SpanId(span);
                    readout = "The patcher's " + ReferenceReadout.Id(ReferenceKind.Span, id, ReferenceStatus.Unverified) + " remains without a circuit";
                    return "owned span " + id + " remains without a circuit";
                }
                if (!world.Registered(span)) {
                    var id = world.SpanId(span);
                    readout = "The patcher's " + ReferenceReadout.Id(ReferenceKind.Span, id, ReferenceStatus.Missing) + " has no registration";
                    return "owned span " + id + " is not registered";
                }
                if (!world.Covers(span)) {
                    var id = world.SpanId(span);
                    readout = "The patcher's " + ReferenceReadout.Id(ReferenceKind.Span, id, ReferenceStatus.Observed) + " covers no track";
                    return "owned span " + id + " covers no track";
                }
            }
            return null;
        }
    }
    internal static class Placements {
        internal static bool Same(Placement a, Placement b) {
            if (a == null || b == null || a.Position == null || b.Position == null || a.Rotation == null || b.Rotation == null) return false;
            for (var i = 0; i < 3; i++) if (Math.Abs(a.Position[i] - b.Position[i]) > 0.01) return false;
            double dot = 0, la = 0, lb = 0;
            for (var i = 0; i < 4; i++) { dot += a.Rotation[i] * b.Rotation[i]; la += a.Rotation[i] * a.Rotation[i]; lb += b.Rotation[i] * b.Rotation[i]; }
            return la > 0 && lb > 0 && Math.Abs(dot) / Math.Sqrt(la * lb) > 0.99999;
        }
    }
}
