// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Session;
using TMPro;
using UI.Builder;

namespace RailroaderScenePatcher.UI.Window {
    // The bell sound of the inspected crossing: the current sound and the dropdown that changes it.
    internal sealed class CrossingBellRow {
        const string Title = "Bell sound";
        const string Tip = "Choose the crossing's bell sound. Choose None to silence the bell.";

        readonly EditorLink editor;
        readonly InspectedObject inspected;
        readonly EditBlocks blocks;
        readonly EditQueue edits;
        readonly ScenePatcherUi ui;

        internal CrossingBellRow(EditorLink editor, InspectedObject inspected, EditBlocks blocks, EditQueue edits, ScenePatcherUi ui) {
            this.editor = editor;
            this.inspected = inspected;
            this.blocks = blocks;
            this.edits = edits;
            this.ui = ui;
        }

        // The crossing's current sound; null with the problem that keeps the patcher from reading or changing it.
        // Called only while a session is attached.
        internal string Read(TargetIdentity identity, out Refusal problem) {
            try {
                var sound = editor.Attachment.Session.CrossingBell(identity);
                problem = sound == null ? new Refusal(RefusalCode.GameBuild) : null;
                return sound;
            } catch (Exception e) {
                var code = Refusal.CodeOf(e);
                var shownCode = code != RefusalCode.None ? code : RefusalCode.State;
                problem = new Refusal(shownCode, PatcherLog.Reason(e, useBaseException: true));
                return null;
            }
        }

        internal void Draw(UIPanelBuilder builder) {
            ui.Section(builder, Title);
            var identity = inspected.Row.Identity;
            var block = blocks.EditBlock();
            string current = null;
            IReadOnlyList<CrossingBellOption> options = Array.Empty<CrossingBellOption>();
            if (editor.Attachment != null) {
                current = Read(identity, out var problem);
                block = block ?? EditReasons.Short(problem);
                if (current != null) {
                    options = ReadOptions(identity, out var optionsProblem);
                    block = block ?? optionsProblem;
                }
            }
            if (options.Count == 0) block = block ?? EditReasons.GameBuild;
            var labels = OptionLabels(options);
            var currentIndex = CurrentIndex(identity, options, labels, current);
            var picker = builder
                .AddDropdown(labels, currentIndex, index => Choose(identity, options, index, currentIndex))
                .Tooltip(Title, CommandBand.Tooltip(Tip, block));
            var dropdown = picker.GetComponent<TMP_Dropdown>();
            dropdown.interactable = block == null;
            dropdown.captionText.richText = false;
            dropdown.itemText.richText = false;
            // The dropdown shows the crossing's sound, not the choice, until the edit has changed it.
            dropdown.onValueChanged.AddListener(_ => dropdown.SetValueWithoutNotify(currentIndex));
        }

        IReadOnlyList<CrossingBellOption> ReadOptions(TargetIdentity identity, out string problem) {
            try {
                problem = null;
                return editor.Attachment.Session.Settings.CrossingBellOptions(identity);
            } catch (Exception e) {
                problem = EditReasons.Message(Refusal.CodeOf(e), PatcherLog.Reason(e, useBaseException: true));
                return Array.Empty<CrossingBellOption>();
            }
        }

        // Two sounds with one name show their identifiers too.
        static List<string> OptionLabels(IReadOnlyList<CrossingBellOption> options) {
            var byName = options.ToLookup(option => option.Name, StringComparer.OrdinalIgnoreCase);
            return options
                .Select(option => OptionLabel(option, sharedName: byName[option.Name].Count() > 1))
                .ToList();
        }

        static string OptionLabel(CrossingBellOption option, bool sharedName) {
            var builtIn = option.Identifier == CrossingBellChoice.None || option.Identifier == CrossingBellChoice.Default;
            return sharedName && !builtIn ? $"{option.Name} ({option.Identifier})" : option.Name;
        }

        // The index of the current sound. A sound that isn't among the options gets a label of its own at the end.
        int CurrentIndex(TargetIdentity identity, IReadOnlyList<CrossingBellOption> options, List<string> labels, string current) {
            var index = options.ToList().FindIndex(option => option.Identifier == current);
            var playsDefault = current == CrossingBellChoice.Default;
            var recorded = playsDefault ? editor.Attachment?.Session.Settings.RecordedCrossingBell(identity) : null;
            var savedSoundMissing = recorded != null && recorded != current;
            if (!savedSoundMissing && index >= 0) return index;
            labels.Add(savedSoundMissing ? "Default (saved sound unavailable)" : UnlistedLabel(current));
            return labels.Count - 1;
        }

        static string UnlistedLabel(string current) {
            if (current == CrossingBellChoice.None) return "None";
            if (current == CrossingBellChoice.Default) return "Default";
            return current ?? "Unavailable";
        }

        void Choose(TargetIdentity identity, IReadOnlyList<CrossingBellOption> options, int index, int currentIndex) {
            if (index >= options.Count || index == currentIndex) return;
            var sound = options[index].Identifier;
            var edit = ui.Presentation.Action(() => edits.Edit(
                Title,
                SupportedEdits.BellSound,
                (session, inspection) => session.Settings.SetCrossingBell(identity, sound, inspection)));
            edit();
        }
    }
}
