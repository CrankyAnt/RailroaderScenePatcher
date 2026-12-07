// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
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
            using (var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None)) { stream.Write(bytes, 0, bytes.Length); stream.Flush(true); }
        }
        public virtual void Replace(string source, string destination) { File.Replace(source, destination, null); }
        public virtual void Move(string source, string destination) { File.Move(source, destination); }
        public virtual void Delete(string path) { File.Delete(path); }
        public virtual void CreateDirectory(string path) { Directory.CreateDirectory(path); }
    }
    public sealed class ModStorage : IStorage, IVersionBackupStorage {
        public static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        readonly IModFiles files;
        readonly Action<string> patchWritten;
        readonly Action<int> pause;
        public const int ReplaceAttempts = 5;
        public ModStorage(string root, IModFiles files = null, Action<string> patchWritten = null, Action<int> pause = null) {
            Root = root ?? throw new ArgumentNullException(nameof(root));
            this.files = files ?? new DiskFiles(); this.patchWritten = patchWritten;
            this.pause = pause ?? (milliseconds => System.Threading.Thread.Sleep(milliseconds));
        }
        public string Root { get; }
        public string PatchPath => Path.Combine(Root, "Data", "scene-patches.json");
        public string InfoPath => Path.Combine(Root, "Info.json");
        public static string Decode(byte[] bytes) {
            var offset = bytes.Length >= 3 && bytes[0] == 0xef && bytes[1] == 0xbb && bytes[2] == 0xbf ? 3 : 0;
            return Utf8.GetString(bytes, offset, bytes.Length - offset);
        }
        public string ReadScenePatchFile() { AnnouncePending(); return ReadText(PatchPath); }
        public string ReadModInfo() => ReadText(InfoPath);
        string ReadText(string path) => files.Exists(path) ? Decode(files.Read(path)) : null;
        public void WriteScenePatchFile(string text) {
            files.CreateDirectory(Path.GetDirectoryName(PatchPath));
            Publish(PatchPath, text);
            Announce(text);
        }
        public void WriteModInfo(string text) { Publish(InfoPath, text); }
        public void DeleteScenePatchFile() {
            files.Delete(PatchPath);
            Announce(null);
        }
        // The owner learns of each own write, so its own Save doesn't count as an outside change. A write the owner couldn't
        // record stays pending and is announced again before the next read, so the check for outside changes still sees it as own.
        bool pending; string pendingText;
        public const string UnrecordedSave = "Scene Patcher saved the scene patch file but couldn't record the save as its own. It records it again before it next checks the file for outside changes.";
        internal bool WritePending => pending;
        void Announce(string text) {
            pending = true; pendingText = text;
            AnnouncePending();
        }
        void AnnouncePending() {
            if (!pending || patchWritten == null) { pending = false; pendingText = null; return; }
            try { patchWritten(pendingText); pending = false; pendingText = null; }
            catch (Exception e) { PatcherLog.Warning(UnrecordedSave, e); }
        }
        readonly Dictionary<string, byte[]> backups = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        public string ReserveVersionBackup() => PatchPath + ".backup-" + Guid.NewGuid().ToString("N");
        public string RelativeVersionBackup(string path) => "Data/" + Path.GetFileName(path);
        public string VersionFingerprint() {
            AnnouncePending();
            return files.Exists(PatchPath) ? Convert.ToBase64String(Digest(files.Read(PatchPath))) : null;
        }
        public string BackupScenePatchFile(string path) => BackupScenePatchFile(path, false);
        string BackupScenePatchFile(string path, bool removePartial) {
            var original = files.Read(PatchPath);
            if (files.Exists(path)) throw new IOException("The backup name is already in use: " + path);
            try {
                files.Write(path, original);
                if (!files.Read(path).SequenceEqual(original)) throw new IOException("The backup does not match the original file: " + path);
            } catch (Exception error) {
                var mayRemain = true;
                try {
                    if (files.Exists(path) && (removePartial || Digest(files.Read(path)).SequenceEqual(Digest(original)))) files.Delete(path);
                    mayRemain = files.Exists(path);
                } catch { }
                if (mayRemain) throw new IOException("The failed backup might remain at " + path + ". " + WindowGuidance.DeleteBackup + " " + error.Message, error);
                throw;
            }
            backups[path] = Digest(original);
            return path;
        }
        static byte[] Digest(byte[] bytes) { using (var sha = SHA256.Create()) return sha.ComputeHash(bytes); }
        public void RemoveVersionBackupIfUnchanged(string path) {
            try {
                if (backups.TryGetValue(path, out var digest) && files.Exists(path) && Digest(files.Read(path)).SequenceEqual(digest)) files.Delete(path);
                if (files.Exists(path)) throw new IOException("The failed backup remains at " + path + ". " + WindowGuidance.DeleteBackup);
            } finally { backups.Remove(path); }
        }
        // Byte-level copy handles non-UTF-8 files and verifies contents before returning.
        public string BackupScenePatchFile() {
            return BackupScenePatchFile(ReserveVersionBackup(), true);
        }
        public bool MatchesPatchBackup(string backup) {
            if (backup == null || !backups.TryGetValue(backup, out var digest) || !files.Exists(backup) || !files.Exists(PatchPath)) return false;
            return Digest(files.Read(backup)).SequenceEqual(digest) && Digest(files.Read(PatchPath)).SequenceEqual(digest);
        }
        public bool VersionBackupExists(string path) => path != null && files.Exists(path);
        // Atomic write via fixed .saving sibling so mid-write failures never corrupt or publish partial files.
        void Publish(string path, string text) {
            var pending = path + ".saving";
            try {
                if (files.Exists(pending)) files.Delete(pending);
                files.Write(pending, Utf8.GetBytes(text));
                TakePlace(pending, path);
            } catch {
                try { if (files.Exists(pending)) files.Delete(pending); } catch { }
                throw;
            }
        }
        // Retry transient IOExceptions (e.g. AV, sync, or periodic reader locks) while failing immediately on other errors.
        void TakePlace(string pending, string path) {
            for (var attempt = 1; ; attempt++) {
                try {
                    if (files.Exists(path)) files.Replace(pending, path); else files.Move(pending, path);
                    return;
                } catch (IOException) when (attempt < ReplaceAttempts) { pause(50 * attempt); }
            }
        }
    }
}
