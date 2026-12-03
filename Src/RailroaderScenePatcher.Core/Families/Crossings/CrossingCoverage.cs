// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Families.Crossings {
    public sealed class SpanRange {
        public SpanRange(TrackLocation from, TrackLocation to) { From = from ?? throw new ArgumentNullException(nameof(from)); To = to ?? throw new ArgumentNullException(nameof(to)); }
        public TrackLocation From { get; }
        public TrackLocation To { get; }
        internal static bool Same(SpanRange a, SpanRange b) => a == null ? b == null : b != null && TrackLocation.Same(a.From, b.From) && TrackLocation.Same(a.To, b.To);
        public override string ToString() => From.Segment == To.Segment && From.End == To.End
            ? From.Segment + " end " + From.End + " " + Number(From.Distance) + " to " + Number(To.Distance) + " m"
            : End(From) + " to " + End(To);
        static string End(TrackLocation location) => location.Segment + " end " + location.End + " " + Number(location.Distance) + " m";
        static string Number(double value) => ShownNumber.Text(value);
    }
    public enum CircuitKind { Native, Tracks, Detached, Added }
    public static class CircuitSpanProblems {
        // Circuit key is addition key for additions, stripped middle key for OwnedPrefix island spans, or native island span ID.
        public static string CircuitKey(string island, string addition) {
            if (addition != null) return addition;
            if (island == null || !island.StartsWith(CrossingCoverageScene.OwnedPrefix, StringComparison.Ordinal)) return island;
            var key = island.Substring(CrossingCoverageScene.OwnedPrefix.Length);
            var dot = key.LastIndexOf('.');
            if (dot > 0 && dot < key.Length - 1 && key.Skip(dot + 1).All(Char.IsDigit)) key = key.Substring(0, dot);
            const string role = ".island";
            return key.EndsWith(role, StringComparison.Ordinal) ? key.Substring(0, key.Length - role.Length) : key;
        }
        public static string Unresolved(string circuit, string role, string span, string lower, string upper, ISet<string> segments) {
            var fault = UnresolvedFault(circuit, role, span, lower, upper, segments);
            if (fault == null) return null;
            return fault + " " + Recovery(circuit);
        }
        // Routes repair text to the Connections tab flow matching native circuit vs addition.
        internal static string Recovery(string circuit) {
            var addition = DetectionAddition.Id(circuit);
            return addition == null ? RecoveryStart + "circuit " + ReferenceReadout.Id(ReferenceKind.Span, circuit, ReferenceStatus.Observed, captionNamesKind: true) + " and select tracks for this circuit or detach it."
                : RecoveryStart + "detection addition " + addition + " and select other tracks for this addition or delete it.";
        }
        const string RecoveryStart = "On the controller's Connections tab, click Edit ";
        public const string NoDetection = "Trains can't trigger this crossing until you add detection. On the controller's Connections tab, click Add detection.";
        public static InspectionProblem NoDetectionProblem() => new InspectionProblem(NoDetection, InspectionProblemKind.CrossingDetection);
        public static string Undetected(CrossingCoverage coverage) => coverage != null && coverage.Circuits.All(c => c.Value.Kind == CircuitKind.Detached) ? NoDetection : null;
        internal static string UnresolvedFault(string circuit, string role, string span, string lower, string upper, ISet<string> segments) {
            var name = SpanName(circuit, role, span);
            if (String.IsNullOrWhiteSpace(lower) || String.IsNullOrWhiteSpace(upper)) return name + " has an end with no track segment assigned.";
            if (segments == null) return null;
            var missing = new[] { lower, upper }.Where(id => !segments.Contains(id)).Distinct(StringComparer.Ordinal).ToArray();
            return missing.Length == 0 ? null : name + " refers to track that no longer exists. "
                + String.Join(", ", missing.Select(id => ReferenceReadout.Id(ReferenceKind.Segment, id, ReferenceStatus.Missing))) + ".";
        }
        internal static string SpanName(string circuit, string role, string span) {
            return ReferenceReadout.Circuit(circuit, ReferenceStatus.Observed) + " " + CircuitCoverage.RoleCaption(role) + " "
                + ReferenceReadout.Id(ReferenceKind.Span, span, ReferenceStatus.Observed);
        }
        public static string Unknown(string graphError) => "Circuit span validity unknown. The track graph could not be read: " + graphError;
    }
    // Length-prefixed key scopes detection additions per supplying file without collisions.
    public static class DetectionAddition {
        const string Prefix = "addition:";
        public static string Key(string owner, string id) {
            if (owner == null) throw new ArgumentNullException(nameof(owner));
            if (String.IsNullOrWhiteSpace(id)) throw new ArgumentException("An addition needs an ID", nameof(id));
            return Prefix + owner.Length.ToString(CultureInfo.InvariantCulture) + ":" + owner + id;
        }
        // Length-prefixed format prevents arbitrary strings from misparsing as addition keys.
        public static bool TryRead(string key, out string owner, out string id) {
            owner = id = null;
            if (key == null || !key.StartsWith(Prefix, StringComparison.Ordinal)) return false;
            var colon = key.IndexOf(':', Prefix.Length);
            if (colon < 0 || !Int32.TryParse(key.Substring(Prefix.Length, colon - Prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var length) || key.Length <= colon + 1 + length) return false;
            owner = key.Substring(colon + 1, length); id = key.Substring(colon + 1 + length);
            return true;
        }
        public static string Id(string key) => TryRead(key, out _, out var id) ? id : null;
        public static string Name(string key) => TryRead(key, out _, out var id) ? "Added detection " + id : "Circuit " + key;
        internal static string SpanStem(string key) { TryRead(key, out var owner, out var id); return "added." + (owner.Length == 0 ? "" : owner + ".") + id; }
    }
    public sealed class CircuitCoverage {
        public static readonly string[] Roles = { "approachA", "island", "approachB" };
        public static string RoleCaption(string role) => role == "approachA" ? "Approach A" : role == "approachB" ? "Approach B" : role == "island" ? "Island" : role;
        public static readonly CircuitCoverage Detached = new CircuitCoverage(CircuitKind.Detached, null, null);
        CircuitCoverage(CircuitKind kind, SpanRange[] ranges, string[] spans) { Kind = kind; this.ranges = ranges; this.spans = spans; }
        readonly SpanRange[] ranges;
        readonly string[] spans;
        public CircuitKind Kind { get; }
        public static CircuitCoverage Tracks(SpanRange approachA, SpanRange island, SpanRange approachB) =>
            new CircuitCoverage(CircuitKind.Tracks, new[] { approachA ?? throw new ArgumentNullException(nameof(approachA)), island ?? throw new ArgumentNullException(nameof(island)), approachB ?? throw new ArgumentNullException(nameof(approachB)) }, null);
        public static CircuitCoverage Added(SpanRange approachA, SpanRange island, SpanRange approachB) =>
            new CircuitCoverage(CircuitKind.Added, new[] { approachA ?? throw new ArgumentNullException(nameof(approachA)), island ?? throw new ArgumentNullException(nameof(island)), approachB ?? throw new ArgumentNullException(nameof(approachB)) }, null);
        public static CircuitCoverage Native(IReadOnlyList<string> spanIds, IReadOnlyList<SpanRange> spanRanges = null) {
            if (spanIds == null || spanIds.Count != 3) throw new ArgumentException("A circuit has three spans", nameof(spanIds));
            if (spanRanges != null && (spanRanges.Count != 3 || spanRanges.Any(r => r == null))) throw new ArgumentException("A circuit has three spans", nameof(spanRanges));
            return new CircuitCoverage(CircuitKind.Native, null, spanIds.ToArray()) { nativeRanges = spanRanges?.ToArray() };
        }
        // Native span ranges for display/form fill only; excluded from CircuitCoverage equality.
        internal static CircuitCoverage DetachedFrom(IReadOnlyList<SpanRange> spanRanges) =>
            spanRanges == null ? Detached : new CircuitCoverage(CircuitKind.Detached, null, null) { nativeRanges = spanRanges.ToArray() };
        SpanRange[] nativeRanges;
        public IReadOnlyList<SpanRange> Ranges => ranges;
        public IReadOnlyList<string> SpanIds => spans;
        public IReadOnlyList<SpanRange> SpanRanges => nativeRanges;
        public IReadOnlyList<SpanRange> CurrentRanges => Kind == CircuitKind.Detached ? null : ranges ?? nativeRanges;
        // True when selected track ranges match the map's own native span ranges verbatim.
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
    // Mod coverage lists only overridden circuits/additions; observed coverage lists all circuits in native order then additions.
    public sealed class CrossingCoverage {
        readonly List<KeyValuePair<string, CircuitCoverage>> circuits;
        public CrossingCoverage(IEnumerable<KeyValuePair<string, CircuitCoverage>> circuits) : this(circuits, null) { }
        // Rejects empty/duplicate keys and enforces addition-key naming strictly for Added circuits.
        internal CrossingCoverage(IEnumerable<KeyValuePair<string, CircuitCoverage>> circuits, IEnumerable<string> residue) {
            Residue = (residue ?? Enumerable.Empty<string>()).ToArray();
            this.circuits = (circuits ?? throw new ArgumentNullException(nameof(circuits))).ToList();
            if (this.circuits.Any(c => String.IsNullOrWhiteSpace(c.Key) || c.Value == null)) throw new ArgumentException("Every circuit needs a name and a coverage");
            if (this.circuits.Select(c => c.Key).Distinct(StringComparer.Ordinal).Count() != this.circuits.Count) throw new ArgumentException("Circuit names must be unique");
            if (this.circuits.Any(c => (c.Value.Kind == CircuitKind.Added) != DetectionAddition.TryRead(c.Key, out _, out _))) throw new ArgumentException("An addition is named by its addition key, and only an addition");
        }
        // Complete coverages (observations) remove omitted additions on apply; partial coverages leave them.
        internal bool Complete { get; private set; }
        internal CrossingCoverage AsComplete() { Complete = true; return this; }
        // Binds unowned additions (empty owner) to the parsing file's key.
        internal CrossingCoverage OwnedBy(string owner) {
            if (String.IsNullOrEmpty(owner) || !circuits.Any(c => c.Value.Kind == CircuitKind.Added)) return this;
            return new CrossingCoverage(circuits.Select(c => DetectionAddition.TryRead(c.Key, out var o, out var id) && o.Length == 0 ? new KeyValuePair<string, CircuitCoverage>(DetectionAddition.Key(owner, id), c.Value) : c), Residue) { Complete = Complete };
        }
        public IReadOnlyList<KeyValuePair<string, CircuitCoverage>> Circuits => circuits;
        // Unreferenced owned spans left by incomplete cleanup; cleared on next apply.
        public IReadOnlyList<string> Residue { get; }
        public CircuitCoverage this[string circuit] => circuits.FirstOrDefault(c => c.Key == circuit).Value;
        // Mod coverage overrides matching circuits and appends additions while keeping omitted native circuits.
        internal static CrossingCoverage Overlay(CrossingCoverage observed, CrossingCoverage modCoverage) {
            if (modCoverage == null) return observed;
            if (observed == null) return modCoverage;
            var result = observed.circuits.Select(c => new KeyValuePair<string, CircuitCoverage>(c.Key, modCoverage[c.Key] ?? c.Value)).ToList();
            result.AddRange(modCoverage.circuits.Where(c => observed[c.Key] == null));
            return new CrossingCoverage(result) { Complete = observed.Complete };
        }
        // Prevents detaching the final active circuit so a crossing never silently loses all detection.
        public static bool LastCovered(CrossingCoverage coverage, string circuit) {
            if (coverage == null) return false;
            var covered = coverage.circuits.Where(c => c.Value.Kind != CircuitKind.Detached).ToList();
            return covered.Count == 1 && covered[0].Key == circuit;
        }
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
        public const string Structure = "crossing-coverage-v1", RequiredVersion = VersionRequirement.Delivery, ComponentType = "Track.Crossings.GradeCrossingController";
        internal const string OwnedPrefix = "CrankyAnt.ScenePatcher.";
        sealed class Circuit { internal string Key; internal object Set; internal object[] Original; }
        sealed class Baseline { internal List<Circuit> Circuits = new List<Circuit>(); internal List<Circuit> Added = new List<Circuit>(); internal List<object> Owned = new List<object>(); }
        sealed class Snapshot { internal CrossingCoverage Coverage; internal object Setup; internal string Bell; }
        readonly ICrossingCoverageWorld world;
        readonly Dictionary<object, Baseline> baselines = new Dictionary<object, Baseline>(ByIdentity.Instance);
        readonly ICrossingBellChoiceWorld bellChoice;
        readonly WholeMove setup;
        public CrossingCoverageScene(ICrossingCoverageWorld world, Capability capability, WholeMove setup = null, ICrossingBellChoiceWorld bellChoice = null) {
            this.world = world ?? throw new ArgumentNullException(nameof(world)); Capability = capability; this.setup = setup;
            this.bellChoice = bellChoice;
        }
        public override bool SupportsCrossingBellChoice => true;
        public override IReadOnlyList<CrossingBellOption> BellOptions(object target) =>
            bellChoice?.BellOptions(target) ?? Array.Empty<CrossingBellOption>();
        public override DependentOutput Output(object target) => setup?.Output(target) ?? DependentOutput.None;
        public override void RetryOutput(object target) => setup?.RetryOutput(target);
        public const string NoFollowing = "A grade-crossing setup uses fixed placement. Track-following placement does not apply to it";
        public const string NoActivity = "A crossing controller can't be enabled or disabled. Its modification takes a placement and crossing relationships";
        public bool MovesSetup => setup != null;
        public override IEnumerable<string> MapIds => world.MapIds;
        public override Capability Capability { get; }
        public override IReadOnlyList<object> Resolve(TargetIdentity identity) {
            if (identity.Structure != null && identity.Structure != Structure) return Array.Empty<object>();
            return world.Resolve(identity) ?? Array.Empty<object>();
        }
        public override string MinimumPatcherVersion(TargetIdentity target) => VersionRequirement.For(target, Structure, ComponentType, RequiredVersion);
        public IReadOnlyList<object> OwnedSpans(object target) => baselines.TryGetValue(target, out var b) ? b.Owned.ToArray() : Array.Empty<object>();
        public IReadOnlyList<string> CoveredSegments(object target, string circuit = null) {
            var spans = circuit == null ? world.Circuits(target).SelectMany(world.Spans) : CircuitSpans(target, circuit);
            return spans.Where(span => span != null)
                .SelectMany(world.SegmentIds).Where(id => !String.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).ToArray();
        }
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
        public IReadOnlyList<(object Handle, string Id)> CircuitSpanReferences(object target, string circuit, bool map) {
            var spans = map ? BaselineOf(target).Circuits.FirstOrDefault(value => value.Key == circuit)?.Original
                : CircuitSpans(target, circuit);
            return (spans ?? Array.Empty<object>()).Select(span => (span, span == null ? null : world.SpanId(span))).ToArray();
        }
        public const string NoCircuits = "The crossing has no circuits";
        bool IsModObject(object target) => world.IsModObject(target);
        // Duplicated crossings carry their build placement in JSON; coverage still refuses actual moves.
        bool BuiltAt(object target, Placement placement) => IsModObject(target) && placement.Following == null && Placements.Same(placement, new Placement(world.Position(target), world.Rotation(target)));
        // Verifies native span registration and uniqueness on first read so uncleaned patcher state isn't treated as native.
        Baseline BaselineOf(object target) {
            if (baselines.TryGetValue(target, out var known)) return known;
            var problem = world.PatternProblem(target);
            if (problem != null) throw new InvalidOperationException(problem);
            var baseline = new Baseline();
            foreach (var set in world.Circuits(target) ?? Array.Empty<object>()) {
                var spans = (world.Spans(set) ?? Array.Empty<object>()).ToArray();
                if (set == null || spans.Length != 3 || spans.Any(s => s == null)) throw new InvalidOperationException("A circuit of this crossing lacks one of its three spans");
                // Retained-world additions stay owned and reconcile rather than becoming native baselines.
                var addition = world.AdditionKey(set);
                if (addition != null) {
                    if (!DetectionAddition.TryRead(addition, out _, out _) || baseline.Added.Any(c => c.Key == addition)) throw new InvalidOperationException("The crossing has an added circuit this patcher cannot identify. " + WindowGuidance.ReloadBeforeEditing);
                    baseline.Added.Add(new Circuit { Key = addition, Set = set });
                    baseline.Owned.AddRange(spans.Where(s => !baseline.Owned.Any(o => ReferenceEquals(o, s))));
                    continue;
                }
                if (spans.Any(s => !world.Registered(s))) throw new InvalidOperationException("A span of this crossing is not registered in the track graph under its ID. " + WindowGuidance.ReloadBeforeEditing);
                // OwnedPrefix spans indicate an earlier uncleaned patcher state, so native baseline is unknown.
                if (spans.Any(s => (world.SpanId(s) ?? "").StartsWith(OwnedPrefix, StringComparison.Ordinal))) throw new InvalidOperationException("A circuit of this crossing uses spans an earlier patcher state created, so its native coverage is unknown. " + WindowGuidance.ReloadBeforeEditing);
                var key = world.SpanId(spans[1]);
                if (String.IsNullOrWhiteSpace(key)) throw new InvalidOperationException("The island span of a circuit has no ID; the circuit cannot be identified");
                if (baseline.Circuits.Any(c => c.Key == key || ReferenceEquals(c.Set, set)))
                    throw new ReferenceCheckException("Two circuits of this crossing share island span " + key + "; they cannot be told apart",
                        "Two circuits of this crossing share their island " + ReferenceReadout.Id(ReferenceKind.Span, key, ReferenceStatus.Ambiguous) + ".");
                baseline.Circuits.Add(new Circuit { Key = key, Set = set, Original = spans });
            }
            // Duplicated crossings start with zero native circuits.
            if (baseline.Circuits.Count == 0 && !IsModObject(target)) throw new InvalidOperationException(NoCircuits);
            baselines.Add(target, baseline);
            return baseline;
        }
        // Release owned spans on identity loss while keeping native circuits/spans intact; retries on next release if still registered.
        public override void Release(object target) {
            if (!baselines.TryGetValue(target, out var baseline)) return;
            string problem = null;
            foreach (var span in baseline.Owned.ToList()) {
                try { Retire(baseline, span); } catch (Exception e) { problem = problem ?? PatcherLog.Reason(e); }
            }
            if (baseline.Owned.Count > 0) throw new InvalidOperationException("owned span " + String.Join(", ", baseline.Owned.Select(world.SpanId)) + " remains registered" + (problem == null ? "" : ": " + problem));
            bellChoice?.SetBellDefinition(target, null);
            baselines.Remove(target);
        }
        public override bool Unsettled(object target) => world.Unsettled(target);
        // Restore native circuits and retire owned spans on Dispose (best-effort, non-throwing) so mod reloads observe clean native state.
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
                try { bellChoice?.SetBellDefinition(target, null); } catch { }
            }
            baselines.Clear();
        }
        // Refuses edits if live circuits diverged from the adapter's native/patched baseline.
        public override void Preflight(object target) {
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
        public override void CheckRelationships(object target, ObjectState state) {
            if (state == null) return;
            if (state.CrossingBell != null) {
                if (bellChoice == null) throw new InvalidPatchDefinitionException(CrossingBellChoice.Unavailable);
                bellChoice.CheckBellDefinition(target, state.CrossingBell);
            }
            if (setup == null) {
                if ((state.Placement != null && !BuiltAt(target, state.Placement)) || state.Active != null) throw new InvalidOperationException("This controller supports crossing relationships only. The game controls its placement and activity.");
            } else {
                if (state.Active != null) throw new RefusalException(RefusalCode.CrossingNoActivity, NoActivity);
                var refusal = state.Placement == null ? null : state.Placement.Following != null ? NoFollowing : setup.Refusal(target);
                if (refusal != null) throw state.Placement?.Following != null ? new RefusalException(RefusalCode.Fixed, refusal) : new InvalidOperationException(refusal);
            }
            if (state.Marker != null) throw new InvalidOperationException("This object has no supported track-marker relationship");
            if (state.Starter != null) throw new InvalidPatchDefinitionException(StarterPlacements.NotAStarter);
            if (state.Coverage == null) return;
            Validate(target, BaselineOf(target), state.Coverage, state.Coverage.Complete);
        }
        // Rejects unknown circuits, unresolvable track ends, zero-length spans, and detaching all circuits.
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
            // Duplicated crossings start with no native circuits and may have zero non-detached circuits.
            if (effective.Circuits.Count != 0 && effective.Circuits.All(c => c.Value.Kind == CircuitKind.Detached)) throw new InvalidOperationException("Detaching every circuit would leave the crossing without detection. " + WindowGuidance.KeepOneCircuit);
        }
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
                    readout = ReferenceReadout.Location(location, ReferenceStatus.Observed) + " is outside the segment, which is " + ReferenceReadout.Metres(lengths[0]) + " long";
                    return "distance " + ShownNumber.Text(location.Distance) + " lies outside segment " + location.Segment;
                }
            }
            if (TrackLocation.Same(range.From, range.To)) return "the selected track has no length";
            return null;
        }
        public override object Capture(object target) { var baseline = BaselineOf(target); return new Snapshot { Coverage = Observed(target, baseline), Setup = setup?.Capture(target), Bell = bellChoice?.BellDefinition(target) }; }
        public override ObjectState Read(object target) {
            var baseline = BaselineOf(target);
            return new ObjectState(new Placement(world.Position(target), world.Rotation(target)), world.Active(target), null, Observed(target, baseline), null, bellChoice?.BellDefinition(target));
        }
        // Collects unattached registered owned spans as Residue for incomplete-cleanup reporting.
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
        SpanRange[] NativeRanges(object[] spans) {
            try { var read = spans.Select(world.Range).ToArray(); return read.Any(r => r == null) ? null : read; } catch (Exception) { return null; }
        }
        public override void Apply(object target, ObjectState state) {
            if (state.Marker != null) throw new InvalidOperationException("This object has no supported track-marker relationship");
            if (setup == null && state.Placement != null && !Placements.Same(state.Placement, new Placement(world.Position(target), world.Rotation(target)))) throw new InvalidOperationException("Crossing coverage does not move the crossing");
            if (state.Active != null && state.Active.Value != world.Active(target)) throw new InvalidOperationException("Crossing coverage does not change the crossing's activity");
            var baseline = BaselineOf(target);
            if (setup != null && state.Placement != null && !setup.At(target, state.Placement)) setup.Move(target, state.Placement);
            if (state.Coverage != null) {
                var desired = Effective(target, baseline, state.Coverage);
                Validate(target, baseline, state.Coverage, true);
                Write(target, baseline, desired);
                var difference = Verify(target, baseline, desired, out var readout);
                if (difference != null) throw new ReferenceCheckException("Applied crossing coverage did not verify: " + difference,
                    "Applied crossing coverage did not verify: " + (readout ?? difference));
            }
            if (state.CrossingBell != null && state.CrossingBell != bellChoice?.BellDefinition(target)) {
                if (bellChoice == null) throw new InvalidPatchDefinitionException(CrossingBellChoice.Unavailable);
                bellChoice.SetBellDefinition(target, state.CrossingBell);
            }
        }
        public override bool Restore(object target, object snapshot) {
            try {
                var baseline = BaselineOf(target);
                var captured = (Snapshot)snapshot;
                var restored = setup == null || captured.Setup == null || setup.Restore(target, captured.Setup);
                if (captured.Bell != null && captured.Bell != bellChoice.BellDefinition(target)) {
                    try { bellChoice.SetBellDefinition(target, captured.Bell); }
                    catch { restored = false; }
                }
                Write(target, baseline, captured.Coverage);
                var coverageRestored = Verify(target, baseline, captured.Coverage, out _) == null;
                return coverageRestored && restored;
            } catch { return false; }
        }
        // Idempotent convergence: reuses matching owned spans, creates missing ones before circuits, then retires unused spans.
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
                // Spans must register and cover track before any circuit references them.
                foreach (var span in created) if (!world.Registered(span) || !world.Covers(span)) throw new InvalidOperationException("The owned span " + world.SpanId(span) + " did not register or covers no track");
