// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Reflection;
using Core;
using Game.MapEditor;
using HarmonyLib;
using RailroaderScenePatcher.Core.Runtime;
using Track.Data;
using GameManager = UI.Menu.GlobalGameManager;

namespace RailroaderScenePatcher.Railroader;

internal interface IMapEditorEvents
{
    bool AllowSaveClick(Action click);
    void BeforeSave();
    void AfterSave();
    Exception SaveFailed(Exception error);
    bool IsDirty();
    bool BeforeHistory(bool undo);
    void AfterHistory(Exception? error);
    void ObjectRenamed(string from, string to);
    bool AllowLeave(Action leave);
    bool AllowRelaunch(string mapIdentifier);
}

internal static class NativeSaveClick
{
    const string Id = "crankyant.scene-patcher.save-click";
    static HarmonyScope? harmony;
    static Func<object?, MapEditor?>? readMapEditor;
    internal static HookInstall Installation { get; private set; } = HookInstall.NotInstalled;

    internal static void Install()
    {
        if (harmony != null || Installation.HasFailed)
            return;
        try
        {
            harmony = HarmonyHost.Install(Id, patcher =>
            {
                var target = MapEditorAccess.FindSaveClickTarget();
                readMapEditor = target.ReadMapEditor;
                patcher.Patch(target.Method, prefix: new HarmonyMethod(typeof(NativeSaveClick), nameof(BeforeClick)));
            });
            Installation = HookInstall.Installed;
        }
        catch (Exception e)
        {
            readMapEditor = null;
            Installation = HookInstall.Failed(
                "The patcher couldn't add scene patch file checks to the Map Editor Save button. Reason: "
                    + (PatcherLog.Reason(e, useBaseException: true) ?? "").TrimEnd('.')
                    + ". "
                    + PatcherLog.ReportToAuthor
            );
        }
    }

    internal static void Remove()
    {
        harmony?.Dispose();
        harmony = null;
        readMapEditor = null;
        Installation = Installation.Removed();
    }

    static bool BeforeClick(object __instance, MethodBase __originalMethod)
    {
        var events = MapEditorEditingHooks.Attached;
        if (events == null || !MapEditorEditingHooks.IsAttachedTo(readMapEditor?.Invoke(__instance)))
            return true;
        return events.AllowSaveClick(() => __originalMethod.Invoke(__instance, Array.Empty<object>()));
    }
}

internal static class MapEditorEditingHooks
{
    const string Id = "crankyant.scene-patcher";
    static HarmonyScope? harmony;
    static IMapEditorEvents? attached;
    static object? attachedMapEditor,
        attachedManager;
    static bool leaving,
        holdChrome;
    static MapEditorWindow? heldChrome;
    internal static HookInstall Installation { get; private set; } = HookInstall.NotInstalled;

    internal static bool HoldChrome
    {
        set
        {
            holdChrome = value;
            var held = heldChrome;
            if (value)
                return;
            heldChrome = null;
            if (held != null)
                held.RefreshChrome();
        }
    }

    internal static IMapEditorEvents? Attached => attached;

