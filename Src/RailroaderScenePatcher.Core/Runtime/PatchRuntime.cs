// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;

namespace RailroaderScenePatcher.Core.Runtime {
    public sealed class CurrentWarning {
        public CurrentWarning(object token, string source, string key, string originator, string description) {
            Token = token;
            Source = source;
            Key = key;
            Originator = originator;
            Description = description;
        }
        public object Token { get; }
        public string Source { get; }
        public string Key { get; }
        public string Originator { get; }
        public string Description { get; }
        // The one current row with this row's source and key while it is still this exact row; otherwise null.
        internal CurrentWarning UnchangedIn(ICurrentWarnings warnings) {
            var matches = warnings.Current.Where(r => r.Source == Source && r.Key == Key).ToArray();
            if (matches.Length != 1) return null;
            var row = matches[0];
            return ReferenceEquals(row.Token, Token) && row.Originator == Originator && row.Description == Description ? row : null;
        }
    }
    public sealed class WarningAttribution {
        public WarningAttribution(CurrentWarning warning, object target, string earlyRouteUnavailable) {
            Warning = warning;
            Target = target;
            EarlyRouteUnavailable = earlyRouteUnavailable;
        }
        public CurrentWarning Warning { get; }
        public object Target { get; }
        // Concrete observation at the relevant native check, not an assumption that all world-load callbacks are late.
        public string EarlyRouteUnavailable { get; }
    }
    public interface ICurrentWarnings {
        IEnumerable<CurrentWarning> Current { get; }
        void Remove(CurrentWarning row);
    }
    // One instance per loaded world; diagnostics sink is the structured native collector, never the file log.
    public sealed class PatchRuntime {
        readonly PatchEngine engine;
        readonly IPatchDiagnostics diagnostics;
        readonly string patcherVersion, gameVersion;
        readonly HashSet<string> reported = new HashSet<string>(StringComparer.Ordinal);
        readonly HashSet<string> reportedMarkerConflicts = new HashSet<string>(StringComparer.Ordinal);
        readonly Dictionary<string, Outcome> latest = new Dictionary<string, Outcome>(StringComparer.Ordinal);
        readonly OverlapContributions overlaps = new OverlapContributions();
        EarlyMarkerIndex earlyMarkers;
        static string Key(PatchSource source, string operation) => source.Identifier.Length + ":" + source.Identifier + operation;
        public PatchRuntime(PatchEngine engine, IPatchDiagnostics diagnostics, string patcherVersion, string gameVersion) {
            this.engine = engine ?? throw new ArgumentNullException(nameof(engine));
            this.diagnostics = diagnostics ?? throw new ArgumentNullException(nameof(diagnostics));
            this.patcherVersion = patcherVersion;
            this.gameVersion = gameVersion;
        }
        // Dispatches mods in native load order; only patcher-dependent mods or the editor target run.
        public IReadOnlyList<LoadedScenePatchFile> ApplyLoaded(IEnumerable<LoadedMod> loadOrder, IOverlapNotices notices) {
            if (loadOrder == null) throw new ArgumentNullException(nameof(loadOrder));
            var mods = loadOrder.ToArray();
            var markerConflicts = MarkerConflicts(mods);
            var scenePatchFiles = new List<LoadedScenePatchFile>();
            foreach (var mod in mods.Where(mod => mod != null)) {
                var scenePatchFile = new LoadedScenePatchFile(mod);
                scenePatchFiles.Add(scenePatchFile);
                if (mod.Error != null) scenePatchFile.Skipped = mod.Error;
                else if (!mod.Applicable) scenePatchFile.Skipped = "The mod does not declare a dependency on " + LoadedMod.PatcherId;
                else Apply(mod, scenePatchFile, markerConflicts, notices);
            }
            return scenePatchFiles;
        }
        // Each conflict is logged once per world, for the same set of claiming mods.
        Dictionary<string, string> MarkerConflicts(LoadedMod[] mods) {
            var markerConflicts = new Dictionary<string, string>(StringComparer.Ordinal);
            var claims = MarkerIdClaims.Loaded(engine.Scene, mods)
                .Where(claim => claim.Value.Count > 1)
                .OrderBy(claim => claim.Key, StringComparer.Ordinal);
            foreach (var claim in claims) {
                var message = MarkerIdClaims.Conflict(claim.Key, claim.Value);
                markerConflicts.Add(claim.Key, message);
                var claimants = claim.Value.Select(source => source.Identifier).OrderBy(id => id, StringComparer.Ordinal);
                if (reportedMarkerConflicts.Add(claim.Key + "\n" + String.Join("\n", claimants)))
                    PatcherLog.Warning(message + " Report this to the author of each listed mod.");
            }
            return markerConflicts;
        }
        // Engine isolates file/operation failures; presentation faults stay on this LoadedScenePatchFile.
        void Apply(LoadedMod mod, LoadedScenePatchFile scenePatchFile, Dictionary<string, string> conflicts, IOverlapNotices notices) {
            ClearSource(mod.Source);
            var result = scenePatchFile.Result = mod.EditTarget && conflicts.Count == 0
                ? engine.Apply(mod.Json, mod.Source.Identifier) : engine.ApplyLoaded(mod, conflicts);
            // In the map editor only the edited mod loads; its map mismatch stays with editor diagnostics.
            try {
                ReportResult(result, mod.Source);
                if (result.NotApplicable != null && !mod.EditTarget)
                    ReportFile(mod.Source, result.NotApplicable, FailureCause.NotApplicable);
            } catch (Exception e) {
                scenePatchFile.PresentationError = "Couldn't show a scene patch failure report: " + PatcherLog.Reason(e);
            }
            try { overlaps.Observe(mod, result, notices); }
            catch (Exception e) {
                var earlier = scenePatchFile.PresentationError == null ? "" : scenePatchFile.PresentationError + "; ";
                scenePatchFile.PresentationError = earlier + "Couldn't show an overlap notice: " + PatcherLog.Reason(e);
            }
        }
        public ScenePatchFileResult Apply(string json, PatchSource source) {
            ClearSource(source);
            var result = engine.Apply(json, source.Identifier);
            ReportResult(result, source);
            return result;
        }
        public ScenePatchFileResult BeforeNativeCheck(string json, PatchSource source, TargetIdentity target) {
            var result = engine.BeforeNativeCheck(json, source.Identifier, target);
            if (result.Error != null) ClearSource(source);
            ReportResult(result, source);
            return result;
        }
        // Index once per load attempt; normal pass still re-reads files and confirms revision.
        public ScenePatchFileResult BeforeNativeCheck(Func<IReadOnlyList<LoadedMod>> discover, TargetIdentity target, object nativeTarget) {
            earlyMarkers = earlyMarkers ?? EarlyMarkerIndex.Read(discover(), engine);
            var candidates = earlyMarkers.Candidates(target);
            if (candidates == null) return null;
            foreach (var mod in candidates) {
                var otherTargets = earlyMarkers.TargetsOutside(mod);
                var result = engine.BeforeNativeCheck(
                    mod.Json, mod.Source.Identifier, target, nativeTarget, earlyMarkers.MarkerConflicts, otherTargets);
                ReportResult(result, mod.Source);
                if (result.Outcomes.Count > 0 || result.EarlyRouteUnavailable != null) return result;
            }
            return null;
        }
        public ScenePatchFileResult BeforeNewGameStart(string json, PatchSource source) {
            var result = engine.BeforeNewGameStart(json, source.Identifier);
            if (result.Error != null) ClearSource(source);
            ReportResult(result, source);
            return result;
        }
        void ClearSource(PatchSource source) {
            var prefix = Key(source, "");
            foreach (var key in latest.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToArray()) latest.Remove(key);
        }
        // Record all outcomes first, then attempt every delivery even if one fails.
        void ReportResult(ScenePatchFileResult result, PatchSource source) {
            foreach (var item in result.Outcomes) latest[Key(source, item.Key)] = item.Value;
            Exception fault = null;
            void Deliver(Action report) {
                try {
                    report();
                } catch (Exception e) {
                    fault = fault ?? e;
                }
            }
            if (result.Error != null && !result.MapEditorOnly) Deliver(() => ReportFile(source, result.Error, FailureCause.Unknown));
            foreach (var item in result.Outcomes) {
                var outcome = item.Value;
                if (outcome.Applied || outcome.MapEditorOnly || outcome.GroupedMarkerIdConflict) continue;
                Deliver(() => Report(source, item.Key, outcome.Target, WithRemaining(outcome), outcome.Cause));
            }
            if (fault != null) throw fault;
        }
        // Removes only an unchanged attributed row after verifying repair; window ownership is unknown.
        public bool Reconcile(
            PatchSource source, string operation, WarningAttribution attribution, ICurrentWarnings warnings, Func<bool> verifyRepair) {
            var warning = attribution?.Warning;
            if (warning == null || attribution.Target == null || String.IsNullOrWhiteSpace(attribution.EarlyRouteUnavailable)) return false;
            if (!latest.TryGetValue(Key(source, operation), out var outcome) || !outcome.Applied) return false;
            if (!ReferenceEquals(outcome.ResolvedTarget, attribution.Target) || warning.UnchangedIn(warnings) == null) return false;
            try {
                if (!verifyRepair()) return false;
            } catch {
                return false;
            }
            if (!latest.TryGetValue(Key(source, operation), out var current) || !ReferenceEquals(outcome, current)) return false;
            var row = warning.UnchangedIn(warnings);
            if (row == null) return false;
            warnings.Remove(row);
            return true;
        }
        // Appends remaining state lines on IncompleteCleanup so diagnostics state what remains uncertain.
        static string WithRemaining(Outcome outcome) =>
            outcome.Remaining.Count == 0 || outcome.Failure != FailureKind.IncompleteCleanup ? outcome.Error
            : outcome.Error.TrimEnd('.') + ". Remaining state: " + String.Join("; ", outcome.Remaining);
        void ReportFile(PatchSource source, string error, FailureCause cause) => Report(source, "document", null, error, cause, true);
        void Report(PatchSource source, string operation, TargetIdentity target, string error, FailureCause cause, bool file = false) {
            var key = (file ? "document/" : "operation/") + Key(source, operation);
            if (reported.Contains(key)) return;
            diagnostics.Warning(new PatchFailure(source, operation, target, error, cause, patcherVersion, gameVersion, key));
            reported.Add(key);
        }
    }
}
