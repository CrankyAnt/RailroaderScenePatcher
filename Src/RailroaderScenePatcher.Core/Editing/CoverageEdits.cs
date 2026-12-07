// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing {
    // The edits to the detection of a crossing: the coverage of its native circuits and its detection additions,
    // each with a preview that works out the result without changing anything.
    internal sealed class CoverageEdits {
        // A generated detection addition ID has the generated ID form, with the code letter of the game's own track
        // span IDs (Core.IdGenerator.TrackSpans, such as P6id).
        internal const string DetectionIdCodeLetter = "P";
        const string AdditionNeedsSpans =
            "The detection addition needs an approach A span, an island span, and an approach B span. ";
        static readonly Random DetectionIdRandom = new Random();

        readonly PatchEditingSession session;
        readonly PatchEngine engine;
        readonly SceneTargetHandler scene;

        internal CoverageEdits(PatchEditingSession session) {
            this.session = session;
            engine = session.Engine;
            scene = session.Scene;
        }

        ScenePatchFile File => session.Document;

        // A null coverage clears what this mod sets for the native circuit.
        internal Outcome Cover(
            TargetIdentity target, string circuit, CircuitCoverage coverage, InspectedTarget inspected = null) {
            var name = coverage == null ? "Clear crossing coverage" : "Edit crossing coverage";
            return Change(name, target, inspected, existing => CoverageValue(target, existing, circuit, coverage, addition: false));
        }

        internal Outcome AddDetection(
            TargetIdentity target, string id, CircuitCoverage tracks, InspectedTarget inspected = null) {
            return Change("Add crossing detection", target, inspected, existing => {
                if (tracks == null || tracks.Kind != CircuitKind.Added) {
                    throw new InvalidOperationException(AdditionNeedsSpans + WindowGuidance.SelectSpanTracks);
                }
                return CoverageValue(target, existing, id, tracks, addition: true);
            });
        }

        internal Outcome DeleteDetection(TargetIdentity target, string id, InspectedTarget inspected = null) {
            return Change("Delete crossing detection", target, inspected, existing =>
                CoverageValue(target, existing, id, null, addition: true));
        }

        Outcome Change(string name, TargetIdentity target, InspectedTarget inspected, Func<JObject, JObject> next) =>
            session.Steps.Change(name, target, inspected, next, null, "cover-");

        internal CoveragePreview PreviewAddition(
            TargetIdentity target, string id, CircuitCoverage tracks, InspectedTarget inspected = null) {
            if (tracks != null && tracks.Kind != CircuitKind.Added) {
                return CoveragePreview.Failed(AdditionNeedsSpans + WindowGuidance.SelectSpanTracks);
            }
            return Preview(target, id, tracks, inspected, addition: true);
        }

        internal CoveragePreview PreviewCoverage(
            TargetIdentity target, string circuit, CircuitCoverage coverage, InspectedTarget inspected = null) =>
            Preview(target, circuit, coverage, inspected, addition: false);

        // The coverage the crossing has now; throws when the object has none.
        internal CrossingCoverage Current(TargetIdentity target) {
            var resolved = engine.ResolveUnique(target);
            scene.Preflight(resolved);
            return scene.Read(resolved).Coverage ?? throw new InvalidOperationException("This object has no crossing coverage");
        }

        // An ID for a new detection addition that the file doesn't use yet; null when no unused ID turns up.
        internal string NewDetectionId(Func<int, int> next = null) {
            var ids = File?.Items.SelectMany(SharedAdditions.IdsOf) ?? Enumerable.Empty<string>();
            var used = new HashSet<string>(ids, StringComparer.Ordinal);
            string Refusal(string id) => used.Contains(id) ? $"Detection addition {id} already exists." : null;
            return ReplacementMarkerIds.Generate(next ?? DetectionIdRandom.Next, Refusal, DetectionIdCodeLetter, out _);
        }

        CoveragePreview Preview(
            TargetIdentity target, string circuit, CircuitCoverage coverage, InspectedTarget inspected, bool addition) {
            try {
                if (session.Blocked != null) throw new InvalidOperationException(session.Blocked);
                var resolved = engine.ResolveUnique(target);
                inspected?.Validate(scene, target, resolved);
                session.Steps.RequireVerifiedCleanup(resolved);
                scene.Preflight(resolved);
                var existing = session.Entries.Single(resolved);
                var current = scene.Read(resolved).Coverage;
                var clearsNative = !addition && coverage == null && current?[circuit] != null && current[circuit].Kind != CircuitKind.Added;
                if (clearsNative && !SetsCircuit(existing, circuit)) {
                    return new CoveragePreview(CrossingCoverage.Describe(current, current), null, unchanged: true);
                }
                var value = PreviewValue(target, resolved, existing, circuit, coverage, addition);
                var unchanged = ModificationJson.SameAsStored(existing, value);
                var desired = CoverageWith(resolved, target, existing, value);
                session.Commits.CheckEffectiveCoverage(resolved, desired);
                var lines = CrossingCoverage.Describe(current, desired);
                if (unchanged) return new CoveragePreview(lines, null, unchanged: true);
                var circuitKey = addition ? DetectionAddition.Key(session.ScenePatchFileKey, circuit) : circuit;
                return new CoveragePreview(lines, null, unchanged: false, ranges: desired?[circuitKey]?.CurrentRanges);
            } catch (Exception e) {
                return CoveragePreview.Failed(PatcherLog.Reason(e));
            }
        }

        static bool SetsCircuit(JObject existing, string circuit) {
            if (existing != null) ModificationParser.Parse(existing);
            var circuits = existing?["relationships"]?["crossingCoverage"]?["circuits"] as JObject;
            return circuits?.Property(circuit) != null;
        }

        // The modification the edit would store, checked as far as a modification can be checked on its own.
        JObject PreviewValue(
            TargetIdentity target, object resolved, JObject existing, string circuit, CircuitCoverage coverage, bool addition) {
            var edited = CoverageValue(target, existing, circuit, coverage, addition);
            var value = Normalisation.Of(existing, edited, engine.Underlying(resolved));
            if (value == null) return null;
            var parsed = ModificationParser.Parse(value, session.ScenePatchFileKey, ScenePatchFile.Key(existing));
            engine.CheckRelationships(resolved, parsed.State);
            if (existing == null) return value;
            value = ModificationJson.Detached(value);
            PreservingJson.KeepStoredPrecision(existing, value);
            return value;
        }

        // The coverage the crossing would get from the file with value in place of the stored modification.
        CrossingCoverage CoverageWith(object resolved, TargetIdentity target, JObject existing, JObject value) {
            var key = existing == null ? session.Entries.NewId(target, "cover-") : ScenePatchFile.Key(existing);
            var candidate = (JObject)File.Modifications.DeepClone();
            if (value == null) {
                candidate.Remove(key);
            } else {
                candidate[key] = value;
            }
            return engine.Desired(candidate, resolved, session.ScenePatchFileKey).Coverage;
        }

        // The stored modification with the coverage of one circuit or addition set, or cleared when coverage is null.
        JObject CoverageValue(TargetIdentity target, JObject existing, string circuit, CircuitCoverage coverage, bool addition) {
            CheckRequest(circuit, coverage, addition);
            if (existing != null) ModificationParser.Parse(existing);
            if (addition && coverage != null && AdditionIdTaken(circuit, existing)) {
                throw new InvalidOperationException(
                    $"Addition ID {circuit} is already used by another modification in this scene patch file."
                    + $" {WindowGuidance.ChooseAnotherId}");
            }
            var member = addition ? "additions" : "circuits";
            var value = ModificationJson.Copy(target, existing);
            var relationships = value["relationships"] as JObject ?? new JObject();
            var crossing = relationships["crossingCoverage"] as JObject ?? new JObject();
            var entries = crossing[member] as JObject ?? new JObject();
            if (coverage == null) {
                if (entries.Property(circuit) == null) throw new InvalidOperationException(NotSet(circuit, addition));
                entries.Remove(circuit);
            } else {
                entries[circuit] = ModificationJson.Circuit(coverage);
            }
            KeepUnlessEmpty(crossing, member, entries);
            KeepUnlessEmpty(relationships, "crossingCoverage", crossing);
            KeepUnlessEmpty(value, "relationships", relationships);
            ModificationJson.EnsureDependsOn(value);
            return ModificationJson.IsEmpty(value) ? null : value;
        }

        static void CheckRequest(string circuit, CircuitCoverage coverage, bool addition) {
            if (String.IsNullOrWhiteSpace(circuit)) {
                throw new InvalidOperationException(
                    addition ? "Enter an ID for the detection addition." : "Select a circuit for this crossing.");
            }
            if (coverage == null) return;
            if (coverage.Kind == CircuitKind.Native) {
                throw new InvalidOperationException(
                    "To restore the circuit's original detection spans, clear the coverage set by this mod.");
            }
            var isAddition = coverage.Kind == CircuitKind.Added;
            if (isAddition == addition) return;
            throw new InvalidOperationException(addition
                ? "Select the tracks for the detection addition"
                : "For a native circuit, select tracks or detach the circuit. To cover extra tracks, add a detection addition.");
        }

        bool AdditionIdTaken(string id, JObject existing) =>
            File.Items.Any(item => !ReferenceEquals(item, existing) && SharedAdditions.IdsOf(item).Contains(id, StringComparer.Ordinal));

        static string NotSet(string circuit, bool addition) =>
            addition
                ? $"Addition {circuit} isn't set by this mod for this crossing"
                : $"Circuit {circuit} has no coverage set by this mod";

        // Puts child under its name in parent, or takes the name out of parent when child holds nothing.
        static void KeepUnlessEmpty(JObject parent, string name, JObject child) {
            if (child.Count == 0) {
                parent.Remove(name);
            } else if (child.Parent == null) {
                parent[name] = child;
            }
        }
    }
}