    internal static void Install()
    {
        if (harmony != null || Installation.HasFailed)
            return;
        try
        {
            harmony = HarmonyHost.Install(Id, patcher =>
            {
                var targets = MapEditorAccess.EditingHookTargets();
                patcher.Patch(
                    targets.Save,
                    prefix: Method(nameof(BeforeSave)),
                    postfix: Method(nameof(AfterSave)),
                    finalizer: Method(nameof(SaveFinalizer))
                );
                patcher.Patch(targets.IsDirty, postfix: Method(nameof(AfterIsDirty)));
                patcher.Patch(
                    targets.Undo,
                    prefix: Method(nameof(BeforeUndo)),
                    finalizer: Method(nameof(HistoryFinalizer))
                );
                patcher.Patch(
                    targets.Redo,
                    prefix: Method(nameof(BeforeRedo)),
                    finalizer: Method(nameof(HistoryFinalizer))
                );
                patcher.Patch(targets.Chrome, prefix: Method(nameof(BeforeRefreshChrome)));
                patcher.Patch(targets.ConfirmExit, prefix: Method(nameof(BeforeExitEditor)));
                var leave = MapEditorAccess.LeaveHookTargets();
                patcher.Patch(leave.PauseQuit, prefix: Method(nameof(BeforeDeliberateLeave)));
                patcher.Patch(leave.JoinPrompt, prefix: Method(nameof(BeforeDeliberateLeave)));
                patcher.Patch(leave.EditorExit, prefix: Method(nameof(BeforeExitEditor)));
                patcher.Patch(leave.LoadSave, prefix: Method(nameof(BeforeLoadSave)));
            });
            Installation = HookInstall.Installed;
        }
        catch (Exception e)
        {
            Installation = HookInstall.Failed(
                "The patcher couldn't connect scene patch file saves to Map Editor saves, Undo, and Redo: "
                    + PatcherLog.Reason(e, useBaseException: true)
            );
        }
    }

    internal static void Remove()
    {
        attached = null;
        attachedMapEditor = null;
        attachedManager = null;
        leaving = false;
        holdChrome = false;
        heldChrome = null;
        harmony?.Dispose();
        harmony = null;
        Installation = Installation.Removed();
    }

    internal static void Attach(MapEditor mapEditor, UndoManager manager, IMapEditorEvents events)
    {
        attached = events;
        attachedMapEditor = mapEditor;
        attachedManager = manager;
    }

    internal static void Detach(IMapEditorEvents events)
    {
        if (!IsAttached(events))
            return;
        attached = null;
        attachedMapEditor = null;
        attachedManager = null;
    }

    internal static bool IsAttached(IMapEditorEvents events) => ReferenceEquals(attached, events);

    internal static bool IsAttachedTo(object? mapEditor) =>
        attached != null && ReferenceEquals(attachedMapEditor, mapEditor);

    static HarmonyMethod Method(string name) => new HarmonyMethod(typeof(MapEditorEditingHooks), name);

    static IMapEditorEvents? For(object mapEditor) => IsAttachedTo(mapEditor) ? attached : null;

    static IMapEditorEvents? ForManager(object manager) =>
        attached != null && ReferenceEquals(attachedManager, manager) ? attached : null;

    static void BeforeSave(object __instance) => For(__instance)?.BeforeSave();

    static void AfterSave(object __instance) => For(__instance)?.AfterSave();

    static Exception? SaveFinalizer(object __instance, Exception? __exception)
    {
        var events = For(__instance);
        return __exception == null || events == null ? __exception : events.SaveFailed(__exception);
    }

    static void AfterIsDirty(object __instance, ref bool __result)
    {
        var events = For(__instance);
        if (events != null)
            __result = events.IsDirty();
    }

    static bool BeforeUndo(object __instance, out bool __state) => BeforeHistory(__instance, true, out __state);

    static bool BeforeRedo(object __instance, out bool __state) => BeforeHistory(__instance, false, out __state);

    static bool BeforeHistory(object manager, bool undo, out bool started)
    {
        var events = ForManager(manager);
        started = events != null;
        if (events == null || events.BeforeHistory(undo))
            return true;
        started = false;
        return false;
    }

    static Exception? HistoryFinalizer(object __instance, Exception? __exception, bool __state)
    {
        if (__state)
            ForManager(__instance)?.AfterHistory(__exception);
        return __exception;
    }

    static bool BeforeRefreshChrome(MapEditorWindow __instance)
    {
        if (!holdChrome)
            return true;
        heldChrome = __instance;
        return false;
    }

    static bool BeforeExitEditor() => AllowLeave(MapEditorAccess.ExitEditor);

    static bool BeforeDeliberateLeave(object __instance, object[] __args, MethodBase __originalMethod)
    {
        var args = (object[])__args.Clone();
        return AllowLeave(() => __originalMethod.Invoke(__instance, args));
    }

