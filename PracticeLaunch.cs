using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace EnglishDictationTool
{
    internal sealed partial class MainForm
    {
        private void OpenLearningCenter()
        {
            List<WordEntry> selected;
            string mode, kind;
            using (var center = new LearningCenterForm(study, practice, notebooks, loader, ledger, appearance))
            {
                DialogResult result = center.ShowDialog(this);
                if (center.LibraryChanged) { PopulateBooks(); ApplyFreeSettingsControls(); }
                UpdateDailyButtons();
                if (result != DialogResult.OK) return;
                selected = center.Selection;
                mode = center.Mode;
                kind = center.Kind;
            }
            if (selected == null || selected.Count == 0) return;
            // A drill uses the existing free-practice save slot. Never archive a live
            // session implicitly or replace its draft, undo history or question order.
            if (practice.Current != null && practice.Current.active && !ArchiveStaleProblemFreeSession())
            {
                if (MessageBox.Show(this, "当前有一轮自由练习尚未结束。专项练习也使用这个进度位。"
                    + "\n\n现在返回原练习吗？完成或手动结束后，即可开始专项练习。",
                    "已保留原练习", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                    OpenFreePracticeWindow();
                return;
            }
            if (!engine.StartTargeted(selected, mode))
            {
                ShowDarkDialog("没有可练习的题目", "选中的词已掌握，或缺少可用的例句填空。", false);
                return;
            }
            ClearFreeSummary();
            BeginPreparedDeck(kind);
        }

        private void BeginPreparedDeck(string kind)
        {
            practice.Begin(engine, kind);
            freeHistoryIndex = -1; freeFeedback = null; freePaused = false;
            freeEndButton.Enabled = true;
            freePauseOverlay.Visible = false;
            freePauseButton.Text = "暂停自由练习";
            freePauseButton.Visible = true; freeStartButton.Visible = false;
            freePracticeWindow.SetModule(kind);
            studyModeWheel.SelectMode("free");
            RefreshModeSelection();
            freeProgress.ResetFeedback(ledger.Snapshot(DateTime.Now));
            StartFreeTimer(0);
            logArea.ClearContent();
            inputLine.Enabled = true;
            AskNextQuestion();
            OpenFreePracticeWindow();
        }

        protected override bool ProcessDialogKey(Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.J) && ContainsFocus)
            {
                OpenLearningCenter();
                return true;
            }
            return base.ProcessDialogKey(keyData);
        }
    }
}
