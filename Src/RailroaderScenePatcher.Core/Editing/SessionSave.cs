// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Editing {
    // Knows what the edited mod's files held when the session last read or wrote them, tells which writes a Save still
    // has to do, and does the session's own writes: the scene patch file and the dependency on Scene Patcher.
    internal sealed class SessionSave {
        readonly PatchEditingSession session;
        readonly IStorage storage;
        // The parsed saved file, and the file version it was last compared with.
        JToken savedRoot;
        int comparedVersion = -1;
        bool differs;

        internal SessionSave(PatchEditingSession session) {
            this.session = session;
            storage = session.Storage;
        }

        // The scene patch file text on disk as the session knows it; null when the mod has no scene patch file.
        internal string DiskText { get; private set; }
        internal string InfoText { get; set; }
        internal JToken SavedRoot => savedRoot;
        // The writes the current Save completed so far.
        internal List<string> Written { get; } = new List<string>();
        internal SaveReport LastSave { get; private set; }

        ScenePatchFile File => session.Document;
        EmptyFileCleanupCoordinator Cleanup => session.Cleanup;
        PatchFileVersionAndRecovery VersionRecovery => session.VersionRecovery;

        // Reads the file text without taking it for the saved content; a file that fails to load is never compared.
        internal void ReadScenePatchFile() {
            DiskText = storage.ReadScenePatchFile();
        }

        internal void AdoptSavedText(string text) {
            DiskText = text;
            savedRoot = text == null ? null : PreservingJson.Parse(text).Root;
            comparedVersion = -1;
        }

        internal void ResetSavedRoot() {
            savedRoot = null;
            comparedVersion = -1;
        }

        // True when the file on disk no longer holds what the session last read or wrote.
        internal bool ChangedOutside(string current) {
            if (savedRoot == null || current == null) return savedRoot != null || current != null;
            try {
                return !PreservingJson.SameContent(PreservingJson.Parse(current).Root, savedRoot);
            } catch (Exception e) when (IsUnreadableJson(e)) {
                return true;
            }
        }

        static bool IsUnreadableJson(Exception e) =>
            e is JsonException || e is ArgumentException || e is InvalidOperationException || e is OverflowException;

        internal bool IsDirty(bool nativeDirty) => Outstanding(nativeDirty).Count != 0;

        internal IReadOnlyList<string> Outstanding(bool nativeDirty) {
            var history = session.History;
            var nativeOutstanding = nativeDirty || session.Uncertain || history.Unrecovered != null || history.NativeChangedSinceSave;
            var result = new List<string>();
            if (nativeOutstanding) result.Add(PatchEditingSession.NativeData);
            if (PatchOutstanding) result.Add(PatchEditingSession.PatchData);
            if (MetadataOutstanding) result.Add(PatchEditingSession.Metadata);
            return result;
        }

        bool PatchOutstanding {
            get {
                if (File == null) return false;
                if (Cleanup.HasPendingEmptyFileCleanup) return Cleanup.PendingFileDeletion;
                if (Cleanup.RestoreDeletedFile || Cleanup.KeepNewEmptyFile) return true;
                // Fresh start stays outstanding until Save replaces the original, even if empty.
                if (VersionRecovery.FreshStartPending || VersionRecovery.AcceptedVersion) return true;
                if (savedRoot == null) return File.Modifications.Count != 0;
                if (comparedVersion != File.Version) {
                    differs = !PreservingJson.SameContent(File.Root, savedRoot);
                    comparedVersion = File.Version;
                }
                return differs;
            }
        }

        bool MetadataOutstanding {
            get {
                var restoresDependency = Cleanup.RestoreDeletedFile && Cleanup.HasRemovedDependency;
                if (Cleanup.HasPendingEmptyFileCleanup || restoresDependency) return true;
                if (File == null || File.Modifications.Count == 0) return false;
                try {
                    return RaisedDependency(InfoText) != null;
                } catch (InvalidOperationException) {
                    return true;
                }
            }
        }

        // The Info.json text with the dependency on Scene Patcher raised to what the file needs; null when it is there.
        string RaisedDependency(string info) =>
            DependencyMetadata.Raise(info, session.PatcherId, session.MinimumPatcherVersion);

        // Why a Save can't start; null when it can.
        internal string RefusalBeforeWrite() {
            if (File == null) return null;
            if (session.Imports.Import != null) return PatchEditingSession.ImportSaveRefusal;
            VersionRecovery.CheckFileVersion();
            if (VersionRecovery.SaveRefusal != null) return VersionRecovery.SaveRefusal;
            if (VersionRecovery.FreshStartPending) {
                try {
                    VersionRecovery.CheckReplacement();
                } catch (Exception e) {
                    return Capitalised(PatcherLog.Reason(e));
                }
            }
            return DependencyRefusal();
        }

        static string Capitalised(string text) =>
            text.Length == 0 ? text : Char.ToUpperInvariant(text[0]) + text.Substring(1);

        string DependencyRefusal() {
            if (File.Modifications.Count == 0) return null;
            try {
                RaisedDependency(storage.ReadModInfo());
                return null;
            } catch (Exception e) {
                return $"The patcher dependency was not written: {PatcherLog.Reason(e)}";
            }
        }

        // Writes the dependency and the scene patch file, as far as they are outstanding, or the pending cleanup of an
        // empty file. Throws on the first write that fails; Written holds the writes that completed.
        internal void Begin() {
            Written.Clear();
            var refusal = RefusalBeforeWrite();
            if (refusal != null) throw new InvalidOperationException(refusal);
            if (File == null) return;
            if (Cleanup.HasPendingEmptyFileCleanup) {
                Cleanup.SaveCleanup();
                return;
            }
            Cleanup.CancelIfModificationsPresent();
            if (Cleanup.RestoreDeletedFile && Cleanup.HasRemovedDependency) Cleanup.RestoreDependency();
            if (File.Modifications.Count != 0) WriteDependency();
            if (PatchOutstanding) WriteScenePatchFile();
        }

        void WriteDependency() {
            try {
                var fresh = storage.ReadModInfo();
                var raised = RaisedDependency(fresh);
                if (raised != null) {
                    storage.WriteModInfo(raised);
                    Written.Add(PatchEditingSession.Metadata);
                }
                InfoText = raised ?? fresh;
            } catch (Exception e) {
                throw new InvalidOperationException($"The patcher dependency was not written: {e.Message}", e);
            }
        }

        void WriteScenePatchFile() {
            try {
                CheckFileOnDisk();
                var text = File.Serialize();
                storage.WriteScenePatchFile(text);
                AdoptSavedText(text);
                VersionRecovery.ClearAfterSave();
                Written.Add(PatchEditingSession.PatchData);
                Cleanup.ResetAfterSave();
            } catch (Exception e) {
                throw new InvalidOperationException($"The scene patch file was not written: {e.Message}", e);
            }
        }

        // Refuses to write over a file that changed on disk, or over an original that a fresh start can't replace.
        void CheckFileOnDisk() {
            if (VersionRecovery.FreshStartPending) {
                VersionRecovery.CheckReplacement();
                return;
            }
            VersionRecovery.CheckFileVersion();
            if (!VersionRecovery.CanSaveForReload) throw new InvalidOperationException(VersionRecovery.SaveRefusal);
        }

        // The Map Editor wrote its native data, which completes the Save.
        internal void CompleteNativeSave() {
            session.History.MarkSaved();
            session.Uncertain = false;
            session.IncompleteOperation = session.History.Unrecovered;
            Written.Add(PatchEditingSession.NativeData);
            LastSave = new SaveReport(Written, Outstanding(false), null);
        }

        internal string Fail(Exception error) {
            var reason = PatcherLog.Reason(error);
            LastSave = new SaveReport(Written, Outstanding(true), reason);
            var completed = SaveReport.CompletedList(Written);
            var outstanding = SaveReport.DisplayList(LastSave.Outstanding);
            return $"{reason.TrimEnd('.')}. Scene Patcher: completed writes: {completed}; outstanding: {outstanding}."
                + " Edits remain in memory. Correct the cause and Save again.";
        }
    }
}
