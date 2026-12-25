// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Railroader.Modding;
using UnityEngine;

namespace SceneFactsDump;

public sealed class Entry : IModEntryPoint, IWorldLifecycle
{
    GameObject? host;
    Driver? driver;

    public void OnModLoad(IModContext context)
    {
        try
        {
            var file = Path.Combine(context.ModDirectory, "SceneFactsDump.config.json");
            if (!File.Exists(file))
                return;
            var settings = JObject.Parse(File.ReadAllText(file));
            var args = Environment.GetCommandLineArgs();
            var at = Array.FindIndex(args, x => string.Equals(x, "-homedir", StringComparison.OrdinalIgnoreCase));
            if (
                at < 0
                || at + 1 >= args.Length
                || Array.FindLastIndex(args, x => string.Equals(x, "-homedir", StringComparison.OrdinalIgnoreCase))
                    != at
            )
                throw new IOException("An explicit, unique GameTest -homedir is required");
            var home = LocalPath(args[at + 1]);
            var requests = DirectoryPath(settings, "requestDirectory", home);
            var output = DirectoryPath(settings, "outputDirectory", home);
            if (Inside(requests, output) || Inside(output, requests))
                throw new IOException("Request and output directories must be distinct and disjoint");
            host = new GameObject("SceneFactsDump driver");
            UnityEngine.Object.DontDestroyOnLoad(host);
            driver = host.AddComponent<Driver>();
            driver.Configure(requests, output);
        }
        catch (Exception error)
        {
            Driver.Log("Configuration failed: " + error.Message);
        }
    }

    static bool Inside(string path, string root) =>
        string.Equals(path, root, StringComparison.OrdinalIgnoreCase)
        || path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    static string DirectoryPath(JObject settings, string key, string home)
    {
        var path = (string?)settings[key];
        if (path == null || string.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path) || !Directory.Exists(path))
            throw new IOException(key + " must be an existing absolute directory");
        var full = LocalPath(path);
        if (Inside(full, home) || Inside(home, full))
            throw new IOException(key + " must be outside the test home");
        for (var dir = new DirectoryInfo(full); dir != null; dir = dir.Parent)
            if ((dir.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException(key + " traverses a reparse point");
        return full;
    }

    static string LocalPath(string path)
    {
        var root = Path.GetPathRoot(path);
        if (root == null || root.Length != 3 || !char.IsLetter(root[0]) || root[1] != ':')
            throw new IOException("GameTest directories must use ordinary local drive paths");
        return Path.GetFullPath(path).TrimEnd('\\', '/');
    }

    public void OnWorldLoad()
    {
        var current = driver;
        if (current != null)
            current.BeginWorld();
    }

    public void OnWorldUnload()
    {
        var current = driver;
        if (current != null)
            current.EndWorld();
    }

    public void OnModUnload()
    {
        var current = driver;
        if (current != null)
            current.Stop();
        var owner = host;
        if (owner != null)
            UnityEngine.Object.Destroy(owner);
    }
}

public sealed class Driver : MonoBehaviour, IDisposable
{
    const int ReadySeconds = 120;
    readonly HashSet<string> failedResultWrites = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    string? requests,
        output,
        world,
        pending;
    Snapshot? snapshot;
    Task<ObjectIdentity.OfflineIndex>? identityIndex;
    string? gameDataPath;
    float nextPoll,
        stableSince,
        requestSince;
    Vector3 previousPosition;
    Quaternion previousRotation;
    int previousCamera;

    internal static void Log(string message) => Debug.Log("[SceneFactsDump] " + message);

    internal void Configure(string requests, string output)
    {
        this.requests = requests;
        this.output = output;
        gameDataPath = Application.dataPath;
        Log("Waiting for world and requests in " + requests);
    }

    internal void BeginWorld()
    {
        Native.Reset();
        world = Guid.NewGuid().ToString("N");
        nextPoll = 0;
    }

    internal void EndWorld()
    {
        if (world != null && pending != null)
            Fail("World unloaded before the request completed");
        world = null;
    }

    internal void Stop()
    {
        if (pending != null)
            Fail("Helper stopped before the request completed");
    }

    public void Dispose()
    {
        Stop();
        requests = null;
        output = null;
    }

    void OnDestroy() => Dispose();

