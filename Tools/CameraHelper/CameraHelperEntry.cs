// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using Railroader.Modding;
using UnityEngine;

namespace CameraHelper;

public sealed class CameraHelperEntry : IModEntryPoint, IWorldLifecycle
{
    GameObject? host;
    CameraHelperBehaviour? behaviour;

    public void OnModLoad(IModContext context)
    {
        var created = new GameObject("GameTest camera helper");
        host = created;
        UnityEngine.Object.DontDestroyOnLoad(created);
        var added = created.AddComponent<CameraHelperBehaviour>();
        behaviour = added;
        added.Init(context.ModDirectory);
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
            current.Unloaded();
    }

    public void OnModUnload()
    {
        var current = host;
        if (current != null)
            UnityEngine.Object.Destroy(current);
    }
}
