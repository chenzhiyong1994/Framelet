<p align="center"><a href="README.md">简体中文</a> · <strong>English</strong></p>

![Framelet · A preview of multi-display selection and scrolling capture](docs/images/framelet-preview-cover.svg)

<h1 align="center">Framelet</h1>
<p align="center">From one line to a whole page.<br>A small Windows tool for screenshots, annotations, and screen recordings.</p>

<p align="center">
  <a href="https://github.com/chenzhiyong1994/Framelet/releases/latest"><img src="https://img.shields.io/github/v/release/chenzhiyong1994/Framelet?style=flat-square&amp;color=2859E8&amp;label=release" alt="Latest release"></a>
  <img src="https://img.shields.io/badge/Windows-x64-111827?style=flat-square" alt="Windows x64">
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-111827?style=flat-square" alt="MIT License"></a>
</p>

<p align="center">
  <a href="https://github.com/chenzhiyong1994/Framelet/releases/latest"><strong>Download stable for Windows ↗</strong></a>
  &nbsp; · &nbsp; <a href="https://chenzhiyong1994.github.io/Framelet/en.html">Explore the website</a>
  &nbsp; · &nbsp; <a href="docs/usage.md">User guide (中文)</a>
</p>

## Framelet · v0.9.0-preview.1

This guide covers the **local preview**. The download above still links to [stable v0.6.1](https://github.com/chenzhiyong1994/Framelet/releases/latest), which uses the previous Chinese name 帧简. To try the preview, unzip the preview package and open `Framelet.exe`, or build from source below. The app UI is in Chinese.

## Select a target and capture

1. Press `Ctrl+PrtSc`. Check the monitor number, display scale and window hint. Cycle through detected native windows and controls with `Tab` or `Shift+Tab`, or drag a region across displays.
2. Move or resize the selection with its eight handles. Use `Ctrl+C` to copy, `Ctrl+S` to save, `E` to annotate, `P` to pin, or `O` for local text recognition. `Enter` uses your current output choice. New profiles default to the clipboard.
3. For an article, select the body column, press `L`, **click inside the body**, then press `Enter`. A blue dot marks the scroll point. The green outline shows where motion was detected. Avoid sidebars and floating controls.

### While scrolling

| Situation | Action |
| --- | --- |
| Toolbar is on another display | Move the pointer to the desired screen and press `Ctrl+Shift+F12` |
| Prefer to scroll manually from the start | Press `Ctrl+Alt+PrtSc` and choose manual mode |
| Content is loading, focus changed or the bottom is unclear | `F8` pauses or resumes, `F9` keeps accepted content, `Esc` cancels |
| Wrong pane or seam | Pause, undo the last segment if needed, return to the end of the preview and press `F6` to sample once. Switch modes with `F7` |

Web panes may share a single window. Select just the column you want. Framelet checks the moving region against the point you selected and pauses when the target is obstructed or alignment is uncertain. Pages with hidden scrollbars may need `F9` to finish. [User guide (中文)](docs/usage.md)

## After capture

- **Annotate and export** on the main canvas with arrows, text, numbered steps and solid redaction. Fit tall images to width, drag the overview to navigate, then export PNG slices or a multipage PDF.
- **Record** with `Ctrl+Shift+F9`, pause or resume with `Ctrl+F10`, and finish with `Ctrl+F11`. Silent MP4 uses Windows media components. Optional FFmpeg enables audio recording, video trimming and lossless WebP export.
- **Preferences and privacy** include per-action shortcuts, light, dark and system themes. Optional history stays in memory for this run, up to eight captures and 96 MiB in total. Text recognition uses local Windows OCR and installed language packs.

## Scope and validation

Tests simulate negative coordinates, offset screens and mixed scaling. Physical mixed-DPI displays still need testing. Browser fixtures cover fixed bars, independently scrolling columns and document content. Dynamic layout, infinite feeds and protected content may interrupt capture. Recording tests use synthetic frames and audio. A real microphone has yet to be verified.

[Feature reference (中文)](docs/features.md) · [Validation record (中文)](docs/validation.md)

## Build from source

Requires Windows and .NET SDK **10.0.401**.

```powershell
# Build a self-contained portable package; the output directory must be empty
./scripts/build.ps1 -Publish

# Run image, settings, native MP4, and capture checks
./scripts/test.ps1
```

If the SDK is not on `PATH`, pass `-DotnetPath '<SDK>/dotnet.exe'`. See the [development guide (中文)](docs/development.md) for optional FFmpeg checks, command-line options, and diagnostics.

## Make it better

[Issues](https://github.com/chenzhiyong1994/Framelet/issues) and pull requests are welcome. For a bug report, include reproduction steps, your Windows version, and display scaling.

[User guide (中文)](docs/usage.md) · [Development (中文)](docs/development.md) · [Brand guidelines (中文)](docs/brand.md)

Released under the [MIT License](LICENSE). See [third-party notices](THIRD-PARTY-NOTICES.md) for runtime and optional-component licensing.
