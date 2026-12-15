<p align="center"><a href="README.md">简体中文</a> · <strong>English</strong></p>

![Framelet · From a line to a full page.](docs/images/framelet-cover-en.png)

<p align="center">
  <a href="https://github.com/chenzhiyong1994/Framelet/releases/latest"><strong>Download for Windows x64 ↗</strong></a>
  &nbsp; · &nbsp; <a href="https://chenzhiyong1994.github.io/Framelet/en.html">Website</a>
  &nbsp; · &nbsp; <a href="docs/usage.md">User guide (中文)</a>
</p>

**Framelet v0.9.1** is an open-source Windows app for screenshots, annotations, and screen recordings. Drag a selection across two displays, or capture just the article in the middle of a page and leave the sidebar and comments out.

Download the portable Windows x64 ZIP, extract it, and open `Framelet.exe`. **The app interface is in Chinese.** The package includes the .NET runtime. If you're upgrading, quit the previous version first. Framelet keeps your settings.

## Keep your favorite tools in reach

![Default toolbar with region, window, display, scrolling capture, screen recording, and More](docs/images/framelet-preview-toolbar.png)

Drag an icon to reorder it or drop it on **⋯** to move it into the More menu. Open **⋯ → 自定义工具栏** (Customize toolbar) to pick from eight capture modes and the recorder. Framelet remembers your layout. Hidden actions keep their shortcuts.

Drag the Framelet logo to move the whole toolbar. To bring it to another display, move your pointer there and press `Ctrl+Shift+F12`.

## Capture a window or span two displays

Press `Ctrl+PrtSc` and drag a rectangle. Release the mouse to move or resize your selection. To capture a control inside a window, hover over it, cycle through detected layers with `Tab` or `Shift+Tab`, and click when the outline matches. If several web panes share a window, drag a rectangle around the pane you want.

| Task | Default action |
| --- | --- |
| Capture one display | Press `PrtSc`, check the display number and scale, then click |
| Start with a window or a control | `Alt+PrtSc` for a window, `Shift+PrtSc` for a control |
| Finish a rectangular selection | `Ctrl+C` copies, `Ctrl+S` saves, and `Enter` uses your output setting (clipboard by default) |
| Work with the selection | Press `E` to annotate, `P` to pin, or `O` to extract text locally |

## Capture an entire article

Scroll to the top, press `Ctrl+Alt+PrtSc`, and choose **框选滚动区域** (Select scrolling region). **Drag around the area to keep, then click inside the column to scroll.** Press `Enter` to start. If you already have a rectangular selection, press `L` to switch to scrolling capture.

In the live preview, a blue dot marks the scroll point and a green outline shows what moved. Framelet keeps one copy of each fixed header or footer it detects.

| Situation | Action |
| --- | --- |
| You want to scroll yourself | Check **由我滚动** before starting, or press `F7` to switch between manual and automatic scrolling |
| Content is loading | Press `F8` to pause or resume. When alignment is uncertain, Framelet pauses and keeps the image so far |
| Wrong pane or misaligned seam | Pause, undo the last segment if needed, scroll back to overlap the end of the preview, and press `F6` to capture one segment |
| You've reached the bottom | Press `F9` to finish with the image so far. `Esc` cancels and discards it |

## After capture

- **Annotate and export** on the main canvas with arrows, text, numbered steps and solid redaction. Fit tall images to width, drag the overview to navigate, then export PNG slices or a multipage PDF.
- **Open the recorder** with `Ctrl+Shift+F9`, pause or resume with `Ctrl+F10`, and finish with `Ctrl+F11`. Silent MP4 uses Windows media components. Optional FFmpeg enables audio recording, video trimming, and lossless WebP export.
- **Customize shortcuts** and choose a light, dark, or system theme. Capture history is off by default. When enabled, it keeps up to eight captures in memory for the current session, up to 96 MiB total. Text recognition uses local Windows OCR and installed language packs.

## Scope and validation

Framelet captures visible pixels, so move any windows covering your target first. Browser tests cover fixed bars, independently scrolling panes, and documents. Page reflows, infinite feeds, and protected content may interrupt capture. Tests simulate negative coordinates, offset screens, and mixed scaling. Recording tests use synthetic frames and audio. Physical mixed-DPI displays and a real microphone still need testing.

[Feature reference (中文)](docs/features.md) · [Validation record (中文)](docs/validation.md)

## Build from source

Requires Windows and .NET SDK **10.0.401**.

```powershell
# Build a self-contained portable package in an empty directory
./scripts/build.ps1 -Publish

# Run image, settings, native MP4, and capture checks
./scripts/test.ps1
```

If the SDK is not on `PATH`, pass `-DotnetPath '<SDK>/dotnet.exe'`. See the [development guide (中文)](docs/development.md) for optional FFmpeg checks, command-line options, and diagnostics.

## Make it better

[Issues](https://github.com/chenzhiyong1994/Framelet/issues) and pull requests are welcome. For a bug report, include reproduction steps, your Windows version, and display scaling.

[User guide (中文)](docs/usage.md) · [Development (中文)](docs/development.md) · [Brand guidelines (中文)](docs/brand.md)

Released under the [MIT License](LICENSE). See [third-party notices](THIRD-PARTY-NOTICES.md) for runtime and optional-component licensing.
