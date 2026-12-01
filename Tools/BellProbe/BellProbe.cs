// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Railroader.Modding;
using UnityEngine;

public sealed class BellProbeEntry : IModEntryPoint {
    GameObject host;
    public void OnModLoad(IModContext context) {
        host = new GameObject("Crossing bells Dutch native probe");
        UnityEngine.Object.DontDestroyOnLoad(host);
        host.AddComponent<BellProbe>().Initialize(context.ModDirectory);
    }
    public void OnModUnload() { if (host != null) UnityEngine.Object.Destroy(host); }
}

public sealed class BellProbe : MonoBehaviour {
    const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    string identifier = "kitcheck/bell-crossing-dutch-steenwijk";
    string contentPack = "kitcheck/native-bell";
    string output;
    bool started;
    bool libraryReported;
    int waitFrames;

    public void Initialize(string modDirectory) {
        output = Path.Combine(modDirectory, "probe.jsonl");
        var identifierPath = Path.Combine(modDirectory, "ProbeIdentifier.txt");
        var packPath = Path.Combine(modDirectory, "ProbeContentPack.txt");
        if (File.Exists(identifierPath)) identifier = File.ReadAllText(identifierPath).Trim();
        if (File.Exists(packPath)) contentPack = File.ReadAllText(packPath).Trim();
        Write("probe-loaded", new { identifier, contentPack, unity = Application.unityVersion, game = Application.version, modDirectory });
    }

