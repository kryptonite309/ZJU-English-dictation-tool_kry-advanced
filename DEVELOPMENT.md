# 开发与发布

## 构建

在 Windows x64 上运行 Windows PowerShell 5.1，使用系统 .NET Framework 的 C# 编译器、Windows Forms、WPF、System.Speech 和压缩组件。运行时无需 Node、Python、浏览器或独立数据库。Windows 构建没有外部包还原步骤。请保留 `android/app/src/main/assets/` 下的 `voices.kry` 与 `voice-index.json`、根目录第三方声明和 `third_party/Concentus/`，无需安装 Android SDK 即可编译桌面版。

### 双端语音

两端读取同一组 Ogg Opus 片段，单词和索引在 [Android 目录](android/README.md)维护。Windows 构建会校验[解码库](third_party/Concentus/README.md)并嵌入资源。桌面端按 48 kHz 解码，使用 Opus 时基裁去开头预留和尾部填充。切题会取消上一条请求，后台解码结束后也要核对是否仍为当前题。只缓存最近六段原始采样。

`Run-Stability.ps1` 的 `voice-pack` 用公开词书逐个检查读音索引，抽查实际波形、音色、调速、按键和动效。手机端的全量解码方法见 [Android 测试说明](android/README.md)。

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

保存大进度时，`ProgressFiles.StageParts` 在调用线程复制字符串引用，用一个 UTF-8 编码器依次写入整个文件，避免为每次斩词或撤销再分配整份存档大小的字符串。仍须完成写入、强制落盘和回读校验，才能发布提交清单。`flow` 覆盖分段边界跨过代理项、调用方修改引用数组及中断恢复的字节一致性。

每日撤销使用 `undoV2`，并保留旧客户端要求的非空数组类型 `undo`。旧版只会看到空数组，避免误把局部快照当成全部进度。撤销按题组和单词校验最近的学习状态，收藏归属独立保存。自由与专项练习分别写 `practice_state.json` 和 `drill_state.json`。学习日统计从原始作答计算，同词去重，撤销后重新核算。

自由练习的范围保存在学习设置的 `freeRanges` 中。旧版缺少这个字段时，沿用 `freeBook`、`freeUnits` 与 `freeUnitsConfigured`。空数组表示主动清空。保存时仍写入一份单本词书的兼容范围。旧程序只能识别这一本，若在旧程序中保存设置，跨书选择可能需要重新勾选。暂停续练直接读取原题组和草稿。

自由练习沿用 `freeRetryOnWrong` 开关，新增 `freeRetryAtEnd`，缺省为关闭。两项均开启时仅移动答错的题目，保持题组、题型、例句三个数组同步，同步更新本轮作答和撤销栈的题目索引。已答过且还在当前位置及其后的题目即待重练题，不额外保存第二份题组。撤销帧用 `deferred` 区分已移动的错题。在订正页撤销恢复原题，在下一题撤销时保留当前输入。

## 回归与升级验证

`tests/Run-Stability.ps1` 在全新临时目录中生成合成数据，覆盖历史版本、精度滚轮、暂停恢复、词组判定、离线统计、普通与专项练习切换、单题单结算确认、跨书范围与连选、错题循环和撤销、控件重绘和红绿反馈、词库导入、保存中断、备份恢复、视频循环和资源回收。结束时输出 `result.json` 路径及正式程序 SHA-256。`-SkipVideo` 只用于缩短本地迭代，正式发布跑完整套。

