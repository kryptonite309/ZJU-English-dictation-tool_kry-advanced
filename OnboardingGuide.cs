using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using WpfInput = System.Windows.Input;

namespace EnglishDictationTool
{
    internal sealed class OnboardingProgress
    {
        public string version { get; set; }
        public bool completed { get; set; }
        public bool skipped { get; set; }
        public int step { get; set; }
        public int revision { get; set; }
        public int? quickStep { get; set; }
        internal int oldStep;
    }

    internal sealed class OnboardingProgressStore
    {
        private readonly string path;
        // Revision 2 used 21 screens. Keep its progress index valid on downgrade,
        // and preserve the exact original index until the reader moves on.
        private static readonly int[] OldStarts = { 0, 1, 4, 8, 13 };

        public OnboardingProgressStore(string projectRoot)
        {
            path = Path.Combine(projectRoot, "onboarding_state.json");
        }

        private static int NewIndex(int old)
        {
            for (int i = OldStarts.Length - 1; i > 0; --i)
                if (old >= OldStarts[i]) return i;
            return 0;
        }

        public OnboardingProgress Load()
        {
            if (!File.Exists(path)) return new OnboardingProgress();
            try
            {
                var saved = new JavaScriptSerializer().Deserialize<OnboardingProgress>(
                    File.ReadAllText(path, new UTF8Encoding(false, true)));
                if (saved != null && saved.version == "1.3.5" && saved.revision == 2)
                {
                    saved.oldStep = Math.Max(0, Math.Min(20, saved.step));
                    saved.step = saved.quickStep.HasValue && saved.quickStep.Value >= 0
                        && saved.quickStep.Value < OldStarts.Length ? saved.quickStep.Value : NewIndex(saved.oldStep);
                    saved.completed |= saved.skipped;
                    return saved;
                }
                if (saved != null && saved.version == "1.3.5" && saved.revision < 2)
                    return new OnboardingProgress();
            }
            catch (Exception) { }
            // Avoid replacing an unreadable or newer record. Replay is still available.
            return new OnboardingProgress { completed = true };
        }

        public void Save(OnboardingProgress progress)
        {
            int index = Math.Max(0, Math.Min(OldStarts.Length - 1, progress.step));
            int legacy = progress.completed ? 20 :
                NewIndex(progress.oldStep) == index ? progress.oldStep : OldStarts[index];
            ProgressFiles.AtomicWrite(path, new JavaScriptSerializer().Serialize(new {
                version = "1.3.5", revision = 2, progress.completed, progress.skipped,
                step = legacy, quickStep = index
            }));
        }
    }

    internal sealed class OnboardingStep
    {
        public int Chapter;
        public string Target, Path, Title, Description;
    }

    // Only the tutorial position leaves this window. The sample answers, hints,
    // pause and star never reference the active quiz, notebook or practice store.
    internal sealed class GuidePractice
    {
        public const string Phrase = "dive into / in";
        internal readonly ExampleQuestion Question = ExampleCloze.First(new WordEntry {
            english = "apple", chinese = "苹果", examples = "I picked two [[apples]] today."
        });
        internal int Preview, Reveal;
        internal bool Favorite, Paused, ExampleDone, PhraseDone, WrongExample, WrongPhrase;
        internal string ExampleText = "", PhraseText = "";
        internal string Mode;
        internal int Solved { get { return (ExampleDone ? 1 : 0) + (PhraseDone ? 1 : 0); } }

        internal bool CheckExample(string input)
        {
            return Question.answers.Contains(StudyStore.NormalizeAnswer(input));
        }

        internal bool CheckPhrase(string input, bool strict)
        {
            if (StudyStore.NormalizeAnswer(input) == Phrase) return true;
            return !strict && PhraseAnswers.Matches(input, PhraseAnswers.Expand(Phrase));
        }
    }

    internal sealed class OnboardingController : IDisposable, IMessageFilter
    {
        public const int StepCount = 5;
        public const int ChapterCount = 3;
        private readonly Form main;
        private readonly HomeDashboardHost dashboard;
        private readonly Func<StudySettingsForm> settingsFactory;
        private readonly Func<StudySettings> readSettings;
        private readonly OnboardingProgressStore store;
        private readonly OnboardingStep[] steps = CreateSteps();
        private StudySettingsForm settings;
        private OnboardingProgress progress;
        private SpotlightPresentation presentation;
        private GuidePractice demo;
        private bool replay, closing, pending;
        public bool Active { get; private set; }

        public OnboardingController(Form mainForm, HomeDashboardHost homeDashboard,
            string projectRoot, Func<StudySettingsForm> createSettings, Func<StudySettings> readSettings)
        {
            main = mainForm;
            dashboard = homeDashboard;
            settingsFactory = createSettings;
            this.readSettings = readSettings ?? StudySettings.Defaults;
            store = new OnboardingProgressStore(projectRoot);
        }

        internal static OnboardingStep[] StepsForTests() { return CreateSteps(); }

