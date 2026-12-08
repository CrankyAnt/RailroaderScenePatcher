// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Families.Crossings {
    // The circuits of one crossing controller as the patcher knows them: the map's own circuits with their original spans, the
    // circuits it added and the spans it owns. Reads the live coverage against that baseline and converges it to a new one.
    internal sealed class CrossingCircuits {
        internal sealed class Circuit {
            internal string Key;
            internal object Set;
            internal object[] Original;
        }
        readonly ICrossingCoverageWorld world;
        readonly object target;
        readonly List<Circuit> native = new List<Circuit>();
        readonly List<Circuit> added = new List<Circuit>();
        CrossingCircuits(ICrossingCoverageWorld world, object target) {
            this.world = world;
            this.target = target;
        }
        internal IReadOnlyList<Circuit> Native => native;
        readonly List<object> owned = new List<object>();
        internal IReadOnlyList<object> Owned => owned;
        IEnumerable<Circuit> All => native.Concat(added);
        IReadOnlyList<object> Members => world.Circuits(target) ?? Array.Empty<object>();
        bool Owns(object span) => owned.Contains(span, ByIdentity.Instance);
        object[] SpansOf(object set) => (world.Spans(set) ?? Array.Empty<object>()).ToArray();
        static bool SameObjects(IEnumerable<object> a, IEnumerable<object> b) => a.Zip(b, ReferenceEquals).All(same => same);

        // Verifies native span registration and uniqueness on first read so uncleaned patcher state isn't treated as native.
        internal static CrossingCircuits Read(ICrossingCoverageWorld world, object target) {
            var problem = world.PatternProblem(target);
            if (problem != null) throw new InvalidOperationException(problem);
            var circuits = new CrossingCircuits(world, target);
            foreach (var set in world.Circuits(target) ?? Array.Empty<object>()) circuits.ReadCircuit(set);
            // Duplicated crossings start with zero native circuits.
            if (circuits.native.Count == 0 && !world.IsModObject(target))
                throw new InvalidOperationException(CrossingCoverageScene.NoCircuits);
            return circuits;
        }
        void ReadCircuit(object set) {
            var spans = SpansOf(set);
            if (set == null || spans.Length != 3 || spans.Any(s => s == null))
                throw new InvalidOperationException("A circuit of this crossing lacks one of its three spans");
            // Retained-world additions stay owned and reconcile rather than becoming native baselines.
            var addition = world.AdditionKey(set);
            if (addition != null) {
                if (!DetectionAddition.TryRead(addition, out _, out _) || added.Any(c => c.Key == addition))
                    throw Reload("The patcher can't identify an added circuit on this crossing.");
                added.Add(new Circuit { Key = addition, Set = set });
                owned.AddRange(spans.Where(s => !Owns(s)));
                return;
            }
            if (spans.Any(s => !world.Registered(s)))
                throw Reload("A span of this crossing is not registered in the track graph under its ID.");
            // OwnedPrefix spans indicate an earlier uncleaned patcher state, so native baseline is unknown.
            if (spans.Any(s => (world.SpanId(s) ?? "").StartsWith(CrossingCoverageScene.OwnedPrefix, StringComparison.Ordinal)))
                throw Reload("An earlier edit created the spans for this circuit, so the map's own coverage is unknown.");
            var key = world.SpanId(spans[1]);
            if (String.IsNullOrWhiteSpace(key))
                throw new InvalidOperationException("The patcher can't identify a circuit whose island span has no ID");
            if (native.Any(c => c.Key == key || ReferenceEquals(c.Set, set))) {
                throw new InvalidOperationException(
                    $"Two circuits of this crossing share island span {key}, so the patcher can't tell them apart");
            }
            native.Add(new Circuit { Key = key, Set = set, Original = spans });
        }
        internal static InvalidOperationException Reload(string problem) =>
            new InvalidOperationException($"{problem} {WindowGuidance.ReloadBeforeEditing}");

        // Collects unattached registered owned spans as Residue for incomplete-cleanup reporting.
        internal CrossingCoverage Observed() {
            var members = Members;
            var circuits = native
                .Select(c => new KeyValuePair<string, CircuitCoverage>(c.Key, Classify(c, members)))
                .ToList();
            foreach (var circuit in added.Where(c => members.Contains(c.Set, ByIdentity.Instance)))
                circuits.Add(new KeyValuePair<string, CircuitCoverage>(circuit.Key, Classify(circuit, members)));
            var inUse = All
                .Where(c => members.Contains(c.Set, ByIdentity.Instance))
                .SelectMany(c => world.Spans(c.Set) ?? Array.Empty<object>())
                .ToList();
            var residue = owned
                .Where(o => !inUse.Contains(o, ByIdentity.Instance) && world.Registered(o))
                .Select(world.SpanId);
            return new CrossingCoverage(circuits, residue).AsComplete();
        }
        CircuitCoverage Classify(Circuit circuit, IReadOnlyList<object> members) {
            if (!members.Contains(circuit.Set, ByIdentity.Instance))
                return circuit.Original == null ? CircuitCoverage.Detached : CircuitCoverage.DetachedFrom(NativeRanges(circuit.Original));
            var spans = SpansOf(circuit.Set);
            var ownsAll = spans.Length == 3 && spans.All(s => s != null && Owns(s));
            if (circuit.Original == null) {
                if (!ownsAll)
                    throw new InvalidOperationException($"{DetectionAddition.Name(circuit.Key)} uses spans this patcher does not own");
                return CircuitCoverage.Added(world.Range(spans[0]), world.Range(spans[1]), world.Range(spans[2]));
            }
            if (spans.Length == 3 && SameObjects(spans, circuit.Original))
                return CircuitCoverage.Native(circuit.Original.Select(world.SpanId).ToArray(), NativeRanges(circuit.Original));
            if (ownsAll) return CircuitCoverage.Tracks(world.Range(spans[0]), world.Range(spans[1]), world.Range(spans[2]));
            throw new InvalidOperationException(
                $"Circuit {circuit.Key} uses spans other than the map's own detection spans or spans this patcher owns");
        }
        SpanRange[] NativeRanges(object[] spans) {
            try {
                var read = spans.Select(world.Range).ToArray();
                return read.Any(r => r == null) ? null : read;
            } catch (Exception) {
                return null;
            }
        }

        // Idempotent convergence: reuses matching owned spans, creates missing ones before circuits, then retires unused spans.
        internal void Write(CrossingCoverage coverage) {
            var used = new List<object>();
            var created = new List<object>();
            var assignment = new Dictionary<Circuit, object[]>();
            var additions = new List<Circuit>();
            try {
                var wantedAdditions = coverage.Circuits
                    .Where(c => c.Value.Kind == CircuitKind.Added)
                    .OrderBy(c => c.Key, StringComparer.Ordinal);
                foreach (var entry in wantedAdditions)
                    additions.Add(added.FirstOrDefault(c => c.Key == entry.Key) ?? new Circuit { Key = entry.Key });
                foreach (var circuit in native.Concat(additions)) {
                    var wanted = coverage[circuit.Key]
                        ?? throw new InvalidOperationException($"Circuit {circuit.Key} has no coverage to apply");
                    assignment[circuit] = wanted.Ranges == null ? circuit.Original : AssignSpans(circuit, wanted.Ranges, used, created);
                }
                // Spans must register and cover track before any circuit references them.
                foreach (var span in created) {
                    if (!world.Registered(span) || !world.Covers(span))
                        throw new InvalidOperationException($"The owned span {world.SpanId(span)} did not register or covers no track");
                }
#if SCENE_PATCHER_FAULTS
                if (created.Count > 0 && additions.Any(a => a.Set == null)) FaultInjection.TripBetweenAdditionSteps();
#endif
                // Keep new circuit sets off the controller until their spans are assigned.
                foreach (var addition in additions.Where(a => a.Set == null)) {
                    addition.Set = world.CreateCircuit(target, addition.Key)
                        ?? throw new InvalidOperationException("The patcher couldn't create the added circuit");
                }
#if SCENE_PATCHER_FAULTS
            // Interrupted attempts intentionally leave newly built spans behind.
            } catch (Exception e) when (!FaultInjection.IsInterruption(e)) {
#else
            } catch {
#endif
                RetireQuietly(created);
                throw;
            }
            // From here additions are tracked in the baseline so failures leave them for Restore.
            foreach (var addition in additions.Where(a => !added.Contains(a))) added.Add(addition);
            foreach (var circuit in native.Concat(additions)) {
                var spans = assignment[circuit];
                var current = SpansOf(circuit.Set);
                if (current.Length != 3 || !SameObjects(current, spans)) world.SetSpans(circuit.Set, spans[0], spans[1], spans[2]);
            }
            var members = native
                .Where(c => coverage[c.Key].Kind != CircuitKind.Detached)
                .Concat(additions)
                .Select(c => c.Set)
                .ToList();
            var now = Members;
            if (now.Count != members.Count || !SameObjects(now, members)) world.SetCircuits(target, members);
            added.RemoveAll(c => !additions.Contains(c));
            foreach (var span in owned.Where(o => !used.Contains(o, ByIdentity.Instance)).ToList()) Retire(span);
        }
        // The owned spans for a circuit's three ranges: an unused owned span with the same range, else a new one.
        object[] AssignSpans(Circuit circuit, IReadOnlyList<SpanRange> ranges, List<object> used, List<object> created) {
            var current = circuit.Set == null ? Array.Empty<object>() : SpansOf(circuit.Set);
            var spans = new object[3];
            for (var i = 0; i < 3; i++) {
                var range = ranges[i];
                bool Fits(object s) => s != null && Owns(s) && !used.Contains(s, ByIdentity.Instance)
                    && world.Registered(s) && SpanRange.Same(world.Range(s), range);
                var reuse = current.Length == 3 && Fits(current[i]) ? current[i] : owned.FirstOrDefault(Fits);
                if (reuse == null) {
                    var stem = circuit.Original == null ? DetectionAddition.SpanStem(circuit.Key) : circuit.Key;
                    reuse = world.CreateSpan(target, NewId(stem, CircuitCoverage.Roles[i]), range)
                        ?? throw new InvalidOperationException("The owned span was not created");
                    created.Add(reuse);
                    owned.Add(reuse);
                }
                used.Add(reuse);
                spans[i] = reuse;
            }
            return spans;
        }
        string NewId(string key, string role) {
            var stem = CrossingCoverageScene.OwnedPrefix + key + "." + role;
            var id = stem;
            for (var n = 2; world.IdRegistered(id); n++) id = stem + "." + n;
            return id;
        }
        // Spans still registered after DestroySpan stay owned to be reported as residue.
        void Retire(object span) {
            world.DestroySpan(span);
            if (!world.Registered(span)) owned.Remove(span);
        }
        void RetireQuietly(IEnumerable<object> spans) {
            foreach (var span in spans) {
                try {
                    Retire(span);
                } catch {
                    // A span that stays registered remains owned and is reported as residue.
                }
            }
        }
        // Retires every owned span; throws when one stays registered, naming the first reason a retirement failed.
        internal void RetireOwned() {
            string problem = null;
            foreach (var span in owned.ToList()) {
                try {
                    Retire(span);
                } catch (Exception e) {
                    problem = problem ?? PatcherLog.Reason(e);
                }
            }
            if (owned.Count == 0) return;
            var remaining = String.Join(", ", owned.Select(world.SpanId));
            throw new InvalidOperationException($"owned span {remaining} remains registered" + (problem == null ? "" : ": " + problem));
        }
        // Best effort, never throws: puts the map's own circuits back and retires every owned span.
        internal void RestoreNative() {
            try {
                if (world.PatternProblem(target) == null) {
                    var circuits = native.Select(c => new KeyValuePair<string, CircuitCoverage>(
                        c.Key, CircuitCoverage.Native(c.Original.Select(world.SpanId).ToArray())));
                    Write(new CrossingCoverage(circuits).AsComplete());
                }
            } catch {
                // The remaining patched state stays recognisable by its owned span IDs.
            }
            RetireQuietly(owned.ToList());
        }

        internal string Verify(CrossingCoverage coverage) {
            CrossingCoverage observed;
            try {
                observed = Observed();
            } catch (InvalidOperationException e) {
                return PatcherLog.Reason(e);
            }
            foreach (var circuit in coverage.Circuits) {
                var actual = observed[circuit.Key];
                if (!CircuitCoverage.Same(actual, circuit.Value))
                    return $"{DetectionAddition.Name(circuit.Key)} is {actual?.ToString() ?? "absent"}, expected {circuit.Value}";
            }
            var left = observed.Circuits.FirstOrDefault(c => coverage[c.Key] == null);
            if (left.Key != null) return $"{DetectionAddition.Name(left.Key)} remains on the crossing";
            return Coherence(true);
        }
        // Residue from incomplete cleanup is tolerated before edits (next apply cleans it) but fails post-apply Verify.
        // Verifies native circuit order, map span registration, and that all owned spans in use cover track.
        internal string Coherence(bool residue) {
            var members = Members;
            if (members.Any(m => !All.Any(c => ReferenceEquals(c.Set, m)))) return "crossing evaluates a foreign circuit";
            if (members.Distinct(ByIdentity.Instance).Count() != members.Count) return "crossing evaluates a circuit twice";
            var order = native
                .Concat(added.OrderBy(c => c.Key, StringComparer.Ordinal))
                .Where(c => members.Contains(c.Set, ByIdentity.Instance))
                .Select(c => c.Set);
            if (!order.SequenceEqual(members, ByIdentity.Instance)) return "crossing circuits are out of native order";
            var inUse = new List<object>();
            foreach (var circuit in All) {
                var member = members.Contains(circuit.Set, ByIdentity.Instance);
                // Unattached additions from failed attempts are counted as residue in the owned-span loop below.
                if (circuit.Original == null && !member) continue;
                try {
                    Classify(circuit, members);
                } catch (InvalidOperationException e) {
                    return PatcherLog.Reason(e);
                }
                if (member) inUse.AddRange((world.Spans(circuit.Set) ?? Array.Empty<object>()).Where(Owns));
                var lost = circuit.Original?.FirstOrDefault(s => !world.Registered(s));
                if (lost != null) return $"map span {world.SpanId(lost)} is not registered";
            }
            foreach (var span in owned) {
                if (!inUse.Contains(span, ByIdentity.Instance)) {
                    if (!residue) continue;
                    return $"owned span {world.SpanId(span)} remains without a circuit";
                }
                if (!world.Registered(span)) return $"owned span {world.SpanId(span)} is not registered";
                if (!world.Covers(span)) return $"owned span {world.SpanId(span)} covers no track";
            }
            return null;
        }
    }
}
