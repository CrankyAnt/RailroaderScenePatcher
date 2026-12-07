// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Threading;
using System;
using AssetPack.Runtime;
using Audio;
using Model.Database;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using Track.Crossings;
using UnityEngine;

namespace RailroaderScenePatcher.Families.Crossings {
    // Mirrors GradeCrossingController's ContentLibrary bell loading onto its child IntegerLoopingPlayer.
    internal sealed class CrossingBells {
        // The controller's bell player with the default audio the controller loaded for it.
        sealed class LoadedBell {
            internal IntegerLoopingPlayer Player;
            internal LoadedAssetReference<AudioClip> DefaultReference;
            internal AudioClip DefaultAudio;
        }

        readonly string defaultBell;

        internal CrossingBells() {
            CrossingAccess.RequireBellMembers();
            defaultBell = CrossingAccess.DefaultCrossingBellId;
        }

        internal IReadOnlyList<CrossingBellOption> Options(GameObject destination) {
            var library = CrossingBellLibrary.Current();
            var manager = CrossingBellLibrary.StoreManager(library);
            return CrossingBellLibrary.All(library)
                .Where(source => Offered(source, destination, manager, library))
                .Select(source => new CrossingBellOption(source.Identifier, source.Name))
                .ToArray();
        }

        internal string Selected(GameObject destination) => Selection(destination)?.Identifier ?? CrossingBellChoice.Default;

        internal void CheckChoice(GameObject destination, string identifier) => ResolveChoice(destination, identifier, out _);

        internal void Select(GameObject destination, string identifier) {
            identifier = identifier ?? CrossingBellChoice.Default;
            var previous = Selection(destination);
            var current = previous?.Identifier ?? CrossingBellChoice.Default;
            if (current == identifier) return;
            var source = ResolveChoice(destination, identifier, out var facts);
            var selection = identifier == CrossingBellChoice.Default ? null : AddSelection(destination, identifier, facts, source);
            try {
                // Only load for active components; inactive controllers can unload without Unity calling OnDestroy.
                var loads = selection != null && selection.isActiveAndEnabled && source != null;
                if (loads) StartLoad(selection, source);
                ApplyChoice(destination, selection, previous);
            } catch {
                Retire(selection);
                throw;
            }
            Retire(previous);
        }

        // Reconfigures an inactive bell player (which destroyed split clips on disable) before re-enabling;
        // skips if controller audio is still loading.
        internal void ReconfigureNative(GameObject controllerObject) {
            var gone = controllerObject == null || controllerObject.GetComponent<GradeCrossingController>() == null;
            if (gone) throw new InvalidOperationException("This bell's crossing controller no longer exists");
            var native = NativeBell(controllerObject);
            var reference = DefaultReference(controllerObject);
            var audio = reference?.Asset;
            if (native == null || audio == null) return;
            var selection = Selection(controllerObject);
            var bell = new LoadedBell { Player = native, DefaultReference = reference, DefaultAudio = audio };
            if (!ConfigureSelection(selection, bell)) ConfigureDefault(controllerObject, native, audio);
        }

        bool Offered(BellSource source, GameObject destination, AssetPackManager manager, IContentLibrary library) {
            if (source.Identifier == defaultBell) return false;
            if (!CrossingBellLibrary.FromModPack(manager, source.Identifier)) return false;
            var facts = CrossingBellLibrary.Facts(source, destination, true, library);
            return BellPattern.Problem(facts) == null;
        }

        BellSource ResolveChoice(GameObject destination, string identifier, out BellFacts facts) {
            facts = null;
            var gameChoice = identifier == null || identifier == CrossingBellChoice.Default || identifier == CrossingBellChoice.None;
            if (gameChoice) return null;
            var library = CrossingBellLibrary.Current();
            var source = CrossingBellLibrary.Find(library, identifier) ?? throw CrossingBellChoice.Missing(identifier);
            facts = CrossingBellLibrary.Facts(source, destination, true, library);
            var problem = BellPattern.Problem(facts);
            if (problem == null && GameSupplies(library, identifier)) problem = "the game supplies it";
            if (problem != null) {
                var message = $"Bell definition {identifier} is unavailable because {problem}. Choose another bell sound.";
                throw new InvalidPatchDefinitionException(message);
            }
            return source;
        }

