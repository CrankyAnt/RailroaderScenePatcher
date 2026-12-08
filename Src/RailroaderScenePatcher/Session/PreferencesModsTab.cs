// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Railroader;
using TMPro;
using UI.Builder;
using UnityEngine;

namespace RailroaderScenePatcher.Session {
    // The Scene Patcher section in Preferences > Mods. Mods share that tab: each adds the function that draws its
    // section to one list, kept in an AppDomain slot under a name the mods agreed on, and the mod whose section is
    // first in the list adds the tab when the game builds its Preferences tabs.
    internal static class PreferencesModsTab {
        internal const string Title = "Scene Patcher";
        internal const string DebugLabel = "Debug logging";
        internal const string DebugTooltip = "Adds details about loads, edits, and saves to the Player log. "
            + "Turn this on before reproducing a problem you want to report. Turn it off afterward.";
        const string Slot = "ashenmare.preferences-mods.v1";
        const string TabId = "ashenmare.mods";
        const string UnreadableSections = "the patcher can't read the list of mod settings sections";

        static readonly UIState<bool> expanded = new UIState<bool>(true);
        static Action<UIPanelBuilder> section;
        static DebugOption option;

        internal static DebugOption Install(string modDirectory) {
            var available = false;
            string settings = null;
            try {
                if (String.IsNullOrEmpty(modDirectory)) throw new InvalidOperationException("the patcher's mod folder is unknown");
                settings = Path.Combine(modDirectory, ModSettings.FileName);
                // Leave foreign registries under the shared slot untouched.
                if (AppDomain.CurrentDomain.GetData(Slot) != null && Sections(false) == null) {
                    throw new InvalidOperationException(UnreadableSections);
                }
                PreferencesTabsHook.Install(AfterBuildTabs, () => {
                    section = DrawSection;
                    var list = Sections(true) ?? throw new InvalidOperationException(UnreadableSections);
                    lock (list) list.Add(section);
                });
                available = true;
            } catch (Exception e) {
                section = null;
                PatcherLog.Warning(
                    $"The patcher couldn't add the Scene Patcher section to Preferences > Mods. {PatcherLog.ReportToAuthor}", e);
            }
            return option = new DebugOption(new SettingsFile(settings), available);
        }

        internal static void Remove() {
            try {
                var list = Sections(false);
                if (list != null && section != null) lock (list) list.Remove(section);
            } catch { }
            PreferencesTabsHook.Remove();
            section = null;
            option = null;
        }

        static List<Action<UIPanelBuilder>> Sections(bool create) {
            var domain = AppDomain.CurrentDomain;
            var value = domain.GetData(Slot);
            if (value is List<Action<UIPanelBuilder>> list) return list;
            // Only initialize an empty slot; preserve values owned by other mods.
            if (value != null || !create) return null;
            list = new List<Action<UIPanelBuilder>>();
            domain.SetData(Slot, list);
            return list;
        }

        static void AfterBuildTabs(UITabbedPanelBuilder builder) {
            try {
                var list = Sections(false);
                if (list == null || section == null) return;
                lock (list) if (list.Count == 0 || !ReferenceEquals(list[0], section)) return;
                builder.AddTab("Mods", TabId, DrawTab);
            } catch (Exception e) {
                PatcherLog.Warning($"The patcher couldn't add the Mods tab to Preferences. {PatcherLog.ReportToAuthor}", e);
            }
        }

        static void DrawTab(UIPanelBuilder builder) {
            builder.VScrollView(scroll => {
                scroll.ConfigureLayout(null, new RectOffset(0, 4, 0, 0), null);
                scroll.AddLabel("<style=Footnote>Mod settings are saved on this computer.</style>");
                var list = Sections(false);
                if (list == null) return;
                Action<UIPanelBuilder>[] sections;
                lock (list) sections = list.ToArray();
                foreach (var draw in sections) {
                    try {
                        draw(scroll);
                    } catch (Exception e) {
                        var report = ReferenceEquals(draw, section) ? PatcherLog.ReportToAuthor : PatcherLog.ReportToModAuthor;
                        var owner = draw.Method.DeclaringType?.Assembly.GetName().Name;
                        PatcherLog.Warning($"{owner ?? "A mod"} couldn't display its settings in Preferences > Mods. {report}", e);
                    }
                }
            });
        }

        static void DrawSection(UIPanelBuilder builder) {
            var current = option;
            if (current == null) return;
            builder.AddExpandable(Title, expanded, content => {
                content.HStack(row => {
                    row.Spacer(12f);
                    row.AddToggle(() => current.On, on => {
                        try {
                            current.Set(on);
                        } catch (Exception e) {
                            PatcherLog.Error($"The patcher couldn't change Debug logging in settings.json. {PatcherLog.ReportToAuthor}", e);
                        }
                    });
                    row.Spacer(8f);
                    row.AddLabel(DebugLabel, text => {
                        text.fontStyle |= FontStyles.Bold;
                        text.alignment = TextAlignmentOptions.Left;
                    }).FlexibleWidth();
                }).Tooltip(DebugLabel, DebugTooltip);
            }, ExpandableStyle.SectionHeader);
        }
    }

    // The mod's settings.json. A release doesn't ship it; the first change writes it, through a temporary file so
    // a failed write leaves the old file whole.
    internal sealed class SettingsFile : ISettingsStore {
        readonly string path;

        internal SettingsFile(string path) {
            this.path = path;
        }

        // An unknown or unusable mod folder gives a file that reads as missing and refuses every write.
        internal static SettingsFile In(string modDirectory) {
            try {
                return new SettingsFile(String.IsNullOrEmpty(modDirectory) ? null : Path.Combine(modDirectory, ModSettings.FileName));
            } catch (ArgumentException) {
                return new SettingsFile(null);
            }
        }

        public string Read() {
            if (path == null) return null;
            try {
                return File.ReadAllText(path);
            } catch (FileNotFoundException) {
                return null;
            }
        }

        public void Write(string text) {
            if (path == null) throw new InvalidOperationException("the patcher's mod folder is unknown");
            var temporary = path + ".tmp";
            try {
                File.WriteAllText(temporary, text);
                if (File.Exists(path)) {
                    File.Replace(temporary, path, null);
                } else {
                    File.Move(temporary, path);
                }
            } catch {
                try {
                    if (File.Exists(temporary)) File.Delete(temporary);
                } catch {
                }
                throw;
            }
        }
    }
}
