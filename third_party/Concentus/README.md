# Concentus 1.1.7

Windows 播放内置语音使用 [NuGet 1.1.7](https://www.nuget.org/packages/Concentus/1.1.7) 中适用于 .NET Framework 的托管解码库。[上游仓库](https://github.com/lostromb/concentus)和[许可声明](LICENSE.txt)保留原作者信息。

- [原始 nupkg](https://api.nuget.org/v3-flatcontainer/concentus/1.1.7/concentus.1.1.7.nupkg)
- 包内路径 `lib/portable-net45%2Bwin%2Bwpa81%2Bwp80/Concentus.dll`
- DLL 的 SHA-256 为 `b536a1e869d447147333864451c51ceab4804957857dd97914751fba32ebe0cc`

`build.ps1` 校验文件后把 DLL 和许可声明作为资源写入程序。运行时只从该资源加载，无需下载依赖或把 DLL 放到程序旁边。Android 不使用此库。