        private static OnboardingStep[] CreateSteps()
        {
            return new[] {
                new OnboardingStep { Chapter = 1, Target = "mode_wheel", Path = "选择模式",
                    Title = "今天想怎么练？",
                    Description = "「新学」按计划抽词，先看后练。\n「自由练习」能跨词书勾选单元，自选题型。" },
                new OnboardingStep { Chapter = 2, Target = "example", Path = "新学  /  例句填空",
                    Title = "先看单词，再放回句子",
                    Description = "新学时先预习，再练习选好的题型。\n这次试试例句填空，留意句子里的词形。" },
                new OnboardingStep { Chapter = 2, Target = "phrase", Path = "自由练习  /  普通拼写",
                    Title = "试一下词组拼写",
                    Description = "在设置里勾选单元，再打开自由练习窗口。\n点「开始自由练习」后，就能按选好的题型练习。" },
                new OnboardingStep { Chapter = 2, Target = "settings", Path = "常用操作",
                    Title = "收藏这个词，也可以先暂停",
                    Description = "点下方按钮，或试试右边的快捷键。\n正式练习暂停时，会自动保存当前题和草稿。" },
                new OnboardingStep { Chapter = 3, Target = "tab:自由练习", Path = "设置  /  自由练习",
                    Title = "准备好开始练习了",
                    Description = "左边换书，右边勾单元。按住 Shift 点末项可跨书连选。\n这里仅供预览。到「设置 → 自由练习」调整并保存。" }
            };
        }

        public bool ShouldStart() { return !store.Load().completed; }

        public void Begin(bool replayMode)
        {
            if (Active) return;
            replay = replayMode;
            progress = replay ? new OnboardingProgress() : store.Load();
            if (progress.completed) return;
            demo = new GuidePractice();
            Active = true;
            dashboard.ModeRequested += ModeChanged;
            Application.AddMessageFilter(this);
            ShowStep();
        }

        private void ModeChanged(string key)
        {
            if (!Active || progress.step != 0) return;
            demo.Mode = key;
            if (presentation != null) presentation.Card.UpdateMode();
        }

        private void StepMode(int delta)
        {
            // Use the dashboard's actual keyboard handler so mode selection and
            // reduced-motion settings behave exactly like the home screen.
            var target = dashboard.Child;
            if (target == null) return;
            var source = System.Windows.PresentationSource.FromVisual(target);
            if (source == null) return;
            target.RaiseEvent(new WpfInput.KeyEventArgs(WpfInput.Keyboard.PrimaryDevice,
                source, Environment.TickCount, delta < 0 ? WpfInput.Key.Up : WpfInput.Key.Down)
                { RoutedEvent = WpfInput.Keyboard.KeyDownEvent });
        }

        public bool PreFilterMessage(ref Message m)
        {
            // Clicking through the highlight can leave the WPF dashboard or a
            // settings control focused. Enter must never start a real session.
            if (!Active || m.Msg != 0x100 || presentation == null || presentation.Card.ContainsFocus)
                return false;
            if (!main.ContainsFocus && (settings == null || !settings.ContainsFocus)) return false;
            Keys key = (Keys)m.WParam.ToInt32() | Control.ModifierKeys;
            if (key == Keys.Tab) presentation.Card.Activate();
            else presentation.Card.HandleKey(key);
            return true;
        }

        private void ShowStep()
        {
            CloseCard();
            if (!Active || main.IsDisposed) return;
            var step = steps[progress.step];
            Form owner = main;
            Func<Rectangle> target = null;
            if (step.Target == "tab:自由练习")
            {
                if (settings == null)
                {
                    settings = settingsFactory();
                    settings.FormClosing += SettingsClosing;
                    settings.SelectTab("自由练习");
                    settings.Show(main);
                }
                owner = settings;
                target = delegate { return settings.GuideTabScreen("自由练习"); };
            }
            else
            {
                CloseSettings();
                if (step.Target == "mode_wheel" || step.Target == "settings")
                    target = delegate { return dashboard.GuideTargetScreen(step.Target); };
            }
            var card = new GuideCalloutForm(step, progress.step, steps.Length, ChapterCount, replay,
                true, readSettings(), demo);
            card.Navigate += Navigate;
            card.ModeStep += StepMode;
            presentation = new SpotlightPresentation(owner, target, card);
            presentation.Show();
        }

        private void SettingsClosing(object sender, FormClosingEventArgs args)
        {
            if (closing || !Active || args.CloseReason != CloseReason.UserClosing) return;
            args.Cancel = true;
            Navigate(GuideAction.Later);
        }

        internal bool HandleHomeSettingsRequested()
        {
            if (!Active) return false;
            if (progress.step == 3) Navigate(GuideAction.Next);
            return true;
        }

        private void Navigate(GuideAction action)
        {
            if (!Active || pending) return;
            pending = true;
            // Never dispose the current window inside its button/key handler.
            main.BeginInvoke((Action)delegate
            {
                pending = false;
                if (!Active) return;
                if (action == GuideAction.Later) { Persist(); End(); return; }
                if (action == GuideAction.Skip || (action == GuideAction.Next && progress.step == steps.Length - 1))
                {
                    progress.completed = true;
                    progress.skipped = action == GuideAction.Skip;
                    Persist();
                    End();
                    return;
                }
                progress.step = Math.Max(0, progress.step + (action == GuideAction.Back ? -1 : 1));
                Persist();
                ShowStep();
            });
        }

