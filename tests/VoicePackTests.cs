using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace EnglishDictationTool
{
    internal static partial class StabilityTests
    {
        private static short[] ReadVoice(string word, bool british)
        {
            int start, length;
            if (!VoicePack.Find(word, british, out start, out length)) throw new Exception(word);
            return VoicePack.Samples(start, length);
        }

        private static void VoiceAndMastery()
        {
            var loader = new DataLoader(Path.Combine(root, "data"));
            var words = DataLoader.MergeWordEntries(loader.GetAvailableBooks()
                .SelectMany(book => loader.LoadWordList(book, loader.GetUnitsForBook(book))));
            Check(WordPronouncer.HasVoices() && VoicePack.Available && VoicePack.Count == 1544
                && words.Count == VoicePack.Count, "embedded voice index matches the bundled vocabulary");
            var units = new List<string> {"unit5-1", "unit5-2", "unit6-1", "unit6-2", "unit7-1", "unit7-2"};
            var coverage = new FreeCoverage(loader.LoadWordList("book3", units), true, false, false);
            Check(coverage.Words==272 && coverage.Fallback==48 &&
                new[]{"insulin","kidney","thyroid","tumour"}.All(term =>
                    coverage.Missing.Any(word => word.english == term)), "book3 U5-U7 coverage on the actual books");
            Check(ExampleCloze.Questions(words.Single(w => w.english == "cheat death / fate")).Single().answer == "cheated"
                && ExampleCloze.Questions(words.Single(w => w.english == "rise to prominence / fame / power")).Single().answer == "rose to fame"
                && words.Single(w => w.english == "Maine").chinese.Contains("缅因州"),
                "recover the original fields of three malformed rows");
            var offsets = new HashSet<int>();
            int bytes = 0, offset, length;
            foreach (WordEntry word in words)
                foreach (bool british in new[] {false, true})
                {
                    string term = GameEngine.CleanEnglish(word);
                    if (!VoicePack.Find(term, british, out offset, out length) || !offsets.Add(offset))
                        throw new Exception("Missing or duplicated audio: " + term);
                    bytes += length;
                }
            Check(bytes == 11270609 && offsets.Count == 3088, "distinct complete recordings in both accents");
            Check(VoicePack.Find("  A  BUMP in  the road ", true, out offset, out length)
                && !VoicePack.Find("absent-custom-word", false, out offset, out length), "lookup and fallback boundary");
            foreach (string word in new[] {"consequently", "tumour", "a bump in the road", "act on / upon"})
            {
                var us = ReadVoice(word, false);
                var gb = ReadVoice(word, true);
                Check(!us.SequenceEqual(gb) && new[] {us,gb}.All(x => x.Length > 9000 &&
                    Math.Sqrt(x.Average(s => (double)s*s)) > 450), "audible voiced samples for " + word);
            }
            var sample = ReadVoice(VoicePack.PreviewWord, false);
            var silent = VoicePack.Wave(sample,0,0);
            Check(BitConverter.ToInt32(silent,24) == 48000 && silent.Length == sample.Length * 2 + 44
                && silent.Skip(44).All(x => x == 0), "mono WAV header and volume zero");
            Check(VoicePack.Wave(sample,10,80).Length < silent.Length
                && VoicePack.Wave(sample,-10,80).Length > silent.Length, "adjustable tempo");
            Check(VoicePack.Text("Concentus.LICENSE.txt").Contains("Redistribution")
                && VoicePack.Text("NOTICES.txt").Contains("Kokoro"), "offline attributions");

            using (var window = new Form { ClientSize = new Size(800, 100), BackColor = Theme.Background })
            using (var status = new ModernProgressBar { Total = 100, Completed = 56, Size = new Size(780,56) })
            {
                window.Controls.Add(status);
                ShowOffscreen(window);
                var played = new List<byte[]>();
                var prefs = PronunciationSettings.Defaults();
                string failure = null;
                string error;
                using (var speaker = new WordPronouncer(prefs, window, x => failure = x,
                    wave => { played.Add(wave); return true; }))
                {
                    speaker.Speak("tumour",out error);
                    speaker.Speak(VoicePack.PreviewWord,out error);
                    for (int i=0; i<100 && played.Count==0; i++) Pump(20);
                    Check(played.Count==1 && played[0].SequenceEqual(VoicePack.Wave(sample,0,100)),
                        "latest request wins and defaults to Heart");
                    prefs.voice = VoicePack.British;
                    speaker.Speak("tumour",out error);
                    for (int i=0; i<100 && played.Count==1; i++) Pump(20);
                    Check(played.Count==2 && played[1].SequenceEqual(VoicePack.Wave(ReadVoice("tumour",true),0,100)),
                        "Emma uses the British recording");
                    speaker.Speak("tumour",out error);
                    speaker.Stop();
                    Pump(100);
                    prefs.enabled = false;
                    Check(!speaker.Speak("tumour",out error) && played.Count==2, "pause and disabled voice cancel audio");
                    prefs.enabled = true;
                    speaker.Speak("tumour",out error);
                }
                Pump(100);
                Check(failure==null && played.Count==2, "closing cancels queued playback");

                var timer = Field<Timer>(status, "timer");
                status.ShowMastered("consequently", null, false);
                Check(timer.Enabled && status.AccessibleName.Contains("已掌握 consequently"), "mastery starts immediately");
                Pump(110);
                Capture(status, "stamp-motion");
                Pump(700);
                Capture(status, "stamp-final");
                Check(!timer.Enabled, "animation stops rather than polling");
                status.Size = new Size(390,46);
                status.ShowMastered("during / in / throughout / over the course of sth.", null, true);
                Capture(status, "stamp-small");
                Check(!timer.Enabled, "reduce motion keeps the confirmation still");
                status.ShowResult(null,null,1,false,true);
                Check(status.AccessibleName.Contains("上题正确"), "answer replaces old mastery feedback");
                status.ShowMastered("apple",null,false);
                status.ResetFeedback(null);
                Check(!timer.Enabled && status.AccessibleName=="学习进度", "undo cancels the stamp");
            }

            var notebooks = new NotebookStore(root);
            var study = new StudyStore(root,loader,notebooks);
            var appearance = new AppearanceStore(root);
            var settings = new PronunciationStore(root);
            settings.Settings.enabled = false;
            settings.Save(settings.Settings);
            using (var dialog = new StudySettingsForm(study,notebooks,loader,new BackupService(root),appearance))
            {
                ShowOffscreen(dialog);
                var tabs = Field<TabControl>(dialog,"tabs");
                tabs.SelectedTab = tabs.TabPages.Cast<TabPage>().First(x => x.Text == "单词朗读");
                Pump(200);
                var voices = Field<ComboBox>(dialog,"speechVoice");
                Check(voices.Items.Contains(VoicePack.American) && voices.Items.Contains(VoicePack.British)
                    && voices.SelectedIndex == 0, "both bundled voices in the settings page");
                Capture(dialog,"voices");
            }
            study.Settings.timerEnabled = false;
            study.ExtractNew(new Dictionary<string,int>{{"book2",2}},DateTime.Now);
            var first = study.CurrentPreview().word;
            appearance.Settings.prompts["mastered"] = "拿下 {word}";
            using (var form = new StudySessionForm(study,notebooks,delegate {return false;},appearance))
            {
                ShowOffscreen(form);
                typeof(StudySessionForm).GetMethod("ProcessCmdKey",flags).Invoke(form,
                    new object[] {new Message(),notebooks.MasteryShortcut});
                var status = Field<ModernProgressBar>(form,"progress");
                Check(notebooks.GetNotebook(first)==Notebooks.Mastered &&
                    status.AccessibleName.Contains("拿下 " + GameEngine.CleanEnglish(first)),
                    "daily shortcut confirms mastery and honours the custom prompt");
                var canvas = Field<StyledCanvas>(form, "display");
                PaintCanvas(canvas);
                int passes = canvas.LayoutPasses;
                Pump(150);
                Capture(form, "daily-stamp");
                Check(Field<MasteryBurst>(canvas, "mastery") != null && canvas.LayoutPasses == passes
                    && !canvas.ContentText.Contains(GameEngine.CleanEnglish(first)),
                    "daily stamp uses the visible canvas without changing the next word or its layout");
                Call(form,"Undo");
                Check(notebooks.GetNotebook(first)!=Notebooks.Mastered && status.AccessibleName=="学习进度"
                    && Field<MasteryBurst>(canvas, "mastery") == null,
                    "daily undo restores the original card and clears the stamp");
            }
            MasteryOnCanvas();
            FreeMastery();
        }

        private static void MasteryOnCanvas()
        {
            using (var form = new Form { ClientSize = new Size(1000, 390) })
            using (var canvas = new StyledCanvas { Dock = DockStyle.Fill })
            {
                form.Controls.Add(canvas);
                canvas.SetAppearance(new AppearanceStore(root), "free");
                ShowOffscreen(form);
                canvas.Topic("看释义拼写", "2 / 3");
                canvas.Add("下一题", "meaning");
                canvas.ShowMastery("consequently", false);
                PaintCanvas(canvas);
                Pump(145);
                using (var image = new Bitmap(canvas.Width, canvas.Height))
                {
                    canvas.DrawToBitmap(image, canvas.ClientRectangle);
                    int gold = 0;
                    for (int y = 100; y < 325; y += 3)
                        for (int x = 220; x < 780; x += 3)
                        {
                            var pixel = image.GetPixel(x, y);
                            if (pixel.R > 190 && pixel.G > 115 && pixel.R - pixel.B > 50) gold++;
                        }
                    Check(gold > 420, "large gold seal is visible in the middle of the question area");
                }
                int passes = canvas.LayoutPasses;
                Pump(940);
                Check(!canvas.Moving && canvas.LayoutPasses == passes && Field<MasteryBurst>(canvas, "mastery") == null,
                    "expired mastery frees its bitmap and stops the existing animation timer");
                form.ClientSize = new Size(480, 196);
                canvas.ShowMastery("during / in / throughout / over the course of sth.", true);
                Capture(canvas, "central-reduced");
                var timer = Field<Timer>(canvas, "transition");
                Check(Field<MasteryBurst>(canvas, "mastery").Still && timer.Interval >= 700,
                    "reduced motion uses one still frame and a dismissal timer");
                form.ClientSize = new Size(660, 280);
                PaintCanvas(canvas);
                Pump(810);
                Check(!canvas.Moving, "still stamp also disappears");
                canvas.ShowMastery("epic", false);
                PaintCanvas(canvas);
                Check(timer.Interval == 15, "motion resumes after leaving reduced mode");
                form.Hide();
                Check(!canvas.Moving && Field<MasteryBurst>(canvas, "mastery") == null,
                    "hiding the owner clears pending mastery");
            }
        }

        private static void FreeMastery()
        {
            using (var main = new MainForm())
            {
                var study = Field<StudyStore>(main, "study");
                study.Settings.timerEnabled = false;
                study.Settings.undoLimit = 5;
                var practice = Field<PracticeStore>(main, "practice");
                var engine = Field<GameEngine>(main, "engine");
                var input = Field<TextBox>(main, "inputLine");
                var canvas = Field<StyledCanvas>(main, "logArea");
                var window = Field<Form>(main, "freePracticeWindow");
                var words = new List<WordEntry> {
                    new WordEntry { english = "consequently", chinese = "因此" },
                    new WordEntry { english = "tumour", chinese = "肿瘤" },
                    new WordEntry { english = "therapy", chinese = "治疗" }
                };
                engine.StartTargeted(words, "word");
                practice.Begin(engine);
                Call(main, "AskNextQuestion");
                Field<Button>(main, "freeStartButton").Visible = false;
                Field<Button>(main, "freePauseButton").Visible = true;
                ShowOffscreen(window);
                window.ClientSize = new Size(1080, 695);
                Call(main, "MasterCurrentWord");
                PaintCanvas(canvas);
                Pump(120);
                Capture(window, "free-stamp");
                var first = Field<MasteryBurst>(canvas, "mastery");
                Check(first != null && engine.GetNextQuestion().english == "tumour" && input.Enabled
                    && !canvas.ContentText.Contains("consequently"), "free mastery runs over a live new question");
                input.Text = "a";
                Check(!canvas.Moving && input.Text == "a" && engine.CurrentIndex == 1,
                    "typing dismisses the effect without consuming the first character or skipping the new word");
                Call(main, "MasterCurrentWord");
                PaintCanvas(canvas);
                Call(main, "UndoStudy");
                Check(Field<MasteryBurst>(canvas, "mastery") == null && engine.GetNextQuestion().english == "therapy",
                    "undo removes the stamp even if the current question stays on screen");
                Call(main, "MasterCurrentWord");
                var prior = Field<MasteryBurst>(canvas, "mastery");
                Call(main, "MasterCurrentWord");
                PaintCanvas(canvas);
                var last = Field<MasteryBurst>(canvas, "mastery");
                Check(prior != null && last != null && last != prior && Field<string>(last, "word") == "tumour"
                    && !input.Enabled && canvas.ContentText.Contains("本轮完成"),
                    "rapid mastery replaces the running stamp and confirms the final word");
                Call(main, "UndoStudy");
                Check(Field<MasteryBurst>(canvas, "mastery") == null && input.Enabled
                    && engine.GetNextQuestion().english == "tumour", "undo after the last word restores live input");
                window.Hide();
            }
        }
    }
}
