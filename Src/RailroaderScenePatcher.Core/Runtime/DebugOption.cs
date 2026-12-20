// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;

namespace RailroaderScenePatcher.Core.Runtime;

public sealed class DebugOption
{
    public const string Key = "debugLogging";
    const string Name = "Debug logging";
    readonly ModSettings settings;

    public DebugOption(ModSettings settings, bool available)
    {
        this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
        Available = available;
        stored = settings.ReadSwitch(Key, Name, absent: false);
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
        settings.SaveSwitch(Key, Name, on);
    }

    void Apply()
    {
        PatcherLog.DebugEnabled = On;
    }
}
