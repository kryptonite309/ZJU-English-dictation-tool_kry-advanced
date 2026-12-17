using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace EnglishDictationTool
{
    internal sealed class TextAppearance
    {
        public string font { get; set; }
        public float size { get; set; }
        public int color { get; set; }
        public bool bold { get; set; }
        public int weight { get; set; }
    }

    internal sealed class BackgroundAppearance
    {
        public int color { get; set; }
        public string image { get; set; }
        public string fit { get; set; }
        public int shade { get; set; }
        public bool inherit { get; set; }
        // 0 = completely opaque panel, 100 = completely transparent panel.
        // This value is deliberately separate from text appearance so changing
        // the glass strength can never fade labels, numbers or buttons.
        public int panelTransparency { get; set; }
    }

    internal sealed class AppearanceSettings
    {
        internal const string MasteryPrompt = "已斩并移入已掌握：{word}";
        public Dictionary<string, TextAppearance> text { get; set; }
        public Dictionary<string, BackgroundAppearance> backgrounds { get; set; }
        public Dictionary<string, string> prompts { get; set; }

        public static AppearanceSettings Defaults()
        {
            AppearanceSettings settings = new AppearanceSettings();
            settings.text = new Dictionary<string, TextAppearance>();
            settings.text["normal"] = Style(14, Color.White, false);
            settings.text["word"] = Style(28, Color.White, true);
            settings.text["example"] = Style(18, Color.White, false);
            settings.text["exampleTarget"] = Style(18, Color.White, true);
            settings.text["exampleTarget"].weight = 700;
            settings.text["meaning"] = Style(18, Color.White, false);
            settings.text["correct"] = Style(17, Color.FromArgb(70, 210, 105), true);
            settings.text["error"] = Style(17, Color.FromArgb(255, 82, 82), true);
            settings.text["mastered"] = Style(17, Color.FromArgb(115, 190, 255), true);
            foreach (TextAppearance style in settings.text.Values)
                style.font = "Microsoft YaHei UI";
            settings.text["exampleTarget"].font = "Segoe UI";
            settings.backgrounds = new Dictionary<string, BackgroundAppearance>();
            foreach (string key in new[] { "free", "new", "list_review", "problem_review", "calendar" })
                settings.backgrounds[key] = new BackgroundAppearance
                { color = Color.FromArgb(-15987700).ToArgb(),
                    image = Path.Combine("appearance_images", "default-study.mp4"),
                    fit = "cover", shade = 35, panelTransparency = 0 };
            settings.backgrounds["main"] = new BackgroundAppearance
                { color = Color.FromArgb(-16052976).ToArgb(),
                    image = Path.Combine("appearance_images", "default.mp4"),
                    fit = "cover", shade = 15, panelTransparency = 85 };
            settings.backgrounds["pause"] = new BackgroundAppearance
                { color = Color.FromArgb(18, 22, 30).ToArgb(), image = "", fit = "cover", shade = 42 };
            foreach (string key in new[] { "pause_new", "pause_list_review",
                "pause_problem_review", "pause_free" })
                settings.backgrounds[key] = new BackgroundAppearance
                { color = Color.FromArgb(18, 22, 30).ToArgb(), image = "", fit = "cover",
                    shade = 42, inherit = true };
            settings.prompts = new Dictionary<string, string>();
            settings.prompts["correct"] = "✓ 正确：{answer}";
            settings.prompts["error"] = "正确答案  {answer}";
            settings.prompts["mastered"] = MasteryPrompt;
            return settings;
        }

        private static TextAppearance Style(float size, Color color, bool bold)
        {
            return new TextAppearance { font = "Segoe UI", size = size,
                color = color.ToArgb(), bold = bold };
        }
    }

    internal sealed class AppearanceStore
    {
        private readonly string root;
        private readonly string path;
        public AppearanceSettings Settings { get; private set; }

        // The editor still needs to preview and manage the underlying assets.
        // Presentation-only switches must never clear a saved wallpaper path.
        internal bool HideWallpapers { get; set; }
        internal string PlaybackPath(BackgroundAppearance background)
        { return HideWallpapers ? null : ImagePath(background); }

        public AppearanceStore(string projectRoot)
        {
            root = Path.GetFullPath(projectRoot);
            path = Path.Combine(root, "appearance.json");
            Settings = File.Exists(path)
                ? new JavaScriptSerializer().Deserialize<AppearanceSettings>(File.ReadAllText(path, Encoding.UTF8))
                : AppearanceSettings.Defaults();
            Normalize(Settings);
        }

        public AppearanceSettings CopySettings()
        {
            return new JavaScriptSerializer().Deserialize<AppearanceSettings>(
                new JavaScriptSerializer().Serialize(Settings));
        }

        public void Save(AppearanceSettings settings)
        {
            Normalize(settings);
            string json = new JavaScriptSerializer().Serialize(settings);
            ProgressFiles.AtomicWrite(path, json);
            Settings = settings;
        }

        public string ImportImage(string source)
        {
            string extension = Path.GetExtension(source).ToLowerInvariant();
            if (!new[] { ".png", ".jpg", ".jpeg", ".bmp", ".gif" }.Contains(extension))
                throw new InvalidDataException("请选择 PNG、JPG、BMP 或 GIF 图片。");
            FileInfo info = new FileInfo(source);
            if (info.Length > 30 * 1024 * 1024)
                throw new InvalidDataException("图片不能超过 30 MB。");
            using (Image image = Image.FromFile(source))
                if (image.Width < 16 || image.Height < 16)
                    throw new InvalidDataException("图片尺寸过小。");
            return ImportAsset(source, extension);
        }

        public static bool IsVideo(string path)
        {
            return !string.IsNullOrWhiteSpace(path) && new[]
                { ".mp4", ".m4v", ".mov", ".wmv", ".avi" }
                .Contains(Path.GetExtension(path).ToLowerInvariant());
        }

        public string ImportVideo(string source)
        {
            if (!IsVideo(source))
                throw new InvalidDataException("请选择 MP4、M4V、MOV、WMV 或 AVI 视频。");
            FileInfo info = new FileInfo(source);
            if (info.Length == 0 || info.Length > 500L * 1024 * 1024)
                throw new InvalidDataException("视频须大于 0 字节且不超过 500 MB。");
            return ImportAsset(source, Path.GetExtension(source).ToLowerInvariant());
        }

        private string ImportAsset(string source, string extension)
        {
            string folder = Path.Combine(root, "appearance_images");
            Directory.CreateDirectory(folder);
            FileInfo incoming = new FileInfo(source);
            foreach (string existing in Directory.GetFiles(folder))
            {
                FileInfo candidate = new FileInfo(existing);
                if (candidate.Length != incoming.Length) continue;
                if (!SameFileContent(source, existing)) continue;
                return Path.Combine("appearance_images", candidate.Name);
            }
            string name = Guid.NewGuid().ToString("N") + extension;
            File.Copy(source, Path.Combine(folder, name));
            return Path.Combine("appearance_images", name);
        }

        private static bool SameFileContent(string left, string right)
        {
            using (SHA256 hash = SHA256.Create())
            using (FileStream stream = File.OpenRead(left))
            {
                byte[] leftHash = hash.ComputeHash(stream);
                using (SHA256 otherHash = SHA256.Create())
                using (FileStream other = File.OpenRead(right))
                    return leftHash.SequenceEqual(otherHash.ComputeHash(other));
            }
        }

        public List<string> WallpaperAssets()
        {
            string folder = Path.Combine(root, "appearance_images");
            if (!Directory.Exists(folder)) return new List<string>();
            return Directory.GetFiles(folder)
                .Where(path => IsVideo(path) || new[] { ".png", ".jpg", ".jpeg", ".bmp", ".gif" }
                    .Contains(Path.GetExtension(path).ToLowerInvariant()))
                .OrderByDescending(path => File.GetLastWriteTimeUtc(path))
                .Select(path => Path.Combine("appearance_images", Path.GetFileName(path)))
                .ToList();
        }

        public List<string> WallpaperUsage(AppearanceSettings settings, string relativePath)
        {
            if (settings == null || settings.backgrounds == null
                || string.IsNullOrWhiteSpace(relativePath)) return new List<string>();
            return settings.backgrounds
                .Where(entry => entry.Value != null && string.Equals(
                    entry.Value.image ?? string.Empty, relativePath,
                    StringComparison.OrdinalIgnoreCase))
                .Select(entry => entry.Key).OrderBy(value => value).ToList();
        }

        public void DeleteWallpaperAsset(AppearanceSettings settings, string relativePath)
        {
            List<string> usage = WallpaperUsage(settings, relativePath);
            if (usage.Count > 0)
                throw new InvalidOperationException("该壁纸仍被界面使用，请先解除关联。");
            string path = ResolveAssetPath(relativePath);
            if (path != null && File.Exists(path)) File.Delete(path);
        }

        public int DeleteUnusedWallpaperAssets(AppearanceSettings settings)
        {
            int deleted = 0;
            foreach (string asset in WallpaperAssets())
            {
                if (WallpaperUsage(settings, asset).Count > 0) continue;
                string path = ResolveAssetPath(asset);
                if (path == null || !File.Exists(path)) continue;
                File.Delete(path);
                deleted++;
            }
            return deleted;
        }

        private string ResolveAssetPath(string relativePath)
        {
            if (string.IsNullOrWhiteSpace(relativePath)) return null;
            string folder = Path.GetFullPath(Path.Combine(root, "appearance_images"))
                .TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string candidate = Path.GetFullPath(Path.Combine(root, relativePath));
            return candidate.StartsWith(folder, StringComparison.OrdinalIgnoreCase)
                ? candidate : null;
        }

        public string ImagePath(BackgroundAppearance background)
        {
            if (background == null || string.IsNullOrWhiteSpace(background.image)) return null;
            string folder = Path.GetFullPath(Path.Combine(root, "appearance_images"))
                .TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string candidate = Path.GetFullPath(Path.Combine(root, background.image));
            return candidate.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && File.Exists(candidate)
                ? candidate : null;
        }

        public string MasteryDetail(WordEntry word)
        {
            // The badge already names the action. Keep the shorter default and honour edited prompts.
            string template;
            return Settings.prompts.TryGetValue("mastered", out template) && template != AppearanceSettings.MasteryPrompt
                ? Prompt("mastered", word, null) : GameEngine.CleanEnglish(word);
        }

        public string Prompt(string kind, WordEntry word, string input)
        {
            return Prompt(kind, word, input, null);
        }

        public string Prompt(string kind, WordEntry word, string input, string answerOverride)
        {
            string template;
            if (!Settings.prompts.TryGetValue(kind, out template)) template = "{word}";
            string clean = word == null ? "" : GameEngine.CleanEnglish(word);
            string answer = string.IsNullOrWhiteSpace(answerOverride) ? clean : answerOverride;
            return (template ?? "").Replace("{word}", clean).Replace("{answer}", answer)
                .Replace("{input}", input ?? "");
        }

        public static Font CreateFont(TextAppearance style)
        {
            FontStyle weight = (style.weight > 0 ? style.weight >= 600 : style.bold) ? FontStyle.Bold : FontStyle.Regular;
            try { return new Font(style.font, style.size, weight); }
            catch { return new Font("Segoe UI", style.size, weight); }
        }

        public static void Normalize(AppearanceSettings settings)
        {
            if (settings == null) throw new InvalidDataException("外观设置文件无效。");
            AppearanceSettings defaults = AppearanceSettings.Defaults();
            if (settings.text == null) settings.text = new Dictionary<string, TextAppearance>();
            if (settings.backgrounds == null) settings.backgrounds = new Dictionary<string, BackgroundAppearance>();
            if (settings.prompts == null) settings.prompts = new Dictionary<string, string>();
            // v1.1.7 之前的默认答对提示使用词条原形。仅迁移完全未修改的旧默认文案，
            // 用户自行编写的包含 {word} 的提示仍保持原样。
            string legacyCorrectPrompt;
            if (settings.prompts.TryGetValue("correct", out legacyCorrectPrompt)
                && string.Equals(legacyCorrectPrompt, "✓ 正确：{word}",
                    StringComparison.Ordinal))
                settings.prompts["correct"] = defaults.prompts["correct"];
            foreach (KeyValuePair<string, TextAppearance> entry in defaults.text)
            {
                if (!settings.text.ContainsKey(entry.Key) || settings.text[entry.Key] == null)
                    settings.text[entry.Key] = entry.Value;
                TextAppearance style = settings.text[entry.Key];
                if (string.IsNullOrWhiteSpace(style.font)) style.font = entry.Value.font;
                if (style.size < 8 || style.size > 72) style.size = entry.Value.size;
            }
            foreach (KeyValuePair<string, BackgroundAppearance> entry in defaults.backgrounds)
            {
                if (!settings.backgrounds.ContainsKey(entry.Key) || settings.backgrounds[entry.Key] == null)
                    settings.backgrounds[entry.Key] = entry.Value;
                BackgroundAppearance background = settings.backgrounds[entry.Key];
                if (background.fit != "contain" && background.fit != "stretch"
                    && background.fit != "center") background.fit = "cover";
                background.shade = Math.Max(0, Math.Min(90, background.shade));
                background.panelTransparency = Math.Max(0,
                    Math.Min(100, background.panelTransparency));
            }
            foreach (KeyValuePair<string, string> entry in defaults.prompts)
                if (!settings.prompts.ContainsKey(entry.Key)) settings.prompts[entry.Key] = entry.Value;
        }
    }

    internal class AppearanceBackgroundPanel : Panel
    {
        private AppearanceStore appearance;
        private string backgroundKey;
        private Image backgroundImage;
        private VideoBackground video;

        public AppearanceBackgroundPanel()
        {
            DoubleBuffered = true;
            BackColor = Theme.Background;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer, true);
        }

        public void SetAppearance(AppearanceStore store, string key)
        {
            if (video != null) { video.Dispose(); video = null; }
            appearance = store;
            backgroundKey = key;
            if (backgroundImage != null)
            {
                backgroundImage.Dispose();
                backgroundImage = null;
            }
            BackgroundAppearance background;
            if (appearance != null && appearance.Settings.backgrounds.TryGetValue(key, out background))
            {
                string path = appearance.PlaybackPath(background);
                if (AppearanceStore.IsVideo(path))
                    video = new VideoBackground(this, path, background, 10);
                else if (path != null)
                {
                    try
                    {
                        using (Image loaded = Image.FromFile(path))
                            backgroundImage = new Bitmap(loaded);
                    }
                    catch { backgroundImage = null; }
                }
            }
            Invalidate(true);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            BackgroundAppearance background = null;
            if (appearance != null && backgroundKey != null)
                appearance.Settings.backgrounds.TryGetValue(backgroundKey, out background);
            Color color = background == null || appearance.HideWallpapers ? Theme.Background : Color.FromArgb(background.color);
            using (Brush fill = new SolidBrush(color))
                e.Graphics.FillRectangle(fill, ClientRectangle);
            if (video != null)
            {
                video.Draw(e.Graphics, ClientRectangle);
                return;
            }
            if (backgroundImage == null || background == null || Width < 1 || Height < 1) return;

            Rectangle target = ClientRectangle;
            if (background.fit == "center")
            {
                target = new Rectangle((Width - backgroundImage.Width) / 2,
                    (Height - backgroundImage.Height) / 2,
                    backgroundImage.Width, backgroundImage.Height);
            }
            else if (background.fit != "stretch")
            {
                float scale = background.fit == "contain"
                    ? Math.Min((float)Width / backgroundImage.Width, (float)Height / backgroundImage.Height)
                    : Math.Max((float)Width / backgroundImage.Width, (float)Height / backgroundImage.Height);
                int width = (int)Math.Ceiling(backgroundImage.Width * scale);
                int height = (int)Math.Ceiling(backgroundImage.Height * scale);
                target = new Rectangle((Width - width) / 2, (Height - height) / 2, width, height);
            }
            e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            e.Graphics.DrawImage(backgroundImage, target);
            using (Brush shade = new SolidBrush(Color.FromArgb(
                background.shade * 255 / 100, 0, 0, 0)))
                e.Graphics.FillRectangle(shade, ClientRectangle);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && video != null) video.Dispose();
            if (disposing && backgroundImage != null) backgroundImage.Dispose();
            base.Dispose(disposing);
        }
    }

    internal sealed class StyledCanvas : ScrollableControl
    {
        private sealed class Block
        {
            public string Text, Role;
            public bool Marked, Hint;
        }

        private sealed class Run
        {
            public string Text;
            public Font Font;
            public Color Color;
            public float Left, Top, Height, Weight;
            public bool Example;
        }

        private readonly List<Run> runs = new List<Run>();
        private readonly Font topicFont = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold);
        private readonly Font positionFont = new Font("Segoe UI", 10f, FontStyle.Bold);
        private readonly StringFormat regular = new StringFormat(StringFormat.GenericDefault);
        private readonly StringFormat typed = new StringFormat(StringFormat.GenericTypographic);
        private readonly System.Diagnostics.Stopwatch motion = new System.Diagnostics.Stopwatch();
        private readonly Timer transition = new Timer { Interval = 15 };
        private const int Duration = 112;
        private MasteryBurst mastery;
        private MasteryRenderer renderer;
        private Func<WordEntry> wordForMastery;
        private bool warmMastery, accelerated, changingWord, printing;
        private int fallbackOrigin, opaqueAt = -1;
        private Form masteryOwner;
        private bool pendingMotion, dirty = true, resetScroll;
        private float margin, inset, textWidth, topicHeight, measuredDpi;
        private Size measuredSize;
        private string topic, position;
        private bool correctionTopic;
        private bool? answerResult;
        private static readonly AppearanceSettings Original = AppearanceSettings.Defaults();
        internal int LayoutPasses { get; private set; }
        internal bool Moving { get { return accelerated || pendingMotion || transition.Enabled; } }
        internal bool WallpaperCovered
        {
            get
            {
                if (mastery == null) return false;
                int ms = EffectTime;
                return mastery.Opaque(ms) && mastery.Opaque(ms + 105);
            }
        }
        private int EffectTime
        {
            get { return accelerated ? mastery.Displayed : fallbackOrigin + (int)motion.ElapsedMilliseconds; }
        }
        private readonly List<Block> blocks = new List<Block>();
        private readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();
        private AppearanceStore appearance;
        private string backgroundKey;
        private Image backgroundImage;
        private VideoBackground video;
        private Bitmap wallpaper;
        private int contentHeight;
        private bool scrollToBottomRequested;

        public StyledCanvas()
        {
            DoubleBuffered = true;
            AutoScroll = true;
            TabStop = true;
            BackColor = Theme.Background;
            regular.FormatFlags |= StringFormatFlags.LineLimit;
            typed.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;
            transition.Tick += delegate
            {
                if (!Visible || (mastery == null ? motion.ElapsedMilliseconds >= Duration
                    : mastery.Still || EffectTime >= mastery.Duration))
                    StopMotion();
                else if (mastery != null && renderer != null)
                {
                    // The first key may arrive while the driver is still opening.
                    // Hand off at the current instant without restarting the cut.
                    mastery.Displayed = EffectTime;
                    if (renderer.Play(mastery))
                    {
                        transition.Stop();
                        motion.Reset();
                        accelerated = true;
                    }
                }
                Invalidate();
            };
            MouseWheel += delegate { DismissMastery(); };
            MouseDown += delegate { DismissMastery(); };
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add("复制全部内容", null, delegate { Clipboard.SetText(ContentText); });
            ContextMenuStrip = menu;
        }

        public string ContentText
        {
            get
            {
                string body = string.Join(Environment.NewLine, blocks.Select(x =>
                    x.Marked ? ExampleCloze.PlainText(x.Text) : x.Text));
                return string.IsNullOrEmpty(topic) ? body :
                    topic + (string.IsNullOrEmpty(position) ? "" : "  " + position) + Environment.NewLine + body;
            }
        }

        public void Topic(string caption, string counter, bool correction = false)
        {
            topic = caption;
            position = counter;
            correctionTopic = correction;
            answerResult = null;
            RequestLayout();
        }

        public void ResultTopic(string caption, string counter, bool correct)
        {
            Topic(caption, counter);
            answerResult = correct;
        }

        // Animate only the new prompt. Never retain an image of the old answer.
        // Start the clock with the first paint, after the synchronous save.
        public void EnterQuestion(bool reduceMotion)
        {
            if (changingWord) return;
            StopMotion();
            pendingMotion = !reduceMotion && Visible && IsHandleCreated && !string.IsNullOrEmpty(topic);
            Invalidate();
        }

        // Only real practice windows opt in. The settings samples, minimized
        // windows and reduced-motion sessions need no graphics device.
        internal void PrepareMastery(bool reduceMotion, Func<WordEntry> getWord = null)
        {
            wordForMastery = getWord;
            warmMastery = !reduceMotion;
            ResizeRenderer();
        }

        private void ResizeRenderer()
        {
            Size target = Size.Empty;
            if (warmMastery && IsHandleCreated && Visible && !IsDisposed && !Disposing
                && ClientSize.Width >= 60 && ClientSize.Height >= 32)
            {
                Form owner = FindForm();
                if (owner != null && owner.WindowState != FormWindowState.Minimized)
                    target = ClientSize;
            }
            if (target.IsEmpty && accelerated) DismissMastery();
            if (renderer == null && !target.IsEmpty)
                renderer = new MasteryRenderer(Handle, AnimationFinished);
            if (renderer != null)
            {
                renderer.Resize(target);
                if (!target.IsEmpty) PrimeWord();
            }
        }

        private void PrimeWord()
        {
            if (renderer == null || wordForMastery == null || !warmMastery) return;
            var word = wordForMastery();
            renderer.Prepare(word == null ? null : GameEngine.CleanEnglish(word));
        }

        private void AnimationFinished(MasteryBurst effect, bool success)
        {
            try
            {
                BeginInvoke(new Action(delegate
                {
                    if (!accelerated || mastery != effect || IsDisposed) return;
                    if (success) StopMotion();
                    else
                    {
                        // The device was lost. Keep the study session and its input
                        // alive, and let the normal software path finish the effect.
                        fallbackOrigin = effect.Displayed;
                        accelerated = false;
                        pendingMotion = true;
                        Invalidate();
                    }
                }));
            }
            catch (InvalidOperationException) { } // Handle destroyed while completing.
        }

        // Kick off graphics before synchronous, journalled saves. A stale or
        // rejected command is cancelled. No gameplay result depends on a frame.
        internal WordEntry ChangeWithMastery(WordEntry candidate, bool reduced,
            Func<WordEntry> change, int restoreAt = -1)
        {
            if (candidate == null) return change();
            string word = GameEngine.CleanEnglish(candidate);
            ShowMastery(word, reduced, restoreAt);
            WordEntry result = null;
            changingWord = true;
            try
            {
                result = change();
                return result;
            }
            finally
            {
                changingWord = false;
                if (result == null) DismissMastery();
                else if (word != GameEngine.CleanEnglish(result))
                    ShowMastery(GameEngine.CleanEnglish(result), reduced, restoreAt);
            }
        }

        // Rewind from the most recently submitted frame, even during a save.
        internal int ReversalTime
        {
            get
            {
                if (mastery == null || mastery.Restoring) return MasteryBurst.End;
                return Math.Min(MasteryBurst.End, EffectTime);
            }
        }

        public void ShowMastery(string word, bool reduceMotion, int restoreAt = -1)
        {
            StopMotion();
            if (!Visible || !IsHandleCreated || IsDisposed) return;
            var owner = FindForm();
            if (owner == null || !owner.Visible || owner.WindowState == FormWindowState.Minimized) return;
            masteryOwner = owner;
            owner.VisibleChanged += MasteryOwnerChanged;
            owner.Resize += MasteryOwnerChanged;
            mastery = new MasteryBurst(word, reduceMotion, restoreAt);
            accelerated = renderer != null && renderer.Play(mastery);
            pendingMotion = !accelerated;
            if (pendingMotion) Invalidate();
        }

        private void MasteryOwnerChanged(object sender, EventArgs args)
        {
            if (masteryOwner != null && (!masteryOwner.Visible || masteryOwner.WindowState == FormWindowState.Minimized))
                DismissMastery();
        }

        public void DismissMastery()
        {
            if (mastery == null) return;
            bool redraw = !accelerated;
            StopMotion();
            if (redraw) Invalidate();
        }

        private void StopMotion()
        {
            pendingMotion = false;
            transition.Stop();
            motion.Reset();
            fallbackOrigin = 0;
            opaqueAt = -1;
            if (mastery == null) return;
            if (accelerated) renderer.Cancel(mastery);
            accelerated = false;
            masteryOwner.VisibleChanged -= MasteryOwnerChanged;
            masteryOwner.Resize -= MasteryOwnerChanged;
            masteryOwner = null;
            mastery.Dispose();
            mastery = null;
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            StopMotion();
            if (renderer != null) { renderer.Dispose(); renderer = null; }
            base.OnHandleDestroyed(e);
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible && transition != null) { StopMotion(); ForgetWallpaper(); }
            ResizeRenderer();
        }

        public void AddExample(WordEntry word)
        {
            AddMarkedExample(ExampleCloze.HighlightedExamples(word));
        }

        public void AddMarkedExample(string text)
        {
            blocks.Add(new Block { Text = text ?? "", Role = "example", Marked = true });
            RequestLayout();
        }

        public void SetAppearance(AppearanceStore store, string key)
        {
            if (video != null) { video.Dispose(); video = null; }
            appearance = store;
            backgroundKey = key;
            ForgetWallpaper();
            foreach (Font font in fonts.Values) font.Dispose();
            fonts.Clear();
            if (backgroundImage != null) { backgroundImage.Dispose(); backgroundImage = null; }
            if (appearance != null)
            {
                string path = appearance.PlaybackPath(appearance.Settings.backgrounds[key]);
                if (AppearanceStore.IsVideo(path))
                    video = new VideoBackground(this, path,
                        appearance.Settings.backgrounds[key], 10);
                else if (path != null)
                {
                    try { using (Image loaded = Image.FromFile(path)) backgroundImage = new Bitmap(loaded); }
                    catch { backgroundImage = null; }
                }
            }
            RequestLayout();
        }

        public void ClearContent()
        {
            if (!changingWord) StopMotion();
            blocks.Clear();
            runs.Clear();
            topic = position = null;
            answerResult = null;
            resetScroll = true;
            scrollToBottomRequested = false;
            RequestLayout();
        }

        public void Add(string text, string role)
        {
            blocks.Add(new Block { Text = text ?? "", Role = role ?? "normal" });
            RequestLayout();
        }

        public void AddHint(string text)
        {
            blocks.Add(new Block { Text = text ?? "", Role = "normal", Hint = true });
            RequestLayout();
        }

        public void KeepScrollPosition()
        {
            resetScroll = scrollToBottomRequested = false;
        }

        public void ScrollToBottom()
        {
            scrollToBottomRequested = true;
            Invalidate();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            RequestLayout();
            ResizeRenderer();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            RequestLayout();
            ResizeRenderer();
        }

        // WM_PRINT / WM_PRINTCLIENT do not include DirectComposition visuals.
        // Reconstruct the exact frame only for a print or DrawToBitmap request.
        protected override void WndProc(ref Message m)
        {
            if (m.Msg != 0x317 && m.Msg != 0x318) { base.WndProc(ref m); return; }
            bool prior = printing;
            printing = true;
            try { base.WndProc(ref m); }
            finally { printing = prior; }
        }

        // Consecutive Clear/Add calls are a single frame, even when the form is
        // temporarily hidden. Never scroll to a half-built page.
        internal void PaletteChanged()
        {
            ForgetWallpaper();
            RequestLayout();
        }

        private void RequestLayout()
        {
            dirty = true;
            Invalidate();
        }

        private Font FontFor(string role)
        {
            Font font;
            if (fonts.TryGetValue(role, out font)) return font;
            TextAppearance style = StyleFor(role);
            font = AppearanceStore.CreateFont(style);
            fonts[role] = font;
            return font;
        }

        private TextAppearance StyleFor(string role)
        {
            TextAppearance style;
            return appearance != null && appearance.Settings.text.TryGetValue(role, out style)
                ? style : Original.text["normal"];
        }

        private void EnsureLayout(Graphics g)
        {
            // Showing or hiding the scrollbar changes the available width.
            // Remeasure before positioning newly revealed hints in that case.
            for (int pass = 0; pass < 2 && (dirty || measuredSize != ClientSize || measuredDpi != g.DpiY); pass++)
            {
                LayoutPasses++;
                runs.Clear();
                bool compact = ClientSize.Height < 330 || (blocks.Count >= 4 && ClientSize.Height < 580);
                margin = Math.Max(18, Math.Min(52, ClientSize.Width * .04f));
                inset = compact ? 14 : Math.Min(44, Math.Max(24, ClientSize.Height * .075f));
                textWidth = Math.Max(32, ClientSize.Width - 2 * margin);
                topicHeight = topicFont.GetHeight(g) + 12;
                float y = inset;
                if (!string.IsNullOrEmpty(topic)) y += topicHeight + (compact ? 16 : 28);
                float spacing = compact ? 7 : 19;
                foreach (Block block in blocks)
                {
                    if (block.Marked && string.IsNullOrWhiteSpace(block.Text)) continue;
                    float h = block.Marked ? LayoutExample(g, block.Text, y) : LayoutPlain(g, block, y);
                    y += h + spacing;
                }
                contentHeight = (int)Math.Ceiling(y + inset - spacing);
                measuredSize = ClientSize;
                measuredDpi = g.DpiY;
                dirty = false;
                int scrollHeight = contentHeight > ClientSize.Height ? contentHeight : 0;
                if (AutoScrollMinSize.Height != scrollHeight)
                    AutoScrollMinSize = new Size(0, scrollHeight);
            }
            if (resetScroll || scrollToBottomRequested)
            {
                int target = scrollToBottomRequested ? Math.Max(0, contentHeight - ClientSize.Height) : 0;
                if (-AutoScrollPosition.Y != target) AutoScrollPosition = new Point(0, target);
                resetScroll = scrollToBottomRequested = false;
            }
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            opaqueAt = -1;
            if (mastery != null && !accelerated && ClientSize.Width >= 60 && ClientSize.Height >= 32)
            {
                int ms = EffectTime;
                // Use the same instant in OnPaint: the veil can start to fade
                // while painting a slow wallpaper on a software-only machine.
                if (mastery.Opaque(ms)) { opaqueAt = ms; return; }
            }
            if (video != null && video.Fills(ClientSize)) { video.Draw(e.Graphics, ClientRectangle); return; }
            if (wallpaper != null && wallpaper.Size == ClientSize)
            {
                VideoBackground.Blit(e.Graphics, wallpaper, Point.Empty);
                return;
            }
            BackgroundAppearance background = null;
            if (appearance != null && backgroundKey != null)
                appearance.Settings.backgrounds.TryGetValue(backgroundKey, out background);
            bool fallback = background == null || appearance.HideWallpapers || (background.color == -15987700
                && !string.IsNullOrEmpty(background.image));
            using (Brush fill = new SolidBrush(fallback ? Theme.Background : Color.FromArgb(background.color)))
                e.Graphics.FillRectangle(fill, ClientRectangle);
            if (video != null) { video.Draw(e.Graphics, ClientRectangle); return; }
            if (backgroundImage == null || background == null || ClientSize.Width < 1 || ClientSize.Height < 1) return;
            if ((long)ClientSize.Width * ClientSize.Height <= 4096 * 2160)
            {
                ForgetWallpaper();
                try
                {
                    wallpaper = new Bitmap(ClientSize.Width, ClientSize.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                    using (var g = Graphics.FromImage(wallpaper))
                    {
                        g.Clear(fallback ? Theme.Background : Color.FromArgb(background.color));
                        PaintWallpaper(g, background);
                    }
                }
                catch (OutOfMemoryException) { ForgetWallpaper(); }
                if (wallpaper != null)
                {
                    VideoBackground.Blit(e.Graphics, wallpaper, Point.Empty);
                    return;
                }
            }
            PaintWallpaper(e.Graphics, background);
        }

        private void ForgetWallpaper()
        {
            if (wallpaper != null) { wallpaper.Dispose(); wallpaper = null; }
        }

        private void PaintWallpaper(Graphics graphics, BackgroundAppearance background)
        {
            Rectangle target = ClientRectangle;
            if (background.fit == "center")
            {
                target = new Rectangle((Width - backgroundImage.Width) / 2,
                    (Height - backgroundImage.Height) / 2,
                    backgroundImage.Width, backgroundImage.Height);
            }
            else if (background.fit != "stretch")
            {
                float scale = background.fit == "contain"
                    ? Math.Min((float)Width / backgroundImage.Width, (float)Height / backgroundImage.Height)
                    : Math.Max((float)Width / backgroundImage.Width, (float)Height / backgroundImage.Height);
                int width = (int)Math.Ceiling(backgroundImage.Width * scale);
                int height = (int)Math.Ceiling(backgroundImage.Height * scale);
                target = new Rectangle((Width - width) / 2, (Height - height) / 2, width, height);
            }
            var saved = graphics.Save();
            graphics.InterpolationMode = InterpolationMode.HighQualityBilinear;
            graphics.DrawImage(backgroundImage, target);
            using (Brush shade = new SolidBrush(Color.FromArgb(background.shade * 255 / 100, 0, 0, 0)))
                graphics.FillRectangle(shade, ClientRectangle);
            graphics.Restore(saved);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            // Keep status colors legible on bright video frames. The saved
            // wallpaper and the regular question's shade are left untouched.
            if (answerResult.HasValue && (video != null || backgroundImage != null))
                using (var veil = new SolidBrush(Color.FromArgb(98, 0, 0, 0)))
                    g.FillRectangle(veil, ClientRectangle);
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            if (dirty) PrimeWord();
            EnsureLayout(g);
            if (pendingMotion)
            {
                pendingMotion = false;
                if (Visible && (mastery != null || AutoScrollPosition.Y == 0))
                {
                    transition.Interval = mastery != null && mastery.Still ? mastery.Duration : 15;
                    motion.Restart();
                    transition.Start();
                }
            }
            if (opaqueAt >= 0 && mastery != null && !accelerated)
            {
                mastery.Draw(g, ClientSize, opaqueAt);
                opaqueAt = -1;
                return;
            }
            float offset = AutoScrollPosition.Y;
            if (!string.IsNullOrEmpty(topic)) DrawTopic(g, offset);
            if (mastery == null && motion.IsRunning)
            {
                double remaining = Math.Max(0, 1d - motion.Elapsed.TotalMilliseconds / Duration);
                offset += (float)Math.Round(5 * remaining * remaining * remaining);
            }
            // Video and motion frames reuse the last measured glyph runs.
            using (var ink = new SolidBrush(Theme.Text))
            {
                foreach (Run r in runs)
                {
                    float y = r.Top + offset;
                    if (y > e.ClipRectangle.Bottom) break;
                    if (y + r.Height < e.ClipRectangle.Top) continue;
                    if (ink.Color != r.Color) ink.Color = r.Color;
                    if (r.Example)
                    {
                        g.DrawString(r.Text, r.Font, ink, new PointF(margin + r.Left, y), typed);
                        if (r.Weight > 0)
                            g.DrawString(r.Text, r.Font, ink, new PointF(margin + r.Left + r.Weight, y), typed);
                    }
                    else
                        g.DrawString(r.Text, r.Font, ink,
                            new RectangleF(margin, y, textWidth + 2, r.Height + 2), regular);
                }
            }
            if (mastery != null && (!accelerated || printing))
                mastery.Draw(g, ClientSize, EffectTime);
        }

        private bool LightBackground()
        {
            BackgroundAppearance bg;
            return video == null && backgroundImage == null && appearance != null && !appearance.HideWallpapers
                && backgroundKey != null && appearance.Settings.backgrounds.TryGetValue(backgroundKey, out bg)
                && Color.FromArgb(bg.color).GetBrightness() > .57f;
        }

        private void DrawTopic(Graphics g, float offset)
        {
            bool light = LightBackground();
            Color topicColor = correctionTopic ? UiPalette.Current.Warning : UiPalette.Current.Accent;
            Color secondary = light ? Color.FromArgb(55, 55, 55) : UiPalette.Current.Muted;
            if (answerResult.HasValue) topicColor = Theme.AnswerColor(answerResult.Value, light);
            else if (light) topicColor = ModernUI.Blend(topicColor, Color.Black, .72f);
            int x = (int)margin, y = (int)(inset + offset), h = (int)Math.Ceiling(topicHeight);
            int available = (int)textWidth;
            int w = Math.Min(available, TextRenderer.MeasureText(g, topic, topicFont).Width + 32);
            if (y + h < 0 || y > Height || w < 8) return;
            var old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var shape = ModernUI.Round(new Rectangle(x, y, w, h), h / 2))
            using (Brush fill = new SolidBrush(Color.FromArgb(26, topicColor)))
            using (Brush dot = new SolidBrush(topicColor))
            {
                g.FillPath(fill, shape);
                g.FillEllipse(dot, x + 13, y + (h - 7) / 2, 7, 7);
            }
            g.SmoothingMode = old;
            TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter
                | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
            TextRenderer.DrawText(g, topic, topicFont, new Rectangle(x + 23, y, Math.Max(1, w - 26), h),
                topicColor, flags);
            int right = x + available;
            if (!string.IsNullOrWhiteSpace(position) && available > w + 120)
            {
                int countWidth = Math.Min(available - w - 12, TextRenderer.MeasureText(g, position, positionFont).Width + 4);
                TextRenderer.DrawText(g, position, positionFont, new Rectangle(right - countWidth, y, countWidth, h),
                    secondary, flags | TextFormatFlags.Right);
                right -= countWidth + 14;
            }
            if (right > x + w + 20)
                using (var line = new Pen(Color.FromArgb(42, secondary)))
                    g.DrawLine(line, x + w + 16, y + h / 2, right, y + h / 2);
        }

        private float LayoutPlain(Graphics g, Block block, float top)
        {
            Font font = FontFor(block.Role);
            float line = font.GetHeight(g), height = (float)Math.Ceiling(line * 1.32f), y = 0;
            Color color = Color.FromArgb(StyleFor(block.Role).color);
            if (block.Hint && color.ToArgb() == Color.White.ToArgb())
                color = LightBackground() ? Color.FromArgb(76, 76, 76) : UiPalette.Current.Muted;
            TextAppearance builtIn;
            if (Original.text.TryGetValue(block.Role, out builtIn) && color.ToArgb() == builtIn.color)
            {
                if (block.Role == "correct" || block.Role == "error")
                    color = Theme.AnswerColor(block.Role == "correct", LightBackground());
                else if (block.Role == "mastered") color = UiPalette.Current.Goal;
                else if (color.ToArgb() == Color.White.ToArgb() && LightBackground())
                    color = Color.FromArgb(45, 45, 45);
            }
            string content = block.Text.Replace("\r", "");
            foreach (string paragraph in content.Split('\n'))
            {
                if (paragraph.Length == 0) { y += line * .8f; continue; }
                for (int index = 0; index < paragraph.Length; )
                {
                    int chars, lines;
                    string segment = MeasureChunk(paragraph, index);
                    g.MeasureString(segment, font, new SizeF(textWidth, line * 1.25f), regular, out chars, out lines);
                    int n = SafeBreak(segment, chars);
                    if (n < segment.Length && InWord(segment[n]) && InWord(segment[n - 1]))
                    {
                        int boundary = n;
                        while (boundary > 0 && InWord(segment[boundary - 1])) boundary--;
                        if (boundary > 0) n = boundary;
                    }
                    runs.Add(new Run { Text = segment.Substring(0, n), Font = font, Color = color,
                        Top = top + y, Height = height });
                    index += n;
                    y += height;
                }
            }
            return y;
        }

        private static string MeasureChunk(string text, int index)
        {
            int count = Math.Min(2048, text.Length - index);
            if (index + count < text.Length && char.IsSurrogatePair(text, index + count - 1)) count--;
            return text.Substring(index, count);
        }

        private static bool InWord(char c)
        {
            return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')
                || c == '_' || c == '\'' || c == '’' || c == '-' || char.IsDigit(c);
        }

        private static int SafeBreak(string text, int count)
        {
            count = Math.Min(text.Length, Math.Max(1, count));
            if (count < text.Length && char.IsSurrogatePair(text, count - 1))
                count = count > 1 ? count - 1 : 2;
            return count;
        }

        private float LayoutExample(Graphics g, string text, float top)
        {
            float x = 0, y = 0, normal = FontFor("example").GetHeight(g) * 1.3f, line = normal;
            foreach (Match segment in Regex.Matches(text ?? "", @"\[\[(.*?)\]\]|([^\[]+|\[)", RegexOptions.Singleline))
            {
                bool target = segment.Value.StartsWith("[[");
                string value = target ? segment.Groups[1].Value : segment.Value;
                string role = target ? "exampleTarget" : "example";
                Font font = FontFor(role);
                TextAppearance style = StyleFor(role);
                Color ink = style.color == Color.White.ToArgb() && LightBackground()
                    ? Color.FromArgb(45, 45, 45) : Color.FromArgb(style.color);
                float h = font.GetHeight(g) * 1.3f;
                float weight = target && style.weight > 700 ? (style.weight - 700) / 200f : 0;
                foreach (Match token in Regex.Matches(value.Replace("\r", ""), @"\n|[^\S\n]+|[^\s]+"))
                {
                    string piece = token.Value;
                    if (piece == "\n") { x = 0; y += line; line = normal; continue; }
                    for (int index = 0; index < piece.Length; )
                    {
                        string part = MeasureChunk(piece, index);
                        float w = g.MeasureString(part, font, int.MaxValue, typed).Width;
                        if (x > 0 && x + w > textWidth) { x = 0; y += line; line = normal; }
                        if (w > textWidth)
                        {
                            int count, lines;
                            g.MeasureString(part, font, new SizeF(textWidth, h), typed, out count, out lines);
                            part = part.Substring(0, SafeBreak(part, count));
                            w = g.MeasureString(part, font, int.MaxValue, typed).Width;
                        }
                        if (x > 0 || !string.IsNullOrWhiteSpace(part))
                        {
                            line = Math.Max(line, h);
                            runs.Add(new Run { Text = part, Font = font, Color = ink,
                                Left = x, Top = top + y, Height = h, Example = true, Weight = weight });
                            x += w;
                        }
                        index += part.Length;
                    }
                }
            }
            return y + line;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                StopMotion();
                transition.Dispose();
                regular.Dispose();
                typed.Dispose();
                topicFont.Dispose();
                positionFont.Dispose();
                ForgetWallpaper();
                if (video != null) video.Dispose();
                foreach (Font font in fonts.Values) font.Dispose();
                if (backgroundImage != null) backgroundImage.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
