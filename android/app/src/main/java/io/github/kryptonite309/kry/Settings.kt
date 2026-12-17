package io.github.kryptonite309.kry

import android.view.Gravity
import android.view.KeyEvent
import android.view.inputmethod.EditorInfo
import android.widget.ScrollView
import android.widget.TextView
import android.text.method.LinkMovementMethod

fun KryActivity.settings(c: Stack) = with(c) {
    card(0) {
        item("每日学习","目标 ${o.goal} 词 · 新词分配与题型",I.TARGET) { openDaily() }
        line(50)
        item("自由练习","跨书范围、题型与错题重练",I.RANDOM) { openFree() }
        line(50)
        item("答题与归档",glyph=I.CHECK) { go(Page.GRADING) }
    }
    gap(13)
    card(0) {
        item("离线朗读",glyph=I.AUDIO,value = if (o.british) "英音" else "美音") { go(Page.AUDIO) }
        line(50)
        item("外观",glyph=I.PALETTE,value=o.tone.label) { go(Page.APPEAR) }
    }
    gap(13)
    card(0) {
        item("词书管理与导入",glyph=I.BOOK,value="${books.books.size} 本") { go(Page.BOOKS) }
        line(50)
        item("备份与恢复",glyph=I.SAVE) { openBackup() }
    }
    gap(13)
    card(0) {
        item("新手练习",glyph=I.HINT,value=if (o.tutorial in 1..4) "继续" else "试做两题") { startGuide() }
        line(50)
        item("关于大英默写器",glyph=I.INFO,value="v1.1.1") { go(Page.ABOUT) }
    }
    gap(20)
    label("学习记录仅保存在这台设备上",13,p.dim,center=true)
}

fun KryActivity.gradingPage(c: Stack) = with(c) {
    heading("答案判定")
    card(0) {
        toggle("词组宽松判定","接受斜线备选、可省成分、代词和部分标点差异。例句保留实际词形。",!o.strict) {
            vm.options(o.copy(strict = !it))
        }
        line(15)
        toggle("接受自定义答案","可在单词详情添加写法，同时接受单词的斜线拼法。",o.fuzzy) { vm.options(o.copy(fuzzy=it)) }
        line(15)
        toggle("例句先提示首字母","关闭后空按回车直接显示中文释义。",o.initial) { vm.options(o.copy(initial=it)) }
        line(15)
        toggle("触感反馈","遵循系统触感设置。",o.haptic) { vm.options(o.copy(haptic=it)) }
    }
    heading("错题归档")
    card(0) {
        toggle("自动整理错题","答错加入错题本，不会自动移入已掌握。",o.saveErrors) { vm.options(o.copy(saveErrors=it)); render(true) }
        if (o.saveErrors) {
            line(15)
            item("列为易错","按累计答错次数计算。",value="${o.wrongThreshold} 次") {
                number("累计答错几次列为易错",o.wrongThreshold,1..10) { vm.options(o.copy(wrongThreshold=it)); render(true) }
            }
            line(15)
            item("移出错题与易错本","连续答对后移出，0 表示手动移出。",value=if(o.removeAfter==0) "手动" else "${o.removeAfter} 次") {
                number("连续答对几次移出",o.removeAfter,0..20) { vm.options(o.copy(removeAfter=it)); render(true) }
            }
        }
    }
    gap(12)
    note("只有手动选择「斩」或修改归属才会进入已掌握。练习中不会把输入的任何单个字母当成快捷键。")
}

