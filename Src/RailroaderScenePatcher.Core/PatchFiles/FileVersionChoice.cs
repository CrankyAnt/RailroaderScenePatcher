// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.PatchFiles;

public interface IVersionBackupStorage {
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

internal enum FileVersionCheckOutcome { Skipped, Clean, Changed, Repair, Failed }

internal readonly struct FileVersionCheckResult {
    internal FileVersionCheckResult(FileVersionCheckOutcome outcome, bool readFile, string? readText) {
        Outcome = outcome;
        ReadFile = readFile;
        ReadText = readText;
    }

    internal FileVersionCheckOutcome Outcome { get; }
    internal bool ReadFile { get; }
    internal string? ReadText { get; }
}

internal sealed class PatchFileVersionAndRecovery {
    internal const string ProtectedSuffix = ". The scene patch file is protected from overwrite. Correct it outside scene patch editing and click Read again, or click Start fresh to back up and replace it.";
    internal const string MetadataSuffix = ". Scene patch editing and Save of the scene patch file are unavailable. Correct Info.json outside scene patch editing and read it again.";
    internal const string InvalidUtf8Message = "The scene patch file is not valid UTF-8 text.";
    internal const string ChangedSinceShown = "The file changed while you were choosing a version. " + WindowGuidance.ReviewUpdatedChoice;

    readonly PatchEngine engine;
    readonly IStorage storage;
    readonly string scenePatchFileKey;
    int versionGeneration;
    bool acceptedVersion, versionBackup, lastVersionBackup, observedMissing, scenePatchFileProblem;
    string? backedVersionFingerprint, backupPreview, observedVersion, replacementBackup;
    JToken? acceptedContent;

    internal PatchFileVersionAndRecovery(PatchEngine engine, IStorage storage, string scenePatchFileKey) {
        this.engine = engine;
        this.storage = storage;
        this.scenePatchFileKey = scenePatchFileKey;
    }

    internal int VersionGeneration => versionGeneration;
    internal bool AcceptedVersion => acceptedVersion;
    internal bool ScenePatchFileProblem { get => scenePatchFileProblem; set => scenePatchFileProblem = value; }
    internal FileVersionState VersionState { get; private set; }
    internal string? ObservedVersion => observedVersion;
    internal string? VersionMessage { get; private set; }
    internal bool VersionFileMissing => VersionState == FileVersionState.Repair && observedMissing;
    internal ScenePatchFileResult? LastVersionApplication { get; private set; }
    internal bool CanSaveForReload => VersionState == FileVersionState.None;
    internal string? SaveRefusal => CanSaveForReload ? null : VersionMessage;
    internal string? BackupPreview => storage is IVersionBackupStorage backup && backupPreview != null ? backup.RelativeVersionBackup(backupPreview) : null;
    internal bool CanStartFresh(bool isBlocked, bool hasDocument) => isBlocked && !hasDocument && scenePatchFileProblem && storage is IVersionBackupStorage;
    internal IReadOnlyList<ScenePatchFileDiagnostic> ScenePatchFileDiagnostics { get; private set; } = Array.Empty<ScenePatchFileDiagnostic>();
    internal ScenePatchFileResult? LastReread { get; private set; }
    internal string? LastBackup { get; private set; }
    internal bool FreshStartPending => replacementBackup != null;

    internal static ScenePatchFileDiagnostic InvalidUtf8Diagnostic(DecoderFallbackException error) =>
        ScenePatchFileDiagnostic.Create(null!, "", InvalidUtf8Message, null!, technicalDetail: error.Message);

    internal void SetInvalidUtf8(DecoderFallbackException error) =>
        ScenePatchFileDiagnostics = new[] { InvalidUtf8Diagnostic(error) };

    internal void ClearVersionAcceptance() { acceptedVersion = false; acceptedContent = null; backupPreview = null; }

    internal void ClearAfterImport() { ClearVersionAcceptance(); VersionState = FileVersionState.None; VersionMessage = null; }

    internal void ClearAfterSave() {
        replacementBackup = null; versionBackup = false; backedVersionFingerprint = null;
        ClearVersionAcceptance(); VersionMessage = null;
    }

