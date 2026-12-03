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
        internal const string ProtectedSuffix = ". The scene patch file is protected from overwrite. Correct it outside scene patch editing and read it again, or start fresh behind a backup of the original.";
        internal const string MetadataSuffix = ". Scene patch editing and Save of the scene patch file are unavailable. Correct Info.json outside scene patch editing and read it again.";
        internal const string InvalidUtf8Message = "The scene patch file is not valid UTF-8 text.";
        internal const string ChangedSinceShown = "The file changed after the version choice was shown. " + WindowGuidance.ReviewUpdatedChoice;

        readonly PatchEditingSession session;
        int versionGeneration;
        bool acceptedVersion;
        bool versionBackup;
        bool lastVersionBackup;
        string backedVersionFingerprint;
        JToken acceptedContent;
        string backupPreview;
        string observedVersion;
        bool observedMissing;
        bool scenePatchFileProblem;
        string replacementBackup;

        internal PatchFileVersionAndRecovery(PatchEditingSession session) { this.session = session; }

        internal int VersionGeneration => versionGeneration;
        internal bool AcceptedVersion => acceptedVersion;
        internal bool ScenePatchFileProblem { get => scenePatchFileProblem; set => scenePatchFileProblem = value; }
        internal FileVersionState VersionState { get; private set; }
        internal string ObservedVersion => observedVersion;
        internal string VersionMessage { get; private set; }
        internal bool VersionFileMissing => VersionState == FileVersionState.Repair && observedMissing;
        internal ScenePatchFileResult LastVersionApplication { get; private set; }
        internal bool CanSaveForReload => VersionState == FileVersionState.None;
        internal string SaveRefusal => CanSaveForReload ? null : VersionMessage;
        internal string BackupPreview => session.Storage is IVersionBackupStorage backup && backupPreview != null ? backup.RelativeVersionBackup(backupPreview) : null;
        internal bool CanStartFresh => session.Blocked != null && session.Document == null && scenePatchFileProblem && session.Storage is IVersionBackupStorage;
        internal IReadOnlyList<ScenePatchFileDiagnostic> ScenePatchFileDiagnostics { get; private set; } = Array.Empty<ScenePatchFileDiagnostic>();
        internal ScenePatchFileResult LastReread { get; private set; }
        internal string LastBackup { get; private set; }
        internal bool FreshStartPending => replacementBackup != null;

        internal static ScenePatchFileDiagnostic InvalidUtf8Diagnostic(DecoderFallbackException error) =>
            ScenePatchFileDiagnostic.Create(null, "", InvalidUtf8Message, null, technicalDetail: error.Message);

        internal void SetInvalidUtf8(DecoderFallbackException error) =>
            ScenePatchFileDiagnostics = new[] { InvalidUtf8Diagnostic(error) };

        internal void ClearVersionAcceptance() { acceptedVersion = false; acceptedContent = null; backupPreview = null; }

        internal void ClearAfterImport() { ClearVersionAcceptance(); VersionState = FileVersionState.None; VersionMessage = null; }

        internal void ClearAfterSave() {
            replacementBackup = null; versionBackup = false; backedVersionFingerprint = null;
            ClearVersionAcceptance(); VersionMessage = null;
        }

        internal string ReadVerifiedFile(string shown, Action onMismatch = null) {
            var text = session.Storage.ReadScenePatchFile();
            if ((session.Storage is IVersionBackupStorage versionStorage ? versionStorage.VersionFingerprint() : text) != shown) {
                onMismatch?.Invoke();
                throw new InvalidOperationException(ChangedSinceShown);
            }
            return text;
        }

        internal string VerifyShownVersion() {
            var shown = observedVersion;
            CheckFileVersion();
            if (shown != observedVersion) throw new InvalidOperationException(ChangedSinceShown);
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
            var expected = message == SceneTargetMapCheck.Mismatch ? "The ID of the edited map or one of its map layers, excluding any map patch. Valid IDs: " + String.Join(", ", SceneTargetMapCheck.Valid(session.Scene))
                : null;
            ScenePatchFileDiagnostics = loaded.Diagnostics.Concat(new[] { ScenePatchFileDiagnostic.Create(text, "sourceMap.mapId", message, expected, map) }).ToArray();
            return message;
        }

        internal void CheckFileVersion() {
            if (session.Document == null) return;
            var storage = session.Storage;
            if (lastVersionBackup && LastBackup != null && !((IVersionBackupStorage)storage).VersionBackupExists(LastBackup)) {
                LastBackup = null; VersionMessage = null; lastVersionBackup = false;
            }
            if (replacementBackup != null) {
                if (!versionBackup) return;
                try { if (((IVersionBackupStorage)storage).VersionFingerprint() == backedVersionFingerprint) return; } catch { }
                replacementBackup = null; versionBackup = false; backedVersionFingerprint = null; ClearVersionAcceptance();
            }
            var previous = VersionState;
            observedMissing = false;
            try {
                // Verify fingerprint before and after reading to detect concurrent edits mid-read.
                var fingerprint = (storage as IVersionBackupStorage)?.VersionFingerprint();
                if (storage is IVersionBackupStorage) observedVersion = fingerprint;
                var text = storage.ReadScenePatchFile();
                session.Cleanup.CancelIfFileChanged(text);
                if (storage is IVersionBackupStorage checkedStorage && checkedStorage.VersionFingerprint() != fingerprint) {
                    observedVersion = null;
                    throw new InvalidOperationException("The file changed while it was being read. Refresh to check it again.");
                }
                if (!(storage is IVersionBackupStorage)) observedVersion = text;
                observedMissing = text == null && fingerprint == null;
                if (acceptedVersion && text == null && acceptedContent == null) return;
                if (acceptedVersion && text != null) {
                    try { if (PreservingJson.SameContent(PreservingJson.Parse(text).Root, acceptedContent)) return; }
                    catch { /* A damaged replacement goes through the diagnostic read below. */ }
                }
                if (!session.ChangedOutside(text)) {
                    // Re-diagnose restored files so stale diagnostics from the damaged version clear.
                    if (previous != FileVersionState.None && text != null) ScenePatchFileDiagnostics = ScenePatchFile.Load(text).Diagnostics;
                    VersionState = FileVersionState.None; VersionMessage = null; ClearVersionAcceptance(); session.Imports.Import = null; return;
                }
                var loaded = text == null ? null : ScenePatchFile.Load(text);
                var refusal = loaded == null ? "The file no longer exists" : Refusal(loaded, text);
                VersionState = refusal == null ? FileVersionState.Changed : FileVersionState.Repair;
                VersionMessage = refusal == null ? (previous == FileVersionState.Repair ? "The file is readable again. " : "") + "The scene patch file changed outside scene patch editing. Save won't overwrite it until you choose a version."
                    : "File needs repair: " + ScenePatchFile.Sentence(refusal) + ".";
                if (VersionState == FileVersionState.Repair && backupPreview == null && storage is IVersionBackupStorage backup) backupPreview = backup.ReserveVersionBackup();
                if (VersionState == FileVersionState.Repair) session.Imports.Import = null;
                else if (session.Imports.Import != null && observedVersion != session.Imports.Import.Fingerprint) { session.Imports.Import = null; session.Imports.ImportOutdated = true; }
            } catch (Exception e) {
                session.Cleanup.CancelPending();
                VersionState = FileVersionState.Repair; session.Imports.Import = null;
                var diagnosis = e is DecoderFallbackException encodingError ? InvalidUtf8Diagnostic(encodingError)
                    : ScenePatchFileDiagnostic.Create(null, "", PatcherLog.Reason(e), "A readable scene patch file");
                ScenePatchFileDiagnostics = new[] { diagnosis };
                VersionMessage = "File needs repair: " + ScenePatchFile.Sentence(diagnosis.Message) + ".";
                if (backupPreview == null && storage is IVersionBackupStorage backup) backupPreview = backup.ReserveVersionBackup();
            }
        }

        // Creates a verified backup before accepting repair state, or accepts missing files as an empty baseline.
        internal Outcome KeepEditorVersion() {
            var outcome = new Outcome();
            try {
                var shown = VerifyShownVersion();
                if (VersionState == FileVersionState.None) throw new InvalidOperationException("There is no file version to choose");
                if (VersionState == FileVersionState.Repair) {
                    if (shown == null && observedMissing) {
                        acceptedVersion = true; acceptedContent = null; backupPreview = null;
                        VersionMessage = "There is no file to back up. The next Save writes the editor version.";
                        VersionState = FileVersionState.None; outcome.Applied = true;
                        return outcome;
                    }
                    if (!(session.Storage is IVersionBackupStorage backup) || backupPreview == null) throw new InvalidOperationException("This storage cannot create a backup of the file");
                    string path = null;
                    try {
                        path = backup.BackupScenePatchFile(backupPreview);
                        if (!backup.MatchesPatchBackup(path)) throw new InvalidOperationException("The backup could not be verified");
                        if (backup.VersionFingerprint() != shown) throw new InvalidOperationException("The file changed while the backup was being written. Review the updated diagnosis before continuing.");
                    } catch (Exception error) {
                        Exception cleanupError = null;
                        if (path != null) { try { backup.RemoveVersionBackupIfUnchanged(path); } catch (Exception e) { cleanupError = e; } }
                        backupPreview = backup.ReserveVersionBackup();
                        if (cleanupError != null) throw new InvalidOperationException(PatcherLog.Reason(error) + " The backup might remain at " + path + ". " + WindowGuidance.DeleteBackup, error);
                        throw;
                    }
                    replacementBackup = path; versionBackup = true; backedVersionFingerprint = shown; LastBackup = path; lastVersionBackup = true;
                    VersionMessage = "Scene Patcher will not change the backup. Delete it when you no longer need it. It will be published with the mod while it remains there.";
                } else {
                    var text = ReadVerifiedFile(shown);
                    acceptedContent = PreservingJson.Parse(text).Root; acceptedVersion = true;
                    VersionMessage = null;
                }
                VersionState = FileVersionState.None; session.Imports.Import = null; outcome.Applied = true;
            } catch (Exception e) { outcome.Error = PatcherLog.Reason(e); }
            return outcome;
        }

        // Captures both current and incoming targets, reverts current edits via Commit, then applies file version.
        internal Outcome UseFileVersion() {
            var outcome = new Outcome();
            var snapshots = new List<Tuple<object, object>>();
            var original = session.Document == null ? null : ScenePatchFile.Load(session.Document.Serialize());
            var mutationStarted = false;
            try {
                var shown = VerifyShownVersion();
                if (VersionState != FileVersionState.Changed) throw new InvalidOperationException("There is no readable file version to use");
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
                    if (!snapshots.Any(pair => ReferenceEquals(pair.Item1, resolved))) snapshots.Add(Tuple.Create(resolved, scene.Capture(resolved)));
                }
                foreach (var item in session.Document.Items) {
                    try { PatchEngine.Parse(item, session.ScenePatchFileKey, ScenePatchFile.Key(item)); } catch (InvalidOperationException) { continue; }
                    TargetIdentity target; object resolved;
                    try { target = PatchEngine.ParseTarget(item["target"] as JObject); resolved = engine.ResolveUnique(target); }
                    catch (InvalidOperationException) { continue; }
                    if (engine.IsUnsafe(resolved)) throw new InvalidOperationException("Cleanup for this object could not be verified. " + WindowGuidance.RecheckBeforeFileVersion);
                    // Unapplied modifications changed nothing, so skip snapshot/restore to keep them isolated.
                    if (session.NotAppliedOf(ScenePatchFile.Key(item)) != null) continue;
                    Capture(target, resolved);
                }
                foreach (var item in loaded.Items) {
                    try {
                        var target = PatchEngine.ParseTarget(item["target"] as JObject);
                        var resolved = engine.ResolveUnique(target);
                        if (engine.IsUnsafe(resolved)) continue;
                        Capture(target, resolved);
                    } catch (Exception) { }
                }
                foreach (var property in session.Document.Modifications.Properties().ToArray()) {
                    var item = property.Value as JObject;
                    if (item == null) continue;
                    try { PatchEngine.Parse(item, session.ScenePatchFileKey, property.Name); } catch (InvalidOperationException) { continue; }
                    TargetIdentity target; object resolved;
                    try { target = PatchEngine.ParseTarget(item["target"] as JObject); resolved = engine.ResolveUnique(target); }
                    catch (InvalidOperationException) { continue; }
                    if (engine.IsUnsafe(resolved)) throw new InvalidOperationException("Cleanup for this object could not be verified. " + WindowGuidance.RecheckBeforeFileVersion);
                    if (session.NotAppliedOf(property.Name) != null) continue;
                    scene.Preflight(resolved);
                    mutationStarted = true;
                    session.Commit(target, resolved, null, property.Name, item, null);
                }
                if ((session.Storage is IVersionBackupStorage finalStorage ? finalStorage.VersionFingerprint() : session.Storage.ReadScenePatchFile()) != shown)
                    throw new InvalidOperationException("The file changed while the choice was being applied. " + WindowGuidance.ReviewUpdatedChoice);
                session.Document = loaded; session.AdoptSavedText(text);
                session.Imports.ResetStartState(); session.Imports.ClearStepKeys(); session.Imports.Import = null;
                ClearAfterImport();
                LastVersionApplication = engine.ApplyFileVersion(text, session.ScenePatchFileKey);
                // Reset applied baseline so failures belong to the new entries in the Changes tab.
                session.ResetApplied(loaded.Modifications);
                versionGeneration++;
                outcome.Applied = true;
            } catch (Exception e) {
                session.Document = original;
                var unverified = false;
                foreach (var snapshot in mutationStarted ? snapshots : Enumerable.Empty<Tuple<object, object>>()) {
                    var restored = false;
                    try { restored = session.Scene.Restore(snapshot.Item1, snapshot.Item2); } catch { }
                    if (!restored) { session.Engine.SetUnsafe(snapshot.Item1, true); unverified = true; }
                }
                outcome.Error = PatcherLog.Reason(e) + (unverified ? ". Could not verify cleanup. Affected targets remain guarded" : "");
            }
            return outcome;
        }

        // Recovery is allowed only before any edits, history changes, or unrecovered native history occur.
        void CheckRecoverable(bool nativeDirty) {
            if (session.Blocked == null || session.Document != null) throw new InvalidOperationException("The scene patch file is not protected; recovery is only for a protected scene patch file");
            if (nativeDirty || session.Identity.Current != session.SavedIdentity || session.Unrecovered != null || session.Uncertain)
                throw new InvalidOperationException("Scene patch file recovery is unavailable after map edits have started. Save your map edits and reopen the Map Editor before trying to recover the scene patch file.");
        }

        // Unblocks a protected file after external correction only before any map edits or history changes.
        internal Outcome Reread(bool confirmed, bool nativeDirty = false) {
            var outcome = new Outcome();
            try {
                if (!confirmed) throw new InvalidOperationException("Reading the outside correction wasn't confirmed. Confirm the outside correction before reading the scene patch file again.");
                CheckRecoverable(nativeDirty);
                string text;
                try { text = session.Storage.ReadScenePatchFile(); }
                catch (DecoderFallbackException e) {
                    SetInvalidUtf8(e);
                    throw new InvalidOperationException(InvalidUtf8Message + " The scene patch file stays protected.");
                }
                if (text == null) throw new InvalidOperationException("The scene patch file no longer exists. Restore the file and read it again, or reopen the Map Editor to start a new one.");
                var loaded = ScenePatchFile.Load(text);
                var refusal = Refusal(loaded, text);
                if (refusal != null) { scenePatchFileProblem = true; throw new InvalidOperationException(ScenePatchFile.Sentence(refusal) + ". The scene patch file stays protected."); }
                string metadata;
                try { metadata = session.Storage.ReadModInfo(); }
                catch (Exception e) { scenePatchFileProblem = false; throw new InvalidOperationException("The edited mod's Info.json cannot be read. " + ScenePatchFile.Sentence(e.Message) + ". Scene patch editing stays unavailable"); }
                session.Document = loaded; session.InfoText = metadata; session.AdoptSavedText(text); session.Imports.ResetStartState();
                session.BlockedReason = null;
                // Reset applied baseline before Apply so a failing application cannot leave stale baseline state.
                session.ResetApplied(loaded.Modifications);
                LastReread = session.Engine.Apply(text, session.ScenePatchFileKey);
                outcome.Applied = true;
            } catch (Exception e) { outcome.Error = PatcherLog.Reason(e); }
            return outcome;
        }

        // Replaces an unparseable patch file with a blank document after verifying a byte backup.
        internal Outcome FreshStart(bool confirmed, bool nativeDirty = false) {
            var outcome = new Outcome();
            try {
                if (!confirmed) throw new InvalidOperationException("Fresh start wasn't confirmed; the scene patch file is unchanged. Confirm that fresh start removes all content of the scene patch file.");
                CheckRecoverable(nativeDirty);
                if (!scenePatchFileProblem) throw new InvalidOperationException("Scene patch editing is blocked by Info.json, not by the scene patch file. Correct Info.json and read it again.");
                if (!(session.Storage is IVersionBackupStorage recovery)) throw new InvalidOperationException("This storage cannot secure a backup of the original scene patch file");
                if (!ScenePatchFileExists()) throw new InvalidOperationException("The scene patch file no longer exists. Reopen the Map Editor to start a new one.");
                var backup = recovery.BackupScenePatchFile();
                if (String.IsNullOrWhiteSpace(backup) || !recovery.MatchesPatchBackup(backup)) throw new InvalidOperationException("The backup of the original scene patch file could not be verified; the original stays protected");
                session.Document = ScenePatchFile.Create(PatchEditingSession.SceneTargetMapFor(session.Scene.MapIds));
                session.Imports.ResetStartState(); session.ResetApplied(session.Document.Modifications);
                replacementBackup = backup; LastBackup = backup; session.ResetSavedRoot();
                ScenePatchFileDiagnostics = Array.Empty<ScenePatchFileDiagnostic>();
                session.BlockedReason = null;
                outcome.Applied = true;
            } catch (Exception e) { outcome.Error = PatcherLog.Reason(e); }
            return outcome;
        }

        // Non-UTF-8 files still exist on disk even though ReadScenePatchFile throws ArgumentException.
        bool ScenePatchFileExists() {
            try { return session.Storage.ReadScenePatchFile() != null; }
            catch (ArgumentException) { return true; }
        }

        // Fresh start re-verifies backup bytes; version-choice backups rely on fingerprint check after initial verification.
        internal void CheckReplacement() {
            if (versionBackup) {
                if (((IVersionBackupStorage)session.Storage).VersionFingerprint() != backedVersionFingerprint)
                    throw new InvalidOperationException("the file changed after its backup was written. Review the new file version before saving.");
                return;
            }
            if (!((IVersionBackupStorage)session.Storage).MatchesPatchBackup(replacementBackup))
                throw new InvalidOperationException("the original scene patch file or its backup changed after fresh start. Both are kept. Reopen the Map Editor to read the scene patch file again.");
        }
    }
}
