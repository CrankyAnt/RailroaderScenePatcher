// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.UI.Outliner;
using RailroaderScenePatcher.World;
using UnityEngine;

namespace RailroaderScenePatcher.Session {
    // The patch engine of one loaded world and what it changes scene objects with: the capabilities of the object
    // families and the family scenes the window reads. It is prepared in two steps, because the game checks its track
    // markers before the world has finished loading.
    internal sealed class WorldRuntime {
        readonly PatcherBehaviour host;
        readonly List<SceneTargetHandler> maskHandlers = new List<SceneTargetHandler>();
        NativeTerrainWorld terrainWorld;
        GroundMaskWorld groundMaskWorld;

        internal WorldRuntime(PatcherBehaviour host) {
            this.host = host;
        }

        internal bool InMapEditor { get; private set; }
        internal PatchEngine Engine { get; private set; }
        internal PatchRuntime Runtime { get; private set; }
        internal SceneCapabilities Capabilities { get; private set; }
        internal NativePatchDiagnostics Diagnostics { get; private set; }
        internal NativeInventory Native { get; private set; }
        internal TrackPlacedObjects TrackPlaced { get; } = new TrackPlacedObjects();
        internal TrackMarkerWorld MarkerWorld { get; private set; }
        internal TrackMarkerScene MarkerScene { get; private set; }
        internal LocationSigns LocationSigns { get; private set; }
        internal GroundMasks GroundMasks { get; private set; }
        // Null when this game build has no readable track graph.
        internal NativeTrackPoses TrackPoses { get; private set; }
        internal CrossingCoverageScene CrossingCoverageScene { get; private set; }
        internal CrossingObjectScene CrossingObjectScene { get; private set; }

        // The engine and the capabilities that work before the world has finished loading.
        internal void Prepare() {
            if (Engine != null) return;
            InMapEditor = ModScenePatchFiles.IsMapEditor;
            Native = new NativeInventory(() => LocationSigns != null);
            OutlinerGrouping.Scene = new OutlinerScene();
            Capabilities = new SceneCapabilities(ModScenePatchFiles.MapIds, Native) {
                MapPatches = ModScenePatchFiles.MapPatchIds,
                Keys = TargetKeyCache.Of,
                Resolved = target => TargetKeyCache.Of(target),
                ModObjectWorld = new ModObjectWorld(),
            };
            var early = new FamilyRegistrationContext {
                Capabilities = Capabilities,
                GroundMasks = GroundMasks,
                KnownReferrers = host.Scan.KnownReferrers,
                TrackPlaced = TrackPlaced,
            };
            maskHandlers.AddRange(ModFamilyRegistry.RegisterEarlyCapabilities(early));
            MarkerWorld = early.MarkerWorld;
            MarkerScene = early.MarkerScene;
            Engine = new PatchEngine(Capabilities);
            if (InMapEditor) Engine.AdditionalMarkerClaimSources = ModScenePatchFiles.DiscoverMarkerClaimSources;
            Diagnostics = new NativePatchDiagnostics(host.Reports.Report);
            Runtime = NewRuntime();
        }

        // The capabilities that need the loaded world.
        internal void RegisterWorldCapabilities() {
            Capabilities.Live = IsLive;
            var registration = new FamilyRegistrationContext {
                Capabilities = Capabilities,
                KnownReferrers = host.Scan.KnownReferrers,
                TrackPlaced = TrackPlaced,
                MarkerScene = MarkerScene,
                MaskHandlers = maskHandlers,
                Report = (key, message) => host.Reports.Report(key, message),
                SetStatus = message => host.Reports.Status = message,
            };
            maskHandlers.AddRange(ModFamilyRegistry.RegisterWorldCapabilities(registration));
            terrainWorld = registration.TerrainWorld;
            LocationSigns = registration.LocationSigns;
            GroundMasks = registration.GroundMasks;
            groundMaskWorld = registration.GroundMaskWorld;
            CrossingCoverageScene = registration.CrossingCoverageScene;
            CrossingObjectScene = registration.CrossingObjectScene;
            try {
                TrackPoses = new NativeTrackPoses();
                Capabilities.Tracks = TrackPoses;
            } catch (Exception e) {
                var reason = PatcherLog.Reason(e, useBaseException: true);
                PatcherLog.Debug($"The patcher couldn't prepare to place objects along tracks: {reason}");
            }
            PatcherLog.Debug($"Finished checking which changes the patcher can make in game version {Application.version}.");
        }

        static bool IsLive(object target, TargetIdentity identity) {
            if (!(target is GameObject live) || live == null) return false;
            var loaded = live.scene.IsValid() && live.scene.isLoaded;
            return loaded && live.scene.name == identity.Scene && SceneHierarchy.PathOf(live.transform) == identity.Path;
        }

        internal void RebindTerrain() {
            if (terrainWorld == null) return;
            try {
                terrainWorld.Rebind();
            } catch (Exception e) {
                var reason = PatcherLog.Reason(e, useBaseException: true);
                var problem = $"The patcher couldn't reconnect location signs to the loaded terrain: {reason}.";
                host.Reports.Report("terrain-rebind", $"{problem} {WindowGuidance.ReloadMap} {PatcherLog.ReportToAuthor}");
            }
        }

        // The same world loads again: the engine keeps what it changed and gets a runtime for the new load.
        internal ReentryResult Reenter() {
            var reentry = Engine.Reenter();
            Runtime = NewRuntime();
            return reentry;
        }

        PatchRuntime NewRuntime() => new PatchRuntime(Engine, Diagnostics, PatcherBehaviour.Version, Application.version);

        internal void Release() {
            Capabilities?.Dispose();
            GroundMasks?.Dispose();
            GroundMasks = null;
            GroundMaskWorld.Release(groundMaskWorld);
            groundMaskWorld = null;
            LocationSigns?.Dispose();
            LocationSigns = null;
            terrainWorld?.Dispose();
            terrainWorld = null;
            maskHandlers.Clear();
            Capabilities = null;
            CrossingCoverageScene = null;
            Engine = null;
            Native = null;
            Runtime = null;
            MarkerWorld = null;
            MarkerScene = null;
            Diagnostics = null;
        }
    }
}
