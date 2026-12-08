// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Families.Crossings {
    public sealed class SpanRange {
        public SpanRange(TrackLocation from, TrackLocation to) {
            From = from ?? throw new ArgumentNullException(nameof(from));
            To = to ?? throw new ArgumentNullException(nameof(to));
        }
        public TrackLocation From { get; }
        public TrackLocation To { get; }
        internal static bool Same(SpanRange a, SpanRange b) =>
            a == null ? b == null : b != null && TrackLocation.Same(a.From, b.From) && TrackLocation.Same(a.To, b.To);
        public override string ToString() => From.Segment == To.Segment && From.End == To.End
            ? $"{From.Segment} end {From.End} {Number(From.Distance)} to {Number(To.Distance)} m"
            : $"{End(From)} to {End(To)}";
        static string End(TrackLocation location) => $"{location.Segment} end {location.End} {Number(location.Distance)} m";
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
            return $"{fault} {Recovery(circuit)}";
        }
        // Routes repair text to the Connections tab flow matching native circuit vs addition.
        internal static string Recovery(string circuit) {
            var addition = DetectionAddition.Id(circuit);
            if (addition != null)
                return $"{RecoveryStart}detection addition {addition} and select other tracks for this addition or delete it.";
            var span = ReferenceReadout.Id(ReferenceKind.Span, circuit, ReferenceStatus.Observed, captionNamesKind: true);
            return $"{RecoveryStart}circuit {span} and select tracks for this circuit or detach it.";
        }
        const string RecoveryStart = "On the controller's Connections tab, click Edit ";
        public const string NoDetection = "Trains can't trigger this crossing until you add detection. "
            + "On the controller's Connections tab, click Add detection.";
        public static InspectionProblem NoDetectionProblem() => new InspectionProblem(NoDetection, InspectionProblemKind.CrossingDetection);
        public static string Undetected(CrossingCoverage coverage) =>
            coverage != null && coverage.Circuits.All(c => c.Value.Kind == CircuitKind.Detached) ? NoDetection : null;
        internal static string UnresolvedFault(string circuit, string role, string span, string lower, string upper,
            ISet<string> segments) {
            var name = SpanName(circuit, role, span);
            if (String.IsNullOrWhiteSpace(lower) || String.IsNullOrWhiteSpace(upper))
                return $"{name} has an end with no track segment assigned.";
            if (segments == null) return null;
            var missing = new[] { lower, upper }
                .Where(id => !segments.Contains(id))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            if (missing.Length == 0) return null;
            var named = missing.Select(id => ReferenceReadout.Id(ReferenceKind.Segment, id, ReferenceStatus.Missing));
            return $"{name} refers to track that no longer exists. {String.Join(", ", named)}.";
        }
        internal static string SpanName(string circuit, string role, string span) =>
            $"{ReferenceReadout.Circuit(circuit, ReferenceStatus.Observed)} {CircuitCoverage.RoleCaption(role)} "
            + ReferenceReadout.Id(ReferenceKind.Span, span, ReferenceStatus.Observed);
        public static string Unknown(string graphError) =>
            $"Circuit span validity unknown. The patcher couldn't read the track: {graphError}";
    }
    // Length-prefixed key scopes detection additions per supplying file without collisions.
    public static class DetectionAddition {
        const string Prefix = "addition:";
        public static string Key(string owner, string id) {
            if (owner == null) throw new ArgumentNullException(nameof(owner));
            if (String.IsNullOrWhiteSpace(id)) throw new ArgumentException("An addition needs an ID", nameof(id));
            return $"{Prefix}{owner.Length.ToString(CultureInfo.InvariantCulture)}:{owner}{id}";
        }
        // Length-prefixed format prevents arbitrary strings from misparsing as addition keys.
        public static bool TryRead(string key, out string owner, out string id) {
            owner = id = null;
            if (key == null || !key.StartsWith(Prefix, StringComparison.Ordinal)) return false;
            var colon = key.IndexOf(':', Prefix.Length);
            if (colon < 0) return false;
            var lengthText = key.Substring(Prefix.Length, colon - Prefix.Length);
            if (!Int32.TryParse(lengthText, NumberStyles.None, CultureInfo.InvariantCulture, out var length)) return false;
            if (key.Length <= colon + 1 + length) return false;
            owner = key.Substring(colon + 1, length);
            id = key.Substring(colon + 1 + length);
            return true;
        }
        public static string Id(string key) => TryRead(key, out _, out var id) ? id : null;
        public static string Name(string key) => TryRead(key, out _, out var id) ? $"Added detection {id}" : $"Circuit {key}";
        internal static string SpanStem(string key) {
            TryRead(key, out var owner, out var id);
            return "added." + (owner.Length == 0 ? "" : owner + ".") + id;
        }
    }
    public sealed class CircuitCoverage {
        public static readonly string[] Roles = { "approachA", "island", "approachB" };
        public static string RoleCaption(string role) => role switch {
            "approachA" => "Approach A",
            "approachB" => "Approach B",
            "island" => "Island",
            _ => role,
        };
        public static readonly CircuitCoverage Detached = new CircuitCoverage(CircuitKind.Detached, null, null);
        readonly SpanRange[] ranges;
        readonly string[] spans;
        // Native span ranges for display/form fill only; excluded from CircuitCoverage equality.
        readonly SpanRange[] nativeRanges;
        CircuitCoverage(CircuitKind kind, SpanRange[] ranges, string[] spans, SpanRange[] nativeRanges = null) {
            Kind = kind;
            this.ranges = ranges;
            this.spans = spans;
            this.nativeRanges = nativeRanges;
        }
        public CircuitKind Kind { get; }
        public static CircuitCoverage Tracks(SpanRange approachA, SpanRange island, SpanRange approachB) =>
            new CircuitCoverage(CircuitKind.Tracks, Three(approachA, island, approachB), null);
        public static CircuitCoverage Added(SpanRange approachA, SpanRange island, SpanRange approachB) =>
            new CircuitCoverage(CircuitKind.Added, Three(approachA, island, approachB), null);
        static SpanRange[] Three(SpanRange approachA, SpanRange island, SpanRange approachB) => new[] {
            approachA ?? throw new ArgumentNullException(nameof(approachA)),
            island ?? throw new ArgumentNullException(nameof(island)),
            approachB ?? throw new ArgumentNullException(nameof(approachB)),
        };
        public static CircuitCoverage Native(IReadOnlyList<string> spanIds, IReadOnlyList<SpanRange> spanRanges = null) {
            if (spanIds == null || spanIds.Count != 3) throw new ArgumentException("A circuit has three spans", nameof(spanIds));
            if (spanRanges != null && (spanRanges.Count != 3 || spanRanges.Any(r => r == null)))
                throw new ArgumentException("A circuit has three spans", nameof(spanRanges));
            return new CircuitCoverage(CircuitKind.Native, null, spanIds.ToArray(), spanRanges?.ToArray());
        }
        internal static CircuitCoverage DetachedFrom(IReadOnlyList<SpanRange> spanRanges) =>
            spanRanges == null ? Detached : new CircuitCoverage(CircuitKind.Detached, null, null, spanRanges.ToArray());
        public IReadOnlyList<SpanRange> Ranges => ranges;
        public IReadOnlyList<string> SpanIds => spans;
        public IReadOnlyList<SpanRange> SpanRanges => nativeRanges;
        public IReadOnlyList<SpanRange> CurrentRanges => Kind == CircuitKind.Detached ? null : ranges ?? nativeRanges;
        // True when selected track ranges match the map's own native span ranges verbatim.
        internal static bool CoversNativeTrack(CircuitCoverage selected, CircuitCoverage native) =>
            selected?.Kind == CircuitKind.Tracks && native?.Kind == CircuitKind.Native && native.nativeRanges != null
            && SameRanges(selected.ranges, native.nativeRanges);
        internal static bool Same(CircuitCoverage a, CircuitCoverage b) {
            if (a == null || b == null) return a == b;
            if (a.Kind != b.Kind) return false;
            if (a.ranges != null) return SameRanges(a.ranges, b.ranges);
            if (a.Kind == CircuitKind.Native) return a.spans.SequenceEqual(b.spans, StringComparer.Ordinal);
            return true;
        }
        static bool SameRanges(SpanRange[] a, SpanRange[] b) => a.Zip(b, SpanRange.Same).All(same => same);
        public override string ToString() => Kind switch {
            CircuitKind.Detached => "detached and can't trigger the crossing",
            CircuitKind.Native => $"the map's own detection spans: approach A {spans[0]}, island {spans[1]}, approach B {spans[2]}",
            CircuitKind.Added => $"added for tracks approach A {ranges[0]}; island {ranges[1]}; approach B {ranges[2]}",
            _ => $"selected tracks approach A {ranges[0]}; island {ranges[1]}; approach B {ranges[2]}",
        };
    }
    // Mod coverage lists only overridden circuits/additions; observed coverage lists all circuits in native order then additions.
    public sealed class CrossingCoverage {
        readonly List<KeyValuePair<string, CircuitCoverage>> circuits;
        public CrossingCoverage(IEnumerable<KeyValuePair<string, CircuitCoverage>> circuits) : this(circuits, null) { }
        // Rejects empty/duplicate keys and enforces addition-key naming strictly for Added circuits.
        internal CrossingCoverage(IEnumerable<KeyValuePair<string, CircuitCoverage>> circuits, IEnumerable<string> residue) {
            Residue = (residue ?? Enumerable.Empty<string>()).ToArray();
            this.circuits = (circuits ?? throw new ArgumentNullException(nameof(circuits))).ToList();
            if (this.circuits.Any(c => String.IsNullOrWhiteSpace(c.Key) || c.Value == null))
                throw new ArgumentException("Every circuit needs a name and a coverage");
            if (this.circuits.Select(c => c.Key).Distinct(StringComparer.Ordinal).Count() != this.circuits.Count)
                throw new ArgumentException("Circuit names must be unique");
            if (this.circuits.Any(c => (c.Value.Kind == CircuitKind.Added) != DetectionAddition.TryRead(c.Key, out _, out _)))
                throw new ArgumentException("An addition is named by its addition key, and only an addition");
        }
        // Complete coverages (observations) remove omitted additions on apply; partial coverages leave them.
        internal bool Complete { get; private set; }
        internal CrossingCoverage AsComplete() {
            Complete = true;
            return this;
        }
        // Binds unowned additions (empty owner) to the parsing file's key.
        internal CrossingCoverage OwnedBy(string owner) {
            if (String.IsNullOrEmpty(owner) || !circuits.Any(c => c.Value.Kind == CircuitKind.Added)) return this;
            var owned = circuits.Select(c => DetectionAddition.TryRead(c.Key, out var o, out var id) && o.Length == 0
                ? new KeyValuePair<string, CircuitCoverage>(DetectionAddition.Key(owner, id), c.Value) : c);
            return new CrossingCoverage(owned, Residue) { Complete = Complete };
        }
        public IReadOnlyList<KeyValuePair<string, CircuitCoverage>> Circuits => circuits;
        // Unreferenced owned spans left by incomplete cleanup; cleared on next apply.
        public IReadOnlyList<string> Residue { get; }
        public CircuitCoverage this[string circuit] => circuits.FirstOrDefault(c => c.Key == circuit).Value;
        // Mod coverage overrides matching circuits and appends additions while keeping omitted native circuits.
        internal static CrossingCoverage Overlay(CrossingCoverage observed, CrossingCoverage modCoverage) {
            if (modCoverage == null) return observed;
            if (observed == null) return modCoverage;
            var result = observed.circuits
                .Select(c => new KeyValuePair<string, CircuitCoverage>(c.Key, modCoverage[c.Key] ?? c.Value))
                .ToList();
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
            string Before(CircuitCoverage value) =>
                ReferenceReadout.Coverage(value, _ => ReferenceStatus.Unverified, _ => ReferenceStatus.Unverified);
            string Proposed(CircuitCoverage value) =>
                ReferenceReadout.Coverage(value, _ => ReferenceStatus.Observed, _ => ReferenceStatus.Unverified);
            const string RemovesOwned = " The spans the patcher owns for its previous tracks are removed.";
            foreach (var circuit in desired.circuits) {
                var now = current[circuit.Key];
                var next = circuit.Value;
                var name = ReferenceReadout.Circuit(circuit.Key, ReferenceStatus.Unverified);
                if (CircuitCoverage.Same(now, next)) {
                    lines.Add($"{name}: retained, {Proposed(next)}.");
                    continue;
                }
                if (next.Kind == CircuitKind.Added && now == null) {
                    lines.Add($"{name}: new, {Proposed(next)}. The patcher adds three detection spans for the new circuit. "
                        + "The map's own circuits stay in place.");
                    continue;
                }
                var line = $"{name}: {Before(now)} -> {Proposed(next)}.";
                if (next.Kind == CircuitKind.Added) {
                    lines.Add(line + RemovesOwned);
                    continue;
                }
                if (now?.Kind == CircuitKind.Native) line += " The map's own detection spans "
                    + String.Join(", ", now.SpanIds.Select(id => ReferenceReadout.Id(ReferenceKind.Span, id, ReferenceStatus.Unverified)))
                    + " stay registered, but stop triggering this crossing.";
                if (now?.Kind == CircuitKind.Tracks) line += RemovesOwned;
                lines.Add(line);
            }
            foreach (var circuit in current.circuits.Where(c => c.Value.Kind == CircuitKind.Added && desired[c.Key] == null)) {
                var name = ReferenceReadout.Circuit(circuit.Key, ReferenceStatus.Unverified);
                lines.Add($"{name}: {Before(circuit.Value)} -> deleted. The patcher removes the circuit and its detection spans.");
            }
            return lines;
        }
        internal static bool Same(CrossingCoverage a, CrossingCoverage b) {
            if (a == null || b == null) return a == b;
            return a.circuits.Count == b.circuits.Count && a.circuits.All(c => CircuitCoverage.Same(c.Value, b[c.Key]))
                && a.Residue.SequenceEqual(b.Residue, StringComparer.Ordinal);
        }
    }
}
