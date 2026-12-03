// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Threading;
using System;
using AssetPack.Runtime;
using Audio;
using KeyValue.Runtime;
using Model.Database;
using Model.Definition.Data;
using Model.Definition;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using Track.Crossings;
using UnityEngine;

namespace RailroaderScenePatcher.Families.Crossings {
    // A bell definition of the content library, as the bell pattern resolves it.
    internal sealed class BellSource {
        internal string Identifier, Name;
        internal ObjectDefinition Definition;
    }
    // A selection follows its controller when Railroader replaces the controller's bell player.
    internal sealed class NativeCrossingBellSelection : MonoBehaviour {
        internal string Identifier;
        internal CancellationTokenSource Cancel;
        internal IDisposable AudioReference;
        internal AudioClip Clip;
        internal BellFacts Facts;
        internal IntegerLoopingPlayer ConfiguredPlayer;
        internal object ConfiguredDefaultReference;
        internal Action Refresh;
        void LateUpdate() => Refresh?.Invoke();
        internal void Release() {
            Identifier = null;
            Refresh = null;
            if (Cancel != null) {
                try { Cancel.Cancel(); } catch (Exception e) { PatcherLog.Debug(() => "Crossing bell load cancellation failed: " + e); }
                Cancel.Dispose();
                Cancel = null;
            }
            try { AudioReference?.Dispose(); } catch (Exception e) { PatcherLog.Debug(() => "Crossing bell audio release failed: " + e); }
            AudioReference = null;
            Clip = null;
        }
        void OnDestroy() => Release();
    }
    // The controller-bound bell pattern of the game's crossing bell. Track.Crossings.GradeCrossingController creates a child
    // Audio.IntegerLoopingPlayer, resolves its bell definition through TrainController.Shared.ContentLibrary, loads the
    // definition's audio with PrefabStoreExtensions.LoadAssetAsync<AudioClip>, configures the player with the clip, indexes
    // and volume, keeps and later disposes the loaded reference, and sets the player's play field and its key-value object's
    // bell key from the lights state. Locomotive bells (Audio.BellController) load their definition the same way.
    internal sealed class CrossingBells {
        // The bell sources: the identifiers of the bell definitions the game's crossing controllers load.
        internal IReadOnlyList<string> Sources { get; }
        // Raises a warning with a key, a message and the originator it is about; null logs it to the Unity log.
        internal Action<string, string, string> Warn;
        internal CrossingBells() {
            CrossingAccess.RequireBellMembers();
            Sources = new[] { CrossingAccess.DefaultCrossingBellId };
        }
        static IContentLibrary Library() {
            var shared = TrainController.Shared ?? throw new InvalidOperationException("The train controller is not loaded, so the content library is unavailable");
            return shared.ContentLibrary ?? throw new InvalidOperationException("The content library is unavailable");
        }
        // Every bell definition the content library holds.
        internal IReadOnlyList<BellSource> All() => All(Library());
        static IReadOnlyList<BellSource> All(IContentLibrary library) =>
            library.AllDefinitionInfosOfType<BellDefinition>().Select(Source).OrderBy(b => b.Identifier, StringComparer.Ordinal).ToList();
        static BellSource Source<T>(TypedContainerItem<T> item) where T : ObjectDefinition =>
            new BellSource { Identifier = item.Identifier, Definition = item.Definition, Name = item.Metadata?.Name };
        // The definitions under the identifier: its bell definitions, or a definition of another kind for the pattern to
        // reject. The content library keys definitions by identifier, so at most one is found. Nothing is loaded.
        internal IReadOnlyList<BellSource> Resolve(string identifier) {
            var bells = All().Where(b => b.Identifier == identifier).ToList();
            if (bells.Count > 0) return bells;
            var other = Find(Library(), identifier);
            return other == null ? Array.Empty<BellSource>() : new[] { other };
        }
        static BellSource Find(IContentLibrary library, string identifier) =>
            library.TryGetDefinitionInfo<ObjectDefinition>(identifier, out var info) && info != null ? Source(info) : null;
        static AssetPackManager StoreManager(IContentLibrary library) =>
            library as AssetPackManager ?? throw new MissingMethodException(library.GetType().FullName, nameof(AssetPackManager.TryGetStoreForDefinition));
        static bool FromModPack(AssetPackManager manager, string identifier) =>
            manager.TryGetStoreForDefinition(identifier, out var store) && store != null
            && store.Identifier is string pack && !pack.StartsWith("rr/", StringComparison.Ordinal);
        internal IReadOnlyList<CrossingBellOption> Options(GameObject destination) {
            var library = Library();
            var manager = StoreManager(library);
            return All(library).Where(source => source.Identifier != Sources[0] && FromModPack(manager, source.Identifier)
                    && BellPattern.Problem(Facts(source, destination, true, library)) == null)
                .Select(source => new CrossingBellOption(source.Identifier, source.Name)).ToArray();
        }
        // What the bell pattern reads from the definition and the destination controller.
        internal BellFacts Facts(BellSource source, GameObject destination) => Facts(source, destination, false, Library());
        BellFacts Facts(BellSource source, GameObject destination, bool selectedSource, IContentLibrary library) {
            var facts = new BellFacts { DestinationKeyValueObjects = destination.GetComponents<KeyValueObject>().Length, Kind = source.Definition.Kind, CrossingBell = selectedSource || Sources.Contains(source.Identifier) };
            if (facts.Kind != "Bell" || !(source.Definition is BellDefinition bell)) return facts;
            var audio = bell.Audio;
            var asset = audio?.Audio;
            facts.AudioNamed = asset != null && !asset.IsEmpty;
            if (!facts.AudioNamed) return facts;
            facts.Audio = asset.ToString();
            try { facts.AudioResolves = library.TryResolveAssetReference(new AssetLocator(asset, source.Identifier), out _); }
            catch { facts.AudioResolves = false; }
            facts.Indexes = (audio.Indexes ?? Array.Empty<float>()).Select(i => (double)i).ToArray();
            facts.Volume = audio.Volume;
            return facts;
        }
        static Task<LoadedAssetReference<AudioClip>> LoadAudio(BellSource source, CancellationToken token) {
            var asset = ((BellDefinition)source.Definition).Audio.Audio;
            return Library().LoadAssetAsync<AudioClip>(new AssetLocator(asset, source.Identifier), token);
        }
        // Configures a controller's own bell player again with the clip the controller loaded, its definition's indexes
        // and volume: what GradeCrossingController.LoadBellAudio does once. A player that was disabled destroyed the
        // clips it split and splits none when it is enabled, so an existing bell needs this before it is enabled
        // again: called on the inactive player, Configure sets the clips and starts no loop.
        // While the controller's audio still loads there is nothing to do: the controller configures the player itself.
        internal void ReconfigureNative(GameObject controllerObject) {
            if (controllerObject == null || controllerObject.GetComponent<GradeCrossingController>() == null) throw new InvalidOperationException("This bell's crossing controller no longer exists");
            var native = NativeBell(controllerObject);
            var reference = DefaultReference(controllerObject);
            var audio = reference?.Asset;
            if (native == null || audio == null) return;
            var selection = Selection(controllerObject);
            if (!ConfigureSelection(selection, native, reference, audio)) ConfigureDefault(controllerObject, native, audio);
        }
        static LoadedAssetReference<AudioClip> DefaultReference(GameObject destination) =>
            CrossingAccess.AudioLoadReference(destination.GetComponent<GradeCrossingController>());
        void ConfigureDefault(GameObject destination, IntegerLoopingPlayer native, AudioClip audio, bool silent = false) {
            var identifier = Sources[0];
            var source = Find(Library(), identifier) ?? throw new InvalidOperationException("The crossing bell definition " + identifier + " is not in the content library");
            Configure(native, audio, Facts(source, destination), silent);
        }
        static void Configure(IntegerLoopingPlayer native, AudioClip audio, BellFacts facts, bool silent = false) =>
            native.Configure(audio, facts.Indexes.Select(i => (float)i).ToArray(), silent ? 0f : (float)facts.Volume);
        bool ConfigureSelection(NativeCrossingBellSelection selection, IntegerLoopingPlayer native, object defaultReference, AudioClip defaultAudio) {
            if (selection == null) return false;
            // Configure stops any scheduled sound and keeps the player under the controller's normal play signal.
            if (selection.Identifier == CrossingBellChoice.None) ConfigureDefault(selection.gameObject, native, defaultAudio, true);
            else if (selection.Clip != null) Configure(native, selection.Clip, selection.Facts);
            else return false;
            selection.ConfiguredPlayer = native;
            selection.ConfiguredDefaultReference = defaultReference;
            return true;
        }
        static NativeCrossingBellSelection Selection(GameObject destination) => destination.GetComponents<NativeCrossingBellSelection>()
            .FirstOrDefault(selection => selection.Identifier != null);
        internal string Selected(GameObject destination) => Selection(destination)?.Identifier ?? CrossingBellChoice.Default;

