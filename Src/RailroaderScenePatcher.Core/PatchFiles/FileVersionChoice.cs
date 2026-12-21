// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.PatchFiles;

public interface IVersionBackupStorage
{
    bool MatchesPatchBackup(string backup);
    string ReserveVersionBackup();
    string RelativeVersionBackup(string path);
    void BackupScenePatchFile(string path);
    string? VersionFingerprint();
    bool VersionBackupExists(string path);
}

public enum FileVersionState
{
    None,
    Changed,
    Repair,
}

internal enum FileVersionCheckOutcome
{
    Skipped,
    Clean,
    Changed,
    Repair,
    Failed,
}

internal sealed class PatchFileVersionAndRecovery(PatchEngine engine, IStorage storage, string scenePatchFileKey)
{
    sealed class FileRefusal(string message) : InvalidOperationException(message);

    static void Refused(Outcome outcome, Exception error, string guidance)
    {
        outcome.Error = PatcherLog.Reason(error);
        outcome.Notice ??= error is FileRefusal ? error.Message : guidance;
        PatcherLog.Debug(() => "Scene patch file recovery: " + outcome.Error);
    }

    internal const string ProtectedState = ". The scene patch file is protected from overwrite.";
    internal const string ProtectedGuidance =
        " Correct it outside Scene Patcher and click Read again, or click Start fresh to back up and replace it.";
    internal const string MetadataState = ". You can't edit or save the scene patch file.";
    internal const string MetadataGuidance = " Correct Info.json outside Scene Patcher and read it again.";
    internal const string InvalidUtf8Message = "The scene patch file is not valid UTF-8 text.";
    internal const string ChangedSinceShown =
        "The file changed while you were choosing a version. " + WindowGuidance.ReviewUpdatedChoice;

    int versionGeneration;
    bool acceptedVersion,
        versionBackup,
        lastVersionBackup,
        observedMissing,
        scenePatchFileProblem;
    string? backedVersionFingerprint,
        backupPreview,
        observedVersion,
        replacementBackup;
    JToken? acceptedContent;

    internal int VersionGeneration => versionGeneration;
    internal bool AcceptedVersion => acceptedVersion;
    internal bool ScenePatchFileProblem
    {
        get => scenePatchFileProblem;
        set => scenePatchFileProblem = value;
    }
    internal FileVersionState VersionState { get; private set; }
    internal string? ObservedVersion => observedVersion;
    internal string? VersionMessage { get; private set; }
    internal bool VersionFileMissing => VersionState == FileVersionState.Repair && observedMissing;
    internal ScenePatchFileResult? LastVersionApplication { get; private set; }
    internal bool CanSaveForReload => VersionState == FileVersionState.None;
    internal string? SaveRefusal => CanSaveForReload ? null : VersionMessage;
    internal string? BackupPreview =>
        storage is IVersionBackupStorage backup && backupPreview != null
            ? backup.RelativeVersionBackup(backupPreview)
            : null;

    internal bool CanStartFresh(bool isBlocked, bool hasDocument) =>
        isBlocked && !hasDocument && scenePatchFileProblem && storage is IVersionBackupStorage;

    internal IReadOnlyList<ScenePatchFileDiagnostic> ScenePatchFileDiagnostics { get; private set; } =
        Array.Empty<ScenePatchFileDiagnostic>();
    internal ScenePatchFileResult? LastReread { get; private set; }
    internal string? LastBackup { get; private set; }
    internal bool FreshStartPending => replacementBackup != null;

    internal static ScenePatchFileDiagnostic InvalidUtf8Diagnostic(DecoderFallbackException error) =>
        ScenePatchFileDiagnostic.Create(null, "", InvalidUtf8Message, null, technicalDetail: error.Message);

    internal void SetInvalidUtf8(DecoderFallbackException error) =>
        ScenePatchFileDiagnostics = new[] { InvalidUtf8Diagnostic(error) };

    internal void ClearVersionAcceptance()
    {
        acceptedVersion = false;
        acceptedContent = null;
        backupPreview = null;
    }

    internal void ClearAfterImport()
    {
        ClearVersionAcceptance();
        VersionState = FileVersionState.None;
        VersionMessage = null;
    }

