# 聚合剪辑 (juhejianji)

聚合剪辑是一款面向 Windows 的视频剪辑工具，支持多轨时间线、素材卡片、实时预览与 FFmpeg 导出。

## 官网

https://hyh7891.github.io/juhejianji/

## 下载

最新安装包与便携包见 [Releases](https://github.com/HYH7891/juhejianji/releases)。

## 源码目录

- `src/DouJian/`：WinForms 主程序，包含素材卡片、时间线面板、预览播放、渲染与导出。
- `src/DouJian.WinUI/`：WinUI 3 主界面与时间线窗口源码，采用双窗口结构。

## 构建

需要 .NET SDK 与 Windows App SDK，按项目分别构建：

```powershell
dotnet build src/DouJian/DouJian.csproj -c Release
dotnet build src/DouJian.WinUI/DouJian.WinUI.csproj -c Release
```

导出功能依赖 FFmpeg，运行时由程序调用。
