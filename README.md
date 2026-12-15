<p align="center"><strong>简体中文</strong> · <a href="README.en.md">English</a></p>

![一框 Framelet · 从一行，到一整页。](docs/images/framelet-cover-zh.png)

<p align="center">
  <a href="https://github.com/chenzhiyong1994/Framelet/releases/latest"><strong>下载 Windows x64 便携版 ↗</strong></a>
  &nbsp; · &nbsp; <a href="https://chenzhiyong1994.github.io/Framelet/">产品主页</a>
  &nbsp; · &nbsp; <a href="docs/usage.md">使用指南</a>
</p>

**一框 Framelet v0.9.0** 是开源的 Windows 截图、标注与录屏工具。你可以跨两块屏幕拖出一个选区，也可以只截网页中间的正文，把目录和评论留在框外。

下载 Windows x64 ZIP，解压后打开 `Framelet.exe`。应用使用中文界面，无须另装 .NET。从「帧简」升级时，请先退出旧版。新版会沿用原有设置。

## 把常用的操作留在手边

![默认悬浮工具栏，依次显示矩形、窗口、屏幕、长截图、录屏和更多菜单](docs/images/framelet-preview-toolbar.png)

拖动图标调整顺序，拖到「⋯」收进更多。点 **「⋯ → 自定义工具栏」**，从八种截图方式和录屏中选出常用项。布局会保存，收起图标后快捷键仍然可用。

拖动最左侧的一框标志可以移动整条工具栏。换到扩展屏时，把鼠标移到那块屏幕上，按 `Ctrl+Shift+F12` 召回工具栏。

## 截下一个窗口，或跨屏框选

按 `Ctrl+PrtSc`，拖出选区。松手后可以移动选区，拖动边角调整大小。若要截窗口里的某个控件，把鼠标移到目标上，按 `Tab` 或 `Shift+Tab` 切换可识别的层级，看准高亮边框再单击。网页里的多栏可能共用一个窗口，这时直接拖框即可。

| 想做什么 | 默认操作 |
| --- | --- |
| 只截一块屏幕 | 按 `PrtSc`，核对屏幕编号和缩放比例后单击 |
| 优先选完整窗口或内部控件 | `Alt+PrtSc` 选窗口，`Shift+PrtSc` 选控件 |
| 确认矩形选区 | `Ctrl+C` 复制，`Ctrl+S` 保存，`Enter` 按当前设置输出（首次默认复制） |
| 标注、贴图或提取文字 | 在选区上按 `E` 标注、`P` 贴图、`O` 本地识字 |

## 把文章拼成一张长图

先滚到文章开头，按 `Ctrl+Alt+PrtSc`，选择「框选滚动区域」。**框住要保留的范围，再点一下要滚动的正文**，按 `Enter` 开始。已有矩形选区时，按 `L` 就能转为长截图。

看控制窗里的缩略图。蓝点标记滚动位置，绿框标出实际移动范围。识别到固定顶栏或底栏时，一框只保留一份。

| 场景 | 操作 |
| --- | --- |
| 想自己控制滚动 | 开始前勾选「由我滚动」，或在采集时按 `F7` 切换手动与自动 |
| 页面还在加载 | 按 `F8` 暂停或继续。无法可靠拼接时，一框会暂停并保留已采集部分 |
| 滚错栏或接缝不对 | 暂停后可撤回上一段。手动滚回与预览末段重叠的位置，按 `F6` 试接一段 |
| 已到页尾 | 按 `F9` 输出已采集部分。`Esc` 会取消并放弃本次结果 |

## 截完后继续处理

- **标注与长图**　直接在主画布加箭头、文字、序号和遮挡。长图可适宽浏览，拖动缩略图定位，导出分段 PNG 或分页 PDF。
- **录屏**　`Ctrl+Shift+F9` 打开录像机，`Ctrl+F10` 暂停或继续，`Ctrl+F11` 结束。无声 MP4 使用 Windows 媒体组件。可选 FFmpeg 用于录音、视频裁剪及无损 WebP 导出。
- **偏好与隐私**　可逐项修改快捷键，选择浅色、深色或跟随系统。截图记录默认关闭，开启后仅在本次运行的内存中保留最多 8 张，共 96 MiB。识字依赖本机 Windows OCR 和语言包。

## 使用边界

截图只记录屏幕上的可见内容，请先移开遮挡窗口。浏览器回归检查覆盖固定栏、独立滚动列和文档正文。动态重排、无限加载或受保护的内容可能中断采集。跨屏测试使用负坐标、错位排列和混合缩放模拟，录屏测试使用合成画面与声音。真实混合 DPI 双屏和麦克风仍需实测。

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
