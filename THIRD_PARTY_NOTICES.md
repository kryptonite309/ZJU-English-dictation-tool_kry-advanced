# 第三方数据说明

## 内置离线语音

Windows 和 Android 共用 1,544 个词条的 3,088 段合成英语发音。每个词条有美音 Heart 和英音 Emma 两个版本，采用单声道 Ogg Opus。语音已在构建时生成，应用不附带合成模型和推理引擎。

- 合成模型 [hexgrad/Kokoro-82M v1.0](https://huggingface.co/hexgrad/Kokoro-82M)（Apache-2.0）
- [音色表](https://huggingface.co/hexgrad/Kokoro-82M/blob/main/VOICES.md)中的 af_heart 和 bf_emma
- [ONNX 模型转换](https://huggingface.co/onnx-community/Kokoro-82M-v1.0-ONNX)
- [Misaki 0.9.4](https://github.com/hexgrad/misaki) 英语发音词典（Apache-2.0）

Android 使用系统解码器。Windows 内嵌 [Concentus 1.1.7](https://www.nuget.org/packages/Concentus/1.1.7)，版权和许可全文见 [LICENSE.txt](third_party/Concentus/LICENSE.txt)，也可离线打开「设置 → 单词朗读 → 语音来源与许可」查阅。应用未打包 FFmpeg。

## 词书

两端使用本项目已有的 book2 与 book3，面向个人学习交流。代码、模型及解码库的许可不代表词书本身另有再分发或商业授权。相关权利人可通过项目 Issues 联系。

## ECDICT

本项目的 `data/parts_of_speech.csv` 使用了 ECDICT 词典数据中的词性信息，并只保留当前 book2、book3 词书所需的精简映射。精简映射经过格式归一和少量人工校对，不包含 ECDICT 的完整词典正文。

- 项目：ECDICT
- 地址：https://github.com/pangdahua/ECCEDICT
- 许可证：MIT License
- Copyright (c) 2025 Linwei

MIT License

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

## 默认动态主题素材

默认主题沿用此前发布版本，相关素材来自以下 Wallpaper Engine 创意工坊作品。

- https://steamcommunity.com/sharedfiles/filedetails/?id=3330154243
- https://steamcommunity.com/sharedfiles/filedetails/?id=3158271900

素材由原作者及相关权利方保留权利，本项目不宣称原创，也不额外授予素材的单独传播许可。如权利人对收录有疑问，请通过项目 Issues 联系，核实后会及时替换或移除。