    internal string? ReadVerifiedFile(string? shown, Action? onMismatch = null) {
        var text = storage.ReadScenePatchFile();
        if ((storage is IVersionBackupStorage versionStorage ? versionStorage.VersionFingerprint() : text) != shown) {
            onMismatch?.Invoke();
            throw new InvalidOperationException(ChangedSinceShown);
        }
        return text;
    }

    internal string? VerifyShownVersion(Action checkFileVersion) {
        var shown = observedVersion;
        checkFileVersion();
        if (shown != observedVersion) throw new InvalidOperationException(ChangedSinceShown);
        return shown;
    }

    internal string? Refusal(ScenePatchFile loaded, string text) {
        ScenePatchFileDiagnostics = loaded.Diagnostics;
        if (!loaded.CanWrite) return loaded.Diagnostics[0].Message;
        if (loaded.EditError != null) return loaded.EditError;
        var map = loaded.Root["sourceMap"]?["mapId"];
        var message = SceneTargetMapCheck.Problem(engine.Scene, (string)map!);
        if (message == null) return null;
        var expected = message == SceneTargetMapCheck.Mismatch ? "The ID of the edited map or one of its map layers, excluding any map patch. Valid IDs: " + String.Join(", ", SceneTargetMapCheck.Valid(engine.Scene)) : null;
        ScenePatchFileDiagnostics = loaded.Diagnostics.Concat(new[] { ScenePatchFileDiagnostic.Create(text, "sourceMap.mapId", message, expected!, map!) }).ToArray();
        return message;
    }

    internal FileVersionCheckResult CheckFileVersion(bool hasDocument, Func<string?, bool> changedOutside) {
        if (!hasDocument) return new FileVersionCheckResult(FileVersionCheckOutcome.Skipped, false, null);
        if (lastVersionBackup && LastBackup != null && !((IVersionBackupStorage)storage).VersionBackupExists(LastBackup)) {
            LastBackup = null; VersionMessage = null; lastVersionBackup = false;
        }
        if (replacementBackup != null) {
            if (!versionBackup) return new FileVersionCheckResult(FileVersionCheckOutcome.Skipped, false, null);
            try { if (((IVersionBackupStorage)storage).VersionFingerprint() == backedVersionFingerprint) return new FileVersionCheckResult(FileVersionCheckOutcome.Skipped, false, null); } catch { }
            replacementBackup = null; versionBackup = false; backedVersionFingerprint = null; ClearVersionAcceptance();
        }
        var previous = VersionState;
        observedMissing = false;
        try {
            var fingerprint = (storage as IVersionBackupStorage)?.VersionFingerprint();
            if (storage is IVersionBackupStorage) observedVersion = fingerprint;
            var text = storage.ReadScenePatchFile();
            if (storage is IVersionBackupStorage checkedStorage && checkedStorage.VersionFingerprint() != fingerprint) {
                observedVersion = null;
                throw new InvalidOperationException("The file changed while the patcher read it. Click Refresh to check it again.");
            }
            if (!(storage is IVersionBackupStorage)) observedVersion = text;
            observedMissing = text == null && fingerprint == null;
            if (acceptedVersion && text == null && acceptedContent == null) return new FileVersionCheckResult(FileVersionCheckOutcome.Skipped, true, text);
            if (acceptedVersion && text != null) {
                try { if (PreservingJson.SameContent(PreservingJson.Parse(text).Root, acceptedContent!)) return new FileVersionCheckResult(FileVersionCheckOutcome.Skipped, true, text); }
                catch { }
            }
            if (!changedOutside(text)) {
                if (previous != FileVersionState.None && text != null) ScenePatchFileDiagnostics = ScenePatchFile.Load(text).Diagnostics;
                VersionState = FileVersionState.None; VersionMessage = null; ClearVersionAcceptance();
                return new FileVersionCheckResult(FileVersionCheckOutcome.Clean, true, text);
            }
            var loaded = text == null ? null : ScenePatchFile.Load(text);
            var refusal = loaded == null ? "The file no longer exists" : Refusal(loaded, text!);
            VersionState = refusal == null ? FileVersionState.Changed : FileVersionState.Repair;
            VersionMessage = refusal == null ? (previous == FileVersionState.Repair ? "The file is readable again. " : "") + "The scene patch file changed outside scene patch editing. Save won't overwrite it until you choose a version."
                : "File needs repair: " + ScenePatchFile.Sentence(refusal) + ".";
            if (VersionState == FileVersionState.Repair && backupPreview == null && storage is IVersionBackupStorage backup) backupPreview = backup.ReserveVersionBackup();
            return new FileVersionCheckResult(VersionState == FileVersionState.Repair ? FileVersionCheckOutcome.Repair : FileVersionCheckOutcome.Changed, true, text);
        } catch (Exception e) {
            VersionState = FileVersionState.Repair;
            var diagnosis = e is DecoderFallbackException encodingError ? InvalidUtf8Diagnostic(encodingError)
                : ScenePatchFileDiagnostic.Create(null!, "", PatcherLog.Reason(e), "A readable scene patch file");
            ScenePatchFileDiagnostics = new[] { diagnosis };
            VersionMessage = "File needs repair: " + ScenePatchFile.Sentence(diagnosis.Message) + ".";
            if (backupPreview == null && storage is IVersionBackupStorage backup) backupPreview = backup.ReserveVersionBackup();
            return new FileVersionCheckResult(FileVersionCheckOutcome.Failed, false, null);
        }
    }

