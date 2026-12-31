// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Linq;
using Railroader.Modding;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.World;
using UnityEngine;

namespace RailroaderScenePatcher.Session;

internal sealed class PatcherLifecycle
{
    GameObject? reporter;
    IModContext? context;
    LocalWorldBinding<PatcherBehaviour>? world;

    IModContext Context => context ?? throw new InvalidOperationException("The patcher's mod context isn't loaded");

    internal void Load(IModContext value)
    {
        context = value;
        PatcherLog.Output = new ModLogOutput(context.Log);
        try
        {
            var home = System.IO.Path.GetDirectoryName(
                System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(context.ModDirectory))
            );
            if (!String.IsNullOrEmpty(home))
                PatcherLog.HideRoot(home, "");
            PatcherLog.HideRoot(System.IO.Path.GetDirectoryName(Application.dataPath), "");
            PatcherLog.HideRoot(Application.persistentDataPath, "");
            PatcherLog.HideRoot(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "~");
        }
        catch { }
        var settings = PreferencesModsTab.Install(context.ModDirectory);
        IdPrefix.Install(settings);
        SelectInWorldKey.Install(settings);
        var updates = new UpdateNotice(settings, PatcherBehaviour.Version);
        PreferencesModsTab.Updates = updates;
        UpdateCheck.Install(context.ModDirectory, updates);
        CrossingMastBells.Install(SceneHierarchy.PathOf);
        WorldInputHooks.Connect(() => GizmoController.InputState);
        MapEditorEditingHooks.Install();
        NativeSaveClick.Install();
        ObjectRenameHook.Install();
        MapEditorReload.Install();
        TrackMarkerRepairHooks.Install(RepairBeforeMarkerCheck, AwaitsModification);
        DeferredRestores.Install(ConstructionSegmentNative.DefersRestore, SceneHierarchy.PathOf);
        NewGameStartHook.Install(BeforeNewGameStart);
        MissingObjectWarnings.Install(name => world?.State?.AccountsForMissing(name) == true);
        ClickedTooltips.Install();
        if (NativeSaveClick.Installation.HasFailed)
            PatcherLog.Warning(NativeSaveClick.Installation.Reason);
        if (ObjectRenameHook.Installation.HasFailed)
            PatcherLog.Warning(
                ObjectRenameHook.Installation.Reason
                    + ". A milestone link keeps the old name of a renamed object. "
                    + PatcherLog.ReportToAuthor
            );
        if (TrackMarkerRepairHooks.Installation.HasFailed)
            PatcherLog.Warning(
                TrackMarkerRepairHooks.Installation.Reason
                    + ". The game still checks track markers and shows warnings about them. "
                    + PatcherLog.ReportToAuthor
            );
        if (DeferredRestores.Installation.HasFailed)
            PatcherLog.Warning(
                DeferredRestores.Installation.Reason
                    + ". The game finishes restoring objects before scene patch files are applied. "
                    + PatcherLog.ReportToAuthor
            );
        if (NewGameStartHook.Installation.HasFailed)
            PatcherLog.Warning(
                NewGameStartHook.Installation.Reason
                    + ". A new game starts at the spawn point's position in the map, without this mod's change. "
                    + PatcherLog.ReportToAuthor
            );
        if (MissingObjectWarnings.Installation.HasFailed)
            PatcherLog.Warning(
                MissingObjectWarnings.Installation.Reason
                    + ". The game still shows warnings about these objects. "
                    + PatcherLog.ReportToAuthor
            );
        if (ClickedTooltips.Installation.HasFailed)
            PatcherLog.Warning(
                ClickedTooltips.Installation.Reason
                    + ". A tooltip can appear right after a click. "
                    + PatcherLog.ReportToAuthor
            );
    }

    LocalWorldBinding<PatcherBehaviour> Binding() =>
        world
        ?? (
            world = new LocalWorldBinding<PatcherBehaviour>(
                CreateHost,
                DestroyHost,
                h => h.BeginAttempt(),
                () => LoadAttempt.Begin(LoadedMap())
            )
        );

    static string? LoadedMap()
    {
        try
        {
            return ModScenePatchFiles.MapIds().FirstOrDefault();
        }
        catch
        {
            return null;
        }
    }

    internal void WorldLoad()
    {
        try
        {
            LoadWorld();
        }
        finally
        {
            try
            {
                MissingObjectWarnings.RunDeferredChecks();
                RunDeferredMarkerChecks();
            }
            finally
            {
                try
                {
                    DeferredRestores.HandBack();
                }
                finally
                {
                    LoadAttempt.End();
                }
            }
        }
    }

    void LoadWorld()
    {
        GroupWorld.WorldLoaded();
        CrossingMastBells.Resume();
        object map,
            attempt;
        try
        {
            map = MapContext();
            attempt = AttemptIdentity();
        }
        catch (Exception e)
        {
            Unbound(
                "The patcher couldn't identify the loaded map and skipped all scene patch files: "
                    + (PatcherLog.Reason(e, useBaseException: true) ?? "").TrimEnd('.')
                    + ". "
                    + WindowGuidance.ReloadMap
                    + " "
                    + PatcherLog.ReportToAuthor
            );
            return;
        }
        var binding = Binding();
        if (binding.Enter(map, attempt) == WorldEntry.Repeated)
            LoadAttempt.Resume();
        var state = binding.State;
        if (state == null)
        {
            PatcherLog.Error(
                "The patcher couldn't load scene patches for the current map: "
                    + binding.Error
                    + ". "
                    + PatcherLog.ReportToAuthor
            );
            return;
        }
        if (binding.ReentryError != null)
            state.ReportWorld(
                "Scene patch state couldn't be retained for the current map: "
                    + binding.ReentryError
                    + ". "
                    + PatcherLog.ReportToAuthor
            );
        if (!state.Initialized)
            state.Initialize();
        else
            state.ApplyScenePatchFiles();
    }

    static Tuple<string, bool> MapContext() =>
        Tuple.Create(String.Join("\n", ModScenePatchFiles.MapIds()), ModScenePatchFiles.IsMapEditor);

    static Tuple<Map.Runtime.MapManager, object> AttemptIdentity()
    {
        var manager = Map.Runtime.MapManager.Instance;
        if (manager == null)
            throw new InvalidOperationException("Map manager unavailable");
        return Tuple.Create(manager, (object)Track.Graph.Shared);
    }

    PatcherBehaviour CreateHost()
    {
        var host = new GameObject("CrankyAnt Scene Patcher");
        UnityEngine.Object.DontDestroyOnLoad(host);
        var behaviour = host.AddComponent<PatcherBehaviour>();
        try
        {
            behaviour.PrepareRuntime();
        }
        catch
        {
            DestroyHost(behaviour);
            throw;
        }
        return behaviour;
    }

    static void DestroyHost(PatcherBehaviour behaviour)
    {
        if (behaviour == null)
            return;
        behaviour.Release();
        UnityEngine.Object.Destroy(behaviour.gameObject);
    }

    void Unbound(string message)
    {
        var state = world?.State;
        if (state == null)
        {
            if (reporter == null)
            {
                reporter = new GameObject("CrankyAnt Scene Patcher diagnostics");
                UnityEngine.Object.DontDestroyOnLoad(reporter);
                reporter.AddComponent<PatcherBehaviour>();
            }
            state = reporter.GetComponent<PatcherBehaviour>();
        }
        state.ReportWorld(message);
    }

    void RepairBeforeMarkerCheck(Track.TrackMarker marker)
    {
        var state = Binding().Prepare(MapContext());
        if (state != null)
            state.RepairBeforeMarkerCheck(marker);
    }

    bool AwaitsModification(Track.TrackMarker marker)
    {
        var state = Binding().Prepare(MapContext());
        return state != null && state.AwaitsModification(marker);
    }

    void RunDeferredMarkerChecks()
    {
        var state = world?.State;
        if (state != null)
            state.FinishLoadPass();
        TrackMarkerRepairHooks.RunDeferredChecks(marker => state != null && state.SettledByModification(marker));
    }

    void BeforeNewGameStart()
    {
        try
        {
            var binding = Binding();
            var state = binding.Prepare(MapContext());
            if (state == null)
            {
                PatcherLog.Warning(
                    "The patcher couldn't prepare spawn point changes before the new game started: "
                        + binding.Error
                        + ". "
                        + PatcherLog.ReportToAuthor
                );
                return;
            }
            var applied = state.BeforeNewGameStart();
            if (applied > 0)
                PatcherLog.Debug(
                    applied
                        + " spawn point modification"
                        + (applied == 1 ? "" : "s")
                        + " applied before the new game started"
                );
        }
        catch (Exception e)
        {
            PatcherLog.Warning(
                "The patcher couldn't prepare spawn point changes before the new game started. "
                    + PatcherLog.ReportToAuthor,
                e
            );
        }
    }

    internal void WorldUnload()
    {
        try
        {
            CrossingMastBells.Suspend();
            DeferredRestores.HandBack();
            TrackMarkerRepairHooks.Reset();
            MissingObjectWarnings.Reset();
            world?.State?.EndAttempt();
            world?.EndAttempt();
            LoadAttempt.End();
            ReleaseReporter();
        }
        finally
        {
            NativeSceneObjects.WorldUnloaded();
            GroupWorld.WorldUnloaded();
            ModObjectWorld.WorldUnloaded();
            SceneHierarchy.WorldUnloaded();
            NativeInventory.WorldUnloaded();
            RailroaderScenePatcher.Core.Scene.OutlinerGrouping.WorldUnloaded();
            RailroaderScenePatcher.Families.Crossings.CrossingDetectionTrack.WorldUnloaded();
        }
    }

    internal void Unload()
    {
        CrossingMastBells.Remove();
        TrackMarkerRepairHooks.Reset();
        world?.Release();
        ReleaseReporter();
        MapEditorReload.Remove();
        NativeSaveClick.Remove();
        ObjectRenameHook.Remove();
        MapEditorEditingHooks.Remove();
        TrackMarkerRepairHooks.Remove();
        DeferredRestores.Remove();
        NewGameStartHook.Remove();
        MissingObjectWarnings.Remove();
        ClickedTooltips.Remove();
        UpdateCheck.Remove();
        PreferencesModsTab.Remove();
        SelectInWorldKey.Remove();
        IdPrefix.Remove();
        PatcherLog.DebugEnabled = false;
        PatcherLog.Output = null;
        PatcherLog.HideRoot(null, null);
    }

    void ReleaseReporter()
    {
        if (reporter == null)
            return;
        reporter.GetComponent<PatcherBehaviour>().Release();
        UnityEngine.Object.Destroy(reporter);
        reporter = null;
    }
}
