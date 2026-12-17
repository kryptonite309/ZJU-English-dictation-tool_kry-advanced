package io.github.kryptonite309.kry

import android.os.SystemClock
import android.util.Log
import android.view.KeyEvent
import android.view.View
import android.view.ViewGroup
import android.view.ViewTreeObserver
import android.view.inputmethod.EditorInfo
import android.widget.EditText
import android.widget.TextView
import androidx.room.Room
import androidx.test.core.app.ActivityScenario
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import org.junit.*
import org.junit.Assert.*
import org.junit.runner.RunWith
import java.io.File
import java.util.UUID
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit

/** Exercises the real widgets, queue and persistence against a disposable, independent Room profile. */
@RunWith(AndroidJUnit4::class)
class KryAppTest {
    private val instrumentation = InstrumentationRegistry.getInstrumentation()
    private val context = instrumentation.targetContext
    private lateinit var scenario: ActivityScenario<KryActivity>
    private lateinit var testStore: Progress
    private lateinit var scratch: File

    @Before fun start() {
        check(context.packageName.endsWith(".debug"))
        scenario = ActivityScenario.launch(KryActivity::class.java)
        await { vm.ready && vm.busy == null }
        val safe = CountDownLatch(1)
        var chapters = emptyList<Chapter>()
        var old: StudyDb? = null
        main {
            chapters = books.chapters.filterNot { it.custom }
            old = vm.storage.db
            vm.work("检查", { dao.countAttempts() }) { safe.countDown() }
        }
        assertTrue(safe.await(10, TimeUnit.SECONDS))
        scratch = File(context.cacheDir,"qa-" + UUID.randomUUID())
        testStore = Progress(Room.inMemoryDatabaseBuilder(context,StudyDb::class.java).build(),chapters,scratch)
        testStore.initDefaults()
        val cat = testStore.catalog()
        val dash = testStore.overview()
        main {
            vm.storage = testStore
            vm.catalog = cat
            vm.dashboard = dash
            vm.welcome = false
            vm.options(o.copy(autoPreview = false, haptic = false, goal = 2))
            tab(Page.HOME)
        }
        old?.close()
    }

    @After fun finish() {
        if (::scenario.isInitialized) scenario.close()
        if (::scratch.isInitialized) {
            repeat(100) {
                if (testStore.db.isOpen) SystemClock.sleep(10)
            }
            scratch.listFiles()?.filter { it.isFile }?.forEach { it.delete() }
            scratch.delete()
        }
    }
    private fun main(f: KryActivity.() -> Unit) = scenario.onActivity { it.f() }
    private fun await(ms: Long = 10000, f: KryActivity.() -> Boolean) {
        val until = SystemClock.uptimeMillis() + ms
        do {
            var ok = false
            main { ok = f() }
            if (ok) return
            SystemClock.sleep(24)
        } while (SystemClock.uptimeMillis() < until)
        var reason = ""
        main { reason = "page=$route busy=${vm.busy} fault=${vm.fault}, fatal=${vm.fatal}" }
        fail("State timeout: $reason")
    }
    private fun children(root: View): Sequence<View> = sequence {
        yield(root)
        if (root is ViewGroup) repeat(root.childCount) { yieldAll(children(root.getChildAt(it))) }
    }
    private fun KryActivity.edit() = children(surface).filterIsInstance<EditText>().first()
    private fun KryActivity.hit(name: String) {
        var view = children(surface).firstOrNull {
            it.isShown && (it.contentDescription?.toString() == name || (it is TextView && it.text.toString() == name))
        } ?: error("Missing control $name on $route")
        while (!view.isClickable) view = view.parent as View
        view.performClick()
    }
    private fun KryActivity.enterHardware(repeatCount: Int = 0) {
        val tick = SystemClock.uptimeMillis()
        val time = tick*10 + 1
        val key = KeyEvent(time,tick,KeyEvent.ACTION_DOWN,KeyEvent.KEYCODE_ENTER,repeatCount)
        dispatchKeyEvent(key)
        dispatchKeyEvent(KeyEvent.changeAction(key,KeyEvent.ACTION_UP))
    }
    private fun barrier() {
        val done = CountDownLatch(1)
        main { vm.persist { done.countDown() } }
        assertTrue(done.await(10,TimeUnit.SECONDS))
    }
    private fun open(words: List<Word>, modes: List<Mode> = listOf(Mode.SPELL)) {
        main { launchGame(Slot.FREE,"回归测试",words,modes) }
        await { route.page == Page.GAME && quiz != null && vm.busy == null }
    }

