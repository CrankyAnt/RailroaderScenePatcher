// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using Railroader.Modding;
using UnityEngine;

namespace AudioCapture;

public sealed class AudioCaptureEntry : IModEntryPoint, IWorldLifecycle
{
    AudioCaptureBehaviour? behaviour;

    public void OnModLoad(IModContext context)
    {
        var host = new GameObject("GameTest audio capture");
        UnityEngine.Object.DontDestroyOnLoad(host);
        var added = host.AddComponent<AudioCaptureBehaviour>();
        behaviour = added;
        added.Configure(context.ModDirectory);
    }

    public void OnWorldLoad()
    {
        var current = behaviour;
        if (current != null)
            current.WorldLoaded = true;
    }

    public void OnWorldUnload()
    {
        var current = behaviour;
        if (current != null)
            current.WorldUnloaded();
    }

    public void OnModUnload()
    {
        var current = behaviour;
        if (current == null)
            return;
        current.WorldUnloaded();
        UnityEngine.Object.Destroy(current.gameObject);
        behaviour = null;
    }
}
