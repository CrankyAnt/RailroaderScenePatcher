// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using Railroader.Modding;
using UnityEngine;

namespace TerrainHeightReadout;

public sealed class HeightReadoutEntry : IModEntryPoint
{
    GameObject? host;

    public void OnModLoad(IModContext context)
    {
        var created = new GameObject("Terrain height readout");
        host = created;
        UnityEngine.Object.DontDestroyOnLoad(created);
        created.AddComponent<HeightReadout>();
    }

    public void OnModUnload()
    {
        var current = host;
        if (current != null)
            UnityEngine.Object.Destroy(current);
    }
}