        bool GameSupplies(IContentLibrary library, string identifier) {
            if (identifier == defaultBell) return true;
            return !CrossingBellLibrary.FromModPack(CrossingBellLibrary.StoreManager(library), identifier);
        }

        NativeCrossingBellSelection AddSelection(GameObject destination, string identifier, BellFacts facts, BellSource source) {
            var selection = destination.AddComponent<NativeCrossingBellSelection>();
            selection.Identifier = identifier;
            selection.Facts = facts;
            selection.Refresh = () => RefreshSelection(selection, source);
            return selection;
        }

        // Configures the bell player for the new choice; when that fails, restores the previous choice and rethrows.
        void ApplyChoice(GameObject destination, NativeCrossingBellSelection selection, NativeCrossingBellSelection previous) {
            var native = NativeBell(destination);
            var defaultReference = DefaultReference(destination);
            var defaultAudio = defaultReference?.Asset;
            if (native == null || defaultAudio == null) return;
            var bell = new LoadedBell { Player = native, DefaultReference = defaultReference, DefaultAudio = defaultAudio };
            try {
                var configured = ConfigureSelection(selection, bell);
                if (!configured && previous?.ConfiguredPlayer == native) ConfigureDefault(destination, native, defaultAudio);
            } catch {
                RestoreChoice(destination, previous, bell);
                throw;
            }
        }

        void RestoreChoice(GameObject destination, NativeCrossingBellSelection previous, LoadedBell bell) {
            try {
                if (!ConfigureSelection(previous, bell)) ConfigureDefault(destination, bell.Player, bell.DefaultAudio);
            } catch (Exception e) {
                PatcherLog.Warning("The patcher couldn't restore the crossing bell sound.", e);
            }
        }

        void ConfigureDefault(GameObject destination, IntegerLoopingPlayer native, AudioClip audio, bool silent = false) {
            var library = CrossingBellLibrary.Current();
            var source = CrossingBellLibrary.Find(library, defaultBell)
                ?? throw new InvalidOperationException($"The crossing bell definition {defaultBell} is not in the content library");
            var facts = CrossingBellLibrary.Facts(source, destination, source.Identifier == defaultBell, library);
            Configure(native, audio, facts, silent);
        }

        bool ConfigureSelection(NativeCrossingBellSelection selection, LoadedBell bell) {
            if (selection == null) return false;
            // Stops scheduled sound while keeping the player driven by the controller's play signal.
            var silenced = selection.Identifier == CrossingBellChoice.None;
            if (silenced) ConfigureDefault(selection.gameObject, bell.Player, bell.DefaultAudio, silent: true);
            else if (selection.Clip != null) Configure(bell.Player, selection.Clip, selection.Facts);
            else return false;
            selection.ConfiguredPlayer = bell.Player;
            selection.ConfiguredDefaultReference = bell.DefaultReference;
            return true;
        }

        void StartLoad(NativeCrossingBellSelection selection, BellSource source) {
            var scheduler = TaskScheduler.FromCurrentSynchronizationContext();
            selection.Cancel = new CancellationTokenSource();
            CrossingBellLibrary.LoadAudio(source, selection.Cancel.Token)
                .ContinueWith(task => LoadSelection(selection, task), CancellationToken.None, TaskContinuationOptions.None, scheduler);
        }

        void LoadSelection(NativeCrossingBellSelection selection, Task<LoadedAssetReference<AudioClip>> task) {
            LoadedAssetReference<AudioClip> result = null;
            try {
                result = task.Status == TaskStatus.RanToCompletion ? task.Result : null;
                if (Abandoned(selection)) {
                    // Reading the exception marks a failed load as observed.
                    _ = task.Exception;
                    return;
                }
                selection.Clip = LoadedClip(task, result, selection.Facts);
                selection.AudioReference = result;
                result = null;
            } catch (Exception e) {
                if (!Abandoned(selection)) SelectionFailed(selection, e);
            } finally {
                Release(result);
            }
        }

