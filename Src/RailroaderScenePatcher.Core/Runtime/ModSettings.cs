// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT

using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;

namespace RailroaderScenePatcher.Core.Runtime;

public sealed class ModSettings {
    public const string FileName = "settings.json";
    readonly ISettingsStore store;
    readonly JObject initial;

    public ModSettings(ISettingsStore store) {
        this.store = store ?? throw new ArgumentNullException(nameof(store));
        try { initial = Read(); }
        catch (Exception e) {
            initial = new JObject();
            PatcherLog.Warning("The patcher couldn't read " + FileName + ". Debug logging is off. Generated IDs start with " + IdPrefix.Default + IdPrefix.Separator + ". " + PatcherLog.ReportToAuthor, e);
        }
    }

    JObject Read() => store.Read() is string text ? JObject.Parse(text) : new JObject();
    internal JToken? InitialValue(string key) => initial[key];

    internal void Save(string key, JToken? value) {
        var settings = Read();
        if (value == null) settings.Remove(key); else settings[key] = value;
        store.Write(settings.ToString(Formatting.Indented));
    }
}

public interface ISettingsStore {
    /// <summary>Returns the settings file text, or null while the file does not exist.</summary>
    string? Read();
    void Write(string text);
}
