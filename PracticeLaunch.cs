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
            using (var center = new LearningCenterForm(study, regularPractice, notebooks, loader, ledger, appearance))
            {
                DialogResult result = center.ShowDialog(this);
                if (center.LibraryChanged) { PopulateBooks(); ApplyFreeSettingsControls(); }
                UpdateDailyButtons();
                if (result != DialogResult.OK) return;
                selected = center.Selection;
                mode = center.Mode;
                kind = center.Kind;
            }
            var drill = regularPractice.Drills;
            if (kind == "resume" || (drill.Current != null && drill.Current.active))
            {
                if (kind != "resume" && MessageBox.Show(this,
                    "上次的专项练习还没结束，题目和草稿都已保留。现在继续上次的专项练习吗？",
                    "继续专项练习", MessageBoxButtons.YesNo, MessageBoxIcon.Information) != DialogResult.Yes) return;
                SelectPractice(drill);
                ShowPracticeWindow();
                return;
            }
            if (selected == null || selected.Count == 0) return;
            if (!PrepareDrill(selected, mode, kind))
                ShowDarkDialog("没有可练习的题目", "选中的词已掌握，或缺少可用的例句填空。", false);
        }

        private bool PrepareDrill(List<WordEntry> selected, string mode, string kind)
        {
            var drill = regularPractice.Drills;
            if (drill.Current != null && drill.Current.active) return false;
            // Validate the requested deck before touching the visible exercise.
            var plan = new GameEngine(loader, notebooks);
            if (!plan.StartTargeted(selected, mode)) return false;
            SelectPractice(drill);
            engine.RestoreState(plan.ExportState());
            ClearFreeSummary();
            BeginPreparedDeck(kind);
            return true;
        }

        private void SelectPractice(PracticeStore destination)
        {
            if (practice == destination) return;
            ProgressFiles.Run(projectRoot, delegate
            {
                if (practice.Current != null && practice.Current.active)
                    practice.SavePosition(engine, freeHistoryIndex < 0 ? inputLine.Text : practice.Current.input,
                        exampleRevealStage, freeDictationMeaningShown, true);
                if (freeLearningTimer != null) freeLearningTimer.StopAndCommit();
            });
            if (freeLearningTimer != null) { freeLearningTimer.Dispose(); freeLearningTimer = null; }
            freePronouncer.Stop();
            ClearFreeSummary();
            practice = destination;
            freeHistoryIndex = -1;
            freePaused = freeDictationTemporarilyDisabled = freeDictationMeaningShown = awaitingFreeSummary = false;
            currentWord = lastFreeDictationSpoken = null;
            exampleRevealStage = 0;
            freeFeedback = null;
            engine.RestoreState(new PracticeEngineSnapshot { deck = new List<WordEntry>() });
            inputLine.Clear(); inputLine.Enabled = false;
            freePauseOverlay.Visible = freeProgress.Visible = freePauseButton.Visible = false;
            freeEndButton.Enabled = freeReplayButton.Enabled = freeNextButton.Enabled = false;
            freeStartButton.Visible = true;
            freePracticeWindow.SetModule("free");
            freeProgress.ResetFeedback(ledger.Snapshot(DateTime.Now));
            logArea.ClearContent();
            AppendToLog("点击开始自由练习，可在练习设置中选择词书和题型。", "normal");
            RestoreFreePracticeIfNeeded();
            UpdateFreeHistoryButtons();
            UpdateFreeFavoriteButton();
            RefreshModeSelection();
        }

        private void BeginPreparedDeck(string kind)
        {
            practice.Begin(engine, kind);
            freeHistoryIndex = -1; freeFeedback = null; freePaused = false;
            freeEndButton.Enabled = true;
            freePauseOverlay.Visible = false;
            freePauseButton.Text = "暂停练习";
            freePauseButton.Visible = true; freeStartButton.Visible = false;
            freePracticeWindow.SetModule(kind);
            studyModeWheel.SelectMode("free");
            RefreshModeSelection();
            freeProgress.ResetFeedback(ledger.Snapshot(DateTime.Now));
            StartFreeTimer(0);
            logArea.ClearContent();
            inputLine.Enabled = true;
            AskNextQuestion();
            ShowPracticeWindow();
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