    @Test fun letterAIsGradedOnceAndKeyboardKeepsItsConnection() {
        open(listOf(Word("apple","苹果"),Word("book","书")))
        var id = ""
        main {
            val box = edit()
            box.setText("a")
            enterHardware()
            enterHardware(1)
            box.onEditorAction(EditorInfo.IME_ACTION_DONE)
            val g = vm.game!!
            id = g.run.id
            assertTrue(g.position.feedback)
            assertEquals("a",g.position.draft)
            assertEquals("apple",g.position.card(g.deck).word.term)
            assertArrayEquals(intArrayOf(1,0),g.position.pending)
            assertSame(box,edit())
        }
        barrier()
        val wrong = testStore.dao.attempts(id).single()
        assertEquals("a",wrong.typed)
        assertFalse(wrong.correct)
        scenario.recreate()
        await { vm.game?.position?.feedback == true && quiz != null }
        SystemClock.sleep(265)
        main {
            val field = edit()
            field.onEditorAction(EditorInfo.IME_ACTION_DONE)
            assertEquals(1,vm.game!!.position.current)
            field.setText("book")
            field.onEditorAction(EditorInfo.IME_ACTION_DONE)
            assertEquals(0,vm.game!!.position.current)
            assertSame(field,edit())
            assertTrue(field.isFocused)
            assertEquals("",field.text.toString())
            field.setText("apple")
            field.onEditorAction(EditorInfo.IME_ACTION_DONE)
        }
        await { route.page == Page.REPORT && vm.busy == null }
        main {
            assertEquals(2,data.today.distinctRight)
            assertEquals("50%",data.today.accuracy)
            assertEquals(1,data.today.corrections)
            assertTrue(vm.lastGoal)
            assertTrue(children(surface).any { it is TextView && it.text.contains("目标达成") })
        }
        barrier()
        val restored = testStore.archive.inspect(testStore.archive.snapshots().first())
        assertEquals(3,restored.attempts)
        assertEquals(0,restored.active)
    }

    @Test fun elevenBladesPartitionTheLettersAndPreserveHoles() {
        val clip = android.graphics.Region(-500, -220, 500, 220)
        fun area(paths: List<SlicedWord.Piece>): Int {
            val all = android.graphics.Region()
            for (piece in paths) {
                val region = android.graphics.Region()
                region.setPath(piece.path, clip)
                all.op(region, android.graphics.Region.Op.UNION)
            }
            val scan = android.graphics.RegionIterator(all)
            val rect = android.graphics.Rect()
            var pixels = 0
            while (scan.next(rect)) pixels += rect.width() * rect.height()
            return pixels
        }
        for (term in listOf("a", "consequently", "tumour", "in the course of something", "g".repeat(130))) {
            val word = SlicedWord(term)
            val stages = kotlinx.coroutines.runBlocking { word.slice(android.graphics.Path(word.full.path)) }
            assertEquals(11, word.cuts.size)
            assertEquals(12, stages.size)
            assertTrue(word.width <= 711 && word.height <= 143)
            val initial = area(stages.first())
            assertTrue(initial > 0)
            assertTrue(stages.last().size > 5)
            for (stage in stages) {
                assertTrue("cut changed glyph area for $term", kotlin.math.abs(area(stage) - initial) < initial * .04f + 8)
            }
        }
    }

