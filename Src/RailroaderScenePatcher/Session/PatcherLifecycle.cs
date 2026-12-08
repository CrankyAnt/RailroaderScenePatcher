// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Linq;
using System;
using Railroader.Modding;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Railroader;
using UnityEngine;

namespace RailroaderScenePatcher.Session {
    // The patcher's lifecycle across mod load, world loads and unloads: hook installation and their reports, the world binding
    // and its attempt identity, the reporter while no world state is bound, and the preparation before a load completes.
    internal sealed class PatcherLifecycle {
        // Reports a problem while no world state is bound, such as an unreadable world context.
        GameObject reporter;
        IModContext context;
        LocalWorldBinding<PatcherBehaviour> world;

        internal void Load(IModContext value) {
            context = value;
            PatcherLog.Output = new ModLogOutput(context.Log);
            try {
                var mods = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(context.ModDirectory));
                var home = System.IO.Path.GetDirectoryName(mods);
                if (!String.IsNullOrEmpty(home)) PatcherLog.HideRoot(home, "");
                PatcherLog.HideRoot(System.IO.Path.GetDirectoryName(Application.dataPath), "");
                PatcherLog.HideRoot(Application.persistentDataPath, "");
                PatcherLog.HideRoot(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "~");
            } catch { } // A folder the game can't name stays unhidden; the log isn't set up to report it yet.
            PreferencesModsTab.Install(context.ModDirectory);
            IdPrefix.Install(SettingsFile.In(context.ModDirectory));
            CrossingMastBells.Install();
            MapEditorEditingHooks.Install();
            NativeSaveClick.Install();
            MapEditorReload.Install();
            NativeRepairHooks.Install(this);
            DeferredRestores.Install();
            NewGameStartHook.Install(this);
            ClickedTooltips.Install();
            if (NativeSaveClick.Problem != null) PatcherLog.Warning(NativeSaveClick.Problem);
            WarnHook(NativeRepairHooks.Error, "The game still checks track markers and shows warnings about them.");
            WarnHook(DeferredRestores.Error, "The game finishes restoring objects before scene patch files are applied.");
            WarnHook(NewGameStartHook.Error, "A new game starts at the spawn point's position in the map, without this mod's change.");
            WarnHook(ClickedTooltips.Error, "A tooltip can appear right after a click.");
        }

        static void WarnHook(string error, string consequence) {
            if (error != null) PatcherLog.Warning($"{error}. {consequence} {PatcherLog.ReportToAuthor}");
        }

        LocalWorldBinding<PatcherBehaviour> Binding() =>
            world ??= new LocalWorldBinding<PatcherBehaviour>(
                CreateHost, DestroyHost, h => h.BeginAttempt(), () => LoadAttempt.Begin(LoadedMap()));

        // No readable map gives a load attempt without a map name; LoadWorld reports the unreadable map.
        static string LoadedMap() {
            try {
                return ModScenePatchFiles.MapIds().FirstOrDefault();
            } catch {
                return null;
            }
        }

        internal void WorldLoad() {
            try {
                LoadWorld();
            } finally {
                try {
                    DeferredRestores.HandBack();
                } finally {
                    LoadAttempt.End();
                }
            }
        }

        void LoadWorld() {
            WorldActivity.WorldLoaded();
            CrossingMastBells.Resume();
            object map, attempt;
            try {
                map = MapContext();
                attempt = AttemptIdentity();
            } catch (Exception e) {
                var reason = PatcherLog.Reason(e, useBaseException: true).TrimEnd('.');
                Unbound($"The patcher couldn't identify the loaded map and skipped all scene patch files: {reason}. "
                    + $"{WindowGuidance.ReloadMap} {PatcherLog.ReportToAuthor}");
                return;
            }
            var binding = Binding();
            if (binding.Enter(map, attempt) == WorldEntry.Repeated) LoadAttempt.Resume();
            var state = binding.State;
            if (state == null) {
                PatcherLog.Error(
                    $"The patcher couldn't load scene patches for the current map: {binding.Error}. {PatcherLog.ReportToAuthor}");
                return;
            }
            if (binding.ReentryError != null) {
                state.ReportWorld(
                    $"Scene patch state couldn't be retained for the current map: {binding.ReentryError}. {PatcherLog.ReportToAuthor}");
            }
            if (!state.Initialized) {
                state.Initialize();
            } else {
                state.ApplyScenePatchFiles();
            }
        }