    internal Outcome KeepEditorVersion(Action checkFileVersion) {
        var outcome = new Outcome();
        try {
            var shown = VerifyShownVersion(checkFileVersion);
            if (VersionState == FileVersionState.None) throw new InvalidOperationException("There is no file version to choose");
            if (VersionState == FileVersionState.Repair) {
                if (shown == null && observedMissing) {
                    acceptedVersion = true; acceptedContent = null; backupPreview = null;
                    VersionMessage = "There's no file to back up. The next Save writes the editor version.";
                    VersionState = FileVersionState.None; outcome.Applied = true;
                    return outcome;
                }
                if (!(storage is IVersionBackupStorage backup) || backupPreview == null) throw new InvalidOperationException("This storage cannot create a backup of the file");
                string? path = null;
                try {
                    path = backup.BackupScenePatchFile(backupPreview);
                    if (!backup.MatchesPatchBackup(path)) throw new InvalidOperationException("The backup could not be verified");
                    if (backup.VersionFingerprint() != shown) throw new InvalidOperationException("The file changed while the backup was being written. Review the updated diagnosis before continuing.");
                } catch (Exception error) {
                    Exception? cleanupError = null;
                    if (path != null) { try { backup.RemoveVersionBackupIfUnchanged(path); } catch (Exception e) { cleanupError = e; } }
                    backupPreview = backup.ReserveVersionBackup();
                    if (cleanupError != null) throw new InvalidOperationException(PatcherLog.Reason(error) + " The backup might remain at " + path + ". " + WindowGuidance.DeleteBackup, error);
                    throw;
                }
                replacementBackup = path; versionBackup = true; backedVersionFingerprint = shown; LastBackup = path; lastVersionBackup = true;
                VersionMessage = "Scene Patcher will not change the backup. Delete it when you no longer need it. It will be published with the mod while it remains there.";
            } else {
                var text = ReadVerifiedFile(shown);
                acceptedContent = PreservingJson.Parse(text!).Root; acceptedVersion = true;
                VersionMessage = null;
            }
            VersionState = FileVersionState.None; outcome.Applied = true;
        } catch (Exception e) { outcome.Error = PatcherLog.Reason(e); }
        return outcome;
    }