    @Test fun slashUndoAndTypingShareOneNonBlockingLayer() {
        open(listOf(Word("consequently","因此"),Word("tumour","肿瘤"),Word("rain","雨")))
        instrumentation.waitForIdleSync()
        val moving = android.animation.ValueAnimator.areAnimatorsEnabled()
        main {
            val field = edit()
            field.setText("con")
            hit("斩")
            assertEquals(moving, masteryLayer.isShown)
            assertFalse(masteryLayer.isClickable)
            assertFalse(masteryLayer.isFocusable)
            assertSame(field,edit())
        }
        if (moving) await { masteryLayer.displayed > 0f }
        // ActivityScenario can wait for the entire animation before returning
        // to the test thread. Check the real draw and type on the next UI turn.
        val frame = CountDownLatch(1)
        var draftAtRestore: String? = null
        var playingAtEdit = false
        main {
            if (moving) masteryLayer.viewTreeObserver.addOnDrawListener(object : ViewTreeObserver.OnDrawListener {
                var scheduled = false
                override fun onDraw() {
                    if (scheduled || !masteryLayer.isShown || !masteryLayer.restoring) return
                    scheduled = true
                    masteryLayer.post {
                        masteryLayer.viewTreeObserver.removeOnDrawListener(this)
                        playingAtEdit = masteryLayer.restoring
                        draftAtRestore = edit().text.toString()
                        edit().setText("conse")
                        frame.countDown()
                    }
                }
            })
            hit("撤销上一步")
        }
        if (moving) {
            assertTrue("no reassembly frame", frame.await(6, TimeUnit.SECONDS))
            assertTrue("reassembly must still be playing", playingAtEdit)
            assertEquals("con",draftAtRestore)
        }
        await { vm.busy == null && vm.game?.position?.current == 0 && quiz != null }
        main {
            assertTrue(children(surface).filterIsInstance<MasteryRibbon>().single().contentDescription
                .toString().startsWith("已还原"))
            if (!moving) {
                assertEquals("con",edit().text.toString())
                edit().setText("conse")
            }
            assertFalse(masteryLayer.isShown)
            assertEquals("conse",vm.game!!.position.draft)
            assertTrue(edit().isFocused)
        }
        barrier()
        assertNull(testStore.dao.mark("consequently"))
    }

    @Test fun ordinaryAnswerUndoDoesNotPlayAWordReassembly() {
        open(listOf(Word("apple","苹果"),Word("rain","雨")))
        main {
            edit().setText("apple")
            enterHardware()
        }
        barrier()
        main { hit("撤销上一步") }
        await { vm.busy == null && vm.game?.position?.current == 0 && quiz != null }
        main {
            assertFalse(masteryLayer.isShown)
            assertEquals("apple",edit().text.toString())
        }
    }

    @Test fun masteryDoesNotAskOrStealInputAndDoubleTapIsSafe() {
        open(listOf(Word("apple","苹果"), Word("book","书"), Word("rain","雨")))
        var old = ""
        main {
            val input = edit()
            old = vm.game!!.run.id
            input.setText("app")
            hit("斩")
            hit("斩")
            assertEquals(1, vm.game!!.position.current)
            assertSame(input, edit())
            assertFalse(gameDialog)
            assertTrue(children(surface).filterIsInstance<MasteryRibbon>().single().isShown)
            assertEquals("已掌握 apple", children(surface).filterIsInstance<MasteryRibbon>().single().contentDescription)
            assertTrue(input.hasFocus())
            assertTrue(vm.game!!.earned.isEmpty())
            assertEquals(0, vm.game!!.streak)
        }
        // Wait for a real layout pass. A MATCH_PARENT badge used to displace the entire quiz.
        instrumentation.waitForIdleSync()
        main {
            val ribbon = children(surface).filterIsInstance<MasteryRibbon>().single()
            assertTrue("ribbon must stay in the status row", ribbon.height in dp(24)..dp(30))
            assertTrue("answer must stay on screen", edit().getGlobalVisibleRect(android.graphics.Rect()))
            assertTrue("the question must still have room", children(surface)
                .filterIsInstance<android.widget.ScrollView>().any { it.isShown && it.height > dp(30) })
        }
        barrier()
        assertEquals(Box.MASTER, testStore.dao.mark("apple")!!.group)
        assertNull(testStore.dao.mark("book"))
        assertEquals(0L, testStore.dao.countAttempts())
        main { hit("撤销上一步") }
        await { vm.busy == null && vm.game?.position?.current == 0 && quiz != null }
        main { assertEquals("app", edit().text.toString()) }
        assertNull(testStore.dao.mark("apple"))
        assertEquals("app", testStore.resume(old).position.draft)
    }

    @Test fun finalMasterHasInlineUndoOnReportEvenAfterRotation() {
        open(listOf(Word("apple","苹果")))
        var id = ""
        main {
            id = vm.game!!.run.id
            edit().setText("ap")
            hit("斩")
        }
        await { route.page == Page.REPORT && vm.busy == null }
        assertEquals(Box.MASTER, testStore.dao.mark("apple")!!.group)
        assertNull(testStore.dao.active(Slot.FREE.name))
        assertEquals(0L, testStore.dao.countAttempts())
        scenario.recreate()
        await { route.page == Page.REPORT && vm.busy == null }
        main { hit("撤销这次斩") }
        await { route.page == Page.GAME && quiz != null && vm.busy == null }
        main {
            assertEquals(id,vm.game!!.run.id)
            assertTrue(children(surface).filterIsInstance<MasteryRibbon>().single()
                .contentDescription.toString().startsWith("已还原"))
            assertEquals("ap",edit().text.toString())
            assertEquals(0, vm.game!!.position.current)
            assertEquals(0, vm.game!!.undoCount)
        }
        assertNull(testStore.dao.mark("apple"))
        assertEquals(id, testStore.dao.activeRuns().single().run.id)
        assertEquals(0L, testStore.dao.countAttempts())
    }