        private void Persist()
        {
            if (replay) return;
            try { store.Save(progress); }
            catch (Exception error)
            {
                if (!(error is IOException || error is UnauthorizedAccessException)) throw;
                replay = true;
                MessageBox.Show(presentation == null ? main : (Form)presentation.Card,
                    "无法保存教程进度。本次仍可练习，下次将从上次保存的位置继续。", "新手教程",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        private void CloseCard()
        {
            if (presentation == null) return;
            presentation.Card.Navigate -= Navigate;
            presentation.Card.ModeStep -= StepMode;
            presentation.Dispose();
            presentation = null;
        }

        private void CloseSettings()
        {
            if (settings == null) return;
            closing = true;
            try
            {
                settings.FormClosing -= SettingsClosing;
                settings.DetachFreeSettings();
                settings.Close();
                settings.Dispose();
            }
            finally { settings = null; closing = false; }
        }

        private void End()
        {
            Dispose();
            if (!main.IsDisposed)
            {
                main.Activate();
                dashboard.Focus();
                if (dashboard.Child != null) dashboard.Child.Focus();
            }
        }

        public void NotifyApplicationClosing()
        {
            if (Active) Persist();
            Dispose();
        }

        public void Dispose()
        {
            if (!Active) return;
            Active = false;
            Application.RemoveMessageFilter(this);
            dashboard.ModeRequested -= ModeChanged;
            CloseCard();
            CloseSettings();
        }
    }

    internal enum GuideAction { Next, Back, Later, Skip }


    internal sealed class SpotlightPresentation : IDisposable
    {
        private readonly Form owner;
        private readonly Func<Rectangle> targetProvider;
        private readonly SpotlightMaskForm mask = new SpotlightMaskForm();
        private readonly SpotlightRingForm ring = new SpotlightRingForm();
        private readonly Timer timer = new Timer { Interval = 140 };
        private Rectangle lastTarget, lastOwner, lastWork;
        internal readonly GuideCalloutForm Card;

        internal SpotlightPresentation(Form owner, Func<Rectangle> target, GuideCalloutForm card)
        {
            this.owner = owner;
            targetProvider = target;
            Card = card;
            timer.Tick += delegate { Arrange(); };
        }

        public void Show()
        {
            Arrange();
            mask.Show(owner);
            if (!lastTarget.IsEmpty) ring.Show(owner);
            Card.Show(owner);
            Card.Activate();
            timer.Start();
        }

        private void Arrange()
        {
            if (owner.IsDisposed || !owner.Visible || owner.WindowState == FormWindowState.Minimized) return;
            var client = owner.RectangleToScreen(owner.ClientRectangle);
            var monitor = Screen.FromControl(owner).WorkingArea;
            var work = Rectangle.Intersect(client, monitor);
            if (work.Width < 860 || work.Height < 520) work = monitor;
            Rectangle target = targetProvider == null ? Rectangle.Empty :
                Rectangle.Intersect(Rectangle.Intersect(client, monitor), targetProvider());
            if (target.Width < 8 || target.Height < 8) target = Rectangle.Empty;
            else
            {
                target.Inflate(7, 7);
                target = Rectangle.Intersect(client, target);
            }
            if (client == lastOwner && work == lastWork && target == lastTarget) return;
            lastOwner = client; lastTarget = target; lastWork = work;
            mask.Bounds = client;
            Rectangle local = target;
            if (!local.IsEmpty) local.Offset(-client.Left, -client.Top);
            mask.SetHole(local);
            if (target.IsEmpty) ring.Hide();
            else
            {
                ring.SetTarget(target);
                if (mask.Visible && !ring.Visible) ring.Show(owner);
            }
            using (var g = owner.CreateGraphics()) Card.PlaceNear(target, work, g.DpiX / 96f);
            if (Card.Visible) Card.BringToFront();
        }

        public void Dispose()
        {
            timer.Stop(); timer.Dispose();
            Card.Dispose(); ring.Dispose(); mask.Dispose();
        }
    }

    internal sealed class SpotlightMaskForm : Form
    {
        public SpotlightMaskForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.Black;
            Opacity = .61d;
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams parameters = base.CreateParams;
                parameters.ExStyle |= 0x08000000 | 0x00000080;
                return parameters;
            }
        }

        public void SetHole(Rectangle hole)
        {
            Region next = new Region(new Rectangle(Point.Empty, ClientSize));
            if (!hole.IsEmpty) using (GraphicsPath rounded = ModernUI.Round(hole, 15)) next.Exclude(rounded);
            Region previous = Region;
            Region = next;
            if (previous != null) previous.Dispose();
        }


    }

    internal sealed class SpotlightRingForm : Form
    {
        public SpotlightRingForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            // Use a neutral colour key. Anti-aliased pixels are blended with the
            // form background before Windows removes the key colour; a coloured
            // key therefore leaks a purple/cyan fringe around rounded corners.
            BackColor = Color.Black;
            TransparencyKey = Color.Black;
            DoubleBuffered = true;
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams parameters = base.CreateParams;
                parameters.ExStyle |= 0x08000000 | 0x00000080 | 0x00000020;
                return parameters;
            }
        }

        public void SetTarget(Rectangle target)
        {
            Rectangle bounds = target;
            bounds.Inflate(17, 17);
            Bounds = bounds;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle frame = new Rectangle(17, 17,
                Math.Max(4, ClientSize.Width - 34), Math.Max(4, ClientSize.Height - 34));
            DrawGlow(e.Graphics, frame, 3, 5, UiPalette.Current.AccentSoft);
            DrawGlow(e.Graphics, frame, 0, 2, GuideColors.Accent);
        }

