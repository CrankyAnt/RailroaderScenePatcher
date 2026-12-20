// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;

namespace RailroaderScenePatcher.Core.Runtime;

public sealed class ModSettings
{
    public const string FileName = "settings.json";
    readonly ISettingsStore store;
    readonly SettingsSession session;
    readonly JObject initial;
    readonly bool unreadable;

    public ModSettings(ISettingsStore store, SettingsSession session)
    {
        this.store = store ?? throw new ArgumentNullException(nameof(store));
        this.session = session ?? throw new ArgumentNullException(nameof(session));
        try
        {
            initial = Read();
        }
        catch (Exception e)
        {
            initial = new JObject();
            unreadable = true;
            Warn(FileName, "The patcher couldn't read " + FileName + ". " + PatcherLog.ReportToAuthor, e);
        }
    }

    JObject Read() => store.Read() is string text ? JObject.Parse(text) : new JObject();

    internal JToken? InitialValue(string key) =>
        session.Unsaved.TryGetValue(key, out var unsaved) ? unsaved : initial[key];

    internal bool SaveFailed(string key) => session.Unsaved.ContainsKey(key);

    internal bool ReadSwitch(string key, string name, bool absent)
    {
        var value = InitialValue(key);
        if (value == null)
            return absent && !unreadable;
        if (value.Type == JTokenType.Boolean)
            return (bool)value;
        Warn(
            key,
            "The patcher couldn't read "
                + key
                + " in "
                + FileName
                + " because the value isn't true or false. "
                + name
                + " is off. "
                + PatcherLog.ReportToAuthor
        );
        return false;
    }

    internal void SaveSwitch(string key, string name, bool on)
    {
        try
        {
            Save(key, on);
        }
        catch (Exception e)
        {
            PatcherLog.Error(
                "The patcher couldn't save "
                    + FileName
                    + ". "
                    + name
                    + " is "
                    + (on ? "on" : "off")
                    + " for this session only. "
                    + PatcherLog.ReportToAuthor,
                e
            );
        }
    }

    internal void Warn(string key, string message, Exception? error = null)
    {
        if (session.Warned.Add(key))
            PatcherLog.Warning(message, error);
    }

    internal void Save(string key, JToken? value)
    {
        try
        {
            var settings = Read();
            if (value == null)
                settings.Remove(key);
            else
                settings[key] = value;
            store.Write(settings.ToString(Formatting.Indented));
        }
        catch
        {
            session.Unsaved[key] = value;
            throw;
        }
        session.Unsaved.Remove(key);
    }
}

public sealed class SettingsSession
{
    internal readonly Dictionary<string, JToken?> Unsaved = new(StringComparer.Ordinal);
    internal readonly HashSet<string> Warned = new(StringComparer.Ordinal);
}

public interface ISettingsStore
{
    string? Read();
    void Write(string text);
}
