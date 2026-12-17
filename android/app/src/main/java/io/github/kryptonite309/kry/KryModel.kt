package io.github.kryptonite309.kry

import android.app.Application
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import android.util.Log
import androidx.lifecycle.AndroidViewModel
import kotlinx.coroutines.*
import java.io.File

enum class Page(val title: String) {
    HOME("学习"), LIBRARY("单词本"), STATS("统计"), SETTINGS("设置"),
    GAME("练习"), REPORT("本轮结算"), WORD("单词详情"), FREE("自由练习"), RANGE("选择单元"),
    DAILY("每日学习"), REVIEW("历史复习"), SMART("智能复习"), COACH("拼写复盘"), EXAM("考前计划"),
    LOG("练习记录"), DETAIL("回看列表"), BOOKS("我的词书"), IMPORT("导入词库"), AUDIO("离线朗读"),
    APPEAR("外观"), BACKUP("备份与恢复"), GRADING("答题与归档"), GUIDE("新手练习"), ABOUT("关于"), WALL("背景预览")
}
data class Route(val page: Page, val arg: String = "", val extra: String = "")
data class HistoryData(val run: Run, val deck: Deck, val attempts: List<Attempt>, val lastMaster: FinalMaster? = null)
data class WordInfo(val word: Word, val history: List<Attempt>)
data class ImportState(val sheet: Sheet, val name: String, val book: String, val unit: String, val mapping: List<Int>,
    val header: Boolean, val batch: ImportBatch)
data class FilterState(val days: Int = 0, val mode: String = "", val reason: String = "", val box: String = "", val query: String = "")

class Game(data: PlayData) {
    var run = data.run
    val deck = data.deck
    var position = data.position
    var streak = data.metrics.currentStreak
    var best = data.metrics.bestStreak
    var undoCount = data.undoCount
    var day = data.day
    val earned = data.today.toMutableSet()
    var since = 0L
    var burst: String? = null
    var lastMaster: FinalMaster? = null
    var goalJustMet = false
    fun tick() {
        if (since == 0L && run.ended == 0L) since = SystemClock.elapsedRealtime()
    }
    fun collect(stop: Boolean): Long {
        if (since == 0L) return 0
        val now = SystemClock.elapsedRealtime()
        val duration = (now - since).coerceAtLeast(0)
        run = run.copy(elapsed = run.elapsed + duration)
        since = if (stop) 0L else now
        return duration
    }
}

class KryModel(private val app: Application) : AndroidViewModel(app) {
    private val queue = CoroutineScope(SupervisorJob() + serial)
    private val main = Handler(Looper.getMainLooper())
    private val posted = ArrayDeque<KryActivity.() -> Unit>()
    lateinit var storage: Progress
    lateinit var catalog: Catalog
    lateinit var dashboard: Dashboard
    val archive get() = storage.archive
    var busy: String? = "正在打开词书"
    var fatal: String? = null
    private var starting = false
    val ready get() = ::dashboard.isInitialized
    val options get() = if (ready) dashboard.options else Options()
    private var attached = java.lang.ref.WeakReference<KryActivity>(null)
    private val host: KryActivity? get() = attached.get()
    @Volatile private var stopped = false
    private val stack = mutableListOf(Route(Page.HOME))
    val route get() = stack.last()
    var game: Game? = null
    var history: HistoryData? = null
    var wordInfo: WordInfo? = null
    var log = emptyList<Run>()
    var draft = Options()
    var range = emptySet<String>()
    var rangeBook = ""
    var rangeAnchor: String? = null
    var rangeSelect = true
    var librarySource = "all"
    var libraryQuery = ""
    var libraryOffset = 0
    var filter = FilterState()
    var mistakes = emptyList<Attempt>()
    var categories = emptyList<String>()
    var mistakeSelection = linkedSetOf<String>()
    var scheduleMode = Mode.SPELL
    var scheduleFilter = 0
    var date = dayAt().toEpochDay()
    var period = 7
    var importData: ImportState? = null
    var document: Pair<String,android.net.Uri>? = null
    var csvToken = ""
    var imageTarget = "home"
    var pendingImage: android.graphics.Bitmap? = null
    var wallScale = 100
    var wallX = 50
    var wallY = 50
    var snapshots = emptyList<File>()
    var audioProblem: String? = null
    var sheetStep = 0
    var guideDraft = ""
    var guideResult = ""
    var guideReady = false
    var guideStar = false
    var guideRange = emptySet<Int>()
    var currentScroll = 0
    var lastGoal = false
    var welcome = false
    fun push(next: Route, replace: Boolean = false) {
        if (replace && stack.size > 1) stack.removeAt(stack.lastIndex)
        stack.add(next)
    }
    fun root(target: Page) {
        stack.clear()
        stack.add(Route(target))
    }
    fun pop(): Boolean = if (stack.size > 1) { stack.removeAt(stack.lastIndex); true }
        else if (route.page != Page.HOME) { root(Page.HOME); true } else false

