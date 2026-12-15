using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace EnglishDictationTool
{
    internal static class V135Tests
    {
        public static int Run(string outputDirectory)
        {
            Directory.CreateDirectory(outputDirectory);
            string fixture = Path.Combine(outputDirectory, "guide-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(fixture);
            List<string> failures = new List<string>();

            // Keep the exact 1.3.5 revision-2 checkpoint available on downgrade.
            var progressStore = new OnboardingProgressStore(fixture);
            string progressFile = Path.Combine(fixture, "onboarding_state.json");
            var initial = progressStore.Load();
            if (initial.completed || initial.step != 0) failures.Add("new tutorial state");
            var json = new JavaScriptSerializer();
            for (int i = 0; i < 21; i++)
            {
                File.WriteAllText(progressFile, json.Serialize(new {
                    version = "1.3.5", revision = 2, step = i, completed = false, skipped = false
                }), new UTF8Encoding(false));
                var progress = progressStore.Load();
                int expected = i == 0 ? 0 : i < 4 ? 1 : i < 8 ? 2 : i < 13 ? 3 : 4;
                if (progress.completed || progress.step != expected) failures.Add("legacy checkpoint " + i);
                progressStore.Save(progress);
                var saved = json.Deserialize<OnboardingProgress>(File.ReadAllText(progressFile));
                if (saved.revision != 2 || saved.step != i || saved.quickStep != expected
                    || progressStore.Load().step != expected) failures.Add("checkpoint roundtrip " + i);
            }

            foreach (bool skipped in new[] { false, true })
            {
                var raw = json.Serialize(new { version = "1.3.5", revision = 2, step = 20, completed = true, skipped });
                File.WriteAllText(progressFile, raw, new UTF8Encoding(false));
                var progress = progressStore.Load();
                if (!progress.completed || progress.skipped != skipped || File.ReadAllText(progressFile) != raw)
                    failures.Add("preserve legacy completion " + skipped);
            }
            File.WriteAllText(progressFile, "{\"version\":\"1.3.5\",\"completed\":true,\"step\":8}");
            if (progressStore.Load().completed) failures.Add("reset legacy automatic tour");
            File.WriteAllText(progressFile, "{\"version\":\"future\",\"revision\":10}");
            if (!progressStore.Load().completed) failures.Add("newer tutorial state overwritten");

            var steps = OnboardingController.StepsForTests();
            var targets = new[] { "mode_wheel", "example", "phrase", "settings", "tab:自由练习" };
            if (steps.Length != OnboardingController.StepCount || steps.Length != targets.Length)
                failures.Add("tutorial step count");
            var chapters = new HashSet<int>();
            for (int i = 0; i < steps.Length; i++)
            {
                if (steps[i].Target != targets[i] || string.IsNullOrWhiteSpace(steps[i].Path))
                    failures.Add("tutorial destination " + i);
                chapters.Add(steps[i].Chapter);
                initial.step = i;
                progressStore.Save(initial);
                if (progressStore.Load().step != i) failures.Add("resume step " + i);
            }
            if (chapters.Count != OnboardingController.ChapterCount) failures.Add("tutorial chapter count");
            initial.completed = true;
            progressStore.Save(initial);
            if (!progressStore.Load().completed) failures.Add("complete tutorial");

            string beforeDemo = File.ReadAllText(progressFile);
            var options = StudySettings.Defaults();
            options.previewKey = (int)Keys.F5;
            options.exampleHintKey = (int)Keys.F6;
            options.pauseKey = (int)Keys.F8;
            options.favoriteKey = (int)(Keys.Control | Keys.K);
            var demo = new GuidePractice();
            var desktop = new Rectangle(-1920, 0, 1920, 1040);
            var centered = Rectangle.Empty;
            for (int i = 0; i < steps.Length; i++)
            {
                using (var card = new GuideCalloutForm(steps[i], i, steps.Length, OnboardingController.ChapterCount,
                    false, true, options, demo))
                {
                    Rectangle target = i == 0 ? new Rectangle(-1830, 330, 660, 565)
                        : i == 3 ? new Rectangle(-218, 70, 132, 58)
                        : i == 4 ? new Rectangle(-1878, 137, 260, 62) : centered;
                    foreach (float dpi in new[] { 1f, 1.5f })
                    {
                        card.PlaceNear(target, desktop, dpi);
                        if (!desktop.Contains(card.Bounds) || (!target.IsEmpty && card.Bounds.IntersectsWith(target))
                            || card.HasClippedTextForTests()) failures.Add("tutorial geometry " + i + " at " + dpi);
                    }
                    Rectangle small = new Rectangle(0, 0, 1280, 720);
                    Rectangle anchor = i == 0 ? new Rectangle(88, 280, 411, 369)
                        : i == 3 ? new Rectangle(1100, 62, 132, 52)
                        : i == 4 ? new Rectangle(33, 100, 238, 66) : centered;
                    card.PlaceNear(anchor, small, 1.5f);
                    if (!small.Contains(card.Bounds) || (!anchor.IsEmpty && anchor.IntersectsWith(card.Bounds))
                        || card.HasClippedTextForTests()) failures.Add("compact 150% geometry " + i);
                    card.PlaceNear(target, desktop, 1.5f);
                    if (i == 0)
                    {
                        int movement = 0;
                        card.ModeStep += delta => movement += delta;
                        card.HandleKey(Keys.Down);
                        if (movement != 1) failures.Add("arrow key");
                        demo.Mode = "problem_review"; card.UpdateMode();
                    }
                    if (i == 1)
                    {
                        for (int n = 1; n <= 3; ++n)
                        {
                            card.HandleKey(Keys.F5);
                            if (demo.Preview != n || card.HasClippedTextForTests()) failures.Add("preview stage " + n);
                        }
                        var edit = (TextBox)card.Controls.Find("sampleAnswer", true)[0];
                        card.HandleKey(Keys.Enter);
                        if (demo.Reveal != 0) failures.Add("custom hint respected");
                        card.HandleKey(Keys.F6); card.HandleKey(Keys.F6);
                        if (demo.Reveal != 2) failures.Add("hint stages");
                        edit.Text = "apple";
                        card.HandleKey(Keys.Enter);
                        if (demo.ExampleDone || !demo.WrongExample) failures.Add("require plural");
                        card.PlaceNear(centered, small, 1f);
                        card.PlaceNear(centered, desktop, 1.5f);
                        edit = (TextBox)card.Controls.Find("sampleAnswer", true)[0];
                        if (edit.Text != "apple" || !demo.WrongExample) failures.Add("draft after DPI change");
                        edit.Text = "apples";
                        card.HandleKey(Keys.Enter);
                        if (!demo.ExampleDone || demo.Solved != 1) failures.Add("cloze correction");
                    }
                    if (i == 2)
                    {
                        var edit = (TextBox)card.Controls.Find("sampleAnswer", true)[0];
                        edit.Text = "in"; card.HandleKey(Keys.Enter);
                        if (demo.PhraseDone || !demo.WrongPhrase) failures.Add("require core word");
                        edit.Text = "dive in"; card.HandleKey(Keys.Enter);
                        if (!demo.PhraseDone || demo.Solved != 2 || !demo.CheckPhrase("Dive INTO", false))
                            failures.Add("phrase alternatives");
                    }
                    if (i == 3)
                    {
                        card.HandleKey(Keys.Control | Keys.L);
                        if (demo.Favorite) failures.Add("do not hardcode Ctrl+L");
                        card.HandleKey(Keys.Control | Keys.K);
                        card.HandleKey(Keys.F8);
                        card.HandleKey(Keys.Control | Keys.K);
                        if (!demo.Paused || !demo.Favorite) failures.Add("pause freezes the local sample");
                        card.HandleKey(Keys.F8);
                        if (demo.Paused || !demo.Favorite) failures.Add("resume sample");
                    }
                    if (card.HasClippedTextForTests()) failures.Add("feedback geometry " + i);
                }
            }
            options.strictPhrases = true;
            var strict = new GuidePractice();
            using (var card = new GuideCalloutForm(steps[2], 2, steps.Length, 3, true, true, options, strict))
            {
                var edit = (TextBox)card.Controls.Find("sampleAnswer", true)[0];
                edit.Text = "dive in"; card.HandleKey(Keys.Enter);
                if (strict.PhraseDone) failures.Add("strict phrase");
                edit.Text = GuidePractice.Phrase; card.HandleKey(Keys.Enter);
                if (!strict.PhraseDone) failures.Add("strict literal");
            }
            if (File.ReadAllText(progressFile) != beforeDemo || File.Exists(Path.Combine(fixture, "study_state.json"))
                || File.Exists(Path.Combine(fixture, "notebook_state.json")) || File.Exists(Path.Combine(fixture, "practice_state.json")))
                failures.Add("sample wrote to learning records");
            using (var ring = new SpotlightRingForm())
            {
                Color key = ring.TransparencyKey;
                if (key.R != key.G || key.G != key.B || ring.BackColor != key)
                    failures.Add("spotlight colour-key fringe");
            }

            AppearanceStore appearance = new AppearanceStore(fixture);
            string source = Path.Combine(outputDirectory, "sample.png");
            using (Bitmap bitmap = new Bitmap(32, 32))
            using (Graphics graphics = Graphics.FromImage(bitmap))
            {
                graphics.Clear(Color.CornflowerBlue);
                bitmap.Save(source, System.Drawing.Imaging.ImageFormat.Png);
            }
            string first = appearance.ImportImage(source);
            string second = appearance.ImportImage(source);
            if (!string.Equals(first, second, StringComparison.OrdinalIgnoreCase))
                failures.Add("duplicate wallpaper import");
            if (appearance.WallpaperAssets().Count != 1) failures.Add("wallpaper library count");
            using (AppearanceSettingsForm appearanceForm = new AppearanceSettingsForm(appearance))
            {
                appearanceForm.SelectWallpaperTargetsForTests(first, "main", "calendar");
                if (appearanceForm.WallpaperTargetCountForTests != 11)
                    failures.Add("multi-window wallpaper assignment");
                appearanceForm.SaveForTests();
            }
            AppearanceStore reloadedAppearance = new AppearanceStore(fixture);
            if (reloadedAppearance.Settings.backgrounds["main"].image != first
                || reloadedAppearance.Settings.backgrounds["calendar"].image != first
                || reloadedAppearance.Settings.backgrounds["new"].image == first)
                failures.Add("saved wallpaper assignment");
            AppearanceSettings draft = reloadedAppearance.CopySettings();
            if (reloadedAppearance.WallpaperUsage(draft, first).Count != 2)
                failures.Add("wallpaper usage");
            bool protectedWhileUsed = false;
            try { reloadedAppearance.DeleteWallpaperAsset(draft, first); }
            catch (InvalidOperationException) { protectedWhileUsed = true; }
            if (!protectedWhileUsed) failures.Add("delete used wallpaper guard");
            foreach (BackgroundAppearance background in draft.backgrounds.Values)
                if (string.Equals(background.image, first, StringComparison.OrdinalIgnoreCase))
                    background.image = string.Empty;
            reloadedAppearance.DeleteWallpaperAsset(draft, first);
            if (reloadedAppearance.WallpaperAssets().Count != 0)
                failures.Add("delete unused wallpaper");

            AppearanceSettings defaults = AppearanceSettings.Defaults();
            if (defaults.text.Count < 8 || defaults.backgrounds.Count < 11
                || defaults.prompts.Count < 3) failures.Add("complete appearance defaults");

            string settingsFixture = Path.Combine(outputDirectory, "free-settings");
            Directory.CreateDirectory(Path.Combine(settingsFixture, "data"));
            DataLoader settingsLoader = new DataLoader(Path.Combine(settingsFixture, "data"));
            NotebookStore settingsNotebooks = new NotebookStore(settingsFixture);
            StudyStore settingsStore = new StudyStore(settingsFixture, settingsLoader,
                settingsNotebooks);
            settingsStore.Settings.freeBook = "book3";
            settingsStore.Settings.freeUnits = new List<string> { "u2", "u4" };
            settingsStore.Settings.freeContentMode = "phrases_only";
            settingsStore.Settings.freeShowFirstLetter = true;
            settingsStore.Settings.freeRetryOnWrong = false;
            settingsStore.SaveSettings();
            StudyStore reloadedSettings = new StudyStore(settingsFixture, settingsLoader,
                new NotebookStore(settingsFixture));
            if (reloadedSettings.Settings.freeBook != "book3"
                || reloadedSettings.Settings.freeUnits.Count != 2
                || reloadedSettings.Settings.freeUnits[0] != "u2"
                || reloadedSettings.Settings.freeContentMode != "phrases_only"
                || !reloadedSettings.Settings.freeShowFirstLetter
                || reloadedSettings.Settings.freeRetryOnWrong)
                failures.Add("free practice range persistence");

            Dictionary<string, object> report = new Dictionary<string, object>
            {
                { "ok", failures.Count == 0 },
                { "steps", steps.Length },
                { "wallpaperDeduplicated", string.Equals(first, second,
                    StringComparison.OrdinalIgnoreCase) },
                { "failures", failures }
            };
            File.WriteAllText(Path.Combine(outputDirectory, "v135-report.json"),
                new JavaScriptSerializer().Serialize(report), new UTF8Encoding(false));
            return failures.Count == 0 ? 0 : 5;
        }
    }
}
