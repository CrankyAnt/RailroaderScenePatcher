// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;

namespace RailroaderScenePatcher.Core.Runtime {
    // Builds the mod object of a modification: a copy of its source, placed beside the source without creating parents.
    internal sealed class ModObjectBuilder {
        readonly PatchEngine engine;
        readonly SceneTargetHandler scene;

        internal ModObjectBuilder(PatchEngine engine) {
            this.engine = engine;
            scene = engine.Scene;
        }

        // The object a mod object is copied from: its source, or another instance of it when the source is gone.
        sealed class Template {
            internal object Handle;
            internal string Path;
            internal bool IsFallback;
        }

        internal object Build(Modification parsed, string scenePatchFileKey) {
            var builder = ModObjects.Scene(scene);
            if (builder == null) throw new InvalidOperationException(ModObjects.Unavailable);
            var host = builder as ModObjectHost;
            var template = ChooseTemplate(parsed, host);
            var placement = engine.Evaluate(parsed.State).Placement;
            var markerId = CheckedMarkerId(parsed, template.Handle);
            var partSources = host?.PartMarkers(template.Handle) ?? Array.Empty<object>();
            CheckPartMarkerIds(parsed, partSources);
            var root = RootPath(parsed, template.Path);
            var target = parsed.Identity.At(root);
            var padLocation = target.Structure == CrossingPadScene.Structure ? parsed.State.Marker?.Location : null;
            object built;
            if (parsed.DestinationController != null) {
                built = BuildMast(parsed, target, template.Handle, placement);
            } else if (padLocation != null) {
                built = PadScene().BuildPad(target, template.Handle, placement, markerId, padLocation);
            } else if (parsed.PartTrackLocations != null) {
                built = PadScene().BuildCrossing(target, template.Handle, placement, parsed.PartMarkerIds, parsed.PartTrackLocations);
            } else if (partSources.Count != 0) {
                built = host.Build(target, template.Handle, placement, markerId, parsed.PartMarkerIds);
            } else {
                built = builder.Build(target, template.Handle, placement, markerId);
            }
            if (built == null) throw new InvalidOperationException(ModObjects.Unavailable);
            engine.BuiltObjects.Record(scenePatchFileKey, parsed.Id, root, built);
            engine.Track(parsed.Identity, built);
            PrepareOrRemove(parsed, built, template.Handle, scenePatchFileKey);
            if (template.IsFallback) {
                PatcherLog.Warning(ModObjects.FallbackWarning(scenePatchFileKey, parsed.Id, parsed.Source.Path, template.Path));
            }
            if (parsed.DestinationController != null) engine.BuiltObjects.RecordMastCopy(built, parsed);
            return built;
        }

        Template ChooseTemplate(Modification parsed, ModObjectHost host) {
            var sources = engine.Matches(parsed.Source);
            var unresolved = TargetResolution.Unresolved(sources);
            if (unresolved == null) return new Template { Handle = sources[0], Path = parsed.Source.Path };
            var missing = TargetResolution.Missing(sources);
            var fallback = missing ? FallbackInstance(parsed, host) : null;
            if (fallback == null) throw new InvalidOperationException(missing ? ModObjects.SourceMissing : ModObjects.SourceAmbiguous);
            return new Template { Handle = fallback.Handle, Path = fallback.Path, IsFallback = true };
        }

        // Missing-original fallback (ADR 0008): use first loaded non-mod instance with matching build (or any map spawn).
        SourceInstance FallbackInstance(Modification parsed, ModObjectHost host) {
            if (host == null || !host.SupportsSources) return null;
            IReadOnlyList<SourceInstance> candidates = null;
            if (parsed.Identity.Structure == SpawnPoints.Structure) {
                candidates = host.Instances(parsed.Source);
            } else if (parsed.SourceBuild != null) {
                candidates = host.Identical(parsed.Source, parsed.SourceBuild);
            }
            return candidates?.FirstOrDefault(IsLoadedOriginal);
        }

        bool IsLoadedOriginal(SourceInstance instance) =>
            instance?.Handle != null && !ModObjects.Within(instance.Path) && !engine.BuiltObjects.IsBuilt(instance.Handle);

