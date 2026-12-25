// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AssetPack.Runtime;
using Audio;
using KeyValue.Runtime;
using Model.Database;
using Model.Definition;
using Model.Definition.Data;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using Track.Crossings;
using UnityEngine;

namespace RailroaderScenePatcher.Families.Crossings;

internal sealed class BellSource
{
    internal BellSource(string identifier, string? name, ObjectDefinition definition)
    {
        Identifier = identifier;
        Name = name;
        Definition = definition;
    }

    internal string Identifier { get; }
    internal string? Name { get; }
    internal ObjectDefinition Definition { get; }
}

internal sealed class NativeCrossingBellSelection : MonoBehaviour
{
    internal string? Identifier;
    internal CancellationTokenSource? Cancel;
    internal IDisposable? AudioReference;
    internal AudioClip? Clip;
    internal BellFacts? Facts;
    internal IntegerLoopingPlayer? ConfiguredPlayer;
    internal object? ConfiguredDefaultReference;
    internal Action? Refresh;

    void LateUpdate() => Refresh?.Invoke();

    internal void Release()
    {
        Identifier = null;
        Refresh = null;
        if (Cancel != null)
        {
            try
            {
                Cancel.Cancel();
            }
            catch (Exception e)
            {
                PatcherLog.Debug(() => "The patcher couldn't cancel loading the crossing bell sound: " + e);
            }
            Cancel.Dispose();
            Cancel = null;
        }
        try
        {
            AudioReference?.Dispose();
        }
        catch (Exception e)
        {
            PatcherLog.Debug(() => "The patcher couldn't release the crossing bell audio: " + e);
        }
        AudioReference = null;
        Clip = null;
    }

    void OnDestroy() => Release();
}

internal sealed class CrossingBells
{
    internal IReadOnlyList<string> Sources { get; }

    internal CrossingBells()
    {
        CrossingAccess.RequireBellMembers();
        Sources = new[] { CrossingAccess.DefaultCrossingBellId };
    }

    static IContentLibrary Library()
    {
        var shared = TrainController.Shared;
        if (shared == null)
            throw new InvalidOperationException(
                "The content library is unavailable because the train controller isn't loaded"
            );
        return shared.ContentLibrary ?? throw new InvalidOperationException("The content library is unavailable");
    }

    static List<BellSource> All(IContentLibrary library) =>
        library
            .AllDefinitionInfosOfType<BellDefinition>()
            .Select(Source)
            .OrderBy(b => b.Identifier, StringComparer.Ordinal)
            .ToList();

    static BellSource Source<T>(TypedContainerItem<T> item)
        where T : ObjectDefinition => new BellSource(item.Identifier, item.Metadata?.Name, item.Definition);

    static BellSource? Find(IContentLibrary library, string identifier) =>
        library.TryGetDefinitionInfo<ObjectDefinition>(identifier, out var info) && info != null ? Source(info) : null;

    static AssetPackManager StoreManager(IContentLibrary library) =>
        library as AssetPackManager
        ?? throw new MissingMethodException(
            library.GetType().FullName,
            nameof(AssetPackManager.TryGetStoreForDefinition)
        );

    static bool FromModPack(AssetPackManager manager, string identifier) =>
        manager.TryGetStoreForDefinition(identifier, out var store)
        && store != null
        && store.Identifier is string pack
        && !pack.StartsWith("rr/", StringComparison.Ordinal);

    internal IReadOnlyList<CrossingBellOption> Options(GameObject destination)
    {
        var library = Library();
        var manager = StoreManager(library);
        return All(library)
            .Where(source =>
                source.Identifier != Sources[0]
                && FromModPack(manager, source.Identifier)
                && BellPattern.Problem(Facts(source, destination, true, library)) == null
            )
            .Select(source => new CrossingBellOption(source.Identifier, source.Name ?? source.Identifier))
            .ToArray();
    }

    internal BellFacts Facts(BellSource source, GameObject destination) => Facts(source, destination, false, Library());

    BellFacts Facts(BellSource source, GameObject destination, bool selectedSource, IContentLibrary library)
    {
        var facts = new BellFacts
        {
            DestinationKeyValueObjects = destination.GetComponents<KeyValueObject>().Length,
            Kind = source.Definition.Kind,
            CrossingBell = selectedSource || Sources.Contains(source.Identifier),
        };
        if (facts.Kind != "Bell" || !(source.Definition is BellDefinition bell))
            return facts;
        var audio = bell.Audio;
        var asset = audio?.Audio;
        facts.AudioNamed = asset != null && !asset.IsEmpty;
        if (audio == null || asset == null || !facts.AudioNamed)
            return facts;
        facts.Audio = asset.ToString();
        try
        {
            facts.AudioResolves = library.TryResolveAssetReference(new AssetLocator(asset, source.Identifier), out _);
        }
        catch
        {
            facts.AudioResolves = false;
        }
        facts.Indexes = (audio.Indexes ?? Array.Empty<float>()).Select(i => (double)i).ToArray();
        facts.Volume = audio.Volume;
        return facts;
    }

