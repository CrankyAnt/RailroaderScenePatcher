// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Railroader;
using TMPro;
using UI.Builder;
using UnityEngine;

namespace RailroaderScenePatcher.Session;

internal static class PreferencesModsTab
{
    const string Slot = "ashenmare.preferences-mods.v1";
    const string TabId = "ashenmare.mods";
    static Action<UIPanelBuilder>? section;
    static DebugOption? option;
    static readonly SettingsSession gameSession = new SettingsSession();
    static readonly UIState<bool> expanded = new UIState<bool>(true);
    internal const string Title = "Scene Patcher";
    internal const string DebugLabel = "Debug logging";
    internal const string DebugTooltip =
        "Adds details about loads, edits, and saves to the Player log. Turn this on before reproducing a problem you want to report. Turn it off afterward.";

    internal static ModSettings Install(string modDirectory)
    {
        string? path = null;
        var available = false;
        try
        {
            if (String.IsNullOrEmpty(modDirectory))
                throw new InvalidOperationException("the patcher's mod folder is unknown");
            path = Path.Combine(modDirectory, ModSettings.FileName);
            if (AppDomain.CurrentDomain.GetData(Slot) != null && Sections(false) == null)
                throw new InvalidOperationException("the patcher can't read the list of mod settings sections");
            PreferencesTabsHook.Install(AfterBuildTabs, () =>
            {
                section = DrawSection;
                var list = Sections(true)
                    ?? throw new InvalidOperationException("the patcher can't read the list of mod settings sections");
                lock (list)
                    list.Add(section);
            });
            available = true;
        }
        catch (Exception e)
        {
            section = null;
            PatcherLog.Warning(
                "The patcher couldn't add the Scene Patcher section to Preferences > Mods. "
                    + PatcherLog.ReportToAuthor,
                e
            );
        }
        var settings = new ModSettings(new SettingsFile(path), gameSession);
        option = new DebugOption(settings, available);
        return settings;
    }

    internal static void Remove()
    {
        try
        {
            var list = Sections(false);
            if (list != null && section != null)
                lock (list)
                    list.Remove(section);
        }
        catch { }
        PreferencesTabsHook.Remove();
        section = null;
        option = null;
    }

    static List<Action<UIPanelBuilder>>? Sections(bool create)
    {
        var domain = AppDomain.CurrentDomain;
        var value = domain.GetData(Slot);
        if (value is List<Action<UIPanelBuilder>> list)
            return list;
        if (value != null || !create)
            return null;
        list = new List<Action<UIPanelBuilder>>();
        domain.SetData(Slot, list);
        return list;
    }

    static void AfterBuildTabs(UITabbedPanelBuilder builder)
    {
        try
        {
            var list = Sections(false);
            if (list == null || section == null)
                return;
            lock (list)
                if (list.Count == 0 || !ReferenceEquals(list[0], section))
                    return;
            builder.AddTab("Mods", TabId, DrawTab);
        }
        catch (Exception e)
        {
            PatcherLog.Warning("The patcher couldn't add the Mods tab to Preferences. " + PatcherLog.ReportToAuthor, e);
        }
    }

    static void DrawTab(UIPanelBuilder builder)
    {
        builder.VScrollView(scroll =>
        {
            scroll.ConfigureLayout(null, new RectOffset(0, 4, 0, 0), null);
            var list = Sections(false);
            if (list == null)
                return;
            Action<UIPanelBuilder>[] sections;
            lock (list)
                sections = list.ToArray();
            foreach (var draw in sections)
            {
                try
                {
                    draw(scroll);
                }
                catch (Exception e)
                {
                    var report = ReferenceEquals(draw, section)
                        ? PatcherLog.ReportToAuthor
                        : PatcherLog.ReportToModAuthor;
                    var owner = draw.Method.DeclaringType?.Assembly.GetName().Name;
                    PatcherLog.Warning(
                        (owner ?? "A mod") + " couldn't display its settings in Preferences > Mods. " + report,
                        e
                    );
                }
            }
        });
    }

    static void DrawSection(UIPanelBuilder builder)
    {
        var current = option;
        if (current == null)
            return;
        builder.AddExpandable(
            Title,
            expanded,
            content =>
            {
                TMP_Text? notice = null;
                string SaveNotice() =>
                    (current.SaveFailed, IdPrefix.SaveFailed) switch
                    {
                        (true, true) =>
                            "Scene Patcher couldn't save debug logging or the ID prefix. Both changes apply only until you close the game.",
                        (true, false) =>
                            "Scene Patcher couldn't save the debug logging setting. The change applies only until you close the game.",
                        (false, true) =>
                            "Scene Patcher couldn't save the ID prefix. The change applies only until you close the game.",
                        _ => "",
                    };
                content
                    .HStack(row =>
                    {
                        row.Spacer(12f);
                        row.AddToggle(
                            () => current.On,
                            on =>
                            {
                                try
                                {
                                    current.Set(on);
                                    if (notice != null)
                                        notice.text = SaveNotice();
                                }
                                catch (Exception e)
                                {
                                    PatcherLog.Error(
                                        "The patcher couldn't change Debug logging in settings.json. "
                                            + PatcherLog.ReportToAuthor,
                                        e
                                    );
                                }
                            }
                        );
                        row.Spacer(8f);
                        row.AddLabel(DebugLabel, text =>
                            {
                                text.fontStyle |= FontStyles.Bold;
                                text.alignment = TextAlignmentOptions.Left;
                            })
                            .FlexibleWidth();
                    })
                    .Tooltip(DebugLabel, DebugTooltip);
                content
                    .AddLabel(SaveNotice(), text => notice = text)
                    .TextWrap(TextOverflowModes.Overflow, TextWrappingModes.Normal);
            },
            ExpandableStyle.SectionHeader
        );
    }
}

internal sealed class SettingsFile : ISettingsStore
{
    readonly string? path;

    internal SettingsFile(string? path)
    {
        this.path = path;
    }

    public string? Read()
    {
        if (path == null)
            return null;
        try
        {
            return File.ReadAllText(path);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }

    public void Write(string text)
    {
        if (path == null)
            throw new InvalidOperationException("the patcher's mod folder is unknown");
        var temporary = path + ".tmp";
        try
        {
            File.WriteAllText(temporary, text);
            if (File.Exists(path))
                File.Replace(temporary, path, null);
            else
                File.Move(temporary, path);
        }
        catch
        {
            try
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
            catch { }
            throw;
        }
    }
}