    internal Outcome UseFileVersion(ScenePatchFile? document, Action checkFileVersion, Func<string, bool> isNotApplied, Action<TargetIdentity, object, string, JObject> revertEntry, Action<ScenePatchFile, string> adoptFile, Action<ScenePatchFile?> restoreDocument) {
        var outcome = new Outcome();
        var snapshots = new List<(object Target, object Snapshot)>();
        var original = document == null ? null : ScenePatchFile.Load(document.Serialize());
        var mutationStarted = false;
        try {
            var shown = VerifyShownVersion(checkFileVersion);
            if (VersionState != FileVersionState.Changed) throw new InvalidOperationException("There is no readable file version to use");
            var text = ReadVerifiedFile(shown);
            var loaded = ScenePatchFile.Load(text!);
            var refusal = Refusal(loaded, text!);
            if (refusal != null) throw new InvalidOperationException(refusal);
            var scene = engine.Scene;
            var context = scene.MapIds.ToArray();
            void Capture(TargetIdentity target, object resolved) {
                scene.Preflight(resolved);
                engine.GuardMutation(target, resolved, context, null!);
                if (!snapshots.Any(pair => ReferenceEquals(pair.Target, resolved))) snapshots.Add((resolved, scene.Capture(resolved)));
            }
            foreach (var item in document!.Items) {
                try { PatchEngine.Parse(item, scenePatchFileKey, ScenePatchFile.Key(item)); } catch (InvalidOperationException) { continue; }
                TargetIdentity target; object resolved;
                try { target = PatchEngine.ParseTarget((item["target"] as JObject)!); resolved = engine.ResolveUnique(target); }
                catch (InvalidOperationException) { continue; }
                if (engine.IsUnsafe(resolved)) throw new InvalidOperationException("Cleanup for this object could not be verified. " + WindowGuidance.RecheckBeforeFileVersion);
                if (isNotApplied(ScenePatchFile.Key(item))) continue;
                Capture(target, resolved);
            }
            foreach (var item in loaded.Items) {
                try {
                    var target = PatchEngine.ParseTarget((item["target"] as JObject)!);
                    var resolved = engine.ResolveUnique(target);
                    if (engine.IsUnsafe(resolved)) continue;
                    Capture(target, resolved);
                } catch (Exception) { }
            }
            foreach (var property in document.Modifications.Properties().ToArray()) {
                if (!(property.Value is JObject item)) continue;
                try { PatchEngine.Parse(item, scenePatchFileKey, property.Name); } catch (InvalidOperationException) { continue; }
                TargetIdentity target; object resolved;
                try { target = PatchEngine.ParseTarget((item["target"] as JObject)!); resolved = engine.ResolveUnique(target); }
                catch (InvalidOperationException) { continue; }
                if (engine.IsUnsafe(resolved)) throw new InvalidOperationException("Cleanup for this object could not be verified. " + WindowGuidance.RecheckBeforeFileVersion);
                if (isNotApplied(property.Name)) continue;
                scene.Preflight(resolved);
                mutationStarted = true;
                revertEntry(target, resolved, property.Name, item);
            }
            if ((storage is IVersionBackupStorage finalStorage ? finalStorage.VersionFingerprint() : storage.ReadScenePatchFile()) != shown)
                throw new InvalidOperationException("The file changed while the choice was being applied. " + WindowGuidance.ReviewUpdatedChoice);
            ClearAfterImport();
            adoptFile(loaded, text!);
            LastVersionApplication = engine.ApplyFileVersion(text!, scenePatchFileKey);
            versionGeneration++;
            outcome.Applied = true;
        } catch (Exception e) {
            restoreDocument(original);
            var unverified = false;
            foreach (var snapshot in mutationStarted ? snapshots : Enumerable.Empty<(object Target, object Snapshot)>()) {
                var restored = false;
                try { restored = engine.Scene.Restore(snapshot.Target, snapshot.Snapshot); } catch { }
                if (!restored) { engine.SetUnsafe(snapshot.Target, true); unverified = true; }
            }
            outcome.Error = PatcherLog.Reason(e) + (unverified ? ". The patcher couldn't verify cleanup. The affected objects stay locked for editing" : "");
        }
        return outcome;
    }

    static void CheckRecoverable(bool isBlocked, bool hasDocument, bool hasMapEdits) {
        if (!isBlocked || hasDocument) throw new InvalidOperationException("Only a protected scene patch file needs recovery");
        if (hasMapEdits)
            throw new InvalidOperationException("Scene patch file recovery is unavailable after map edits have started. Save your map edits and reopen the Map Editor before trying to recover the scene patch file.");
    }

