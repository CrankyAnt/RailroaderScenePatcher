// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using AssetPack.Runtime;
using Game;
using Game.Diagnostics;
using Game.MapEditor;
using Game.Mow;
using Game.Progression;
using Game.Save;
using Game.Scripting.Interactive;
using Game.State;
using Model;
using Model.Database;
using Network;
using Newtonsoft.Json.Linq;
using Track;
using UI.CarEditor;
using UI.Common;
using UI.Diagnostics;
using UI.Menu;
using UnityEngine;

namespace GamePilot;

// Opens, makes, saves and loads; the clock and the game's Log.
static class Railroad
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    static bool Busy =>
        ProgressScope.HasActiveScopes || (ProgressScreen.Shared != null && ProgressScreen.Shared.IsVisible);

    static bool WorldReady =>
        !Busy
        && StateManager.Shared != null
        && StateManager.Shared.IsSessionReady
        && Graph.Shared != null
        && TrackConditionController.Shared != null
        && MapFeatureManager.Shared != null
        && MapObjectManager.Shared != null
        && (StateManager.IsSandbox || (Progression.Shared != null && Progression.Shared.Milestones != null));

    // The main menu has a StateManager too, so that alone doesn't tell.
    internal static bool WorldOpen =>
        StateManager.Shared != null
        && TrainController.Shared != null
        && Graph.Shared != null
        && TrackConditionController.Shared != null;

    static MainMenu? ReadyMenu()
    {
        var menu = UnityEngine.Object.FindFirstObjectByType<MainMenu>();
        return menu == null || !menu.isActiveAndEnabled || menu.OnMainMenuAction == null || Busy ? null : menu;
    }

    // The menu holds the game manager; a scene search does not find it.
    static GlobalGameManager? GameManager()
    {
        var field = typeof(MenuManager).GetField("gameManager", Private)
            ?? throw new MissingFieldException("MenuManager.gameManager");
        return Resources
            .FindObjectsOfTypeAll<MenuManager>()
            .Select(m => field.GetValue(m) as GlobalGameManager)
            .FirstOrDefault(g => g != null);
    }

    // Yields until the condition has held for the given time.
    static IEnumerable<JObject?> Until(Func<bool> condition, string failure, float seconds = 120f, float steady = 0f)
    {
        var deadline = Time.realtimeSinceStartup + seconds;
        var since = -1f;
        while (true)
        {
            if (!condition())
                since = -1f;
            else if (since < 0f)
                since = Time.realtimeSinceStartup;
            if (since >= 0f && Time.realtimeSinceStartup - since >= steady)
                yield break;
            if (Time.realtimeSinceStartup > deadline)
                throw new TimeoutException(failure);
            yield return null;
        }
    }

    static IEnumerable<JObject?> UntilWorldIsReady(MapFeatureManager? old) =>
        Until(
            () => WorldReady && (old == null || !ReferenceEquals(old, MapFeatureManager.Shared)),
            "the world was not ready in time",
            240f,
            6f
        );

    // Main menu Editor, Load Mod and Edit Map, through the same calls as the buttons.
    internal static IEnumerator<JObject?> OpenEditor(JObject q)
    {
        string pack = Request.Text(q, "pack"),
            map = Request.Text(q, "map");
        if (WorldOpen)
            throw new InvalidOperationException("a world is open; the editor opens from the main menu only");
        var started = Time.realtimeSinceStartup;
        foreach (var wait in Until(() => ReadyMenu() != null, "the main menu is not ready"))
            yield return wait;
        var menu = ReadyMenu().OrThrow("the main menu closed");
        menu.OnMainMenuAction(MainMenu.MainMenuAction.Editor);
        foreach (
            var wait in Until(
                () =>
                    DefinitionEditorModeController.IsEditing
                    && StateManager.Shared != null
                    && EditorMenuWindow.Shared != null
                    && !Busy,
                "the Editor did not open",
                steady: 1f
            )
        )
            yield return wait;
        if (!AssetPackManager.Shared.TryGetLoadedStore(pack, out AssetPackRuntimeStore store))
        {
            var reloading = typeof(EditorMenuWindow).GetField("_reloading", Private)
                ?? throw new MissingFieldException("EditorMenuWindow._reloading");
            Call(EditorMenuWindow.Shared, "ReloadPacks", pack);
            foreach (
                var wait in Until(
                    () =>
                        EditorMenuWindow.Shared != null && !Busy && !(bool)reloading.GetValue(EditorMenuWindow.Shared),
                    "Load Mod did not finish",
                    steady: 1f
                )
            )
                yield return wait;
            if (!AssetPackManager.Shared.TryGetLoadedStore(pack, out store))
                throw new InvalidOperationException($"Load Mod finished without loading {pack}; see the message log");
        }
        var item = store.Container().Objects.FirstOrDefault(i => i.Identifier == map)
            ?? throw new InvalidOperationException($"{pack} has no map {map}");
        Call(EditorMenuWindow.Shared, "EditMap", store, item);
        foreach (
            var wait in Until(
                () =>
                {
                    var editor = UnityEngine.Object.FindFirstObjectByType<MapEditorController>();
                    return editor != null && editor.isActiveAndEnabled && !Busy;
                },
                "the Map Editor did not open",
                steady: 2f
            )
        )
            yield return wait;
        yield return Request.Line($"Map Editor open on {map} after {Time.realtimeSinceStartup - started:0} s");
    }

    static void Call(object target, string method, params object[] arguments) =>
        (
            target.GetType().GetMethod(method, Private)
            ?? throw new MissingMethodException(target.GetType().FullName, method)
        ).Invoke(target, arguments);

    internal static IEnumerator<JObject?> New(JObject q)
    {
        var name = (string?)q["target"] ?? "Game Test";
        var map = (string?)q["map"] ?? "rr/bushnell-whittier";
        var sandbox = Request.On(q, "sandbox");
        if (WorldOpen)
            throw new InvalidOperationException("a world is open; a new railroad starts from the main menu only");
        foreach (var wait in Until(() => ReadyMenu() != null && GameManager() != null, "the main menu is not ready"))
            yield return wait;
        var path = new SaveStore(SaveStore.DefaultSavesRoot).CreateSave(name);
        var setup = new NewGameSetup(
            name,
            "GT",
            sandbox ? GameMode.Sandbox : GameMode.Company,
            map,
            "ewh",
            "ewh-steam",
            AssetPackManager.Shared.GetLoadedModConfig()
        );
        var manager = GameManager().OrThrow("the main menu closed");
        manager.Launch(
            GlobalGameManager.GameSceneMode.Standard,
            new GameSetup(path, setup),
            default(StartSingleplayerSetup)
        );
        foreach (var wait in UntilWorldIsReady(null))
            yield return wait;
        CloseTutorial();
        yield return Request.Line(
            $"new {(sandbox ? "Sandbox" : "Company")} railroad '{name}' on {map}: {Path.GetFileName(path)}"
        );
    }

    // As the player's click on its close button, so that it stays closed in a save.
    static void CloseTutorial()
    {
        var book = InteractiveBookWindow.Shared;
        if (book == null || !book.IsShown)
            return;
        book.OnPlayerClosed?.Invoke();
        var window = typeof(InteractiveBookWindow).GetField("_window", Private)?.GetValue(book) as UI.Windows.Window;
        window.OrThrow("InteractiveBookWindow._window is missing").CloseWindow();
    }

    internal static JObject Save(JObject q)
    {
        var name = SaveName(q);
        return StateManager.Save(name)
            ? Request.Line("saved " + name)
            : throw new InvalidOperationException("the game did not save; see the log");
    }

    // From the main menu or a running game.
    internal static IEnumerator<JObject?> Load(JObject q)
    {
        var name = SaveName(q);
        var store = new SaveStore(SaveStore.DefaultSavesRoot);
        var railroad = (string?)q["railroad"];
        if (string.IsNullOrEmpty(railroad))
        {
            var files = Directory.Exists(store.SavesRoot)
                ? Directory.GetFiles(store.SavesRoot, "*.railroad")
                : Array.Empty<string>();
            if (files.Length != 1)
                throw new InvalidOperationException(
                    $"{files.Length} railroads in the test home; give railroad: {string.Join(", ", files.Select(Path.GetFileNameWithoutExtension))}"
                );
            railroad = Path.GetFileNameWithoutExtension(files[0]);
        }
        if (!store.TryFindSave(railroad, name, out var path, out var slug, out var error))
            throw new InvalidOperationException(error);
        var old = MapFeatureManager.Shared;
        // A running game loads through its StateManager; at the main menu only the menu knows the game manager.
        foreach (
            var wait in Until(
                () =>
                {
                    if (Busy)
                        return false;
                    if (StateManager.Shared != null)
                        return StateManager.Shared.TryLoadSave(path, slug) == GlobalGameManager.LoadSaveRefusal.None;
                    var manager = GameManager();
                    return manager != null && manager.TryLoadSave(path, slug) == GlobalGameManager.LoadSaveRefusal.None;
                },
                "the game refused to load the save"
            )
        )
            yield return wait;
        foreach (var wait in UntilWorldIsReady(old))
            yield return wait;
        yield return Request.Line($"loaded {name} of {railroad}");
    }

    static string SaveName(JObject q)
    {
        var name = Request.Text(q, "target");
        return Regex.IsMatch(name, "\\A[a-z0-9][a-z0-9-]*\\z")
            ? name
            : throw new InvalidDataException("save name: lowercase letters, digits and hyphens");
    }

    // The time of day of the current day, as the host's SetTime does.
    internal static JObject SetTime(JObject q)
    {
        StateManager.AssertIsHost();
        StateManager.SetTime(TimeWeather.Now.WithHours((float)Request.Number(q, "hours")));
        return Request.Line($"time {TimeWeather.TimeOfDayString}");
    }

    // The game's own wait, which also runs the work crews.
    internal static JObject PassTime(JObject q)
    {
        StateManager.AssertIsHost();
        if (StateManager.Shared.IsWaiting)
            throw new InvalidOperationException("already waiting");
        var hours = (float)Request.Number(q, "hours");
        StateManager.ApplyLocal(new Game.Messages.WaitTime { Hours = hours });
        return Request.Line($"waiting {hours} h");
    }

    internal static JObject ClearLog(JObject q)
    {
        MessageCollector.Shared?.RemoveAll();
        LogWindow().close();
        return Request.Line("log cleared and closed");
    }

    // The game's Log window; null while the game has not made it.
    internal static (bool shown, Action close) LogWindow()
    {
        var log = Resources.FindObjectsOfTypeAll<MessageLogWindow>().FirstOrDefault(w => w.gameObject.scene.IsValid());
        if (log == null)
            return (false, () => { });
        PropertyInfo? property = null;
        for (var type = log.GetType(); type != null && property == null; type = type.BaseType)
            property = type.GetProperty("Window", Private | BindingFlags.DeclaredOnly);
        var window = (property?.GetValue(log) as UI.Windows.Window).OrThrow("MessageLogWindow.Window is missing");
        return (window.IsShown, () => window.CloseWindow());
    }
}
