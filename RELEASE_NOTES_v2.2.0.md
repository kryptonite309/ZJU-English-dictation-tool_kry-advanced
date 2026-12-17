# Windows v2.2.0 和 Android v1.1.0

两个版本一起发布。电脑和手机都能离线练习、听写和判题，各自保存进度。Windows 自动更新仍使用 v2.2.0 标签。

## 下载与升级

| 设备 | 安装包 | 建议操作 |
| --- | --- | --- |
| Windows x64 首次安装 | [完整包](https://github.com/kryptonite309/ZJU-English-dictation-tool_kry-advanced/releases/download/v2.2.0/ZJU-English-dictation-tool_kry-advanced-v2.2.0-full.zip) | 解压到可写的新文件夹，保留同层 `main.exe` 和 `data`。需要 .NET Framework 4.8。 |
| Windows 已有进度 | [升级包](https://github.com/kryptonite309/ZJU-English-dictation-tool_kry-advanced/releases/download/v2.2.0/ZJU-English-dictation-tool_kry-advanced-v2.2.0-upgrade.zip) | 可在「设置 → 程序更新」检查更新，或按下方步骤手动替换程序。 |
| Android 8.0 及以上 | [签名 APK](https://github.com/kryptonite309/ZJU-English-dictation-tool_kry-advanced/releases/download/v2.2.0/KRY-Dictation-Android-v1.1.0.apk) | 在手机或平板上直接安装。已有同签名版本可以覆盖升级，先导出完整备份。 |

[发布页](https://github.com/kryptonite309/ZJU-English-dictation-tool_kry-advanced/releases/tag/v2.2.0) · [三个安装包的 SHA-256](https://github.com/kryptonite309/ZJU-English-dictation-tool_kry-advanced/releases/download/v2.2.0/SHA256SUMS.txt) · [手机版指南](https://github.com/kryptonite309/ZJU-English-dictation-tool_kry-advanced/blob/v2.2.0/android/README.md)

**Windows 手动升级**　先暂停、退出并复制整个程序目录。把升级包解压到临时目录，复制 `main.exe` 到原位置，保留原有 `data`、`study_lists`、JSON、备份和壁纸。若缺少 `data/preserve-archived-progress-v1.4.0.flag`，再从升级包补入该文件。启动后先核对暂停题目和收藏。体验版继续使用各自独立的目录。

**Android 已有记录**　在「设置 → 备份与恢复」导出 `.krybak`，放到应用目录外。保留旧应用，点开新版 APK 直接更新。卸载或清除应用存储会清除本机进度。手机备份包含个人作答，适合自行保管。

## 先听一个词

两端共用 1,544 个不同词条的 3,088 段离线合成发音。每个词都能选美音 Heart 或英音 Emma，安装包内已带齐，无需另外下载模型。词组有多个写法时，朗读会选一种自然表达。

- **Windows**　在「设置 → 单词朗读」启用朗读，选音色，点「试听 consequently」比较两种发音。自动模式优先使用内置美音。之前选定的 Windows 系统音色会保留，想用新语音请在这里切换并保存。默认按 Ctrl + R 重听。
- **Android**　在「设置 → 离线朗读」切换口音。常用发音有小容量缓存，切题会取消旧词播放。应用无需联网权限。
- 自行导入的词条会尽量复用内置读音。没有录音时使用设备上已安装的英语语音。若设备没有合适的语音，Windows 会给出释义，Android 可将未作答的听写题临时切为拼写。

## 熟词一键斩，误点能撤回

- Windows 在自由练习或每日学习里点「斩」，也可按默认快捷键 Alt + J。底部出现带词条的金色印章，进度条同步推进。下一题可以立即输入。默认按 Ctrl + Z 撤销，快捷键以个人设置为准。
- Android 点「斩」直接进入下一题。顶部短暂显示已掌握的词，保留输入焦点，连续双击有保护。打开触感反馈时会有振动。可点右上方弯箭头撤回，草稿随题目一起恢复。
- 恰好斩掉最后一词时，在安卓当前结算页点「撤销这次斩」。退回后仍可继续撤销之前的操作。离开结算页后可以到「单词本 → 已掌握」手动调整归属。
- 斩词会移除本轮同词余下题型，手动掌握不会增加作答数、正确率或每日答对数。减少动效后保留静态反馈。

## 只练例句也能覆盖缺例句词

旧版本只选例句填空时，缺少有效例句的词可能没有进入题单。现在会在原位置补一道看中文拼写题。若已勾选听写或拼写，同一词已有题可做，不再重复补题。多个例句仍可出多题，覆盖词数和总题数分开显示。

| 内置范围 | 不同词条 | 仅练填空时补拼写 |
| --- | ---: | ---: |
| book3 · unit6-2 | 48 | 21 |
| book3 · unit5-1 至 unit7-2 | 272 | 48 |
| book2 与 book3 全部单元 | 1,544 | 307 |

以上按全部内容、词数不限、未排除任何词条计算。Windows 普通词书练习会跳过已掌握词。Android 还可检查「每轮词数」和「排除已掌握」。在 book3 的 unit6-2，`tumour`、`thyroid`、`insulin` 和 `kidney` 都在补拼写范围内。`consequently` 位于 book2 的 unit8-1。

旧题单按原顺序续练，不会擅自插题或补记成绩。要补以前漏掉的词，回到自由练习，选回原单元和内容，再点「只补缺例句词」。手机上这个按钮叫「只补缺例句的词」。它按当前词库和筛选条件重新选词，专项补练和普通自由练习分别保存。

## 换范围时先核对旧题单

1. Windows 首页选「自由练习 → 练习设置」，也可以用 `main.exe --free-settings` 直达。安卓有进行中的练习时，可点卡片上的铅笔，或在答题页点「… → 练习设置」。
2. 跨书选好单元，核对本轮词数、题数及需要补拼写的词数。点「保存并开始」直接答题，Windows 也可按 Ctrl + Enter。
3. 同时只保留一张普通自由练习题单。有未完成题单时，先显示旧题单成绩和新范围。只有明确点「结算并开始」才结束旧题单。未答题不计错，零作答不计算正确率。
4. 点「返回设置」保留旧题单和刚才的勾选。只想改下轮范围可点「仅保存」，Windows 也可按 Ctrl + S。

## 其他修复

- Windows 修复旧快捷键配置下输入 `a` 再按回车可能直接跳题的问题。字母作为答案判定。手机也将跳过和斩词保留为独立操作。
- 统一修正三行错位词条，恢复 `Maine` 的释义和 `cheat death / fate`、`rise to prominence / fame / power` 的原例句。原始 CSV 和已有题单保持不变。
- 手机端支持跨书练习、错词排到队尾、单词本、学习统计和本机完整备份。两端独立运行，不能互相导入存档。

词书用于学习交流，相关来源及语音声明见[第三方说明](https://github.com/kryptonite309/ZJU-English-dictation-tool_kry-advanced/blob/v2.2.0/THIRD_PARTY_NOTICES.md)。遇到问题可在 [Issues](https://github.com/kryptonite309/ZJU-English-dictation-tool_kry-advanced/issues) 留下版本、操作步骤及已遮去个人信息的截图。请勿公开上传学习存档或备份。
