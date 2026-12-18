// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;

namespace RailroaderScenePatcher.Core.Runtime;

public sealed class ModSettings {
    public const string FileName = "settings.json";
    readonly ISettingsStore store;
    readonly SettingsSession session;
    readonly JObject initial;

    public ModSettings(ISettingsStore store, SettingsSession session) {
        this.store = store ?? throw new ArgumentNullException(nameof(store));
        this.session = session ?? throw new ArgumentNullException(nameof(session));
        try { initial = Read(); }
        catch (Exception e) {
            initial = new JObject();
            Warn(FileName, "The patcher couldn't read " + FileName + ". Debug logging is off. Generated IDs start with "
                + IdPrefix.Default + IdPrefix.Separator + ". " + PatcherLog.ReportToAuthor, e);
        }
    }

    JObject Read() => store.Read() is string text ? JObject.Parse(text) : new JObject();

    internal JToken? InitialValue(string key) => session.Unsaved.TryGetValue(key, out var unsaved) ? unsaved : initial[key];
    internal bool SaveFailed(string key) => session.Unsaved.ContainsKey(key);
    internal void Warn(string key, string message, Exception? error = null) {
        if (session.Warned.Add(key)) PatcherLog.Warning(message, error);
    }

    internal void Save(string key, JToken? value) {
        try {
            var settings = Read();
            if (value == null) settings.Remove(key); else settings[key] = value;
            store.Write(settings.ToString(Formatting.Indented));
        } catch {
            session.Unsaved[key] = value;
            throw;
        }
        session.Unsaved.Remove(key);
    }
}

/// <summary>
/// What the settings file of one game session could not hold: values whose save failed, and the warnings already logged.
/// It outlives each mod load, so keep one instance for the whole game session.
/// </summary>
public sealed class SettingsSession {
    internal readonly Dictionary<string, JToken?> Unsaved = new(StringComparer.Ordinal);
    internal readonly HashSet<string> Warned = new(StringComparer.Ordinal);
}

public interface ISettingsStore {
    /// <summary>Returns the settings file text, or null while the file does not exist.</summary>
    string? Read();
    void Write(string text);
}
