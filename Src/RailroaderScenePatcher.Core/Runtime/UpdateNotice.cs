// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;

namespace RailroaderScenePatcher.Core.Runtime;

public sealed class UpdateNotice
{
    const string Key = "checkForUpdates",
        AnnouncedKey = "announcedVersion",
        Name = "Check for updates";
    readonly ModSettings settings;
    readonly int installed;

    public UpdateNotice(ModSettings settings, string installedVersion)
    {
        this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
        installed = DependencyMetadata.Number(installedVersion);
        On = settings.ReadSwitch(Key, Name, absent: true);
    }

    public bool On { get; private set; }
    public bool SaveFailed => settings.SaveFailed(Key);

    public void Set(bool on)
    {
        On = on;
        settings.SaveSwitch(Key, Name, on);
    }

    public string? NewVersion(string latestRelease)
    {
        JObject release;
        try
        {
            release = JObject.Parse(latestRelease);
        }
        catch (JsonException)
        {
            return null;
        }
        if (release["tag_name"] is not JValue { Value: string tag })
            return null;
        var version = tag.StartsWith("v", StringComparison.Ordinal) ? tag.Substring(1) : tag;
        return
            DependencyMetadata.TryNumber(version, out var number)
            && number > installed
            && (
                settings.InitialValue(AnnouncedKey) is not JValue { Value: string announced }
                || !DependencyMetadata.TryNumber(announced, out var last)
                || number > last
            )
            ? version
            : null;
    }

    public void MarkAnnounced(string version)
    {
        try
        {
            settings.Save(AnnouncedKey, version);
        }
        catch (Exception e)
        {
            PatcherLog.Warning(
                "The patcher couldn't save "
                    + ModSettings.FileName
                    + ". The message about version "
                    + version
                    + " appears again the next time the game starts. "
                    + PatcherLog.ReportToAuthor,
                e
            );
        }
    }
}