    static bool BeforeLoadSave(
        GameManager __instance,
        string railroadPath,
        string saveSlug,
        ref GameManager.LoadSaveRefusal __result
    )
    {
        if (
            AllowLeave(() =>
            {
                var refusal = __instance.TryLoadSave(railroadPath, saveSlug);
                if (refusal != GameManager.LoadSaveRefusal.None)
                    PatcherLog.Warning(
                        "Railroader refused to load the requested save after you confirmed leaving the Map Editor ("
                            + refusal
                            + "). The refusal came from the game. Scene Patcher didn't fail."
                    );
            })
        )
            return true;
        __result = GameManager.LoadSaveRefusal.Busy;
        return false;
    }

    static bool AllowLeave(Action leave)
    {
        var events = attached;
        return leaving
            || events == null
            || events.AllowLeave(() =>
            {
                leaving = true;
                try
                {
                    leave();
                }
                finally
                {
                    leaving = false;
                }
            });
    }
}

internal static class ObjectRenameHook
{
    const string Id = "crankyant.scene-patcher.object-rename";
    static HarmonyScope? harmony;
    internal static HookInstall Installation { get; private set; } = HookInstall.NotInstalled;

    internal static void Install()
    {
        if (harmony != null || Installation.HasFailed)
            return;
        try
        {
            harmony = HarmonyHost.Install(Id, patcher =>
                patcher.Patch(
                    MapEditorAccess.RenameObjectMethod(),
                    prefix: new HarmonyMethod(typeof(ObjectRenameHook), nameof(BeforeRename)),
                    postfix: new HarmonyMethod(typeof(ObjectRenameHook), nameof(AfterRename))
                )
            );
            Installation = HookInstall.Installed;
        }
        catch (Exception e)
        {
            Installation = HookInstall.Failed(
                "The patcher couldn't connect milestone links to renames in the Map Editor: "
                    + PatcherLog.Reason(e, useBaseException: true)
            );
        }
    }

    internal static void Remove()
    {
        harmony?.Dispose();
        harmony = null;
        Installation = Installation.Removed();
    }

    static void BeforeRename(ObjectsEditor __instance, MapObjectDTO dto, out string? __state) =>
        __state = __instance.TryGetKey(dto, out var name) ? name : null;

    static void AfterRename(string newKey, string? __state)
    {
        if (__state != null)
            MapEditorEditingHooks.Attached?.ObjectRenamed(__state, newKey);
    }
}

internal static class MapEditorReloadHook
{
    const string Id = "crankyant.scene-patcher.reload";
    static HarmonyScope? harmony;
    static bool allowed;
    internal static HookInstall Installation { get; private set; } = HookInstall.NotInstalled;

    internal static void Install()
    {
        if (harmony != null || Installation.HasFailed)
            return;
        try
        {
            harmony = HarmonyHost.Install(Id, patcher =>
            {
                var relaunch = MapEditorAccess.RelaunchEditorMethod();
                patcher.Patch(relaunch, prefix: new HarmonyMethod(typeof(MapEditorReloadHook), nameof(BeforeRelaunch)));
            });
            Installation = HookInstall.Installed;
        }
        catch (Exception e)
        {
            Installation = HookInstall.Failed(
                "The patcher couldn't prepare to reload the Map Editor: " + PatcherLog.Reason(e, useBaseException: true)
            );
        }
    }

    internal static void Remove()
    {
        harmony?.Dispose();
        harmony = null;
        allowed = false;
        Installation = Installation.Removed();
    }

    internal static void RunAllowed(Action relaunch)
    {
        allowed = true;
        try
        {
            relaunch();
        }
        finally
        {
            allowed = false;
        }
    }

    static bool BeforeRelaunch(string mapIdentifier)
    {
        if (allowed)
            return true;
        var events = MapEditorEditingHooks.Attached;
        return events == null || events.AllowRelaunch(mapIdentifier);
    }
}