    internal void ClearAfterSave()
    {
        replacementBackup = null;
        versionBackup = false;
        backedVersionFingerprint = null;
        ClearVersionAcceptance();
        VersionMessage = null;
    }

    internal string? ReadVerifiedFile(string? shown, Action? onMismatch = null)
    {
        var text = storage.ReadScenePatchFile();
        if ((storage is IVersionBackupStorage versionStorage ? versionStorage.VersionFingerprint() : text) != shown)
        {
            onMismatch?.Invoke();
            throw new FileRefusal(ChangedSinceShown);
        }
        return text;
    }

    internal string? VerifyShownVersion(Action checkFileVersion) =>
        VerifyShownVersion(observedVersion, checkFileVersion);

    internal string? VerifyShownVersion(string? shown, Action checkFileVersion)
    {
        checkFileVersion();
        if (shown != observedVersion)
            throw new FileRefusal(ChangedSinceShown);
        return shown;
    }

    internal bool Accepts(
        ScenePatchFileReading reading,
        string text,
        [NotNullWhen(true)] out ScenePatchFile? file,
        [NotNullWhen(false)] out string? refusal
    )
    {
        ScenePatchFileDiagnostics = reading.Diagnostics;
        file = null;
        if (!reading.IsRead(out var loaded, out var unreadable))
        {
            refusal = unreadable.Diagnostic.Message;
            return false;
        }
        if (loaded.EditError != null)
        {
            refusal = loaded.EditError;
            return false;
        }
        var (status, message) = SceneTargetMapCheck.Check(engine.Scene, loaded.MapId);
        if (message != null)
        {
            var expected =
                status == SceneTargetMapStatus.Mismatch
                    ? "The ID of the edited map or one of its map layers, excluding any map patch. Valid IDs: "
                        + String.Join(", ", SceneTargetMapCheck.Valid(engine.Scene))
                    : null;
            ScenePatchFileDiagnostics = loaded
                .Diagnostics.Concat(
                    new[]
                    {
                        ScenePatchFileDiagnostic.Create(
                            text,
                            "sourceMap.mapId",
                            message,
                            expected,
                            loaded.Root["sourceMap"]?["mapId"]
                        ),
                    }
                )
                .ToArray();
            refusal = message;
            return false;
        }
        file = loaded;
        refusal = null;
        return true;
    }