fun KryActivity.audioPage(c: Stack) = with(c) {
    heading("内置发音")
    pills(listOf("美音 · Heart","英音 · Emma"),if (o.british) 1 else 0) {
        speech.stop()
        vm.options(o.copy(british = it == 1)); render(true)
    }
    gap(13)
    card {
        slider("语速",o.speed,55,150,5) { vm.options(o.copy(speed=it)) }
        slider("每次朗读",o.repeats,1,3,1," 遍") { vm.options(o.copy(repeats=it)) }
        slider("重复间隔",o.gap,200,2000,50," 毫秒") { vm.options(o.copy(gap=it)) }
        gap(6)
        button("试听  ·  entrepreneur",glyph=I.AUDIO) { play("entrepreneur") }
        gap(8)
        button("试听词组  ·  dive into",false,I.AUDIO) { play("dive into / in") }
    }
    gap(15)
    card(0) {
        toggle("预览新词时朗读",checked=o.autoPreview) { vm.options(o.copy(autoPreview=it)) }
        line(15)
        toggle("答对后朗读","下一题是听写时，优先播放下一题。",o.soundOnCorrect) { vm.options(o.copy(soundOnCorrect=it)) }
    }
    gap(14)
    note("两个口音均已随安装包提供。含有备选写法的词条会选一种自然读法。自导词优先复用内置发音，其余需本机已安装离线英语语音。听写时可在右上角将未作答的题改为拼写。")
    speech.prepare(listOf("entrepreneur", "dive into / in"),o.british)
}

fun KryActivity.about(c: Stack) = with(c) {
    card {
        label("大英默写器",24,bold=true)
        gap(6)
        note("KRY 增强版   /   Android 1.1.1")
        gap(16)
        note("内置 book2 与 book3 共 32 个单元，合并后 1,544 个词条。学习、判题、统计和内置发音均可离线使用。")
    }
    heading("本机数据")
    card {
        label("应用不申请联网权限，不使用账号，也不与 Windows 同步。系统文件选择器中由你选定文件的保存位置，建议使用本机文件夹。卸载或清除存储前请先导出备份。",15)
    }
    heading("来源与鸣谢")
    card {
        label("感谢 Lucent-Snow 的 ZJU 大英默写器，以及 e 志大英默写器的开发与维护者。此版本为独立增强版，与原项目没有官方关联。词书仅供学习交流使用。",15)
        gap(12)
        note("内置语音由 Kokoro v1.0 合成，美音 af_heart、英音 bf_emma。语音模型不随安装包分发。")
        gap(10)
        link("查看离线来源与许可") {
            val text = assets.open("notices.txt").bufferedReader().use { it.readText() }
            val view = ScrollView(a).apply {
                addView(TextView(a).apply {
                    pad(19,12)
                    this.text = text
                    textSize = 13f
                    setTextColor(p.ink)
                    setTextIsSelectable(true)
                })
            }
            dialog().setTitle("来源与许可").setView(view).setPositiveButton("关闭",null).show()
        }
    }
}

fun KryActivity.startGuide() {
    vm.welcome = false
    vm.sheetStep = o.tutorial.takeIf { it in 1..4 } ?: 1
    vm.guideDraft = ""; vm.guideResult = ""; vm.guideReady = false; vm.guideStar = false
    vm.guideRange = emptySet()
    vm.options(o.copy(tutorial = vm.sheetStep))
    go(Page.GUIDE)
}
fun KryActivity.exitGuide(completed: Boolean) {
    vm.options(o.copy(tutorial = if (completed) 9 else vm.sheetStep))
    vm.pop()
    render()
    if (completed) tip("新手练习已完成，随时可从设置重做")
}