    void LateUpdate()
    {
        var requestDirectory = requests;
        var outputDirectory = output;
        var dataPath = gameDataPath;
        if (requestDirectory == null || outputDirectory == null || dataPath == null)
            return;
        try
        {
            if (snapshot != null)
            {
                var result = snapshot.Step();
                if (result != null)
                    Complete(result);
                return;
            }

            var now = Time.realtimeSinceStartup;
            if (now < nextPoll)
                return;
            nextPoll = now + 0.25f;
            if (pending == null)
            {
                pending = Directory
                    .EnumerateFiles(requestDirectory, "*.request")
                    .Select(Path.GetFileNameWithoutExtension)
                    .Where(label =>
                        !failedResultWrites.Contains(label)
                        && !File.Exists(ResultFailurePath(requestDirectory, label))
                        && !File.Exists(ResultPath(outputDirectory, label))
                    )
                    .OrderBy(label => label, StringComparer.Ordinal)
                    .FirstOrDefault();
                if (pending == null)
                    return;
                if (!ValidLabel(pending))
                {
                    Fail("Invalid request label");
                    return;
                }
                if (identityIndex == null || identityIndex.IsFaulted || identityIndex.IsCanceled)
                    identityIndex = Task.Run(() => ObjectIdentity.Load(outputDirectory, dataPath));
                requestSince = stableSince = now;
                previousCamera = 0;
            }

            if (now - requestSince >= ReadySeconds)
            {
                Fail("World, offline index or stable camera not ready within 120 seconds");
                return;
            }
            var camera = Camera.main;
            var index = identityIndex;
            if (world == null || camera == null || !Native.WorldReady || index == null || !index.IsCompleted)
            {
                stableSince = now;
                return;
            }

            var position = camera.transform.position;
            var rotation = camera.transform.rotation;
            if (
                camera.GetInstanceID() != previousCamera
                || (position - previousPosition).sqrMagnitude > 0.01f
                || Quaternion.Angle(rotation, previousRotation) > 0.1f
            )
            {
                stableSince = now;
                previousCamera = camera.GetInstanceID();
                previousPosition = position;
                previousRotation = rotation;
                return;
            }

            bool? terrainIdle = Native.TerrainIdle();
            if (now - stableSince < 5f || (terrainIdle == false && now - requestSince < 60f))
                return;
            snapshot = new Snapshot(
                outputDirectory,
                world,
                pending,
                camera,
                terrainIdle,
                gameObject.GetInstanceID(),
                index.GetAwaiter().GetResult()
            );
            Log("Started " + pending);
        }
        catch (Exception error)
        {
            Fail(error.GetBaseException().Message);
        }
    }

    static string ResultPath(string output, string label) => Path.Combine(output, label + ".result.json");

    static string ResultFailurePath(string requests, string label) =>
        Path.Combine(requests, label + ".result-write-failed.json");

    static void Publish(string path, JObject result)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, result.ToString(Formatting.Indented));
            File.Move(temp, path);
        }
        catch
        {
            try
            {
                File.Delete(temp);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            throw;
        }
    }

    void Complete(JObject result)
    {
        var label = pending;
        pending = null;
        var finished = snapshot;
        snapshot = null;
        finished?.Dispose();
        var requestDirectory = requests;
        var outputDirectory = output;
        if (label == null || requestDirectory == null || outputDirectory == null)
            return;
        try
        {
            Publish(ResultPath(outputDirectory, label), result);
        }
        catch (Exception error)
        {
            failedResultWrites.Add(label);
            var reason = error.GetBaseException().Message;
            try
            {
                Publish(
                    ResultFailurePath(requestDirectory, label),
                    new JObject
                    {
                        ["label"] = label,
                        ["status"] = "result-write-failed",
                        ["reason"] = reason,
                        ["captureResult"] = result,
                    }
                );
            }
            catch (Exception markerError)
            {
                reason += ". Could not write the request-side marker: " + markerError.GetBaseException().Message;
                if ((string?)result["status"] == "failure")
                    reason += ". Capture failure: " + (string?)result["reason"];
            }
            Log("RESULT_WRITE_FAILED " + label + ": " + reason.Replace('\r', ' ').Replace('\n', ' '));
            return;
        }
        Log(label + " " + (string?)result["status"]);
    }

    void Fail(string reason)
    {
        var current = snapshot;
        snapshot = null;
        if (current != null)
        {
            try
            {
                current.Abort();
            }
            catch (Exception error)
            {
                reason += ". Cleanup: " + error.GetBaseException().Message;
            }
            current.Dispose();
        }
        if (pending == null)
        {
            Log("Request polling failed: " + reason);
            return;
        }
        Complete(
            new JObject
            {
                ["label"] = pending,
                ["status"] = "failure",
                ["reason"] = reason,
                ["retry"] = "Correct the cause and use a new label.",
            }
        );
    }

    static bool ValidLabel(string label) =>
        label.Length > 0
        && label.Length <= 64
        && label.All(c => c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '-' || c == '_');
}
