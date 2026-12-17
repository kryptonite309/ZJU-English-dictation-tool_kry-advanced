package io.github.kryptonite309.kry

import android.app.AlertDialog
import android.content.Context
import android.content.res.Configuration
import android.graphics.BitmapFactory
import android.graphics.Color
import android.media.AudioManager
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.view.Gravity
import android.view.View
import android.view.WindowManager
import android.view.inputmethod.InputMethodManager
import android.widget.*
import androidx.activity.ComponentActivity
import androidx.activity.addCallback
import androidx.activity.result.contract.ActivityResultContracts
import androidx.activity.viewModels
import androidx.core.net.toUri
import androidx.core.view.ViewCompat
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.lifecycle.lifecycleScope
import kotlinx.coroutines.*

class KryActivity : ComponentActivity() {
    val vm: KryModel by viewModels()
    var pal = Palette(false)
    val o get() = vm.options
    val data get() = vm.dashboard
    val books get() = vm.catalog
    val route get() = vm.route
    val wide get() = resources.configuration.screenWidthDp >= 700
    val small get() = resources.configuration.screenWidthDp <= 360
    val landscape get() = resources.configuration.orientation == Configuration.ORIENTATION_LANDSCAPE
    val short get() = resources.configuration.screenHeightDp < 550
    val gutter get() = if (wide) 28 else if (small) 15 else 20
    val ui = Handler(Looper.getMainLooper())
    private val speechResource = lazy { Speech(applicationContext) { note ->
        vm.audioProblem = note
        if (isFinishing || isDestroyed) return@Speech
        if (route.page == Page.GAME) quiz?.problem(note) else tip(note)
    } }
    val speech: Speech get() = speechResource.value
    fun stopSpeech() { if (speechResource.isInitialized()) speech.stop() }
    lateinit var surface: FrameLayout
    lateinit var wall: ImageView
    lateinit var scrim: View
    private var backdrop = ""
    private var wallTask: Job? = null
    private var overlay: View? = null
    internal var freeConfirmation: AlertDialog? = null
    private var toast: Toast? = null
    var scroller: ScrollView? = null
    var quiz: QuizView? = null
    internal lateinit var masteryLayer: MasteryLayer
        private set
    var gameDialog = false
    var routeTag = 0
    private fun document(kind: String, uri: android.net.Uri?) {
        if (uri == null) {
            if (kind == "csv") clearExport()
            return
        }
        vm.document = kind to uri
        acceptDocument()
    }
    fun acceptDocument() {
        if (!vm.ready || vm.busy != null || vm.fault != null) return
        val (kind, uri) = vm.document ?: return
        vm.document = null
        when (kind) {
            "words" -> loadWords(uri)
            "restore" -> loadBackup(uri)
            "backup" -> exportBackup(uri)
            "csv" -> exportWords(uri)
            "picture" -> loadPicture(uri)
        }
    }
    val importDoc = registerForActivityResult(ActivityResultContracts.OpenDocument()) { document("words",it) }
    val backupDoc = registerForActivityResult(ActivityResultContracts.OpenDocument()) { document("restore",it) }
    val backupOut = registerForActivityResult(ActivityResultContracts.CreateDocument("application/octet-stream")) { document("backup",it) }
    val csvOut = registerForActivityResult(ActivityResultContracts.CreateDocument("text/csv")) { document("csv",it) }
    val picture = registerForActivityResult(ActivityResultContracts.OpenDocument()) { document("picture",it) }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        volumeControlStream = AudioManager.STREAM_MUSIC
        WindowCompat.setDecorFitsSystemWindows(window, false)
        setContentView(R.layout.shell)
        surface = findViewById(R.id.surface)
        masteryLayer = MasteryLayer(this)
        addContentView(masteryLayer, FrameLayout.LayoutParams(FULL, FULL))
        wall = findViewById(R.id.wall)
        scrim = findViewById(R.id.scrim)
        ViewCompat.setOnApplyWindowInsetsListener(findViewById(android.R.id.content)) { _, insets ->
            val edges = insets.getInsets(WindowInsetsCompat.Type.systemBars() or WindowInsetsCompat.Type.displayCutout() or WindowInsetsCompat.Type.ime())
            surface.setPadding(edges.left, edges.top, edges.right, edges.bottom)
            insets
        }
        onBackPressedDispatcher.addCallback(this) { back() }
        if (!vm.ready && savedInstanceState != null) {
            vm.csvToken = savedInstanceState.getString("csv").orEmpty()
            vm.imageTarget = savedInstanceState.getString("image") ?: "home"
            val kind = savedInstanceState.getString("document")
            val uri = savedInstanceState.getString("uri")
            if (kind != null && uri != null) vm.document = kind to uri.toUri()
        }
        vm.attach(this)
        if (!vm.ready) vm.boot(savedInstanceState?.getString("round"))
        render()
        acceptDocument()
    }
    override fun onResume() {
        super.onResume()
        if (vm.fault != null) diskWarning()
        if (vm.ready && route.page == Page.GAME && !gameDialog) {
            vm.game?.tick()
            quiz?.focusInput()
        } else if (vm.ready && data.day != dayAt().toEpochDay() && vm.busy == null) {
            refresh { render() }
        }
    }
    override fun onSaveInstanceState(outState: Bundle) {
        outState.putString("csv",vm.csvToken)
        outState.putString("image",vm.imageTarget)
        vm.document?.let { (kind,uri) -> outState.putString("document",kind); outState.putString("uri",uri.toString()) }
        if (route.page == Page.GAME) outState.putString("round", vm.game?.run?.id)
        super.onSaveInstanceState(outState)
    }
    override fun onPause() {
        masteryLayer.dismiss()
        quiz?.cancelDraft()
        if (vm.ready && route.page == Page.GAME) vm.checkpoint(true)
        super.onPause()
    }
    override fun onStop() {
        stopSpeech()
        super.onStop()
    }
    override fun onDestroy() {
        freeConfirmation?.dismiss()
        freeConfirmation = null
        vm.detach(this)
        ui.removeCallbacksAndMessages(null)
        quiz?.close()
        if (speechResource.isInitialized()) speech.close()
        super.onDestroy()
    }

    fun theme() {
        val dark = when (o.tone) {
            Tone.AUTO -> resources.configuration.uiMode and Configuration.UI_MODE_NIGHT_MASK == Configuration.UI_MODE_NIGHT_YES
            Tone.DARK -> true
            Tone.LIGHT -> false
        }
        if (dark != pal.dark) pal = Palette(dark)
        findViewById<View>(android.R.id.content).setBackgroundColor(pal.paper)
        WindowCompat.getInsetsController(window, window.decorView).apply {
            isAppearanceLightStatusBars = !dark
            isAppearanceLightNavigationBars = !dark
        }
    }
    fun refreshWall(reset: Boolean = false) {
        val name = when (route.page) {
            Page.HOME -> "wall/home"
            Page.GAME -> "wall/quiz"
            else -> ""
        }.takeIf { vm.ready && it in data.walls }.orEmpty()
        val shade = if (name == "wall/home") o.homeShade else o.quizShade
        scrim.setBackgroundColor(alpha(pal.paper, if (name.isBlank()) 0 else shade))
        if (backdrop == name && !reset) return
        backdrop = name
        wallTask?.cancel()
        wall.setImageDrawable(null)
        if (name.isNotBlank()) {
            val dao = vm.storage.dao
            wallTask = lifecycleScope.launch {
                val bitmap = withContext(Dispatchers.IO) {
                    runCatching { dao.binary(name).use { BitmapFactory.decodeStream(it) } }.getOrNull()
                }
                if (name == backdrop && bitmap != null) wall.setImageBitmap(bitmap)
            }
        }
    }
    fun go(page: Page, arg: String = "", extra: String = "", replace: Boolean = false) {
        if (vm.busy != null) return
        vm.push(Route(page, arg, extra), replace)
        render()
    }
    fun tab(page: Page) {
        if (vm.busy != null) return
        vm.root(page)
        render()
    }
    fun back() {
        if (vm.busy != null || vm.fault != null) return
        when (route.page) {
            Page.GAME -> { pauseGame(); return }
            Page.GUIDE -> { exitGuide(false); return }
            Page.IMPORT -> vm.importData = null
            Page.WALL -> vm.pendingImage = null
            Page.RANGE -> vm.rangeAnchor = null
            Page.WORD -> vm.wordInfo = null
            Page.DETAIL -> if (route.arg != "report") vm.history = null
            else -> Unit
        }
        if (!vm.pop()) finish() else render()
    }
    fun render(keep: Boolean = false) {
        val previous = if (keep) scroller?.scrollY ?: 0 else 0
        routeTag++
        val marker = routeTag
        quiz?.close()
        quiz = null
        gameDialog = false
        if (route.page != Page.GAME && route.page != Page.REPORT) masteryLayer.reset()
        if (route.page != Page.GAME) hideKeyboard()
        if (vm.ready && route.page !in listOf(Page.GAME, Page.AUDIO)) stopSpeech()
        hideLoading()
        surface.removeAllViews()
        scroller = null
        theme()
        refreshWall()
        val main = Stack(this)
        surface.addView(main, FrameLayout.LayoutParams(FULL, FULL))
        if (!vm.ready || vm.fatal != null) {
            with(main) {
                gravity = Gravity.CENTER
                pad(gutter)
                label("K R Y", 22, bold = true, center = true)
                gap(15)
                label(vm.fatal ?: "大英默写器", 16, pal.dim, center = true)
                if (vm.fatal != null) {
                    gap(22)
                    button("保留数据并重试") {
                        vm.fatal = null
                        vm.boot(null)
                        render()
                    }
                }
            }
            return
        }
        if (route.page == Page.GAME && vm.game != null) {
            quiz = QuizView(this, main, vm.game!!)
            quiz?.start()
        } else {
            val root = route.page.ordinal < 4
            if (route.page != Page.HOME) main.header(root)
            val viewport = main.add(ScrollView(this).apply {
                isFillViewport = true
                overScrollMode = View.OVER_SCROLL_IF_CONTENT_SCROLLS
                isVerticalScrollBarEnabled = false
                isSaveEnabled = false
            }, weight = 1f)
            scroller = viewport
            val holder = FrameLayout(this)
            val content = Stack(this)
            content.pad(gutter, if (route.page == Page.HOME) 12 else 6, gutter, 25)
            val limit = if (wide) dp(if (route.page == Page.HOME) 1080 else 850) else Int.MAX_VALUE
            val width = if (resources.displayMetrics.widthPixels > limit) limit else FULL
            holder.addView(content, FrameLayout.LayoutParams(width, FIT, Gravity.CENTER_HORIZONTAL))
            viewport.addView(holder, FrameLayout.LayoutParams(FULL, FIT))
            when (route.page) {
                Page.HOME -> home(content)
                Page.DAILY -> daily(content)
                Page.FREE -> free(content)
                Page.RANGE -> range(content)
                Page.REVIEW -> reviews(content)
                Page.SMART -> smart(content)
                Page.EXAM -> exam(content)
                Page.COACH -> coach(content)
                Page.STATS -> stats(content)
                Page.LOG -> logPage(content)
                Page.REPORT -> report(content)
                Page.DETAIL -> details(content)
                Page.LIBRARY -> library(content)
                Page.WORD -> wordPage(content)
                Page.BOOKS -> bookPage(content)
                Page.IMPORT -> importPage(content)
                Page.BACKUP -> backupPage(content)
                Page.SETTINGS -> settings(content)
                Page.APPEAR -> appearance(content)
                Page.AUDIO -> audioPage(content)
                Page.GRADING -> gradingPage(content)
                Page.GUIDE -> guide(content)
                Page.ABOUT -> about(content)
                Page.WALL -> cropPage(content)
                Page.GAME -> tab(Page.HOME)
            }
            if (root) main.navBar()
            if (previous > 0) viewport.post { if (routeTag == marker) viewport.scrollTo(0, previous) }
        }
        if (vm.busy != null) loading()
    }

    private fun Stack.header(root: Boolean) = row {
        pad(if (root) gutter else 6, 7, gutter, 7)
        minimumHeight = dp(61)
        if (!root) icon(I.BACK, area = 46, title = "返回") { back() }
        label(route.page.title, if (root) 26 else 20, bold = true, weight = 1f)
        when (route.page) {
            Page.LIBRARY -> link("词书管理", pal.ink) { go(Page.BOOKS) }
            Page.STATS -> link("全部记录", pal.ink) { openLog() }
            Page.FREE -> link("重置") {
                val d = Options()
                vm.draft = vm.draft.copy(units = d.units, order = d.order, scope = d.scope, retry = d.retry,
                    freeSource = d.freeSource, freeModes = d.freeModes, perRound = 0, skipMastered = true)
                render()
            }
            Page.DAILY, Page.RANGE -> link("完成", pal.ink) {
                if (route.page == Page.RANGE) saveRange() else saveDaily()
            }
            else -> Unit
        }
    }
    private fun Stack.navBar() {
        line()
        row {
            setBackgroundColor(pal.panel)
            pad(if (wide) 65 else 4, 3)
            val glyphs = listOf(I.HOME,I.BOOK,I.CHART,I.GEAR)
            for ((i, page) in Page.entries.take(4).withIndex()) box(1f) {
                val selected = route.page == page
                val tint = if (selected) p.ink else p.subtle
                gravity = Gravity.CENTER
                pad(0,4)
                val mark = icon(glyphs[i], tint, 21, 30)
                if (selected) {
                    mark.layoutParams.width = a.dp(57)
                    mark.background = shape(p.quiet,a.dp(16))
                }
                gap(2)
                label(page.title, 12, tint, selected, center = true)
                isSelected = selected
                press(p.ink, 15) { tab(page) }
            }
        }
    }

    fun hideKeyboard() {
        val imm = getSystemService(Context.INPUT_METHOD_SERVICE) as InputMethodManager
        imm.hideSoftInputFromWindow(surface.windowToken, 0)
    }
    fun loading() {
        val task = vm.busy ?: return
        ui.postDelayed({
            if (vm.busy == task && overlay == null && !isDestroyed) {
                overlay = Stack(this).apply {
                    gravity = Gravity.CENTER
                    isClickable = true
                    setBackgroundColor(alpha(pal.paper, 82))
                    add(ProgressBar(this@KryActivity), 32, 32)
                    gap(12)
                    label(task,15,pal.ink,center = true)
                }
                surface.addView(overlay,FrameLayout.LayoutParams(FULL,FULL))
            }
        }, 180)
    }
    fun hideLoading() { overlay?.let(surface::removeView); overlay = null }
    fun tip(value: String) {
        toast?.cancel()
        toast = Toast.makeText(this, value, Toast.LENGTH_SHORT).also { it.show() }
    }
    fun dialog() = AlertDialog.Builder(this, if (pal.dark) R.style.KryDialogDark else R.style.KryDialogLight)
    fun problem(text: String) {
        if (!isFinishing && !isDestroyed) dialog().setMessage(text).setPositiveButton("知道了", null).show()
    }
    fun confirm(title: String, text: String, yes: String, action: () -> Unit) {
        dialog().setTitle(title).setMessage(text).setNegativeButton("取消",null)
            .setPositiveButton(yes) { _,_ -> action() }.show()
    }
    fun choose(title: String, items: List<String>, onChoice: (Int) -> Unit) {
        dialog().setTitle(title).setItems(items.toTypedArray()) { _,i -> onChoice(i) }
            .setNegativeButton("取消",null).show()
    }
    fun ask(title: String, value: String, hint: String, number: Boolean = false, limit: Int = 40,
            lines: Int = 1, done: (String) -> Unit) {
        val holder = Stack(this).apply { pad(20,12) }
        val edit = holder.entry(hint, value, limit, number, lines)
        val d = dialog().setTitle(title).setView(holder).setNegativeButton("取消",null)
            .setPositiveButton("确定") { _,_ -> done(edit.text.toString().trim()) }.create()
        d.window?.setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_STATE_ALWAYS_VISIBLE)
        d.show()
        edit.requestFocus()
    }
    fun diskWarning() {
        quiz?.cancelDraft()
        val detail = vm.fault ?: return
        dialog().setTitle("本次进度还没有写入").setMessage("$detail\n请保留当前页面，解决后重试。")
            .setCancelable(false).setPositiveButton("重试保存") { _,_ -> vm.tryAgain() }.show()
    }
    fun refresh(after: KryActivity.() -> Unit) {
        vm.work("正在读取进度", { overview() }) { vm.dashboard = it; after() }
    }
    fun change(message: String = "", action: Progress.() -> Unit) {
        vm.work("正在保存", { action(); overview() }) {
            vm.dashboard = it
            render(true)
            if (message.isNotBlank()) tip(message)
        }
    }
    fun play(term: String, repeats: Int = o.repeats) {
        vm.audioProblem = null
        speech.play(term, o.british, o.speed / 100f, repeats, o.gap)
    }
}