    @Test fun previewDoesNotSendEnterToPause() {
        val words = listOf(Word("apple","苹果"),Word("book","书"))
        main { launchGame(Slot.NEW,"预览回车",words,listOf(Mode.SPELL),true) }
        await { route.page == Page.GAME && quiz != null && vm.busy == null }
        instrumentation.sendKeyDownUpSync(KeyEvent.KEYCODE_ENTER)
        SystemClock.sleep(180)
        main {
            assertEquals(Page.GAME,route.page)
            assertEquals(1,vm.game!!.position.current)
        }
        instrumentation.sendKeyDownUpSync(KeyEvent.KEYCODE_ENTER)
        await { vm.game?.position?.current == 2 && edit().isShown }
        main { assertTrue(edit().isFocused) }
        barrier()
        assertEquals(0L,testStore.dao.countAttempts())
    }

    @Test fun clozeHintsDraftPauseRotationAndUndo() {
        val word = Word.custom("overeat","暴食","v.","She [[overeats]].")
        open(listOf(word,Word.custom("eat","吃","v.","I [[eat]].")),listOf(Mode.CLOZE))
        var id = ""
        main {
            id = vm.game!!.run.id
            edit().onEditorAction(EditorInfo.IME_ACTION_DONE)
            assertEquals(1,vm.game!!.position.hint)
        }
        SystemClock.sleep(140)
        main {
            enterHardware()
            assertEquals(2,vm.game!!.position.hint)
            edit().setText("overe")
            hit("暂停并保存")
        }
        await { route.page == Page.HOME && vm.busy == null }
        assertEquals(0L,testStore.dao.countAttempts())
        main { resumeGame(id) }
        await { route.page == Page.GAME && vm.busy == null }
        main {
            assertEquals(2,vm.game!!.position.hint)
            assertEquals("overe",edit().text.toString())
            edit().setText("overeat")
            enterHardware()
            assertTrue(vm.game!!.position.feedback)
            hit("撤销上一步")
            // Simulate the late lifecycle checkpoint while still waiting for the undo.
            vm.checkpoint(true)
        }
        scenario.recreate()
        await { vm.busy == null && vm.game?.position?.feedback == false }
        barrier()
        val snapshot = testStore.resume(id)
        assertEquals(0,snapshot.position.current)
        assertEquals("overeat",snapshot.position.draft)
        assertEquals(0,snapshot.position.attempted.cardinality())
        assertEquals(0L,testStore.dao.countAttempts())
        val file = testStore.archive.checkpoint("manual")
        assertEquals(1,testStore.archive.inspect(file).active)
    }

    @Test fun clozeOnlyPreviewCoversAllUnitSixPartTwoWords() {
        main {
            vm.options(o.copy(units = setOf("book3\u001funit6-2"), freeModes = listOf(Mode.CLOZE)))
            openFree()
            val labels = children(surface).filterIsInstance<TextView>().map { it.text.toString() }.toList()
            assertTrue("本轮覆盖 48 词" in labels)
            assertTrue("例句填空 27 词 · 补拼写 21 词" in labels)
            hit("保存并开始 · 48 词")
        }
        await { route.page == Page.GAME && quiz != null && vm.busy == null }
        main {
            val g = vm.game!!
            assertEquals(48, g.run.words)
            assertEquals(48, g.run.questions)
            assertEquals(21, g.deck.tasks.count { it.mode == Mode.SPELL })
            assertEquals(27, g.deck.tasks.count { it.mode == Mode.CLOZE })
            assertEquals(books.byChapter.getValue("book3\u001funit6-2").words.map { it.id }, g.deck.ids)
            assertEquals(listOf(Mode.CLOZE), o.freeModes)
        }
        barrier()
        assertEquals(0L, testStore.dao.countAttempts())
    }

    private fun KryActivity.selectMedicalUnit() {
        vm.draft = o.copy(units = setOf("book3\u001funit6-2"), freeModes = listOf(Mode.CLOZE))
        render()
        hit("保存并开始 · 48 词")
    }

