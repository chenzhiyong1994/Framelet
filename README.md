<p align="center"><strong>简体中文</strong> · <a href="README.en.md">English</a></p>

![一框 Framelet · 多屏框选与滚动长图示意](docs/images/framelet-preview-cover.svg)

<h1 align="center">一框 Framelet</h1>
<p align="center">从一行，到一整页。<br>一个轻巧的 Windows 截图、标注与录屏工具。</p>

<p align="center">
  <a href="https://github.com/chenzhiyong1994/Framelet/releases/latest"><img src="https://img.shields.io/github/v/release/chenzhiyong1994/Framelet?style=flat-square&amp;color=2859E8&amp;label=release" alt="最新版本"></a>
  <img src="https://img.shields.io/badge/Windows-x64-111827?style=flat-square" alt="Windows x64">
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-111827?style=flat-square" alt="MIT License"></a>
</p>

<p align="center">
  <a href="https://github.com/chenzhiyong1994/Framelet/releases/latest"><strong>下载 Windows 正式版 ↗</strong></a>
  &nbsp; · &nbsp; <a href="https://chenzhiyong1994.github.io/Framelet/">浏览项目主页</a>
  &nbsp; · &nbsp; <a href="docs/usage.md">使用指南</a>
</p>

## 一框 Framelet · v0.9.0-preview.1

这是**本地预览版**的使用说明。上方下载入口仍指向 [v0.6.1 正式版](https://github.com/chenzhiyong1994/Framelet/releases/latest)，界面显示原名「帧简」。体验新版请解压预览便携包，打开 `Framelet.exe`，或从下方源码构建。应用界面为中文。

## 先选准，再截图

1. 按 `Ctrl+PrtSc`。将鼠标移到目标上，查看屏幕编号、缩放和窗口提示。按 `Tab` 或 `Shift+Tab` 在可识别的原生窗口和子控件间切换，也可以直接跨屏拖框。
2. 松手后可移动选区、拖动八个控制点。按 `Ctrl+C` 复制、`Ctrl+S` 保存、`E` 标注、`P` 贴图或 `O` 本地识字。`Enter` 使用当前输出设置，新用户默认复制。
3. 需要截整篇文章时，框住正文栏，按 `L`，**在正文里点一下**，再按 `Enter`。蓝点表示滚动位置，绿框标出画面中检测到的移动范围。请避开目录、评论和浮动按钮。

### 滚动途中怎么办

| 场景 | 操作 |
| --- | --- |
| 换了显示器，工具栏找不到 | 鼠标移到目标屏，按 `Ctrl+Shift+F12` 召回 |
| 想从一开始就手动滚 | `Ctrl+Alt+PrtSc` 进入长截图，选择手动模式 |
| 页面加载慢、焦点改变、无法确认到底 | `F8` 暂停或继续，`F9` 完成已采集部分，`Esc` 取消 |
| 发现滚错栏或接缝不对 | 暂停后可撤回上一段，滚回预览末段，按 `F6` 采一段。用 `F7` 切换手动与自动 |

网页的多个滚动区可能共用一个窗口。请只框要保留的内容，首步检查会比较移动范围与滚动点。目标被遮挡或匹配不可靠时会暂停。隐藏滚动条的页面可能需要按 `F9` 明确结束。[完整使用指南](docs/usage.md)

## 截完后继续处理

- **标注与长图**　直接在主画布加箭头、文字、序号和遮挡。长图可适宽浏览，拖动缩略图定位，导出分段 PNG 或分页 PDF。
- **录屏**　`Ctrl+Shift+F9` 打开录像机，`Ctrl+F10` 暂停或继续，`Ctrl+F11` 结束。无声 MP4 使用 Windows 媒体组件。可选 FFmpeg 用于录音、视频裁剪及无损 WebP 导出。
- **偏好与隐私**　可逐项修改快捷键，选择浅色、深色或跟随系统。截图记录默认关闭，开启后仅在本次运行的内存中保留最多 8 张，共 96 MiB。识字依赖本机 Windows OCR 和语言包。

## 轻巧，也有明确边界

跨屏几何已覆盖负坐标、错位排列与混合缩放模拟，真实混合 DPI 双屏仍需验证。浏览器样例的固定栏、独立滚动列和文档正文有回归检查，动态重排、无限加载和受保护内容可能无法连续采集。录屏验证使用合成画面与声音，尚未验证真实麦克风。

[完整功能说明](docs/features.md) · [验证记录](docs/validation.md)

## 从源码构建

需要 Windows 与 .NET SDK **10.0.401**。

```powershell
# 构建包含运行时的便携版，输出目录需为空
./scripts/build.ps1 -Publish

# 运行图像、配置、原生 MP4 与截图检查
./scripts/test.ps1
```

SDK 不在 `PATH` 时，可传入 `-DotnetPath '<SDK>/dotnet.exe'`。可选 FFmpeg 验证、命令行入口及诊断方式见[开发文档](docs/development.md)。

## 一起改进

欢迎提交 [Issue](https://github.com/chenzhiyong1994/Framelet/issues) 或 Pull Request。反馈问题时，请附操作步骤、Windows 版本和显示缩放。

[使用指南](docs/usage.md) · [开发与诊断](docs/development.md) · [品牌规范](docs/brand.md)

采用 [MIT License](LICENSE)。运行时与可选组件的许可说明见[第三方组件说明](THIRD-PARTY-NOTICES.md)。