    static Task<LoadedAssetReference<AudioClip>> LoadAudio(BellSource source, CancellationToken token)
    {
        var asset = ((BellDefinition)source.Definition).Audio.Audio;
        return Library().LoadAssetAsync<AudioClip>(new AssetLocator(asset, source.Identifier), token);
    }

    internal void ReconfigureNative(GameObject? controllerObject)
    {
        if (controllerObject == null || controllerObject.GetComponent<GradeCrossingController>() == null)
            throw new InvalidOperationException("This bell's crossing controller no longer exists");
        var native = NativeBell(controllerObject);
        var reference = DefaultReference(controllerObject);
        var audio = reference?.Asset;
        if (native == null || audio == null)
            return;
        var selection = Selection(controllerObject);
        if (!ConfigureSelection(selection, native, reference, audio))
            ConfigureDefault(controllerObject, native, audio);
    }

    static LoadedAssetReference<AudioClip>? DefaultReference(GameObject destination) =>
        CrossingAccess.AudioLoadReference(destination.GetComponent<GradeCrossingController>());

    void ConfigureDefault(GameObject destination, IntegerLoopingPlayer native, AudioClip audio, bool silent = false)
    {
        var identifier = Sources[0];
        var source = Find(Library(), identifier)
            ?? throw new InvalidOperationException(
                "The crossing bell definition " + identifier + " is not in the content library"
            );
        Configure(native, audio, Facts(source, destination), silent);
    }

    static void Configure(IntegerLoopingPlayer native, AudioClip audio, BellFacts facts, bool silent = false) =>
        native.Configure(audio, facts.Indexes.Select(i => (float)i).ToArray(), silent ? 0f : (float)facts.Volume);

    bool ConfigureSelection(
        NativeCrossingBellSelection? selection,
        IntegerLoopingPlayer native,
        object? defaultReference,
        AudioClip defaultAudio
    )
    {
        if (selection == null)
            return false;
        var clip = selection.Clip;
        var facts = selection.Facts;
        if (selection.Identifier == CrossingBellChoice.None)
            ConfigureDefault(selection.gameObject, native, defaultAudio, true);
        else if (clip != null && facts != null)
            Configure(native, clip, facts);
        else
            return false;
        selection.ConfiguredPlayer = native;
        selection.ConfiguredDefaultReference = defaultReference;
        return true;
    }

    static NativeCrossingBellSelection? Selection(GameObject destination) =>
        destination
            .GetComponents<NativeCrossingBellSelection>()
            .FirstOrDefault(selection => selection.Identifier != null);

    internal static string Selected(GameObject destination) =>
        IdentifierOf(Selection(destination)) ?? CrossingBellChoice.Default;

    static string? IdentifierOf(NativeCrossingBellSelection? selection) =>
        selection != null ? selection.Identifier : null;

    internal void CheckChoice(GameObject destination, string identifier) =>
        ResolveChoice(destination, identifier, out _);

    BellSource? ResolveChoice(GameObject destination, string identifier, out BellFacts? facts)
    {
        facts = null;
        if (identifier == null || identifier == CrossingBellChoice.Default || identifier == CrossingBellChoice.None)
            return null;
        var library = Library();
        var source = Find(library, identifier) ?? throw CrossingBellChoice.Missing(identifier);
        facts = Facts(source, destination, true, library);
        var problem = BellPattern.Problem(facts);
        if (problem == null && (identifier == Sources[0] || !FromModPack(StoreManager(library), identifier)))
            problem = "you can only choose bell sounds from a mod pack";
        if (problem != null)
            throw new InvalidPatchDefinitionException(
                "Bell definition " + identifier + " is unavailable because " + problem + ". Choose another bell sound."
            );
        return source;
    }