    @Test fun freeCancelRetainsDraftAndConfirmedReplacementIsTheOnlyResumableRound() {
        open(listOf(Word("apple","苹果"),Word("book","书")))
        var old = ""
        main {
            old = vm.game!!.run.id
            edit().setText("ap")
            hit("暂停并保存")
        }
        await { route.page == Page.HOME && vm.busy == null }
        val before = testStore.overview().options
        await { children(surface).any { it.contentDescription == "练习设置" && it.isLaidOut } }
        main {
            val views = children(surface).toList()
            val pencil = views.first { it.contentDescription == "练习设置" }
            assertTrue(pencil.width >= dp(48) && pencil.height >= dp(48))
            fun titleTop(title: String): Int {
                val text = views.filterIsInstance<TextView>().first { it.text.toString() == title }
                return IntArray(2).also { text.getLocationOnScreen(it) }[1]
            }
            assertEquals(titleTop("错题复习"), titleTop("自由练习"))
            hit("练习设置")
            selectMedicalUnit()
        }
        await { freeConfirmation?.isShowing == true }
        main {
            val prompt = freeConfirmation!!
            val info = prompt.findViewById<TextView>(android.R.id.message).text.toString()
            assertTrue(info.contains("已答 0 / 2 题") && info.contains("不计正确率"))
            assertTrue(info.contains("48 词、48 题"))
            prompt.getButton(android.content.DialogInterface.BUTTON_NEGATIVE).performClick()
        }
        await { freeConfirmation == null && route.page == Page.FREE && vm.busy == null }
        barrier()
        assertEquals(before, testStore.overview().options)
        assertEquals("ap", testStore.resume(old).position.draft)
        assertEquals(old, testStore.dao.activeRuns().single().run.id)
        main {
            assertEquals(setOf("book3\u001funit6-2"), vm.draft.units)
            hit("保存并开始 · 48 词")
        }
        await { freeConfirmation?.isShowing == true }
        main { freeConfirmation!!.getButton(android.content.DialogInterface.BUTTON_POSITIVE).performClick() }
        await { route.page == Page.GAME && quiz != null && vm.busy == null }
        barrier()
        val next = testStore.dao.activeRuns().single().run
        assertNotEquals(old, next.id)
        assertEquals(48, next.questions)
        assertTrue(testStore.dao.run(old)!!.early)
        assertNull(testStore.dao.front(old))
        assertEquals(0L, testStore.dao.countAttempts())
        assertEquals(setOf("book3\u001funit6-2"), testStore.overview().options.units)
        scenario.recreate()
        await { quiz != null && vm.game?.run?.id == next.id && vm.game?.position?.current == 0 }
        main { assertEquals(21, vm.game!!.deck.tasks.count { it.mode == Mode.SPELL }) }
    }

    @Test fun rotationAndSaveOnlyNeverFinishAnAnsweredFreeRound() {
        open(listOf(Word("apple","苹果"),Word("book","书")))
        var old = ""
        main {
            old = vm.game!!.run.id
            edit().setText("apple")
            enterHardware()
            edit().setText("bo")
            pauseGame(editFree = true)
        }
        await { route.page == Page.FREE && vm.busy == null }
        main { selectMedicalUnit() }
        await { freeConfirmation?.isShowing == true }
        main {
            val info = freeConfirmation!!.findViewById<TextView>(android.R.id.message).text.toString()
            assertTrue(info.contains("已答 1 / 2 题") && info.contains("首答正确率 100%"))
        }
        scenario.recreate()
        await { freeConfirmation == null && route.page == Page.FREE && vm.busy == null }
        main { hit("仅保存") }
        await { route.page == Page.HOME && vm.busy == null }
        barrier()
        val dashboard = testStore.overview()
        assertEquals(setOf("book3\u001funit6-2"), dashboard.options.units)
        assertEquals(old, dashboard.active.single().run.id)
        assertEquals(1L, testStore.dao.countAttempts())
        main { hit("练习设置"); hit("继续上轮 · 剩余 1 项") }
        await { route.page == Page.GAME && vm.busy == null && quiz != null }
        main {
            val g = vm.game!!
            assertEquals(old, g.run.id)
            assertEquals(2, g.deck.total)
            assertEquals(1, g.position.current)
            assertEquals("bo", edit().text.toString())
        }
    }