    internal (FileVersionCheckOutcome Outcome, bool ReadFile, string? ReadText) CheckFileVersion(
        bool hasDocument,
        Func<string?, bool> changedOutside
    )
    {
        if (!hasDocument)
            return (FileVersionCheckOutcome.Skipped, false, null);
        if (
            lastVersionBackup
            && LastBackup != null
            && !((IVersionBackupStorage)storage).VersionBackupExists(LastBackup)
        )
        {
            LastBackup = null;
            VersionMessage = null;
            lastVersionBackup = false;
        }
        if (replacementBackup != null)
        {
            if (!versionBackup)
                return (FileVersionCheckOutcome.Skipped, false, null);
            try
            {
                if (((IVersionBackupStorage)storage).VersionFingerprint() == backedVersionFingerprint)
                    return (FileVersionCheckOutcome.Skipped, false, null);
            }
            catch { }
            replacementBackup = null;
            versionBackup = false;
            backedVersionFingerprint = null;
            ClearVersionAcceptance();
        }
        var previous = VersionState;
        observedMissing = false;
        try
        {
            var fingerprint = (storage as IVersionBackupStorage)?.VersionFingerprint();
            if (storage is IVersionBackupStorage)
                observedVersion = fingerprint;
            var text = storage.ReadScenePatchFile();
            if (storage is IVersionBackupStorage checkedStorage && checkedStorage.VersionFingerprint() != fingerprint)
            {
                observedVersion = null;
                throw new FileRefusal(
                    "The file changed while the patcher read it. "
                        + WindowGuidance.RefreshAction
                        + " to check it again."
                );
            }
            if (!(storage is IVersionBackupStorage))
                observedVersion = text;
            observedMissing = text == null && fingerprint == null;
            if (acceptedVersion && text == null && acceptedContent == null)
                return (FileVersionCheckOutcome.Skipped, true, text);
            if (acceptedVersion && text != null)
            {
                try
                {
                    if (PreservingJson.SameContent(PreservingJson.Parse(text).Root, acceptedContent))
                        return (FileVersionCheckOutcome.Skipped, true, text);
                }
                catch { }
            }
            if (!changedOutside(text))
            {
                if (previous != FileVersionState.None && text != null)
                    ScenePatchFileDiagnostics = ScenePatchFile.Load(text).Diagnostics;
                VersionState = FileVersionState.None;
                VersionMessage = null;
                ClearVersionAcceptance();
                return (FileVersionCheckOutcome.Clean, true, text);
            }
            var refusal =
                text == null ? "The file no longer exists"
                : Accepts(ScenePatchFile.Load(text), text, out _, out var problem) ? null
                : problem;
            VersionState = refusal == null ? FileVersionState.Changed : FileVersionState.Repair;
            VersionMessage =
                refusal == null
                    ? (previous == FileVersionState.Repair ? "The file is readable again. " : "")
                        + "The scene patch file changed outside Scene Patcher. Save won't overwrite it until you choose a version."
                    : "File needs repair: " + ScenePatchFile.WithoutFinalPeriod(refusal) + ".";
            if (
                VersionState == FileVersionState.Repair
                && backupPreview == null
                && storage is IVersionBackupStorage backup
            )
                backupPreview = backup.ReserveVersionBackup();
            return (
                VersionState == FileVersionState.Repair
                    ? FileVersionCheckOutcome.Repair
                    : FileVersionCheckOutcome.Changed,
                true,
                text
            );
        }
        catch (Exception e)
        {
            VersionState = FileVersionState.Repair;
            var diagnosis = e is DecoderFallbackException encodingError
                ? InvalidUtf8Diagnostic(encodingError)
                : ScenePatchFileDiagnostic.Create(
                    null,
                    "",
                    e is FileRefusal
                        ? e.Message
                        : "Check that the scene patch file is readable. " + WindowGuidance.ClickRefresh,
                    "A readable scene patch file",
                    technicalDetail: PatcherLog.Reason(e)
                );
            ScenePatchFileDiagnostics = new[] { diagnosis };
            VersionMessage = "File needs repair: " + ScenePatchFile.WithoutFinalPeriod(diagnosis.Message) + ".";
            return (FileVersionCheckOutcome.Failed, false, null);
        }
    }

    internal void ReserveVersionBackupIfNeeded()
    {
        if (backupPreview == null && storage is IVersionBackupStorage backup)
            backupPreview = backup.ReserveVersionBackup();
    }

    static bool TryBackup(
        IVersionBackupStorage storage,
        string path,
        Outcome outcome,
        Func<bool>? versionChanged = null
    )
    {
        var written = false;
        try
        {
            storage.BackupScenePatchFile(path);
            written = true;
            if (!storage.MatchesPatchBackup(path))
                throw new FileRefusal(
                    "The patcher couldn't verify the backup. Check that the original file hasn't changed."
                );
            if (versionChanged?.Invoke() == true)
                throw new FileRefusal(
                    "The file changed while the backup was being written. Review the updated diagnosis before continuing."
                );
            return true;
        }
        catch (Exception error)
        {
            Refused(outcome, error, "Check that the original file is readable and the mod folder is writable.");
            if (written)
            {
                outcome.Notice +=
                    " Keep "
                    + storage.RelativeVersionBackup(path)
                    + " until you verify that you have another copy of the original. Check the file before publishing the mod.";
            }
            else
            {
                bool mayRemain;
                try
                {
                    mayRemain = storage.VersionBackupExists(path);
                }
                catch (Exception check)
                {
                    PatcherLog.Debug(() => "Checking the backup path: " + PatcherLog.Reason(check));
                    mayRemain = true;
                }
                if (mayRemain)
                    outcome.Notice +=
                        " A file may remain at "
                        + storage.RelativeVersionBackup(path)
                        + ". Check it before publishing the mod. Delete it only if you know it's your incomplete backup.";
            }
            return false;
        }
    }

