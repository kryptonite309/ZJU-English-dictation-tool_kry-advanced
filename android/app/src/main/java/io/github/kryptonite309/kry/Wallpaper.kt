package io.github.kryptonite309.kry

import android.graphics.*
import androidx.exifinterface.media.ExifInterface
import android.net.Uri
import android.view.Gravity
import android.view.View
import android.widget.FrameLayout
import android.widget.ImageView
import android.widget.SeekBar
import java.io.ByteArrayOutputStream
import java.io.File

fun Stack.slider(title: String, value: Int, low: Int, high: Int, step: Int = 1, suffix: String = "%",
                 update: (Int) -> Unit) {
    val label = label("$title   $value$suffix",14,p.dim)
    add(SeekBar(a).apply {
        contentDescription = title
        max = (high-low) / step
        progress = (value-low) / step
        val ink = android.content.res.ColorStateList.valueOf(p.ink)
        thumbTintList = ink
        progressTintList = ink
        progressBackgroundTintList = android.content.res.ColorStateList.valueOf(p.stroke)
        setOnSeekBarChangeListener(object : SeekBar.OnSeekBarChangeListener {
            override fun onStartTrackingTouch(bar: SeekBar) = Unit
            override fun onStopTrackingTouch(bar: SeekBar) = Unit
            override fun onProgressChanged(bar: SeekBar, progress: Int, fromUser: Boolean) {
                val new = low + step * progress
                label.text = a.getString(R.string.slider_title,title,new,suffix)
                if (fromUser) update(new)
            }
        })
    },FULL,44)
}

private fun decodePhoto(file: File): Bitmap {
    val bounds = BitmapFactory.Options().apply { inJustDecodeBounds = true }
    BitmapFactory.decodeFile(file.path,bounds)
    require(bounds.outHeight in 1..40000 && bounds.outWidth in 1..40000 &&
        bounds.outMimeType in setOf("image/jpeg","image/png","image/webp","image/heic","image/heif","image/avif")) {
        "请选择本机支持的静态照片"
    }
    var sample = 1
    while (maxOf(bounds.outWidth,bounds.outHeight) > 2560 * sample) sample *= 2
    val bitmap = requireNotNull(BitmapFactory.decodeFile(file.path,BitmapFactory.Options().apply {
        inSampleSize = sample
        inPreferredConfig = Bitmap.Config.ARGB_8888
    })) { "无法解码图片" }
    val orientation = runCatching {
        ExifInterface(file.path).getAttributeInt(ExifInterface.TAG_ORIENTATION,1)
    }.getOrDefault(1)
    if (orientation !in 2..8) return bitmap
    val matrix = Matrix()
    when (orientation) {
        2 -> matrix.setScale(-1f,1f)
        3 -> matrix.setRotate(180f)
        4 -> matrix.setScale(1f,-1f)
        5 -> { matrix.setRotate(90f); matrix.postScale(-1f,1f) }
        6 -> matrix.setRotate(90f)
        7 -> { matrix.setRotate(-90f); matrix.postScale(-1f,1f) }
        8 -> matrix.setRotate(-90f)
    }
    return Bitmap.createBitmap(bitmap,0,0,bitmap.width,bitmap.height,matrix,true).also {
        if (it !== bitmap) bitmap.recycle()
    }
}
fun KryActivity.loadPicture(uri: Uri) {
    val resolver = applicationContext.contentResolver
    val dir = cacheDir
    vm.work("正在打开图片",{
        val temp = File.createTempFile("wall-",".img",dir)
        try {
            resolver.openUserInput(uri).use { it.limitToFile(temp,32L*1024*1024) }
            decodePhoto(temp)
        } finally { temp.delete() }
    }) {
        vm.pendingImage = it
        vm.wallScale = 100; vm.wallX = 50; vm.wallY = 50
        go(Page.WALL,vm.imageTarget)
    }
}

fun KryActivity.appearance(c: Stack) = with(c) {
    heading("明暗")
    pills(Tone.entries.map { it.label },o.tone.ordinal) { vm.options(o.copy(tone=Tone.entries[it])); render(true) }
    heading("答题显示")
    card {
        slider("题目字号",o.textScale,85,145,5) { vm.options(o.copy(textScale=it)) }
        toggle("紧凑布局","缩短间距，为例句多留空间。",o.compact) { vm.options(o.copy(compact=it)) }
    }
    heading("静态背景")
    card(0) {
        listOf("home" to "学习首页","quiz" to "答题页面").forEachIndexed { i,(target,title) ->
            if (i > 0) line(15)
            val has = "wall/$target" in data.walls
            item(title,if (has) "已使用本机图片" else "默认纯色",I.PALETTE) {
                fun pick() {
                    vm.imageTarget = target
                    picture.launch(arrayOf("image/*"))
                }
                if (!has) pick() else choose(title,listOf("更换图片","恢复纯色")) { which ->
                    if (which == 0) pick() else change("已恢复纯色") { dao.deleteChunks("wall/$target") }
                }
            }
        }
    }
    gap(10)
    note("照片会在本机缩放和裁切，再存入应用。首页和答题页可分别设置，切换横竖屏时自动居中裁切。")
    gap(19)
    button("恢复默认外观",false,I.RETRY) {
        confirm("恢复默认外观？","移除两张自定义背景，恢复跟随系统和默认字号。不会删除相册原图。","恢复") {
            val updated = o.copy(tone=Tone.AUTO,textScale=100,compact=false,homeShade=65,quizShade=83)
            change("已恢复外观") {
                atomic { dao.deleteChunks("wall/home"); dao.deleteChunks("wall/quiz"); saveOptions(updated) }
            }
        }
    }
}