    @Test fun catchUpButtonPreservesPausedFreeRoundAndNormalModes() {
        open(listOf(Word("old", "旧"), Word("next", "下一个")))
        var original = ""
        main {
            original = vm.game!!.run.id
            edit().setText("ol")
            pauseGame()
        }
        await { route.page == Page.HOME && vm.busy == null }
        main {
            val range = books.range("book3\u001funit5-1", "book3\u001funit7-2")
            vm.options(o.copy(units = range, freeModes = listOf(Mode.CLOZE)))
            openFree()
            hit("只补缺例句的词 · 48 词")
        }
        await { route.page == Page.GAME && quiz != null && vm.busy == null }
        main {
            val g = vm.game!!
            assertEquals(Slot.DRILL, g.run.kind)
            assertEquals(48, g.deck.total)
            assertTrue(g.deck.tasks.all { it.mode == Mode.SPELL })
            assertTrue(g.deck.words.none { it.hasCloze })
            assertEquals(listOf(Mode.CLOZE), o.freeModes)
        }
        barrier()
        assertEquals(original, testStore.dao.active(Slot.FREE.name)!!.id)
        assertEquals("ol", testStore.resume(original).position.draft)
        assertEquals(listOf(Mode.CLOZE), testStore.overview().options.freeModes)
        assertEquals(0L, testStore.dao.countAttempts())
    }

    @Test fun crossBookSelectionAndGuideLeaveHistoryClean() {
        main {
            startGuide()
            edit().setText("overeats")
            edit().onEditorAction(EditorInfo.IME_ACTION_DONE)
            assertTrue(vm.guideReady)
            hit("下一步")
            edit().setText("as far as I'm concerned")
            edit().onEditorAction(EditorInfo.IME_ACTION_DONE)
            assertTrue(vm.guideReady)
            hit("下一步"); hit("演示暂停"); hit("演示收藏")
            assertTrue(vm.guideStar)
            hit("下一步"); hit("book2 · unit8-2"); hit("book3 · unit1-2")
            assertEquals(3,vm.guideRange.size)
            hit("完成教程")
            hit("自由练习"); hit("跨书选择范围")
            hit("清空全部"); hit("连续选择"); hit("unit8-1")
            hit("book3  0/16"); hit("unit1-2"); hit("完成")
            assertEquals(4,vm.draft.units.size)
            assertEquals(2,vm.draft.units.map { it.substringBefore('\u001f') }.distinct().size)
            hit("仅保存")
            assertEquals(4,o.units.size)
        }
        barrier()
        assertTrue(testStore.dao.clips().isEmpty())
        assertEquals(0L,testStore.dao.countAttempts())
        assertTrue(testStore.dao.activeRuns().isEmpty())
    }

    @Test fun uiSubmissionToFollowingDraw() {
        val n = InstrumentationRegistry.getArguments().getString("uiSamples")?.toIntOrNull()?.coerceIn(50,1000) ?: 75
        val words = List(n+9) { Word("term$it","测量词条 $it") }
        open(words)
        SystemClock.sleep(450)
        val latency = mutableListOf<Long>()
        for (i in 0 until n+8) {
            val gate = CountDownLatch(1)
            var elapsed = 0L
            main {
                val input = edit()
                input.setText("term$i")
                val tree = surface.viewTreeObserver
                var submitted = 0L
                val handler = object : ViewTreeObserver.OnDrawListener {
                    var sent = false
                    override fun onDraw() {
                        if (sent || submitted == 0L) return
                        sent = true
                        elapsed = SystemClock.elapsedRealtimeNanos() - submitted
                        surface.post {
                            if (tree.isAlive) tree.removeOnDrawListener(this)
                            gate.countDown()
                        }
                    }
                }
                tree.addOnDrawListener(handler)
                submitted = SystemClock.elapsedRealtimeNanos()
                input.onEditorAction(EditorInfo.IME_ACTION_DONE)
                assertEquals(i+1,vm.game!!.position.current)
                assertSame(input,edit())
            }
            assertTrue(gate.await(3,TimeUnit.SECONDS))
            if (i >= 8) latency.add(elapsed / 1000L)
        }
        barrier()
        assertEquals((n+8).toLong(),testStore.dao.countAttempts())
        val sorted = latency.sorted()
        fun at(p: Double) = sorted[kotlin.math.ceil(n * p).toInt()-1]
        Log.i("KryAppTest","submit to draw (us), n=$n median=${at(.5)} p95=${at(.95)} p99=${at(.99)} max=${sorted.last()}")
    }
}
