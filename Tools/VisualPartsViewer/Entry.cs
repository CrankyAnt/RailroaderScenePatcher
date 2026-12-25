// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using Railroader.Modding;
using UnityEngine;

namespace VisualPartsViewer;

public sealed class Entry : IModEntryPoint, IWorldLifecycle
{
    ViewerHost? viewer;

    public void OnModLoad(IModContext context)
    {
        var host = new GameObject("Visual Parts Viewer");
        Object.DontDestroyOnLoad(host);
        viewer = host.AddComponent<ViewerHost>();
    }

    public void OnWorldLoad() => CloseViewer();

    public void OnWorldUnload() => CloseViewer();

    public void OnModUnload()
    {
        var current = viewer;
        if (current == null)
            return;
        current.Close();
        Object.Destroy(current.gameObject);
        viewer = null;
    }

    void CloseViewer()
    {
        var current = viewer;
        if (current != null)
            current.Close();
    }
}