        // Scene markers require a fresh markerId so copies don't steal the original's registration.
        string CheckedMarkerId(Modification parsed, object template) {
            var markerId = parsed.State.MarkerId;
            if (!ModObjects.IsSceneMarker(parsed.Identity.Structure)) return markerId;
            if (markerId == null) throw new InvalidPatchDefinitionException(ModObjects.NeedsMarkerId);
            var refused = ReplacementMarkerIds.CheckNewUse(scene, template, markerId);
            if (refused != null) throw new InvalidPatchDefinitionException(refused);
            return markerId;
        }

        void CheckPartMarkerIds(Modification parsed, IReadOnlyList<object> partSources) {
            var ids = parsed.PartMarkerIds;
            if (partSources.Count != ids.Length) {
                throw new InvalidPatchDefinitionException(ModObjects.PartMarkerIdCount(partSources.Count, ids.Length));
            }
            for (var i = 0; i < partSources.Count; i++) {
                var refused = ReplacementMarkerIds.CheckNewUse(scene, partSources[i], ids[i]);
                if (refused != null) throw new InvalidPatchDefinitionException(refused);
            }
        }

        // The path the mod object stands at: under its destination controller, or beside the object it is copied from.
        string RootPath(Modification parsed, string templatePath) {
            var parent = parsed.DestinationController != null
                ? engine.BuiltObjects.Standing(parsed.DestinationController).Path
                : ModObjects.StandsIn(parsed.Identity.Path, parsed.Source.Path, templatePath);
            var name = ModObjects.NameOf(parsed.Identity.Path);
            return parent == null ? name : $"{parent}/{name}";
        }

        object BuildMast(Modification parsed, TargetIdentity target, object template, Placement placement) {
            var mastWorld = ModObjects.MastScene(scene) ?? throw new InvalidOperationException(ModObjects.Unavailable);
            var masts = (scene as SceneCapabilities)?.MastCapability ?? throw new InvalidOperationException(ModObjects.Unavailable);
            var controllers = engine.Matches(parsed.DestinationController);
            if (TargetResolution.Unresolved(controllers) != null) throw new InvalidOperationException(ModObjects.MastDestinationMissing);
            var controller = controllers[0];
            return mastWorld.BuildMast(target, template, masts.MapForController(controller, placement), controller);
        }

        ModObjectHost PadScene() => ModObjects.PadScene(scene) ?? throw new InvalidOperationException(ModObjects.Unavailable);

        void PrepareOrRemove(Modification parsed, object built, object template, string scenePatchFileKey) {
            try {
                Prepare(parsed, built, template);
            } catch (Exception e) {
                var removalFailure = engine.BuiltObjects.CleanupFailed(scenePatchFileKey, parsed.Id, built, e);
                if (removalFailure != null) throw removalFailure;
                throw;
            }
        }

        // Duplicated spawn points take priority below all map spawns so they never hijack New Game start.
        void Prepare(Modification parsed, object built, object source) {
            if (parsed.Identity.Structure != SpawnPoints.Structure) return;
            var priorities = scene as ISpawnPointPriorities ?? (scene as SceneCapabilities)?.SpawnPriorities;
            if (priorities == null) throw new InvalidOperationException(SpawnPointCopies.Unavailable);
            var priority = SpawnPointCopies.Priority(priorities.MapPriorities(parsed.Identity.Scene), priorities.Priority(source));
            priorities.SetPriority(built, priority);
            if (priorities.Priority(built) != priority) {
                throw new InvalidOperationException("The mod object's spawn point priority didn't match the expected value.");
            }
            if (parsed.TeleportName != null) Name(built, parsed.TeleportName);
        }

        // Names a mod object in the scene and checks that the scene took the name.
        internal void Name(object modObject, string name) {
            var names = ModObjects.Host(scene);
            if (names == null || !names.SupportsNames) throw new InvalidOperationException(ModObjects.NamesUnavailable);
            names.Name(modObject, name);
            if (name != null && names.NameOf(modObject) != name) {
                throw new InvalidOperationException("The mod object's name didn't match the expected name.");
            }
        }
    }
}
