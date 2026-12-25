// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Railroader.Modding;
using UnityEngine;

namespace PerformanceProbe;

public sealed class PerformanceEntry : IModEntryPoint, IWorldLifecycle
{
    GameObject? host;
    PerformanceObserver? observer;

    public void OnModLoad(IModContext context)
    {
        ProbeHarmony.InstallResolver(context.ModDirectory);
        var created = new GameObject("GameTest performance probe");
        UnityEngine.Object.DontDestroyOnLoad(created);
        host = created;
        var added = created.AddComponent<PerformanceObserver>();
        observer = added;
        try
        {
            added.Init(context.ModDirectory);
        }
        catch (Exception e)
        {
            added.Disable("configuration: " + e.Message);
        }
    }

    public void OnWorldLoad()
    {
        var current = observer;
        if (current != null)
            current.Loaded();
    }

    public void OnWorldUnload()
    {
        var current = observer;
        if (current != null)
            current.Unloaded();
    }

    public void OnModUnload()
    {
        var current = observer;
        if (current != null)
            current.Unloaded();
        ProbeHarmony.RemoveResolver();
        var created = host;
        if (created != null)
            UnityEngine.Object.Destroy(created);
    }
}

public static class ProbeHarmony
{
    static string? modDirectory;

    public static void InstallResolver(string directory)
    {
        modDirectory = directory;
        AppDomain.CurrentDomain.AssemblyResolve += Resolve;
    }

    public static void RemoveResolver()
    {
        AppDomain.CurrentDomain.AssemblyResolve -= Resolve;
        modDirectory = null;
    }

    static Assembly? Resolve(object sender, ResolveEventArgs e)
    {
        if (new AssemblyName(e.Name).Name != "0Harmony")
            return null;
        var loaded = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "0Harmony");
        if (loaded != null)
            return loaded;
        try
        {
            var mods = modDirectory == null ? null : Directory.GetParent(modDirectory);
            if (mods == null)
                return null;
            var candidates = Directory
                .GetFiles(mods.FullName, "0Harmony.dll", SearchOption.AllDirectories)
                .OrderBy(x => x, StringComparer.Ordinal);
            foreach (var candidate in candidates)
                return Assembly.LoadFrom(candidate);
        }
        catch (Exception) { }
        return null;
    }

    public static string Describe() => typeof(HarmonyLib.Harmony).Assembly.FullName;

    public static object Create(string id) => new HarmonyLib.Harmony(id);

    public static void Patch(object harmony, MethodInfo method, bool iterator)
    {
        var finalizer = iterator
            ? nameof(PerformanceObserver.IteratorFinalizer)
            : nameof(PerformanceObserver.Finalizer);
        ((HarmonyLib.Harmony)harmony).Patch(
            method,
            prefix: new HarmonyLib.HarmonyMethod(typeof(PerformanceObserver), nameof(PerformanceObserver.Prefix)),
            finalizer: new HarmonyLib.HarmonyMethod(typeof(PerformanceObserver), finalizer)
        );
    }

    public static void UnpatchAll(object harmony)
    {
        var h = (HarmonyLib.Harmony)harmony;
        h.UnpatchAll(h.Id);
    }
}
