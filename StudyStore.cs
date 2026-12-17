using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace EnglishDictationTool
{
    internal sealed class StudySettings
    {
        public int newCount { get; set; }
        public int listCount { get; set; }
        public int problemCount { get; set; }
        public bool randomExtraction { get; set; }
        public bool fuzzyAnswers { get; set; }
        public bool strictPhrases { get; set; }
        public int dailyWordGoal { get; set; }
        public string examDay { get; set; }
        public string examBook { get; set; }
        public bool reduceMotion { get; set; }
        public string uiPalette { get; set; }
        public bool hideWallpapers { get; set; }
        public bool newExample { get; set; }
        public bool newDictation { get; set; }
        public bool newSpelling { get; set; }
        public bool listExample { get; set; }
        public bool listDictation { get; set; }
        public bool listSpelling { get; set; }
        public bool problemExample { get; set; }
        public bool problemDictation { get; set; }
        public bool problemSpelling { get; set; }
        public bool freeExample { get; set; }
        public bool freeDictation { get; set; }
        public bool freeSpelling { get; set; }
        public string freeBook { get; set; }
        public string freeSource { get; set; }
        public string freeFavoriteFolderId { get; set; }
        public bool freeUnitsConfigured { get; set; }
        public List<string> freeUnits { get; set; }
        // Null indicates a single-book save from an older version. An empty
        // list means the user explicitly cleared every book.
        public List<FreeBookRange> freeRanges { get; set; }
        public string freeContentMode { get; set; }
        public bool freeShowFirstLetter { get; set; }
        public bool freeRetryOnWrong { get; set; }
        // Missing in old saves, so enabled retries continue to be immediate.
        public bool freeRetryAtEnd { get; set; }
        public bool problemFreeExample { get; set; }
        public bool problemFreeDictation { get; set; }
        public bool problemFreeSpelling { get; set; }
        public bool problemFreeShowFirstLetter { get; set; }
        public bool problemFreeRetryOnWrong { get; set; }
        public List<string> newTaskOrder { get; set; }
        public List<string> listTaskOrder { get; set; }
        public List<string> problemTaskOrder { get; set; }
        public List<string> freeTaskOrder { get; set; }
        public List<string> problemFreeTaskOrder { get; set; }
        public string newQuestionOrder { get; set; }
        public string listQuestionOrder { get; set; }
        public string problemQuestionOrder { get; set; }
        public string freeQuestionOrder { get; set; }
        public bool exampleFirstLetterHints { get; set; }
        public bool dictationMeaningHint { get; set; }
        public bool allowOverlap { get; set; }
        public bool reviewDueOnly { get; set; }
        public bool carryOverCountsInNewCount { get; set; }
        public bool carryOverPreview { get; set; }
        public int exampleCorrectTarget { get; set; }
        public int dictationCorrectTarget { get; set; }
        public int spellingCorrectTarget { get; set; }
        public bool backupBeforeManualEnd { get; set; }
        public bool timerEnabled { get; set; }
        public string timerPrecision { get; set; }
        public int pauseKey { get; set; }
        public bool checkUpdatesOnStartup { get; set; }
        public int undoLimit { get; set; }
        public int autoBackupMinutes { get; set; }
        public int autoBackupKeep { get; set; }
        public int[] reviewDays { get; set; }
        public int previewKey { get; set; }
        public int exampleHintKey { get; set; }
        public int previousPageKey { get; set; }
        public int nextPageKey { get; set; }
        public int favoriteKey { get; set; }
        public int undoKey { get; set; }
        public int manualBackupKey { get; set; }
        public Dictionary<string, int> defaultBookCounts { get; set; }

        internal static bool UsesAnswerCharacter(int value)
        {
            var key = (System.Windows.Forms.Keys)value;
            if ((key & System.Windows.Forms.Keys.Modifiers) != 0) return false;
            return value == 32 || (value >= 48 && value <= 57) || (value >= 65 && value <= 90)
                || (value >= 96 && value <= 111) || (value >= 186 && value <= 192)
                || (value >= 219 && value <= 226);
        }

        public static StudySettings Defaults()
        {
            return new StudySettings
            {
                newCount = 20, listCount = 4, problemCount = 15, dailyWordGoal = 20, uiPalette = "mono",
                randomExtraction = false, fuzzyAnswers = false,
                newExample = false, newDictation = false, newSpelling = true,
                listExample = false, listDictation = false, listSpelling = true,
                problemExample = false, problemDictation = false, problemSpelling = true,
                freeExample = false, freeDictation = false, freeSpelling = true,
                freeBook = string.Empty, freeUnits = new List<string>(),
                freeSource = "units",
                freeContentMode = "all", freeShowFirstLetter = false,
                freeRetryOnWrong = true,
                problemFreeExample = false, problemFreeDictation = false,
                problemFreeSpelling = true, problemFreeShowFirstLetter = false,
                problemFreeRetryOnWrong = true,
                newTaskOrder = DefaultTaskOrder(), listTaskOrder = DefaultTaskOrder(),
                problemTaskOrder = DefaultTaskOrder(), freeTaskOrder = DefaultTaskOrder(),
                problemFreeTaskOrder = DefaultTaskOrder(),
                newQuestionOrder = "sequential", listQuestionOrder = "sequential",
                problemQuestionOrder = "sequential", freeQuestionOrder = "sequential",
                exampleFirstLetterHints = true,
                dictationMeaningHint = true,
                allowOverlap = true, reviewDueOnly = false, carryOverCountsInNewCount = true,
                carryOverPreview = true,
                exampleCorrectTarget = 0, dictationCorrectTarget = 0, spellingCorrectTarget = 3,
                backupBeforeManualEnd = true, timerEnabled = true, timerPrecision = "minute",
                pauseKey = (int)System.Windows.Forms.Keys.Escape,
                checkUpdatesOnStartup = false,
                undoLimit = 5, autoBackupMinutes = 10, autoBackupKeep = 6,
                reviewDays = new[] { 1, 3, 7, 14 },
                previewKey = (int)System.Windows.Forms.Keys.Enter,
                exampleHintKey = (int)System.Windows.Forms.Keys.Enter,
                previousPageKey = (int)(System.Windows.Forms.Keys.Shift | System.Windows.Forms.Keys.Q),
                nextPageKey = (int)(System.Windows.Forms.Keys.Shift | System.Windows.Forms.Keys.E),
                favoriteKey = (int)(System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.L),
                undoKey = (int)(System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.Z),
                manualBackupKey = (int)(System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.Shift | System.Windows.Forms.Keys.B),
                defaultBookCounts = new Dictionary<string, int>()
            };
        }

        private static List<string> DefaultTaskOrder()
        {
            return new List<string> { "example", "dictation", "spelling" };
        }
    }

    internal sealed class StudyWord
    {
        public WordEntry word { get; set; }
        public string book { get; set; }
        public string unit { get; set; }
        private DateTime _firstExtractedAt;
        public DateTime firstExtractedAt { get { return _firstExtractedAt; } set { _firstExtractedAt = LocalClock.At(value); } }
        private DateTime _priorityAt;
        public DateTime priorityAt { get { return _priorityAt; } set { _priorityAt = LocalClock.At(value); } }
        public List<string> acceptedAnswers { get; set; }
    }

    internal sealed class StudyItem
    {
        public WordEntry word { get; set; }
        public string sourceBook { get; set; }
        public string sourceUnit { get; set; }
        public bool released { get; set; }
        public bool mastered { get; set; }
        public bool exampleComplete { get; set; }
        public bool dictationComplete { get; set; }
        public bool spellingComplete { get; set; }
        private DateTime _firstAnsweredAt;
        public DateTime firstAnsweredAt { get { return _firstAnsweredAt; } set { _firstAnsweredAt = LocalClock.At(value); } }
        public bool carriedOver { get; set; }
    }

    internal sealed class StudyTask
    {
        public WordEntry word { get; set; }
        public string mode { get; set; }
        public string examplePrompt { get; set; }
        public string exampleAnswer { get; set; }
        public List<string> exampleAnswers { get; set; }
        public bool replay { get; set; }
        public int attempt { get; set; }
        private DateTime _answeredAt;
        public DateTime answeredAt { get { return _answeredAt; } set { _answeredAt = LocalClock.At(value); } }
        public bool correct { get; set; }
        public string submittedAnswer { get; set; }
        public bool skipped { get; set; }
        public bool mastered { get; set; }
        public bool notebookCounted { get; set; }
    }

    internal sealed class StudyList
    {
        public string id { get; set; }
        public string kind { get; set; }
        private DateTime _createdAt;
        public DateTime createdAt { get { return _createdAt; } set { _createdAt = LocalClock.At(value); } }
        public string studyDate { get; set; }
        public string lastActiveStudyDate { get; set; }
        public string status { get; set; }
        public string phase { get; set; }
        public List<string> sourceListIds { get; set; }
        public List<StudyItem> items { get; set; }
        public int previewCursor { get; set; }
        public int previewStage { get; set; }
        public List<StudyTask> tasks { get; set; }
        public int taskCursor { get; set; }
        public List<StudyTask> retries { get; set; }
        public List<StudyTask> history { get; set; }
        public int questionOrderSeed { get; set; }
        public bool paused { get; set; }
        public string pausedInput { get; set; }
        public int pausedRevealStage { get; set; }
        public int pausedPreviewReviewIndex { get; set; }
        public int pausedQuizReviewIndex { get; set; }
        public long activeMilliseconds { get; set; }
        public AnswerFeedback feedback { get; set; }
    }

    internal sealed class StudyUndo
    {
        // Only the selected list and one learning record may be rewound. The
        // two JSON strings below are for pre-2.0 snapshots read from disk.
        // Keep the frozen JSON of the previous question until the user actually
        // asks to undo or rename a book. The public on-disk property is unchanged.
        private StudyList expanded;
        internal string frozenList;
        internal bool HasList { get { return frozenList != null || expanded != null; } }
        public StudyList listBefore
        {
            get
            {
                if (frozenList != null)
                {
                    expanded = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }
                        .Deserialize<StudyList>(frozenList);
                    frozenList = null;
                }
                return expanded;
            }
            set { expanded = value; frozenList = null; }
        }

        private string header;
        internal void AppendTo(List<string> output, JavaScriptSerializer json)
        {
            if (!HasList)
            {
                output.Add(json.Serialize(this));
                return;
            }
            if (frozenList == null)
            {
                frozenList = json.Serialize(expanded);
                expanded = null;
            }
            // All fields except listBefore are fixed when the action commits.
            if (header == null)
            {
                string meta = json.Serialize(new { recordBefore, recentBefore, masteredBefore,
                    stateBefore, notebooksBefore, learningAfter, word, mode, listId });
                header = meta.Substring(0, meta.Length - 1) + ",\"listBefore\":";
            }
            output.Add(header);
            output.Add(frozenList);
            output.Add("}");
        }
        public NotebookRecord recordBefore { get; set; }
        public List<WordEntry> recentBefore { get; set; }
        public Dictionary<string, bool> masteredBefore { get; set; }
        public string stateBefore { get; set; }
        public string notebooksBefore { get; set; }
        public string learningAfter { get; set; }
        public WordEntry word { get; set; }
        public string mode { get; set; }
        public string listId { get; set; }
    }

    internal sealed class StudyEndResult
    {
        public string kind { get; set; }
        public int kept { get; set; }
        public int released { get; set; }
    }

    internal sealed class StudyProgress
    {
        public int completed { get; set; }
        public int total { get; set; }
        public int percent
        {
            get
            {
                if (total <= 0) return 100;
                return Math.Max(0, Math.Min(100, completed * 100 / total));
            }
        }
    }

    internal sealed class StudyState
    {
        public int version { get; set; }
        public StudySettings settings { get; set; }
        public List<StudyWord> words { get; set; }
        public List<StudyList> lists { get; set; }
        public List<WordEntry> priorityWords { get; set; }
        public List<StudyUndo> undo { get; set; }
        public List<StudyUndo> undoV2 { get; set; }

        internal static bool Readable(StudyState saved)
        {
            if (saved == null || saved.version != 1 || saved.settings == null || saved.words == null
                || saved.lists == null || saved.priorityWords == null || saved.undo == null
                || (saved.undoV2 != null && saved.undo.Count != 0)) return false;
            if (saved.lists.Any(x => x == null || string.IsNullOrWhiteSpace(x.id)
                || x.id.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || x.id == "." || x.id == "..")
                || saved.lists.GroupBy(x => x.id, StringComparer.OrdinalIgnoreCase).Any(x => x.Count() > 1)) return false;
            return (saved.undoV2 ?? saved.undo).All(x => x != null && (x.listBefore == null
                || (x.listBefore.id == x.listId && x.recentBefore != null && x.word != null
                    && x.listBefore.tasks != null && x.listBefore.items != null && x.listBefore.retries != null)));
        }

        internal StudyState ForDisk()
        {
            // A 1.x reader restores entire snapshots. Never expose a partial
            // undo frame to that reader, even during a downgrade.
            if (!undo.Any(x => x.HasList)) return this;
            StudyState copy = (StudyState)MemberwiseClone();
            copy.undoV2 = undo;
            copy.undo = new List<StudyUndo>();
            return copy;
        }
        public string activeListId { get; set; }
    }

    internal sealed class StudyStore
    {
        private readonly string root;
        private readonly string statePath;
        private readonly DataLoader loader;
        private readonly NotebookStore notebooks;
        private readonly Random random = new Random();
        private readonly HashSet<string> temporarilyDisabledDictation = new HashSet<string>();
        private Dictionary<string, string> vocabularyPartsOfSpeech;
        private StudyState state;
        public event EventHandler Changed;

        public StudyStore(string projectRoot, DataLoader dataLoader, NotebookStore notebookStore)
        {
            root = projectRoot;
            statePath = Path.Combine(root, "study_state.json");
            loader = dataLoader;
            notebooks = notebookStore;
            bool legacyTaskCounts = false;
            bool settingsMigrated = false;
            bool preserveExistingProgress = File.Exists(Path.Combine(root, "data",
                "preserve-archived-progress-v1.4.0.flag"));
            if (File.Exists(statePath))
            {
                string stateJson = File.ReadAllText(statePath, new UTF8Encoding(false, true));
                state = Deserialize<StudyState>(stateJson);
                if (!StudyState.Readable(state))
                    throw new InvalidDataException("学习状态或撤销记录无效，未覆盖数据。请核对备份。");
                if (state.undoV2 != null)
                {
                    state.undo = state.undoV2;
                    state.undoV2 = null;
                }
                if (stateJson.IndexOf("\"exampleFirstLetterHints\"", StringComparison.Ordinal) < 0)
                    state.settings.exampleFirstLetterHints = true;
                if (state.settings.exampleHintKey == 0 || StudySettings.UsesAnswerCharacter(state.settings.exampleHintKey))
                    state.settings.exampleHintKey = (int)System.Windows.Forms.Keys.Enter;
                if (state.settings.previousPageKey == 0)
                    state.settings.previousPageKey = (int)(System.Windows.Forms.Keys.Shift
                        | System.Windows.Forms.Keys.Q);
                if (state.settings.nextPageKey == 0)
                    state.settings.nextPageKey = (int)(System.Windows.Forms.Keys.Shift
                        | System.Windows.Forms.Keys.E);
                if (stateJson.IndexOf("\"dictationMeaningHint\"", StringComparison.Ordinal) < 0)
                    state.settings.dictationMeaningHint = true;
                if (stateJson.IndexOf("\"freeSpelling\"", StringComparison.Ordinal) < 0)
                    state.settings.freeSpelling = true;
                if (stateJson.IndexOf("\"freeRetryOnWrong\"", StringComparison.Ordinal) < 0)
                    state.settings.freeRetryOnWrong = true;
                if (stateJson.IndexOf("\"problemFreeSpelling\"", StringComparison.Ordinal) < 0)
                {
                    state.settings.problemFreeExample = state.settings.problemExample;
                    state.settings.problemFreeDictation = state.settings.problemDictation;
                    state.settings.problemFreeSpelling = state.settings.problemSpelling;
                    state.settings.problemFreeShowFirstLetter = false;
                    state.settings.problemFreeRetryOnWrong = true;
                    state.settings.problemFreeTaskOrder = state.settings.problemTaskOrder == null
                        ? new List<string> { "example", "dictation", "spelling" }
                        : new List<string>(state.settings.problemTaskOrder);
                    settingsMigrated = true;
                }
                if (stateJson.IndexOf("\"backupBeforeManualEnd\"", StringComparison.Ordinal) < 0)
                    state.settings.backupBeforeManualEnd = true;
                if (stateJson.IndexOf("\"timerEnabled\"", StringComparison.Ordinal) < 0)
                    state.settings.timerEnabled = true;
                if (stateJson.IndexOf("\"checkUpdatesOnStartup\"", StringComparison.Ordinal) < 0)
                    state.settings.checkUpdatesOnStartup = false;
                int legacyPauseKey = (int)(System.Windows.Forms.Keys.Control
                    | System.Windows.Forms.Keys.Shift | System.Windows.Forms.Keys.P);
                if (state.settings.pauseKey == 0 || state.settings.pauseKey == legacyPauseKey
                    || StudySettings.UsesAnswerCharacter(state.settings.pauseKey)
                    || state.settings.pauseKey == (int)System.Windows.Forms.Keys.Enter)
                {
                    state.settings.pauseKey = (int)System.Windows.Forms.Keys.Escape;
                    settingsMigrated = true;
                }
                NormalizeSettings(state.settings);
                legacyTaskCounts = stateJson.IndexOf("\"notebookCounted\"",
                    StringComparison.Ordinal) < 0;
                bool missingPreviewIndex = stateJson.IndexOf("\"pausedPreviewReviewIndex\"", StringComparison.Ordinal) < 0;
                bool missingQuizIndex = stateJson.IndexOf("\"pausedQuizReviewIndex\"", StringComparison.Ordinal) < 0;
                foreach (StudyList list in state.lists)
                {
                    if (list.items == null) list.items = new List<StudyItem>();
                    if (list.tasks == null) list.tasks = new List<StudyTask>();
                    if (list.retries == null) list.retries = new List<StudyTask>();
                    if (list.sourceListIds == null) list.sourceListIds = new List<string>();
                    if (string.IsNullOrWhiteSpace(list.lastActiveStudyDate))
                        list.lastActiveStudyDate = list.studyDate;
                    if (list.questionOrderSeed == 0) list.questionOrderSeed = StableHash(list.id);
                    if (missingPreviewIndex)
                        list.pausedPreviewReviewIndex = -1;
                    if (missingQuizIndex)
                        list.pausedQuizReviewIndex = -1;
                    if (list.history != null) continue;
                    list.history = new List<StudyTask>();
                    if (list.tasks != null)
                        foreach (StudyTask task in list.tasks.Take(Math.Min(list.taskCursor, list.tasks.Count)))
                            if (task.answeredAt != DateTime.MinValue) list.history.Add(task);
                }
            }
            else
            {
                string existing = Path.Combine(root, "study_lists");
                if (Directory.Exists(existing) && Directory.EnumerateFiles(existing, "*.json").Any())
                    throw new InvalidDataException("检测到已有学习列表，但找不到 study_state.json。已停止新建，请从备份恢复。");
                state = new StudyState
                {
                    version = 1, settings = StudySettings.Defaults(),
                    words = new List<StudyWord>(), lists = new List<StudyList>(),
                    priorityWords = new List<WordEntry>(), undo = new List<StudyUndo>()
                };
                NormalizeSettings(state.settings);
                Save();
            }
            if (legacyTaskCounts) MarkExistingHistoryCounted(state);
            if (!preserveExistingProgress &&
                (NormalizeDuplicateWords(state) || legacyTaskCounts || settingsMigrated))
            {
                foreach (StudyList list in state.lists.Where(x => x.status == "active"
                    && x.phase == "quiz")) RebuildPendingTasks(list);
                Save();
            }
            // A protected formal upgrade must not silently reopen archived lists or
            // rearrange the current new-word pool. The deployment policy is local to
            // this installation; isolated repair fixtures retain their original behavior.
            if (preserveExistingProgress) return;
            if (RestoreIncorrectlySettledReviews()) Save();
            bool filledSources = false;
            foreach (StudyList list in state.lists)
                foreach (StudyItem item in list.items ?? new List<StudyItem>())
                {
                    if (!string.IsNullOrWhiteSpace(item.sourceBook)) continue;
                    StudyWord source = FindWord(item.word);
                    if (source == null) continue;
                    item.sourceBook = source.book;
                    item.sourceUnit = source.unit;
                    filledSources = true;
                }
            if (filledSources) Save();
            SettleCrossDay(DateTime.Now);
        }

        private void MarkExistingHistoryCounted(StudyState target)
        {
            if (target == null || target.lists == null) return;
            foreach (StudyList list in target.lists)
            {
                if (list.history == null) continue;
                foreach (IGrouping<string, StudyTask> group in list.history.Where(x => x != null
                    && x.word != null && x.answeredAt != DateTime.MinValue).GroupBy(x =>
                        DataLoader.WordKey(x.word) + "\u001f" + (x.mode ?? string.Empty)))
                {
                    if (group.Any(x => x.notebookCounted)) continue;
                    StudyTask counted = group.FirstOrDefault(x => !x.replay) ?? group.First();
                    counted.notebookCounted = true;
                }
            }
            if (target.undo == null) return;
            foreach (StudyUndo frame in target.undo.Where(x => x != null
                && !string.IsNullOrWhiteSpace(x.stateBefore)))
            {
                StudyState snapshot = Deserialize<StudyState>(frame.stateBefore);
                if (snapshot == null) continue;
                MarkExistingHistoryCounted(snapshot);
                frame.stateBefore = Serialize(snapshot);
            }
        }

        private bool NormalizeDuplicateWords(StudyState target)
        {
            if (target == null || target.words == null || target.lists == null) return false;
            bool changed = false;
            Dictionary<string, string> libraryParts = VocabularyPartsOfSpeech();
            Dictionary<string, WordEntry> bySignature = new Dictionary<string, WordEntry>(
                StringComparer.Ordinal);
            List<StudyWord> mergedWords = new List<StudyWord>();
            foreach (IGrouping<string, StudyWord> group in target.words.Where(x => x != null
                && x.word != null).GroupBy(x => (x.book ?? string.Empty).ToLowerInvariant()
                    + "\u001f" + DataLoader.WordKey(x.word)))
            {
                List<StudyWord> members = group.ToList();
                StudyWord first = members[0];
                WordEntry mergedWord = DataLoader.MergeWordEntry(members.Select(x => x.word));
                string vocabularyPart;
                string wordKey = DataLoader.WordKey(mergedWord);
                if ((libraryParts.TryGetValue((first.book ?? string.Empty).ToLowerInvariant()
                        + "\u001f" + wordKey, out vocabularyPart)
                    || libraryParts.TryGetValue("\u001f" + wordKey, out vocabularyPart)))
                    mergedWord.partOfSpeech = PartOfSpeech.IsPhrase(mergedWord.english)
                        ? string.Empty : PartOfSpeech.Merge(mergedWord.partOfSpeech, vocabularyPart);
                List<DateTime> extracted = members.Select(x => x.firstExtractedAt)
                    .Where(x => x != DateTime.MinValue).ToList();
                StudyWord combined = new StudyWord
                {
                    word = mergedWord,
                    book = first.book,
                    unit = members.Select(x => x.unit).FirstOrDefault(x => !string.IsNullOrEmpty(x)),
                    firstExtractedAt = extracted.Count == 0 ? DateTime.MinValue : extracted.Min(),
                    priorityAt = members.Max(x => x.priorityAt),
                    acceptedAnswers = members.SelectMany(x => x.acceptedAnswers
                        ?? new List<string>()).Where(x => !string.IsNullOrWhiteSpace(x))
                        .Distinct(StringComparer.OrdinalIgnoreCase).ToList()
                };
                mergedWords.Add(combined);
                foreach (StudyWord member in members)
                    bySignature[FullWordKey(member.word)] = combined.word;
                if (members.Count > 1 || !combined.word.Equals(first.word)) changed = true;
            }
            target.words = mergedWords;

            Func<WordEntry, WordEntry> canonical = delegate(WordEntry word)
            {
                if (word == null) return null;
                WordEntry known;
                if (bySignature.TryGetValue(FullWordKey(word), out known)) return known;
                string key = DataLoader.WordKey(word);
                StudyWord match = target.words.FirstOrDefault(x => DataLoader.WordKey(x.word) == key);
                if (match != null) return match.word;
                string vocabularyPart;
                if (libraryParts.TryGetValue("\u001f" + key, out vocabularyPart))
                {
                    string mergedPart = PartOfSpeech.IsPhrase(word.english) ? string.Empty
                        : PartOfSpeech.Merge(word.partOfSpeech, vocabularyPart);
                    if (!string.Equals(word.partOfSpeech ?? string.Empty, mergedPart,
                        StringComparison.Ordinal))
                    {
                        word.partOfSpeech = mergedPart;
                        changed = true;
                    }
                }
                return word;
            };

            foreach (StudyList list in target.lists)
            {
                if (list.items == null) list.items = new List<StudyItem>();
                int oldCursor = list.previewCursor;
                HashSet<string> previewed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                List<StudyItem> items = new List<StudyItem>();
                Dictionary<string, StudyItem> byEnglish = new Dictionary<string, StudyItem>(
                    StringComparer.OrdinalIgnoreCase);
                for (int index = 0; index < list.items.Count; index++)
                {
                    StudyItem source = list.items[index];
                    WordEntry word = canonical(source.word);
                    string key = DataLoader.WordKey(word);
                    StudyItem item;
                    if (!byEnglish.TryGetValue(key, out item))
                    {
                        item = new StudyItem
                        {
                            word = word,
                            sourceBook = source.sourceBook,
                            sourceUnit = source.sourceUnit,
                            released = source.released,
                            mastered = source.mastered,
                            exampleComplete = source.exampleComplete,
                            dictationComplete = source.dictationComplete,
                            spellingComplete = source.spellingComplete,
                            firstAnsweredAt = source.firstAnsweredAt,
                            carriedOver = source.carriedOver
                        };
                        byEnglish[key] = item;
                        items.Add(item);
                    }
                    else
                    {
                        changed = true;
                        item.released = item.released && source.released;
                        item.mastered = item.mastered || source.mastered;
                        item.exampleComplete = item.exampleComplete || source.exampleComplete;
                        item.dictationComplete = item.dictationComplete || source.dictationComplete;
                        item.spellingComplete = item.spellingComplete || source.spellingComplete;
                        item.carriedOver = item.carriedOver || source.carriedOver;
                        if (item.firstAnsweredAt == DateTime.MinValue
                            || (source.firstAnsweredAt != DateTime.MinValue
                                && source.firstAnsweredAt < item.firstAnsweredAt))
                            item.firstAnsweredAt = source.firstAnsweredAt;
                    }
                    if (index < oldCursor) previewed.Add(key);
                    if (!word.Equals(source.word)) changed = true;
                }
                list.items = items;
                list.previewCursor = list.items.TakeWhile(x => previewed.Contains(
                    DataLoader.WordKey(x.word))).Count();
                if (list.previewCursor != oldCursor) changed = true;

                Dictionary<string, WordEntry> listWords = list.items.ToDictionary(
                    x => DataLoader.WordKey(x.word), x => x.word, StringComparer.OrdinalIgnoreCase);
                foreach (List<StudyTask> tasks in new[] { list.tasks, list.retries, list.history }
                    .Where(x => x != null))
                    foreach (StudyTask task in tasks.Where(x => x != null && x.word != null))
                    {
                        WordEntry before = task.word;
                        WordEntry listWord;
                        task.word = listWords.TryGetValue(DataLoader.WordKey(before), out listWord)
                            ? listWord : canonical(before);
                        if (!task.word.Equals(before)) changed = true;
                    }
            }

            if (target.priorityWords == null) target.priorityWords = new List<WordEntry>();
            target.priorityWords = target.priorityWords.Where(x => x != null).Select(canonical)
                .GroupBy(DataLoader.WordKey, StringComparer.OrdinalIgnoreCase)
                .Select(x => x.First()).ToList();
            if (target.undo == null) target.undo = new List<StudyUndo>();
            foreach (StudyUndo frame in target.undo.Where(x => x != null))
            {
                if (frame.word != null) frame.word = canonical(frame.word);
                if (string.IsNullOrWhiteSpace(frame.stateBefore)) continue;
                StudyState snapshot = Deserialize<StudyState>(frame.stateBefore);
                if (snapshot != null)
                {
                    NormalizeDuplicateWords(snapshot);
                    frame.stateBefore = Serialize(snapshot);
                }
            }
            return changed;
        }

        private static string FullWordKey(WordEntry word)
        {
            if (word == null) return string.Empty;
            return DataLoader.WordKey(word) + "\u001f" + DataLoader.Sanitize(word.chinese)
                + "\u001f" + DataLoader.Sanitize(word.examples)
                + "\u001f" + PartOfSpeech.Normalize(word.partOfSpeech);
        }

        private Dictionary<string, string> VocabularyPartsOfSpeech()
        {
            if (vocabularyPartsOfSpeech != null) return vocabularyPartsOfSpeech;
            vocabularyPartsOfSpeech = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string book in loader.GetAvailableBooks())
            {
                foreach (string unit in loader.GetUnitsForBook(book))
                {
                    foreach (WordEntry word in loader.LoadWordList(book, new[] { unit }))
                    {
                        string key = book.ToLowerInvariant() + "\u001f" + DataLoader.WordKey(word);
                        string existing;
                        vocabularyPartsOfSpeech.TryGetValue(key, out existing);
                        vocabularyPartsOfSpeech[key] = PartOfSpeech.Merge(existing, word.partOfSpeech);
                        string globalKey = "\u001f" + DataLoader.WordKey(word);
                        vocabularyPartsOfSpeech.TryGetValue(globalKey, out existing);
                        vocabularyPartsOfSpeech[globalKey] = PartOfSpeech.Merge(existing,
                            word.partOfSpeech);
                    }
                }
            }
            return vocabularyPartsOfSpeech;
        }

        internal string ProjectRoot { get { return root; } }
        public StudySettings Settings { get { return state.settings; } }
        public void UpdateSettings(StudySettings settings)
        {
            SaveTogether(delegate { UpdateSettingsCore(settings); });
        }

        private void UpdateSettingsCore(StudySettings settings)
        {
            StudySettings previous = state.settings;
            Dictionary<string, bool> rebuild = new Dictionary<string, bool>
            {
                { "new", TaskSettingsSignature(previous, "new") != TaskSettingsSignature(settings, "new") },
                { "list_review", TaskSettingsSignature(previous, "list_review") != TaskSettingsSignature(settings, "list_review") },
                { "problem_review", TaskSettingsSignature(previous, "problem_review") != TaskSettingsSignature(settings, "problem_review") }
            };
            state.settings = settings;
            try
            {
                SaveSettings();
                foreach (KeyValuePair<string, bool> changed in rebuild.Where(x => x.Value))
                {
                    StudyList list = ActiveFor(changed.Key);
                    if (list == null || list.phase != "quiz") continue;
                    StudyTask before = list.tasks != null && list.taskCursor >= 0
                        && list.taskCursor < list.tasks.Count ? list.tasks[list.taskCursor] : null;
                    RebuildPendingTasks(list);
                    state.undo.RemoveAll(frame => frame.listId == list.id);
                    StudyTask after = list.tasks != null && list.taskCursor >= 0
                        && list.taskCursor < list.tasks.Count ? list.tasks[list.taskCursor] : null;
                    if (!SamePendingTask(before, after))
                    {
                        list.pausedInput = string.Empty;
                        list.pausedRevealStage = 0;
                        list.pausedPreviewReviewIndex = -1;
                        list.pausedQuizReviewIndex = -1;
                    }
                }
                Save();
            }
            catch { state.settings = previous; throw; }
        }

        private static string TaskSettingsSignature(StudySettings settings, string kind)
        {
            if (settings == null) return string.Empty;
            bool example = kind == "new" ? settings.newExample
                : kind == "list_review" ? settings.listExample : settings.problemExample;
            bool dictation = kind == "new" ? settings.newDictation
                : kind == "list_review" ? settings.listDictation : settings.problemDictation;
            bool spelling = kind == "new" ? settings.newSpelling
                : kind == "list_review" ? settings.listSpelling : settings.problemSpelling;
            IEnumerable<string> order = kind == "new" ? settings.newTaskOrder
                : kind == "list_review" ? settings.listTaskOrder : settings.problemTaskOrder;
            string questionOrder = kind == "new" ? settings.newQuestionOrder
                : kind == "list_review" ? settings.listQuestionOrder : settings.problemQuestionOrder;
            return string.Join("|", new[] { example.ToString(), dictation.ToString(), spelling.ToString(),
                string.Join(",", order ?? Enumerable.Empty<string>()), questionOrder ?? string.Empty });
        }

        internal static bool SamePendingTask(StudyTask left, StudyTask right)
        {
            if (left == null || right == null) return left == null && right == null;
            return left.mode == right.mode && left.word != null && right.word != null
                && left.word.Equals(right.word)
                && NormalizeExamplePart(left.examplePrompt) == NormalizeExamplePart(right.examplePrompt)
                && NormalizeExamplePart(left.exampleAnswer) == NormalizeExamplePart(right.exampleAnswer);
        }
        public IList<StudyList> Lists { get { return state.lists.AsReadOnly(); } }
        public StudyList Active { get { return state.lists.FirstOrDefault(x => x.id == state.activeListId
            && x.status == "active"); } }
        public StudyList ActiveFor(string kind) { return state.lists.FirstOrDefault(x => x.kind == kind
            && x.status == "active"); }
        public bool HasAnyActive { get { return state.lists.Any(x => x.status == "active"); } }
        internal WordEntry MasteryToUndo { get { return UndoIsMastery ? state.undo.Last().word : null; } }

        internal bool UndoIsMastery
        {
            get
            {
                var top = state.undo.LastOrDefault();
                return top != null && (top.mode ?? "").StartsWith("master:", StringComparison.Ordinal);
            }
        }

        public int UndoCount
        {
            get
            {
                StudyUndo top = state.undo.LastOrDefault();
                if (top == null || top.mode == "legacy" || top.learningAfter == null || string.IsNullOrEmpty(top.listId)
                    || (Active != null && Active.id != top.listId)) return 0;
                return state.undo.AsEnumerable().Reverse().TakeWhile(x => x.listId == top.listId
                    && x.mode != "legacy" && x.learningAfter != null).Count();
            }
        }

        internal bool Interrupted { get { return ProgressFiles.IsInterrupted(root); } }

        public void SaveTogether(Action change) { ProgressFiles.Run(root, change); }

        private T Change<T>(Func<T> change)
        {
            T result = default(T);
            SaveTogether(delegate { result = change(); });
            return result;
        }
        public static DateTime StudyDay(DateTime when)
        {
            when = LocalClock.At(when);
            if (when.Date == DateTime.MinValue) return DateTime.MinValue;
            return when.TimeOfDay < new TimeSpan(4, 1, 0) ? when.Date.AddDays(-1) : when.Date;
        }
        public static string StudyDayKey(DateTime when)
        {
            return StudyDay(when).ToString("yyyy-MM-dd");
        }

        public bool IsCrossDay(StudyList list, DateTime now)
        {
            if (list == null || list.status != "active") return false;
            string activeDate = string.IsNullOrWhiteSpace(list.lastActiveStudyDate)
                ? list.studyDate : list.lastActiveStudyDate;
            return string.CompareOrdinal(activeDate, StudyDayKey(now)) < 0;
        }

        public void ContinueCrossDay(string kind, DateTime now)
        {
            StudyList list = ActiveFor(kind);
            if (list == null) return;
            list.lastActiveStudyDate = StudyDayKey(now);
            list.paused = true;
            Save();
        }

        public void SaveSettings()
        {
            NormalizeSettings(state.settings);
            if (state.settings.newCount < 0 || state.settings.listCount < 0 || state.settings.problemCount < 0
                || state.settings.undoLimit < 0 || state.settings.undoLimit > 5
                || state.settings.autoBackupMinutes < 1 || state.settings.autoBackupKeep < 1
                || state.settings.exampleCorrectTarget < 0 || state.settings.dictationCorrectTarget < 0
                || state.settings.spellingCorrectTarget < 0)
                throw new ArgumentOutOfRangeException("settings", "学习设置包含超出范围的值。");
            if (state.settings.reviewDays == null || state.settings.reviewDays.Length == 0
                || state.settings.reviewDays.Any(x => x < 0))
                throw new ArgumentOutOfRangeException("settings", "复习间隔天数无效。");
            if ((!state.settings.newExample && !state.settings.newDictation && !state.settings.newSpelling)
                || (!state.settings.listExample && !state.settings.listDictation && !state.settings.listSpelling)
                || (!state.settings.problemExample && !state.settings.problemDictation && !state.settings.problemSpelling)
                || (!state.settings.freeExample && !state.settings.freeDictation && !state.settings.freeSpelling)
                || (!state.settings.problemFreeExample && !state.settings.problemFreeDictation
                    && !state.settings.problemFreeSpelling))
                throw new ArgumentException("所有学习部分各至少启用一种题型。");
            if (state.settings.defaultBookCounts == null) state.settings.defaultBookCounts = new Dictionary<string, int>();
            if (state.settings.exampleHintKey == 0 || StudySettings.UsesAnswerCharacter(state.settings.exampleHintKey))
                state.settings.exampleHintKey = (int)System.Windows.Forms.Keys.Enter;
            if (state.settings.previousPageKey == 0)
                state.settings.previousPageKey = (int)(System.Windows.Forms.Keys.Shift
                    | System.Windows.Forms.Keys.Q);
            if (state.settings.nextPageKey == 0)
                state.settings.nextPageKey = (int)(System.Windows.Forms.Keys.Shift
                    | System.Windows.Forms.Keys.E);
            if (state.undo.Count > state.settings.undoLimit)
                state.undo.RemoveRange(0, state.undo.Count - state.settings.undoLimit);
            Save();
        }

        private static void NormalizeSettings(StudySettings settings)
        {
            if (settings == null) return;
            if (string.IsNullOrWhiteSpace(settings.uiPalette)) settings.uiPalette = "mono";
            if (settings.dailyWordGoal < 1 || settings.dailyWordGoal > 9999) settings.dailyWordGoal = 20;
            if (settings.favoriteKey == 0) settings.favoriteKey = (int)(System.Windows.Forms.Keys.Control
                | System.Windows.Forms.Keys.L);
            if (settings.freeSource != "favorites") settings.freeSource = "units";
            if (settings.freeUnits != null && settings.freeUnits.Count > 0)
                settings.freeUnitsConfigured = true;
            settings.newTaskOrder = NormalizeTaskOrder(settings.newTaskOrder);
            settings.listTaskOrder = NormalizeTaskOrder(settings.listTaskOrder);
            settings.problemTaskOrder = NormalizeTaskOrder(settings.problemTaskOrder);
            settings.freeTaskOrder = NormalizeTaskOrder(settings.freeTaskOrder);
            settings.problemFreeTaskOrder = NormalizeTaskOrder(settings.problemFreeTaskOrder);
            settings.newQuestionOrder = NormalizeQuestionOrder(settings.newQuestionOrder);
            settings.listQuestionOrder = NormalizeQuestionOrder(settings.listQuestionOrder);
            settings.problemQuestionOrder = NormalizeQuestionOrder(settings.problemQuestionOrder);
            settings.freeQuestionOrder = NormalizeQuestionOrder(settings.freeQuestionOrder);
            settings.freeBook = settings.freeBook ?? string.Empty;
            settings.freeUnits = (settings.freeUnits ?? new List<string>())
                .Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().ToList();
            if (settings.freeContentMode != "words_only"
                && settings.freeContentMode != "phrases_only")
                settings.freeContentMode = "all";
            if (settings.timerPrecision != "millisecond") settings.timerPrecision = "minute";
        }

        internal static List<string> NormalizeTaskOrder(IEnumerable<string> order)
        {
            List<string> result = (order ?? Enumerable.Empty<string>())
                .Where(x => x == "example" || x == "dictation" || x == "spelling")
                .Distinct().ToList();
            foreach (string mode in new[] { "example", "dictation", "spelling" })
                if (!result.Contains(mode)) result.Add(mode);
            return result;
        }

        private static string NormalizeQuestionOrder(string order)
        {
            return order == "unit_random" || order == "book_random" ? order : "sequential";
        }

        public List<StudyWord> AllWords()
        {
            // Preserve book / unit order and per-book identity without repeatedly
            // scanning every previous word as a large imported dictionary grows.
            var result = new List<StudyWord>();
            var stored = new Dictionary<string,StudyWord>(StringComparer.Ordinal);
            foreach (StudyWord entry in state.words)
            {
                if (entry == null || entry.word == null || string.IsNullOrEmpty(entry.book)) continue;
                string key = entry.book + "\u001f" + DataLoader.WordKey(entry.word);
                if (!stored.ContainsKey(key)) stored.Add(key, entry);
            }
            foreach (string book in loader.GetAvailableBooks())
            {
                var seen = new Dictionary<string,StudyWord>(StringComparer.Ordinal);
                foreach (string unit in loader.GetUnitsForBook(book))
                    foreach (WordEntry word in loader.LoadWordList(book, new[] { unit }))
                    {
                        string key = book + "\u001f" + DataLoader.WordKey(word);
                        StudyWord entry;
                        if (seen.TryGetValue(key, out entry))
                        {
                            entry.word = DataLoader.MergeWordEntry(new[] { entry.word, word });
                            continue;
                        }
                        StudyWord saved;
                        stored.TryGetValue(key, out saved);
                        // A pool query must not mutate persisted words or accumulate
                        // duplicate translations on each refresh of the home page.
                        entry = new StudyWord {
                            word = saved == null ? word : DataLoader.MergeWordEntry(new[] { saved.word, word }),
                            book = book, unit = unit,
                            firstExtractedAt = saved == null ? DateTime.MinValue : saved.firstExtractedAt,
                            priorityAt = saved == null ? DateTime.MinValue : saved.priorityAt,
                            acceptedAnswers = saved == null || saved.acceptedAnswers == null
                                ? new List<string>() : new List<string>(saved.acceptedAnswers)
                        };
                        seen.Add(key, entry);
                        result.Add(entry);
                    }
            }
            return result;
        }

        public void RenameBookReferences(string oldName, string newName)
        {
            foreach (StudyWord word in state.words.Where(x => string.Equals(x.book, oldName,
                StringComparison.OrdinalIgnoreCase))) word.book = newName;
            foreach (StudyList list in state.lists.Concat(state.undo.Select(x => x.listBefore)
                .Where(x => x != null)))
                foreach (StudyItem item in list.items.Where(x => string.Equals(x.sourceBook,
                    oldName, StringComparison.OrdinalIgnoreCase))) item.sourceBook = newName;
            if (string.Equals(state.settings.examBook, oldName, StringComparison.OrdinalIgnoreCase))
                state.settings.examBook = newName;
            FreeBookRange.Rename(state.settings, oldName, newName);
            if (state.settings.defaultBookCounts != null)
            {
                KeyValuePair<string, int> prior = state.settings.defaultBookCounts.FirstOrDefault(x =>
                    string.Equals(x.Key, oldName, StringComparison.OrdinalIgnoreCase));
                if (!string.IsNullOrEmpty(prior.Key))
                {
                    state.settings.defaultBookCounts.Remove(prior.Key);
                    state.settings.defaultBookCounts[newName] = prior.Value;
                }
            }
            Save();
        }

        public Dictionary<string, int> AvailableCounts()
        {
            return AllWords().Where(x => x.firstExtractedAt == DateTime.MinValue
                    && notebooks.GetNotebook(x.word) != Notebooks.Mastered)
                .GroupBy(x => x.book).ToDictionary(x => x.Key, x => x.Count());
        }

        public StudyWord FindWord(WordEntry word)
        {
            if (word == null) return null;
            StudyWord exact = state.words.FirstOrDefault(x => x.word != null && x.word.Equals(word));
            if (exact != null) return exact;
            string key = DataLoader.WordKey(word);
            return state.words.FirstOrDefault(x => x.word != null && DataLoader.WordKey(x.word) == key);
        }

        private StudyWord EnsureWord(StudyWord source)
        {
            string key = DataLoader.WordKey(source.word);
            StudyWord known = state.words.FirstOrDefault(x => x.word != null
                && string.Equals(x.book, source.book, StringComparison.OrdinalIgnoreCase)
                && DataLoader.WordKey(x.word) == key);
            if (known != null) return known;
            // Adding an accepted spelling before the first draw creates a
            // bookless record. Bind it once, then keep each book independent.
            known = state.words.FirstOrDefault(x => x.word != null && string.IsNullOrEmpty(x.book)
                && DataLoader.WordKey(x.word) == key);
            if (known != null)
            {
                known.book = source.book;
                known.unit = source.unit;
                known.word = DataLoader.MergeWordEntry(new[] { known.word, source.word });
                return known;
            }
            StudyWord shared = FindWord(source.word);
            known = new StudyWord
            {
                word = source.word, book = source.book, unit = source.unit,
                acceptedAnswers = shared == null || shared.acceptedAnswers == null
                    ? new List<string>() : new List<string>(shared.acceptedAnswers)
            };
            state.words.Add(known);
            return known;
        }

        public void SetAcceptedAnswers(WordEntry word, IEnumerable<string> answers)
        {
            StudyWord record = FindWord(word) ?? EnsureWord(new StudyWord { word = word });
            record.acceptedAnswers = answers.Select(NormalizeAnswer).Where(x => x.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            Save();
        }

        public static string NormalizeAnswer(string value)
        {
            return System.Text.RegularExpressions.Regex.Replace(
                DataLoader.Sanitize(value), @"\s+", " ").ToLowerInvariant();
        }

        public List<string> AcceptedAnswers(WordEntry word)
        {
            string original = DataLoader.Sanitize(word == null ? string.Empty : word.english);
            bool phrase = PhraseAnswers.IsPhrase(original);
            bool expand = phrase ? !state.settings.strictPhrases : state.settings.fuzzyAnswers;
            List<string> answers = expand ? PhraseAnswers.Expand(original)
                : new List<string> { NormalizeAnswer(original) };
            if (state.settings.fuzzyAnswers)
            {
                StudyWord record = FindWord(word);
                if (record != null && record.acceptedAnswers != null)
                    answers.AddRange(record.acceptedAnswers.Select(NormalizeAnswer));
            }
            return answers.Where(x => x.Length > 0).Distinct().ToList();
        }

        public bool IsCorrect(WordEntry word, string input)
        {
            if (word == null || string.IsNullOrWhiteSpace(input)) return false;
            List<string> answers = AcceptedAnswers(word);
            if (answers.Contains(NormalizeAnswer(input))) return true;
            return !state.settings.strictPhrases && PhraseAnswers.IsPhrase(word.english)
                && PhraseAnswers.Matches(input, answers);
        }

        public bool IsCorrect(WordEntry word, string input, string mode,
            IEnumerable<string> expectedAnswers)
        {
            if (!string.Equals(mode, "example", StringComparison.OrdinalIgnoreCase))
                return IsCorrect(word, input);
            List<string> answers = (expectedAnswers ?? Enumerable.Empty<string>())
                .Select(NormalizeAnswer).Where(x => x.Length > 0).ToList();
            // A dictionary alias cannot replace an inflected form or an
            // incomplete phrase selected by the sentence.
            if (state.settings.fuzzyAnswers && word != null
                && answers.Contains(NormalizeAnswer(word.english)))
            {
                StudyWord record = FindWord(word);
                if (record != null && record.acceptedAnswers != null)
                    answers.AddRange(record.acceptedAnswers.Select(NormalizeAnswer));
            }
            if (string.IsNullOrWhiteSpace(input)) return false;
            if (answers.Contains(NormalizeAnswer(input))) return true;
            if (state.settings.strictPhrases) return false;
            string typed = PhraseAnswers.Typography(input);
            return typed.Length > 0 && answers.Any(x => PhraseAnswers.IsPhrase(x)
                && PhraseAnswers.Typography(x) == typed);
        }

        public StudyList ExtractNew(Dictionary<string, int> quotas, DateTime now)
        {
            SettleCrossDay(now);
            if (ActiveFor("new") != null)
                throw new InvalidOperationException("存在未完成列表，请先继续完成。");
            if (quotas == null || quotas.Count == 0 || quotas.Any(x => x.Value < 0))
                throw new ArgumentException("请选择至少一本词书及抽取数量。", "quotas");
            List<StudyWord> pool = AllWords();
            List<StudyWord> selected = new List<StudyWord>();
            foreach (KeyValuePair<string, int> quota in quotas)
            {
                List<StudyWord> available = pool.Where(x => x.book == quota.Key
                    && x.firstExtractedAt == DateTime.MinValue
                    && notebooks.GetNotebook(x.word) != Notebooks.Mastered
                    && !selected.Any(y => DataLoader.WordKey(y.word) == DataLoader.WordKey(x.word))).ToList();
                List<StudyWord> priority = state.priorityWords.Select(word => available.FirstOrDefault(x =>
                        DataLoader.WordKey(x.word) == DataLoader.WordKey(word)))
                    .Where(x => x != null).ToList();
                List<StudyWord> ordinary = available.Where(x => !priority.Any(y =>
                    DataLoader.WordKey(y.word) == DataLoader.WordKey(x.word))).ToList();
                if (state.settings.randomExtraction) Shuffle(ordinary);
                selected.AddRange(state.settings.carryOverCountsInNewCount
                    ? priority.Concat(ordinary).Take(quota.Value)
                    : priority.Concat(ordinary.Take(quota.Value)));
            }
            if (selected.Count == 0) throw new InvalidOperationException("所选范围内没有待抽取单词。");
            StudyList list = NewList("new", now, selected.Select(x => x.word).ToList());
            list.phase = "preview";
            foreach (StudyItem item in list.items)
            {
                StudyWord record = EnsureWord(selected.First(x =>
                    DataLoader.WordKey(x.word) == DataLoader.WordKey(item.word)));
                item.sourceBook = record.book;
                item.sourceUnit = record.unit;
                item.carriedOver = state.priorityWords.Any(x =>
                    DataLoader.WordKey(x) == DataLoader.WordKey(item.word));
                record.firstExtractedAt = now;
                record.priorityAt = DateTime.MinValue;
                state.priorityWords.RemoveAll(x => DataLoader.WordKey(x) == DataLoader.WordKey(item.word));
            }
            state.activeListId = list.id;
            Save();
            return list;
        }

        public StudyList StartListReview(DateTime now)
        {
            SettleCrossDay(now);
            RequireNoActive("list_review");
            string date = StudyDayKey(now);
            List<WordEntry> already = state.lists.Where(x => x.kind == "list_review"
                && x.studyDate == date).SelectMany(x => x.items.Where(y => !y.released)
                    .Select(y => y.word)).ToList();
            List<StudyList> sources = state.lists.Where(x => x.kind == "new"
                && string.CompareOrdinal(x.studyDate, date) < 0
                && x.status != "active"
                && x.items.Any(y => !y.released && !y.mastered
                    && notebooks.GetNotebook(y.word) != Notebooks.Mastered
                    && !already.Any(done => done.Equals(y.word))))
                .OrderByDescending(x => x.createdAt).Take(state.settings.listCount)
                .OrderBy(x => x.createdAt).ToList();
            if (sources.Count == 0) throw new InvalidOperationException("没有新的历史提取列表可复习。");
            List<WordEntry> words = sources.SelectMany(x => x.items.Where(y => !y.released && !y.mastered)
                .Select(y => y.word)).Where(x => notebooks.GetNotebook(x) != Notebooks.Mastered
                    && !already.Any(done => done.Equals(x))).ToList();
            StudyList list = NewList("list_review", now, words);
            list.sourceListIds = sources.Select(x => x.id).ToList();
            PrepareTasks(list);
            state.activeListId = list.id;
            Save();
            return list;
        }

        public IList<StudyList> ReviewableLists()
        {
            return state.lists.Where(x => x != null && x.status != "active"
                    && (x.kind == "new" || x.kind == "list_review")
                    && x.items != null && x.items.Any(y => y != null && !y.released))
                .OrderByDescending(x => x.createdAt).ToList().AsReadOnly();
        }

        public StudyList StartSelectedListReview(IEnumerable<string> selectedIds, DateTime now)
        {
            RequireNoActive("list_review");
            List<string> ids = (selectedIds ?? Enumerable.Empty<string>())
                .Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().ToList();
            if (ids.Count == 0) throw new ArgumentException("请至少选择一份历史列表。", "selectedIds");

            List<StudyList> selected = new List<StudyList>();
            foreach (string id in ids)
            {
                StudyList source = state.lists.FirstOrDefault(x => x.id == id
                    && x.status != "active" && (x.kind == "new" || x.kind == "list_review"));
                if (source == null) throw new InvalidOperationException("所选历史列表不存在或仍在进行：" + id);
                selected.Add(source);
            }

            List<WordEntry> words = new List<WordEntry>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (StudyList source in selected)
            {
                foreach (StudyItem item in source.items.Where(x => x != null && x.word != null
                    && !x.released && !x.mastered
                    && notebooks.GetNotebook(x.word) != Notebooks.Mastered))
                {
                    if (seen.Add(DataLoader.WordKey(item.word))) words.Add(item.word);
                }
            }
            if (words.Count == 0) throw new InvalidOperationException("所选列表没有可复习的单词。");

            StudyList list = NewList("list_review", now, words);
            list.sourceListIds = selected.Select(x => x.id).ToList();
            PrepareTasks(list);
            state.activeListId = list.id;
            Save();
            return list;
        }

        public StudyList StartProblemReview(DateTime now)
        {
            return Change(delegate { return StartProblemReviewCore(now); });
        }

        private StudyList StartProblemReviewCore(DateTime now)
        {
            SettleCrossDay(now);
            RequireNoActive("problem_review");
            string date = StudyDayKey(now);
            List<WordEntry> already = state.lists.Where(x => x.kind == "problem_review" && x.studyDate == date)
                .SelectMany(x => x.items.Select(y => y.word)).ToList();
            List<WordEntry> overlap = state.settings.allowOverlap ? new List<WordEntry>() :
                state.lists.Where(x => x.kind == "list_review" && x.studyDate == date)
                .SelectMany(x => x.items.Select(y => y.word)).ToList();
            List<WordEntry> eligible = notebooks.Records.Where(x =>
                    x.notebook == Notebooks.Wrong || x.notebook == Notebooks.ErrorProne)
                .Where(x => !already.Any(y => y.Equals(x.word)) && !overlap.Any(y => y.Equals(x.word)))
                .Where(x => !state.settings.reviewDueOnly || DueDate(x) <= now)
                .Select(x => x.word).ToList();
            List<WordEntry> candidates = notebooks.SelectFairProblemWords(eligible,
                state.settings.problemCount, now);
            if (candidates.Count == 0) throw new InvalidOperationException("没有新的错题或易错词可复习。");
            StudyList list = NewList("problem_review", now, candidates);
            PrepareTasks(list);
            state.activeListId = list.id;
            Save();
            return list;
        }

        private DateTime DueDate(NotebookRecord record)
        {
            if (record.lastAnsweredAt == DateTime.MinValue) return DateTime.MinValue;
            int[] days = state.settings.reviewDays ?? new[] { 1 };
            int count = record.notebook == Notebooks.Wrong ? record.spellingCorrectCount : days.Length - 1;
            return record.lastAnsweredAt.Date.AddDays(days[Math.Min(Math.Max(count, 0), days.Length - 1)]);
        }

        private StudyList NewList(string kind, DateTime now, List<WordEntry> words)
        {
            words = DataLoader.MergeWordEntries(words);
            string baseId = now.ToString("yyyyMMdd_HHmmss");
            string id = baseId;
            int suffix = 2;
            while (state.lists.Any(x => x.id == id)) id = baseId + "_" + suffix++;
            StudyList list = new StudyList
            {
                id = id, kind = kind, createdAt = now, studyDate = StudyDayKey(now),
                lastActiveStudyDate = StudyDayKey(now),
                status = "active", phase = "quiz", sourceListIds = new List<string>(),
                items = words.Select(x =>
                {
                    StudyWord source = FindWord(x);
                    return new StudyItem { word = x,
                        sourceBook = source == null ? string.Empty : source.book,
                        sourceUnit = source == null ? string.Empty : source.unit };
                }).ToList(),
                tasks = new List<StudyTask>(), retries = new List<StudyTask>(), history = new List<StudyTask>(),
                questionOrderSeed = StableHash(id), pausedPreviewReviewIndex = -1,
                pausedQuizReviewIndex = -1
            };
            // Undo cannot reach into an earlier list while this one is selected.
            state.undo.Clear();
            state.lists.Add(list);
            return list;
        }

        private void RequireNoActive(string kind)
        {
            if (ActiveFor(kind) != null)
                throw new InvalidOperationException("存在未完成列表，请先继续完成。");
        }

        public StudyList Resume(string kind)
        {
            SettleCrossDay(DateTime.Now);
            StudyList list = ActiveFor(kind);
            if (list == null) return null;
            state.activeListId = list.id;
            // Undo is scoped to the selected module, including snapshots from 1.x.
            state.undo.RemoveAll(x => x.listId != list.id);
            if (list.phase == "quiz" && !list.paused) RebuildPendingTasks(list);
            // Only the selected list, active id and undo stack can change here.
            SaveList(list);
            return Active;
        }

        public StudyItem CurrentPreview()
        {
            StudyList list = Active;
            if (list == null || list.phase != "preview") return null;
            while (list.previewCursor < list.items.Count &&
                (list.items[list.previewCursor].mastered || list.items[list.previewCursor].released))
                list.previewCursor++;
            return list.previewCursor < list.items.Count ? list.items[list.previewCursor] : null;
        }

        public void AdvancePreview()
        {
            SettleCrossDay(DateTime.Now);
            StudyList list = Active;
            if (list == null || list.phase != "preview") return;
            if (CurrentPreview() == null) { PrepareTasks(list); SaveList(list); return; }
            if (list.items[list.previewCursor].carriedOver && !state.settings.carryOverPreview)
            { list.previewStage = 0; list.previewCursor++; }
            else if (list.previewStage < 2) list.previewStage++;
            else { list.previewStage = 0; list.previewCursor++; }
            if (CurrentPreview() == null) PrepareTasks(list);
            SaveList(list);
        }

        private void PrepareTasks(StudyList list)
        {
            list.phase = "quiz";
            RebuildPendingTasks(list);
        }

        private void RebuildPendingTasks(StudyList list)
        {
            liveRows.Clear();
            list.tasks.Clear();
            list.retries.Clear();
            list.taskCursor = 0;
            bool example = ModeEnabled(list.kind, "example");
            bool dictation = ModeEnabled(list.kind, "dictation");
            bool spelling = ModeEnabled(list.kind, "spelling");
            var priorByWord = (list.history ?? new List<StudyTask>()).Where(x => x != null && x.word != null)
                .ToLookup(x => x.word);
            foreach (StudyItem item in OrderedItems(list))
            {
                if (item.mastered || item.released || notebooks.GetNotebook(item.word) == Notebooks.Mastered) continue;
                IEnumerable<StudyTask> itemHistory = priorByWord[item.word];
                List<ExampleQuestion> questions = ExampleCloze.Questions(item.word);
                bool needSpelling = spelling || ExampleCloze.NeedsSpelling(example, dictation, spelling, questions.Count);
                bool exampleDone = questions.Count == 0 || ExamplesComplete(item.word, itemHistory);
                bool dictationDone = itemHistory.Any(x => x.mode == "dictation"
                    && (x.correct || x.mastered));
                bool spellingDone = itemHistory.Any(x => x.mode == "spelling"
                    && (x.correct || x.mastered));
                item.exampleComplete = !example || exampleDone;
                item.dictationComplete = !dictation || dictationDone;
                item.spellingComplete = !needSpelling || spellingDone;
                foreach (string mode in TaskOrder(list.kind))
                {
                    if (mode == "example" && example && !exampleDone)
                    {
                        foreach (ExampleQuestion question in questions)
                        {
                            List<StudyTask> attempts = itemHistory.Where(x => x.mode == "example"
                                && SameExample(x, question)).ToList();
                            if (attempts.Any(x => x.correct || x.skipped || x.mastered)) continue;
                            list.tasks.Add(CreateExampleTask(item.word, question,
                                attempts.Any(x => !x.correct && !x.skipped), attempts.Count));
                        }
                    }
                    else if (mode == "dictation" && dictation && !dictationDone)
                    {
                        List<StudyTask> attempts = itemHistory.Where(x => x.mode == "dictation").ToList();
                        list.tasks.Add(CreateTask(item.word, "dictation",
                            attempts.Any(x => !x.correct), attempts.Count));
                    }
                    else if (mode == "spelling" && needSpelling && !spellingDone)
                    {
                        List<StudyTask> attempts = itemHistory.Where(x => x.mode == "spelling").ToList();
                        list.tasks.Add(CreateTask(item.word, "spelling",
                            attempts.Any(x => !x.correct), attempts.Count));
                    }
                }
            }
            if (list.tasks.Count == 0) Finish(list);
        }

        private bool ModeEnabled(string kind, string mode)
        {
            if (mode == "dictation" && temporarilyDisabledDictation.Contains(kind)) return false;
            if (kind == "new") return mode == "example" ? state.settings.newExample
                : mode == "dictation" ? state.settings.newDictation : state.settings.newSpelling;
            if (kind == "list_review") return mode == "example" ? state.settings.listExample
                : mode == "dictation" ? state.settings.listDictation : state.settings.listSpelling;
            return mode == "example" ? state.settings.problemExample
                : mode == "dictation" ? state.settings.problemDictation : state.settings.problemSpelling;
        }

        public bool DictationEnabled(string kind) { return ModeEnabled(kind, "dictation"); }

        public void TemporarilyDisableDictation(string kind)
        {
            temporarilyDisabledDictation.Add(kind);
            StudyList list = ActiveFor(kind);
            if (list != null && list.phase == "quiz")
            {
                bool wasPaused = list.paused;
                StudyTask before = list.tasks.Skip(list.taskCursor).FirstOrDefault();
                RebuildPendingTasks(list);
                state.undo.RemoveAll(frame => frame.listId == list.id);
                if (!SamePendingTask(before, list.tasks.Skip(list.taskCursor).FirstOrDefault())) ClearTaskDraft(list);
                list.paused = wasPaused && list.status == "active";
                Save();
            }
        }

        private List<string> TaskOrder(string kind)
        {
            return kind == "new" ? state.settings.newTaskOrder : kind == "list_review"
                ? state.settings.listTaskOrder : state.settings.problemTaskOrder;
        }

        private string QuestionOrder(string kind)
        {
            return kind == "new" ? state.settings.newQuestionOrder : kind == "list_review"
                ? state.settings.listQuestionOrder : state.settings.problemQuestionOrder;
        }

        private List<StudyItem> OrderedItems(StudyList list)
        {
            List<StudyItem> items = new List<StudyItem>(list.items ?? new List<StudyItem>());
            string mode = QuestionOrder(list.kind);
            if (mode == "sequential") return items;
            Func<StudyItem, string> key = item =>
            {
                StudyWord source = FindWord(item.word);
                string book = !string.IsNullOrWhiteSpace(item.sourceBook) ? item.sourceBook
                    : source == null ? string.Empty : source.book ?? string.Empty;
                string unit = !string.IsNullOrWhiteSpace(item.sourceUnit) ? item.sourceUnit
                    : source == null ? string.Empty : source.unit ?? string.Empty;
                return mode == "unit_random" ? book + "\u001f" + unit : book;
            };
            List<StudyItem> result = new List<StudyItem>();
            foreach (IGrouping<string, StudyItem> group in items.GroupBy(key))
            {
                List<StudyItem> shuffled = group.ToList();
                ShuffleDeterministic(shuffled, list.questionOrderSeed ^ StableHash(group.Key));
                result.AddRange(shuffled);
            }
            return result;
        }

        public StudyEndResult EndActive(string kind, DateTime now)
        {
            SettleCrossDay(now);
            StudyList list = ActiveFor(kind);
            if (list == null) throw new InvalidOperationException("当前部分没有未完成列表。");
            bool example = ModeEnabled(list.kind, "example");
            bool dictation = ModeEnabled(list.kind, "dictation");
            bool spelling = ModeEnabled(list.kind, "spelling");
            List<StudyItem> kept = new List<StudyItem>();
            List<StudyItem> released = new List<StudyItem>();
            for (int index = 0; index < list.items.Count; index++)
            {
                StudyItem item = list.items[index];
                bool mastered = item.mastered || notebooks.GetNotebook(item.word) == Notebooks.Mastered;
                bool previewed = list.kind != "new" || list.phase != "preview" || index < list.previewCursor;
                List<StudyTask> history = (list.history ?? new List<StudyTask>())
                    .Where(x => x.word.Equals(item.word)).ToList();
                bool missing = example && ExampleCloze.First(item.word) == null;
                bool needSpelling = spelling || ExampleCloze.NeedsSpelling(example, dictation, spelling, missing ? 0 : 1);
                bool exampleDone = !example || missing || ExamplesComplete(item.word, history);
                bool dictationDone = !dictation || history.Any(x => x.mode == "dictation"
                    && (x.correct || x.mastered));
                bool spellingDone = !needSpelling || history.Any(x => x.mode == "spelling"
                    && (x.correct || x.mastered));
                if (mastered || (previewed && exampleDone && dictationDone && spellingDone)) kept.Add(item);
                else released.Add(item);
            }
            if (list.kind == "new")
            {
                foreach (StudyItem item in released)
                {
                    StudyWord word = string.IsNullOrWhiteSpace(item.sourceBook) ? FindWord(item.word) : null;
                    if (word == null) word = EnsureWord(new StudyWord { word = item.word,
                        book = item.sourceBook, unit = item.sourceUnit });
                    word.firstExtractedAt = DateTime.MinValue;
                    word.priorityAt = DateTime.MinValue;
                    state.priorityWords.RemoveAll(x => DataLoader.WordKey(x)
                        == DataLoader.WordKey(item.word));
                }
                list.items = kept;
                // Returning an unfinished word to the pool changes eligibility
                // for the next draw, never the answers already submitted.
            }
            // Historical-list review is a reusable fixed list, while problem
            // review is a disposable selection over persistent notebooks. Both
            // keep their complete item/history snapshot when ended early.
            list.tasks.Clear();
            list.retries.Clear();
            list.taskCursor = 0;
            list.status = "ended";
            list.phase = "done";
            list.paused = false;
            list.pausedInput = string.Empty;
            if (state.activeListId == list.id) state.activeListId = null;
            state.undo.RemoveAll(x => x.listId == list.id);
            Save();
            return new StudyEndResult { kind = kind, kept = kept.Count, released = released.Count };
        }

        private static void ClearTaskDraft(StudyList list)
        {
            list.pausedInput = string.Empty;
            list.pausedRevealStage = 0;
            list.pausedQuizReviewIndex = -1;
        }

        public StudyTask CurrentTask()
        {
            SettleCrossDay(DateTime.Now);
            StudyList list = Active;
            if (list == null || list.phase != "quiz" || list.status != "active") return null;
            while (true)
            {
                while (list.taskCursor < list.tasks.Count)
                {
                    StudyTask task = list.tasks[list.taskCursor];
                    if (notebooks.GetNotebook(task.word) == Notebooks.Mastered)
                    {
                        StudyItem item = list.items.First(x => x.word.Equals(task.word));
                        liveRows.Remove(item);
                        item.mastered = true;
                        ClearTaskDraft(list);
                        list.taskCursor++;
                        continue;
                    }
                    // Older lists can have a placeholder with no cloze. Only convert
                    // the pending question, leaving recorded answers and drafts intact.
                    if (task.mode == "example" && !EnsureExampleTask(task)
                        && ExampleCloze.NeedsSpelling(ModeEnabled(list.kind, "example"),
                            ModeEnabled(list.kind, "dictation"), ModeEnabled(list.kind, "spelling"), 0))
                    {
                        var item = list.items.First(x => x.word.Equals(task.word));
                        liveRows.Remove(item);
                        liveRows.Remove(task);
                        item.exampleComplete = true;
                        item.spellingComplete = false;
                        task.mode = "spelling";
                    }
                    return task;
                }
                if (list.retries.Count == 0)
                {
                    Finish(list);
                    SaveList(list);
                    return null;
                }
                list.tasks = list.retries;
                list.retries = new List<StudyTask>();
                list.taskCursor = 0;
            }
        }

        public string SkipMissingExample()
        {
            StudyTask task = CurrentTask();
            if (task == null || task.mode != "example") return null;
            if (EnsureExampleTask(task)) return null;
            StudyItem item = Active.items.First(x => x.word.Equals(task.word));
            liveRows.Remove(item);
            liveRows.Remove(task);
            item.exampleComplete = true;
            task.skipped = true;
            task.notebookCounted = true;
            task.answeredAt = DateTime.Now;
            Active.history.Add(CopyHistoryTask(task));
            ClearTaskDraft(Active);
            Active.taskCursor++;
            SaveList(Active);
            return "该单词暂时没有例句";
        }

        public AnswerOutcome Submit(string input, DateTime now)
        {
            return Change(delegate { return SubmitCore(input, now); });
        }

        private AnswerOutcome SubmitCore(string input, DateTime now)
        {
            SettleCrossDay(now);
            StudyList list = Active;
            StudyTask task = CurrentTask();
            if (task == null) throw new InvalidOperationException("当前没有题目。");
            StudyUndo undo = RecordUndo(task.word, task.mode);
            bool correct = IsCorrect(task.word, input, task.mode, task.exampleAnswers);
            string expectedAnswer = ExpectedAnswer(task);
            bool eligible = !task.replay && task.attempt == 0;
            string key = DataLoader.WordKey(task.word);
            bool alreadyCounted = eligible && list.history.Any(x => x != null && x.notebookCounted
                && x.mode == task.mode && x.word != null && DataLoader.WordKey(x.word) == key);
            liveRows.Remove(task);
            task.attempt++;
            task.answeredAt = now;
            task.correct = correct;
            task.submittedAnswer = input;

            // A word may have several example sentences. Each sentence must be completed,
            // but notebook/error statistics are still recorded only once per word/type/list.
            bool allExamplesCorrect = task.mode != "example" || !correct
                ? false : ExampleCloze.Questions(task.word).All(question =>
                    SameExample(task, question) || list.history.Any(history =>
                        history.mode == "example" && (history.correct || history.mastered)
                        && SameExample(history, question)));
            bool shouldCount = eligible && !alreadyCounted
                && (!correct || task.mode != "example" || allExamplesCorrect);
            AnswerOutcome result;
            if (shouldCount)
            {
                result = notebooks.RecordStudyAnswer(task.word, correct, task.mode, true,
                    state.settings.exampleCorrectTarget, state.settings.dictationCorrectTarget,
                    state.settings.spellingCorrectTarget, now);
                task.notebookCounted = true;
            }
            else result = new AnswerOutcome { Correct = correct };
            result.CorrectAnswer = expectedAnswer;
            list.history.Add(CopyHistoryTask(task));
            StudyItem item = list.items.First(x => x.word.Equals(task.word));
            liveRows.Remove(item);
            if (item.firstAnsweredAt == DateTime.MinValue) item.firstAnsweredAt = now;
            if (correct)
            {
                if (task.mode == "example") item.exampleComplete = ExamplesComplete(task.word, list.history);
                else if (task.mode == "dictation") item.dictationComplete = true;
                else item.spellingComplete = true;
            }
            else
            {
                StudyTask retry = CreateTask(task.word, task.mode, true, task.attempt);
                retry.examplePrompt = task.examplePrompt;
                retry.exampleAnswer = task.exampleAnswer;
                retry.exampleAnswers = task.exampleAnswers == null ? null : new List<string>(task.exampleAnswers);
                list.retries.Add(retry);
            }
            if (list.kind == "problem_review")
            {
                bool completed = item.exampleComplete && item.dictationComplete
                    && item.spellingComplete;
                notebooks.RecordProblemReviewActivity(task.word, correct, completed, now);
            }
            if (undo != null) undo.learningAfter = notebooks.LearningStamp(task.word);
            ClearTaskDraft(list);
            list.taskCursor++;
            CurrentTask();
            SaveList(list);
            return result;
        }

        public WordEntry MasterCurrent(DateTime now)
        {
            return Change(delegate { return MasterCurrentCore(now); });
        }

        private WordEntry MasterCurrentCore(DateTime now)
        {
            SettleCrossDay(now);
            StudyList list = Active;
            if (list == null) return null;
            StudyTask question = list.phase == "quiz" ? CurrentTask() : null;
            WordEntry word = list.phase == "preview" ? (CurrentPreview() == null ? null : CurrentPreview().word)
                : (question == null ? null : question.word);
            if (word == null) return null;
            StudyUndo undo = RecordUndo(word, "master:" + (question == null ? "preview" : question.mode));
            notebooks.Master(word);
            if (undo != null) undo.learningAfter = notebooks.LearningStamp(word);
            foreach (StudyList other in state.lists) SetMastered(other, word, true);
            if (list.phase == "preview")
            {
                list.previewStage = 0;
                list.previewCursor++;
                if (CurrentPreview() == null) PrepareTasks(list);
            }
            else
            {
                liveRows.Remove(question);
                question.mastered = true;
                question.answeredAt = now;
                list.history.Add(CopyHistoryTask(question));
                list.retries.RemoveAll(x => x.word.Equals(word));
                ClearTaskDraft(list);
                list.taskCursor++;
                CurrentTask();
            }
            SaveMastery(list);
            return word;
        }

        // A mastery can affect the same word in multiple lists. Invalidate each
        // matching row and list, retaining cached JSON only for untouched data.
        private void SetMastered(StudyList list, WordEntry word, bool value)
        {
            foreach (StudyItem item in list.items)
            {
                if (!item.word.Equals(word)) continue;
                item.mastered = value;
                liveRows.Remove(item);
                changedLists.Add(list);
            }
        }

        public string ExpectedAnswer(StudyTask task)
        {
            if (task == null) return string.Empty;
            if (task.mode == "example" && EnsureExampleTask(task)) return task.exampleAnswer;
            return GameEngine.CleanEnglish(task.word);
        }

        public List<string> AcceptedAnswersForTask(StudyTask task)
        {
            if (task == null) return new List<string>();
            if (task.mode == "example")
            {
                EnsureExampleTask(task);
                List<string> values = task.exampleAnswers == null
                    ? new List<string>() : new List<string>(task.exampleAnswers);
                if (!string.IsNullOrWhiteSpace(task.exampleAnswer)) values.Insert(0, task.exampleAnswer);
                return values.Where(x => !string.IsNullOrWhiteSpace(x))
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            }
            return AcceptedAnswers(task.word);
        }

        public void SaveSessionState(string listId, string input, int revealStage,
            int previewReviewIndex, int quizReviewIndex, bool paused)
        {
            StudyList list = state.lists.FirstOrDefault(x => x.id == listId && x.status == "active");
            if (list == null) return;
            list.pausedInput = input ?? string.Empty;
            list.pausedRevealStage = Math.Max(0, revealStage);
            list.pausedPreviewReviewIndex = previewReviewIndex;
            list.pausedQuizReviewIndex = quizReviewIndex;
            list.paused = paused;
            SaveList(list);
        }

        public void AddActiveMilliseconds(string listId, long milliseconds)
        {
            if (milliseconds <= 0) return;
            StudyList list = state.lists.FirstOrDefault(x => x.id == listId);
            if (list == null) return;
            list.activeMilliseconds = Math.Max(0, list.activeMilliseconds + milliseconds);
            SaveList(list);
        }

        public void ClearPause(string listId)
        {
            StudyList list = state.lists.FirstOrDefault(x => x.id == listId && x.status == "active");
            if (list == null) return;
            list.paused = false;
            SaveList(list);
        }

        private StudyTask CreateTask(WordEntry word, string mode, bool replay = false, int attempt = 0)
        {
            StudyTask task = new StudyTask
            {
                word = word, mode = mode, replay = replay, attempt = attempt,
                exampleAnswers = new List<string>()
            };
            EnsureExampleTask(task);
            return task;
        }

        private StudyTask CreateExampleTask(WordEntry word, ExampleQuestion question,
            bool replay = false, int attempt = 0)
        {
            return new StudyTask
            {
                word = word,
                mode = "example",
                replay = replay,
                attempt = attempt,
                examplePrompt = question == null ? null : question.prompt,
                exampleAnswer = question == null ? null : question.answer,
                exampleAnswers = question == null
                    ? new List<string>() : new List<string>(question.answers)
            };
        }

        private static bool SameExample(StudyTask task, ExampleQuestion question)
        {
            if (task == null || question == null) return false;
            return NormalizeExamplePart(task.examplePrompt) == NormalizeExamplePart(question.prompt)
                && NormalizeExamplePart(task.exampleAnswer) == NormalizeExamplePart(question.answer);
        }

        private static string NormalizeExamplePart(string value)
        {
            return DataLoader.Sanitize(value ?? string.Empty).ToLowerInvariant();
        }

        private static bool ExamplesComplete(WordEntry word, IEnumerable<StudyTask> history)
        {
            List<StudyTask> attempts = (history ?? Enumerable.Empty<StudyTask>())
                .Where(x => x != null && x.mode == "example").ToList();
            List<ExampleQuestion> questions = ExampleCloze.Questions(word);
            if (questions.Count == 0)
                return attempts.Any(x => x.correct || x.skipped || x.mastered);
            return questions.All(question => attempts.Any(task =>
                (task.correct || task.skipped || task.mastered) && SameExample(task, question)));
        }

        public StudyProgress Progress(StudyList list)
        {
            StudyProgress progress = new StudyProgress();
            if (list == null || list.items == null) return progress;
            bool example = ModeEnabled(list.kind, "example");
            bool dictation = ModeEnabled(list.kind, "dictation");
            bool spelling = ModeEnabled(list.kind, "spelling");
            var history = (list.history ?? new List<StudyTask>()).Where(x => x != null && x.word != null)
                .ToLookup(x => DataLoader.WordKey(x.word));
            for (int index = 0; index < list.items.Count; index++)
            {
                StudyItem item = list.items[index];
                if (item == null || item.word == null || item.released) continue;
                bool mastered = item.mastered
                    || notebooks.GetNotebook(item.word) == Notebooks.Mastered;
                if (list.kind == "new")
                {
                    progress.total++;
                    if (mastered || index < list.previewCursor) progress.completed++;
                }
                if (mastered) continue;
                var wordHistory = history[DataLoader.WordKey(item.word)];
                bool needSpelling = spelling;
                if (example)
                {
                    List<ExampleQuestion> questions = ExampleCloze.Questions(item.word);
                    needSpelling |= ExampleCloze.NeedsSpelling(example, dictation, spelling, questions.Count);
                    progress.total += questions.Count;
                    foreach (ExampleQuestion question in questions)
                        if (wordHistory.Any(task => task.mode == "example" && task.correct
                            && SameExample(task, question))) progress.completed++;
                }
                if (dictation)
                {
                    progress.total++;
                    if (wordHistory.Any(task => task.mode == "dictation" && task.correct))
                        progress.completed++;
                }
                if (needSpelling)
                {
                    progress.total++;
                    if (wordHistory.Any(task => task.mode == "spelling" && task.correct))
                        progress.completed++;
                }
            }
            if (progress.completed > progress.total) progress.completed = progress.total;
            return progress;
        }

        private bool EnsureExampleTask(StudyTask task)
        {
            if (task == null || task.mode != "example") return false;
            if (!string.IsNullOrWhiteSpace(task.exampleAnswer)
                && !string.IsNullOrWhiteSpace(task.examplePrompt))
            {
                if (task.exampleAnswers == null || task.exampleAnswers.Count == 0)
                {
                    liveRows.Remove(task);
                    task.exampleAnswers = new List<string> { task.exampleAnswer };
                }
                return true;
            }
            ExampleQuestion question = ExampleCloze.First(task.word);
            if (question == null) return false;
            liveRows.Remove(task);
            task.examplePrompt = question.prompt;
            task.exampleAnswer = question.answer;
            task.exampleAnswers = new List<string>(question.answers);
            return true;
        }

        private static StudyTask CopyHistoryTask(StudyTask task)
        {
            return new StudyTask { word = task.word, mode = task.mode, replay = task.replay,
                examplePrompt = task.examplePrompt, exampleAnswer = task.exampleAnswer,
                exampleAnswers = task.exampleAnswers == null ? null : new List<string>(task.exampleAnswers),
                attempt = task.attempt, answeredAt = task.answeredAt, correct = task.correct,
                submittedAnswer = task.submittedAnswer, skipped = task.skipped, mastered = task.mastered,
                notebookCounted = task.notebookCounted };
        }

        private StudyUndo RecordUndo(WordEntry word, string mode)
        {
            if (state.settings.undoLimit <= 0) return null;
            var frame = new StudyUndo
            {
                frozenList = EncodeLiveList(Active),
                recordBefore = notebooks.CopyRecord(word),
                recentBefore = new List<WordEntry>(notebooks.RecentWords),
                word = word, mode = mode, listId = state.activeListId
            };
            if (mode.StartsWith("master:", StringComparison.Ordinal))
            {
                frame.masteredBefore = new Dictionary<string, bool>();
                foreach (StudyList other in state.lists.Where(x => x.id != frame.listId))
                {
                    StudyItem item = other.items.FirstOrDefault(x => x.word.Equals(word));
                    if (item != null) frame.masteredBefore.Add(other.id, item.mastered);
                }
            }
            state.undo.Add(frame);
            if (state.undo.Count > state.settings.undoLimit) state.undo.RemoveAt(0);
            return state.undo.Last();
        }

        private void RestoreLearning(StudyUndo frame)
        {
            if (frame.HasList)
                notebooks.RestoreLearningRecord(frame.word, frame.recordBefore, frame.recentBefore);
            else notebooks.RestoreOneFromSnapshot(frame.word, frame.notebooksBefore);
        }

        public WordEntry Undo()
        {
            return Change(delegate { return UndoCore(); });
        }

        private WordEntry UndoCore()
        {
            if (UndoCount == 0) return null;
            StudyUndo frame = state.undo[state.undo.Count - 1];
            if (notebooks.LearningStamp(frame.word) != frame.learningAfter) return null;
            StudyState before = !frame.HasList ? Deserialize<StudyState>(frame.stateBefore) : null;
            StudyList target = frame.listBefore ?? before.lists.FirstOrDefault(x => x.id == frame.listId);
            if (target == null) return null;
            StudyList settled = state.lists.FirstOrDefault(x => x.id == frame.listId && x.status == "settled");
            if (settled != null)
            {
                // Crossing the 04:01 boundary is irreversible for list membership: undo may
                // restore the word, but it must never reopen yesterday's unfinished session.
                StudyItem prior = target.items.FirstOrDefault(x => x.word.Equals(frame.word));
                StudyItem item = settled.items.FirstOrDefault(x => x.word.Equals(frame.word));
                if (prior != null && item != null)
                {
                    item.exampleComplete = prior.exampleComplete;
                    item.spellingComplete = prior.spellingComplete;
                    item.firstAnsweredAt = prior.firstAnsweredAt;
                    item.mastered = prior.mastered;
                    item.released = !prior.mastered && !(prior.exampleComplete && prior.spellingComplete);
                    state.priorityWords.RemoveAll(x => x.Equals(frame.word));
                    StudyWord word = FindWord(frame.word);
                    if (item.released)
                    {
                        state.priorityWords.Insert(0, frame.word);
                        if (word != null) word.firstExtractedAt = DateTime.MinValue;
                    }
                }
                state.undo.RemoveAt(state.undo.Count - 1);
                RestoreLearning(frame);
                Save();
                return frame.word;
            }
            StudyList after = state.lists.FirstOrDefault(x => x.id == frame.listId);
            if (after == null || (after.status != "active" && after.status != "completed")) return null;
            StudyTask current = after.phase == "quiz" ? after.tasks.Skip(after.taskCursor).FirstOrDefault() : null;
            StudyItem preview = after.phase == "preview" ? CurrentPreview() : null;

            RestoreLearning(frame);
            if (frame.mode.StartsWith("master:", StringComparison.Ordinal))
            {
                // Mastering affects matching items in all lists. Restore only those flags.
                foreach (StudyList other in state.lists.Where(x => x.id != target.id))
                {
                    bool mastered;
                    if (before != null)
                    {
                        StudyList old = before.lists.FirstOrDefault(x => x.id == other.id);
                        StudyItem item = old == null ? null : old.items.FirstOrDefault(x => x.word.Equals(frame.word));
                        if (item == null) continue;
                        mastered = item.mastered;
                    }
                    else if (frame.masteredBefore == null ||
                        !frame.masteredBefore.TryGetValue(other.id, out mastered)) continue;
                    SetMastered(other, frame.word, mastered);
                }
            }
            if (after.phase == "quiz" && target.phase == "preview")
            {
                target.previewCursor = target.items.Count;
                PrepareTasks(target);
            }
            if (current != null && target.phase == "quiz")
            {
                // Start from the unmodified queue, including the precise example and
                // replay counters. Bring the live question ahead of the restored one.
                // An immediate retry of the same question must only occur once.
                int first = target.taskCursor;
                int live = target.tasks.FindIndex(first, task => SamePendingTask(task, current));
                if (live > first)
                {
                    StudyTask keep = target.tasks[live];
                    target.tasks.RemoveAt(live);
                    target.tasks.Insert(first, keep);
                }
                else if (live < 0)
                {
                    int retry = target.retries.FindIndex(task => SamePendingTask(task, current));
                    if (retry >= 0)
                    {
                        target.tasks.Insert(first, target.retries[retry]);
                        target.retries.RemoveAt(retry);
                    }
                }
            }
            else if (preview != null && target.phase == "preview")
            {
                StudyItem moved = target.items.FirstOrDefault(x => x.word.Equals(frame.word));
                if (moved != null)
                {
                    target.items.Remove(moved);
                    int index = target.items.FindIndex(x => x.word.Equals(preview.word));
                    target.items.Insert(Math.Min(Math.Max(index + 1, 0), target.items.Count), moved);
                    target.previewCursor = Math.Max(index, 0);
                    target.previewStage = after.previewStage;
                }
            }
            target.activeMilliseconds = after.activeMilliseconds;
            target.lastActiveStudyDate = after.lastActiveStudyDate;
            target.feedback = null;
            target.paused = false;
            target.pausedInput = string.Empty;
            target.pausedRevealStage = 0;
            target.pausedPreviewReviewIndex = target.pausedQuizReviewIndex = -1;
            savedLists.Remove(after);
            state.lists[state.lists.IndexOf(after)] = target;
            state.activeListId = target.id;
            state.undo.RemoveAt(state.undo.Count - 1);
            if (frame.mode.StartsWith("master:", StringComparison.Ordinal)) SaveMastery(target);
            else SaveList(target);
            return frame.word;
        }

        private bool RestoreIncorrectlySettledReviews()
        {
            HashSet<string> activeKinds = new HashSet<string>(state.lists.Where(x => x != null
                    && x.status == "active").Select(x => x.kind), StringComparer.OrdinalIgnoreCase);
            // Older versions may contain many archived settled sessions. Recover at most
            // the newest unfinished session of each module, and never create a second
            // active session beside an existing one of the same kind.
            List<StudyList> affected = state.lists.Where(x => x != null && x.kind != "new"
                    && x.status == "settled" && x.items != null
                    && x.items.Any(y => y != null && y.released)
                    && !activeKinds.Contains(x.kind))
                .GroupBy(x => x.kind, StringComparer.OrdinalIgnoreCase)
                .Select(x => x.OrderByDescending(y => y.createdAt).First()).ToList();
            if (affected.Count == 0) return false;

            Dictionary<string, DateTime> reviewTimes = new Dictionary<string, DateTime>();
            foreach (StudyList list in affected)
            {
                foreach (StudyItem item in list.items.Where(x => x != null && x.word != null
                    && x.released))
                {
                    string key = DataLoader.WordKey(item.word);
                    DateTime known;
                    if (!reviewTimes.TryGetValue(key, out known) || list.createdAt > known)
                        reviewTimes[key] = list.createdAt;
                    item.released = false;
                }

                list.status = "active";
                list.phase = "quiz";
                list.pausedInput = string.Empty;
                list.pausedRevealStage = 0;
                list.pausedPreviewReviewIndex = -1;
                list.pausedQuizReviewIndex = -1;
                RebuildPendingTasks(list);
                if (list.status == "active") list.paused = true;
            }

            // A v1.3.6 rollover could place unfinished review words in the new-word
            // priority pool. Only repair words that have a completed source new-list;
            // this keeps genuine new-list carry-over entries untouched.
            Dictionary<string, StudyList> sources = new Dictionary<string, StudyList>();
            foreach (KeyValuePair<string, DateTime> pair in reviewTimes)
            {
                StudyList source = state.lists.Where(x => x.kind == "new"
                        && x.createdAt <= pair.Value && x.items.Any(y => y != null && y.word != null
                            && DataLoader.WordKey(y.word) == pair.Key && !y.released))
                    .OrderBy(x => x.createdAt).FirstOrDefault();
                if (source != null) sources[pair.Key] = source;
            }

            HashSet<string> repairable = new HashSet<string>(sources.Keys);
            foreach (StudyList list in state.lists.Where(x => x.kind == "new"
                && x.status == "active").ToList())
            {
                List<StudyItem> before = list.items.ToList();
                HashSet<string> answered = new HashSet<string>((list.history ?? new List<StudyTask>())
                    .Where(x => x != null && x.word != null && x.answeredAt != DateTime.MinValue)
                    .Select(x => DataLoader.WordKey(x.word)));
                HashSet<string> removable = new HashSet<string>(before.Where(x => x != null
                        && x.word != null && x.carriedOver && repairable.Contains(DataLoader.WordKey(x.word))
                        && list.createdAt > reviewTimes[DataLoader.WordKey(x.word)]
                        && !answered.Contains(DataLoader.WordKey(x.word)))
                    .Select(x => DataLoader.WordKey(x.word)));
                if (removable.Count == 0) continue;

                int oldCursor = Math.Min(Math.Max(list.previewCursor, 0), before.Count);
                string currentKey = oldCursor < before.Count && before[oldCursor].word != null
                    ? DataLoader.WordKey(before[oldCursor].word) : string.Empty;
                list.items = before.Where(x => x == null || x.word == null
                    || !removable.Contains(DataLoader.WordKey(x.word))).ToList();
                list.history = (list.history ?? new List<StudyTask>()).Where(x => x == null
                    || x.word == null || !removable.Contains(DataLoader.WordKey(x.word))).ToList();

                if (list.items.Count == 0)
                {
                    list.tasks.Clear();
                    list.retries.Clear();
                    list.taskCursor = 0;
                    list.status = "ended";
                    list.phase = "done";
                    list.paused = false;
                    if (state.activeListId == list.id) state.activeListId = null;
                }
                else if (list.phase == "preview")
                {
                    list.previewCursor = before.Take(oldCursor).Count(x => x == null || x.word == null
                        || !removable.Contains(DataLoader.WordKey(x.word)));
                    if (removable.Contains(currentKey)) list.previewStage = 0;
                }
                else if (list.phase == "quiz")
                {
                    bool paused = list.paused;
                    RebuildPendingTasks(list);
                    if (list.status == "active") list.paused = paused;
                }
            }

            foreach (KeyValuePair<string, StudyList> pair in sources)
            {
                bool laterNewList = state.lists.Any(x => x.kind == "new" && x.createdAt > reviewTimes[pair.Key]
                    && x.items.Any(y => y != null && y.word != null
                        && DataLoader.WordKey(y.word) == pair.Key));
                if (laterNewList) continue;
                StudyWord word = state.words.FirstOrDefault(x => x != null && x.word != null
                    && DataLoader.WordKey(x.word) == pair.Key);
                if (word != null)
                {
                    word.firstExtractedAt = pair.Value.createdAt;
                    word.priorityAt = DateTime.MinValue;
                }
                state.priorityWords.RemoveAll(x => x != null && DataLoader.WordKey(x) == pair.Key);
            }

            HashSet<string> affectedIds = new HashSet<string>(affected.Select(x => x.id));
            state.undo.RemoveAll(x => x != null && affectedIds.Contains(x.listId));
            return true;
        }

        public void SettleCrossDay(DateTime now)
        {
            // v1.3.7: regular learning sessions are frozen across study days.
            // The UI asks whether to continue, end, or postpone when the user
            // enters that module. Only an explicit end may return unfinished
            // new words to the unextracted pool.
        }

        private void Finish(StudyList list)
        {
            list.status = "completed";
            list.phase = "done";
            list.paused = false;
            list.pausedInput = string.Empty;
            if (state.activeListId == list.id) state.activeListId = null;
        }

        // The live list's header (cursor, draft, hints, time) changes often.
        // Its item/task rows only change on answers, skips and task rebuilds.
        // Cache rows for one list only; full edits always drop the cache.
        private StudyList liveList;
        private readonly Dictionary<object, string> liveRows = new Dictionary<object, string>();
        private readonly Dictionary<StudyList, string> savedLists = new Dictionary<StudyList, string>();
        private readonly HashSet<StudyList> changedLists = new HashSet<StudyList>();
        private string savedWords;

        private void AppendRows<T>(List<string> output, List<T> rows, JavaScriptSerializer json) where T : class
        {
            if (rows == null) { output.Add("null"); return; }
            output.Add("[");
            for (int i = 0; i < rows.Count; i++)
            {
                if (i > 0) output.Add(",");
                T row = rows[i];
                if (row == null) { output.Add("null"); continue; }
                string encoded;
                if (!liveRows.TryGetValue(row, out encoded))
                    liveRows[row] = encoded = json.Serialize(row);
                output.Add(encoded);
            }
            output.Add("]");
        }

        private string EncodeLiveList(StudyList list)
        {
            if (list != liveList)
            {
                liveRows.Clear();
                liveList = list;
            }
            var json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            string header = json.Serialize(new { list.id, list.kind, list.createdAt, list.studyDate, list.lastActiveStudyDate,
                list.status, list.phase, list.sourceListIds, list.previewCursor, list.previewStage,
                list.taskCursor, list.questionOrderSeed, list.paused, list.pausedInput, list.pausedRevealStage,
                list.pausedPreviewReviewIndex, list.pausedQuizReviewIndex, list.activeMilliseconds, list.feedback });
            var output = new List<string>();
            output.Add(header.Substring(0, header.Length - 1));
            output.Add(",\"items\":"); AppendRows(output, list.items, json);
            output.Add(",\"tasks\":"); AppendRows(output, list.tasks, json);
            output.Add(",\"retries\":"); AppendRows(output, list.retries, json);
            output.Add(",\"history\":"); AppendRows(output, list.history, json);
            output.Add("}");
            return string.Concat(output.ToArray());
        }

        private static void AppendUndo(List<string> output, List<StudyUndo> frames, JavaScriptSerializer json)
        {
            if (frames == null) { output.Add("null"); return; }
            output.Add("[");
            for (int i = 0; i < frames.Count; i++)
            {
                if (i > 0) output.Add(",");
                frames[i].AppendTo(output, json);
            }
            output.Add("]");
        }

        public void Save()
        {
            liveList = null;
            liveRows.Clear();
            savedLists.Clear();
            savedWords = null;
            QueueSave();
        }

        private bool verifyAllExports;

        private void SaveMastery(StudyList current)
        {
            // Keep the full export integrity check and the same atomic journal.
            // Neither the word catalog nor unrelated lists changed.
            verifyAllExports = true;
            SaveList(current);
        }

        internal void SaveList(StudyList changed)
        {
            if (changed == null) { Save(); return; }
            changedLists.Add(changed);
            QueueSave();
        }

        // Check even an externally replaced export with the same length and
        // timestamp. Compare the decoded text in one shared buffer so checking
        // years of history doesn't allocate a large string per archived list.
        private static bool MatchesExport(string path, string expected, ref char[] scratch)
        {
            if (scratch == null) scratch = new char[8192];
            using (var reader = new StreamReader(path, Encoding.UTF8, true, 8192))
            {
                int offset = 0, count;
                while ((count = reader.Read(scratch, 0, scratch.Length)) != 0)
                {
                    if (count > expected.Length - offset) return false;
                    for (int i = 0; i < count; i++)
                        if (scratch[i] != expected[offset + i]) return false;
                    offset += count;
                }
                return offset == expected.Length;
            }
        }

        private void QueueSave()
        {
            ProgressFiles.Save(root, this, delegate
            {
                StudyState disk = state.ForDisk();
                var json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                if (savedWords == null) savedWords = json.Serialize(disk.words);
                // Reuse unchanged slices all the way to the journal writer.
                var content = new List<string>(disk.lists.Count * 2 + 48) {
                    "{\"version\":", json.Serialize(disk.version), ",\"settings\":",
                    json.Serialize(disk.settings), ",\"words\":", savedWords, ",\"lists\":["
                };
                string folder = Path.Combine(root, "study_lists");
                Directory.CreateDirectory(folder);
                char[] scratch = null;
                for (int i = 0; i < disk.lists.Count; i++)
                {
                    StudyList list = disk.lists[i];
                    string previous;
                    bool changed = !savedLists.TryGetValue(list, out previous) || changedLists.Contains(list);
                    string value = previous;
                    if (changed) savedLists[list] = value = list.id == disk.activeListId || list == liveList
                        ? EncodeLiveList(list) : json.Serialize(list);
                    if (i != 0) content.Add(",");
                    content.Add(value);
                    // A full Save or the first save after loading verifies all
                    // exports. On ordinary questions only check the live lists.
                    if (list.kind != "new" || (!verifyAllExports && !changed && list.id != disk.activeListId)) continue;
                    string path = Path.Combine(folder, list.id + ".json");
                    // A changed value must be published anyway. A cached equal
                    // value is no proof that the export on disk is still intact.
                    if ((previous != null && previous != value) || !File.Exists(path)
                        || !MatchesExport(path, value, ref scratch))
                        ProgressFiles.Stage(path, value);
                }
                changedLists.Clear();
                verifyAllExports = false;
                content.Add("],\"priorityWords\":"); content.Add(json.Serialize(disk.priorityWords));
                content.Add(",\"undo\":"); AppendUndo(content, disk.undo, json);
                content.Add(",\"undoV2\":"); AppendUndo(content, disk.undoV2, json);
                content.Add(",\"activeListId\":"); content.Add(json.Serialize(disk.activeListId));
                content.Add("}");
                ProgressFiles.StageParts(statePath, content);
            }, delegate { if (Changed != null) Changed(this, EventArgs.Empty); });
        }

        private static string Serialize(object value) { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(value); }
        private static T Deserialize<T>(string json) { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<T>(json); }
        private void Shuffle<T>(IList<T> list)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = random.Next(i + 1);
                T swap = list[i]; list[i] = list[j]; list[j] = swap;
            }
        }

        private static void ShuffleDeterministic<T>(IList<T> list, int seed)
        {
            Random generator = new Random(seed == int.MinValue ? 0 : Math.Abs(seed));
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = generator.Next(i + 1);
                T swap = list[i]; list[i] = list[j]; list[j] = swap;
            }
        }

        private static int StableHash(string value)
        {
            unchecked
            {
                int hash = 17;
                foreach (char character in value ?? string.Empty) hash = hash * 31 + character;
                return hash == 0 ? 17 : hash;
            }
        }
    }
}
