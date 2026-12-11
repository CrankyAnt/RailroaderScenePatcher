// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Newtonsoft.Json.Linq;
using Railroader.Modding;
using UnityEngine;

namespace AudioCapture;

public sealed class AudioCaptureEntry : IModEntryPoint, IWorldLifecycle {
    AudioCaptureBehaviour? behaviour;

    public void OnModLoad(IModContext context) {
        var host = new GameObject("GameTest audio capture");
        UnityEngine.Object.DontDestroyOnLoad(host);
        var added = host.AddComponent<AudioCaptureBehaviour>();
        behaviour = added;
        added.Configure(context.ModDirectory);
    }

    public void OnWorldLoad() { var current = behaviour; if (current != null) current.WorldLoaded = true; }
    public void OnWorldUnload() { var current = behaviour; if (current != null) current.WorldUnloaded(); }
    public void OnModUnload() {
        var current = behaviour;
        if (current == null) return;
        current.WorldUnloaded();
        UnityEngine.Object.Destroy(current.gameObject);
        behaviour = null;
    }
}

public sealed class AudioListenerTap : MonoBehaviour {
    WaveCapture? capture;

    internal void Attach(WaveCapture? value) => Volatile.Write(ref capture, value);
    void OnAudioFilterRead(float[] data, int channels) => Volatile.Read(ref capture)?.Enqueue(data, channels);
}

public sealed class AudioCaptureBehaviour : MonoBehaviour, IDisposable {
    const string Tag = "[GameTest AudioCapture] ";
    const string Prefix = "AudioCapture-";
    const string RequestSuffix = ".request.json";
    static readonly Regex LabelPattern = new Regex(@"\A[A-Za-z0-9][A-Za-z0-9_-]{0,63}\z");
    string? requestDirectory, evidenceDirectory;
    AudioListener? listener;
    AudioListenerTap? tap;
    WaveCapture? capture;
    JObject? lastResult;
    string? lastError;
    float nextPoll, lastAudioTime;
    int rate;
    internal bool WorldLoaded { get; set; }

    internal void Configure(string modDirectory) {
        try {
            var config = JObject.Parse(File.ReadAllText(Path.Combine(modDirectory, "AudioCapture.config.json")));
            evidenceDirectory = ReadDirectory(config, "evidenceDirectory");
            requestDirectory = ReadDirectory(config, "requestDirectory");
            AudioSettings.OnAudioConfigurationChanged += AudioConfigurationChanged;
            Debug.Log(Tag + "configured; requests in " + requestDirectory);
        } catch (Exception e) {
            Debug.LogError(Tag + "configuration failed: " + e.Message);
        }
    }

    static string ReadDirectory(JObject config, string key) {
        string? path = (string?)config[key];
        if (path == null || !Path.IsPathRooted(path) || !Directory.Exists(path))
            throw new DirectoryNotFoundException("Missing " + key + ": " + path);
        return Path.GetFullPath(path);
    }

    void Update() {
        float now = Time.unscaledTime;
        var active = capture;
        if (active != null) {
            try {
                var heard = listener;
                if (heard == null || !heard.isActiveAndEnabled || AudioSettings.outputSampleRate != rate)
                    throw new InvalidOperationException("The audio listener or output rate changed during capture.");
                long framesBefore = active.Frames;
                active.Drain();
                if (active.Frames != framesBefore) lastAudioTime = now;
                if (active.AtLimit) Finish(active);
                else if (now - lastAudioTime >= 5)
                    throw new InvalidOperationException("Unity delivered no audio samples for five seconds.");
            } catch (Exception e) {
                Fail(e);
            }
        }
        var requestRoot = requestDirectory;
        var evidenceRoot = evidenceDirectory;
        if (requestRoot == null || evidenceRoot == null || now < nextPoll) return;
        nextPoll = now + 0.2f;
        try {
            var requests = new DirectoryInfo(requestRoot).EnumerateFiles(Prefix + "*" + RequestSuffix);
            foreach (var request in requests.OrderBy(file => file.LastWriteTimeUtc).ThenBy(file => file.Name))
                Process(request, requestRoot, evidenceRoot);
        } catch (Exception e) {
            Debug.LogError(Tag + "request polling failed: " + e.Message);
        }
    }

