// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RailroaderScenePatcher.Core.Runtime;
using UI;
using UI.Builder;
using UI.Common;
using UI.InputRebind;
using UI.PreferencesWindow;
using UI.Windows;
using UnityEngine;
using UnityEngine.InputSystem;

namespace RailroaderScenePatcher.Railroader;

internal static class SelectInWorldKey
{
    internal const string ActionName = "Select in world (hold)";
    const string HookId = "CrankyAnt.ScenePatcher.SelectInWorldKey",
        EditorGroup = "Editor";
    static readonly bool hasControl = MemberCheck.Method<UIPanelBuilder>(
        "AddInputBindingControl",
        typeof(void),
        typeof(InputAction),
        typeof(bool),
        typeof(Action)
    );
    static readonly bool hasOverlay = MemberCheck.Field<UIPanelBuilder>("_rebindOverlay", typeof(GameObject));
    static SelectKeyOption? option;
    static InputActionAsset? asset;
    static InputAction? action;
    static HarmonyScope? hooks;
    static (string title, InputAction[] actions)[]? extended;
    static bool rowFailed;

    internal static bool Held => action?.IsPressed() == true;
    internal static bool SaveFailed => option?.SaveFailed == true;

    internal static void Install(ModSettings settings)
    {
        try
        {
            CreateAction(settings);
        }
        catch (Exception e)
        {
            Remove();
            PatcherLog.Warning(
                "The patcher couldn't set up the key for Select in world. "
                    + "You can still use the Select in world button.",
                ReportTo.PatcherAuthor,
                e
            );
            return;
        }
        try
        {
            InstallRow();
        }
        catch (Exception e)
        {
            RowUnavailable(e);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void CreateAction(ModSettings settings)
    {
        option = new SelectKeyOption(settings, IsKey);
        asset = ScriptableObject.CreateInstance<InputActionAsset>();
        asset.name = "CrankyAnt Scene Patcher keys";
        asset.hideFlags = HideFlags.HideAndDontSave;
        action = asset
            .AddActionMap("Scene Patcher")
            .AddAction(ActionName, InputActionType.Button, SelectKeyOption.Default, expectedControlLayout: "Button");
        if (option.Path != SelectKeyOption.Default)
            action.ApplyBindingOverride(0, option.Path);
        action.Enable();
    }

    static bool IsKey(string path)
    {
        try
        {
            return InputControlPath.TryGetControlLayout(path) is { } layout
                && InputSystem.IsFirstLayoutBasedOnSecond(layout, "Button");
        }
        catch
        {
            return false;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void InstallRow()
    {
        MemberCheck.Require(hasControl, typeof(UIPanelBuilder), "AddInputBindingControl");
        MemberCheck.Require(
            MemberCheck.Property<GameInput>("RebindableActions", typeof((string, InputAction[])[])),
            typeof(GameInput),
            "RebindableActions"
        );
        MemberCheck.Require(
            MemberCheck.Property<RebindActionUI>("Action", typeof(InputAction))
                && MemberCheck.Field<RebindActionUI>("OnSave", typeof(Action)),
            typeof(RebindActionUI),
            "Action or OnSave"
        );
        hooks = HarmonyHost.Install(HookId, patcher =>
        {
            patcher.Patch(
                HarmonyHost.Method(typeof(RebindActionUI), "Save"),
                prefix: new HarmonyMethod(typeof(SelectInWorldKey), nameof(KeepOutOfGameBindings))
            );
            patcher.Patch(
                HarmonyHost.Method(typeof(BindingsWindow), "BuildContent", typeof(UIPanelBuilder)),
                prefix: new HarmonyMethod(typeof(SelectInWorldKey), nameof(BeforeBindings))
            );
        });
    }

    static void RowUnavailable(Exception e)
    {
        if (rowFailed)
            return;
        rowFailed = true;
        PatcherLog.Warning(
            "The patcher couldn't add the key for Select in world to the game's Bindings window. "
                + "The key still works, and you can change it in Preferences > Mods.",
            ReportTo.PatcherAuthor,
            e
        );
    }

    static bool KeepOutOfGameBindings(RebindActionUI __instance)
    {
        if (action == null || !ReferenceEquals(__instance.Action, action))
            return true;
        Store();
        __instance.OnSave?.Invoke();
        return false;
    }

    static void Store()
    {
        if (action != null)
            option?.Set(action.bindings[0].effectivePath);
    }

    static void BeforeBindings()
    {
        try
        {
            AddRow();
        }
        catch (Exception e)
        {
            RowUnavailable(e);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void AddRow()
    {
        var input = GameInput.Shared;
        if (action == null || input == null || ReferenceEquals(input.RebindableActions, extended))
            return;
        var groups = input.RebindableActions;
        var editor = Array.FindIndex(groups, group => group.title == EditorGroup);
        if (editor < 0)
            throw new InvalidOperationException("The Bindings window has no " + EditorGroup + " group");
        if (!groups[editor].actions.Contains(action))
            groups[editor].actions = groups[editor].actions.Append(action).ToArray();
        extended = groups;
    }

    static void RemoveRow()
    {
        for (var i = 0; i < extended?.Length; i++)
            if (extended[i].actions.Contains(action))
                extended[i].actions = extended[i].actions.Where(listed => listed != action).ToArray();
        extended = null;
    }

    internal static void AddControl(UIPanelBuilder builder, Action changed)
    {
        if (action == null)
            return;
        if (hasControl && (hooks != null || GameInputReady()) && OverlayReady())
            DrawControl(builder, action, changed);
        else
            builder.AddLabel(ActionName + ": " + action.GetBindingDisplayString(0));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool GameInputReady() => GameInput.Shared != null;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool OverlayReady() => WindowManager.Shared != null || hasOverlay && PlaceOverlayInMainMenu();

    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool PlaceOverlayInMainMenu()
    {
        if (UIPanelBuilder._rebindOverlay != null)
            return true;
        var menu = UnityEngine.Object.FindAnyObjectByType<NavigationController>();
        var canvas = menu == null ? null : menu.GetComponentInParent<Canvas>();
        if (canvas == null)
            return false;
        var overlay = UnityEngine.Object.Instantiate(
            UIBuilderAssets.Shared.rebindOverlay,
            canvas.rootCanvas.transform,
            worldPositionStays: false
        );
        overlay.SetActive(false);
        UIPanelBuilder._rebindOverlay = overlay;
        return true;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void DrawControl(UIPanelBuilder builder, InputAction own, Action changed) =>
        builder.AddInputBindingControl(own, Conflicts(own), () =>
        {
            if (hooks == null)
                Store();
            changed();
        });

    static bool Conflicts(InputAction own)
    {
        try
        {
            return ReadConflicts(own);
        }
        catch (Exception e)
        {
            PatcherLog.Debug(
                "The patcher couldn't compare the key for Select in world with the game's bindings: "
                    + PatcherLog.Reason(e, useBaseException: true)
            );
            return false;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool ReadConflicts(InputAction own)
    {
        var input = GameInput.Shared;
        return input != null
            && input
                .RebindableActions.SelectMany(group => group.actions)
                .Any(other =>
                    other != own
                    && other.bindings.Count > 0
                    && KeysOf(other) == KeysOf(own)
                    && input.CanConflictWith(own, other)
                );
    }

    static string KeysOf(InputAction source)
    {
        var bindings = source.bindings;
        var keys = new List<string>();
        for (var i = 0; i < bindings.Count; i = BindingChord.GroupEnd(bindings, i))
            keys.Add(BindingChord.Signature(bindings, i));
        return String.Join(" ", keys);
    }

    internal static void Remove()
    {
        try
        {
            hooks?.Dispose();
        }
        catch { }
        hooks = null;
        RemoveRow();
        action = null;
        option = null;
        rowFailed = false;
        if (asset != null)
            UnityEngine.Object.Destroy(asset);
        asset = null;
    }
}
