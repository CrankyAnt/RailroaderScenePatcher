// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Linq;
using System;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Editing {
    public enum ReloadChoice { Cancel, Save, Discard }

    internal static class ReloadAdvisor {
        internal static (string Caption, string Reason) EntryStatus(bool open, string? reloadRequirement) =>
            reloadRequirement != null ? ("Scene Patcher: reload", reloadRequirement)
                : ("Scene Patcher", open ? "Close the Scene Patcher window." : "Open the Scene Patcher window.");
        internal static string ReloadPrompt(PatchEditingSession session, bool nativeDirty) {
            var warning = ReloadWarning(session, nativeDirty, out var changes) ?? "All changes are saved.";
            string choices;
            if (!session.CanSaveForReload) choices = warning + " Resolve the scene patch file version choice before saving.";
            else if (changes == null) choices = warning;
            else choices = "Save and Reload saves changes to the " + changes + " before reloading. " + warning;
            return "Reload the Map Editor? Reloading clears the Map Editor's Undo and Redo history. "
                + choices
                + " Click Cancel to keep editing. If you reload, Scene Patcher will try to return you to your working location.";
        }

        internal static bool ReloadDiscardsWork(PatchEditingSession session, bool nativeDirty) => session.Outstanding(nativeDirty).Count != 0;

        static string ReloadWarning(PatchEditingSession session, bool nativeDirty, out string changes) {
            var outstanding = session.Outstanding(nativeDirty);
            changes = outstanding.Count == 0 ? null : PatchEditingSession.OutstandingWriteList(outstanding);
            if (changes == null) return session.SaveRefusal;
            var warning = "Discard and Reload discards unsaved changes to the " + changes + ".";
            if (session.IncompleteOperation != null) warning += " " + session.IncompleteOperation;
            if (session.SaveRefusal != null) warning += " " + session.SaveRefusal;
            return warning;
        }

        internal static string ExitPrompt(PatchEditingSession session, bool nativeDirty) {
            var outstanding = session.Outstanding(nativeDirty);
            var unsaved = outstanding.Count != 0;
            if (!unsaved && session.CanSaveForReload) return null;
            var incomplete = unsaved && session.IncompleteOperation != null ? " " + ScenePatchFile.Sentence(session.IncompleteOperation) + "." : "";
            var pending = session.VersionState == FileVersionState.Changed ? " You still need to choose a file version."
                : session.VersionState == FileVersionState.Repair ? " The scene patch file still needs repair." : "";
            var consequence = unsaved ? " Exit discards unsaved changes to the " + PatchEditingSession.OutstandingWriteList(outstanding) + "."
                : " Exit discards unsaved work.";
            return "Exit the Map Editor?" + incomplete + pending + consequence;
        }

        internal static string Reload(PatchEditingSession session, ReloadChoice choice, Func<bool> nativeDirty, Action save, Action reload) {
            if (choice == ReloadChoice.Cancel) return null;
            try {
                if (choice == ReloadChoice.Save) {
                    session.CheckFileVersion();
                    if (!session.CanSaveForReload) return "Reload cancelled. " + session.SaveRefusal;
                    save();
                    var warning = session.ExitWarning(nativeDirty());
                    if (warning != null) return "Reload cancelled. " + warning + (session.LastSave?.Error == null ? "" : " Last Save failed: " + session.LastSave.Error
                        + ". Completed writes: " + (session.LastSave.Completed.Count == 0 ? "none" : String.Join(", ", session.LastSave.Completed.Select(PatchEditingSession.DisplayItem))) + ".");
                } else if (choice != ReloadChoice.Discard) return "Reload cancelled. The decision was not recognized.";
                reload();
                return null;
            } catch (Exception e) { return "Reload cancelled. " + PatcherLog.Reason(e); }
        }
    }
}