#if SCENE_PATCHER_FAULTS
                if (created.Count > 0 && additions.Any(a => a.Set == null)) FaultInjection.TripBetweenAdditionSteps();
#endif
                // Keep new circuit sets off the controller until their spans are assigned.
                foreach (var addition in additions.Where(a => a.Set == null)) addition.Set = world.CreateCircuit(target, addition.Key) ?? throw new InvalidOperationException("The added circuit was not created");
#if SCENE_PATCHER_FAULTS
            // Interrupted attempts intentionally leave newly built spans behind.
            } catch (Exception e) when (!FaultInjection.IsInterruption(e)) {
#else
            } catch {
#endif
                foreach (var span in created) { try { Retire(baseline, span); } catch { } }
                throw;
            }
            // From here additions are tracked in baseline so failures leave them for Restore.
            foreach (var addition in additions.Where(a => !baseline.Added.Contains(a))) baseline.Added.Add(addition);
            foreach (var circuit in baseline.Circuits.Concat(additions)) {
                var spans = assignment[circuit];
                var current = (world.Spans(circuit.Set) ?? Array.Empty<object>()).ToArray();
                if (current.Length != 3 || !current.Zip(spans, ReferenceEquals).All(x => x)) world.SetSpans(circuit.Set, spans[0], spans[1], spans[2]);
            }
            var members = baseline.Circuits.Where(c => coverage[c.Key].Kind != CircuitKind.Detached).Concat(additions).Select(c => c.Set).ToList();
            var now = world.Circuits(target) ?? Array.Empty<object>();
            if (now.Count != members.Count || !now.Zip(members, ReferenceEquals).All(x => x)) world.SetCircuits(target, members);
            baseline.Added.RemoveAll(c => !additions.Contains(c));
            foreach (var span in baseline.Owned.Where(o => !used.Any(u => ReferenceEquals(u, o))).ToList()) {
                Retire(baseline, span);
            }
        }
        // Spans still registered after DestroySpan stay in Owned to be reported as residue.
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
        // Residue from incomplete cleanup is tolerated before edits (next apply cleans it) but fails post-apply Verify.
        // Verifies native circuit order, map span registration, and that all owned spans in use cover track.
        string Coherence(object target, Baseline baseline, bool residue, out string readout) {
            readout = null;
            var members = world.Circuits(target) ?? Array.Empty<object>();
            if (members.Any(m => !baseline.Circuits.Concat(baseline.Added).Any(c => ReferenceEquals(c.Set, m)))) return "the crossing evaluates a circuit that is not one of its own";
            if (members.Distinct(ByIdentity.Instance).Count() != members.Count) return "the crossing evaluates a circuit twice";
            var order = baseline.Circuits.Concat(baseline.Added.OrderBy(c => c.Key, StringComparer.Ordinal)).Where(c => members.Any(m => ReferenceEquals(m, c.Set))).Select(c => c.Set);
            if (!order.SequenceEqual(members, ByIdentity.Instance)) return "the crossing's circuits are out of their native order";
            var inUse = new List<object>();
            foreach (var circuit in baseline.Circuits.Concat(baseline.Added)) {
                var member = members.Any(m => ReferenceEquals(m, circuit.Set));
                // Unattached additions from failed attempts are counted as residue in the Owned loop below.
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
