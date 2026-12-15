using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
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

        private sealed class Entry
        {
            public string name { get; set; }
            public string hash { get; set; }
        }

        private sealed class Batch
        {
            internal readonly string Root;
            internal readonly Dictionary<object, Action> Writers = new Dictionary<object, Action>();
            internal readonly Dictionary<object, Action> Notifications = new Dictionary<object, Action>();
            internal readonly List<Entry> Files = new List<Entry>();
            internal Batch(string root)
            {
                Root = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
            }
        }

        internal static FileStream OpenSession(string root)
        {
            string directory = Path.Combine(root, Folder);
            Directory.CreateDirectory(directory);
            return new FileStream(Path.Combine(directory, "session.lock"), FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None);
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
                string directory = Path.Combine(batch.Root, Folder);
                string marker = Path.Combine(directory, Marker);
                if (File.Exists(marker)) Recover(batch.Root);
                active = batch;
                try
                {
                    change();
                    foreach (Action write in batch.Writers.Values) write();
                    if (batch.Files.Count > 0)
                    {
                        AtomicWrite(marker, new JavaScriptSerializer().Serialize(batch.Files));
                        Publish(batch.Root, batch.Files);
                    }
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
            string prefix = active.Root + Path.DirectorySeparatorChar;
            string full = Path.GetFullPath(path);
            if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("学习记录路径无效。");
            string name = full.Substring(prefix.Length);
            ValidateName(name);
            string dir = Path.Combine(active.Root, Folder);
            Directory.CreateDirectory(dir);
            string stage = StagePath(dir, active.Files.Count);
            WriteFlushed(stage, json, FileMode.Create);
            active.Files.Add(new Entry { name = name, hash = Hash(stage) });
        }

        private static void ValidateName(string name)
        {
            if (name == "study_state.json" || name == "practice_state.json"
                || name == "notebook_state.json" || name == "wrong_words.json") return;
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
            using (FileStream input = File.OpenRead(path))
                return Convert.ToBase64String(sha.ComputeHash(input));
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
            File.Delete(Path.Combine(directory, Marker));
        }

        private static void WriteFlushed(string path, string text, FileMode mode)
        {
            using (var file = new FileStream(path, mode, FileAccess.Write, FileShare.None, 65536))
            using (var writer = new StreamWriter(file, new UTF8Encoding(false), 32768))
            {
                writer.Write(text);
                writer.Flush();
                file.Flush(true);
            }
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
