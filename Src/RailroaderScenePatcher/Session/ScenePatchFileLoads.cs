// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.UI.Panels;
using UnityEngine;

namespace RailroaderScenePatcher.Session {
    // Applies the scene patch files of the loaded mods to the world, at the three moments the game offers: before it
    // checks a track marker, before a new game starts and after the world loaded. It reports what a file couldn't do.
    internal sealed class ScenePatchFileLoads {
        const double SameDistance = 0.001;

        sealed class LogWindowNotices : IOverlapNotices {
            readonly PatcherReports reports;

            internal LogWindowNotices(PatcherReports reports) {
                this.reports = reports;
            }

            public void Notice(OverlapNotice notice) {
                var originator = $"{notice.Target.Scene}/{notice.Target.Path}";
                reports.Rows.Notice(notice.Key, originator, notice.Message);
            }
        }

        readonly PatcherReports reports;
        readonly WorldRuntime world;
        readonly ScenePatchFileRecoveryPanel recovery;
        readonly LogWindowNotices overlapNotices;
        // After the world loaded, the game's marker checks no longer apply modifications early.
        bool markerChecksFinished;

        internal ScenePatchFileLoads(PatcherReports reports, WorldRuntime world, ScenePatchFileRecoveryPanel recovery) {
            this.reports = reports;
            this.world = world;
            this.recovery = recovery;
            overlapNotices = new LogWindowNotices(reports);
        }


        internal void StartNewLoad() => markerChecksFinished = false;

        // Returns why no modification was applied before the game's check of this marker; null when one was.
        internal string BeforeMarkerCheck(Track.TrackMarker marker) {
            if (markerChecksFinished) return null;
            var markerWorld = world.MarkerWorld;
            if (markerWorld == null) return "The patcher couldn't prepare track marker changes before the game's marker check";
            var isMilepost = SceneHierarchy.Get(marker.gameObject, TrackMarkerWorld.Milepost) != null;
            var component = isMilepost ? MilepostScene.Component : TrackMarkerWorld.MarkerType;
            var identity = new TargetIdentity(marker.gameObject.scene.name, SceneHierarchy.PathOf(marker.transform), component);
            return markerWorld.DuringEnable(marker.gameObject, () => {
                var result = world.Runtime.BeforeNativeCheck(ModScenePatchFiles.Discover, identity, marker.gameObject);
                if (result?.EarlyRouteUnavailable != null) {
                    PatcherLog.Debug(() => $"{identity.Label}. {result.EarlyRouteUnavailable}");
                }
                return result == null ? "No applicable early marker modification" : null;
            });
        }

        // Returns how many spawn point modifications were applied.
        internal int BeforeNewGameStart() {
            var applied = 0;
            foreach (var mod in ModScenePatchFiles.Discover()) {
                if (mod == null || mod.Error != null || !mod.Applicable) continue;
                try {
                    var result = world.Runtime.BeforeNewGameStart(mod.Json, mod.Source);
                    applied += result.Outcomes.Values.Count(outcome => outcome.Applied);
                } catch (Exception e) {
                    var reason = PatcherLog.Reason(e, useBaseException: true);
                    var problem = $"The patcher couldn't place spawn points before the new game started: {reason}";
                    PatcherLog.Warning(Describe(mod, problem, toMaintainer: true));
                }
            }
            return applied;
        }

        internal void Apply() {
            if (world.Engine == null) return;
            markerChecksFinished = true;
            world.RebindTerrain();
            IReadOnlyList<LoadedScenePatchFile> scenePatchFiles;
            try {
                scenePatchFiles = world.Runtime.ApplyLoaded(ModScenePatchFiles.Discover(), overlapNotices);
            } catch (Exception e) {
                var reason = PatcherLog.Reason(e, useBaseException: true).TrimEnd('.');
                var problem = $"The patcher couldn't finish reading or applying the loaded mods' scene patch files: {reason}.";
                reports.Report("discovery", $"{problem} {WindowGuidance.ReloadMap} {PatcherLog.ReportToAuthor}");
                return;
            }
            var maps = LoadedMaps();
            foreach (var scenePatchFile in scenePatchFiles) {
                WriteLog(scenePatchFile, maps);
                try {
                    ReportResult(scenePatchFile);
                } catch (Exception e) {
                    var reason = PatcherLog.Reason(e, useBaseException: true);
                    var problem = $"The patcher couldn't finish checking the game's warnings for this scene patch file: {reason}";
                    PatcherLog.Warning(Describe(scenePatchFile.Mod, problem, toMaintainer: true));
                }
            }
            reports.Status = $"Scene patch files processed. {world.LocationSigns?.Status ?? ""}";
        }

