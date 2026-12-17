# 大英默写器 KRY 增强版 · Android 1.1.1

原生 Kotlin 和 Android Views，最低 Android 8.0（API 26），目标 API 36。手机和平板使用同一个 APK。Android 端独立保存，程序不申请联网权限，不读取 Windows 存档。系统文件选择器可自行选择本机目录。

[下载签名 APK](https://github.com/kryptonite309/ZJU-English-dictation-tool_kry-advanced/releases/download/v2.2.2/KRY-Dictation-Android-v1.1.1.apk) · [核对 SHA-256](https://github.com/kryptonite309/ZJU-English-dictation-tool_kry-advanced/releases/download/v2.2.2/SHA256SUMS.txt) · [双端更新说明](../RELEASE_NOTES_v2.2.2.md)

升级前先导出完整备份。使用同一签名的旧版可以直接安装新版，请保留旧应用和它的数据。Windows 与手机各存一份进度。

## 先试一轮

- 首页点「试做两题」进入演示。先试填 `overeats`，再用自己的写法完成词组。演示不会产生作答记录或真实收藏。
- 新词按计划先预览，再按设定顺序出题。首页的继续按钮会回到最近未完成的一轮，每个模块仍可单独继续。
- 进入「自由练习 → 跨书选择范围」。点「清空全部」和「连续选择」，点 `book2 · unit8-1`，切到 `book3` 点 `unit1-2`，再点「确定范围」。未排除已掌握且没有其他过滤时，四个单元为 182 词。
- 选好范围后点「保存并开始」即可进入第一题。已有自由练习时，点首页自由练习卡右上角的铅笔，或在练习中点「… → 练习设置」。点卡片本身仍然可以续练。
- 同时只保留一份普通自由练习题单。点「保存并开始」会先列出上轮已答题数、首答正确率与新一轮的词数和题数。只有选「结算并开始」才会换题单，未答不记错，零作答不计正确率。点「返回设置」保留当前勾选和上轮草稿。「仅保存」把选项留给下一轮。需要回到暂停的题目时点「继续上轮」。
- 自由练习会显示本轮覆盖词数和自动补拼写的词数。只选例句填空时，缺少有效填空的词自动改练拼写。若已选听写或拼写，不会给同一个词重复补题。点「只补缺例句的词」可针对所选范围单练，不会替换暂停的自由练习。升级后恢复旧题单仍按原顺序，重新开始的一轮才会使用新规则。
- 空回车给提示，有文字才判题。答对直接进入下一题。答错先查看自己的答案和差异，再按回车确认。自由练习默认把原题排到末尾，也可以立即重练或只练一次。
- 点左上角暂停，右上角可以撤销、收藏或提前结算。跳过与「斩」是单独的操作，字母 `a` 始终作为文本处理。只有手工指定才会进入已掌握。
- 点「斩」后，题面中央会有 11 道刀光切开字形。下一题已经可以输入，打字会立即收起动效，键盘保持可用。无需逐词确认，连续双击有保护。打开振动反馈后会有触感，关闭系统动画时仅显示静态提示。
- 撤销斩词时，散开的字母沿原轨迹拼合。动画没播完就撤销，碎片从当前画面返回。撤销普通答案不会误播还原。
- 误点后按右上方的撤销箭头。若斩掉最后一词，请在当前结算页点「撤销这次斩」。会恢复原题、输入草稿与原归属，也可继续撤回前面的操作。离开结算页后可在单词本修改归属。
- 统计使用本机 04:01 分日。同一天答对同一词仅计一次，订正也计入目标。首答正确率只看实际作答的每道题的第一次提交。

## 保存、迁移和恢复

建议在升级或卸载前进入「设置 → 备份与恢复 → 导出完整备份」，将 `.krybak` 文件放在应用目录以外。Android 备份未加密，包含自建词库、学习与作答记录、进行中题目、草稿、设置、收藏、外观和背景。请勿作为错误报告的公开附件。

恢复前检查备份的 SHA-256、版本、列和业务数据。确认后先写入可验证的安全快照，再用单个事务替换数据。自动、手动、恢复前的本地留存分别为最近 7 个学习日、5 份和 3 份。系统清除应用存储或卸载会清除这些本地文件。只导出词表 CSV 无法恢复学习记录。手机和 Windows 两端使用不同的存档格式。

## 词书和语音

- 内置 book2、book3 共 32 单元，单元内去重后 1,551 条，全局合并得 1,544 个不同词条。转制时修正三行已核对的原始列错位，保留词条标识。单元中共有 1,489 道可用填空。
- 「单词本 → 词书管理」可以导入 TXT、CSV、TSV 或 XLSX。使用英文、中文、词性和例句四列，前两列必需。例句可写 `She [[overeats]] when nervous.`。同一单元内合并重复词，不能覆盖内置书或已有单元。
- 单次导入最多 8 MiB、10,000 个数据行、32 列、每格 8,192 字符。XLSX 取首个可见工作表并跳过公式行。除单文件限制，还按本机应用堆容量预留词库空间，超过安全预算时整批拒绝写入。
- 两套离线合成语音使用 [Kokoro v1.0](https://huggingface.co/hexgrad/Kokoro-82M) 的 [af_heart 与 bf_emma](https://huggingface.co/hexgrad/Kokoro-82M/blob/main/VOICES.md)。导入新词没有内置录音时，使用设备已安装的离线英语语音。无可用音色时会提示，未作答的听写题可临时切为拼写。
- 词书、词性、语音和运行库的来源见 [离线声明](app/src/main/assets/notices.txt)。个人本地学习版，不代表原项目。请勿将现有词书视作已经取得公开分发授权。

## 构建

在本目录使用 JDK 17、Android SDK Platform 36、Build Tools 35.0.0、Gradle 8.13。仓库附带 Gradle Wrapper 与打包后的离线资产，日常构建不需要 Python、.NET 或语音模型。首次构建需要准备 SDK、Gradle 和依赖缓存。

```powershell
.\gradlew.bat :app:testDebugUnitTest :app:lintDebug :app:assembleDebug :app:assembleDebugAndroidTest
```

Unix 使用 `./gradlew`。Windows 在包含中文的目录下请保持 JVM 和系统的命令行文件编码一致。调试包的应用 ID 带 `.debug` 后缀，与签名包分开。开发调试请使用专用模拟器。

```powershell
adb -s emulator-5554 install -r app/build/outputs/apk/debug/app-debug.apk
adb -s emulator-5554 install -r app/build/outputs/apk/androidTest/debug/app-debug-androidTest.apk
adb -s emulator-5554 shell am instrument -w io.github.kryptonite309.kry.debug.test/androidx.test.runner.AndroidJUnitRunner
```

将示例序号换成 `adb devices` 里自己的测试模拟器。完整音频逐段解码在 `am instrument -w` 后增加 `-e allVoices true -e class io.github.kryptonite309.kry.SpeechPackTest`。测量连续千题到界面绘制耗时则加 `-e uiSamples 1000 -e class io.github.kryptonite309.kry.KryAppTest#uiSubmissionToFollowingDraw`，读取 `KryAppTest` 日志。上述计时不等于屏幕物理出光或扬声器物理发声时间。

发布配置为 R8 代码与资源压缩。本地 APK 省去面向 Google Play 的加密依赖元数据，以便在相同工具链、依赖和签名下比对两次构建的文件哈希。见 [Android 构建依赖说明](https://developer.android.com/build/dependencies#dependency-info)。通过环境变量 `KRY_SIGNING_FILE` 和 `KRY_SIGNING_PASS` 指定 PKCS12 签名文件及口令，别名 `kry-android`。未指定时仅产生未签名的 release 包。签名私钥不属于源码，使用另一把私钥无法覆盖已签名安装。

```powershell
.\gradlew.bat --no-build-cache :app:assembleRelease
python tools/check_apk.py app/build/outputs/apk/release/app-release.apk --build-tools "$env:ANDROID_HOME/build-tools/35.0.0"
```

## 源码结构与维护

- `Words.kt`、`Answers.kt`、`Clozes.kt` 负责词条合并、可接受写法和例句。`Session.kt` 用固定题目编号保留首次作答和队尾重练顺序。
- `Database.kt`、`Progress.kt` 使用 Room 与 WAL。判题、归档、计时、复习计划和撤销信息在一次提交中持久化。升级数据库时保留已提交的 schema 并添加迁移，禁止破坏性重建。
- 更换自由练习时会先准备好整份新题单，再在同一数据库事务中核对已确认的进度、结算上轮、写入新题单和设置。确认过期、重复点击及写入失败均不会替换当前进度。
- `Archive*.kt` 处理独立格式的备份、暂存验证与回滚。`WordFiles*.kt` 处理本机表格。`Speech*.kt` 使用系统编解码器和小容量预热缓存，切题取消旧请求。
- `KryActivity.kt`、`KryModel.kt` 管理生命周期和任务。`QuizView.kt` 在切题时保持输入连接，`QuizPrompt.kt` 负责题干排版。`SlicedWord.kt` 在后台切割文字轮廓，`MasteryLayer.kt` 通过系统动画时钟绘制，最多缓存两个词的轮廓。播放层不接收触摸、不参与题目排版，撤销动画只在数据恢复成功后触发。
- 完整仓库可在 Windows 运行 `.\tools\Build-Catalog.ps1`，从上级公开源码和两个词书生成词典、判题测试和语音词表。没有修改词库时无需运行。若更改源数据，先复核测试数量与异常行，再更新发音和索引。
- 仅在主动重建这两套语音资产时，使用 Python 3.12 独立环境和 `tools/requirements-voice.txt`。`fetch_voice.py` 校验固定模型、词表和音色哈希，`phones.py` 结合发音词典、词性和人工修订，`voice_pack.py` 生成 24 kHz 语音并压制为 32 kbps 单声道 Opus。模型和缓存均放在仓库外。普通装机和构建只读已经生成的音频。