    internal Outcome KeepEditorVersion(string? shownVersion, Action checkFileVersion)
    {
        var outcome = new Outcome();
        try
        {
            var shown = VerifyShownVersion(shownVersion, checkFileVersion);
            if (VersionState == FileVersionState.None)
                throw new InvalidOperationException("There is no file version to choose");
            if (VersionState == FileVersionState.Repair)
            {
                if (shown == null && observedMissing)
                {
                    acceptedVersion = true;
                    acceptedContent = null;
                    backupPreview = null;
                    VersionMessage = "There's no file to back up. The next Save writes the editor version.";
                    VersionState = FileVersionState.None;
                    outcome.Applied = true;
                    return outcome;
                }
                if (!(storage is IVersionBackupStorage backup) || backupPreview == null)
                    throw new InvalidOperationException("This storage cannot create a backup of the file");
                var path = backupPreview;
                if (!TryBackup(backup, path, outcome, () => backup.VersionFingerprint() != shown))
                {
                    backupPreview = null;
                    ReserveVersionBackupIfNeeded();
                    return outcome;
                }
                replacementBackup = path;
                versionBackup = true;
                backedVersionFingerprint = shown;
                LastBackup = path;
                lastVersionBackup = true;
                VersionMessage =
                    "Scene Patcher will not change the backup. If you leave it there, it will be published with the mod. Delete it when you no longer need it.";
            }
            else
            {
                var text = ReadVerifiedFile(shown) ?? throw new InvalidOperationException("The file no longer exists");
                acceptedContent = PreservingJson.Parse(text).Root;
                acceptedVersion = true;
                VersionMessage = null;
            }
            VersionState = FileVersionState.None;
            outcome.Applied = true;
        }
        catch (Exception e)
        {
            Refused(outcome, e, "Check that the mod folder is writable. " + WindowGuidance.ReviewUpdatedChoice);
        }
        return outcome;
    }

