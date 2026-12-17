using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace EnglishDictationTool
{
    // JavaScriptSerializer reads /Date(...)/ as UTC. User-facing dates and the
    // 04:01 boundary use local time, including after relaunch and undo. A zero
    // timestamp is an existing sentinel, not an event at local midnight.
    internal static class LocalClock
    {
        public static DateTime At(DateTime value)
        {
            if (value == DateTime.MinValue || value == DateTime.MaxValue) return value;
            return value.Kind == DateTimeKind.Utc ? value.ToLocalTime() : value;
        }
    }

    // Learning data stays readable by older builds. Each action publishes the complete
    // JSON files together, with a durable redo record for interrupted multi-file saves.
    internal static class ProgressFiles
    {
        internal static readonly object Gate = new object();
        [ThreadStatic] private static Batch active;
        private const string Folder = "data\\_progress-save";
        private const string Marker = "commit.json";
        private static readonly HashSet<string> interrupted =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        internal static event Action<Exception> Interrupted;
        internal static bool ClosingAfterFailure;
        private static readonly string[] PrimaryFiles =
            { "notebook_state.json", "study_state.json", "practice_state.json", "drill_state.json" };

        internal static bool IsInterrupted(string root)
        {
            lock (Gate) return interrupted.Contains(Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar));
        }

        private sealed class Entry
        {
            public string name { get; set; }
            public string hash { get; set; }
            public string previous { get; set; }
        }

        private sealed class Batch
        {
            internal readonly string Root;
            internal readonly Dictionary<object, Action> Writers = new Dictionary<object, Action>();
            internal readonly Dictionary<object, Action> Notifications = new Dictionary<object, Action>();
            internal readonly List<Entry> Files = new List<Entry>();
            internal readonly List<Task> Pending = new List<Task>(4);
            internal void JoinWriters()
            {
                // A failing serializer may already have dispatched other files.
                // Join even on failure so a later session can never reuse a busy slot.
                if (Pending.Count > 0) Task.WhenAll(Pending).GetAwaiter().GetResult();
            }
            internal Batch(string root)
            {
                Root = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
            }
        }

        internal static FileStream OpenSession(string root)
        {
            string directory = Path.Combine(root, Folder);
            Directory.CreateDirectory(directory);
            var handle = new FileStream(Path.Combine(directory, "session.lock"), FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None);
            // Only a fresh exclusive session may re-open a failed directory.
            lock (Gate) interrupted.Remove(Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar));
            return handle;
        }

        // Called under the session lock, after interrupted saves/restores and
        // before constructing *any* store that might migrate a legacy file.
        internal static void PrepareInstallation(string root)
        {
            string directory = Path.Combine(root, Folder);
            Directory.CreateDirectory(directory);
            foreach (string file in PrimaryFiles)
                if (File.Exists(Path.Combine(directory, file + ".present"))
                    && !File.Exists(Path.Combine(root, file)))
                    throw new InvalidDataException("找不到已有学习记录 " + file + "。已停止新建，请从备份恢复。");
            string lists = Path.Combine(root, "study_lists");
            bool study = File.Exists(Path.Combine(root, "study_state.json"));
            if (!study && Directory.Exists(lists) && Directory.EnumerateFiles(lists, "*.json").Any())
                throw new InvalidDataException("已有学习列表但缺少 study_state.json，请从备份恢复。");
            if (study && !File.Exists(Path.Combine(root, "notebook_state.json")))
                throw new InvalidDataException("已有学习记录但缺少 notebook_state.json，请从备份恢复。");

            string receipt = Path.Combine(directory, "installed-v2.json");
            if (!File.Exists(receipt))
            {
                string snapshot = null;
                if (PrimaryFiles.Concat(new[] { "wrong_words.json" }).Any(f => File.Exists(Path.Combine(root, f))))
                {
                    // Normal manual backups remain visible and never rotate out.
                    var backup = new BackupService(root).Create(true, int.MaxValue);
                    snapshot = Path.GetFileName(backup.path);
                }
                AtomicWrite(receipt, new JavaScriptSerializer().Serialize(new {
                    version = UpdateService.CurrentVersion, manualBackup = snapshot, createdAt = DateTime.Now
                }));
            }
            // Executable-only updates from older clients do not copy this marker.
            string flag = Path.Combine(root, "data", "preserve-archived-progress-v1.4.0.flag");
            if (!File.Exists(flag)) AtomicWrite(flag, "Preserve existing archived and paused lists.");
            foreach (string name in PrimaryFiles.Where(f => File.Exists(Path.Combine(root, f))))
                RecordPresence(directory, name);
        }

        private static void RecordPresence(string directory, string name)
        {
            if (!PrimaryFiles.Contains(name)) return;
            string file = Path.Combine(directory, name + ".present");
            if (!File.Exists(file)) AtomicWrite(file, "1");
        }

        // A nested operation (e.g. the last answer also stopping the clock) shares
        // its caller's commit. Each store serializes only its final state.
        internal static void Run(string root, Action change)
        {
            if (active != null)
            {
                if (!string.Equals(active.Root, Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar),
                    StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("不能同时写入两个学习目录。");
                change();
                return;
            }
            lock (Gate)
            {
                var batch = new Batch(root);
                if (interrupted.Contains(batch.Root))
                {
                    if (ClosingAfterFailure) return;
                    throw new IOException("上一次保存未完成。请重新启动默写器恢复进度。");
                }
                string directory = Path.Combine(batch.Root, Folder);
                string marker = Path.Combine(directory, Marker);
                if (File.Exists(marker)) Recover(batch.Root);
                active = batch;
                try
                {
                    change();
                    try
                    {
                        foreach (Action write in batch.Writers.Values) write();
                    }
                    finally { batch.JoinWriters(); }
                    if (batch.Files.Count > 0)
                    {
                        AtomicWrite(marker, new JavaScriptSerializer().Serialize(batch.Files));
                        Publish(batch.Root, batch.Files);
                    }
                }
                catch (Exception error)
                {
                    // Do not let a later timer or closing one window persist
                    // just one store from an aborted in-memory action.
                    if (batch.Writers.Count != 0 || error is IOException || error is UnauthorizedAccessException)
                    {
                        interrupted.Add(batch.Root);
                        var notify = Interrupted;
                        if (notify != null) notify(error);
                    }
                    throw;
                }
                finally { active = null; }
                foreach (Action notify in batch.Notifications.Values) notify();
            }
        }

        internal static void Save(string root, object store, Action write, Action notify)
        {
            Run(root, delegate
            {
                active.Writers[store] = write;
                if (notify != null) active.Notifications[store] = notify;
            });
        }

        // Files are staged in an excluded, same-volume directory. A crash before
        // commit.json leaves the previous complete generation authoritative.
        internal static void Stage(string path, string json)
        {
            StageSnapshot(path, new[] { json });
        }

        // Freeze the reference list on the caller's thread. Strings themselves
        // are immutable. Do not build an extra document-sized UTF-16 string for
        // every operation or expose a mutable store to a background writer.
        internal static void StageParts(string path, IEnumerable<string> parts)
        {
            StageSnapshot(path, parts.ToArray());
        }

        private static void StageSnapshot(string path, string[] parts)
        {
            string prefix = active.Root + Path.DirectorySeparatorChar;
            string full = Path.GetFullPath(path);
            if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("学习记录路径无效。");
            string name = full.Substring(prefix.Length);
            ValidateName(name);
            string dir = Path.Combine(active.Root, Folder);
            Batch batch = active;
            if (batch.Files.Count == 0) Directory.CreateDirectory(dir);
            if (batch.Files.Any(x => string.Equals(x.name, name, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("同一批次不能重复写入学习文件。");
            string stage = StagePath(dir, batch.Files.Count);
            var entry = new Entry { name = name };
            batch.Files.Add(entry);
            // Only immutable strings and this file's distinct staging path leave
            // the UI thread. The commit marker and publication stay synchronous.
            bool parallel = Environment.ProcessorCount > 1;
            int lengthHint = 0;
            foreach (var part in parts)
            {
                if (part != null) lengthHint += Math.Min(part.Length, 32768 - lengthHint);
                if (lengthHint >= 32768) break;
            }
            if (parallel && lengthHint >= 32768 && batch.Pending.Count <= 2)
            {
                batch.Pending.Add(Task.Run(delegate { entry.previous = ExistingHash(full); }));
                batch.Pending.Add(Task.Run(delegate { entry.hash = WriteStage(stage, parts, lengthHint); }));
            }
            else if (parallel && batch.Pending.Count < 4 && (batch.Writers.Count > 1
                || name.StartsWith("study_lists\\", StringComparison.OrdinalIgnoreCase)))
            {
                // A small current-list export can flush while the next store
                // is serialized. Do not spawn a task for one small settings file.
                batch.Pending.Add(Task.Run(delegate
                {
                    entry.previous = ExistingHash(full);
                    entry.hash = WriteStage(stage, parts, lengthHint);
                }));
            }
            else
            {
                entry.previous = ExistingHash(full);
                entry.hash = WriteStage(stage, parts, lengthHint);
            }
        }

        private static void ValidateName(string name)
        {
            if (PrimaryFiles.Contains(name) || name == "wrong_words.json" || name == "pronunciation.json") return;
            if (!string.IsNullOrEmpty(name) && Path.GetDirectoryName(name) == "study_lists"
                && Path.GetExtension(name) == ".json"
                && Path.GetFileName(name).IndexOfAny(Path.GetInvalidFileNameChars()) < 0) return;
            throw new InvalidDataException("学习记录清单包含未知文件，已停止写入。");
        }

        private static string StagePath(string directory, int index)
        {
            return Path.Combine(directory, index.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".next");
        }

        internal static string Hash(string path)
        {
            using (SHA256 sha = new SHA256CryptoServiceProvider())
            using (var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                65536, FileOptions.SequentialScan))
                return Convert.ToBase64String(sha.ComputeHash(input));
        }

        private static string ExistingHash(string path)
        {
            try { return Hash(path); }
            catch (FileNotFoundException) { return "-"; }
            catch (DirectoryNotFoundException) { return "-"; }
        }

        internal static bool HasPendingSave(string root)
        {
            return File.Exists(Path.Combine(root, Folder, Marker));
        }

        internal static void Recover(string root)
        {
            lock (Gate)
            {
                string directory = Path.Combine(root, Folder);
                string marker = Path.Combine(directory, Marker);
                if (!File.Exists(marker)) return;
                var files = new JavaScriptSerializer().Deserialize<List<Entry>>(File.ReadAllText(marker, Encoding.UTF8));
                if (files == null || files.Count == 0 || files.Any(x => x == null)
                    || files.Select(x => x.name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != files.Count)
                    throw new InvalidDataException("学习记录恢复清单无效，已保留原文件。");
                // Check the entire generation, including files already moved, before
                // modifying any outstanding destination.
                for (int i = 0; i < files.Count; i++)
                {
                    ValidateName(files[i].name);
                    string stage = StagePath(directory, i);
                    string current = File.Exists(stage) ? stage : Path.Combine(root, files[i].name);
                    if (!File.Exists(current) || Hash(current) != files[i].hash)
                        throw new InvalidDataException("未完成的学习记录校验失败，已保留现场：" + files[i].name);
                    // A previous version may have saved a newer answer since
                    // this transaction was interrupted. Preserve both on conflict.
                    if (files[i].previous != null && File.Exists(stage))
                    {
                        string actual = ExistingHash(Path.Combine(root, files[i].name));
                        if (actual != files[i].previous && actual != files[i].hash)
                            throw new InvalidDataException("中断后记录又有变化。已保留两份数据，请核对 " + files[i].name);
                    }
                }
                Publish(root, files);
            }
        }

        private static void Publish(string root, List<Entry> files)
        {
            string directory = Path.Combine(root, Folder);
            for (int i = 0; i < files.Count; i++)
            {
                string stage = StagePath(directory, i);
                if (!File.Exists(stage)) continue; // Already moved before interruption.
                string target = Path.Combine(root, files[i].name);
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                Replace(stage, target);
            }
            foreach (Entry entry in files) RecordPresence(directory, entry.name);
            File.Delete(Path.Combine(directory, Marker));
        }

        private static void WriteFlushed(string path, string text, FileMode mode)
        {
            using (var file = new FileStream(path, mode, FileAccess.Write, FileShare.None, 8192))
                WriteText(file, text);
        }

        private static string WriteStage(string path, string[] parts, int lengthHint)
        {
            // Hash the bytes read back after Flush(true), not an in-memory
            // substitute. Keep exclusive ownership until verification finishes.
            int size = lengthHint >= 32768 ? 65536 : 8192;
            using (var file = new FileStream(path, FileMode.Create, FileAccess.ReadWrite,
                FileShare.None, size, FileOptions.SequentialScan))
            using (SHA256 sha = new SHA256CryptoServiceProvider())
            {
                WriteText(file, parts, lengthHint);
                file.Position = 0;
                return Convert.ToBase64String(sha.ComputeHash(file));
            }
        }

        private static void WriteText(FileStream file, string text)
        {
            WriteText(file, new[] { text }, text == null ? 0 : text.Length);
        }

        private static void WriteText(FileStream file, string[] parts, int lengthHint)
        {
            // One encoder for the entire document, even across a surrogate pair.
            int size = Math.Min(16384, Math.Max(256, lengthHint));
            using (var writer = new StreamWriter(file, new UTF8Encoding(false), size, true))
                foreach (string part in parts) writer.Write(part);
            file.Flush(true);
        }

        private static void Replace(string temporary, string path)
        {
            if (File.Exists(path)) File.Replace(temporary, path, null);
            else File.Move(temporary, path);
        }

        internal static void AtomicCopy(string source, string target)
        {
            string temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var input = File.OpenRead(source))
                using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    input.CopyTo(output);
                    output.Flush(true);
                }
                Replace(temporary, target);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }

        internal static void AtomicWrite(string path, string content)
        {
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                WriteFlushed(temporary, content, FileMode.CreateNew);
                Replace(temporary, path);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }
    }
}