在另一份空目录中解压已核验的 v1.4.3、v2.0.0、v2.1.0、v2.1.1 或 v2.1.2 升级包，指定其中的程序路径即可运行往返测试。探针为每一步创建独立进程，只操作自动生成的测试词库。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tests\Run-UpgradeRoundTrip.ps1 -PreviousExe 'C:\QA\v1.4.3\main.exe'
```

## 连斩与还原的性能验收

Windows 的练习窗口通过 `StyledCanvas` 启动 `MasteryRenderer`。渲染线程独占 Direct3D 11、DXGI、Direct2D 和 DirectComposition 资源，窗口线程只传入单词、画布尺寸和倒放位置。`CompositionSurface.cs` 里的接口顺序对应 Windows SDK 的 `dxgi1_3.h`、`dcomp.h` 和 `d2d1.h`，`DirectInk.cs` 还使用 `d2d1_2.h`。大尺寸视频壁纸在后台调用 Windows 自带的 [WIC 缩放器](https://learn.microsoft.com/en-us/windows/win32/api/wincodec/nf-wincodec-iwicbitmapscaler-initialize)，按 `wincodec.h` 定义读取可见区域，释放本帧资源后才允许复用缓冲区。调整接口时需要同时核对槽位、签名、结构体布局和资源所有权。

- `voice-pack` 覆盖画面几何、快速替换、倒放、输入中断、异常取消、静态反馈以及同步保存时的播放。`video` 覆盖大画面缩放、被遮挡时跳过读取、恢复和调整尺寸。`study` 核验跨列表斩词及撤销写回。
- 在普通大小和高分屏上分别打开每日学习、自由练习。先用纯色，再用图片和无声视频。快速连续斩词，立即撤销，输入新答案，再测试最小化、恢复及「减少动效」。每次只应显示最新一词，输入焦点和当前题保持可用。
- 性能测试需在隔离副本中进行。用 `Stopwatch.GetTimestamp()` 标记动作入口，`MasteryRenderer.FrameProbe` 返回提交起止时刻和动画进度。分别报告首次和预热后的提交耗时、帧间隔和同步保存时间。离屏提交率不能代替屏幕实测。需要确认首次刷新时，可在测试程序中读取 [DXGI 帧统计](https://learn.microsoft.com/en-us/windows/win32/api/dxgi/ns-dxgi-dxgi_frame_statistics)。完全离屏时合成器可能停止更新统计。
- [可等待交换链](https://learn.microsoft.com/en-us/windows/win32/api/dxgi1_3/nf-dxgi1_3-idxgiswapchain2-getframelatencywaitableobject)只在有动画时等待下一帧。程序空闲时不轮询屏幕，测试探针默认为空，不记录用户的单词或作答。

## v2.2.2 正式版打包

在公开源码根目录运行。完整回归会打印一个全新的 `Kry-Regression-…` 目录，使用其中经过回归验证的程序打包。将下例中的路径改为该次测试输出路径。

```powershell
$qa = 'C:\QA\Kry-Regression-example'
$report = Get-Content -LiteralPath "$qa\result.json" -Raw | ConvertFrom-Json
$exe = Join-Path $qa '_build\main.exe'
if ($report.skipVideo -or $report.isolatedPreview -or $report.passed.Count -ne 25 -or
    (Get-FileHash -LiteralPath $exe).Hash -ne $report.executableSha256) { throw '请检查正式版回归结果' }
powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -File .\package.ps1 -ReleaseBinary $exe -CheckExplorer
powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -File .\tests\Check-Package.ps1 -ReleaseBinary $exe -CheckExplorer
```

默认写入 `_build/packages/v2.2.2`，可用 `-OutputDirectory` 指定其他目录。完整包与升级包共享同一程序。打包脚本按允许清单读取公开词书、说明和保护标记。检查时同时核对程序集版本、产品版本、入口点和体验版标志。公开词书、词性表和保护标记沿用 v2.0.0 的内容指纹。

双端合并发布时，先独立检查两个 Windows 压缩包和签名 APK，再将三者复制到新的发布目录。在该目录生成包含三个文件的 `SHA256SUMS.txt`，每行写小写 SHA-256、两个空格及文件名。最新发布的标签使用 Windows 版本号，升级包文件名与清单名需和 `UpdateService` 一致。用 `.\tests\Check-Package.ps1 -JointRelease -OutputDirectory <联合发布目录> -ReleaseBinary <已测试程序路径>` 同时验证三个校验值及升级流程。APK 签名和内容另用 `android/tools/check_apk.py` 核对。

验收脚本检查压缩包内的每个条目，执行隔离自检，并模拟升级成功和失败回退。`-CheckExplorer` 还会通过 Windows 资源管理器实际解压。GitHub 正式发布时同时提供 `-full.zip`、`-upgrade.zip` 和 `SHA256SUMS.txt`。发布后重新下载到独立目录，指定该目录为 `-OutputDirectory` 再次执行检查。

### 复现切题计时

对 v2.0.0 和 v2.1.0 正式程序分别运行以下命令。每版三轮，交替顺序以减少其他任务对单一版本的影响。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tests\Measure-Flow.ps1 -Exe $exe -Samples 20 -Warmup 3 -History 1200
```

在三个 `Archive/result.json` 的 `samples` 中排除 `warmup` 为真的条目，按 `mode` 分组。每组 60 个 `usableMs` 从小到大排序后取第 30 个和第 57 个值，分别作为中位数与第 95 百分位。发布说明按最邻近秩取值，保留一位小数。每次测试还会核对重新打开后的作答数与输入草稿。

不得发布个人学习记录、备份、聊天、背景素材或调试产物。词性映射来源见 [第三方说明](THIRD_PARTY_NOTICES.md)，历次版本变化见 [更新日志](CHANGELOG.md)。