    internal Outcome UseFileVersion(
        string? shownVersion,
        ScenePatchFile? document,
        Action checkFileVersion,
        Func<string, bool> isNotApplied,
        Action<TargetIdentity, object, string, JObject> revertEntry,
        Action<ScenePatchFile, string> adoptFile,
        Action<ScenePatchFile?> restoreDocument,
        Action modObjectsChanged
    )
    {
        var outcome = new Outcome();
        var snapshots = new List<(TargetIdentity Identity, object Target, object Snapshot)>();
        ModObjectChanges? modObjects = null;
        var original = document?.Copy();
        var mutationStarted = false;
        var failures = engine.Failures;
        try
        {
            var shown = VerifyShownVersion(shownVersion, checkFileVersion);
            if (VersionState != FileVersionState.Changed)
                throw new InvalidOperationException("There is no readable file version to use");
            var text = ReadVerifiedFile(shown) ?? throw new InvalidOperationException("The file no longer exists");
            if (!Accepts(ScenePatchFile.Load(text), text, out var loaded, out var refusal))
                throw new InvalidOperationException(refusal);
            var scene = engine.Scene;
            var context = scene.MapIds.ToArray();
            void Capture(TargetIdentity target, object resolved, int restoredAt)
            {
                scene.Preflight(resolved);
                engine.GuardMutation(target, resolved, context, null);
                if (!snapshots.Any(pair => ReferenceEquals(pair.Target, resolved)))
                    snapshots.Insert(restoredAt, (target, resolved, scene.Capture(resolved)));
            }
            if (document is not { } current || original == null)
                throw new InvalidOperationException("The scene patch file is unavailable");
            var changes = modObjects = new ModObjectChanges(
                engine,
                scenePatchFileKey,
                original.Modifications,
                loaded.Modifications,
                true
            );
            var currentEntries = PatchEngine.Entries(current.Modifications);
            var currentOrder = ModObjectChanges.InDependencyOrder(current.Modifications);
            var loadedEntries = PatchEngine.Entries(loaded.Modifications);
            foreach (var key in currentOrder)
            {
                var item = currentEntries[key];
                try
                {
                    PatchEngine.Parse(item, scenePatchFileKey, key);
                }
                catch (InvalidOperationException)
                {
                    continue;
                }
                TargetIdentity target;
                object resolved;
                try
                {
                    target = PatchEngine.ParseTarget(item["target"] as JObject);
                    resolved = engine.ResolveUnique(target);
                }
                catch (InvalidOperationException)
                {
                    continue;
                }
                if (engine.IsUnsafe(resolved))
                    throw new FileRefusal(
                        "Cleanup for this object couldn't be verified. " + WindowGuidance.RecheckBeforeFileVersion
                    );
                if (isNotApplied(key))
                    continue;
                Capture(target, resolved, snapshots.Count);
            }
            foreach (var key in ModObjectChanges.InDependencyOrder(loaded.Modifications))
            {
                try
                {
                    var target = PatchEngine.ParseTarget(loadedEntries[key]["target"] as JObject);
                    var resolved = engine.ResolveUnique(target);
                    if (engine.IsUnsafe(resolved))
                        continue;
                    Capture(target, resolved, 0);
                }
                catch (Exception) { }
            }
            foreach (var key in Enumerable.Reverse(currentOrder))
            {
                if (current.Modifications[key] is not JObject item)
                    continue;
                try
                {
                    PatchEngine.Parse(item, scenePatchFileKey, key);
                }
                catch (InvalidOperationException)
                {
                    continue;
                }
                TargetIdentity target;
                object resolved;
                try
                {
                    target = PatchEngine.ParseTarget(item["target"] as JObject);
                    resolved = engine.ResolveUnique(target);
                }
                catch (InvalidOperationException)
                {
                    continue;
                }
                if (engine.IsUnsafe(resolved))
                    throw new FileRefusal(
                        "Cleanup for this object couldn't be verified. " + WindowGuidance.RecheckBeforeFileVersion
                    );
                if (isNotApplied(key) || changes.Keeps(target))
                    continue;
                scene.Preflight(resolved);
                mutationStarted = true;
                revertEntry(target, resolved, key, item);
            }
            if (
                (
                    storage is IVersionBackupStorage finalStorage
                        ? finalStorage.VersionFingerprint()
                        : storage.ReadScenePatchFile()
                ) != shown
            )
                throw new FileRefusal(
                    "The file changed while the choice was being applied. " + WindowGuidance.ReviewUpdatedChoice
                );
            mutationStarted = true;
            changes.RemoveLeaving();
            changes.Rename();
            var application = engine.ApplyFileVersion(text, scenePatchFileKey);
            changes.RequireStanding(key =>
                application.Outcomes.TryGetValue(key, out var applied)
                    ? (applied.Applied ? null : applied.Error ?? "")
                    : application.Error ?? ""
            );
            changes.Confirm();
            ClearAfterImport();
            adoptFile(loaded, text);
            LastVersionApplication = application;
            versionGeneration++;
            outcome.Applied = true;
        }
        catch (Exception e)
        {
            restoreDocument(original);
            engine.RestoreFailures(failures);
            var unverified = false;
            var lost = new List<string>();
            modObjects?.RemoveAdded(e, lost);
            foreach (
                var snapshot in mutationStarted
                    ? snapshots
                    : Enumerable.Empty<(TargetIdentity Identity, object Target, object Snapshot)>()
            )
            {
                if (modObjects?.Removed(snapshot.Identity) == true)
                    continue;
                var restored = false;
                try
                {
                    restored = engine.Scene.Restore(snapshot.Target, snapshot.Snapshot);
                }
                catch { }
                if (!restored)
                {
                    engine.SetUnsafe(snapshot.Target, true);
                    unverified = true;
                }
            }
            modObjects?.RebuildRemoved(lost);
            unverified |= lost.Count != 0;
            Refused(outcome, e, "Check the scene patch file and its targets. " + WindowGuidance.ClickRefresh);
            if (unverified)
            {
                outcome.Notice =
                    "The patcher couldn't verify cleanup. The affected objects stay locked. " + WindowGuidance.Recheck;
                outcome.Error += ". The patcher couldn't verify cleanup. The affected objects stay locked for editing";
            }
        }
        if (mutationStarted && modObjects?.Any == true)
            modObjectsChanged();
        return outcome;
    }

    static void CheckRecoverable(bool isBlocked, bool hasDocument, bool hasMapEdits)
    {
        if (!isBlocked || hasDocument)
            throw new InvalidOperationException("Only a protected scene patch file needs recovery");
        if (hasMapEdits)
            throw new FileRefusal(
                "Scene patch file recovery is unavailable after map edits have started. Save your map edits and reopen the Map Editor before trying to recover the scene patch file."
            );
    }