private fun cropRect(image: Bitmap, ratio: Float, scale: Int, x: Int, y: Int): Rect {
    val width = (minOf(image.width.toFloat(),image.height * ratio) * 100 / scale).toInt().coerceIn(1,image.width)
    val height = (width / ratio).toInt().coerceIn(1,image.height)
    val left = (image.width - width) * x / 100
    val top = (image.height - height) * y / 100
    return Rect(left,top,left + width,top + height)
}
fun KryActivity.cropPage(c: Stack) = with(c) {
    val original = vm.pendingImage ?: return@with
    val home = route.arg == "home"
    var shade = if (home) o.homeShade else o.quizShade
    val ratio = resources.displayMetrics.widthPixels.toFloat() / resources.displayMetrics.heightPixels
    val height = if (ratio < 1f) 297 else 166
    val width = (height * ratio).toInt().coerceAtMost(resources.configuration.screenWidthDp - 2*gutter)
    val img = ImageView(a).apply { setImageBitmap(original); scaleType = ImageView.ScaleType.MATRIX }
    val veil = View(a)
    val frame = add(FrameLayout(a).apply {
        addView(img,FrameLayout.LayoutParams(FULL,FULL))
        addView(veil,FrameLayout.LayoutParams(FULL,FULL))
        addView(Stack(a).apply {
            gravity = Gravity.CENTER
            label(if (home) "今日目标" else "企业家",17,p.ink,true,center=true)
            gap(7)
            label(if (home) "12 / 20 词" else "写出对应的英文单词",12,p.dim,center=true)
        },FrameLayout.LayoutParams(FULL,FULL))
        clipToOutline = true
        background = shape(p.panel,a.dp(16))
    },width,height)
    (frame.layoutParams as android.widget.LinearLayout.LayoutParams).gravity = Gravity.CENTER_HORIZONTAL
    fun refreshPreview() {
        val rect = cropRect(original,ratio,vm.wallScale,vm.wallX,vm.wallY)
        img.imageMatrix = Matrix().apply { setRectToRect(RectF(rect),RectF(0f,0f,img.width.toFloat(),img.height.toFloat()),Matrix.ScaleToFit.FILL) }
        veil.setBackgroundColor(alpha(p.paper,shade))
    }
    img.post { refreshPreview() }
    gap(13)
    card(14) {
        slider("缩放",vm.wallScale,100,250,5) { vm.wallScale = it; refreshPreview() }
        slider("横向位置",vm.wallX,0,100) { vm.wallX = it; refreshPreview() }
        slider("纵向位置",vm.wallY,0,100) { vm.wallY = it; refreshPreview() }
        slider("文字保护遮罩",shade,if (home) 35 else 50,95) { shade = it; refreshPreview() }
    }
    gap(12)
    button(if (home) "应用到学习首页" else "应用到答题页") {
        val rect = cropRect(original,ratio,vm.wallScale,vm.wallX,vm.wallY)
        if (rect.width() > 2560 || rect.height() > 2560) { a.tip("请提高缩放比例以缩小裁切范围"); return@button }
        val options = if (home) o.copy(homeShade=shade) else o.copy(quizShade=shade)
        val owner = if (home) "wall/home" else "wall/quiz"
        vm.work("正在保存背景",{
            val cropped = Bitmap.createBitmap(original,rect.left,rect.top,rect.width(),rect.height())
            val bytes = ByteArrayOutputStream().use { out ->
                check(cropped.compress(Bitmap.CompressFormat.JPEG,88,out)) { "图片压缩失败" }
                out.toByteArray()
            }
            if (cropped !== original) cropped.recycle()
            require(bytes.size <= 4 * 1024 * 1024) { "图片过大，请换一张照片" }
            atomic { dao.putBinary(owner,bytes); saveOptions(options) }
            overview()
        }) {
            vm.dashboard = it
            vm.pendingImage = null
            back()
            tip("背景已更新")
        }
    }
}
