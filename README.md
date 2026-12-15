# 大英默写器 KRY 增强版

> 当前分支提供 **v2.1.0-preview.2 本地体验版**。以下下载链接仍是已发布的 v2.0.0。体验版使用独立文件夹，学习记录和备份不会自动写回正式版。详见[开发说明](DEVELOPMENT.md)。

### 体验版快速上手

- 在「设置 → 自由练习」把来源设为「词书与单元」。左边换书，右边勾单元。每本书会保留自己的勾选，右上方显示合计。按 Ctrl + S 保存，新范围在下一轮生效。进行中的练习保留原题和草稿。
- 想连选一段，可以先点「清空全部」，勾选起点，例如 book2 的 unit8-1。切到 book3，按住 Shift 点击 unit1-2，即可选中两本书交界处的四个单元。先取消起点再按住 Shift 点终点，可以连续取消。
- 顺序练习按词书、单元的自然顺序出题。「单元内随机」分别打乱各单元，「范围内随机」将所选词书一起打乱。同一个词只出一道普通拼写题，例句填空保留不同例句。
- 在「设置 → 外观」点选经典黑白、夜蓝、暖杏或薄荷，先看预览，按 Ctrl + S 保存。关闭「显示壁纸和视频背景」可以暂停使用壁纸，原文件和自定义排版保留。
- 按 Ctrl + F 在设置里搜索「词组」「配色」或「动效」。每天要完成的词数在「每日计划」，词组判定在「答题与归档」。展开「计时与动效」可减少动画。
- 主页「帮助」提供五步新手教程。演练例句、词组、暂停和收藏时不会改变真实列表或学习统计。

### 正式版下载

**v2.0.0** 面向 Windows x64，支持从新词预习到错题复盘的离线练习。程序使用 C#、Windows Forms、WPF 和系统自带的 .NET Framework 组件。基于 [Lucent-Snow 的 ZJU 大英默写器](https://github.com/Lucent-Snow/ZJU-English-dictation-tool) 开发，与原项目没有官方关联。