    internal Outcome Reread(
        bool confirmed,
        bool isBlocked,
        bool hasDocument,
        bool hasMapEdits,
        Action<ScenePatchFile, string, string?> adoptRecovered
    )
    {
        var outcome = new Outcome();
        try
        {
            if (!confirmed)
                throw new InvalidOperationException(
                    "Confirm the correction before reading the scene patch file again."
                );
            CheckRecoverable(isBlocked, hasDocument, hasMapEdits);
            string? text;
            try
            {
                text = storage.ReadScenePatchFile();
            }
            catch (DecoderFallbackException e)
            {
                SetInvalidUtf8(e);
                throw new InvalidOperationException(InvalidUtf8Message + " The scene patch file stays protected.");
            }
            if (text == null)
                throw new FileRefusal(
                    "The scene patch file no longer exists. Restore the file and read it again, or reopen the Map Editor to start a new one."
                );
            if (!Accepts(ScenePatchFile.Load(text), text, out var loaded, out var refusal))
            {
                scenePatchFileProblem = true;
                throw new InvalidOperationException(
                    ScenePatchFile.WithoutFinalPeriod(refusal) + ". The scene patch file stays protected."
                );
            }
            string? metadata;
            try
            {
                metadata = storage.ReadModInfo();
            }
            catch (Exception e)
            {
                scenePatchFileProblem = false;
                PatcherLog.Debug(() => "Reading Info.json: " + PatcherLog.Reason(e));
                throw new FileRefusal("Correct Info.json and click Read again.");
            }
            adoptRecovered(loaded, text, metadata);
            LastReread = engine.Apply(text, scenePatchFileKey);
            outcome.Applied = true;
        }
        catch (Exception e)
        {
            Refused(outcome, e, "Check the file and fix any errors listed in Session details. Click Read again.");
        }
        return outcome;
    }

    internal Outcome FreshStart(
        bool confirmed,
        bool isBlocked,
        bool hasDocument,
        bool hasMapEdits,
        Action<ScenePatchFile> adoptFresh
    )
    {
        var outcome = new Outcome();
        try
        {
            if (!confirmed)
                throw new InvalidOperationException(
                    "The scene patch file is unchanged. To use Fresh start, confirm that you want to remove its contents."
                );
            CheckRecoverable(isBlocked, hasDocument, hasMapEdits);
            if (!scenePatchFileProblem)
                throw new FileRefusal(
                    "Scene patch editing is blocked by Info.json, not by the scene patch file. Correct Info.json and read it again."
                );
            if (!(storage is IVersionBackupStorage recovery))
                throw new InvalidOperationException("The patcher can't back up the original scene patch file here");
            if (!ScenePatchFileExists())
                throw new FileRefusal(
                    "The scene patch file no longer exists. Reopen the Map Editor to start a new one."
                );
            var backup = recovery.ReserveVersionBackup();
            if (!TryBackup(recovery, backup, outcome))
                return outcome;
            var fresh = ScenePatchFile.Create(PatchEditingSession.SceneTargetMapFor(engine.Scene.MapIds));
            replacementBackup = backup;
            LastBackup = backup;
            ScenePatchFileDiagnostics = Array.Empty<ScenePatchFileDiagnostic>();
            adoptFresh(fresh);
            outcome.Applied = true;
        }
        catch (Exception e)
        {
            Refused(
                outcome,
                e,
                "Check that the original file is readable and the mod folder is writable before you start fresh."
            );
        }
        return outcome;
    }

    bool ScenePatchFileExists()
    {
        try
        {
            return storage.ReadScenePatchFile() != null;
        }
        catch (ArgumentException)
        {
            return true;
        }
    }

    internal void CheckReplacement()
    {
        if (replacementBackup is not { } backup)
            return;
        if (versionBackup)
        {
            if (((IVersionBackupStorage)storage).VersionFingerprint() != backedVersionFingerprint)
                throw new SaveRefusalException(
                    "the file changed after its backup was written. Review the new file version before saving."
                );
            return;
        }
        if (!((IVersionBackupStorage)storage).MatchesPatchBackup(backup))
            throw new SaveRefusalException(
                "the original file or its backup changed after Start fresh. The patcher kept both. Reopen the Map Editor to read the scene patch file again."
            );
    }
}
