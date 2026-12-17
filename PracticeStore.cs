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
        public string rangeLabel { get; set; }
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
        public bool deferred { get; set; }
        public WordEntry word { get; set; }
        public NotebookRecord previous { get; set; }
        public string after { get; set; }
        public List<WordEntry> recent { get; set; }
    }

    // Read-only compatibility with the first preview. No new practice can be parked.
    internal sealed class PausedPractice
    {
        public PracticeSessionState session { get; set; }
        public List<PracticeUndo> undo { get; set; }
    }

    internal sealed class PracticeState
    {
        public int version { get; set; }
        public PracticeSessionState current { get; set; }
        public List<PracticeUndo> undo { get; set; }
        public List<PracticeAttempt> attempts { get; set; }
        public List<PracticeSessionState> completed { get; set; }
        public List<PausedPractice> held { get; set; }
    }

    internal sealed class PracticeStore
    {
        private readonly string path;
        private PracticeState state;
        private string archivedAttempts;
        private string archivedSessions;
        private string heldJson;
        private int archiveLength;
        private string deckJson;
        private string undoJson;
        private readonly List<string> liveRows = new List<string>();
        private readonly HashSet<int> attemptedIndices = new HashSet<int>();
        private List<PracticeAttempt> sessionAttempts;

        // Session attempts need not be a contiguous suffix in old files. Build
        // the index once on load or after undo, then append in acceptance order.
        private void IndexSession()
        {
            if (sessionAttempts != null) return;
            sessionAttempts = new List<PracticeAttempt>();
            attemptedIndices.Clear();
            if (Current == null) return;
            foreach (PracticeAttempt attempt in state.attempts)
            {
                if (attempt.sessionId != Current.id) continue;
                sessionAttempts.Add(attempt);
                attemptedIndices.Add(attempt.taskIndex);
            }
        }

        internal bool HasAttempt(int taskIndex)
        {
            IndexSession();
            return attemptedIndices.Contains(taskIndex);
        }

        internal int PendingRetries(int currentIndex)
        {
            IndexSession();
            return attemptedIndices.Count(i => i >= currentIndex);
        }

        internal IEnumerable<PracticeAttempt> CurrentAttempts()
        {
            IndexSession();
            return sessionAttempts.AsReadOnly();
        }

        // Keep the original file and undo stack independent from the new
        // learning-center session. A 1.x client can still read the normal slot.
        public PracticeStore Drills { get; private set; }

        public PracticeStore(string root) : this(root, false) { }

        private PracticeStore(string root, bool isDrill)
        {
            if (!isDrill) Drills = new PracticeStore(root, true);
            path = Path.Combine(root, isDrill ? "drill_state.json" : "practice_state.json");
            if (File.Exists(path))
            {
                state = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }
                    .Deserialize<PracticeState>(File.ReadAllText(path, new UTF8Encoding(false, true)));
                if (!Readable(state))
                    throw new InvalidDataException(Path.GetFileName(path) + " 进度无效，未覆盖原文件。");
            }
            else state = new PracticeState { version = 1, attempts = new List<PracticeAttempt>(),
                completed = new List<PracticeSessionState>() };
            if (state.undo == null) state.undo = new List<PracticeUndo>();
            if (state.attempts == null) state.attempts = new List<PracticeAttempt>();
            if (state.completed == null) state.completed = new List<PracticeSessionState>();
        }

        internal static bool Readable(PracticeState saved)
        {
            if (saved == null || saved.version != 1 ||
                (saved.current == null && saved.attempts == null && saved.completed == null)) return false;
            if ((saved.attempts != null && saved.attempts.Any(a => a == null))
                || (saved.completed != null && saved.completed.Any(s => s == null))
                || (saved.undo != null && saved.undo.Any(f => f == null || f.word == null))) return false;
            if (saved.held != null && saved.held.Count != 0)
            {
                var ids = new HashSet<string>((saved.completed ?? new List<PracticeSessionState>()).Select(x => x.id));
                if (saved.current != null) ids.Add(saved.current.id);
                foreach (var row in saved.held)
                    if (row == null || row.session == null || !row.session.active || !row.session.paused
                        || string.IsNullOrWhiteSpace(row.session.id) || !ids.Add(row.session.id)
                        || !ReadableDeck(row.session.engine)
                        || (row.undo != null && row.undo.Any(f => f == null || f.word == null))) return false;
            }
            return saved.current == null || !saved.current.active || ReadableDeck(saved.current.engine);
        }

        private static bool ReadableDeck(PracticeEngineSnapshot engine)
        {
            return engine != null && engine.deck != null && engine.currentIndex >= 0
                && engine.currentIndex <= engine.deck.Count && engine.deck.All(x => x != null);
        }

        public PracticeSessionState Current { get { return state.current; } }
        public IList<PracticeAttempt> Attempts { get { return state.attempts.AsReadOnly(); } }
        public IList<PracticeSessionState> Completed { get { return state.completed.AsReadOnly(); } }

        public IEnumerable<PracticeAttempt> AllAttempts
        {
            get { return Drills == null ? Attempts : Attempts.Concat(Drills.Attempts); }
        }

        public IEnumerable<PracticeSessionState> AllSessions
        {
            get
            {
                foreach (var session in Completed) yield return session;
                if (Active != null) yield return Active;
                if (Drills != null)
                    foreach (var session in Drills.AllSessions) yield return session;
            }
        }

        internal PracticeSessionState Active
        {
            get { return Current != null && Current.active ? Current : null; }
        }

        // Called inside the same save as the new settings and the timer checkpoint.
        // Consent applies only to the round whose progress was shown to the user.
        internal void StartConfirmed(GameEngine prepared, string kind, string range, PracticeSessionState confirmed)
        {
            if (prepared == null || prepared.CurrentDeck.Count == 0)
                throw new InvalidOperationException("新范围没有可练习的题目。");
            if (!ReferenceEquals(Active, confirmed))
                throw new InvalidOperationException("当前题单已变化，请重新确认。");
            ProgressFiles.Run(Path.GetDirectoryName(path), delegate
            {
                if (confirmed != null)
                {
                    confirmed.input = string.Empty;
                    confirmed.revealStage = 0;
                    confirmed.dictationMeaningShown = false;
                    confirmed.feedback = null;
                    confirmed.viewedAttemptIndex = null;
                    FinishCurrent();
                }
                Begin(prepared, kind);
                Current.rangeLabel = range;
            });
        }

        public void Begin(GameEngine engine, string kind = "free")
        {
            if (state.current != null && state.current.active) FinishCurrent();
            archivedAttempts = archivedSessions = deckJson = undoJson = null;
            liveRows.Clear();
            sessionAttempts = null;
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
                    // A deferred miss has moved between capturing this frame
                    // and adding it to the undo stack.
                    if (state.attempts.Count > frame.attemptsBefore)
                    {
                        int position = state.attempts.Last().taskIndex;
                        frame.deferred = position != frame.index;
                        frame.index = position;
                    }
                    frame.after = notebooks.LearningStamp(word);
                    state.undo.Add(frame);
                    undoJson = null;
                }
                TrimUndo(limit);
                Save();
            });
        }

        // Move the original question instead of appending another copy.
        // Its previous answers, example and mode keep a single identity.
        internal void DeferWrongAnswer(GameEngine engine, int index)
        {
            if (index < 0 || index >= engine.CurrentDeck.Count || engine.CurrentIndex != index + 1
                || state.attempts.Count == 0 || state.attempts.Last().taskIndex != index
                || state.attempts.Last().correct || state.attempts.Last().sessionId != Current.id)
                throw new InvalidOperationException("待重练的题目与本次作答不匹配。");
            MoveTask(engine, index, engine.CurrentDeck.Count - 1);
            engine.CurrentIndex = index;
            engine.GetNextQuestion();
        }

        private void MoveTask(GameEngine engine, int from, int to)
        {
            if (from == to) return;
            engine.MoveTask(from, to);
            RemapTasks(i => i == from ? to : i > from && i <= to ? i - 1
                : i >= to && i < from ? i + 1 : i);
        }

        private void RemapTasks(Func<int, int> remap)
        {
            IndexSession();
            attemptedIndices.Clear();
            foreach (var attempt in sessionAttempts)
            {
                attempt.taskIndex = remap(attempt.taskIndex);
                attemptedIndices.Add(attempt.taskIndex);
            }
            foreach (var frame in state.undo) frame.index = remap(frame.index);
            liveRows.Clear();
            deckJson = undoJson = null;
        }

        private void TrimUndo(int limit)
        {
            limit = Math.Max(0, Math.Min(5, limit));
            if (state.undo.Count > limit)
            {
                state.undo.RemoveRange(0, state.undo.Count - limit);
                undoJson = null;
            }
        }

        // A skip leaves notebook membership unchanged. An answer adds an attempt.
        // Check the existing undo frame so a restored session needs no extra state.
        internal WordEntry MasteryToUndo(NotebookStore notebooks)
        {
            return UndoIsMastery(notebooks) ? state.undo.Last().word : null;
        }

        internal bool UndoIsMastery(NotebookStore notebooks)
        {
            var top = state.undo.LastOrDefault();
            if (top == null || top.word == null || top.attemptsBefore != state.attempts.Count) return false;
            var current = notebooks.GetRecord(top.word);
            // Favorite practice can contain a word already marked as mastered.
            // Only an explicit mastery refreshes its revision. Skipping it does not.
            return current != null && current.notebook == Notebooks.Mastered
                && (top.previous == null || top.previous.notebook != Notebooks.Mastered
                    || top.previous.membershipRevision != current.membershipRevision);
        }

        public WordEntry Undo(GameEngine engine, NotebookStore notebooks, int limit, bool atEnd = false)
        {
            TrimUndo(limit);
            if (Current == null || (!Current.active && !atEnd) || state.undo.Count == 0) return null;
            if (atEnd && (Current.active || engine.CurrentIndex != engine.CurrentDeck.Count
                || !state.completed.Any(x => x.id == Current.id))) return null;
            PracticeUndo frame = state.undo.Last();
            int from = frame.index, to = engine.CurrentIndex;
            if (from < 0 || from >= engine.CurrentDeck.Count || (!frame.deferred && from > to + 1) ||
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
                {
                    state.attempts.RemoveAt(frame.attemptsBefore);
                    if (sessionAttempts != null) sessionAttempts.RemoveAt(sessionAttempts.Count - 1);
                }
                // Keep the live question and its draft, then redo the undone task.
                // Move all parallel arrays and remap retry/history indices together.
                if (atEnd)
                {
                    state.completed.RemoveAll(x => x.id == Current.id);
                    archivedSessions = null;
                    Current.active = true;
                    engine.CurrentIndex = from;
                    engine.GetNextQuestion();
                }
                else if (frame.deferred && from > to)
                {
                    // On the correction page return to the original prompt.
                    // If the next prompt is live, preserve it and its draft.
                    MoveTask(engine, from, Current.feedback == null ? to + 1 : to);
                    engine.GetNextQuestion();
                }
                else if (from < to)
                {
                    int count = engine.RequeueAfterCurrent(from);
                    RemapTasks(i => i < from || i > to ? i
                        : i < from + count ? to - count + 1 + i - from : i - count);
                }
                // The archive prefix predates this session. Only its suffix
                // can have changed through removing an attempt or remapping.
                sessionAttempts = null;
                liveRows.Clear();
                deckJson = undoJson = null;
                Current.engine = engine.ExportState();
                Current.feedback = null;
                Save();
            });
            return frame.word;
        }

        // Remove only pending questions, as GameEngine does. History retains
        // distinct identities for removed tasks, including all their retries.
        internal void RemoveRemainingMode(GameEngine engine, string mode)
        {
            if (engine == null) throw new ArgumentNullException("engine");
            if (Current == null || !Current.active || string.IsNullOrEmpty(mode)) return;
            PracticeEngineSnapshot before = engine.ExportState();
            int start = before.currentIndex;
            if (start < 0 || start >= before.deck.Count) return;

            IndexSession();
            int negative = -1, removed = 0;
            var remap = new int[before.deck.Count];
            for (int i = 0; i < remap.Length; i++)
            {
                string oldMode = i < before.modes.Count ? before.modes[i] : "word";
                if (i >= start && string.Equals(oldMode, mode, StringComparison.OrdinalIgnoreCase))
                {
                    // Earlier mode changes may already occupy negative indices.
                    while (attemptedIndices.Contains(negative)) negative--;
                    remap[i] = negative--;
                    removed++;
                }
                else remap[i] = i - removed;
            }
            if (removed == 0) return;

            ProgressFiles.Run(Path.GetDirectoryName(path), delegate
            {
                engine.RemoveRemainingMode(mode);
                foreach (PracticeAttempt attempt in sessionAttempts)
                    if (attempt.taskIndex >= start && attempt.taskIndex < remap.Length)
                        attempt.taskIndex = remap[attempt.taskIndex];

                // Undo verifies the latest attempt and its notebook stamp. It
                // cannot cross a removed action whose history must be retained.
                int discard = 0;
                for (int i = 0; i < state.undo.Count; i++)
                {
                    PracticeUndo frame = state.undo[i];
                    if (frame.index < 0 || frame.index >= remap.Length || remap[frame.index] < 0)
                        discard = i + 1;
                    else frame.index = remap[frame.index];
                }
                if (discard != 0) state.undo.RemoveRange(0, discard);
                sessionAttempts = null;
                liveRows.Clear();
                deckJson = undoJson = null;
                Current.engine = engine.ExportState();
                if (remap[start] < 0 || engine.CurrentIndex != start)
                {
                    Current.input = string.Empty;
                    Current.revealStage = 0;
                    Current.dictationMeaningShown = false;
                    Current.feedback = null;
                    Current.viewedAttemptIndex = null;
                }
                Save();
            });
        }

        private static bool SameDeck(PracticeEngineSnapshot a, PracticeEngineSnapshot b)
        {
            if (a == null || b == null || a.deck == null || b.deck == null
                || a.modes == null || b.modes == null || a.examples == null || b.examples == null
                || a.deck.Count != b.deck.Count || a.modes.Count != b.modes.Count
                || a.examples.Count != b.examples.Count) return false;
            // ExportState makes new containers, retaining the immutable question
            // objects. Reordering, removing a mode or replacing a word invalidates
            // the snapshot even when the visible text happens to be the same.
            for (int i = 0; i < a.deck.Count; i++)
                if (!ReferenceEquals(a.deck[i], b.deck[i])) return false;
            for (int i = 0; i < a.examples.Count; i++)
                if (!ReferenceEquals(a.examples[i], b.examples[i])) return false;
            for (int i = 0; i < a.modes.Count; i++)
                if (a.modes[i] != b.modes[i]) return false;
            return true;
        }

        public void SavePosition(GameEngine engine, string input, int revealStage,
            bool dictationMeaningShown, bool paused)
        {
            if (state.current == null || !state.current.active) return;
            PracticeEngineSnapshot next = engine.ExportState();
            PracticeEngineSnapshot saved = state.current.engine;
            bool sameDeck = SameDeck(saved, next);
            if (sameDeck && (state.current.input ?? string.Empty) == (input ?? string.Empty)
                && state.current.revealStage == Math.Max(0, revealStage)
                && state.current.dictationMeaningShown == dictationMeaningShown && state.current.paused == paused
                && next.currentIndex == saved.currentIndex && next.reviewMode == saved.reviewMode
                && next.favoriteMode == saved.favoriteMode && next.retryOnWrong == saved.retryOnWrong
                && next.showFirstLetter == saved.showFirstLetter) return;
            if (!sameDeck) deckJson = null;
            state.current.engine = next;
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
            bool retry = HasAttempt(taskIndex);
            var attempt = new PracticeAttempt
            {
                sessionId = state.current.id,
                word = GameEngine.CleanEnglish(word), mode = mode,
                taskIndex = taskIndex, correct = correct, retry = retry,
                answeredAt = answeredAt, feedback = feedback
            };
            state.attempts.Add(attempt);
            sessionAttempts.Add(attempt);
            attemptedIndices.Add(taskIndex);
            Save();
        }

        public void Resume(GameEngine engine)
        {
            if (state.current == null || !state.current.active || state.current.engine == null)
                throw new InvalidOperationException("没有可继续的自由练习。");
            engine.RestoreState(state.current.engine);
            if (engine.CurrentIndex != state.current.engine.currentIndex)
            {
                // The user may have mastered the paused word in the notebook.
                // Its draft and hint stage belong to that task alone.
                state.current.input = string.Empty;
                state.current.revealStage = 0;
                state.current.dictationMeaningShown = false;
            }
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
            int? selected = index < 0 ? (int?)null : index;
            if (state.current.viewedAttemptIndex == selected) return;
            state.current.viewedAttemptIndex = selected;
            Save();
        }

        public void FinishCurrent()
        {
            if (state.current == null || !state.current.active) return;
            state.current.active = false;
            state.current.paused = false;
            state.completed.Add(state.current);
            Save();
        }

        private string SerializeCurrent(JavaScriptSerializer json)
        {
            PracticeSessionState session = Current;
            var engine = session.engine;
            if (engine == null) return json.Serialize(session);
            if (deckJson == null)
                deckJson = json.Serialize(new { engine.deck, engine.examples, engine.modes }).Substring(1);
            var data = new StringBuilder(1024);
            json.Serialize(new { session.id, session.createdAt, session.kind, session.rangeLabel, session.studyDate, session.active,
                session.paused, session.input, session.revealStage, session.dictationMeaningShown,
                session.activeMilliseconds, session.feedback, session.viewedAttemptIndex }, data);
            data.Length--;
            data.Append(",\"engine\":");
            json.Serialize(new { engine.currentIndex, engine.showFirstLetter, engine.retryOnWrong,
                engine.reviewMode, engine.favoriteMode }, data);
            data.Length--;
            return string.Concat(data.ToString(), ",", deckJson, "}");
        }

        private IEnumerable<string> SerializeProgress()
        {
            var json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            if (Current == null) return new[] { json.Serialize(state) };

            // Each commit still writes a complete v2 document. Older sessions
            // never change, and accepted attempts only change on undo.
            if (archivedAttempts == null)
            {
                int start = state.attempts.FindIndex(a => a.sessionId == Current.id);
                archiveLength = start < 0 ? state.attempts.Count : start;
                string prefix = json.Serialize(state.attempts.Take(archiveLength));
                archivedAttempts = prefix.Substring(0, prefix.Length - 1);
            }
            // FinishCurrent adds the same object to completed. Its final feedback
            // and history position must stay in sync until a new session begins.
            int count = state.completed.Count;
            bool includeCurrent = count != 0 && ReferenceEquals(state.completed[count - 1], Current);
            if (archivedSessions == null)
            {
                string sessions = json.Serialize(state.completed.Take(count - (includeCurrent ? 1 : 0)));
                archivedSessions = sessions.Substring(0, sessions.Length - 1);
            }
            if (undoJson == null) undoJson = json.Serialize(state.undo);
            string current = SerializeCurrent(json);
            while (archiveLength + liveRows.Count < state.attempts.Count)
            {
                int index = archiveLength + liveRows.Count;
                if (index > 0) liveRows.Add(json.Serialize(state.attempts[index]).Insert(0, ","));
                else liveRows.Add(json.Serialize(state.attempts[index]));
            }
            var output = new List<string>(liveRows.Count + 14) {
                "{\"version\":", json.Serialize(state.version), ",\"current\":", current,
                ",\"undo\":", undoJson, ",\"attempts\":", archivedAttempts
            };
            output.AddRange(liveRows);
            output.Add("],\"completed\":");
            output.Add(archivedSessions);
            if (includeCurrent)
            {
                if (count > 1) output.Add(",");
                output.Add(current);
            }
            output.Add("]");
            // Do not discard older preview data if a user restores such a backup.
            if (state.held != null && state.held.Count != 0)
            {
                if (heldJson == null) heldJson = json.Serialize(state.held);
                output.Add(",\"held\":");
                output.Add(heldJson);
            }
            output.Add("}");
            return output;
        }

        private void Save()
        {
            ProgressFiles.Save(Path.GetDirectoryName(path), this, delegate
            {
                ProgressFiles.StageParts(path, SerializeProgress());
            }, null);
        }
    }
}