[下载完整包](https://github.com/kryptonite309/ZJU-English-dictation-tool_kry-advanced/releases/download/v2.0.0/ZJU-English-dictation-tool_kry-advanced-v2.0.0-full.zip) · [下载升级包](https://github.com/kryptonite309/ZJU-English-dictation-tool_kry-advanced/releases/download/v2.0.0/ZJU-English-dictation-tool_kry-advanced-v2.0.0-upgrade.zip) · [SHA-256 校验值](https://github.com/kryptonite309/ZJU-English-dictation-tool_kry-advanced/releases/download/v2.0.0/SHA256SUMS.txt) · [本版更新](RELEASE_NOTES_v2.0.0.md)

## 开始学习

**第一次使用** 请把完整包解压到可写的新文件夹，双击 `main.exe`。程序和 `data` 文件夹应在同一层。内含 book2 和 book3 共 32 个单元、1,550 条词条。完整包采用深色界面，省去视频壁纸。朗读与听写调用本机英语语音，缺少语音时可先用拼写和例句。

**已有学习记录** 请先阅读下方的升级步骤，使用升级包或软件内更新。

| 想做的事 | 操作 |
| --- | --- |
| 选学习模块 | 滚轮、上下键或点击箭头，再按 Enter 进入 |
| 练习一组单词 | 选择新学、历史列表复习、错题复习或自由练习 |
| 看例句提示 | 空着按 Enter 逐步查看提示，输入答案后按 Enter 直接提交 |
| 查看目标、安排复习 | 按 Ctrl + J 打开学习中心，数字键进入相应页面 |
| 收藏、撤销或暂停 | 默认使用 Ctrl + L、Ctrl + Z、Esc |
| 只读回看、返回当前题 | 默认使用 Shift + Q、Shift + E |
| 提前备份 | 按 Ctrl + Shift + B，或在设置中的备份页操作 |

### 判题和反馈

词组默认启用宽松判定，识别多余空格、常见标点、斜线选项、可省略成分与代词。仍需写出核心词并保持语序。单词拼写、手动别名和词组宽松判定分别处理，可在「设置 → 答题与归档」调整。

| 词条或题目 | 可以接受 | 仍会提示检查 |
| --- | --- | --- |
| `dive into / in` | `dive into`、`dive in` | `in` |
| `as far as sb. is concerned` | `as far as I’m concerned` | `as far as I is concerned` |
| `(it's) no wonder (that)` | `no wonder`、`it is no wonder that` | `no` |
| 例句要求 `dived in` | `DIVED IN!` | `dive in` |

答对、订正和连对都有即时反馈。每日目标默认是答对 20 个不同词，同一学习日跨模块去重，订正成功也计入。学习日按本机时间 04:01 切换。设置中可以调节词数、减少动效或修改字体、提示文字和壁纸。

### 学习中心

- **智能复习** 根据既有作答与复习间隔分题型给出建议。手动标记的已掌握状态优先。
- **拼写复盘** 查看漏写、错写等原因，选择词条做拼写或例句巩固。两个入口共用一轮专项练习，普通自由练习独立保留。未完成时可从学习中心继续。
- **学习足迹与目标** 按天查看最近 12 周的作答与首次正确率，设置每日目标。选择备考词书和考试日期可估算每天需要抽取的新词数。
- **学习统计** 查看各模块作答、计时和历史列表。提前结束新学时，未完成词返还候选范围，保留已提交的答案。
- **自建词库** 支持 TXT、CSV、XLSX 的本地预览，显示重复项与异常行。可新建词书、添加新单元或导出 CSV。单文件上限 8 MB，最多 10,000 行词条和 32 列。XLSX 读取首个可见工作表，含公式的行会跳过。

## 升级和保护记录

1. 退出原程序，将整个文件夹另存一份。为升级备份预留空间，尤其是使用视频壁纸时。
2. v1.4.1 和 v1.4.3 可以从「设置 → 程序更新」检查更新。v1.4.0 及更早版本建议手动升级。新安装默认关闭启动联网检查，原有用户保留原设置。
3. 手动升级时，先把升级包解压到临时目录，只把 `main.exe` 复制到原目录。原来的 `data`、学习记录、壁纸和备份全部保留。若缺少 `data/preserve-archived-progress-v1.4.0.flag`，从升级包补入即可。
4. 从原目录启动。v2 首次检测到老记录时会先建立一份独立的手动备份。核对当前列表、草稿、收藏和学习统计。

### 数据放在哪里

| 本机路径 | 内容 |
| --- | --- |
| `study_state.json`、`study_lists/` | 学习设置、日常列表、答题历史、撤销快照与新学列表副本 |
| `notebook_state.json`、`wrong_words.json` | 单词本、收藏夹和旧版错题导出 |
| `practice_state.json`、`drill_state.json` | 自由与专项练习的题序、草稿、历史和撤销记录 |
| `data/`、`appearance_images/` | 词库、保护标记和本地背景 |
| `backups/manual/`、`backups/auto/` | 手动和自动备份，手动备份独立于自动轮换 |
| `data/_progress-save/`、`backups/restore-pending.json` | 保存及恢复中断时的校验、续写信息 |

每次保存会先写入临时文件和校验清单。中断后请使用同一新版程序重启。遇到校验失败、文件缺失或冲突，请保留整个目录并检查 `main-error.log`，不要删除暂存文件。尚未保存的实时键入可能因突然断电丢失，离开前可按 Esc 暂停。恢复备份时会先保存当前状态，再切换到所选版本。较早的备份尚无自由或专项练习文件时，现有对应文件会保留。

回退前先完成待恢复的写入，并另存最新目录。旧版能读主要进度，但无法使用新版撤销栈、专项入口或新增设置，重新保存时可能丢失这些设置及撤销历史。请勿用早期快照覆盖更新的学习记录。

[源码构建、测试与打包](DEVELOPMENT.md) · [历次更新](CHANGELOG.md)

## 来源与使用说明

感谢 Lucent-Snow 制作并公开原项目，也感谢 [e 志大英默写器](https://eng.zjueva.net/) 及非牛顿流体、BymE 和 E 志者协会的相关工作。

`book2`、`book3` 来源于学校相关英语教材，主要用于校内非商业学习交流。第三方代码、词库和素材的权利归对应权利方，本项目不额外授予这些材料的版权或传播许可。相关说明见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。如权利人对内容有疑问，请通过 Issues 联系。

## 反馈

遇到问题时，请尽量附上版本号、操作步骤和截图，说明预期结果与实际结果。欢迎通过 [GitHub Issues](https://github.com/kryptonite309/ZJU-English-dictation-tool_kry-advanced/issues) 反馈，也欢迎提交 Pull Request。