    void Process(FileInfo request, string requestRoot, string evidenceRoot) {
        string id = request.Name.Substring(Prefix.Length, request.Name.Length - Prefix.Length - RequestSuffix.Length);
        if (!Guid.TryParseExact(id, "N", out var guid) || id != guid.ToString("N")) return;
        string resultPath = Path.Combine(requestRoot, Prefix + id + ".result.json");
        if (File.Exists(resultPath)) return;
        JObject result;
        try {
            var body = JObject.Parse(File.ReadAllText(request.FullName));
            if ((int?)body["schemaVersion"] != 1 || (string?)body["id"] != id)
                throw new InvalidDataException("Request schema or ID does not match.");
            var issued = (DateTimeOffset?)body["issuedUtc"];
            var age = DateTimeOffset.UtcNow - issued;
            if (age == null || age.Value.TotalSeconds > 120 || age.Value.TotalSeconds < -10)
                throw new InvalidDataException("Request timestamp is missing or outside the permitted time window.");
            switch ((string?)body["action"]) {
                case "start": result = StartCapture(body, id, evidenceRoot); break;
                case "stop": result = StopCapture(); break;
                default: throw new InvalidDataException("Expected action start or stop.");
            }
            result["status"] = "ok";
        } catch (Exception e) {
            result = new JObject { ["status"] = "error", ["error"] = e.Message };
        }
        result["id"] = id;
        result["schemaVersion"] = 1;
        var temporary = resultPath + ".tmp";
        File.WriteAllText(temporary, result.ToString());
        File.Move(temporary, resultPath);
    }

    JObject StartCapture(JObject body, string id, string evidenceRoot) {
        if (!WorldLoaded) throw new InvalidOperationException("Load a world before recording.");
        if (capture != null) throw new InvalidOperationException("A capture is already recording.");
        string? label = (string?)body["label"];
        if (label == null || !LabelPattern.IsMatch(label))
            throw new InvalidDataException("Use 1–64 ASCII letters, digits, underscores or hyphens, starting with a letter or digit.");
        double seconds = (double?)body["seconds"] ?? 3600;
        if (double.IsNaN(seconds) || seconds < 0.1 || seconds > 3600)
            throw new InvalidDataException("Seconds must be between 0.1 and 3600.");
        var listeners = FindObjectsByType<AudioListener>(FindObjectsSortMode.None)
            .Where(candidate => candidate.isActiveAndEnabled).ToArray();
        if (listeners.Length != 1)
            throw new InvalidOperationException("Expected one active AudioListener, found " + listeners.Length);

        string path = Path.Combine(evidenceRoot, label + "-" + id + ".wav");
        rate = AudioSettings.outputSampleRate;
        var started = new WaveCapture(path, rate, seconds);
        capture = started;
        try {
            var chosen = listeners[0];
            listener = chosen;
            var added = chosen.gameObject.AddComponent<AudioListenerTap>();
            tap = added;
            added.Attach(started);
        } catch (Exception e) {
            Fail(e);
            throw;
        }
        lastResult = null;
        lastError = null;
        lastAudioTime = Time.unscaledTime;
        Debug.Log(Tag + "recording " + path + " at Unity output rate " + rate);
        return new JObject { ["state"] = "recording", ["wav"] = path };
    }

    JObject StopCapture() {
        var active = capture;
        if (active != null) {
            try { Finish(active); }
            catch (Exception e) { Fail(e); }
        }
        var result = lastResult;
        if (result == null) throw new InvalidOperationException(lastError ?? "No capture has been started.");
        return (JObject)result.DeepClone();
    }

    void Detach() {
        var current = tap;
        if (current != null) {
            current.Attach(null);
            Destroy(current);
        }
        tap = null;
        listener = null;
    }

    void Finish(WaveCapture active) {
        Detach();
        active.Finish();
        long frames = active.Frames;
        double seconds = frames / (double)WaveCapture.OutputRate;
        lastResult = new JObject {
            ["state"] = "stopped", ["wav"] = active.Path,
            ["frames"] = frames, ["seconds"] = seconds
        };
        capture = null;
        Debug.Log(Tag + "saved " + active.Path + " (" +
            seconds.ToString("0.000", CultureInfo.InvariantCulture) + " s)");
    }

    void Fail(Exception error) {
        Detach();
        lastResult = null;
        lastError = error.Message;
        try { capture?.Dispose(); }
        catch (Exception e) { Debug.LogError(Tag + "could not remove incomplete capture: " + e.Message); }
        capture = null;
        Debug.LogError(Tag + lastError);
    }

    void AudioConfigurationChanged(bool deviceWasChanged) {
        if (capture != null) Fail(new InvalidOperationException("Unity's audio configuration changed during capture."));
    }

    internal void WorldUnloaded() {
        WorldLoaded = false;
        var active = capture;
        if (active == null) return;
        try { Finish(active); }
        catch (Exception e) { Fail(e); }
    }

    void OnDestroy() => Dispose();

    public void Dispose() {
        AudioSettings.OnAudioConfigurationChanged -= AudioConfigurationChanged;
        WorldUnloaded();
    }
}
