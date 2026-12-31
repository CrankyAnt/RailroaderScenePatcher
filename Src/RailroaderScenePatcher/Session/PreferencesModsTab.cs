// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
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
    internal const string UpdatesLabel = "Check for updates";
    internal const string UpdatesTooltip =
        "When the game starts, looks up the latest Scene Patcher release on GitHub. If it's newer than your version, the main menu shows a message. Scene Patcher doesn't download or install updates.";
    internal const string SelectKeyTooltip =
        "Hold this key in the Map Editor to turn on Select in world until you release the key. Use one key, not a combination. Changing this key doesn't change the game's own keys.";
    internal static UpdateNotice? Updates { get; set; }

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
        var settings = new ModSettings(new DiskSettings(path), gameSession);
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
        Updates = null;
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
        var debug = option;
        var updates = Updates;
        if (debug == null || updates == null)
            return;
        builder.AddExpandable(
            Title,
            expanded,
            content =>
            {
                TMP_Text? notice = null;
                string SaveNotice()
                {
                    var failed = new List<string>();
                    if (debug.SaveFailed)
                        failed.Add("the debug logging setting");
                    if (updates.SaveFailed)
                        failed.Add("the update setting");
                    if (IdPrefix.SaveFailed)
                        failed.Add("the ID prefix");
                    if (SelectInWorldKey.SaveFailed)
                        failed.Add("the key for Select in world");
                    return failed.Count switch
                    {
                        0 => "",
                        1 => "Scene Patcher couldn't save "
                            + failed[0]
                            + ". The change applies only until you close the game.",
                        _ => "Scene Patcher couldn't save these changes: "
                            + String.Join(", ", failed)
                            + ". They apply only until you close the game.",
                    };
                }
                void AddSwitch(string label, string tooltip, Func<bool> isOn, Action<bool> set) =>
                    content
                        .HStack(row =>
                        {
                            row.Spacer(12f);
                            row.AddToggle(isOn, on =>
                            {
                                try
                                {
                                    set(on);
                                    if (notice != null)
                                        notice.text = SaveNotice();
                                }
                                catch (Exception e)
                                {
                                    PatcherLog.Error(
                                        "The patcher couldn't change "
                                            + label
                                            + " in settings.json. "
                                            + PatcherLog.ReportToAuthor,
                                        e
                                    );
                                }
                            });
                            row.Spacer(8f);
                            row.AddLabel(label, text =>
                                {
                                    text.fontStyle |= FontStyles.Bold;
                                    text.alignment = TextAlignmentOptions.Left;
                                })
                                .FlexibleWidth();
                        })
                        .Tooltip(label, tooltip);
                AddSwitch(UpdatesLabel, UpdatesTooltip, () => updates.On, updates.Set);
                AddSwitch(DebugLabel, DebugTooltip, () => debug.On, debug.Set);
                content
                    .HStack(row =>
                    {
                        row.Spacer(12f);
                        row.VStack(own => SelectInWorldKey.AddControl(own, content.Rebuild)).FlexibleWidth();
                    })
                    .Tooltip(SelectInWorldKey.ActionName, SelectKeyTooltip);
                content
                    .AddLabel(SaveNotice(), text => notice = text)
                    .TextWrap(TextOverflowModes.Overflow, TextWrappingModes.Normal);
            },
            ExpandableStyle.SectionHeader
        );
    }
}
