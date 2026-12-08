// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.PatchFiles {
    public interface IModFiles {
        bool Exists(string path);
        byte[] Read(string path);
        void Write(string path, byte[] bytes);
        void Replace(string source, string destination);
        void Move(string source, string destination);
        void Delete(string path);
        void CreateDirectory(string path);
    }
    public class DiskFiles : IModFiles {
        public virtual bool Exists(string path) => File.Exists(path);
        public virtual byte[] Read(string path) => File.ReadAllBytes(path);
        // Flush to disk before returning so atomic replaces survive power loss.
        public virtual void Write(string path, byte[] bytes) {
            using (var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None)) {
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(true);
            }
        }
        public virtual void Replace(string source, string destination) => File.Replace(source, destination, null);
        public virtual void Move(string source, string destination) => File.Move(source, destination);
        public virtual void Delete(string path) => File.Delete(path);
        public virtual void CreateDirectory(string path) => Directory.CreateDirectory(path);
    }
    public sealed class ModStorage : IStorage, IVersionBackupStorage {
        public static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        public const int ReplaceAttempts = 5;
        public const string UnrecordedSave =
            "Scene Patcher saved the file but couldn't record the save. It will try again before it checks for outside changes.";
        readonly IModFiles files;
        readonly Action<string> patchWritten;
        readonly Action<int> pause;
        readonly Dictionary<string, byte[]> backups = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        // The owner learns of each own write, so its own Save doesn't count as an outside change. A write the owner couldn't
        // record stays pending and is announced again before the next read, so the check for outside changes still sees it as own.
        bool pending;
        string pendingText;
        public ModStorage(string root, IModFiles files = null, Action<string> patchWritten = null, Action<int> pause = null) {
            Root = root ?? throw new ArgumentNullException(nameof(root));
            this.files = files ?? new DiskFiles();
            this.patchWritten = patchWritten;
            this.pause = pause ?? (milliseconds => Thread.Sleep(milliseconds));
        }
        public string Root { get; }
        public string PatchPath => Path.Combine(Root, "Data", "scene-patches.json");
        public string InfoPath => Path.Combine(Root, "Info.json");
        internal bool WritePending => pending;
        public static string Decode(byte[] bytes) {
            var offset = bytes.Length >= 3 && bytes[0] == 0xef && bytes[1] == 0xbb && bytes[2] == 0xbf ? 3 : 0;
            return Utf8.GetString(bytes, offset, bytes.Length - offset);
        }
        public string ReadScenePatchFile() {
            AnnouncePending();
            return ReadText(PatchPath);
        }
        public string ReadModInfo() => ReadText(InfoPath);
        string ReadText(string path) => files.Exists(path) ? Decode(files.Read(path)) : null;
        public void WriteScenePatchFile(string text) {
            files.CreateDirectory(Path.GetDirectoryName(PatchPath));
            Publish(PatchPath, text);
            Announce(text);
        }
        public void WriteModInfo(string text) => Publish(InfoPath, text);
        public void DeleteScenePatchFile() {
            files.Delete(PatchPath);
            Announce(null);
        }
        void Announce(string text) {
            (pending, pendingText) = (true, text);
            AnnouncePending();
        }
        void AnnouncePending() {
            try {
                if (pending && patchWritten != null) patchWritten(pendingText);
                (pending, pendingText) = (false, null);
            } catch (Exception e) { PatcherLog.Warning(UnrecordedSave, e); }
        }
        public string ReserveVersionBackup() => PatchPath + ".backup-" + Guid.NewGuid().ToString("N");
        public string RelativeVersionBackup(string path) => "Data/" + Path.GetFileName(path);
        public string VersionFingerprint() {
            AnnouncePending();
            return files.Exists(PatchPath) ? Convert.ToBase64String(Digest(files.Read(PatchPath))) : null;
        }
        // Byte-level copy handles non-UTF-8 files and verifies contents before returning.
        public string BackupScenePatchFile() => BackupScenePatchFile(ReserveVersionBackup(), true);
        public string BackupScenePatchFile(string path) => BackupScenePatchFile(path, false);
        string BackupScenePatchFile(string path, bool removePartial) {
            var original = files.Read(PatchPath);
            if (files.Exists(path)) throw new IOException("The backup name is already in use: " + path);
            try {
                files.Write(path, original);
                if (!files.Read(path).SequenceEqual(original)) throw new IOException("The backup differs from the original file: " + path);
            } catch (Exception error) {
                var mayRemain = true;
                try {
                    if (files.Exists(path) && (removePartial || Holds(path, Digest(original)))) files.Delete(path);
                    mayRemain = files.Exists(path);
                } catch { }
                if (mayRemain)
                    throw new IOException(
                        $"The incomplete backup might still be at {path}. {WindowGuidance.DeleteBackup} {error.Message}", error);
                throw;
            }
            backups[path] = Digest(original);
            return path;
        }
        static byte[] Digest(byte[] bytes) {
            using (var sha = SHA256.Create()) return sha.ComputeHash(bytes);
        }
        bool Holds(string path, byte[] digest) => Digest(files.Read(path)).SequenceEqual(digest);
        public void RemoveVersionBackupIfUnchanged(string path) {
            try {
                if (backups.TryGetValue(path, out var digest) && files.Exists(path) && Holds(path, digest)) files.Delete(path);
                if (files.Exists(path)) throw new IOException($"The incomplete backup is still at {path}. {WindowGuidance.DeleteBackup}");
            } finally { backups.Remove(path); }
        }
        public bool MatchesPatchBackup(string backup) {
            if (backup == null || !backups.TryGetValue(backup, out var digest)) return false;
            if (!files.Exists(backup) || !files.Exists(PatchPath)) return false;
            return Holds(backup, digest) && Holds(PatchPath, digest);
        }
        public bool VersionBackupExists(string path) => path != null && files.Exists(path);
        // Atomic write via fixed .saving sibling so mid-write failures never corrupt or publish partial files.
        void Publish(string path, string text) {
            var saving = path + ".saving";
            try {
                if (files.Exists(saving)) files.Delete(saving);
                files.Write(saving, Utf8.GetBytes(text));
                TakePlace(saving, path);
            } catch {
                try { if (files.Exists(saving)) files.Delete(saving); } catch { }
                throw;
            }
        }
        // Retry transient IOExceptions (e.g. AV, sync, or periodic reader locks) while failing immediately on other errors.
        void TakePlace(string saving, string path) {
            for (var attempt = 1; ; attempt++) {
                try {
                    if (files.Exists(path)) files.Replace(saving, path);
                    else files.Move(saving, path);
                    return;
                } catch (IOException) when (attempt < ReplaceAttempts) { pause(50 * attempt); }
            }
        }
    }
}
