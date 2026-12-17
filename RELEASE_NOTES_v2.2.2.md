# 大英默写器 KRY 增强版 · Windows v2.2.2 与 Android v1.1.1

这次更新把「斩」和「撤销」做成了一组动作。点「斩」，11 道刀光交叉切开字母，碎片向外飞散。误点了就撤销，碎片会沿原轨迹重新拼成单词。可以在连斩途中撤销，也可以直接输入下一题。

## 下载与升级

| 你的设备 | 下载 | 使用方法 |
| --- | --- | --- |
| Windows x64，第一次使用 | [完整包](https://github.com/kryptonite309/ZJU-English-dictation-tool_kry-advanced/releases/download/v2.2.2/ZJU-English-dictation-tool_kry-advanced-v2.2.2-full.zip) | 完整解压，让 `main.exe` 和 `data` 在同一层，双击程序启动 |
| Windows，已有学习记录 | [升级包](https://github.com/kryptonite309/ZJU-English-dictation-tool_kry-advanced/releases/download/v2.2.2/ZJU-English-dictation-tool_kry-advanced-v2.2.2-upgrade.zip) | 先退出旧版并复制整个原目录，解压到临时目录，按下文升级 |
| Android 8.0 及以上，手机或平板 | [签名 APK](https://github.com/kryptonite309/ZJU-English-dictation-tool_kry-advanced/releases/download/v2.2.2/KRY-Dictation-Android-v1.1.1.apk) | 先导出完整备份，使用相同签名的旧版可直接覆盖安装，无需卸载 |

[三个安装包的 SHA-256](https://github.com/kryptonite309/ZJU-English-dictation-tool_kry-advanced/releases/download/v2.2.2/SHA256SUMS.txt) · [安卓操作指南](https://github.com/kryptonite309/ZJU-English-dictation-tool_kry-advanced/blob/v2.2.2/android/README.md) · [问题反馈](https://github.com/kryptonite309/ZJU-English-dictation-tool_kry-advanced/issues)

## Windows 更新

- 每日学习和自由练习默认按 **Alt + J** 斩词，按 **Ctrl + Z** 撤销。快速连续操作时，题面只播放最近一次动效。开始打字就收起动画。
- 支持硬件加速时，动画使用单独的图层，跟随屏幕刷新。提前准备当前词的字形，在写入进度时也能继续绘制。图形设备不可用时自动使用软件绘制。
- 优化大窗口视频壁纸缩放，复用静态背景和未变化的学习记录。大存档逐段写入，保留同步保存、回读校验和异常恢复。
- 想安静练习，可在「设置 → 每日计划 → 计时与动效」打开「减少动效」，保留静态提示。

**升级时保护进度**　旧版支持程序内检查更新。手动升级时，只替换原目录里的 `main.exe`。若原 `data` 中缺少 `preserve-archived-progress-v1.4.0.flag`，再从升级包补入该文件。保留原来的词书、JSON、`study_lists`、`backups` 和 `appearance_images`，不要用空白目录覆盖。升级包不含词书，不能独立运行。

## Android 更新

- 新词预览和答题页会直接切开当前词的轮廓。动画根据题面和键盘可用空间居中显示，不弹确认框，也不抢输入焦点。保留防双击和可选的振动反馈。
- 点右上角撤销箭头可以恢复原题和输入草稿。斩掉最后一词时，在本轮结算页点「撤销这次斩」。只有撤销斩词才会播放拼合动画。
- 后台准备字形碎片，最多缓存两个词，按系统刷新节奏播放。关闭系统动画后，仍有简短的文字提示。
- 沿用原应用包名和签名，构建号 10101。词书、离线美音和英音继续随包提供，无需联网权限。

两端继续各自保存进度，手动掌握不会增加作答正确数。应用不提供跨端同步。

## 本次验证

Windows 正式版与隔离体验版各通过 25 组回归测试，覆盖 7 个旧版本的升级和回退。安卓在 Android 8.0、15、16 的四台模拟器上各通过 43 项设备测试，另通过 46 项本地单元测试，已验证从 v1.1.0 覆盖升级。实际帧率、键盘和触感以设备为准。