        // Unreadable map IDs leave the log lines without them.
        static string[] LoadedMaps() {
            try {
                return ModScenePatchFiles.MapIds();
            } catch {
                return null;
            }
        }

        // The log line of a file never stops its report.
        static void WriteLog(LoadedScenePatchFile scenePatchFile, string[] maps) {
            try {
                scenePatchFile.WriteLog(LoadAttempt.Number, maps);
            } catch {
            }
        }

        void ReportResult(LoadedScenePatchFile scenePatchFile) {
            var mod = scenePatchFile.Mod;
            if (scenePatchFile.PresentationError != null) {
                PatcherLog.Warning(Describe(mod, scenePatchFile.PresentationError, toMaintainer: true));
            }
            var result = scenePatchFile.Result;
            if (result == null) {
                if (mod.Error != null) AddDiagnostic(mod, Describe(mod, mod.Error));
                return;
            }
            if (result.Error != null) {
                if (result.MapEditorOnly) AddDiagnostic(mod, Describe(mod, result.Error));
                return;
            }
            foreach (var item in result.Outcomes) {
                var outcome = item.Value;
                if (outcome.Applied) {
                    ReconcileMarkerWarning(mod, item.Key, outcome);
                } else if (outcome.MapEditorOnly) {
                    AddDiagnostic(mod, Describe(mod, $"{item.Key}: {outcome.Error}"));
                }
            }
        }

        // The window lists the problem; a problem of the edited mod's own file also shows with the recovery options.
        void AddDiagnostic(LoadedMod mod, string message) {
            reports.AddMapEditorDiagnostic(message);
            if (mod.EditTarget && world.InMapEditor) recovery.AddEditedDiagnostic(message);
        }

        // The game warns about a track marker before this modification binds it. Once the binding is verified in the
        // loaded world, the warning is no longer true and is removed.
        void ReconcileMarkerWarning(LoadedMod mod, string operation, Outcome outcome) {
            var markerWorld = world.MarkerWorld;
            if (markerWorld == null || !(outcome.ResolvedTarget is GameObject target) || target == null) return;
            var scenePatchFile = JObject.Parse(mod.Json);
            var entry = (JObject)scenePatchFile["modifications"][operation];
            var binding = entry["relationships"]?["trackMarker"] as JObject;
            if (binding == null || binding["segment"]?.Type != JTokenType.String) return;

            bool BindingVerified() {
                if (target == null) return false;
                var matches = world.Capabilities.Resolve(outcome.Target);
                if (matches.Count != 1 || !ReferenceEquals(matches[0], target)) return false;
                world.Capabilities.Preflight(target);
                var actual = markerWorld.Location(target);
                var map = (string)scenePatchFile["sourceMap"]["mapId"];
                if (!ModScenePatchFiles.MapIds().Contains(map, StringComparer.Ordinal) || actual == null) return false;
                var sameLocation = actual.Segment == (string)binding["segment"]
                    && actual.End == (string)binding["end"]
                    && Math.Abs(actual.Distance - (double)binding["distance"]) <= SameDistance;
                return sameLocation && markerWorld.DependentProblem(target) == null;
            }

            foreach (var attribution in NativeRepairHooks.Warnings.Where(warning => ReferenceEquals(warning.Target, target))) {
                var removed = world.Runtime.Reconcile(mod.Source, operation, attribution, world.Diagnostics, BindingVerified);
                if (!removed) continue;
                var path = outcome.Target?.Path;
                var unavailable = attribution.EarlyRouteUnavailable;
                PatcherLog.Debug($"Removed the verified track marker warning for {path}; early repair unavailable: {unavailable}");
            }
        }

        static string Describe(LoadedMod loaded, string message, bool toMaintainer = false) =>
            ScenePatchFileReport.Line(loaded.Source, message, PatcherBehaviour.Version, toMaintainer);
    }
}