        // A world counts as the same world while its maps and the Map Editor mode stay the same.
        static object MapContext() => Tuple.Create(String.Join("\n", ModScenePatchFiles.MapIds()), ModScenePatchFiles.IsMapEditor);

        // A load counts as a new attempt when the game made a new map manager or track graph.
        static object AttemptIdentity() {
            var manager = Map.Runtime.MapManager.Instance ?? throw new InvalidOperationException("Map manager unavailable");
            return Tuple.Create(manager, (object)Track.Graph.Shared);
        }

        PatcherBehaviour CreateHost() {
            var host = new GameObject("CrankyAnt Scene Patcher");
            UnityEngine.Object.DontDestroyOnLoad(host);
            var behaviour = host.AddComponent<PatcherBehaviour>();
            try {
                behaviour.PrepareRuntime();
            } catch {
                DestroyHost(behaviour);
                throw;
            }
            return behaviour;
        }

        static void DestroyHost(PatcherBehaviour behaviour) {
            if (behaviour == null) return;
            behaviour.Release();
            UnityEngine.Object.Destroy(behaviour.gameObject);
        }

        // Reports a problem of a world that has no state of its own, through the reporter.
        void Unbound(string message) {
            var state = world?.State;
            if (state == null) {
                if (reporter == null) {
                    reporter = new GameObject("CrankyAnt Scene Patcher diagnostics");
                    UnityEngine.Object.DontDestroyOnLoad(reporter);
                    reporter.AddComponent<PatcherBehaviour>();
                }
                state = reporter.GetComponent<PatcherBehaviour>();
            }
            state.ReportWorld(message);
        }

        internal string BeforeMarkerCheck(Track.TrackMarker marker) {
            const string Unprepared = "The patcher couldn't prepare to apply changes before the world finished loading: ";
            try {
                var binding = Binding();
                var state = binding.Prepare(MapContext());
                return state == null ? Unprepared + binding.Error : state.BeforeMarkerCheck(marker);
            } catch (Exception e) {
                return Unprepared + PatcherLog.Reason(e, useBaseException: true);
            }
        }

        internal void BeforeNewGameStart() {
            const string Unprepared = "The patcher couldn't prepare spawn point changes before the new game started";
            try {
                var binding = Binding();
                var state = binding.Prepare(MapContext());
                if (state == null) {
                    PatcherLog.Warning($"{Unprepared}: {binding.Error}. {PatcherLog.ReportToAuthor}");
                    return;
                }
                var applied = state.BeforeNewGameStart();
                var plural = applied == 1 ? "" : "s";
                if (applied > 0) PatcherLog.Debug($"{applied} spawn point modification{plural} applied before the new game started");
            } catch (Exception e) {
                PatcherLog.Warning($"{Unprepared}. {PatcherLog.ReportToAuthor}", e);
            }
        }

        internal void WorldUnload() {
            try {
                CrossingMastBells.Suspend();
                DeferredRestores.HandBack();
                NativeRepairHooks.Reset();
                world?.State?.EndAttempt();
                world?.EndAttempt();
                LoadAttempt.End();
                ReleaseReporter();
            } finally {
                // Last, so nothing above refills the caches from the unloading world.
                NativeSceneObjects.WorldUnloaded();
                RailroaderScenePatcher.Families.Crossings.CrossingDetectionTrack.Invalidate();
            }
        }

        internal void Unload() {
            CrossingMastBells.Remove();
            NativeRepairHooks.Reset();
            world?.Release();
            ReleaseReporter();
            MapEditorReload.Remove();
            NativeSaveClick.Remove();
            MapEditorEditingHooks.Remove();
            NativeRepairHooks.Remove();
            DeferredRestores.Remove();
            NewGameStartHook.Remove();
            ClickedTooltips.Remove();
            PreferencesModsTab.Remove();
            IdPrefix.Remove();
            PatcherLog.DebugEnabled = false;
            PatcherLog.Output = null;
            PatcherLog.HideRoot(null, null);
        }

        void ReleaseReporter() {
            if (reporter == null) return;
            reporter.GetComponent<PatcherBehaviour>().Release();
            UnityEngine.Object.Destroy(reporter);
            reporter = null;
        }
    }
}
