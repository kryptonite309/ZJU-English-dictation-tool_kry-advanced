# 开发与发布

## 构建

在 Windows x64 上运行 Windows PowerShell 5.1，使用系统 .NET Framework 的 C# 编译器、Windows Forms、WPF、System.Speech 和压缩组件。运行时无需 Node、Python、浏览器或独立数据库。项目没有外部包还原步骤。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tests\Run-Stability.ps1
```

正式构建输出 `_build/main.exe`，版本来自 `UpdateService.CurrentVersion`。`-RegressionBuild` 编译早期兼容性测试和渲染入口，`-StabilityTests` 编译专项测试程序。两类测试入口都要求隔离标记。不要从正式学习目录启动调试程序。运行私有副本时，先新建独立目录，复制程序和公开词书，在该目录放置 `isolated-build.txt`，阻止上溯寻找其他安装和自动联网。

## 构建与验证体验版

在公开源码根目录运行。以下示例使用全新的测试文件夹。

```powershell
New-Item -Path .\_build\trial -ItemType Directory -ErrorAction Stop
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -IsolatedPreview -OutputDirectory .\_build\trial
New-Item -Path .\_build\trial\isolated-build.txt -ItemType File -Value 'Local preview' -ErrorAction Stop
Copy-Item -LiteralPath .\data -Destination .\_build\trial\data -Recurse
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tests\Run-Stability.ps1 -IsolatedPreview
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tests\Measure-Flow.ps1 -Exe .\_build\trial\main.exe -History 1200
```

体验版需要同级的 `isolated-build.txt` 标记。已用于学习的目录要完整保留，勿把体验版直接覆盖到正式安装上。恢复助手只认本安装下的固定子目录。回归脚本和测量脚本都在新目录中创建模拟数据。

比较版本时指定相同样本量和历史条数。按键的原始数据保留在输出目录内。`usableMs` 采用输入就绪和题面首次完成绘制中较晚的时间，不包含显示器刷新、语音播放或动画结束时间。验收时同时检查首次输入、暂停草稿重读和连续提交计数。

## 代码导览

| 功能 | 入口 |
| --- | --- |
| 路径、首页、自由练习、题库读取 | `Main.cs`、`HomeDashboard.cs`、`FreePracticeRange.cs` |
| 配色、题面、输入框、设置和教程 | `UiPalette.cs`、`Appearance.cs`、`QuestionControls.cs`、`SettingsControls.cs`、`StudySettingsForm.cs`、`OnboardingGuide.cs` |
| 日常列表、复现、暂停和撤销 | `StudyStore.cs`、`StudyForms.cs` |
| 单词归档、收藏夹、自由与专项练习 | `NotebookStore.cs`、`PracticeStore.cs`、`PracticeLaunch.cs` |
| 词组、拼写错因与复习顺序 | `PhraseAnswers.cs`、`SpellingCoach.cs`、`SmartReview.cs` |
| 学习日、热力图、答题和结算 | `LearningGoals.cs`、`ProgressReview.cs`、`RewardVisuals.cs`、`SessionFeedback.cs` |
| 本地词库导入和导出 | `WordbookStudio.cs` |
| 多文件保存、恢复、程序升级 | `ProgressFiles.cs`、`BackupService.cs`、`UpdateService.cs` |

每个学习目录持有一个独占会话锁。启动先处理备份恢复日志，再处理未完成的作答提交，随后检查旧进度并建立升级安全副本。`data/_progress-save` 用于记录提交清单、暂存文件、会话锁与既有文件标记。正式升级保留 `data/preserve-archived-progress-v1.4.0.flag`。发生保存异常后停止后续写入，重启时检查整个批次。

每日撤销使用 `undoV2`，并保留旧客户端要求的非空数组类型 `undo`。旧版只会看到空数组，避免误把局部快照当成全部进度。撤销按题组和单词校验最近的学习状态，收藏归属独立保存。自由与专项练习分别写 `practice_state.json` 和 `drill_state.json`。学习日统计从原始作答计算，同词去重，撤销后重新核算。

自由练习的范围保存在学习设置的 `freeRanges` 中。旧版缺少这个字段时，沿用 `freeBook`、`freeUnits` 与 `freeUnitsConfigured`。空数组表示主动清空。保存时仍写入一份单本词书的兼容范围。旧程序只能识别这一本，若在旧程序中保存设置，跨书选择可能需要重新勾选。暂停续练直接读取原题组和草稿。

自由练习沿用 `freeRetryOnWrong` 开关，新增 `freeRetryAtEnd`，缺省为关闭。两项均开启时仅移动答错的题目，保持题组、题型、例句三个数组同步，同步更新本轮作答和撤销栈的题目索引。已答过且还在当前位置及其后的题目即待重练题，不额外保存第二份题组。撤销帧用 `deferred` 区分已移动的错题。在订正页撤销恢复原题，在下一题撤销时保留当前输入。

## 回归与升级验证

`tests/Run-Stability.ps1` 在全新临时目录中生成合成数据，覆盖历史版本、精度滚轮、暂停恢复、词组判定、离线统计、双练习切换、跨书范围与连选、错题循环和撤销、控件重绘和红绿反馈、词库导入、保存中断、备份恢复、视频循环和资源回收。结束时输出 `result.json` 路径及正式程序 SHA-256。`-SkipVideo` 只用于缩短本地迭代，正式发布跑完整套。

在另一份空目录中解压已核验的 v1.4.3 或 v2.0.0 升级包，指定其中的程序路径即可运行往返测试。探针为每一步创建独立进程，只操作自动生成的测试词库。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tests\Run-UpgradeRoundTrip.ps1 -PreviousExe 'C:\QA\v1.4.3\main.exe'
```

## 正式版 v2.0.0 发布留档

以下打包命令对应 v2.0.0 标签，当前体验分支不生成 GitHub 发布包。

```powershell
powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -File .\package.ps1 -ReleaseBinary .\_build\main.exe -CheckExplorer
powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -File .\tests\Check-Package.ps1 -CheckExplorer
```

以上命令从公开源码根目录运行。首次打包默认写入 `_build/packages/v2.0.0`，可通过 `-OutputDirectory` 指定其他目录。打包只读取文件清单内的公开词书、说明、保护标记和正式程序。更新器识别 `-upgrade.zip` 以及同一发布中的 `SHA256SUMS.txt`。验收脚本逐项检查 ZIP 内容、执行离线自检，模拟成功替换和失败回退。`-CheckExplorer` 还通过 Windows 资源管理器实际解压。

不得发布个人学习记录、备份、聊天、背景素材或调试产物。词性映射来源见 [第三方说明](THIRD_PARTY_NOTICES.md)，历次版本变化见 [更新日志](CHANGELOG.md)。
