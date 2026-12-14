# 一框 Framelet

Windows Forms 主项目在 [src/Framelet/Framelet.csproj](src/Framelet/Framelet.csproj)，SDK 以 [global.json](global.json) 为准。功能边界见[功能说明](docs/features.md)，构建、调试和预览入口见[开发文档](docs/development.md)。

## 桌面应用

- 在 Windows 上从仓库根目录运行 `./scripts/test.ps1`，覆盖应用自检、原生 MP4 编码和捕捉检查。涉及 FFmpeg 编码或裁剪时加 `-WithRecording`。合成录屏不验证真实桌面或麦克风。`--profile` 只隔离主应用配置，录屏仍使用用户的 `recorder.json`。
- 截图与拼接先查[截图模块契约与验证](src/Framelet/Capture/README.md)。按物理屏幕坐标处理，保留多屏负坐标。匹配不可靠时保留已采集结果，浏览器回放用独立整页截图与 DOM 位移校验。
- 原生滚动测试会控制鼠标，只对自有验证窗发送输入。窗口被遮挡、失去前台或目标 HWND 不符时停止输入。默认捕捉检查和真实桌面验证分别报告。

## 界面与交付

- 界面、图标及官网按[品牌规范](docs/brand.md)处理。版本更新同步双语 README 与官网，检查两种语言、窄屏、键盘操作和下载链接。推送到 `main` 会触发 Pages 从 `docs/` 部署。
- 制作便携包用 `./scripts/build.ps1 -Publish`。目标目录必须为空，已有产物时用 `-PublishDirectory` 指向新目录。按[第三方组件说明](THIRD-PARTY-NOTICES.md)随包保留运行时许可，FFmpeg 作为外部可选组件。
