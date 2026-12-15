using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace EnglishDictationTool
{
    internal static class BackupRecoveryTests
    {
        private const string Guard = @"data\preserve-archived-progress-v1.4.0.flag";
        private const string Journal = @"backups\restore-pending.json";
        private const string Archive = @"backups\before-v2\kept\study_state.json";
        private const string Book = @"data\book\unit.csv";
        private const string Drill = "drill_state.json";
        private static readonly string[] Core = { "study_state.json", "practice_state.json", "notebook_state.json" };

        private sealed class PowerLoss : Exception { }

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception("Backup recovery: " + message);
        }

        private static void Rejected(Action action, string reason)
        {
            try { action(); }
            catch (InvalidDataException) { return; }
            catch (IOException) { return; }
            catch (InvalidOperationException) { return; }
            throw new Exception("Backup recovery accepted " + reason);
        }

        private static void Put(string dir, string name, string value)
        {
            string path = Path.Combine(dir, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, value, new UTF8Encoding(false));
        }

        private static string Get(string dir, string name)
        {
            return File.ReadAllText(Path.Combine(dir, name), Encoding.UTF8);
        }

        private static bool Has(string dir, string name)
        {
            return File.Exists(Path.Combine(dir, name));
        }

        private static void Records(string dir, string label)
        {
            Put(dir, "study_state.json", "{\"version\":1,\"settings\":{},\"words\":[],\"lists\":[],"
                + "\"priorityWords\":[],\"undo\":[],\"activeListId\":\"" + label + "\"}");
            Put(dir, "practice_state.json", "{\"version\":1,\"attempts\":[],\"completed\":[],"
                + "\"undo\":[],\"current\":null,\"fixture\":\"" + label + "\"}");
            Put(dir, "notebook_state.json", "{\"version\":1,\"records\":[],\"recent\":[],"
                + "\"reviewCorrectTarget\":3,\"defaultFavoriteFolderId\":\"" + label + "\"}");
            Put(dir, Book, "english,chinese\r\n" + label + ",测试\r\n");
        }

        private sealed class Fixture
        {
            internal readonly string Root;
            internal readonly BackupService Service;
            internal readonly BackupInfo Selected;

            internal Fixture(string root, string tag, bool differentProgram = false,
                Action<string> beforeBackup = null)
            {
                Root = Path.Combine(root, tag);
                Records(Root, "selected");
                Put(Root, "main.exe", "snapshot program");
                Put(Root, "new-from-backup.txt", "restored file");
                Put(Root, "wrong_words.pre-migration.json", "earlier");
                if (beforeBackup != null) beforeBackup(Root);
                Service = new BackupService(Root);
                Selected = Service.Create(false, 2);
                File.Delete(Path.Combine(Root, "new-from-backup.txt"));
                Records(Root, "latest");
                Put(Root, "main.exe", differentProgram ? "current program" : "snapshot program");
                Put(Root, "wrong_words.pre-migration.json", "original migration");
                Put(Root, "extra.txt", "only in latest");
                Put(Root, Guard, "local flag");
                Put(Root, Archive, "permanent archive");
            }

            internal void Interrupt(string stop)
            {
                bool reached = false;
                using (ProgressFiles.OpenSession(Root))
                {
                    try
                    {
                        Service.RestoreSnapshot(Selected.path, null, delegate(string stage)
                        {
                            Check(Has(Root, Journal), "journal must precede publication");
                            if (stage == "main.exe")
                            {
                                foreach (string name in Core)
                                    Check(Get(Root, name) == Get(Selected.path, name), "executable switched early");
                                Check(!Has(Root, "extra.txt"), "executable before old-file quarantine");
                            }
                            if (stage == stop) throw new PowerLoss();
                        });
                    }
                    catch (PowerLoss) { reached = true; }
                }
                Check(reached && Has(Root, Journal), "checkpoint " + stop);
                Check(Service.List("manual").Count == 1, "exactly one safety backup");
            }

            internal void Resume()
            {
                using (ProgressFiles.OpenSession(Root))
                    Check(!new BackupService(Root).ResumePendingRestore(), "unexpected executable replacement");
            }

            internal void Verify()
            {
                Check(!Has(Root, Journal), "journal removed after verification");
                foreach (string name in Core.Concat(new[] { Book, "main.exe", "new-from-backup.txt" }))
                    Check(Get(Root, name) == Get(Selected.path, name), "restored " + name);
                Check(!Has(Root, "extra.txt"), "old-only file quarantined");
                Check(Get(Root, Guard) == "local flag", "local guard retained");
                Check(Get(Root, Archive) == "permanent archive", "pre-upgrade archive untouched");
                Check(Get(Root, "wrong_words.pre-migration.json") == "original migration", "migration retained");
                BackupInfo safety = Service.List("manual").Single();
                Service.CheckSnapshot(safety.path);
                Check(Get(safety.path, "practice_state.json").Contains("latest"), "last saved work preserved");
                Check(Get(safety.path, "extra.txt") == "only in latest", "extra retained in safety copy");
                Check(Get(safety.path, Guard) == "local flag", "guard retained in safety copy");
                Check(!Has(safety.path, Archive) && !Has(safety.path, @"data\_progress-save\session.lock"),
                    "internal state excluded from safety copy");
                Resume();
                Check(Service.List("manual").Count == 1, "normal startup must not replay");
            }

            internal void MustReject(string reason)
            {
                using (ProgressFiles.OpenSession(Root))
                    Rejected(delegate { Service.RestoreSnapshot(Selected.path, null, null); }, reason);
                Check(!Has(Root, Journal) && !Service.List("manual").Any(), "failed preflight touched backups: " + reason);
                Check(Get(Root, Guard) == "local flag" && Get(Root, Book).Contains("latest")
                    && Has(Root, "extra.txt") && !Has(Root, "new-from-backup.txt"), "preflight changed files: " + reason);
            }
        }

        private static void SaveManifest(BackupInfo snapshot)
        {
            Put(snapshot.path, "backup_manifest.json", new JavaScriptSerializer().Serialize(snapshot));
        }

        public static void Run(string root)
        {
            string dir = Path.Combine(root, "br-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Checkpoints(dir);
            Preflight(dir);
            GuardCases(dir);
            ManualRoundTrip(dir);
            DrillCases(dir);
            Conflicts(dir);
            IoFailure(dir);
        }

        private static void Checkpoints(string root)
        {
            int index = 0;
            foreach (string stop in new[] { "prepared", Book, "new-from-backup.txt", "notebook_state.json",
                "practice_state.json", "study_state.json", "extra.txt", "main.exe", "verified" })
            {
                var fixture = new Fixture(root, "cut" + index++, true);
                fixture.Interrupt(stop);
                if (stop != "main.exe" && stop != "verified")
                    Check(Get(fixture.Root, "main.exe") == "current program", "old executable stays usable after " + stop);
                Rejected(delegate { fixture.Service.Create(false, 1); }, "automatic rotation while pending");
                Rejected(delegate { fixture.Service.DeleteManual(fixture.Service.List("manual").Single().path); },
                    "safety deletion while pending");
                using (ProgressFiles.OpenSession(fixture.Root))
                    new BackupService(fixture.Root).RestoreSnapshot(fixture.Selected.path, null, null);
                fixture.Verify();
            }
        }

        private static void Preflight(string root)
        {
            int index = 0;
            foreach (string missing in Core.Where(x => x != "practice_state.json").Concat(new[] { "main.exe", Book }))
            {
                var fixture = new Fixture(root, "missing" + index++, false,
                    delegate(string dir) { File.Delete(Path.Combine(dir, missing)); });
                fixture.MustReject("complete manifest without " + missing);
            }
            var crossed = new Fixture(root, "isolated");
            Put(crossed.Root, "isolated-build.txt", "isolated locally");
            crossed.MustReject("ordinary backup cannot replace the isolated build");
            var other = new Fixture(root, "different-marker", false,
                delegate(string dir) { Put(dir, "isolated-build.txt", "other installation"); });
            Put(other.Root, "isolated-build.txt", "current installation");
            other.MustReject("unrelated preview backup cannot replace the installation");
            var corrupt = new Fixture(root, "corrupt");
            Put(corrupt.Selected.path, Book, "same path, changed bytes");
            corrupt.MustReject("modified backup");
            var malformed = new Fixture(root, "bad-state", false,
                delegate(string dir) { Put(dir, "study_state.json", "{\"version\":1}"); });
            malformed.MustReject("malformed study data");
            var emptyPractice = new Fixture(root, "empty-practice", false,
                delegate(string dir) { Put(dir, "practice_state.json", "{\"version\":1}"); });
            emptyPractice.MustReject("empty practice data");
            var badFrame = new Fixture(root, "null-undo", false, delegate(string dir)
            {
                string path = "study_state.json";
                Put(dir,path, Get(dir,path).Replace("\"undo\":[]","\"undo\":[null]"));
            });
            badFrame.MustReject("malformed undo must not be published");
            var badAttempt = new Fixture(root, "null-attempt", false, delegate(string dir)
            {
                Put(dir,"practice_state.json","{\"version\":1,\"attempts\":[null]}");
            });
            badAttempt.MustReject("malformed attempt must not be published");
            var stale = new Fixture(root, "partial");
            File.Delete(Path.Combine(stale.Selected.path, "practice_state.json"));
            stale.MustReject("missing file after publication");
            var wrongVersion = new Fixture(root, "future", false,
                delegate(string dir) { Put(dir, "practice_state.json", "{\"version\":2}"); });
            wrongVersion.MustReject("future backup format");
            var futureLocal = new Fixture(root, "future-local");
            Put(futureLocal.Root, "practice_state.json", "{\"version\":2}");
            futureLocal.MustReject("future local format");
            Check(Get(futureLocal.Root, "practice_state.json") == "{\"version\":2}", "future state remains unchanged");
            var pending = new Fixture(root, "save");
            Put(pending.Root, @"data\_progress-save\commit.json", "incomplete");
            pending.MustReject("unfinished progress save");
            var invalid = new Fixture(root, "manifest");
            Put(invalid.Selected.path, "backup_manifest.json", "{");
            invalid.MustReject("invalid manifest");
            var reserved = new Fixture(root, "reserved");
            Put(reserved.Selected.path, Archive, "must not replace upgrade archive");
            reserved.Selected.fileCount++;
            reserved.Selected.sha256 = null;
            SaveManifest(reserved.Selected);
            reserved.MustReject("legacy backup nested backups directory");
            Check(Get(reserved.Root, Archive) == "permanent archive", "upgrade archive protected");
        }

        private static void GuardCases(string root)
        {
            var present = new Fixture(root, "guard", false,
                delegate(string dir) { Put(dir, Guard, "snapshot flag"); });
            present.Interrupt("prepared");
            present.Resume();
            present.Verify();
            var inherited = new Fixture(root, "inherit", false,
                delegate(string dir) { Put(dir, Guard, "snapshot flag"); });
            File.Delete(Path.Combine(inherited.Root, Guard));
            inherited.Interrupt("prepared");
            inherited.Resume();
            Check(Get(inherited.Root, Guard) == "snapshot flag", "restore guard when absent locally");
            var legacy = new Fixture(root, "legacy");
            legacy.Selected.sha256 = null;
            SaveManifest(legacy.Selected);
            legacy.Interrupt(Book);
            string old = Get(legacy.Selected.path, Book);
            Put(legacy.Selected.path, Book, "different");
            Rejected(legacy.Resume, "count-only backup changed during replay");
            Put(legacy.Selected.path, Book, old);
            legacy.Resume();
            legacy.Verify();
            foreach (string empty in new[] { "main.exe", Book })
            {
                var truncated = new Fixture(root, empty == Book ? "empty-book" : "empty-program");
                truncated.Selected.sha256 = null;
                SaveManifest(truncated.Selected);
                Put(truncated.Selected.path, empty, "");
                truncated.MustReject("empty legacy " + empty);
            }
            var shortLegacy = new Fixture(root, "legacy-short");
            shortLegacy.Selected.sha256 = null;
            SaveManifest(shortLegacy.Selected);
            File.Delete(Path.Combine(shortLegacy.Selected.path, Book));
            shortLegacy.MustReject("truncated count-only backup");
        }

        private static void DrillCases(string root)
        {
            var early = new Fixture(root,"before-free",false,delegate(string dir)
            {
                File.Delete(Path.Combine(dir,"practice_state.json"));
                Put(dir,@"data\_legacy\unit.csv","one");
                Put(dir,@"data\tmp\unit.csv","two");
            });
            string free = Get(early.Root,"practice_state.json");
            Check(Get(early.Selected.path,@"data\_legacy\unit.csv") == "one"
                && Get(early.Selected.path,@"data\tmp\unit.csv") == "two","old book names still backed up");
            using (ProgressFiles.OpenSession(early.Root)) early.Service.RestoreSnapshot(early.Selected.path,null,null);
            Check(Get(early.Root,"practice_state.json") == free,"snapshot before first free session keeps newer free practice");
            var previous = new Fixture(root, "old-drill");
            string local = Get(previous.Root, "practice_state.json");
            Put(previous.Root, Drill, local);
            previous.Interrupt(Book);
            previous.Resume();
            previous.Verify();
            Check(Get(previous.Root, Drill) == local && Get(previous.Service.List("manual").Single().path, Drill) == local,
                "legacy restore preserves independent drill and safety copy");

            Action<string> addDrill = delegate(string dir) { Put(dir, Drill, Get(dir, "practice_state.json")); };
            var both = new Fixture(root, "both-drill", false, addDrill);
            Put(both.Root, Drill, local);
            both.Interrupt(Drill);
            both.Resume();
            both.Verify();
            Check(Get(both.Root, Drill) == Get(both.Selected.path, Drill)
                && Get(both.Service.List("manual").Single().path, Drill) == local, "restore existing drill");

            var first = new Fixture(root, "first-drill", false, addDrill);
            File.Delete(Path.Combine(first.Root, Drill));
            first.Interrupt("prepared");
            first.Resume();
            Check(Get(first.Root, Drill) == Get(first.Selected.path, Drill), "install drill when absent locally");

            var broken = new Fixture(root, "bad-drill", false,
                delegate(string dir) { Put(dir, Drill, "{\"version\":1,\"attempts\":\"invalid\"}"); });
            Put(broken.Root, Drill, local);
            broken.MustReject("malformed independent drill");
            Check(Get(broken.Root, Drill) == local, "invalid backup must leave local drill intact");
            var future = new Fixture(root, "future-drill", false, addDrill);
            Put(future.Root, Drill, "{\"version\":2}");
            future.MustReject("overwriting a future independent drill");
            Check(Get(future.Root, Drill) == "{\"version\":2}", "future drill retained");
        }

        private static void ManualRoundTrip(string root)
        {
            var fixture = new Fixture(root, "manual");
            var latest = Core.ToDictionary(name => name, name => Get(fixture.Root, name));
            using (ProgressFiles.OpenSession(fixture.Root))
                fixture.Service.RestoreSnapshot(fixture.Selected.path, null, null);
            fixture.Verify();
            string safety = fixture.Service.List("manual").Single().path;
            using (ProgressFiles.OpenSession(fixture.Root))
                fixture.Service.RestoreSnapshot(safety, null, null);
            Check(fixture.Service.List("manual").Count == 2, "manual restore also creates a safety snapshot");
            foreach (var pair in latest)
                Check(Get(fixture.Root, pair.Key) == pair.Value, "safety round trip: " + pair.Key);
            Check(Get(fixture.Root, "extra.txt") == "only in latest" && !Has(fixture.Root, "new-from-backup.txt"),
                "manual restore reinstates quarantined files");
            Check(Get(fixture.Root, Guard) == "local flag" && Get(fixture.Root, Archive) == "permanent archive",
                "local protections survive manual rollback");
        }

        private static void Conflicts(string root)
        {
            var fixture = new Fixture(root, "conflict");
            fixture.Interrupt(Book);
            string latest = Get(fixture.Root, "study_state.json");
            Put(fixture.Root, "study_state.json", "newer external save");
            Rejected(fixture.Resume, "unrecognized current state");
            Check(Get(fixture.Root, "study_state.json") == "newer external save"
                && !Has(fixture.Root, "new-from-backup.txt"), "precheck before all replay writes");
            Put(fixture.Root, "study_state.json", latest);
            string safety = fixture.Service.List("manual").Single().path;
            string original = Get(safety, "practice_state.json");
            Put(safety, "practice_state.json", "damaged");
            Rejected(fixture.Resume, "damaged safety copy");
            Put(safety, "practice_state.json", original);
            string journal = Get(fixture.Root, Journal);
            Put(fixture.Root, Journal, "{");
            Rejected(fixture.Resume, "malformed journal");
            Put(fixture.Root, Journal, "{\"version\":1}");
            Rejected(fixture.Resume, "incomplete journal");
            Put(fixture.Root, Journal, journal);
            Rejected(delegate { fixture.Service.RestoreSnapshot(safety, null, null); }, "switching snapshots during retry");
            var source = fixture.Selected;
            string data = Get(source.path, Book);
            Put(source.path, Book, "altered");
            source.sha256[Book] = ProgressFiles.Hash(Path.Combine(source.path, Book));
            SaveManifest(source);
            Rejected(fixture.Resume, "replaced snapshot and recomputed manifest");
            Check(Has(fixture.Root, Journal) && !Has(fixture.Root, "new-from-backup.txt"), "failed retry preserves journal");
            Put(source.path, Book, data);
            source.sha256[Book] = ProgressFiles.Hash(Path.Combine(source.path, Book));
            SaveManifest(source);
            fixture.Resume();
            fixture.Verify();
        }

        private static void IoFailure(string root)
        {
            var fixture = new Fixture(root, "locked");
            using (ProgressFiles.OpenSession(fixture.Root))
            using (File.Open(Path.Combine(fixture.Root, "practice_state.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
                Rejected(delegate { fixture.Service.RestoreSnapshot(fixture.Selected.path, null, null); },
                    "replacement of a file held open for reading");
            Check(Has(fixture.Root, Journal) && Get(fixture.Root, Book).Contains("selected")
                && Get(fixture.Root, "practice_state.json").Contains("latest"), "I/O failure leaves retryable journal");
            fixture.Resume();
            fixture.Verify();
        }
    }
}