        private static void DrawGlow(Graphics graphics, Rectangle frame,
            int inflation, int width, Color color)
        {
            Rectangle rectangle = frame;
            rectangle.Inflate(inflation, inflation);
            using (GraphicsPath path = ModernUI.Round(rectangle, 15 + inflation))
            using (Pen pen = new Pen(color, width))
                graphics.DrawPath(pen, path);
        }


    }

    internal static class GuideColors
    {
        internal static Color Base { get { return UiPalette.Current.Surface; } }
        internal static Color Panel { get { return UiPalette.Current.Raised; } }
        internal static Color Border { get { return UiPalette.Current.Border; } }
        internal static Color Ink { get { return UiPalette.Current.Text; } }
        internal static Color Quiet { get { return UiPalette.Current.Muted; } }
        internal static Color Accent { get { return UiPalette.Current.Accent; } }
        internal static Color Warning { get { return UiPalette.Current.Warning; } }
    }

    // The app's usual flat toolbar buttons intentionally don't take keyboard
    // focus. These are tab stops so the tutorial also works without a mouse.
    internal sealed class GuideButton : Button
    {
        internal bool Primary, Link, Selected;
        private bool hover;

        public GuideButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw | ControlStyles.AllPaintingInWmPaint, true);
            Cursor = Cursors.Hand;
            UseMnemonic = false;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            BackColor = GuideColors.Base;
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Parent.BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color text = Primary ? UiPalette.Current.OnAccent : Selected ? GuideColors.Accent
                : Link && !hover ? GuideColors.Quiet : GuideColors.Ink;
            Color fill = Primary ? GuideColors.Accent : Selected ? UiPalette.Current.AccentSoft :
                Link ? Parent.BackColor : UiPalette.Current.Hover;
            if (hover && Enabled) fill = ModernUI.Blend(fill, Color.White, Primary ? .14f : .06f);
            if (!Enabled) { fill = GuideColors.Panel; text = GuideColors.Quiet; }
            using (var shape = ModernUI.Round(new Rectangle(1, 1, Width - 3, Height - 3), Height / 4))
            using (Brush b = new SolidBrush(fill))
            using (var outline = new Pen(Primary ? GuideColors.Ink : GuideColors.Accent, 1.5f))
            {
                g.FillPath(b, shape);
                if (Focused && ShowFocusCues) g.DrawPath(outline, shape);
            }
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, text, TextFormatFlags.NoPrefix |
                TextFormatFlags.NoPadding | TextFormatFlags.HorizontalCenter |
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }
    }


    internal sealed class GuidePanel : Panel
    {
        internal int Radius;
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent.BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var background = new SolidBrush(BackColor))
            using (var shape = ModernUI.Round(new Rectangle(0, 0, Width - 1, Height - 1), Radius))
                g.FillPath(background, shape);
        }
    }

    internal sealed class GuideCalloutForm : Form
    {
        private const int BaseWidth = 556;
        private const int MarginX = 28;
        private const int BodyWidth = BaseWidth - 2 * MarginX;
        private const int PanelTop = 177;
        private readonly OnboardingStep step;
        private readonly int index, count, sceneHeight;
        private readonly bool replay;
        private readonly StudySettings options;
        private readonly GuidePractice demo;
        private readonly List<Font> ownedFonts = new List<Font>();
        private float scale;
        private int wheelRemainder;
        private Panel scene, field;
        private Label caption, subject, explanation, status;
        private TextBox edit;
        private GuideButton next, hint, favorite, pause;
        private int HeightUnits { get { return PanelTop + sceneHeight + 131; } }
        private bool Example { get { return step.Target == "example"; } }
        private bool Phrase { get { return step.Target == "phrase"; } }
        private bool Solved { get { return Example ? demo.ExampleDone : demo.PhraseDone; } }

        internal event Action<GuideAction> Navigate;
        internal event Action<int> ModeStep;

        public GuideCalloutForm(OnboardingStep step, int index, int count,
            int chapterCount, bool replay, bool nextEnabled, StudySettings options = null, GuidePractice demo = null)
        {
            this.step = step; this.index = index; this.count = count;
            this.replay = replay;
            this.options = options ?? StudySettings.Defaults();
            this.demo = demo ?? new GuidePractice();
            sceneHeight = Example || Phrase ? 191 : index == 0 ? 114 : index == 3 ? 144 : 141;
            ModernUI.ApplyAppIcon(this);
            Text = "新手教程 · " + step.Path;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = GuideColors.Base;
            ForeColor = GuideColors.Ink;
            DoubleBuffered = true;
            using (var g = Graphics.FromHwnd(IntPtr.Zero))
                PlaceNear(Rectangle.Empty, Screen.FromPoint(Cursor.Position).WorkingArea, g.DpiX / 96f);
            Shown += delegate { FocusStep(); };
        }

        private int P(float value) { return (int)Math.Round(value * scale); }

        private Font Face(float size, bool bold = false, bool english = false)
        {
            var font = new Font(english ? "Segoe UI" : "Microsoft YaHei UI", size * scale,
                bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
            ownedFonts.Add(font);
            return font;
        }

        private T Add<T>(Control parent, T control, int x, int y, int w, int h) where T : Control
        {
            control.SetBounds(P(x), P(y), P(w), P(h));
            parent.Controls.Add(control);
            return control;
        }

        private Label LabelAt(Control host, string value, int x, int y, int w, int h,
            float size, Color ink, bool bold = false, bool english = false)
        {
            return Add(host, new Label { Text = value, AutoSize = false, UseMnemonic = false,
                TextAlign = ContentAlignment.MiddleLeft, Font = Face(size, bold, english),
                ForeColor = ink, BackColor = host.BackColor }, x, y, w, h);
        }

        private GuideButton ButtonAt(Control parent, string title, int x, int y, int w, int h,
            Action click, bool primary = false, bool link = false)
        {
            var button = new GuideButton { Text = title, Primary = primary, Link = link,
                Font = Face(link ? 14 : 15, primary), TabIndex = parent.Controls.Count + 2 };
            button.Click += delegate { click(); };
            return Add(parent, button, x, y, w, h);
        }

        private static string KeyName(int value)
        {
            if (value == (int)Keys.Enter) return "Enter";
            if (value == (int)Keys.Escape) return "Esc";
            return new KeysConverter().ConvertToString((Keys)value);
        }

        private void Send(GuideAction action) { if (Navigate != null) Navigate(action); }

        private void Compose(float factor)
        {
            scale = factor;
            bool wasActive = ContainsFocus;
            SuspendLayout();
            while (Controls.Count > 0) Controls[0].Dispose();
            foreach (var font in ownedFonts) font.Dispose();
            ownedFonts.Clear();
            ClientSize = new Size(P(BaseWidth), P(HeightUnits));
            using (var outer = ModernUI.Round(ClientRectangle, P(20)))
            {
                Region old = Region;
                Region = new Region(outer);
                if (old != null) old.Dispose();
            }
            LabelAt(this, (replay ? "教程回放" : "新手教程") + "    " + (index + 1).ToString("00") +
                " / " + count.ToString("00") + "      " + step.Path, MarginX, 15, BodyWidth - 98,
                29, 14, GuideColors.Accent, true);
            ButtonAt(this, replay ? "退出回放" : "跳过教程", BaseWidth - 113, 11, 95, 37,
                delegate { Send(replay ? GuideAction.Later : GuideAction.Skip); }, false, true);
            LabelAt(this, step.Title, MarginX - 2, 72, BodyWidth + 4, 39, 25, GuideColors.Ink, true);
            LabelAt(this, step.Description, MarginX, 115, BodyWidth, 49, 16, GuideColors.Quiet);

            scene = Add(this, new GuidePanel { Radius = P(14), BackColor = GuideColors.Panel, ForeColor = GuideColors.Ink },
                MarginX, PanelTop, BodyWidth, sceneHeight);

            status = LabelAt(this, "", MarginX, PanelTop + sceneHeight + 7, BodyWidth, 47, 14.5f, GuideColors.Quiet);
            int y = HeightUnits - 67;
            if (!replay)
                ButtonAt(this, "稍后继续", MarginX - 8, y, 86, 43, delegate { Send(GuideAction.Later); }, false, true);
            if (index > 0)
                ButtonAt(this, "上一步", BaseWidth - MarginX - 242, y, 94, 43, delegate { Send(GuideAction.Back); });
            next = ButtonAt(this, "", BaseWidth - MarginX - 138, y, 138, 43, Primary, true);
            next.TabIndex = 1;
            if (index == 0) BuildModes();
            else if (Example || Phrase) BuildExercise();
            else if (index == 3) BuildShortcuts();
            else BuildSummary();
            ResumeLayout(false);
            Invalidate();
            if (wasActive) FocusStep();
        }

        private void BuildModes()
        {
            LabelAt(scene, "切换模式", 20, 13, 150, 28, 14, GuideColors.Quiet);
            subject = LabelAt(scene, "", 20, 42, 460, 52, 21, GuideColors.Ink, true);
            UpdateMode();
            next.Text = "试填例句";
        }

        internal void UpdateMode()
        {
            if (index != 0 || subject == null) return;
            string selected = demo.Mode == "new" ? "新学" : demo.Mode == "free" ? "自由练习" :
                demo.Mode == "list_review" ? "历史列表复习" : demo.Mode == "problem_review" ? "错题与易错词复习" : "";
            subject.Text = selected.Length == 0 ? "滚动鼠标，或按 ↑ ↓ 试试" : "已选中「" + selected + "」";
            subject.ForeColor = selected.Length == 0 ? GuideColors.Ink : GuideColors.Accent;
            status.Text = selected.Length == 0 ? "接下来有两道示例题。答案和收藏都不会写入学习记录。" :
                "切换成功。正式学习时，选好模式后按 Enter 或点击开始按钮。";
        }

        private void BuildExercise()
        {
            const int inner = BodyWidth - 40;
            caption = LabelAt(scene, "", 20, 11, inner, 26, 14, GuideColors.Accent, true);
            subject = LabelAt(scene, "", 19, 40, inner, 39, 23, GuideColors.Ink, true, true);
            explanation = LabelAt(scene, "", 20, 81, inner, 31, 15, GuideColors.Quiet);
            field = Add(scene, new GuidePanel { Radius = P(9), BackColor = UiPalette.Current.Background }, 20, 124, 362, 48);
            field.Paint += delegate(object sender, PaintEventArgs args)
            {
                args.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var outline = new Pen(edit.Focused ? GuideColors.Accent : GuideColors.Border,
                    Math.Max(1f, scale * 1.35f)))
                using (var rounded = ModernUI.Round(new Rectangle(1, 1, field.Width - 3, field.Height - 3), P(9)))
                    args.Graphics.DrawPath(outline, rounded);
            };

            edit = Add(field, new TextBox { BackColor = field.BackColor, ForeColor = GuideColors.Ink,
                Font = Face(18, false, true), BorderStyle = BorderStyle.None, MaxLength = 80,
                TabIndex = 0, Name = "sampleAnswer", AccessibleName = "示例答案",
                Text = Example ? demo.ExampleText : demo.PhraseText }, 14, 11, 277, 28);
            edit.Top = (field.Height - edit.PreferredHeight) / 2;
            edit.GotFocus += delegate { field.Invalidate(); };
            edit.LostFocus += delegate { field.Invalidate(); };
            edit.TextChanged += delegate
            {
                if (Example) demo.ExampleText = edit.Text;
                else demo.PhraseText = edit.Text;
            };
            field.Click += delegate { edit.Focus(); };
            LabelAt(field, "Enter", 304, 8, 51, 32, 14, GuideColors.Quiet, true, true);
            hint = ButtonAt(scene, Example ? "看提示" : "看示例", 392, 124, 88, 48, Hint);
            RefreshExercise();
        }

        private void RefreshExercise()
        {
            bool preview = Example && demo.Preview < 3;
            field.Visible = hint.Visible = !preview;
            if (preview)
            {
                string[] names = { "单词", "例句", "释义" };
                caption.Text = "新学预习     " + (demo.Preview + 1) + " / 3    " + names[demo.Preview];
                subject.Text = demo.Preview == 0 ? "apple" : "I picked two apples today.";
                explanation.Text = demo.Preview == 0 ? "先读这个单词，想一想它的意思。" :
                    demo.Preview == 1 ? "注意 two 后面的复数形式。" : "apple    苹果      /      apples    苹果的复数形式";
                next.Text = demo.Preview == 0 ? "看例句" : demo.Preview == 1 ? "看释义" : "开始填空";
                status.Text = "新学会先展示整组单词。这里用一个词演示。";
                LabelAt(scene, "按 " + KeyName(options.previewKey) + "  " + next.Text,
                    20, 123, 460, 48, 16, GuideColors.Accent, true).Name = "previewKey";
                return;
            }
            if (Example)
            {
                bool first = options.exampleFirstLetterHints;
                caption.Text = "例句填空    ·    只填空缺部分";
                subject.Text = demo.Question.Render(ExampleRevealFlow.ShowsFirstLetter(demo.Reveal, first));
                explanation.Text = ExampleRevealFlow.ShowsMeaning(demo.Reveal, first)
                    ? "中文释义    苹果" : "根据 two，写出 apple 在句子中的正确形式。";
                status.Text = "留空按 " + KeyName(options.exampleHintKey) +
                    (first ? " 依次看首字母和释义。" : " 看释义。") + "输入后按 Enter 提交。";
            }
            else
            {
                caption.Text = options.strictPhrases ? "词组拼写    ·    当前严格判定" : "词组拼写    ·    当前宽松判定";
                subject.Text = GuidePractice.Phrase;
                explanation.Text = options.strictPhrases ? "跳入水中。请完整输入上面的词条，包含斜线。" :
                    "跳入水中。选一种完整写法，不要漏掉 dive。";
                status.Text = options.strictPhrases ? "已关闭词组宽松判定。开启后，dive in 和 dive into 都能判对。" :
                    "词库用斜线标出两种写法。可以输入 dive in 或 dive into，再按 Enter。";
            }
            next.Text = "提交答案";
            if (Solved) Success();
            else if (Example ? demo.WrongExample : demo.WrongPhrase) ShowMistake();
        }

        private void Hint()
        {
            if (Example)
            {
                bool first = options.exampleFirstLetterHints;
                if (!ExampleRevealFlow.ReadyToSubmit(demo.Reveal, first))
                {
                    demo.Reveal = ExampleRevealFlow.NextStage(demo.Reveal, first);
                    RefreshExercise();
                    if (ExampleRevealFlow.ShowsMeaning(demo.Reveal, first))
                        status.Text = "填写句子中实际出现的形式。输入后按 Enter 提交。";
                }
                else status.Text = "示例答案是 apples。正式练习中，提示用完后再按提示键就会提交。";
            }
            else status.Text = options.strictPhrases ? "当前严格判定，请输入 dive into / in。" :
                "输入 dive in 即可。只写 in 或 dive 会漏掉核心词。";
            edit.Focus();
        }

        private void Submit()
        {
            if (!ExampleRevealFlow.HasTypedAnswer(edit.Text)) { Hint(); return; }
            bool right = Example ? demo.CheckExample(edit.Text) : demo.CheckPhrase(edit.Text, options.strictPhrases);
            if (right)
            {
                if (Example) demo.ExampleDone = true; else demo.PhraseDone = true;
                Success();
                next.Focus();
                return;
            }
            if (Example) demo.WrongExample = true; else demo.WrongPhrase = true;
            ShowMistake();
            edit.Focus(); edit.SelectAll();
        }

        private void ShowMistake()
        {
            status.ForeColor = Theme.AnswerColor(false);
            status.Text = Example ? "这里应填 apples。two 后用复数，再试一次。正式新学会稍后复现错题。" :
                options.strictPhrases ? "严格判定需要完整词条。请再输入 dive into / in。" :
                "试试 dive in，或写成 dive into。斜线两侧共用的 dive 不能省略。";
            next.Text = "再试一次";
        }

        private void Success()
        {
            edit.ReadOnly = true;
            edit.ForeColor = Theme.AnswerColor(true);
            hint.Enabled = false;
            status.ForeColor = Theme.AnswerColor(true);
            bool corrected = Example ? demo.WrongExample : demo.WrongPhrase;
            status.Text = (corrected ? "订正成功！" : "答对了！") + (Example ?
                "句子里是 apples，填空时要保留实际词形。" :
                !options.freeRetryOnWrong ? "自由练习已选「不再重练」，答错后仍可查看正确答案。" :
                options.freeRetryAtEnd ? "自由练习会把错题放到列表末尾，再错就再排一次。" :
                "自由练习当前会立即重练。可在「答错后」选「列表末尾重练」。");
            next.Text = Example ? "试试词组" : "练习快捷键";
        }


        private void BuildShortcuts()
        {
            favorite = ButtonAt(scene, "收藏示例", 18, 15, 142, 48, ToggleFavorite);
            pause = ButtonAt(scene, "暂停示例", 18, 81, 142, 48, TogglePause);
            caption = LabelAt(scene, "", 181, 15, 300, 48, 15, GuideColors.Ink);
            explanation = LabelAt(scene, "", 181, 81, 300, 48, 15, GuideColors.Ink);
            RefreshShortcuts();
            next.Text = "打开设置";
        }

        private void RefreshShortcuts()
        {
            favorite.Enabled = !demo.Paused;
            favorite.Selected = demo.Favorite;
            favorite.Text = demo.Favorite ? "已收藏示例" : "收藏示例";
            pause.Text = demo.Paused ? "继续示例" : "暂停示例";
            caption.Text = KeyName(options.favoriteKey) + (demo.Favorite ? "    移出快捷收藏夹" : "    加入快捷收藏夹");
            explanation.Text = KeyName(options.pauseKey) + (demo.Paused ? "    恢复演练" : "    暂停演练");
            status.ForeColor = demo.Paused ? GuideColors.Warning : GuideColors.Quiet;
            status.Text = demo.Paused ? "已暂停。再次按 " + KeyName(options.pauseKey) + " 恢复，示例内容会保留。" :
                "演练只在本页生效。点主页高亮的「设置」，或用下方按钮查看练习范围。";
        }

        private void ToggleFavorite()
        {
            if (demo.Paused) return;
            demo.Favorite = !demo.Favorite;
            RefreshShortcuts();
            status.ForeColor = GuideColors.Accent;
            status.Text = demo.Favorite ? "示例已收藏。正式练习中，收藏不会改变错题或已掌握状态。" :
                "示例已移出收藏夹。真实收藏没有变化。";
        }

        private void TogglePause()
        {
            demo.Paused = !demo.Paused;
            RefreshShortcuts();
            if (!demo.Paused)
            {
                status.ForeColor = GuideColors.Accent;
                status.Text = "已恢复。" + (demo.Favorite ? "示例仍在收藏夹里。" : "") + "可以打开设置看看了。";
            }
        }

        private void BuildSummary()
        {
            string[] titles = { "每日计划", "答题与归档", "快捷键", "外观" };
            string[] actions = { "安排每天学习和复习的数量", "设置题型和词组宽松判定", "更改提示、暂停和收藏按键", "预览配色，更改字体和壁纸" };
            for (int i = 0; i < titles.Length; ++i)
            {
                LabelAt(scene, titles[i], 20, 3 + i * 34, 120, 32, 16, GuideColors.Accent, true);
                LabelAt(scene, actions[i], 146, 3 + i * 34, 336, 32, 16, GuideColors.Ink);
            }
            status.ForeColor = GuideColors.Accent;
            status.Text = demo.Solved == 2 ? "两题都答对了！正式练习会显示连对和达标提示。可从「帮助」回放。" :
                "正式练习答对后会显示进度。想再看一遍，可从主页「帮助」回放教程。";
            next.Text = replay ? "结束回放" : "完成教程";
        }

        private void FocusStep()
        {
            if ((Example && demo.Preview >= 3 || Phrase) && !Solved)
            {
                edit.Focus();
                if (Example ? demo.WrongExample : demo.WrongPhrase) edit.SelectAll();
                else edit.SelectionStart = edit.TextLength;
            }
            else next.Focus();
        }

        private void Primary()
        {
            if (Example && demo.Preview < 3)
            {
                demo.Preview++;
                if (scene.Controls.ContainsKey("previewKey"))
                    scene.Controls["previewKey"].Dispose();
                RefreshExercise(); FocusStep();
            }
            else if ((Example || Phrase) && !Solved) Submit();
            else Send(GuideAction.Next);
        }

        internal bool HandleKey(Keys key)
        {
            if (index == 3 && key == (Keys)options.pauseKey) { TogglePause(); return true; }
            if (index == 3 && key == (Keys)options.favoriteKey) { ToggleFavorite(); return true; }
            if (key == Keys.Escape) { Send(GuideAction.Later); return true; }
            if (index == 0 && (key == Keys.Up || key == Keys.Down))
            {
                if (ModeStep != null) ModeStep(key == Keys.Up ? -1 : 1);
                return true;
            }
            if (Example && demo.Preview < 3 && key == (Keys)options.previewKey)
            { Primary(); return true; }
            if (Example && demo.Preview == 3 && !Solved && key == (Keys)options.exampleHintKey)
            {
                if (ExampleRevealFlow.HasTypedAnswer(edit.Text) && (key == Keys.Enter
                    || ExampleRevealFlow.ReadyToSubmit(demo.Reveal, options.exampleFirstLetterHints))) Submit();
                else Hint();
                return true;
            }
            if (key != Keys.Enter) return false;
            if (Example && demo.Preview == 3 && !Solved && !ExampleRevealFlow.HasTypedAnswer(edit.Text))
            {
                status.Text = "留空时按 " + KeyName(options.exampleHintKey) + " 看提示，填好后按 Enter 提交。";
                return true;
            }
            Primary();
            return true;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Enter && ActiveControl is GuideButton && ActiveControl != next)
                return base.ProcessCmdKey(ref msg, keyData);
            return HandleKey(keyData) || base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (index != 0 || ModeStep == null) return;
            if (Math.Sign(wheelRemainder) != Math.Sign(e.Delta)) wheelRemainder = 0;
            wheelRemainder += e.Delta;
            int stepSize = SystemInformation.MouseWheelScrollDelta;
            while (Math.Abs(wheelRemainder) >= stepSize)
            {
                int direction = Math.Sign(wheelRemainder);
                wheelRemainder -= direction * stepSize;
                ModeStep(-direction);
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing && Navigate != null)
            {
                e.Cancel = true;
                Send(GuideAction.Later);
            }
            base.OnFormClosing(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var frame = ModernUI.Round(new Rectangle(1, 1, Width - 3, Height - 3), P(20)))
            using (var pen = new Pen(GuideColors.Border, Math.Max(1f, scale)))
                g.DrawPath(pen, frame);
            float width = (BodyWidth - 6f * (count - 1)) / count;
            for (int i = 0; i < count; ++i)
            {
                var box = new Rectangle(P(MarginX + i * (width + 6)), P(55), P(width), P(4));
                using (var track = ModernUI.Round(box, P(2)))
                using (var fill = new SolidBrush(i <= index ? GuideColors.Accent : GuideColors.Border))
                    g.FillPath(fill, track);
            }
            using (var pen = new Pen(GuideColors.Border))
                g.DrawLine(pen, P(MarginX), P(HeightUnits - 82), Width - P(MarginX), P(HeightUnits - 82));
        }

        // Choose a side before scaling. Clamping both axes inside that region
        // keeps the keyboard controls and the highlighted target visible.
        internal void PlaceNear(Rectangle target, Rectangle working, float dpiScale)
        {
            int gap = Math.Max(12, (int)(16 * dpiScale));
            working.Inflate(-gap, -gap);
            Rectangle[] zones = target.IsEmpty ? new[] { working } : new[] {
                Rectangle.FromLTRB(target.Right + gap, working.Top, working.Right, working.Bottom),
                Rectangle.FromLTRB(working.Left, working.Top, target.Left - gap, working.Bottom),
                Rectangle.FromLTRB(working.Left, target.Bottom + gap, working.Right, working.Bottom),
                Rectangle.FromLTRB(working.Left, working.Top, working.Right, target.Top - gap)
            };
            Func<Rectangle, float> fit = area => Math.Min((float)area.Width / BaseWidth,
                (float)area.Height / HeightUnits);
            Rectangle zone = zones.OrderByDescending(fit).First();
            float effective = Math.Max(.6f, Math.Min(dpiScale, fit(zone)));
            if (Math.Abs(scale - effective) > .001f) Compose(effective);
            int x = zone.Left + (zone.Width - Width) / 2;
            int center = target.IsEmpty ? zone.Top + zone.Height / 2 : target.Top + target.Height / 2;
            int y = Math.Max(zone.Top, Math.Min(zone.Bottom - Height, center - Height / 2));
            Location = new Point(x, y);
        }

        internal bool HasClippedTextForTests()
        {
            return IsClipped(this);
        }

        private static bool IsClipped(Control parent)
        {
            foreach (Control child in parent.Controls)
            {
                if (child.Left < 0 || child.Top < 0 || child.Right > parent.ClientSize.Width + 1 ||
                    child.Bottom > parent.ClientSize.Height + 1) return true;
                if ((child is Label || child is Button) && child.Text.Length != 0)
                {
                    var flags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding |
                        (child is Button ? TextFormatFlags.SingleLine : TextFormatFlags.WordBreak);
                    Size need = TextRenderer.MeasureText(child.Text, child.Font,
                        new Size(child.ClientSize.Width, int.MaxValue), flags);
                    if (need.Height > child.ClientSize.Height + 2 || need.Width > child.ClientSize.Width + 2)
                        return true;
                }
                if (IsClipped(child)) return true;
            }
            return false;
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (!disposing) return;
            foreach (var font in ownedFonts) font.Dispose();
            ownedFonts.Clear();
        }
    }

    internal sealed class HelpCenterForm : Form
    {
        public bool ReplayRequested { get; private set; }

        public HelpCenterForm(string message)
        {
            ModernUI.ApplyAppIcon(this);
            Text = "帮助";
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = ModernUI.FitWindow(760, 600);
            MinimumSize = new Size(640, 500);
            BackColor = Theme.Background; ForeColor = Theme.Text; Font = Theme.UiFont;

            TableLayoutPanel layout = new TableLayoutPanel { Dock = DockStyle.Fill,
                RowCount = 2, ColumnCount = 1, Padding = new Padding(22),
                BackColor = Theme.Background };
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
            Controls.Add(layout);
            RichTextBox content = new RichTextBox { Dock = DockStyle.Fill,
                ReadOnly = true, DetectUrls = true, BorderStyle = BorderStyle.None,
                BackColor = Theme.Background, ForeColor = Theme.Text,
                Text = message, ScrollBars = RichTextBoxScrollBars.Vertical };
            content.LinkClicked += delegate(object sender, LinkClickedEventArgs e)
            {
                try { System.Diagnostics.Process.Start(e.LinkText); }
                catch { }
            };
            layout.Controls.Add(content, 0, 0);
            FlowLayoutPanel actions = new FlowLayoutPanel { Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft, WrapContents = false,
                BackColor = Theme.Background, Padding = new Padding(0, 6, 0, 0) };
            Button close = new ModernButton { Text = "关闭", Width = 110, Height = 42 };
            Button replay = new ModernButton { Text = "回放新手教程",
                Width = 240, Height = 42, Primary = true };
            close.Click += delegate { Close(); };
            replay.Click += delegate
            {
                ReplayRequested = true;
                Close();
            };
            actions.Controls.Add(close); actions.Controls.Add(replay);
            layout.Controls.Add(actions, 0, 1);
            Theme.Apply(this);
        }
    }
}
