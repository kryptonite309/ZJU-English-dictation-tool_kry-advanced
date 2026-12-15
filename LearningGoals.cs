using System;
using System.Collections.Generic;
using System.Linq;

namespace EnglishDictationTool
{
    internal sealed class LearningDay
    {
        private readonly HashSet<string> correct = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, HashSet<string>> practiced =
            new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        public int Words { get { return correct.Count; } }
        public int Attempts { get; private set; }
        public int Correct { get; private set; }
        public int FirstAttempts { get; private set; }
        public int FirstCorrect { get; private set; }
        public int Practiced(string module)
        {
            HashSet<string> values;
            return practiced.TryGetValue(module, out values) ? values.Count : 0;
        }
        public void Add(string module, string word, bool right, bool retry)
        {
            HashSet<string> words;
            if (!practiced.TryGetValue(module, out words)) practiced[module] = words = new HashSet<string>();
            words.Add(word);
            Attempts++;
            if (!retry) FirstAttempts++;
            if (right)
            {
                correct.Add(word);
                Correct++;
                if (!retry) FirstCorrect++;
            }
        }
    }

    internal sealed class GoalProgress
    {
        public DateTime Day;
        public int Words;
        public int Target;
        public int Streak;
        public bool Reached { get { return Target > 0 && Words >= Target; } }
        public string Label
        {
            get { return (Reached ? "今日已达标" : "今日目标") + "   " + Words + " / " + Target + " 词"; }
        }
    }

    // A derived, in-memory index. No daily counters to save, synchronise or migrate.
    // Histories normally only grow. Rebuild on undo, restore or removal.
    internal sealed class LearningLedger
    {
        private sealed class Cursor
        {
            public int Count;
            public object Last;
            public bool CanAppend<T>(IList<T> rows)
            {
                return Count == 0 || (rows != null && Count <= rows.Count
                    && Object.ReferenceEquals(Last, rows[Count - 1]));
            }
            public void Append<T>(IList<T> rows, Action<T> add)
            {
                if (rows == null) return;
                while (Count < rows.Count)
                {
                    T row = rows[Count++];
                    add(row);
                    Last = row;
                }
            }
        }

        private readonly StudyStore study;
        private readonly PracticeStore practice;
        private readonly Dictionary<StudyList, Cursor> cursors = new Dictionary<StudyList, Cursor>();
        private readonly Dictionary<DateTime, LearningDay> days = new Dictionary<DateTime, LearningDay>();
        private Cursor free = new Cursor();
        private Cursor drills = new Cursor();

        public LearningLedger(StudyStore study, PracticeStore practice)
        {
            this.study = study;
            this.practice = practice;
        }

        public void Sync()
        {
            var lists = study.Lists;
            var attempts = practice == null ? null : practice.Attempts;
            var extra = practice == null || practice.Drills == null ? null : practice.Drills.Attempts;
            int known = 0;
            foreach (StudyList list in lists)
            {
                Cursor cursor;
                if (cursors.TryGetValue(list, out cursor) && cursor.CanAppend(list.history)) known++;
            }
            if (known != cursors.Count || !free.CanAppend(attempts) || !drills.CanAppend(extra))
            {
                cursors.Clear(); days.Clear(); free = new Cursor(); drills = new Cursor();
            }
            foreach (StudyList list in lists)
            {
                Cursor cursor;
                if (!cursors.TryGetValue(list, out cursor)) cursors[list] = cursor = new Cursor();
                if (list.history == null || cursor.Count == list.history.Count) continue;
                cursor.Append(list.history, delegate(StudyTask task)
                {
                    if (task == null || task.skipped || task.mastered || task.word == null) return;
                    Add(task.answeredAt, list.kind, DataLoader.WordKey(task.word),
                        task.correct, task.replay || task.attempt > 1);
                });
            }
            free.Append(attempts, AddPractice);
            drills.Append(extra, AddPractice);
        }

        private void AddPractice(PracticeAttempt attempt)
        {
            if (attempt == null) return;
            Add(attempt.answeredAt, "free", StudyStore.NormalizeAnswer(attempt.word),
                attempt.correct, attempt.retry);
        }

        private void Add(DateTime time, string kind, string key, bool correct, bool retry)
        {
            if (time == DateTime.MinValue || string.IsNullOrEmpty(kind) || string.IsNullOrEmpty(key)) return;
            var date = StudyStore.StudyDay(time);
            LearningDay activity;
            if (!days.TryGetValue(date, out activity)) days.Add(date, activity = new LearningDay());
            activity.Add(kind, key, correct, retry);
        }

        public LearningDay ForDay(DateTime day)
        {
            LearningDay result;
            return days.TryGetValue(day.Date, out result) ? result : new LearningDay();
        }

        public GoalProgress Snapshot(DateTime now)
        {
            Sync();
            DateTime date = StudyStore.StudyDay(now);
            int streak = 0;
            DateTime start = days.ContainsKey(date) ? date : date.AddDays(-1);
            for (DateTime d = start; days.ContainsKey(d); d = d.AddDays(-1)) streak++;
            return new GoalProgress { Day = date, Words = ForDay(date).Words,
                Target = study.Settings.dailyWordGoal, Streak = streak };
        }

        public static int TrailingRun(IEnumerable<bool> results)
        {
            int run = 0;
            foreach (bool ok in results) run = ok ? run + 1 : 0;
            return run;
        }

        public static int BestRun(IEnumerable<bool> results)
        {
            int run = 0, best = 0;
            foreach (bool ok in results)
            {
                run = ok ? run + 1 : 0;
                best = Math.Max(best, run);
            }
            return best;
        }
    }
}
