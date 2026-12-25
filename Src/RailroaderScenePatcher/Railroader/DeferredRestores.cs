// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Game;
using Game.Mow;
using Game.State;
using HarmonyLib;
using RailroaderScenePatcher.Core.Runtime;
using UnityEngine;

namespace RailroaderScenePatcher.Railroader;

internal static class DeferredRestores
{
    const string Id = "crankyant.scene-patcher.deferred-restore";
    static HarmonyScope? harmony;
    static MethodInfo? enable;
    static Func<Component, RestoreTargets, bool>? defers;
    static Func<Transform, string> pathOf = transform => transform.name;
    static readonly List<GameBehaviour> skipped = new List<GameBehaviour>();
    static RestoreTargets? targets;
    static object? targetsNotifier,
        targetsGraph;
    internal static HookInstall Installation { get; private set; } = HookInstall.NotInstalled;
    internal static bool Pending => skipped.Count > 0;
    internal static bool Complete => MapEditorAccess.IsRestoreComplete(RestoreNotifier.Shared);

    internal static void Install(
        Func<Component, RestoreTargets, bool> defersConstruction,
        Func<Transform, string> scenePath
    )
    {
        defers = defersConstruction;
        pathOf = scenePath;
        try
        {
            MapEditorAccess.RequireRestoreMembers();
            harmony = HarmonyHost.Install(Id, patcher =>
            {
                var type = typeof(TrackConstructionScenery);
                enable = type.GetMethod(
                    "OnEnableWithProperties",
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly,
                    null,
                    Type.EmptyTypes,
                    null
                );
                if (
                    enable == null
                    || enable.ReturnType != typeof(void)
                    || !typeof(GameBehaviour).IsAssignableFrom(type)
                )
                    throw new MissingMethodException(type.FullName + ".OnEnableWithProperties");
                patcher.Patch(enable, prefix: new HarmonyMethod(typeof(DeferredRestores), nameof(Before)));
            });
            Installation = HookInstall.Installed;
        }
        catch (Exception e)
        {
            harmony = null;
            Installation = HookInstall.Failed(
                "The patcher couldn't prepare to delay the game's object restoration: "
                    + PatcherLog.Reason(e, useBaseException: true)
            );
        }
    }

    internal static void Remove()
    {
        HandBack();
        harmony?.Dispose();
        harmony = null;
        Installation = Installation.Removed();
    }

    static bool Before(GameBehaviour __instance)
    {
        try
        {
            if (__instance == null)
                return true;
            var notifier = RestoreNotifier.Shared;
            if (!MapEditorAccess.IsRestoreInProgress(notifier))
                return true;
            if (skipped.Any(s => ReferenceEquals(s, __instance)))
                return false;
            if (defers == null || !defers(__instance, Targets(notifier)))
                return true;
            DeferredRestoreRelay.Arm();
            skipped.Add(__instance);
            return false;
        }
        catch
        {
            return true;
        }
    }

    static RestoreTargets Targets(RestoreNotifier notifier)
    {
        var graph = Track.Graph.Shared;
        if (targets != null && ReferenceEquals(targetsNotifier, notifier) && ReferenceEquals(targetsGraph, graph))
            return targets;
        targetsNotifier = notifier;
        targetsGraph = graph;
        try
        {
            targets = RestoreTargets.Read(
                ModScenePatchFiles.Discover(),
                ModScenePatchFiles.MapIds(),
                ModScenePatchFiles.MapPatchIds()
            );
        }
        catch
        {
            targets = RestoreTargets.Empty;
        }
        return targets;
    }

    internal static void HandBack()
    {
        try
        {
            var notifier = RestoreNotifier.Shared;
            if (MapEditorAccess.IsRestoreInProgress(notifier))
                return;
            var calls = skipped.ToArray();
            skipped.Clear();
            targets = null;
            targetsNotifier = null;
            targetsGraph = null;
            if (notifier == null || enable == null)
                return;
            foreach (var call in calls)
            {
                try
                {
                    if (call == null || !call.isActiveAndEnabled)
                        continue;
                    var action = (Action)Delegate.CreateDelegate(typeof(Action), call, enable);
                    notifier.RegisterForRestore(MapEditorAccess.EnablePriorityOf(call), call, action);
                }
                catch (Exception e)
                {
                    PatcherLog.Warning(
                        Name(call)
                            + " may not match its saved state because the patcher couldn't let the game finish restoring it. "
                            + PatcherLog.ReportToAuthor,
                        e
                    );
                }
            }
        }
        catch (Exception e)
        {
            skipped.Clear();
            PatcherLog.Warning(
                "Some scene objects may not match their saved state because the patcher couldn't let the game finish restoring them. "
                    + PatcherLog.ReportToAuthor,
                e
            );
        }
    }

    static string Name(Component instance) =>
        instance != null ? pathOf(instance.transform) + " (" + instance.GetType().Name + ")" : "A scene object";
}

internal sealed class DeferredRestoreRelay : MonoBehaviour
{
    static DeferredRestoreRelay? armed;
    int frame;

    internal static void Arm()
    {
        if (armed != null)
            return;
        var host = new GameObject("CrankyAnt Scene Patcher deferred restore");
        host.hideFlags = HideFlags.HideAndDontSave;
        DontDestroyOnLoad(host);
        armed = host.AddComponent<DeferredRestoreRelay>();
        armed.frame = Time.frameCount;
    }

    void Update()
    {
        if (Time.frameCount <= frame)
            return;
        try
        {
            if (DeferredRestores.Pending && !DeferredRestores.Complete)
                return;
            DeferredRestores.HandBack();
        }
        catch { }
        if (armed == this)
            armed = null;
        Destroy(gameObject);
    }

    void OnDestroy()
    {
        if (armed == this)
            armed = null;
    }
}
