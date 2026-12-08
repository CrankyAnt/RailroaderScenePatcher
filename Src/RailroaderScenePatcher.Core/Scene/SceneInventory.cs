// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Scene {
    // The inventory of inspectable scene objects: a snapshot that refreshes, checks itself against the scene and pins
    // entries for edits.
    public sealed class SceneInventory {
        public const string StaleRefusal = "The inventory is stale";
        const string MapContextChanged = "the map context changed";

        readonly IInspectionScene scene;
        // beforeCommit gets a stepped scan's entries before they replace the current ones; each of its steps runs as a step of
        // the scan, so work that would otherwise wait for the first frame that shows the entries is spread over frames.
        readonly Func<IReadOnlyList<SceneObservation>, IEnumerable<object>> beforeCommit;
        string[] maps = Array.Empty<string>();
        IEnumerator<SceneObservation> check;
        FreshnessComparison checkComparison;
        bool checkRetried;
        IEnumerator<SceneObservation> refresh;
        IReadOnlyList<SceneObservation> refreshed;

        public SceneInventory(IInspectionScene scene, Func<IReadOnlyList<SceneObservation>, IEnumerable<object>> beforeCommit = null) {
            this.scene = scene ?? throw new ArgumentNullException(nameof(scene));
            this.beforeCommit = beforeCommit;
        }

        public IReadOnlyList<SceneObservation> Entries { get; private set; } = Array.Empty<SceneObservation>();
        public bool IsStale { get; private set; } = true;
        public string StaleReason { get; private set; } = "not yet scanned";
        public int CheckedCount { get; private set; }
        public IReadOnlyList<string> UnlistedReasons { get; private set; } = Array.Empty<string>();
        public bool CheckInProgress => check != null || checkRetried;
        public bool RefreshInProgress => refresh != null;
        public int CompletedPasses { get; private set; }

        public void Refresh() {
            // Invalidate any in-flight check or stepped refresh tied to the previous snapshot.
            CancelFreshnessCheck();
            CancelRefresh();
            CommitRefresh(Array.AsReadOnly(Inventoried(scene.Discover()).ToArray()));
        }

        public void BeginSteppedRefresh() {
            CancelFreshnessCheck();
            CancelRefresh();
            refresh = SteppedRefresh().GetEnumerator();
        }

        public bool AdvanceRefresh(Func<bool> more) {
            if (more == null) throw new ArgumentNullException(nameof(more));
            if (refresh == null) return true;
            try {
                do {
                    if (!refresh.MoveNext()) {
                        var observations = refreshed;
                        CancelRefresh();
                        CommitRefresh(observations);
                        return true;
                    }
                } while (more());
                return false;
            } catch {
                CancelRefresh();
                throw;
            }
        }

        public void FinishSteppedRefresh() {
            if (refresh == null) return;
            AdvanceRefresh(() => true);
        }

        public void CancelRefresh() {
            var ended = refresh;
            refresh = null;
            refreshed = null;
            DisposeQuietly(ended);
        }

        public IEnumerable<SceneObservation> Search(string text) =>
            Entries.Where(entry => entry.SearchText.IndexOf(text ?? "", StringComparison.OrdinalIgnoreCase) >= 0);

        public InspectedTarget Pin(SceneObservation entry) {
            CheckFreshness();
            RequireFresh();
            RequireListed(entry, "The inspected observation is not part of the current inventory.");
            return new InspectedTarget(maps, entry);
        }

        // Reuses the fresh Pin comparison for initial resolution; later mutation guard still re-reads.
        public InspectedTarget PinForEdit(SceneObservation entry) {
            var pinned = Pin(entry);
            pinned.ComparedNow = true;
            return pinned;
        }

        // Stepped passes span frames, so PinAfterPass still runs a single-frame guard before mutating
        // (validateEvery forces all checks).
        public InspectedTarget PinAfterPass(SceneObservation entry, int passesBefore, bool validateEvery = false) {
            RequireFresh();
            if (CompletedPasses <= passesBefore)
                throw new InvalidOperationException("The patcher hasn't finished checking the scene for this edit");
            RequireListed(entry, "The object you inspected is no longer in the current inventory.");
            return new InspectedTarget(maps, entry) { ComparedNow = !validateEvery };
        }

        // Pin without a whole-scene scan when already compared.
        public InspectedTarget PinCompared(SceneObservation entry) {
            RequireFresh();
            RequireListed(entry, "The object you inspected is no longer in the current inventory.");
            return new InspectedTarget(maps, entry);
        }

        // Refreshes one edited entry in place; returns null so callers fall back to full Refresh if missing.
        public SceneObservation Reobserve(SceneObservation entry) {
            if (entry == null) return null;
            var index = IndexOfEntry(entry);
            if (index < 0) return null;
            var observed = scene.Observe(entry.Handle, entry.Identity);
            if (observed == null) return null;
            CancelFreshnessCheck();
            CancelRefresh();
            var entries = Entries.ToArray();
            entries[index] = observed;
            Entries = Array.AsReadOnly(entries);
            return observed;
        }

        // Updates an edited object plus its hierarchy/owned objects, dropping removed entries and adding created ones.
        public SceneObservation ReobserveRelated(SceneObservation entry) {
            if (entry == null || IndexOfEntry(entry) < 0) return null;
            var related = scene.ObserveRelated(entry.Handle, entry.Identity);
            if (related == null) return Reobserve(entry);
            var current = Inventoried(related).ToArray();
            var observed = current.FirstOrDefault(candidate => SameObject(entry, candidate));
            if (observed == null) return null;
            CancelFreshnessCheck();
            CancelRefresh();
            Entries = MergeRelated(current).AsReadOnly();
            return observed;
        }

        public void CheckFreshness() {
            if (IsStale) return;
            try {
                for (var attempt = 0; attempt < 2; attempt++) {
                    var current = Inventoried(scene.Discover()).ToArray();
                    var comparison = new FreshnessComparison(Entries);
                    foreach (var observation in current) comparison.Record(Entries, observation);
                    if (!Conclude(comparison, allowRetry: attempt == 0)) break;
                }
            } catch (Exception e) {
                MarkCheckFailed(e);
            }
            if (IsStale) CancelFreshnessCheck();
        }

        // Advances stepped scan; replaces nothing and stays inconclusive on pass completion because reads span frames.
        public void AdvanceFreshnessCheck(Func<bool> more) {
            if (more == null) throw new ArgumentNullException(nameof(more));
            if (IsStale) {
                CancelFreshnessCheck();
                return;
            }
            try {
                do {
                    if (check == null) {
                        if (!maps.SequenceEqual(scene.MapIds)) {
                            MarkStale(MapContextChanged);
                            break;
                        }
                        checkComparison = new FreshnessComparison(Entries);
                        check = scene.DiscoverInSteps().GetEnumerator();
                    }
                    if (!check.MoveNext()) {
                        var retry = Conclude(checkComparison, allowRetry: !checkRetried);
                        CancelFreshnessCheck();
                        if (retry) {
                            checkRetried = true;
                            continue;
                        }
                        if (!IsStale) CompletedPasses++;
                        return;
                    }
                    var current = check.Current;
                    if (current == null) continue;
                    RecordStep(current);
                } while (!IsStale && more());
            } catch (Exception e) {
                MarkCheckFailed(e);
            }
            if (IsStale) CancelFreshnessCheck();
        }

        public void CancelFreshnessCheck() {
            var ended = check;
            check = null;
            checkComparison = null;
            checkRetried = false;
            DisposeQuietly(ended);
        }

        public IReadOnlyList<DefinitionInspection> InspectScenePatchFile(string json) {
            var scenePatchFile = ScenePatchFile.Load(json);
            if (!scenePatchFile.CanWrite) return new[] { DefinitionInspection.ForFile(scenePatchFile.Error) };
            var mapId = (string)scenePatchFile.Root["sourceMap"]["mapId"];
            if (!maps.Contains(mapId, StringComparer.Ordinal))
                return new[] { DefinitionInspection.ForFile("This file is for a different map. The patcher skipped its targets") };
            var modifications = ModificationParser.Entries(scenePatchFile.Modifications);
            return modifications
                .Select(pair => DefinitionInspection.Of(pair.Key, pair.Value, modifications, CountMatches))
                .ToList()
                .AsReadOnly();
        }

        internal static bool SameObject(SceneObservation a, SceneObservation b) =>
            ReferenceEquals(a.Handle, b.Handle) && a.Identity.Component == b.Identity.Component;

        // One step per discovery step, then the steps of beforeCommit on the entries that the commit keeps.
        IEnumerable<SceneObservation> SteppedRefresh() {
            var found = new List<SceneObservation>();
            foreach (var observation in scene.DiscoverInSteps()) {
                if (observation != null) found.Add(observation);
                yield return null;
            }
            var entries = Array.AsReadOnly(found.ToArray());
            if (beforeCommit != null) {
                foreach (var step in beforeCommit(entries)) yield return null;
            }
            refreshed = entries;
        }

        void CommitRefresh(IReadOnlyList<SceneObservation> observations) {
            maps = scene.MapIds.ToArray();
            Entries = observations;
            IsStale = false;
            StaleReason = null;
            var checks = scene.CheckedObjects()?.ToArray() ?? Array.Empty<string>();
            CheckedCount = checks.Length;
            UnlistedReasons = Array.AsReadOnly(checks.Where(reason => reason != null).ToArray());
        }

        static IEnumerable<SceneObservation> Inventoried(IEnumerable<SceneObservation> observations) =>
            observations.Where(observation => observation != null);

        void RequireFresh() {
            if (IsStale) throw new InvalidOperationException($"{StaleRefusal} ({StaleReason}). {WindowGuidance.RefreshAndInspect}");
        }

        void RequireListed(SceneObservation entry, string refusal) {
            if (!Entries.Contains(entry)) throw new InvalidOperationException($"{refusal} {WindowGuidance.RefreshAndInspect}");
        }

        int IndexOfEntry(SceneObservation entry) {
            for (var i = 0; i < Entries.Count; i++) {
                if (ReferenceEquals(Entries[i], entry)) return i;
            }
            return -1;
        }

        // Each entry is replaced by its current observation, kept while its object is still present, or dropped;
        // current observations without an entry are added at the end.
        List<SceneObservation> MergeRelated(SceneObservation[] current) {
            var entries = new List<SceneObservation>();
            var taken = new HashSet<SceneObservation>();
            foreach (var old in Entries) {
                var now = current.FirstOrDefault(candidate => SameObject(old, candidate));
                if (now != null) {
                    if (taken.Add(now)) entries.Add(now);
                    continue;
                }
                if (scene.Present(old.Handle)) entries.Add(old);
            }
            entries.AddRange(current.Where(observation => !taken.Contains(observation)));
            return entries;
        }

        void RecordStep(SceneObservation current) {
            var duplicate = checkComparison.Record(Entries, current);
            if (checkComparison.Seen > Entries.Count)
                MarkStale($"more than the {Entries.Count} observations of the snapshot; first extra {current.Identity.Label}");
            if (duplicate != null) MarkStale(duplicate);
        }

        // Stale if map context changed, observation count changed, or any entry matches != 1 current object.
        // Returns whether to discover once more.
        bool Conclude(FreshnessComparison comparison, bool allowRetry) {
            if (!maps.SequenceEqual(scene.MapIds)) {
                MarkStale(MapContextChanged);
                return false;
            }
            var verdict = comparison.Conclude(Entries, allowRetry);
            if (verdict.StaleReason != null) MarkStale(verdict.StaleReason);
            return verdict.Retry;
        }

        void MarkStale(string reason) {
            if (!IsStale) StaleReason = reason;
            IsStale = true;
        }

        void MarkCheckFailed(Exception e) => MarkStale($"the scene check failed: {PatcherLog.Reason(e, useBaseException: true)}");

        // Crossing objects have no entry of their own; resolve via observed crossbucks and pads.
        int CountMatches(JObject target) {
            var structure = (string)target["structure"];
            if (structure == CrossingObjectScene.Structure) return CrossingObjects(target);
            var anyStructure = target["structure"] == null;
            bool Named(SceneObservation entry) =>
                TargetIdentity.SameObject(target, entry.Identity) && (anyStructure || entry.Identity.Structure == structure);
            return Entries.Count(Named);
        }

        int CrossingObjects(JObject target) {
            try {
                return CrossingObjectScene.Observed(Entries, TargetIdentity.Parse(target), scene.HolderOf);
            } catch (InvalidOperationException) {
                return 0;
            }
        }

        static void DisposeQuietly(IDisposable ended) {
            try {
                ended?.Dispose();
            } catch {
                // A walk that fails while it ends has nothing left to undo.
            }
        }
    }
}