    void Update() {
        if (started) return;
        var managerType = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("Model.Database.AssetPackManager", false)).FirstOrDefault(t => t != null);
        var library = managerType?.GetProperty("Shared", Flags)?.GetValue(null, null);
        if (library == null) return;
        var bellType = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("Model.Definition.Data.BellDefinition", false)).FirstOrDefault(t => t != null);
        var providerType = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("Model.Database.IDefinitionProvider", false)).FirstOrDefault(t => t != null);
        var available = (System.Collections.IDictionary)managerType.GetProperty("AvailablePacks", Flags).GetValue(library, null);
        var ordered = (System.Collections.ICollection)managerType.GetProperty("OrderedPacks", Flags).GetValue(library, null);
        if (!libraryReported) {
            libraryReported = true;
            Write("library-ready", new { availablePackCount = available?.Count ?? -1, targetPackDiscovered = available != null && available.Contains(contentPack), loadedPackCount = ordered?.Count ?? -1 });
        }
        if (available == null || !available.Contains(contentPack)) { WaitForDefinition(available, ordered); return; }
        var tryGet = providerType.GetMethods(Flags).Single(m => m.Name == "TryGetDefinitionInfo" && m.IsGenericMethodDefinition).MakeGenericMethod(bellType);
        var args = new object[] { identifier, null };
        if (!(bool)tryGet.Invoke(library, args)) { WaitForDefinition(available, ordered); return; }
        started = true;
        StartCoroutine(Inspect(library));
    }

    void WaitForDefinition(System.Collections.IDictionary available, System.Collections.ICollection ordered) {
        if (++waitFrames == 3600)
            Write("definition-unavailable", new { identifier, contentPackDiscovered = available != null && available.Contains(contentPack), loadedPackCount = ordered?.Count ?? -1 });
    }

    System.Collections.IEnumerator Inspect(object library) {
        var assemblies = AppDomain.CurrentDomain.GetAssemblies();
        var bellType = assemblies.Select(a => a.GetType("Model.Definition.Data.BellDefinition", false)).First(t => t != null);
        var providerExt = assemblies.Select(a => a.GetType("Model.Database.DefinitionProviderExtensions", false)).First(t => t != null);
        var definitionMethod = providerExt.GetMethods(Flags).Single(m => m.Name == "DefinitionForIdentifier" && m.IsGenericMethodDefinition).MakeGenericMethod(bellType);
        var definitionArgs = new object[] { library, identifier, null };
        object definition;
        try {
            definition = definitionMethod.Invoke(null, definitionArgs);
        } catch (Exception e) {
            Write("definition-error", new { error = e.GetBaseException().ToString() });
            yield break;
        }
        var audioDef = bellType.GetProperty("Audio").GetValue(definition, null);
        var reference = audioDef.GetType().GetProperty("Audio").GetValue(audioDef, null);
        var indexes = (float[])audioDef.GetType().GetProperty("Indexes").GetValue(audioDef, null);
        var volume = (float)audioDef.GetType().GetProperty("Volume").GetValue(audioDef, null);
        Write("definition-resolved", new { identifier, kind = bellType.GetProperty("Kind").GetValue(definition, null), indexes, volume, metadata = definitionArgs[2]?.ToString() });

        var locatorType = assemblies.Select(a => a.GetType("Model.Database.AssetLocator", false)).First(t => t != null);
        var locator = Activator.CreateInstance(locatorType, new[] { reference, (object)identifier });
        var libraryInterface = assemblies.Select(a => a.GetType("Model.Database.IContentLibrary", false)).First(t => t != null);
        var resolve = libraryInterface.GetMethod("TryResolveAssetReference");
        var resolveArgs = new[] { locator, null };
        var resolved = (bool)resolve.Invoke(library, resolveArgs);
        Write("asset-resolved", new { locator = locator.ToString(), resolved, assetPackReference = resolveArgs[1]?.ToString() });
        var extension = assemblies.Select(a => a.GetType("Model.Database.PrefabStoreExtensions", false)).First(t => t != null);
        var audioClipType = assemblies.Select(a => a.GetType("UnityEngine.AudioClip", false)).First(t => t != null);
        var load = extension.GetMethods(Flags).Single(m => m.Name == "LoadAssetAsync" && m.IsGenericMethodDefinition && m.GetParameters().Length == 3).MakeGenericMethod(audioClipType);
        Task task;
        try {
            task = (Task)load.Invoke(null, new[] { library, locator, CancellationToken.None });
        } catch (Exception e) {
            Write("audio-load-error", new { error = e.GetBaseException().ToString() });
            yield break;
        }
        while (!task.IsCompleted) yield return null;
        if (task.IsFaulted) {
            Write("audio-load-error", new { error = task.Exception.GetBaseException().ToString() });
            yield break;
        }
        var referenceObject = task.GetType().GetProperty("Result").GetValue(task, null);
        var clip = referenceObject.GetType().GetProperty("Asset").GetValue(referenceObject, null);
        if (clip == null) { Write("audio-null", new { }); yield break; }
        try {
            var clipType = clip.GetType();
            var samples = (int)clipType.GetProperty("samples").GetValue(clip, null);
            var channels = (int)clipType.GetProperty("channels").GetValue(clip, null);
            var frequency = (int)clipType.GetProperty("frequency").GetValue(clip, null);
            var length = (float)clipType.GetProperty("length").GetValue(clip, null);
            var counts = indexes.Select(t => (int)(t * frequency)).Prepend(0).Append(samples).ToArray();
            var partSamples = counts.Skip(1).Zip(counts, (end, start) => end - start).ToArray();
            var data = new float[samples * channels];
            var read = (bool)clipType.GetMethod("GetData", new[] { typeof(float[]), typeof(int) }).Invoke(clip, new object[] { data, 0 });
            var audioUtilities = assemblies.Select(a => a.GetType("Helpers.AudioUtilities", false)).First(t => t != null);
            var splitMethod = audioUtilities.GetMethods(Flags).Single(m => m.Name == "Split" && m.GetParameters().Length == 3);
            var splitClips = (Array)splitMethod.Invoke(null, new object[] { clip, indexes, 20 });
            var actualPartSamples = splitClips.Cast<object>().Select(c => (int)c.GetType().GetProperty("samples").GetValue(c, null)).ToArray();
            Write("audio-loaded", new { clip = clipType.GetProperty("name").GetValue(clip, null), samples, channels, frequency, length, getData = read, nonZeroSamples = data.Count(x => x != 0f), indexes, sampleBoundaries = counts, partSamples, actualPartSamples, validSplit = partSamples.All(x => x > 0) && actualPartSamples.All(x => x > 0), volume });
            foreach (var splitClip in splitClips) UnityEngine.Object.Destroy((UnityEngine.Object)splitClip);
        } catch (Exception e) {
            Write("audio-read-error", new { error = e.GetBaseException().ToString() });
        }
        if (referenceObject is IDisposable disposable) disposable.Dispose();
        Write("probe-complete", new { });
    }

    void Write(string kind, object data) {
        var json = NewtonsoftJson(data);
        File.AppendAllText(output, "{\"event\":\"" + kind + "\",\"utc\":\"" + DateTime.UtcNow.ToString("O") + "\",\"data\":" + json + "}" + Environment.NewLine);
        Debug.Log("Crossing bells probe: " + kind + " (" + output + ")");
    }

    static string NewtonsoftJson(object data) {
        var json = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("Newtonsoft.Json.JsonConvert", false)).First(t => t != null);
        return (string)json.GetMethod("SerializeObject", new[] { typeof(object) }).Invoke(null, new[] { data });
    }
}
