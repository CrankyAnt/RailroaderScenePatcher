// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.UI.Panels;
using UnityEngine;

namespace RailroaderScenePatcher.Session {
    // Watches whether the edited scene patch file changed on disk outside the editor: at an interval, and at once
    // when the player returns to the game from another program.
    internal sealed class FileVersionWatch {
        const float CheckSeconds = 2f;

        readonly PatcherBehaviour host;
        bool applicationFocused;
        bool checkAfterFocus;
        float nextCheck;

        internal FileVersionWatch(PatcherBehaviour host) {
            this.host = host;
        }

        // Unity's message that the game gained or lost focus.
        internal void FocusChanged(bool focused) {
            applicationFocused = focused;
            if (focused) checkAfterFocus = true;
        }

        // The focus as a frame sees it; Unity's message can come later than the frame.
        internal void ObserveFocus(bool focused) {
            if (focused && !applicationFocused) checkAfterFocus = true;
            applicationFocused = focused;
        }

        internal void Tick() {
            if (checkAfterFocus && applicationFocused && host.Editor.Attachment != null) {
                checkAfterFocus = false;
                Check();
            }
            if (host.Editor.Attachment != null && Time.unscaledTime >= nextCheck) {
                nextCheck = Time.unscaledTime + CheckSeconds;
                Check();
            }
        }

        internal void Check() {
            var attachment = host.Editor.Attachment;
            if (attachment == null) return;
            try {
                var session = attachment.Session;
                var changed = host.Feedback.CheckFileVersion(session, ScenePatchFileRecoveryPanel.RecoveryPlace);
                if (session.Imports.ImportOutdated) {
                    session.Imports.ImportOutdated = false;
                    host.Feedback.Report(FilePanel.ImportPlace, FilePanelState.ImportOutdated);
                    changed = true;
                }
                if (changed) Changed();
            } catch (Exception e) {
                attachment.Fault.Fail(EditingFailure.FileCheck, PatcherLog.Reason(e, useBaseException: true), attachment.FileLabel);
            }
        }

        // The file's version or its lock changed: a locked file ends every action that would edit it.
        internal void Changed() {
            var attachment = host.Editor.Attachment;
            if (attachment != null) host.Feedback.ObserveFileVersion(attachment.Session, ScenePatchFileRecoveryPanel.RecoveryPlace);
            var lockReason = host.FilePanel.LockReason;
            var presentation = host.Window.Presentation;
            if (lockReason != null) {
                host.Duplicate.End();
                host.PlacementGizmo.Cancel();
                host.Snapping.Clear();
                host.Input.Selection?.Cancel();
                host.Edits.CancelRequest(lockReason);
                host.WorldEdit.End();
                presentation?.ClearFocus();
                host.Fields.ReadPlacement();
            }
            presentation?.SetFileLock(lockReason);
            host.Editor.Attachment?.RefreshChrome();
            host.Window.RequestRefresh();
        }
    }
}