    fun attach(activity: KryActivity) {
        attached = java.lang.ref.WeakReference(activity)
        while (posted.isNotEmpty()) posted.removeFirst()(activity)
    }
    fun detach(activity: KryActivity) {
        if (host === activity) attached.clear()
    }
    private fun deliver(block: KryActivity.() -> Unit) {
        main.post {
            if (!stopped) {
                val activity = host
                if (activity == null) posted.addLast(block) else block(activity)
            }
        }
    }
    fun boot(resume: String?) {
        if (starting || ready) return
        starting = true
        queue.launch {
            try {
                val chapters = Catalog.builtIn(app.assets.open("catalog.json"))
                storage = Progress(StudyDb.open(app), chapters,File(app.noBackupFilesDir,"snapshots"))
                storage.initDefaults()
                val list = storage.catalog()
                val summary = storage.overview()
                val session = resume?.takeIf { id -> summary.active.any { it.run.id == id } }?.let { storage.resume(it) }
                deliver {
                    catalog = list
                    dashboard = summary
                    busy = null
                    starting = false
                    welcome = summary.options.tutorial == 0 && session == null
                    if (session != null) {
                        game = Game(session)
                        push(Route(Page.GAME, session.run.id))
                    }
                    render()
                    reportFullyDrawn()
                    automaticCopy()
                    acceptDocument()
                }
            } catch (e: Exception) {
                deliver { busy = null; starting = false; fatal = message(e); render() }
            }
        }
    }
    fun automaticCopy(afterRound: Boolean = false) {
        if (!ready || dashboard.days.isEmpty() && dashboard.marks.isEmpty() && catalog.chapters.none { it.custom }) return
        queue.launch {
            try {
                val missing = archive.snapshots().none { it.name.startsWith("kry-daily-") && dayAt(it.lastModified()) == dayAt() }
                if (missing || afterRound) archive.checkpoint("daily")
            } catch (e: Exception) {
                deliver { tip("自动备份未完成 · " + message(e)) }
            }
        }
    }

    fun <T> work(label: String, block: Progress.() -> T, done: KryActivity.(T) -> Unit) {
        if (busy != null || fault != null) return
        busy = label
        host?.loading()
        queue.launch {
            if (fault != null) return@launch
            try {
                val result = block(storage)
                deliver { busy = null; hideLoading(); done(result); acceptDocument() }
            } catch (e: Exception) {
                deliver {
                    busy = null; hideLoading()
                    if (route.page == Page.GAME) game?.tick()
                    problem(message(e))
                    acceptDocument()
                }
            }
        }
    }

    /** File I/O and SQLite commits share a FIFO dispatcher, independent of activity rotation. */
    @Volatile var fault: String? = null
        private set
    private var missed: (Progress.() -> Unit)? = null
    private val waiting = ArrayDeque<Progress.() -> Unit>()
    fun persist(block: Progress.() -> Unit) {
        queue.launch { if (fault == null) perform(block) else waiting.addLast(block) }
    }
    private fun perform(block: Progress.() -> Unit) {
        try {
            block(storage)
        } catch (e: Exception) {
            missed = block
            fault = message(e)
            deliver { busy = null; hideLoading(); diskWarning() }
        }
    }
    fun tryAgain() = queue.launch {
        val first = missed ?: return@launch
        missed = null
        fault = null
        perform(first)
        while (fault == null && waiting.isNotEmpty()) perform(waiting.removeFirst())
        if (fault == null) {
            val updated = storage.overview()
            deliver {
                dashboard = updated
                val ended = game?.run?.takeIf { it.ended != 0L }
                if (ended != null) finishReport(ended.id) else { tip("进度已重新保存"); render() }
            }
        }
    }

    fun options(value: Options) {
        dashboard = dashboard.copy(options = value)
        persist { saveOptions(value) }
    }
    fun checkpoint(stop: Boolean, early: Boolean = false) {
        val g = game ?: return
        // A work request such as undo has already checkpointed the old Game. During that
        // request its frontier no longer owns the database and must not be written by onPause.
        if (busy != null || g.run.ended != 0L) return
        val now = System.currentTimeMillis()
        val delta = g.collect(stop)
        if (early) g.run = g.run.copy(ended = now, early = true)
        val run = g.run
        val pos = g.position
        persist { checkpoint(run, pos, now, delta) }
    }

    fun message(e: Exception): String {
        Log.w("Kry", "Operation failed: ${e.javaClass.simpleName}")
        return when (e) {
            is android.database.sqlite.SQLiteFullException -> "存储空间不足，请先腾出空间再重试"
            is SecurityException -> "无法访问所选文件，请重新选择"
            is java.io.FileNotFoundException -> "未能打开文件，请确认文件仍在本机"
            is IllegalArgumentException, is IllegalStateException -> e.message?.take(180) ?: "数据无效"
            is java.io.IOException -> "读写文件失败，请确认本机空间充足且文件可用"
            else -> "操作未完成（${e.javaClass.simpleName}）"
        }
    }

    override fun onCleared() {
        stopped = true
        queue.launch {
            if (::storage.isInitialized) storage.db.close()
            queue.cancel()
        }
    }
    companion object {
        private val serial = Dispatchers.IO.limitedParallelism(1)
    }
}
