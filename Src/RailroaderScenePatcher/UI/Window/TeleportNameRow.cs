// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Session;
using TMPro;
using UI.Builder;

namespace RailroaderScenePatcher.UI.Window {
    // The teleport name of a spawn point that the edited mod added: the field and its Set button.
    // The typed name survives a rebuild of the tab and starts over when another object is inspected.
    internal sealed class TeleportNameRow {
        const string Place = "Teleport name";
        const string SetAction = "Set teleport name";
        const float RowHeight = 30;

        readonly InspectedObject inspected;
        readonly EditorLink editor;
        readonly EditBlocks blocks;
        readonly EditFeedback feedback;
        readonly EditQueue edits;
        readonly ScenePatcherUi ui;
        string entry;
        TargetIdentity entryFor;

        internal TeleportNameRow(
            InspectedObject inspected, EditorLink editor, EditBlocks blocks, EditFeedback feedback, EditQueue edits, ScenePatcherUi ui) {
            this.inspected = inspected;
            this.editor = editor;
            this.blocks = blocks;
            this.feedback = feedback;
            this.edits = edits;
            this.ui = ui;
        }

        internal void Draw(UIPanelBuilder builder) {
            var selected = inspected.Row;
            var identity = selected.Identity;
            if (entryFor == null || !TargetIdentity.SameObject(entryFor, identity)) {
                entryFor = identity;
                entry = TeleportNameField.Value(selected);
            }
            var ofOtherMod = editor.Attachment != null && !editor.Attachment.Session.ModObjectEdits.IsModObject(identity);
            var block = ofOtherMod ? TeleportNameField.OtherMod : blocks.EditBlock();
            ui.FieldLabel(builder, TeleportNameField.Label);
            builder.HStack(row => {
                if (block != null) DrawReadOnly(row, selected, block);
                else DrawInput(row);
                var set = ui.Button(row, TeleportNameField.SetLabel, () => Set(identity));
                ui.FitButton(set, TeleportNameField.SetLabel);
                set.Inactive(block != null).Tooltip(TeleportNameField.SetLabel, CommandBand.Tooltip(TeleportNameField.SetTip, block));
            });
            if (TeleportNameField.Note(selected) is string note) ui.PlainLabel(builder, note);
        }

        void DrawReadOnly(UIPanelBuilder row, SceneObservation selected, string block) {
            var name = ScenePatcherUi.Literal(TeleportNameField.Value(selected));
            ui.Line(row, name, TeleportNameField.Label, block, RowHeight).FlexibleWidth();
        }

        void DrawInput(UIPanelBuilder row) {
            var input = row.AddInputField(entry ?? "", value => entry = value);
            var field = input.GetComponent<TMP_InputField>();
            ScenePatcherUi.FreeText(field);
            field.onValueChanged.AddListener(value => entry = value);
            input.Tooltip(TeleportNameField.Label, TeleportNameField.Tip);
            input.FlexibleWidth();
        }

        void Set(TargetIdentity identity) {
            var entered = entry;
            var refusal = TeleportNameField.Refusal(entered);
            if (refusal != null) {
                feedback.Refuse(Place, SetAction, refusal);
                return;
            }
            edits.Edit(Place, SetAction, (session, inspection) => session.Settings.SetTeleportName(identity, entered, inspection));
        }
    }
}
