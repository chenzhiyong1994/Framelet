# 第三方组件说明

一框 Framelet 的源码、文档与本项目原创几何品牌素材使用根目录 [MIT 许可证](LICENSE)。随包运行时、Windows 系统组件以及用户另行安装的工具各自保留原有版权与许可。

## .NET

Windows x64 便携包包含 .NET Runtime 与 Windows Desktop Runtime。构建脚本从本次实际解析的运行时包复制许可证与第三方声明到 `licenses/`，按包名及版本分目录保存。重新打包时请一并保留该目录。

- [.NET Runtime](https://github.com/dotnet/runtime)
- [Windows Forms](https://github.com/dotnet/winforms)
- [Windows Desktop](https://github.com/dotnet/windowsdesktop)

## Windows 系统组件

- 无声录屏通过 Windows Media Foundation 使用系统的 H.264 编码与 MP4 封装能力。运行系统需要具备相应媒体功能。
- 「提字」通过系统 Windows PowerShell 调用 Windows Runtime 的 `Windows.Media.Ocr`。识别依赖本机可用的 OCR 语言包，优先使用简体中文。截图通过进程管道传递，在本机处理。
- 录音设备发现和有声录制使用 FFmpeg 的 DirectShow 输入。可用设备取决于系统、驱动以及用户的麦克风权限。

上述 Windows 组件、语言包和设备驱动由系统或用户提供，Framelet 便携包不另行分发。

## FFmpeg 与 ffprobe

以下可选功能以独立进程调用用户另行安装的 [FFmpeg](https://ffmpeg.org/)。

| 功能 | 所需能力 |
| --- | --- |
| 输入设备枚举、主动试音 | DirectShow 输入。试音通过管道读取短时 PCM 数据计算电平。 |
| 有声录屏 | `gdigrab` 屏幕输入、DirectShow 声音输入及对应视频、音频编码器，包含分段录制使用的 `libx264` 和 AAC。 |
| 视频预览、首尾裁剪、转码 | 需要能解码输入素材并编码所选格式。优先使用 FFmpeg 同目录的 `ffprobe.exe` 获取媒体信息。 |
| 无损 WebP 导出 | 需要带 `libwebp` 编码器的 FFmpeg 构建。 |

常规截图、拼接、贴图、文字识别、PNG 和 PDF 导出、原生无声录屏及 MP4 保存均可独立于 FFmpeg 使用。本仓库与官方便携包不包含 FFmpeg、ffprobe 或相关外部编码器二进制。不同 FFmpeg 构建启用的组件和许可可能不同，分发者应查阅所用构建的 [许可说明](https://ffmpeg.org/legal.html)。

## 品牌素材与字体

应用图标由 `scripts/create-icon.ps1` 的本地几何定义生成。字体由操作系统提供，仓库和发布包不分发字体文件。

## 开发和验证工具

重新采集多栏滚动回放样本时，开发者可使用 Python、Playwright 和兼容的 Chromium 浏览器渲染仓库内的测试页面。默认回放直接读取已有样本。截图工具运行时无需这些开发工具，便携包也不包含它们。