        void RefreshSelection(NativeCrossingBellSelection selection, BellSource source) {
            try {
                if (source != null && selection.Cancel == null) StartLoad(selection, source);
                var destination = selection.gameObject;
                var native = NativeBell(destination);
                if (native == null) return;
                // Wait for the controller's default audio reference before applying the choice, as native configures on arrival.
                var defaultReference = DefaultReference(destination);
                var unchanged = native == selection.ConfiguredPlayer
                    && ReferenceEquals(defaultReference, selection.ConfiguredDefaultReference);
                if (unchanged) return;
                var defaultAudio = defaultReference?.Asset;
                if (defaultAudio == null) return;
                var bell = new LoadedBell { Player = native, DefaultReference = defaultReference, DefaultAudio = defaultAudio };
                ApplySelection(destination, selection, bell);
            } catch (Exception e) {
                SelectionFailed(selection, e);
            }
        }

        // Configures the bell player for the selection; when that fails, restores the game's sound and rethrows.
        void ApplySelection(GameObject destination, NativeCrossingBellSelection selection, LoadedBell bell) {
            try {
                ConfigureSelection(selection, bell);
            } catch {
                try {
                    ConfigureDefault(destination, bell.Player, bell.DefaultAudio);
                } catch (Exception e) {
                    PatcherLog.Warning("The patcher couldn't restore the game's crossing bell sound.", e);
                }
                throw;
            }
        }

        static bool Abandoned(NativeCrossingBellSelection selection) => selection == null || selection.Refresh == null;

        static AudioClip LoadedClip(Task<LoadedAssetReference<AudioClip>> task, LoadedAssetReference<AudioClip> result, BellFacts facts) {
            if (task.IsFaulted) throw task.Exception.GetBaseException();
            if (result == null) throw new InvalidOperationException("the game returned no reference to the bell audio");
            var audio = result.Asset;
            if (audio == null) throw new InvalidOperationException("the loaded audio clip is missing");
            var problem = BellPattern.ClipProblem(audio.samples, audio.frequency, facts.Indexes);
            if (problem != null) throw new InvalidOperationException(problem);
            return audio;
        }

        static void Release(LoadedAssetReference<AudioClip> result) {
            try {
                result?.Dispose();
            } catch (Exception e) {
                PatcherLog.Debug(() => $"Crossing bell audio release failed: {e}");
            }
        }

        static void SelectionFailed(NativeCrossingBellSelection selection, Exception error) {
            var place = SceneHierarchy.PathOf(selection.transform);
            var message = $"The patcher couldn't set crossing bell sound {selection.Identifier} at {place}. {PatcherLog.ReportToModAuthor}";
            Retire(selection);
            PatcherLog.Warning(message, error);
        }

        static void Retire(NativeCrossingBellSelection selection) {
            if (selection == null) return;
            selection.Release();
            UnityEngine.Object.Destroy(selection);
        }

        static void Configure(IntegerLoopingPlayer native, AudioClip audio, BellFacts facts, bool silent = false) {
            var indexes = facts.Indexes.Select(i => (float)i).ToArray();
            native.Configure(audio, indexes, silent ? 0f : (float)facts.Volume);
        }

        static NativeCrossingBellSelection Selection(GameObject destination) {
            return destination.GetComponents<NativeCrossingBellSelection>()
                .FirstOrDefault(selection => selection.Identifier != null);
        }

        static LoadedAssetReference<AudioClip> DefaultReference(GameObject destination) =>
            CrossingAccess.AudioLoadReference(destination.GetComponent<GradeCrossingController>());

        static IntegerLoopingPlayer NativeBell(GameObject controller) =>
            controller == null ? null : CrossingAccess.BellPlayer(controller.GetComponent<GradeCrossingController>());
    }
}