    internal void Select(GameObject destination, string? identifier)
    {
        identifier = identifier ?? CrossingBellChoice.Default;
        var previous = Selection(destination);
        if ((IdentifierOf(previous) ?? CrossingBellChoice.Default) == identifier)
            return;
        var source = ResolveChoice(destination, identifier, out var facts);
        NativeCrossingBellSelection? selection = null;
        if (identifier != CrossingBellChoice.Default)
        {
            var added = destination.AddComponent<NativeCrossingBellSelection>();
            added.Identifier = identifier;
            added.Facts = facts;
            added.Refresh = () => RefreshSelection(added, source);
            selection = added;
        }
        try
        {
            if (selection != null && selection.isActiveAndEnabled && source != null)
                StartLoad(selection, source);
            var native = NativeBell(destination);
            var defaultReference = DefaultReference(destination);
            var defaultAudio = defaultReference?.Asset;
            if (native != null && defaultAudio != null)
            {
                try
                {
                    if (
                        !ConfigureSelection(selection, native, defaultReference, defaultAudio)
                        && previous != null
                        && previous.ConfiguredPlayer == native
                    )
                        ConfigureDefault(destination, native, defaultAudio);
                }
                catch
                {
                    try
                    {
                        if (!ConfigureSelection(previous, native, defaultReference, defaultAudio))
                            ConfigureDefault(destination, native, defaultAudio);
                    }
                    catch (Exception e)
                    {
                        PatcherLog.Warning("The patcher couldn't restore the crossing bell sound.", e);
                    }
                    throw;
                }
            }
        }
        catch
        {
            Retire(selection);
            throw;
        }
        Retire(previous);
    }

    static void Retire(NativeCrossingBellSelection? selection)
    {
        if (selection == null)
            return;
        selection.Release();
        UnityEngine.Object.Destroy(selection);
    }

    static void StartLoad(NativeCrossingBellSelection selection, BellSource source)
    {
        var scheduler = TaskScheduler.FromCurrentSynchronizationContext();
        var cancel = selection.Cancel = new CancellationTokenSource();
        LoadAudio(source, cancel.Token)
            .ContinueWith(
                task => LoadSelection(selection, task),
                CancellationToken.None,
                TaskContinuationOptions.None,
                scheduler
            );
    }

    static void LoadSelection(NativeCrossingBellSelection selection, Task<LoadedAssetReference<AudioClip>> task)
    {
        LoadedAssetReference<AudioClip>? result = null;
        try
        {
            result = task.Status == TaskStatus.RanToCompletion ? task.Result : null;
            if (selection == null || selection.Refresh == null)
            {
                _ = task.Exception;
                return;
            }
            if (task.IsFaulted)
                throw task.Exception.GetBaseException();
            if (result == null)
                throw new InvalidOperationException("the game returned no reference to the bell audio");
            var audio = result.Asset;
            if (audio == null)
                throw new InvalidOperationException("the loaded audio clip is missing");
            var facts = selection.Facts
                ?? throw new InvalidOperationException("the verified details of the bell sound are missing");
            var problem = BellPattern.ClipProblem(audio.samples, audio.frequency, facts.Indexes);
            if (problem != null)
                throw new InvalidOperationException(problem);
            selection.Clip = audio;
            selection.AudioReference = result;
            result = null;
        }
        catch (Exception e)
        {
            if (selection != null && selection.Refresh != null)
                SelectionFailed(selection, e);
        }
        finally
        {
            try
            {
                result?.Dispose();
            }
            catch (Exception e)
            {
                PatcherLog.Debug(() => "The patcher couldn't release the crossing bell audio: " + e);
            }
        }
    }

    void RefreshSelection(NativeCrossingBellSelection selection, BellSource? source)
    {
        try
        {
            if (source != null && selection.Cancel == null)
                StartLoad(selection, source);
            var destination = selection.gameObject;
            var native = NativeBell(destination);
            if (native == null)
                return;
            var defaultReference = DefaultReference(destination);
            if (
                native == selection.ConfiguredPlayer
                && ReferenceEquals(defaultReference, selection.ConfiguredDefaultReference)
            )
                return;
            var defaultAudio = defaultReference?.Asset;
            if (defaultAudio == null)
                return;
            try
            {
                ConfigureSelection(selection, native, defaultReference, defaultAudio);
            }
            catch
            {
                try
                {
                    ConfigureDefault(destination, native, defaultAudio);
                }
                catch (Exception e)
                {
                    PatcherLog.Warning("The patcher couldn't restore the game's crossing bell sound.", e);
                }
                throw;
            }
        }
        catch (Exception e)
        {
            SelectionFailed(selection, e);
        }
    }

    static void SelectionFailed(NativeCrossingBellSelection selection, Exception error)
    {
        var message =
            "The patcher couldn't set the crossing bell sound to "
            + selection.Identifier
            + " at "
            + SceneHierarchy.PathOf(selection.transform)
            + ". "
            + PatcherLog.ReportToModAuthor;
        Retire(selection);
        PatcherLog.Warning(message, error);
    }

    static IntegerLoopingPlayer? NativeBell(GameObject controller) =>
        controller == null ? null : CrossingAccess.BellPlayer(controller.GetComponent<GradeCrossingController>());
}
