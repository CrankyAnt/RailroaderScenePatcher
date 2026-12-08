// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.PatchFiles {
    public interface IVersionBackupStorage {
        // Byte-for-byte copy beside the patch file with content verification before overwrite.
        string BackupScenePatchFile();
        bool MatchesPatchBackup(string backup);
        string ReserveVersionBackup();
        string RelativeVersionBackup(string path);
        string BackupScenePatchFile(string path);
        void RemoveVersionBackupIfUnchanged(string path);
        string VersionFingerprint();
        bool VersionBackupExists(string path);
    }
    public enum FileVersionState { None, Changed, Repair }
    internal sealed class PatchFileVersionAndRecovery {
        internal const string ProtectedSuffix = ". The scene patch file is protected from overwrite. "
            + "Correct it outside scene patch editing and click Read again, or click Start fresh to back up and replace it.";
        internal const string MetadataSuffix = ". Scene patch editing and Save of the scene patch file are unavailable. "
            + "Correct Info.json outside scene patch editing and read it again.";
        internal const string InvalidUtf8Message = "The scene patch file is not valid UTF-8 text.";
        internal const string ChangedSinceShown =
            "The file changed while you were choosing a version. " + WindowGuidance.ReviewUpdatedChoice;
        const string Unverified = "Cleanup for this object could not be verified. " + WindowGuidance.RecheckBeforeFileVersion;

        readonly PatchEditingSession session;
        bool versionBackup;
        bool lastVersionBackup;
        string backedVersionFingerprint;
        JToken acceptedContent;
        string backupPreview;
        bool observedMissing;
        string replacementBackup;

        internal PatchFileVersionAndRecovery(PatchEditingSession session) { this.session = session; }
        internal int VersionGeneration { get; private set; }
        internal bool AcceptedVersion { get; private set; }
        internal bool ScenePatchFileProblem { get; set; }
        internal FileVersionState VersionState { get; private set; }
        internal string ObservedVersion { get; private set; }
        internal string VersionMessage { get; private set; }
        internal bool VersionFileMissing => VersionState == FileVersionState.Repair && observedMissing;
        internal ScenePatchFileResult LastVersionApplication { get; private set; }
        internal bool CanSaveForReload => VersionState == FileVersionState.None;
        internal string SaveRefusal => CanSaveForReload ? null : VersionMessage;
        internal string BackupPreview => Backups != null && backupPreview != null ? Backups.RelativeVersionBackup(backupPreview) : null;
        internal bool CanStartFresh => session.Blocked != null && session.Document == null && ScenePatchFileProblem && Backups != null;
        internal IReadOnlyList<ScenePatchFileDiagnostic> ScenePatchFileDiagnostics { get; private set; } =
            Array.Empty<ScenePatchFileDiagnostic>();
        internal ScenePatchFileResult LastReread { get; private set; }
        internal string LastBackup { get; private set; }
        internal bool FreshStartPending => replacementBackup != null;
        IVersionBackupStorage Backups => session.Storage as IVersionBackupStorage;
        internal static ScenePatchFileDiagnostic InvalidUtf8Diagnostic(DecoderFallbackException error) =>
            ScenePatchFileDiagnostic.Create(null, "", InvalidUtf8Message, null, technicalDetail: error.Message);
        internal void SetInvalidUtf8(DecoderFallbackException error) => ScenePatchFileDiagnostics = new[] { InvalidUtf8Diagnostic(error) };
        internal void ClearVersionAcceptance() => (AcceptedVersion, acceptedContent, backupPreview) = (false, null, null);
        internal void ClearAfterImport() {
            ClearVersionAcceptance();
            (VersionState, VersionMessage) = (FileVersionState.None, null);
        }
        internal void ClearAfterSave() {
            ForgetReplacement();
            ClearVersionAcceptance();
            VersionMessage = null;
        }
        void ForgetReplacement() => (replacementBackup, versionBackup, backedVersionFingerprint) = (null, false, null);
        static void Require(bool holds, string refusal) {
            if (!holds) throw new InvalidOperationException(refusal);
        }

        internal string ReadVerifiedFile(string shown, Action onMismatch = null) {
            var text = session.Storage.ReadScenePatchFile();
            if ((Backups != null ? Backups.VersionFingerprint() : text) == shown) return text;
            onMismatch?.Invoke();
            throw new InvalidOperationException(ChangedSinceShown);
        }

        internal string VerifyShownVersion() {
            var shown = ObservedVersion;
            CheckFileVersion();
            if (shown != ObservedVersion) throw new InvalidOperationException(ChangedSinceShown);
            return shown;
        }

        // Updates ScenePatchFileDiagnostics for the read and validates sourceMap.mapId against loaded context.
        internal string Refusal(ScenePatchFile loaded, string text) {
            ScenePatchFileDiagnostics = loaded.Diagnostics;
            if (!loaded.CanWrite) return loaded.Diagnostics[0].Message;
            if (loaded.EditError != null) return loaded.EditError;
            var map = loaded.Root["sourceMap"]["mapId"];
            var message = SceneTargetMapCheck.Problem(session.Scene, (string)map);
            if (message == null) return null;
            var expected = message != SceneTargetMapCheck.Mismatch ? null
                : "The ID of the edited map or one of its map layers, excluding any map patch. Valid IDs: "
                    + String.Join(", ", SceneTargetMapCheck.Valid(session.Scene));
            var mapDiagnostic = ScenePatchFileDiagnostic.Create(text, "sourceMap.mapId", message, expected, map);
            ScenePatchFileDiagnostics = loaded.Diagnostics.Append(mapDiagnostic).ToArray();
            return message;
        }

        internal void CheckFileVersion() {
            if (session.Document == null) return;
            if (lastVersionBackup && LastBackup != null && !Backups.VersionBackupExists(LastBackup))
                (LastBackup, VersionMessage, lastVersionBackup) = (null, null, false);
            if (replacementBackup != null) {
                if (!versionBackup || BackedVersionUnchanged()) return;
                ForgetReplacement();
                ClearVersionAcceptance();
            }
            var previous = VersionState;
            observedMissing = false;
            try {
                var text = ReadObservedVersion();
                if (StillAccepted(text)) return;
                if (session.Saving.ChangedOutside(text)) ShowChangedVersion(text, previous);
                else {
                    // Re-diagnose restored files so stale diagnostics from the damaged version clear.
                    if (previous != FileVersionState.None && text != null)
                        ScenePatchFileDiagnostics = ScenePatchFile.Load(text).Diagnostics;
                    ClearAfterImport();
                    session.Imports.Import = null;
                }
            } catch (Exception e) {
                session.Cleanup.CancelPending();
                VersionState = FileVersionState.Repair;
                session.Imports.Import = null;
                var diagnosis = e is DecoderFallbackException encodingError ? InvalidUtf8Diagnostic(encodingError)
                    : ScenePatchFileDiagnostic.Create(null, "", PatcherLog.Reason(e), "A readable scene patch file");
                ScenePatchFileDiagnostics = new[] { diagnosis };
                VersionMessage = "File needs repair: " + ScenePatchFile.Sentence(diagnosis.Message) + ".";
                if (backupPreview == null && Backups != null) backupPreview = Backups.ReserveVersionBackup();
            }
        }

        bool BackedVersionUnchanged() {
            try { return Backups.VersionFingerprint() == backedVersionFingerprint; }
            catch { return false; }
        }

        // Fingerprints before and after the read catch an edit made while the patcher reads.
        string ReadObservedVersion() {
            var backups = Backups;
            var fingerprint = backups?.VersionFingerprint();
            if (backups != null) ObservedVersion = fingerprint;
            var text = session.Storage.ReadScenePatchFile();
            session.Cleanup.CancelIfFileChanged(text);
            if (backups != null && backups.VersionFingerprint() != fingerprint) {
                ObservedVersion = null;
                throw new InvalidOperationException("The file changed while the patcher read it. Click Refresh to check it again.");
            }
            if (backups == null) ObservedVersion = text;
            observedMissing = text == null && fingerprint == null;
            return text;
        }

        bool StillAccepted(string text) {
            if (!AcceptedVersion) return false;
            if (text == null) return acceptedContent == null;
            try { return PreservingJson.SameContent(PreservingJson.Parse(text).Root, acceptedContent); }
            catch { return false; /* A damaged replacement goes through the diagnostic read. */ }
        }

        void ShowChangedVersion(string text, FileVersionState previous) {
            var refusal = text == null ? "The file no longer exists" : Refusal(ScenePatchFile.Load(text), text);
            if (refusal != null) {
                VersionState = FileVersionState.Repair;
                VersionMessage = "File needs repair: " + ScenePatchFile.Sentence(refusal) + ".";
                if (backupPreview == null && Backups != null) backupPreview = Backups.ReserveVersionBackup();
                session.Imports.Import = null;
                return;
            }
            VersionState = FileVersionState.Changed;
            VersionMessage = (previous == FileVersionState.Repair ? "The file is readable again. " : "")
                + "The scene patch file changed outside scene patch editing. Save won't overwrite it until you choose a version.";
            var import = session.Imports.Import;
            if (import == null || ObservedVersion == import.Fingerprint) return;
            session.Imports.Import = null;
            session.Imports.ImportOutdated = true;
        }

        static Outcome Attempt(Action action) {
            var outcome = new Outcome();
            try {
                action();
                outcome.Applied = true;
            } catch (Exception e) { outcome.Error = PatcherLog.Reason(e); }
            return outcome;
        }

        // Creates a verified backup before accepting repair state, or accepts missing files as an empty baseline.
        internal Outcome KeepEditorVersion() => Attempt(() => {
            var shown = VerifyShownVersion();
            Require(VersionState != FileVersionState.None, "There is no file version to choose");
            if (VersionState == FileVersionState.Repair && shown == null && observedMissing) {
                ClearVersionAcceptance();
                AcceptedVersion = true;
                VersionMessage = "There's no file to back up. The next Save writes the editor version.";
                VersionState = FileVersionState.None;
                return;
            }
            if (VersionState == FileVersionState.Repair) BackUpRepairVersion(shown);
            else {
                acceptedContent = PreservingJson.Parse(ReadVerifiedFile(shown)).Root;
                AcceptedVersion = true;
                VersionMessage = null;
            }
            VersionState = FileVersionState.None;
            session.Imports.Import = null;
        });

        void BackUpRepairVersion(string shown) {
            var backup = Backups;
            Require(backup != null && backupPreview != null, "This storage cannot create a backup of the file");
            string path = null;
            try {
                path = backup.BackupScenePatchFile(backupPreview);
                Require(backup.MatchesPatchBackup(path), "The backup could not be verified");
                Require(backup.VersionFingerprint() == shown,
                    "The file changed while the backup was being written. Review the updated diagnosis before continuing.");
            } catch (Exception error) {
                Exception cleanupError = null;
                try { if (path != null) backup.RemoveVersionBackupIfUnchanged(path); } catch (Exception e) { cleanupError = e; }
                backupPreview = backup.ReserveVersionBackup();
                if (cleanupError == null) throw;
                throw new InvalidOperationException(
                    $"{PatcherLog.Reason(error)} The backup might remain at {path}. {WindowGuidance.DeleteBackup}", error);
            }
            (replacementBackup, versionBackup, backedVersionFingerprint) = (path, true, shown);
            (LastBackup, lastVersionBackup) = (path, true);
            VersionMessage = "Scene Patcher will not change the backup. Delete it when you no longer need it. "
                + "It will be published with the mod while it remains there.";
        }

        // Captures both current and incoming targets, reverts current edits via Commit, then applies file version.
        internal Outcome UseFileVersion() {
            var outcome = new Outcome();
            var snapshots = new List<(object Target, object Snapshot)>();
            var original = session.Document == null ? null : ScenePatchFile.Load(session.Document.Serialize());
            var mutationStarted = false;
            try {
                var shown = VerifyShownVersion();
                Require(VersionState == FileVersionState.Changed, "There is no readable file version to use");
                var text = ReadVerifiedFile(shown);
                var loaded = ScenePatchFile.Load(text);
                var refusal = Refusal(loaded, text);
                if (refusal != null) throw new InvalidOperationException(refusal);
                var scene = session.Scene;
                var engine = session.Engine;
                var context = scene.MapIds.ToArray();
                void Capture(TargetIdentity target, object resolved) {
                    scene.Preflight(resolved);
                    engine.GuardMutation(target, resolved, context, null);
                    if (!snapshots.Any(pair => ReferenceEquals(pair.Target, resolved))) snapshots.Add((resolved, scene.Capture(resolved)));
                }
                foreach (var entry in AppliedEntries()) Capture(entry.Target, entry.Resolved);
                foreach (var item in loaded.Items) {
                    try {
                        var target = TargetIdentity.Parse(item["target"] as JObject);
                        var resolved = engine.ResolveUnique(target);
                        if (!engine.Guards.IsUnsafe(resolved)) Capture(target, resolved);
                    } catch (Exception) { }
                }
                foreach (var entry in AppliedEntries()) {
                    scene.Preflight(entry.Resolved);
                    mutationStarted = true;
                    session.Commits.Commit(entry.Target, entry.Resolved, null, entry.Key, entry.Item, null);
                }
                var current = Backups != null ? Backups.VersionFingerprint() : session.Storage.ReadScenePatchFile();
                Require(current == shown, "The file changed while the choice was being applied. " + WindowGuidance.ReviewUpdatedChoice);
                session.Document = loaded;
                session.Saving.AdoptSavedText(text);
                session.Imports.ResetStartState();
                session.Imports.ClearStepKeys();
                session.Imports.Import = null;
                ClearAfterImport();
                LastVersionApplication = engine.ApplyFileVersion(text, session.ScenePatchFileKey);
                // Reset applied baseline so failures belong to the new entries in the Changes tab.
                session.NotAppliedEntries.Reset(loaded.Modifications);
                VersionGeneration++;
                outcome.Applied = true;
            } catch (Exception e) {
                session.Document = original;
                var unverified = false;
                foreach (var snapshot in mutationStarted ? snapshots : Enumerable.Empty<(object Target, object Snapshot)>()) {
                    var restored = false;
                    try { restored = session.Scene.Restore(snapshot.Target, snapshot.Snapshot); } catch { }
                    if (restored) continue;
                    session.Engine.Guards.SetUnsafe(snapshot.Target, true);
                    unverified = true;
                }
                outcome.Error = PatcherLog.Reason(e)
                    + (unverified ? ". The patcher couldn't verify cleanup. The affected objects stay locked for editing" : "");
            }
            return outcome;
        }

        // Editor entries whose object resolves; unapplied entries changed nothing, so they keep out of snapshot and restore.
        IEnumerable<(string Key, JObject Item, TargetIdentity Target, object Resolved)> AppliedEntries() {
            foreach (var property in session.Document.Modifications.Properties().ToArray()) {
                if (!(property.Value is JObject item)) continue;
                TargetIdentity target;
                object resolved;
                try {
                    ModificationParser.Parse(item, session.ScenePatchFileKey, property.Name);
                    target = TargetIdentity.Parse(item["target"] as JObject);
                    resolved = session.Engine.ResolveUnique(target);
                } catch (InvalidOperationException) { continue; }
                if (session.Engine.Guards.IsUnsafe(resolved)) throw new InvalidOperationException(Unverified);
                if (session.NotAppliedEntries.Of(property.Name) == null) yield return (property.Name, item, target, resolved);
            }
        }

        // Recovery is allowed only before any edits, history changes, or unrecovered native history occur.
        void CheckRecoverable(bool nativeDirty) {
            Require(session.Blocked != null && session.Document == null, "Only a protected scene patch file needs recovery");
            var history = session.History;
            Require(!nativeDirty && !history.ChangedSinceSave && history.Unrecovered == null && !session.Uncertain,
                "Scene patch file recovery is unavailable after map edits have started. "
                    + "Save your map edits and reopen the Map Editor before trying to recover the scene patch file.");
        }

        // Unblocks a protected file after external correction only before any map edits or history changes.
        internal Outcome Reread(bool confirmed, bool nativeDirty = false) => Attempt(() => {
            Require(confirmed, "Confirm the correction before reading the scene patch file again.");
            CheckRecoverable(nativeDirty);
            string text;
            try { text = session.Storage.ReadScenePatchFile(); }
            catch (DecoderFallbackException e) {
                SetInvalidUtf8(e);
                throw new InvalidOperationException(InvalidUtf8Message + " The scene patch file stays protected.");
            }
            Require(text != null,
                "The scene patch file no longer exists. Restore the file and read it again, or reopen the Map Editor to start a new one.");
            var loaded = ScenePatchFile.Load(text);
            var refusal = Refusal(loaded, text);
            if (refusal != null) {
                ScenePatchFileProblem = true;
                throw new InvalidOperationException(ScenePatchFile.Sentence(refusal) + ". The scene patch file stays protected.");
            }
            string metadata;
            try { metadata = session.Storage.ReadModInfo(); }
            catch (Exception e) {
                ScenePatchFileProblem = false;
                throw new InvalidOperationException("The edited mod's Info.json cannot be read. "
                    + ScenePatchFile.Sentence(e.Message) + ". Scene patch editing stays unavailable");
            }
            session.Document = loaded;
            session.Saving.InfoText = metadata;
            session.Saving.AdoptSavedText(text);
            session.Imports.ResetStartState();
            session.Blocked = null;
            // Reset applied baseline before Apply so a failing application cannot leave stale baseline state.
            session.NotAppliedEntries.Reset(loaded.Modifications);
            LastReread = session.Engine.Apply(text, session.ScenePatchFileKey);
        });

        // Replaces an unparseable patch file with a blank document after verifying a byte backup.
        internal Outcome FreshStart(bool confirmed, bool nativeDirty = false) => Attempt(() => {
            Require(confirmed, "The scene patch file is unchanged. To use Fresh start, confirm that you want to remove its contents.");
            CheckRecoverable(nativeDirty);
            Require(ScenePatchFileProblem,
                "Scene patch editing is blocked by Info.json, not by the scene patch file. Correct Info.json and read it again.");
            var recovery = Backups;
            Require(recovery != null, "This storage cannot secure a backup of the original scene patch file");
            Require(ScenePatchFileExists(), "The scene patch file no longer exists. Reopen the Map Editor to start a new one.");
            var backup = recovery.BackupScenePatchFile();
            Require(!String.IsNullOrWhiteSpace(backup) && recovery.MatchesPatchBackup(backup),
                "The patcher couldn't verify the backup, so the original scene patch file stays protected");
            session.Document = ScenePatchFile.Create(PatchEditingSession.SceneTargetMapFor(session.Scene.MapIds));
            session.Imports.ResetStartState();
            session.NotAppliedEntries.Reset(session.Document.Modifications);
            (replacementBackup, LastBackup) = (backup, backup);
            session.Saving.ResetSavedRoot();
            ScenePatchFileDiagnostics = Array.Empty<ScenePatchFileDiagnostic>();
            session.Blocked = null;
        });

        // Non-UTF-8 files still exist on disk even though ReadScenePatchFile throws ArgumentException.
        bool ScenePatchFileExists() {
            try { return session.Storage.ReadScenePatchFile() != null; }
            catch (ArgumentException) { return true; }
        }

        // Fresh start re-verifies backup bytes; version-choice backups rely on fingerprint check after initial verification.
        internal void CheckReplacement() {
            if (versionBackup) {
                Require(Backups.VersionFingerprint() == backedVersionFingerprint,
                    "the file changed after its backup was written. Review the new file version before saving.");
            } else {
                Require(Backups.MatchesPatchBackup(replacementBackup), "the original file or its backup changed after Fresh start. "
                    + "The patcher kept both. Reopen the Map Editor to read the scene patch file again.");
            }
        }
    }
}
