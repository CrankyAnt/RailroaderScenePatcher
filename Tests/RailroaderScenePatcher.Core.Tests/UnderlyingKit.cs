// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

sealed class LayeredMap
{
    internal const string Edited = "b/edited",
        Underlying = "a/underlying",
        Overriding = "a/overriding",
        Patcher = "crankyant/scene-patcher >=0.5.0";

    internal readonly PatchEngine Engine;
    internal readonly PatchRuntime Runtime;
    internal readonly TestDiagnostics Diagnostics = new TestDiagnostics();
    internal readonly List<string> Warnings = new List<string>();
    internal readonly Store Store = new Store();
    readonly string? underlying,
        overriding;
    internal NativeMapEditor MapEditor { get; private set; }
    internal PatchEditingSession Session { get; private set; }
    internal IReadOnlyList<LoadedScenePatchFile> Loaded { get; private set; }

    internal LayeredMap(
        SceneTargetHandler scene,
        string? underlying,
        string? edited = null,
        IEnumerable<LoadedMod>? others = null,
        Action<PatchRuntime>? beforeLoad = null,
        string? overriding = null,
        IEditorTools? editorTools = null
    )
    {
        this.underlying = underlying;
        this.overriding = overriding;
        Store.Patch = edited;
        Store.Info = Info("Edited map", "rr/game >=0.6.3", Patcher);
        Engine = new PatchEngine(scene)
        {
            AdditionalMarkerClaimSources = () => Selected().Concat(others ?? Enumerable.Empty<LoadedMod>()),
            EditorTools =
                editorTools == null
                    ? null
                    : new EditorToolsEdits(editorTools, (_, message) => Warnings.Add(message.Shown)),
        };
        Runtime = new PatchRuntime(Engine, Diagnostics, "0.6.0", "game");
        beforeLoad?.Invoke(Runtime);
        (Loaded, MapEditor, Session) = Load();
    }

    internal IReadOnlyList<LoadedMod> Selected()
    {
        var mods = new List<LoadedMod>();
        if (underlying != null)
            mods.Add(Supplying(Underlying, underlying));
        if (overriding != null)
            mods.Add(Supplying(Overriding, overriding, "Overriding map"));
        if (Store.Patch != null)
            mods.Add(LoadedMod.Read(Edited, Info("Edited map"), Store.Patch, editTarget: true));
        return mods;
    }

    (IReadOnlyList<LoadedScenePatchFile>, NativeMapEditor, PatchEditingSession) Load()
    {
        var loaded = Runtime.ApplyLoaded(Selected(), null);
        var mapEditor = new ActionMapEditor();
        var session = new PatchEditingSession(Engine, mapEditor, Store, scenePatchFileKey: Edited);
        mapEditor.Session = session;
        return (loaded, mapEditor, session);
    }

    internal void Repeat()
    {
        Engine.Reenter();
        (Loaded, MapEditor, Session) = Load();
    }

    internal static LoadedMod Supplying(string identifier, string json, string name = "Base map") =>
        LoadedMod.Read(identifier, Info(name, Patcher), json, underlying: true);

    internal static string Info(string name, params string[] required) =>
        new JObject
        {
            ["name"] = name,
            ["version"] = "1.0.0",
            ["author"] = "Base author",
            ["website"] = "https://example.com/base",
            ["dependencies"] = new JObject { ["required"] = new JArray(required.Cast<object>().ToArray()) },
        }.ToString();

    internal static string TargetJson(TargetIdentity target)
    {
        var json = new JObject
        {
            ["scene"] = target.Scene,
            ["path"] = target.Path,
            ["component"] = target.Component,
        };
        if (target.Structure != null)
            json["structure"] = target.Structure;
        if (target.PadMarkerId != null)
            json["padMarkerId"] = target.PadMarkerId;
        if (target.MarkerId != null)
            json["markerId"] = target.MarkerId;
        return json.ToString(Newtonsoft.Json.Formatting.None);
    }

    internal JObject Entries => (JObject)NotNull(JObject.Parse(Session.ScenePatchFileText ?? Doc())["modifications"]);

    internal JObject? Entry(TargetIdentity target) =>
        Entries
            .Properties()
            .Select(p => (JObject)p.Value)
            .SingleOrDefault(item => (string?)item["target"]?["path"] == target.Path);
}