fun KryActivity.guide(c: Stack) = with(c) {
    val step = vm.sheetStep
    fun next() {
        if (step == 4) { exitGuide(true); return }
        vm.sheetStep++
        vm.options(o.copy(tutorial = vm.sheetStep))
        vm.guideDraft = ""; vm.guideResult = ""; vm.guideReady = false
        render()
    }
    track(p.ink,step / 4f)
    gap(14)
    label("第 $step / 4 步   ·   演示不计入学习记录",13,p.dim)
    gap(20)
    if (step <= 2) {
        val first = step == 1
        val head = if (first) "overeat" else "as far as sb. is concerned"
        val target = if (first) "overeats" else "as far as I'm concerned"
        label(if (first) "看清句子需要的词形" else "试试词组的自然写法",21,bold=true)
        gap(14)
        card {
            if (first) {
                label("She often ________ when she is nervous.",22,bold=true)
                gap(12)
                note("overeat 意为吃得过多。主语是 she，试着填入第三人称单数形式。")
            } else {
                label("就我而言",22,bold=true)
                gap(12)
                note("词条为 as far as sb. is concerned。宽松判定可以把人称换成 I，也支持 I'm。")
            }
            gap(13)
            val demo = entry("输入答案",vm.guideDraft) { vm.guideDraft = it }
            val result = label(vm.guideResult,15,if (vm.guideReady) p.good else p.bad)
            result.pad(0,10)
            fun submit() {
                val answer = vm.guideDraft
                val correct = Answers.correct(head,answer,if (first) target else null,strict=false,fuzzy=false)
                vm.guideReady = correct
                vm.guideResult = when {
                    correct -> "✓  回答正确，正式练习会自动进下一题。"
                    answer.isBlank() -> "提示 · 试着输入 $target"
                    else -> "×  再试一次，参考答案为 $target。"
                }
                result.text = vm.guideResult
                result.tint(if (correct) p.good else p.bad)
                if (correct) hideKeyboard()
            }
            demo.setOnEditorActionListener { _, action, event ->
                if (event == null && action == EditorInfo.IME_ACTION_DONE || event?.action == KeyEvent.ACTION_DOWN) submit()
                true
            }
            button("检查答案",true,I.CHECK) { submit() }
        }
        gap(12)
        note(if (first) "正式练习中，空按回车会给提示。答错后，确认订正再继续。"
        else "错题默认排到列表末尾。自由练习里还可选择立即重练或本轮不重练。")
    } else if (step == 3) {
        label("暂停与收藏",22,bold=true)
        gap(14)
        card {
            row {
                icon(I.PAUSE,area=47,title="演示暂停") { vm.guideReady = !vm.guideReady; render() }
                label("entrepreneur",18,bold=true,weight=1f)
                icon(I.STAR,area=47,title="演示收藏") { vm.guideStar = !vm.guideStar; render() }.filled = vm.guideStar
            }
            gap(12)
            label(if (vm.guideReady) "已暂停 · 正式练习会保留当前题和草稿。" else "点左侧暂停，再点一次继续。",15)
            gap(9)
            note(if (vm.guideStar) "已点亮星标。演示不会写进收藏夹。" else "点右侧星标收藏，正式练习里可再点一次选择收藏夹。")
        }
        gap(14)
        note("点「斩」后，字母会被连斩成碎片，本轮不再重复该词。可直接输入下一题。误点时按右上角撤销，碎片会重新拼合。最后一词可在结算页撤销。")
    } else {
        label("把两册连起来练",22,bold=true)
        gap(14)
        note("点 book2 的最后一个单元，再点 book3 的第二个单元。中间的单元会一起选中。")
        gap(14)
        val items = listOf("book2 · unit8-2","book3 · unit1-1","book3 · unit1-2")
        items.forEachIndexed { i,title ->
            pill(title,i in vm.guideRange) {
                vm.guideRange = if (vm.guideRange.size != 1) setOf(i)
                else (minOf(vm.guideRange.first(),i)..maxOf(vm.guideRange.first(),i)).toSet()
                render()
            }
            gap(7)
        }
        if (vm.guideRange.size == 3) label("✓  已跨书选中 3 个单元",15,p.good,true)
        gap(10)
        note("在「自由练习」跨书选好单元，点「保存并开始」。有未完成题单时，确认结算才会开新一轮。「仅保存」保留上轮进度。")
        gap(8)
        note("只选例句填空时，缺少有效例句的词会自动补拼写。想单独补漏，可点「只补缺例句的词」。")
    }
    gap(19)
    button(if (step == 4) "完成教程" else "下一步",false,I.NEXT) { next() }
    link("稍后继续") { exitGuide(false) }
}
