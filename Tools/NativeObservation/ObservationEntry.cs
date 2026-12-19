// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using Newtonsoft.Json.Linq;
using Railroader.Modding;
using UnityEngine;

namespace NativeObservation;

public sealed class ObservationEntry : IModEntryPoint, IWorldLifecycle
{
    GameObject? host;
    Observation? probe;

    public void OnModLoad(IModContext context)
    {
        var created = new GameObject("Native observation");
        host = created;
        UnityEngine.Object.DontDestroyOnLoad(created);
        var added = created.AddComponent<Observation>();
        probe = added;
        added.Init(context.ModDirectory);
    }

    public void OnWorldLoad()
    {
        var current = probe;
        if (current != null)
            current.WorldLoad();
    }

    public void OnWorldUnload()
    {
        var current = probe;
        if (current != null)
            current.WorldUnload();
    }

    public void OnModUnload()
    {
        var created = host;
        if (created != null)
            UnityEngine.Object.Destroy(created);
    }
}

public static class TraceLoad
{
    public static bool Unassigned(JObject? trace) =>
        trace != null && string.IsNullOrEmpty((string?)trace["sourceLoadId"]);

    public static void Assign(JObject trace, string? loadId)
    {
        if (!Unassigned(trace) || string.IsNullOrEmpty(loadId))
            return;
        trace["sourceLoadId"] = loadId;
        trace["sourceLifecycle"] = "active-world";
        trace["assignedAtWorldLoad"] = true;
    }

    public static string Event(JObject? trace, string? loadId) =>
        (string?)trace?["sourceLoadId"] == loadId ? "attempt-trace" : "unassigned-attempt-trace";
}