    internal Outcome Reread(bool confirmed, bool isBlocked, bool hasDocument, bool hasMapEdits, Action<ScenePatchFile, string, string?> adoptRecovered) {
        var outcome = new Outcome();
        try {
            if (!confirmed) throw new InvalidOperationException("Confirm the correction before reading the scene patch file again.");
            CheckRecoverable(isBlocked, hasDocument, hasMapEdits);
            string? text;
            try { text = storage.ReadScenePatchFile(); }
            catch (DecoderFallbackException e) {
                SetInvalidUtf8(e);
                throw new InvalidOperationException(InvalidUtf8Message + " The scene patch file stays protected.");
            }
            if (text == null) throw new InvalidOperationException("The scene patch file no longer exists. Restore the file and read it again, or reopen the Map Editor to start a new one.");
            var loaded = ScenePatchFile.Load(text);
            var refusal = Refusal(loaded, text);
            if (refusal != null) { scenePatchFileProblem = true; throw new InvalidOperationException(ScenePatchFile.Sentence(refusal) + ". The scene patch file stays protected."); }
            string? metadata;
            try { metadata = storage.ReadModInfo(); }
            catch (Exception e) { scenePatchFileProblem = false; throw new InvalidOperationException("The edited mod's Info.json cannot be read. " + ScenePatchFile.Sentence(e.Message) + ". Scene patch editing stays unavailable"); }
            adoptRecovered(loaded, text, metadata);
            LastReread = engine.Apply(text, scenePatchFileKey);
            outcome.Applied = true;
        } catch (Exception e) { outcome.Error = PatcherLog.Reason(e); }
        return outcome;
    }

    internal Outcome FreshStart(bool confirmed, bool isBlocked, bool hasDocument, bool hasMapEdits, Action<ScenePatchFile> adoptFresh) {
        var outcome = new Outcome();
        try {
            if (!confirmed) throw new InvalidOperationException("The scene patch file is unchanged. To use Fresh start, confirm that you want to remove its contents.");
            CheckRecoverable(isBlocked, hasDocument, hasMapEdits);
            if (!scenePatchFileProblem) throw new InvalidOperationException("Scene patch editing is blocked by Info.json, not by the scene patch file. Correct Info.json and read it again.");
            if (!(storage is IVersionBackupStorage recovery)) throw new InvalidOperationException("This storage cannot secure a backup of the original scene patch file");
            if (!ScenePatchFileExists()) throw new InvalidOperationException("The scene patch file no longer exists. Reopen the Map Editor to start a new one.");
            var backup = recovery.BackupScenePatchFile();
            if (String.IsNullOrWhiteSpace(backup) || !recovery.MatchesPatchBackup(backup)) throw new InvalidOperationException("The patcher couldn't verify the backup, so the original scene patch file stays protected");
            var fresh = ScenePatchFile.Create(PatchEditingSession.SceneTargetMapFor(engine.Scene.MapIds));
            replacementBackup = backup; LastBackup = backup;
            ScenePatchFileDiagnostics = Array.Empty<ScenePatchFileDiagnostic>();
            adoptFresh(fresh);
            outcome.Applied = true;
        } catch (Exception e) { outcome.Error = PatcherLog.Reason(e); }
        return outcome;
    }

    bool ScenePatchFileExists() {
        try { return storage.ReadScenePatchFile() != null; }
        catch (ArgumentException) { return true; }
    }

    internal void CheckReplacement() {
        if (versionBackup) {
            if (((IVersionBackupStorage)storage).VersionFingerprint() != backedVersionFingerprint)
                throw new InvalidOperationException("the file changed after its backup was written. Review the new file version before saving.");
            return;
        }
        if (!((IVersionBackupStorage)storage).MatchesPatchBackup(replacementBackup!))
            throw new InvalidOperationException("the original file or its backup changed after Fresh start. The patcher kept both. Reopen the Map Editor to read the scene patch file again.");
    }
}
