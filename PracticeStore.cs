using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace EnglishDictationTool
{
    internal sealed class PracticeAttempt
    {
        public string sessionId { get; set; }
        public string word { get; set; }
        public string mode { get; set; }
        public int taskIndex { get; set; }
        private DateTime _answeredAt;
        public DateTime answeredAt { get { return _answeredAt; } set { _answeredAt = LocalClock.At(value); } }
        public bool correct { get; set; }
        public bool retry { get; set; }
        public AnswerFeedback feedback { get; set; }
    }

    internal sealed class PracticeSessionState
    {
        public string id { get; set; }
        private DateTime _createdAt;
        public DateTime createdAt { get { return _createdAt; } set { _createdAt = LocalClock.At(value); } }
        public string kind { get; set; }
        public string studyDate { get; set; }
        public bool active { get; set; }
        public bool paused { get; set; }
        public PracticeEngineSnapshot engine { get; set; }
        public string input { get; set; }
        public int revealStage { get; set; }
        public bool dictationMeaningShown { get; set; }
        public long activeMilliseconds { get; set; }
        public AnswerFeedback feedback { get; set; }
        public int? viewedAttemptIndex { get; set; }
    }

    // Undo belongs to this practice session only. A single changed notebook entry
    // suffices, even if the daily study archive contains years of unrelated work.
    internal sealed class PracticeUndo
    {
        public int index { get; set; }
        public int attemptsBefore { get; set; }
        public WordEntry word { get; set; }
        public NotebookRecord previous { get; set; }
        public string after { get; set; }
        public List<WordEntry> recent { get; set; }
    }

    internal sealed class PracticeState
    {
        public int version { get; set; }
        public PracticeSessionState current { get; set; }
        public List<PracticeUndo> undo { get; set; }
        public List<PracticeAttempt> attempts { get; set; }
        public List<PracticeSessionState> completed { get; set; }
    }

    internal sealed class PracticeStore
    {
        private readonly string path;
        private PracticeState state;
        private string archivedAttempts;
        private string archivedSessions;
        private int archiveLength;

        public PracticeStore(string root)
        {
            path = Path.Combine(root, "practice_state.json");
            if (File.Exists(path))
            {
                state = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }
                    .Deserialize<PracticeState>(File.ReadAllText(path, Encoding.UTF8));
                if (state == null || state.version != 1)
                    throw new InvalidDataException("自由练习进度文件无效，未覆盖原文件。");
            }
            else state = new PracticeState { version = 1, attempts = new List<PracticeAttempt>(),
                completed = new List<PracticeSessionState>() };
            if (state.undo == null) state.undo = new List<PracticeUndo>();
            if (state.attempts == null) state.attempts = new List<PracticeAttempt>();
            if (state.completed == null) state.completed = new List<PracticeSessionState>();
        }

        public PracticeSessionState Current { get { return state.current; } }
        public IList<PracticeAttempt> Attempts { get { return state.attempts.AsReadOnly(); } }
        public IList<PracticeSessionState> Completed { get { return state.completed.AsReadOnly(); } }

        public void Begin(GameEngine engine, string kind = "free")
        {
            if (state.current != null && state.current.active) FinishCurrent();
            archivedAttempts = archivedSessions = null;
            state.undo.Clear();
            state.current = new PracticeSessionState
            {
                id = DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_" + Guid.NewGuid().ToString("N").Substring(0, 6),
                createdAt = DateTime.Now, kind = string.IsNullOrWhiteSpace(kind) ? "free" : kind,
                studyDate = StudyStore.StudyDayKey(DateTime.Now), active = true, paused = false,
                engine = engine.ExportState(), input = string.Empty
            };
            Save();
        }

        public void RecordAction(GameEngine engine, NotebookStore notebooks, int limit, Action change)
        {
            ProgressFiles.Run(Path.GetDirectoryName(path), delegate
            {
                WordEntry word = engine.GetNextQuestion();
                if (word == null || Current == null || !Current.active) return;
                PracticeUndo frame = limit <= 0 ? null : new PracticeUndo
                {
                    index = engine.CurrentIndex, word = word, attemptsBefore = state.attempts.Count,
                    previous = notebooks.CopyRecord(word), recent = notebooks.RecentWords.ToList()
                };
                change();
                if (frame != null)
                {
                    frame.after = notebooks.LearningStamp(word);
                    state.undo.Add(frame);
                }
                TrimUndo(limit);
                Save();
            });
        }

        private void TrimUndo(int limit)
        {
            limit = Math.Max(0, Math.Min(5, limit));
            if (state.undo.Count > limit) state.undo.RemoveRange(0, state.undo.Count - limit);
        }

        public WordEntry Undo(GameEngine engine, NotebookStore notebooks, int limit, bool atEnd = false)
        {
            TrimUndo(limit);
            if (Current == null || (!Current.active && !atEnd) || state.undo.Count == 0) return null;
            if (atEnd && (Current.active || engine.CurrentIndex != engine.CurrentDeck.Count
                || !state.completed.Any(x => x.id == Current.id))) return null;
            PracticeUndo frame = state.undo.Last();
            int from = frame.index, to = engine.CurrentIndex;
            if (from < 0 || from >= engine.CurrentDeck.Count || from > to + 1 ||
                (!atEnd && to >= engine.CurrentDeck.Count) ||
                !engine.CurrentDeck[from].Equals(frame.word) ||
                frame.attemptsBefore < 0 || frame.attemptsBefore > state.attempts.Count ||
                state.attempts.Count - frame.attemptsBefore > 1 ||
                (state.attempts.Count > frame.attemptsBefore &&
                    (state.attempts.Last().sessionId != Current.id || state.attempts.Last().taskIndex != from)) ||
                notebooks.LearningStamp(frame.word) != frame.after) return null;

            ProgressFiles.Run(Path.GetDirectoryName(path), delegate
            {
                notebooks.RestoreLearningRecord(frame.word, frame.previous, frame.recent);
                state.undo.RemoveAt(state.undo.Count - 1);
                if (state.attempts.Count > frame.attemptsBefore)
                    state.attempts.RemoveAt(frame.attemptsBefore);
                // Keep the live question and its draft, then redo the undone task.
                // Move all parallel arrays and remap retry/history indices together.
                if (atEnd)
                {
                    state.completed.RemoveAll(x => x.id == Current.id);
                    archivedAttempts = archivedSessions = null;
                    Current.active = true;
                    engine.CurrentIndex = from;
                    engine.GetNextQuestion();
                }
                else if (from < to)
                {
                    int count = engine.RequeueAfterCurrent(from);
                    Func<int, int> remap = i => i < from || i > to ? i
                        : i < from + count ? to - count + 1 + i - from : i - count;
                    foreach (PracticeAttempt a in state.attempts.Where(x => x.sessionId == Current.id))
                        a.taskIndex = remap(a.taskIndex);
                    foreach (PracticeUndo old in state.undo) old.index = remap(old.index);
                }
                Current.engine = engine.ExportState();
                Current.feedback = null;
                Save();
            });
            return frame.word;
        }

        public void SavePosition(GameEngine engine, string input, int revealStage,
            bool dictationMeaningShown, bool paused)
        {
            if (state.current == null || !state.current.active) return;
            state.current.engine = engine.ExportState();
            state.current.input = input ?? string.Empty;
            state.current.revealStage = Math.Max(0, revealStage);
            state.current.dictationMeaningShown = dictationMeaningShown;
            state.current.paused = paused;
            Save();
        }

        public void AddActiveMilliseconds(long milliseconds)
        {
            if (state.current == null || !state.current.active || milliseconds <= 0) return;
            state.current.activeMilliseconds = Math.Max(0, state.current.activeMilliseconds + milliseconds);
            Save();
        }

        public void RecordAttempt(WordEntry word, string mode, int taskIndex, bool correct,
            DateTime answeredAt, AnswerFeedback feedback = null)
        {
            if (state.current == null || !state.current.active) return;
            bool retry = state.attempts.Any(x => x.sessionId == state.current.id
                && x.taskIndex == taskIndex);
            state.attempts.Add(new PracticeAttempt
            {
                sessionId = state.current.id,
                word = GameEngine.CleanEnglish(word), mode = mode,
                taskIndex = taskIndex, correct = correct, retry = retry,
                answeredAt = answeredAt, feedback = feedback
            });
            Save();
        }

        public void Resume(GameEngine engine)
        {
            if (state.current == null || !state.current.active || state.current.engine == null)
                throw new InvalidOperationException("没有可继续的自由练习。");
            engine.RestoreState(state.current.engine);
        }

        public void SetPaused(bool paused)
        {
            if (state.current == null || !state.current.active) return;
            state.current.paused = paused;
            Save();
        }

        public void SaveFeedback(AnswerFeedback feedback)
        {
            if (state.current == null) return;
            state.current.feedback = feedback;
            Save();
        }

        public void SetViewedAttempt(int index)
        {
            if (state.current == null) return;
            state.current.viewedAttemptIndex = index < 0 ? (int?)null : index;
            Save();
        }

        public void FinishCurrent()
        {
            if (state.current == null || !state.current.active) return;
            archivedAttempts = archivedSessions = null;
            state.current.active = false;
            state.current.paused = false;
            state.completed.Add(state.current);
            if (state.completed.Count > 500)
                state.completed.RemoveRange(0, state.completed.Count - 500);
            Save();
        }

        private string SerializeProgress()
        {
            var json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            if (Current == null || !Current.active) return json.Serialize(state);

            // During a session only its own attempts, position and undo change.
            // Cache the immutable archive until Begin/FinishCurrent changes it.
            // All string values still go through the normal JSON encoder.
            if (archivedAttempts == null)
            {
                int start = state.attempts.FindIndex(a => a.sessionId == Current.id);
                archiveLength = start < 0 ? state.attempts.Count : start;
                string prefix = json.Serialize(state.attempts.Take(archiveLength));
                archivedAttempts = prefix.Substring(0, prefix.Length - 1);
                archivedSessions = json.Serialize(state.completed);
            }
            var output = new StringBuilder(archivedAttempts.Length + archivedSessions.Length + 4096);
            output.Append("{\"version\":").Append(json.Serialize(state.version));
            output.Append(",\"current\":"); json.Serialize(Current, output);
            output.Append(",\"undo\":"); json.Serialize(state.undo, output);
            output.Append(",\"attempts\":").Append(archivedAttempts);
            for (int i = archiveLength; i < state.attempts.Count; i++)
            {
                if (i > 0) output.Append(',');
                json.Serialize(state.attempts[i], output);
            }
            output.Append("],\"completed\":").Append(archivedSessions).Append('}');
            return output.ToString();
        }

        private void Save()
        {
            ProgressFiles.Save(Path.GetDirectoryName(path), this, delegate
            {
                ProgressFiles.Stage(path, SerializeProgress());
            }, null);
        }
    }
}
