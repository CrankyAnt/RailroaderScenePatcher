// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Linq;
using System;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Editing {
    public enum ReloadChoice { Cancel, Save, Discard }

    internal sealed class ReloadAdvisor {
        readonly PatchEditingSession session;

        internal ReloadAdvisor(PatchEditingSession session) {
            this.session = session;
        }

        PatchFileVersionAndRecovery Version => session.VersionRecovery;

        internal string Prompt(bool nativeDirty) {
            var warning = ReloadWarning(nativeDirty, out var changes) ?? "All changes are saved.";
            string choices;
            if (!Version.CanSaveForReload) choices = warning + " Resolve the scene patch file version choice before saving.";
            else if (changes == null) choices = warning;
            else choices = "Save and Reload saves changes to the " + changes + " before reloading. " + warning;
            return "Reload the Map Editor? Reloading clears the Map Editor's Undo and Redo history. "
                + choices
                + " Click Cancel to keep editing. If you reload, Scene Patcher will try to return you to your working location.";
        }

        string ReloadWarning(bool nativeDirty, out string changes) {
            var outstanding = session.Saving.Outstanding(nativeDirty);
            changes = outstanding.Count == 0 ? null : PatchEditingSession.OutstandingWriteList(outstanding);
            if (changes == null) return Version.SaveRefusal;
            var warning = "Discard and Reload discards unsaved changes to the " + changes + ".";
            if (session.IncompleteOperation != null) warning += " " + session.IncompleteOperation;
            if (Version.SaveRefusal != null) warning += " " + Version.SaveRefusal;
            return warning;
        }

        internal string ExitPrompt(bool nativeDirty) {
            var outstanding = session.Saving.Outstanding(nativeDirty);
            var unsaved = outstanding.Count != 0;
            if (!unsaved && Version.CanSaveForReload) return null;
            var incomplete = unsaved && session.IncompleteOperation != null
                ? " " + ScenePatchFile.Sentence(session.IncompleteOperation) + "."
                : "";
            var pending = Version.VersionState == FileVersionState.Changed ? " You still need to choose a file version."
                : Version.VersionState == FileVersionState.Repair ? " The scene patch file still needs repair." : "";
            var consequence = unsaved
                ? " Exit discards unsaved changes to the " + PatchEditingSession.OutstandingWriteList(outstanding) + "."
                : " Exit discards unsaved work.";
            return "Exit the Map Editor?" + incomplete + pending + consequence;
        }

        internal string Reload(ReloadChoice choice, Func<bool> nativeDirty, Action save, Action reload) {
            if (choice == ReloadChoice.Cancel) return null;
            try {
                if (choice == ReloadChoice.Save) {
                    Version.CheckFileVersion();
                    if (!Version.CanSaveForReload) return "Reload cancelled. " + Version.SaveRefusal;
                    save();
                    var warning = session.ExitWarning(nativeDirty());
                    if (warning != null) return "Reload cancelled. " + warning + LastSaveFailure();
                } else if (choice != ReloadChoice.Discard) return "Reload cancelled. The decision was not recognized.";
                reload();
                return null;
            } catch (Exception e) { return "Reload cancelled. " + PatcherLog.Reason(e); }
        }

        string LastSaveFailure() {
            var last = session.Saving.LastSave;
            if (last?.Error == null) return "";
            var completed = last.Completed.Count == 0 ? "none" : String.Join(", ", last.Completed.Select(PatchEditingSession.DisplayItem));
            return " Last Save failed: " + last.Error + ". Completed writes: " + completed + ".";
        }
    }
}
