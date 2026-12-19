// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using Newtonsoft.Json.Linq;

namespace RailroaderScenePatcher.Core.Runtime;

public sealed class DebugOption
{
    public const string Key = "debugLogging";
    readonly ModSettings settings;

    public DebugOption(ModSettings settings, bool available)
    {
        this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
        Available = available;
        var value = settings.InitialValue(Key);
        if (value?.Type == JTokenType.Boolean)
            stored = (bool)value;
        else if (value != null)
            settings.Warn(
                Key,
                "The patcher couldn't read "
                    + Key
                    + " in "
                    + ModSettings.FileName
                    + " because the value isn't true or false. Debug logging is off. "
                    + PatcherLog.ReportToAuthor
            );
        Apply();
    }

    public bool SaveFailed => settings.SaveFailed(Key);
    public bool Available { get; }
    bool stored;
    public bool On => Available && stored;

    public void Set(bool on)
    {
        if (!Available)
            return;
        stored = on;
        Apply();
        try
        {
            settings.Save(Key, on);
        }
        catch (Exception e)
        {
            PatcherLog.Error(
                "The patcher couldn't save "
                    + ModSettings.FileName
                    + ". Debug logging is "
                    + (on ? "on" : "off")
                    + " for this session only. "
                    + PatcherLog.ReportToAuthor,
                e
            );
        }
    }

    void Apply()
    {
        PatcherLog.DebugEnabled = On;
    }
}