        internal void CheckChoice(GameObject destination, string identifier) => ResolveChoice(destination, identifier, out _);
        BellSource ResolveChoice(GameObject destination, string identifier, out BellFacts facts) {
            facts = null;
            if (identifier == null || identifier == CrossingBellChoice.Default || identifier == CrossingBellChoice.None) return null;
            var library = Library();
            var source = Find(library, identifier) ?? throw CrossingBellChoice.Missing(identifier);
            facts = Facts(source, destination, true, library);
            var problem = BellPattern.Problem(facts);
            if (problem == null && (identifier == Sources[0] || !FromModPack(StoreManager(library), identifier)))
                problem = "the game supplies it";
            if (problem != null) {
                var message = "Bell definition " + identifier + " is unavailable because " + problem + ". Choose another bell sound.";
                throw new InvalidPatchDefinitionException(message, message);
            }
            return source;
        }
        internal void Select(GameObject destination, string identifier) {
            identifier = identifier ?? CrossingBellChoice.Default;
            var previous = Selection(destination);
            if ((previous?.Identifier ?? CrossingBellChoice.Default) == identifier) return;
            var source = ResolveChoice(destination, identifier, out var facts);
            NativeCrossingBellSelection selection = null;
            if (identifier != CrossingBellChoice.Default) {
                selection = destination.AddComponent<NativeCrossingBellSelection>();
                selection.Identifier = identifier;
                selection.Facts = facts;
                selection.Refresh = () => RefreshSelection(selection, source);
            }
            try {
                // A previously inactive controller can be unloaded without Unity invoking OnDestroy. Start the load only
                // for a component that has become active, so an inactive selection holds no asset reference or pending load.
                if (selection != null && selection.isActiveAndEnabled && source != null) StartLoad(selection, source);
                var native = NativeBell(destination);
                var defaultReference = DefaultReference(destination);
                var defaultAudio = defaultReference?.Asset;
                if (native != null && defaultAudio != null) {
                    try {
                        if (!ConfigureSelection(selection, native, defaultReference, defaultAudio) && previous?.ConfiguredPlayer == native)
                            ConfigureDefault(destination, native, defaultAudio);
                    } catch {
                        try {
                            if (!ConfigureSelection(previous, native, defaultReference, defaultAudio)) ConfigureDefault(destination, native, defaultAudio);
                        } catch (Exception e) { PatcherLog.Warning("The patcher couldn't restore the crossing bell sound.", e); }
                        throw;
                    }
                }
            } catch {
                Retire(selection);
                throw;
            }
            Retire(previous);
        }
        static void Retire(NativeCrossingBellSelection selection) {
            if (selection == null) return;
            selection.Release();
            UnityEngine.Object.Destroy(selection);
        }
        void StartLoad(NativeCrossingBellSelection selection, BellSource source) {
            var scheduler = TaskScheduler.FromCurrentSynchronizationContext();
            selection.Cancel = new CancellationTokenSource();
            LoadAudio(source, selection.Cancel.Token).ContinueWith(task => LoadSelection(selection, task), CancellationToken.None, TaskContinuationOptions.None, scheduler);
        }
        void LoadSelection(NativeCrossingBellSelection selection, Task<LoadedAssetReference<AudioClip>> task) {
            LoadedAssetReference<AudioClip> result = null;
            try {
                result = task.Status == TaskStatus.RanToCompletion ? task.Result : null;
                if (selection == null || selection.Refresh == null) { _ = task.Exception; return; }
                if (task.IsFaulted) throw task.Exception.GetBaseException();
                if (result == null) throw new InvalidOperationException("the audio load returned no reference");
                var audio = result.Asset;
                if (audio == null) throw new InvalidOperationException("the loaded audio clip is missing");
                var problem = BellPattern.ClipProblem(audio.samples, audio.frequency, selection.Facts.Indexes);
                if (problem != null) throw new InvalidOperationException(problem);
                selection.Clip = audio;
                selection.AudioReference = result;
                result = null;
            } catch (Exception e) {
                if (selection != null && selection.Refresh != null) SelectionFailed(selection, e);
            } finally {
                try { result?.Dispose(); } catch (Exception e) { PatcherLog.Debug(() => "Crossing bell audio release failed: " + e); }
            }
        }
        void RefreshSelection(NativeCrossingBellSelection selection, BellSource source) {
            try {
                if (source != null && selection.Cancel == null) StartLoad(selection, source);
                var destination = selection.gameObject;
                var native = NativeBell(destination);
                if (native == null) return;
                // The game configures its default player when this reference arrives. Wait for it before applying the choice.
                var defaultReference = DefaultReference(destination);
                if (native == selection.ConfiguredPlayer && ReferenceEquals(defaultReference, selection.ConfiguredDefaultReference)) return;
                var defaultAudio = defaultReference?.Asset;
                if (defaultAudio == null) return;
                try { ConfigureSelection(selection, native, defaultReference, defaultAudio); }
                catch {
                    try { ConfigureDefault(destination, native, defaultAudio); }
                    catch (Exception e) { PatcherLog.Warning("The patcher couldn't restore the game's crossing bell sound.", e); }
                    throw;
                }
            } catch (Exception e) { SelectionFailed(selection, e); }
        }
        static void SelectionFailed(NativeCrossingBellSelection selection, Exception error) {
            var message = "The patcher couldn't set crossing bell sound " + selection.Identifier + " at " + SceneHierarchy.PathOf(selection.transform)
                + ". " + PatcherLog.ReportToModAuthor;
            Retire(selection);
            PatcherLog.Warning(message, error);
        }
        static IntegerLoopingPlayer NativeBell(GameObject controller) =>
            controller == null ? null : CrossingAccess.BellPlayer(controller.GetComponent<GradeCrossingController>());
    }
}
