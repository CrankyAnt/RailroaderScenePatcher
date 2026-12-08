// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using UnityEngine;

namespace RailroaderScenePatcher.Session {
    // The link between the patcher and the game's Map Editor. While a Map Editor is open, the link holds the
    // attachment with the editing session on the edited mod's scene patch file; it follows the Map Editor when the
    // game opens, closes or replaces it.
    internal sealed class EditorLink {
        const float ReloadCheckSeconds = 1f;

        readonly PatcherBehaviour host;
        object attachedMapEditor;
        float nextReloadCheck;

        internal EditorLink(PatcherBehaviour host) {
            this.host = host;
        }

        // Null while no Map Editor is open or editing is unavailable.
        internal MapEditorAttachment Attachment { get; private set; }
        // Whether the scene patch file can be edited, in words for the window.
        internal string EditingStatus { get; set; } = "";
        // Why the Map Editor must be reloaded; null when it doesn't have to.
        internal string ReloadRequirement { get; private set; }
        internal static string GameFolder => System.IO.Path.GetDirectoryName(Application.dataPath);

        // Changes with every step of the Map Editor's history; null without an attachment.
        internal string ChangeStamp() {
            try {
                return Attachment?.ChangeKey;
            } catch {
                return null;
            }
        }

        internal string CopyIdText(SceneObservation entry) {
            if (Attachment != null) return Attachment.Session.CopyId(entry);
            return PatchEditingSession.CopyId(ModScenePatchFiles.MapIds(), entry);
        }

        // The log line of a feedback message names the inspected object, the file and what is still to save.
        internal void DescribeFeedbackForLog() {
            host.Feedback.Describe = message => {
                var outstanding = OutstandingForLog();
                return host.Feedback.LogLine(message, host.Inspected.Row?.Identity.Path, FileLabel()) + outstanding;
            };
        }

        string OutstandingForLog() {
            try {
                return Attachment == null ? "" : $" Outstanding: {Attachment.Outstanding()}";
            } catch {
                return "";
            }
        }

        string FileLabel() {
            try {
                return Attachment?.FileLabel;
            } catch {
                return null;
            }
        }

        // Attaches to a Map Editor that opened and detaches from one that closed.
        internal void Follow() {
            try {
                Attach();
            } catch (Exception e) {
                EditingStatus = $"Editing unavailable: {PatcherLog.Reason(e, useBaseException: true)}";
            }
        }

        void Attach() {
            if (!host.World.InMapEditor || host.World.Engine == null) return;
            var controller = Game.MapEditor.MapEditorController.Shared;
            var found = controller == null ? null : controller.MapEditor;
            if (ReferenceEquals(found, attachedMapEditor)) {
                if (found != null) host.Window.Present();
                return;
            }
            host.Window.Dispose();
            host.Choice.Cancel();
            Detach();
            attachedMapEditor = found;
            host.Snapshot.Forget();
            host.Window.AllowBuild();
            if (found == null) return;
            host.Window.Present();
            if (MapEditorEditingHooks.Error != null) {
                EditingStatus = MapEditorEditingHooks.Error;
                return;
            }
            try {
                Open(found);
            } catch (Exception e) {
                EditingStatus = $"Editing unavailable: {PatcherLog.Reason(e, useBaseException: true)}";
            }
        }

        void Open(Game.MapEditor.MapEditor mapEditor) {
            Attachment = new MapEditorAttachment(host.World.Engine, mapEditor);
            MapEditorEditingHooks.Current = Attachment;
            var session = Attachment.Session;
            Attachment.VersionChanged = host.FileVersion.Changed;
            Attachment.SaveRefused = SaveRefused;
            session.Replayed = host.Replay.Replayed;
            session.HistoryNotice = host.Feedback.QueueHistoryNotice;
            session.ModObjectsChanged = host.EditRefresh.ModObjectsChanged;
            // ModStorage logs a failure here and announces the write again before its next read.
            ModScenePatchFiles.Written = text => host.Definitions.Written(ModScenePatchFiles.EditedModId(), text);
            host.InventoryRefresh.FillAgain();
            host.Snapping.Attach(session);
            EditingStatus = session.Blocked ?? $"Editing ready for {CommandBand.ShownPath(Attachment.PatchPath, GameFolder)}";
            Attachment.RefreshChrome();
        }

        void SaveRefused(string reason) {
            host.Feedback.Refuse(FeedbackPlace.Save, "Save", reason);
            var version = Attachment.Session.VersionRecovery;
            var fileChanged = version.VersionState == FileVersionState.Changed && reason == version.SaveRefusal;
            var alert = CommandBand.SaveRefusalAlert(host.Window.Open, reason, fileChanged);
            if (alert != null) global::UI.Common.ModalAlertController.PresentOkay(alert.Value.Title, alert.Value.Message);
        }

        // Ends everything that needs the editing session, then the session itself.
        internal void Detach() {
            host.InventoryRefresh.CancelStepped();
            ReloadRequirement = null;
            host.Duplicate.Detach();
            host.Window.Presentation?.SetFileLock(null);
            host.Guided.Cancel();
            host.Picked.Clear();
            host.Snapping.Detach();
            host.PlacementGizmo.Cancel();
            host.Edits.CancelRequest("you left the Map Editor before the request ran");
            host.Requests.ObserveTerrain(false);
            host.Requests.Refreshed();
            host.EditRefresh.ForgetDrafts();
            host.Edits.ShowBusy();
            ModScenePatchFiles.Written = null;
            if (Attachment == null) return;
            if (ReferenceEquals(MapEditorEditingHooks.Current, Attachment)) MapEditorEditingHooks.Current = null;
            Attachment.Dispose();
            Attachment = null;
        }

        // The world unloads or loads again: the next frame attaches anew, even to the same Map Editor.
        internal void ForgetMapEditor() => attachedMapEditor = null;

        internal void ReadReloadRequirement() {
            if (Attachment == null || Time.unscaledTime < nextReloadCheck) return;
            ReloadRequirement = Attachment.Session.History.Unrecovered;
            nextReloadCheck = Time.unscaledTime + ReloadCheckSeconds;
        }
    }
}
