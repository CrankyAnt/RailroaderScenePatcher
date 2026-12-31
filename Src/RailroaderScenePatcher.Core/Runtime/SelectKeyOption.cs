// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using Newtonsoft.Json.Linq;

namespace RailroaderScenePatcher.Core.Runtime;

public sealed class SelectKeyOption
{
    public const string Key = "selectInWorldKey",
        Default = "<Keyboard>/leftAlt";
    readonly ModSettings settings;

    public SelectKeyOption(ModSettings settings, Func<string, bool> isKey)
    {
        this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
        if (isKey == null)
            throw new ArgumentNullException(nameof(isKey));
        if (settings.InitialValue(Key) is not { } value)
            return;
        if (value is JValue { Value: string { Length: > 0 } stored } && isKey(stored))
            Path = stored;
        else
            settings.Warn(
                Key,
                "The patcher couldn't read "
                    + Key
                    + " in "
                    + ModSettings.FileName
                    + " because the value isn't a known key. The key for Select in world is left Alt. "
                    + PatcherLog.ReportToAuthor
            );
    }

    public string Path { get; private set; } = Default;
    public bool SaveFailed => settings.SaveFailed(Key);

    public void Set(string path)
    {
        if (path == Path && !SaveFailed)
            return;
        Path = path;
        try
        {
            settings.Save(Key, path == Default ? null : new JValue(path));
        }
        catch (Exception e)
        {
            PatcherLog.Error(
                "The patcher couldn't save "
                    + ModSettings.FileName
                    + ". The new key for Select in world works for this session only. "
                    + PatcherLog.ReportToAuthor,
                e
            );
        }
    }
}
