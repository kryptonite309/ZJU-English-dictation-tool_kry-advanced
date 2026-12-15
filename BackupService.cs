using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace EnglishDictationTool
{
    internal sealed class BackupInfo
    {
        public string path { get; set; }
        public string kind { get; set; }
        private DateTime _createdAt;
        public DateTime createdAt { get { return _createdAt; } set { _createdAt = LocalClock.At(value); } }
        public int fileCount { get; set; }
        public Dictionary<string, string> sha256 { get; set; }
    }

    internal sealed class BackupService
    {
        private const string ManifestName = "backup_manifest.json";
        private const string MainName = "main.exe";
        private const string DrillRecord = "drill_state.json";
        private const string ExpectedSnapshot = "ENGLISH_DICTATION_RESTORE_FINGERPRINT";
        private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
        private static readonly string[] Records = { "study_state.json", "notebook_state.json" };
        // Neither file exists until the first practice session of its type.
        private static readonly string[] OptionalPractice = { "practice_state.json", DrillRecord };
        private readonly string root;
        private readonly string pending;
        private bool handingOff;

        private static JavaScriptSerializer Json()
        {
            return new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        }

        private sealed class Snapshot
        {
            internal string Directory;
            internal string Fingerprint;
            internal readonly Dictionary<string, string> Files = new Dictionary<string, string>(Names);
        }

        // Store only the two immutable snapshot identities. Never trust destination
        // paths from a journal. Rebuild the operation list from verified files on disk.
        private sealed class RestoreJournal
        {
            public int version { get; set; }
            public string selected { get; set; }
            public string selectedHash { get; set; }
            public string safety { get; set; }
            public string safetyHash { get; set; }
        }

        private readonly string backupRoot;

        public BackupService(string projectRoot)
        {
            root = Path.GetFullPath(projectRoot).TrimEnd(Path.DirectorySeparatorChar);
            backupRoot = Path.Combine(root, "backups");
            pending = Path.Combine(backupRoot, "restore-pending.json");
            if (!Directory.Exists(Path.Combine(root, "data")))
                throw new DirectoryNotFoundException("备份目标不是有效词书项目。");
        }

        public BackupInfo Create(bool manual, int autoKeep)
        {
            lock (ProgressFiles.Gate)
            {
                RequireIdle();
                if (ProgressFiles.HasPendingSave(root))
                    throw new IOException("尚有未完成的学习记录，请重启程序恢复后再备份。");
                string kind = manual ? "manual" : "auto";
                string parent = Path.Combine(backupRoot, kind);
                EnsureDirectory(parent);
                List<string> sources = EnumerateProjectFiles(root).ToList();
                string volume = Path.GetPathRoot(parent);
                if (!string.IsNullOrEmpty(volume) && volume.Length >= 2 && volume[1] == ':')
                {
                    long bytes = sources.Sum(f => new FileInfo(f).Length + 4096L) + 1048576L;
                    if (new DriveInfo(volume).AvailableFreeSpace < bytes)
                        throw new IOException("备份空间不足。请至少腾出 "
                            + Math.Ceiling(bytes / 1048576d) + " MB 后再试。原文件已保留。");
                }
                string baseName = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                string snapshot = Path.Combine(parent, baseName);
                int suffix = 2;
                while (Directory.Exists(snapshot) || File.Exists(snapshot)) snapshot = Path.Combine(parent, baseName + "_" + suffix++);
                Directory.CreateDirectory(snapshot);
                BackupInfo info = new BackupInfo { path = snapshot, kind = kind, createdAt = DateTime.Now,
                    sha256 = new Dictionary<string, string>() };
                // A manifest is the publication point. An interrupted copy has no
                // manifest and cannot displace an older verified backup.
                foreach (string source in sources)
                {
                    string relative = source.Substring(root.Length + 1);
                    if (Names.Equals(relative, ManifestName))
                        throw new InvalidDataException("项目根目录存在与备份清单同名的文件。");
                    string destination = Path.Combine(snapshot, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(destination));
                    ProgressFiles.AtomicCopy(source, destination);
                    string hash = ProgressFiles.Hash(destination);
                    if (hash != ProgressFiles.Hash(source))
                        throw new IOException("备份期间文件有变化，请稍后重试：" + relative);
                    info.sha256.Add(relative, hash);
                    info.fileCount++;
                }
                if (info.fileCount == 0) throw new InvalidDataException("项目没有可备份的文件。");
                ProgressFiles.AtomicWrite(Path.Combine(snapshot, ManifestName), Json().Serialize(info));
                if (!manual)
                {
                    List<BackupInfo> backups = List("auto");
                    foreach (BackupInfo old in backups.Where(x => !Names.Equals(x.path, snapshot))
                        .Skip(Math.Max(1, autoKeep) - 1))
                    {
                        DeleteBackupDirectory(old.path, Path.Combine(backupRoot, "auto"));
                    }
                }
                return info;
            }
        }

        public bool AutoDue(int minutes)
        {
            BackupInfo latest = List("auto").FirstOrDefault();
            return latest == null || DateTime.Now - latest.createdAt >= TimeSpan.FromMinutes(Math.Max(1, minutes));
        }

        public List<BackupInfo> List(string kind)
        {
            if (kind != "manual" && kind != "auto") throw new ArgumentException("未知的备份类型。");
            string folder = Path.Combine(backupRoot, kind);
            if (!Directory.Exists(folder)) return new List<BackupInfo>();
            CheckDirectory(folder);
            List<BackupInfo> result = new List<BackupInfo>();
            foreach (string directory in Directory.GetDirectories(folder))
            {
                string manifest = Path.Combine(directory, ManifestName);
                if (!File.Exists(manifest)) continue;
                try
                {
                    CheckDirectory(directory);
                    if (!RegularFile(manifest)) continue;
                    BackupInfo info = Json().Deserialize<BackupInfo>(
                        File.ReadAllText(manifest, Encoding.UTF8));
                    info.path = directory;
                    info.kind = kind;
                    result.Add(info);
                }
                catch { }
            }
            return result.OrderByDescending(x => x.createdAt).ToList();
        }

        public void DeleteManual(string path)
        {
            lock (ProgressFiles.Gate)
            {
                RequireIdle();
                string target = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
                string parent = Path.Combine(backupRoot, "manual");
                if (!Names.Equals(Path.GetDirectoryName(target), parent)
                    || !RegularFile(Path.Combine(target, ManifestName)))
                    throw new InvalidOperationException("只能删除明确选中的完整手动备份。");
                CheckDirectory(target);
                DeleteBackupDirectory(target, parent);
            }
        }

        private void RequireIdle()
        {
            CheckDirectory(backupRoot);
            if (handingOff || RegularFile(pending))
                throw new IOException("上次恢复尚未完成。请保留备份目录，重新启动程序继续恢复。");
        }

        private void RequireSaved()
        {
            if (ProgressFiles.HasPendingSave(root))
                throw new IOException("尚有未完成的学习记录，已暂停恢复并保留原文件。");
        }

        public void BeginRestore(string snapshot)
        {
            ProcessStartInfo helper;
            // The running UI owns the session lock. Do not try to acquire it again,
            // or hold Gate while closing windows that must still save their drafts.
            lock (ProgressFiles.Gate)
            {
                RequireIdle();
                RequireSaved();
                helper = PrepareHelper(Preflight(snapshot));
                handingOff = true;
            }
            bool started = false;
            try
            {
                // A cancelled window close must never become a delayed restore
                // when the user exits normally a few seconds later.
                var cancel = new System.ComponentModel.CancelEventArgs();
                Application.Exit(cancel);
                if (cancel.Cancel) return;
                StartHelper(helper);
                started = true;
            }
            finally
            {
                if (!started) lock (ProgressFiles.Gate) handingOff = false;
            }
        }

        private ProcessStartInfo PrepareHelper(Snapshot selected)
        {
            string helperDirectory = Path.Combine(backupRoot, "restore-helper");
            EnsureDirectory(helperDirectory);
            string helper = Path.Combine(helperDirectory, "main.restore.exe");
            RegularFile(helper);
            ProgressFiles.AtomicCopy(Application.ExecutablePath, helper);
            ProcessStartInfo start = new ProcessStartInfo
            {
                FileName = helper,
                Arguments = "--restore-from \"" + selected.Directory + "\" --wait-pid " + Process.GetCurrentProcess().Id,
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = root
            };
            start.EnvironmentVariables["ENGLISH_DICTATION_PROJECT_ROOT"] = root;
            start.EnvironmentVariables[ExpectedSnapshot] = selected.Fingerprint;
            return start;
        }

        private static void StartHelper(ProcessStartInfo start)
        {
            using (Process process = Process.Start(start))
                if (process == null) throw new IOException("恢复助手无法启动，尚未替换任何文件。");
        }

        public void CompleteRestore(string snapshot, int waitPid)
        {
            try
            {
                using (Process prior = Process.GetProcessById(waitPid))
                    if (!prior.WaitForExit(120000))
                        throw new IOException("程序仍在运行，已取消本次恢复。");
            }
            catch (ArgumentException) { } // The owner has already exited.
            using (ProgressFiles.OpenSession(root))
                RestoreSnapshot(snapshot, Environment.GetEnvironmentVariable(ExpectedSnapshot), null);
            // No restart on any restore error, including a failed final verification.
            Process.Start(new ProcessStartInfo
            {
                FileName = Path.Combine(root, MainName), UseShellExecute = true, WorkingDirectory = root
            });
        }

        // Called inside the startup session lock, before any stores are opened.
        // Only a different executable needs a separate process to finish recovery.
        public bool ResumePendingRestore()
        {
            lock (ProgressFiles.Gate)
            {
                CheckDirectory(backupRoot);
                if (!RegularFile(pending)) return false;
                RequireSaved();
                RestorePlan plan = ReadPending();
                if (plan.NeedsProgram)
                {
                    StartHelper(PrepareHelper(plan.Selected));
                    return true;
                }
                Publish(plan, null);
                return false;
            }
        }

        // The helper owns the session lock. A checkpoint is used only for the
        // synthetic power-loss tests, including the instant before journal removal.
        internal void RestoreSnapshot(string snapshot, string expectedHash, Action<string> checkpoint)
        {
            lock (ProgressFiles.Gate)
            {
                RequireSaved();
                CheckDirectory(backupRoot);
                RestorePlan plan;
                if (RegularFile(pending))
                {
                    plan = ReadPending();
                    if (!Names.Equals(plan.Selected.Directory, Path.GetFullPath(snapshot).TrimEnd(Path.DirectorySeparatorChar)))
                        throw new IOException("另一份备份的恢复尚未完成，请先重启程序继续恢复。");
                    CheckIdentity(plan.Selected, expectedHash);
                }
                else
                {
                    Snapshot selected = Preflight(snapshot);
                    CheckIdentity(selected, expectedHash);
                    // The previous process has exited. Include its final draft and
                    // clock updates in a verified, non-rotating manual snapshot.
                    Snapshot safety = Inspect(Create(true, int.MaxValue).path);
                    plan = Plan(selected, safety);
                    var journal = new RestoreJournal
                    {
                        version = 1, selected = selected.Directory.Substring(backupRoot.Length + 1),
                        selectedHash = selected.Fingerprint, safety = safety.Directory.Substring(backupRoot.Length + 1),
                        safetyHash = safety.Fingerprint
                    };
                    ProgressFiles.AtomicWrite(pending, Json().Serialize(journal));
                    if (checkpoint != null) checkpoint("prepared");
                }
                Publish(plan, checkpoint);
            }
        }

        private RestorePlan ReadPending()
        {
            RestoreJournal journal;
            try { journal = Json().Deserialize<RestoreJournal>(File.ReadAllText(pending, Encoding.UTF8)); }
            catch (Exception error)
            {
                throw new InvalidDataException("恢复日志无法读取，已停止启动。请保留备份目录和恢复日志。", error);
            }
            if (journal == null || journal.version != 1 || string.IsNullOrEmpty(journal.selectedHash)
                || string.IsNullOrEmpty(journal.safetyHash) || string.IsNullOrEmpty(journal.selected)
                || string.IsNullOrEmpty(journal.safety) || Path.IsPathRooted(journal.selected)
                || Path.IsPathRooted(journal.safety) || !Names.Equals(Path.GetDirectoryName(journal.safety), "manual")
                || (!Names.Equals(Path.GetDirectoryName(journal.selected), "manual")
                    && !Names.Equals(Path.GetDirectoryName(journal.selected), "auto"))
                || Names.Equals(journal.selected, journal.safety))
                throw new InvalidDataException("恢复日志不完整，已停止启动并保留现场。");
            Snapshot selected = Inspect(Path.Combine(backupRoot, journal.selected));
            Snapshot safety = Inspect(Path.Combine(backupRoot, journal.safety));
            CheckIdentity(selected, journal.selectedHash);
            CheckIdentity(safety, journal.safetyHash);
            return Plan(selected, safety);
        }

        private static void CheckIdentity(Snapshot snapshot, string expected)
        {
            if (expected != null && expected != snapshot.Fingerprint)
                throw new InvalidDataException("恢复所需备份有变化，已停止恢复。请保留目录：" + snapshot.Directory);
        }

        private sealed class Change
        {
            internal string Name;
            internal string Before;
            internal string After;
        }

        private sealed class RestorePlan
        {
            internal Snapshot Selected;
            internal Snapshot Safety;
            internal readonly List<Change> Changes = new List<Change>();
            internal Change Program;
            internal bool NeedsProgram;
        }

        private static bool KeepLocal(string name)
        {
            return Names.Equals(name, @"data\preserve-archived-progress-v1.4.0.flag")
                || Names.Equals(name, "wrong_words.pre-migration.json");
        }

        private void CheckSnapshotScope(Snapshot selected)
        {
            // Do not import a non-isolated executable or replace the marker
            // when a backup from another installation is copied here by hand.
            const string marker = "isolated-build.txt";
            string expected;
            selected.Files.TryGetValue(marker, out expected);
            string local = CurrentHash(marker);
            if (expected != local) throw new InvalidDataException("备份与当前安装的隔离标记不一致，已停止恢复。");
        }

        private RestorePlan Plan(Snapshot selected, Snapshot safety)
        {
            CheckSnapshotScope(selected);
            var plan = new RestorePlan { Selected = selected, Safety = safety };
            foreach (string record in Records)
            {
                if (!selected.Files.ContainsKey(record)
                    && (safety.Files.ContainsKey(record) || RegularFile(Path.Combine(root, record))))
                    throw MissingRecord(record);
            }
            // Pre-check *all* destinations before the first change on every retry.
            // An unrelated edit is neither the previous nor the selected generation.
            foreach (string name in safety.Files.Keys.Union(selected.Files.Keys, Names).OrderBy(x => x, Names))
            {
                if (Names.Equals(name, "main-error.log")) continue;
                string before, after;
                safety.Files.TryGetValue(name, out before);
                selected.Files.TryGetValue(name, out after);
                // An older backup may predate the first exercise in either slot.
                if (before != null && (KeepLocal(name) || (OptionalPractice.Contains(name, Names) && after == null)))
                    after = before;
                var change = new Change { Name = name, Before = before, After = after };
                string current = CurrentHash(name);
                if (current != before && current != after) throw Conflict(name);
                if (current != null && current != after && (File.GetAttributes(Path.Combine(root, name))
                    & FileAttributes.ReadOnly) != 0)
                    throw new IOException("要恢复的文件为只读，请检查后重试：" + name);
                if (Names.Equals(name, MainName))
                {
                    plan.Program = change;
                    plan.NeedsProgram = current != after;
                }
                else plan.Changes.Add(change);
            }
            return plan;
        }

        private string CurrentHash(string name)
        {
            string path = Path.Combine(root, name);
            CheckDirectory(Path.GetDirectoryName(path));
            return RegularFile(path) ? ProgressFiles.Hash(path) : null;
        }

        private static IOException Conflict(string name)
        {
            return new IOException("恢复期间文件有其他变化，已暂停恢复。请保留现场并核对：" + name);
        }

        private void Publish(RestorePlan plan, Action<string> checkpoint)
        {
            // Install new books before moving superseded ones. Keep the recovery-
            // capable executable installed until every data file passes verification.
            foreach (Change change in plan.Changes.OrderBy(x => x.After == null))
                PublishOne(plan, change, checkpoint);
            foreach (Change change in plan.Changes)
                if (CurrentHash(change.Name) != change.After) throw Conflict(change.Name);
            if (plan.Program != null) PublishOne(plan, plan.Program, checkpoint);
            if (checkpoint != null) checkpoint("verified");
            File.Delete(pending);
        }

        private void PublishOne(RestorePlan plan, Change change, Action<string> checkpoint)
        {
            string name = change.Name;
            string current = CurrentHash(name);
            if (current == change.After) return;
            if (current != change.Before) throw Conflict(name);
            string target = Path.Combine(root, name);
            if (change.After == null)
            {
                string group = Path.GetFileName(plan.Safety.Directory) + "-"
                    + plan.Safety.Fingerprint.Substring(0, 10).Replace('/', '_');
                string archive = Path.Combine(backupRoot, "restore-extra", group, name);
                EnsureDirectory(Path.GetDirectoryName(archive));
                File.Move(target, archive);
            }
            else
            {
                string source = Path.Combine(plan.Selected.Directory, name);
                EnsureDirectory(Path.GetDirectoryName(target));
                // Keep writers out between the digest check and the atomic copy.
                using (FileStream input = File.OpenRead(source))
                {
                    if (ProgressFiles.Hash(source) != change.After) throw Conflict(name);
                    ProgressFiles.AtomicCopy(source, target);
                }
            }
            if (CurrentHash(name) != change.After) throw Conflict(name);
            if (checkpoint != null) checkpoint(name);
        }

        internal void CheckSnapshot(string snapshot)
        {
            Snapshot selected = Inspect(snapshot);
            foreach (string name in Records)
                if (!selected.Files.ContainsKey(name) && RegularFile(Path.Combine(root, name)))
                    throw MissingRecord(name);
        }

        private static InvalidDataException MissingRecord(string name)
        {
            return new InvalidDataException("备份缺少当前已有的学习记录，已停止恢复：" + name);
        }

        private Snapshot Preflight(string directory)
        {
            Snapshot selected = Inspect(directory);
            CheckSnapshotScope(selected);
            foreach (string name in Records.Concat(OptionalPractice))
            {
                if (OptionalPractice.Contains(name, Names) && !selected.Files.ContainsKey(name)) continue;
                string local = Path.Combine(root, name);
                if (RegularFile(local))
                {
                    if (!selected.Files.ContainsKey(name)) throw MissingRecord(name);
                    // Never replace a future release's record with this version.
                    RecordVersion current = ReadRecord<RecordVersion>(local);
                    if (current == null || current.version != 1)
                        throw new InvalidDataException("当前学习记录的版本不受支持，已停止恢复：" + name);
                }
                if (selected.Files.ContainsKey(name))
                    ValidateRecord(Path.Combine(selected.Directory, name), name);
            }
            if (!selected.Files.Keys.Any(name => IsBook(name)
                && new FileInfo(Path.Combine(selected.Directory, name)).Length > 0)
                && EnumerateProjectFiles(root).Any(file => IsBook(file.Substring(root.Length + 1))))
                throw new InvalidDataException("备份缺少词书文件，已停止恢复。");
            return selected;
        }

        private static bool IsBook(string name)
        {
            string parent = Path.GetDirectoryName(name);
            return !string.IsNullOrEmpty(parent) && Names.Equals(Path.GetDirectoryName(parent), "data")
                && Names.Equals(Path.GetExtension(name), ".csv");
        }

        private sealed class RecordVersion
        {
            public int version { get; set; }
        }

        private static T ReadRecord<T>(string path)
        {
            try { return Json().Deserialize<T>(File.ReadAllText(path, new UTF8Encoding(false, true))); }
            catch (Exception error)
            {
                throw new InvalidDataException("学习记录无法读取，已停止恢复：" + Path.GetFileName(path), error);
            }
        }

        // Deserialize only. Store constructors may migrate, save or advance the day.
        private static void ValidateRecord(string file, string name)
        {
            if (Names.Equals(name, "study_state.json"))
            {
                StudyState state = ReadRecord<StudyState>(file);
                if (StudyState.Readable(state)) return;
            }
            else if (Names.Equals(name, "notebook_state.json"))
            {
                NotebookState state = ReadRecord<NotebookState>(file);
                if (state != null && state.version == 1 && state.records != null && state.recent != null
                    && state.reviewCorrectTarget >= 1 && state.reviewCorrectTarget <= 99
                    && state.records.All(x => x != null && x.word != null && Notebooks.All.Contains(x.notebook))) return;
            }
            else
            {
                PracticeState state = ReadRecord<PracticeState>(file);
                if (PracticeStore.Readable(state)) return;
            }
            throw new InvalidDataException("备份中的学习记录不完整或版本不受支持：" + name);
        }

        private Snapshot Inspect(string snapshot)
        {
            string candidate = Path.GetFullPath(snapshot).TrimEnd(Path.DirectorySeparatorChar);
            string parent = Path.GetDirectoryName(candidate);
            string manifest = Path.Combine(candidate, ManifestName);
            if (!Names.Equals(parent, Path.Combine(backupRoot, "manual"))
                && !Names.Equals(parent, Path.Combine(backupRoot, "auto")))
                throw new InvalidOperationException("不是有效的项目备份。");
            CheckDirectory(candidate);
            if (!RegularFile(manifest)) throw new InvalidDataException("未找到备份清单，已停止恢复。");

            BackupInfo info;
            string content = File.ReadAllText(manifest, Encoding.UTF8);
            try { info = Json().Deserialize<BackupInfo>(content); }
            catch (Exception error) { throw new InvalidDataException("备份清单无法读取。", error); }
            if (info == null || info.fileCount < 1 || (info.sha256 != null && info.sha256.Count != info.fileCount))
                throw new InvalidDataException("备份清单不完整。");

            var result = new Snapshot { Directory = candidate };
            foreach (string file in SnapshotFiles(candidate))
            {
                if (Names.Equals(file, manifest)) continue;
                string name = file.Substring(candidate.Length + 1);
                if (Names.Equals(name, MainName) && new FileInfo(file).Length == 0)
                    throw new InvalidDataException("备份中的主程序为空，已停止恢复。");
                if (name.StartsWith(@"backups\", StringComparison.OrdinalIgnoreCase)
                    || name.StartsWith(@"data\_progress-save\", StringComparison.OrdinalIgnoreCase)
                    || name.Split(Path.DirectorySeparatorChar).Contains(".git", Names)
                    || result.Files.ContainsKey(name))
                    throw new InvalidDataException("备份包含不可恢复的目录或重复文件：" + name);
                string hash = ProgressFiles.Hash(file);
                string expected;
                if (info.sha256 != null && (!info.sha256.TryGetValue(name, out expected) || expected != hash))
                    throw new InvalidDataException("备份内容校验失败，已停止恢复：" + name);
                result.Files.Add(name, hash);
            }
            if (info.fileCount != result.Files.Count || (RegularFile(Path.Combine(root, MainName))
                && !result.Files.ContainsKey(MainName)))
                throw new InvalidDataException("备份文件不完整，已停止恢复。");

            // Count-only legacy manifests lack historical hashes. Pin actual bytes
            // at selection so even these backups cannot silently change on retry.
            var identity = new StringBuilder(content);
            identity.Append('\n').Append(candidate.Substring(backupRoot.Length + 1));
            foreach (var file in result.Files.OrderBy(x => x.Key, Names))
                identity.Append('\n').Append(file.Key).Append('\t').Append(file.Value);
            using (SHA256 sha = new SHA256CryptoServiceProvider())
                result.Fingerprint = Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(identity.ToString())));
            return result;
        }

        private static IEnumerable<string> SnapshotFiles(string folder)
        {
            foreach (string file in Directory.GetFiles(folder))
            {
                if (!RegularFile(file)) throw new IOException("备份文件已移除：" + file);
                yield return file;
            }
            foreach (string child in Directory.GetDirectories(folder))
            {
                if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("备份目录包含链接，已停止恢复：" + child);
                foreach (string file in SnapshotFiles(child)) yield return file;
            }
        }

        // File.Exists also returns false for inaccessible paths. Only absence is
        // safe to treat as a missing journal, missing file or new destination.
        private static bool RegularFile(string file)
        {
            FileAttributes attributes;
            try { attributes = File.GetAttributes(file); }
            catch (FileNotFoundException) { return false; }
            catch (DirectoryNotFoundException) { return false; }
            if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                throw new IOException("文件位置存在目录或链接，已停止操作：" + file);
            return true;
        }

        private void CheckDirectory(string directory)
        {
            if (Names.Equals(directory, root)) return;
            if (!directory.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new IOException("目录超出项目范围。");
            CheckDirectory(Path.GetDirectoryName(directory));
            FileAttributes attributes;
            try { attributes = File.GetAttributes(directory); }
            catch (FileNotFoundException) { return; }
            catch (DirectoryNotFoundException) { return; }
            if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
                throw new IOException("目录位置存在文件或链接，已停止操作：" + directory);
        }

        private void EnsureDirectory(string directory)
        {
            CheckDirectory(directory);
            Directory.CreateDirectory(directory);
        }

        private IEnumerable<string> EnumerateProjectFiles(string directory)
        {
            foreach (string file in Directory.GetFiles(directory))
            {
                if (IsTransientDevelopmentFile(file) || Names.Equals(file, Path.Combine(root, "main-error.log"))) continue;
                if (!RegularFile(file)) throw new IOException("备份期间文件已移除：" + file);
                yield return file;
            }
            foreach (string child in Directory.GetDirectories(directory))
            {
                if (string.Equals(Path.GetFullPath(child).TrimEnd(Path.DirectorySeparatorChar),
                    backupRoot, StringComparison.OrdinalIgnoreCase)) continue;
                DirectoryInfo info = new DirectoryInfo(child);
                if (string.Equals(info.Name, ".git", StringComparison.OrdinalIgnoreCase)) continue;
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                if (IsTransientDevelopmentDirectory(info)) continue;
                foreach (string file in EnumerateProjectFiles(child)) yield return file;
            }
        }

        private bool IsTransientDevelopmentDirectory(DirectoryInfo directory)
        {
            string dataRoot = Path.GetFullPath(Path.Combine(root, "data"))
                .TrimEnd(Path.DirectorySeparatorChar);
            string parent = Path.GetFullPath(directory.Parent.FullName)
                .TrimEnd(Path.DirectorySeparatorChar);
            if (!string.Equals(parent, dataRoot, StringComparison.OrdinalIgnoreCase)) return false;
            if (Names.Equals(directory.Name, "_progress-save")) return true;
            bool transient = directory.Name.StartsWith("_", StringComparison.OrdinalIgnoreCase)
                || Names.Equals(directory.Name, "tmp");
            // 1.x allowed these names for a real wordbook. Preserve folders
            // containing units, even though new imports reject reserved names.
            return transient && !directory.EnumerateFiles("*.csv", SearchOption.TopDirectoryOnly).Any();
        }

        private bool IsTransientDevelopmentFile(string file)
        {
            string dataRoot = Path.GetFullPath(Path.Combine(root, "data"))
                .TrimEnd(Path.DirectorySeparatorChar);
            string parent = Path.GetFullPath(Path.GetDirectoryName(file))
                .TrimEnd(Path.DirectorySeparatorChar);
            if (!string.Equals(parent, dataRoot, StringComparison.OrdinalIgnoreCase)) return false;
            string name = Path.GetFileName(file);
            return name.StartsWith("_", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("formal-", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("install-v", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("notebook-report-", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("notebook-v", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("study-report-", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("study-v", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("pos-audit-", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("example-audit-", StringComparison.OrdinalIgnoreCase);
        }

        private static void DeleteBackupDirectory(string path, string expectedParent)
        {
            string target = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
            string parent = Path.GetFullPath(expectedParent).TrimEnd(Path.DirectorySeparatorChar);
            string actualParent = Path.GetDirectoryName(target).TrimEnd(Path.DirectorySeparatorChar);
            if (!string.Equals(parent, actualParent, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("备份清理目标超出允许范围：" + target);
            if (!Directory.Exists(target)) return;
            ClearDeleteAttributes(target);
            Directory.Delete(target, true);
        }

        private static void ClearDeleteAttributes(string directory)
        {
            FileAttributes attributes = File.GetAttributes(directory);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("备份目录包含链接，拒绝清理：" + directory);
            foreach (string file in Directory.GetFiles(directory))
            {
                if (RegularFile(file)) File.SetAttributes(file, File.GetAttributes(file) & ~FileAttributes.ReadOnly);
            }
            foreach (string child in Directory.GetDirectories(directory))
                ClearDeleteAttributes(child);
            File.SetAttributes(directory, attributes & ~FileAttributes.ReadOnly);
        }
    }
}
