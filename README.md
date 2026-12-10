# Ready Zoom and Record

<img src="docs/screenshots/capture-menu.png" align="right" width="330" alt="The capture menu that opens from the tray icon">

Screen zoom, screen capture, screen recording and drawing on screen for Windows 10 and 11, a companion to Ready
Launcher. It runs in the notification area (the tray). **Left-click the tray icon** for the menu with everything
(right); right-click it for a short menu.

<img src="app-icon-256.png" width="96" alt="Ready Zoom and Record icon">

<br clear="right">

![Still zoom: the screen frozen at 2× with a circle, an arrow, a highlight and a tick drawn on it](docs/screenshots/still-zoom.png)
*Still zoom at 2×, with the drawing toolbar along the top.*

## Install
Download from [Releases](https://github.com/seenixh/ReadyZoomAndRecord/releases/latest):

* **ReadyZoomAndRecord-*version*-Setup.exe** installs it for your Windows account only, in
  `%LOCALAPPDATA%\Programs\Ready Zoom and Record`, with a Start menu shortcut. No administrator needed; uninstall it from
  Windows Settings › Apps.
* **ReadyZoomAndRecord.exe** is the program on its own: put it in any folder and run it.

Both include .NET, so nothing else needs installing. Windows 10 (version 2004 or later) or Windows 11, 64-bit. The files
aren't code-signed, so SmartScreen may say "Windows protected your PC" the first time: **More info › Run anyway**.

WebM export uses [ffmpeg](https://ffmpeg.org/), which isn't included: `winget install Gyan.FFmpeg`, or point
**Settings › Recording** at an `ffmpeg.exe`.

## Default keyboard shortcuts
All of them can be changed or cleared in **Settings › Shortcuts**.

| Shortcut | Does |
|---|---|
| Ctrl+Alt+1 | Still zoom (mode 1) |
| Ctrl+Alt+2 / Ctrl+Alt+3 | Live zoom, full screen (mode 2) / live lens |
| Ctrl+Alt+= / Ctrl+Alt+− | Zoom in / out in whichever zoom is open |
| Ctrl+Alt+4 | Capture a region (or click a window) |
| Ctrl+Alt+5 | Capture the screen the mouse is on |
| Ctrl+Alt+6 | Capture a window (click it) |
| Ctrl+Alt+7 | Scrolling capture |
| Ctrl+Alt+8 | Record a region (press again to stop) |
| Ctrl+Alt+9 | Draw on screen |
| Ctrl+Alt+0 | The capture menu (same as clicking the tray icon) |

Window from list, last region, full web page, record window and record screen have no shortcut until you give them one.

## Zoom
**Still zoom** freezes the monitor under the mouse. Zoom from 1.5× up to **pixel level (16×)**: from 4× pixels are
shown as crisp blocks, and from 8× a grid appears between them. Move the mouse to look around, and draw with the
toolbar (pen, highlighter, line, arrow, rectangle, ellipse, text, pixelate, eraser, 8 colors). Ctrl+C copies the view,
Ctrl+S saves it, C copies the color under the mouse, F1 lists every key, and 9 jumps to the maximum zoom.

![Still zoom at pixel level: every screen pixel is a block with a grid between them, and the position and colour under the mouse in the corner](docs/screenshots/pixel-zoom.png)
*Pixel level (16×), with the grid and the position and colour of the pixel under the mouse (I shows or hides it).*

**Live zoom** magnifies the live screen (1.5×–3×) while everything keeps working, full screen or as a lens that follows
the mouse. Ctrl+Alt+wheel zooms and Esc stops. The picture no longer shakes while zooming: the magnifier only accepts
whole-pixel areas, so it is shifted by the leftover fraction of a pixel each frame.

![The live zoom lens magnifying the top of a chart three times while the rest of the screen stays normal](docs/screenshots/live-lens.png)
*The live lens at 3×: it follows the mouse, and everything under it keeps working.*

## Screen capture
Region (with a pixel loupe; arrow keys nudge the pointer by 1 px), full screen, window (click it), window from a list
(captures a window's own pixels even when it is covered; minimized windows are restored first), last region,
**scrolling capture** (scrolls a window and stitches it into one tall picture; toolbars, sticky headers and the
scrollbar are kept once rather than repeated), and **full web page** (the same, starting from the top of the page).
An optional 3, 5 or 10 second delay is in the menu.

![Selecting a region: the screen is dimmed except the selected card, with its size above it and a pixel loupe beside the pointer](docs/screenshots/region-select.png)
*Selecting a region: its size is shown above it, and the loupe shows the pixels, position and colour under the pointer.*

<img src="docs/screenshots/capture-result.png" align="right" width="430" alt="The save menu after a capture: Save, Save as, Copy, Print, Draw on it, Open in, Copy text and Pin to screen">

After a capture, the **save menu** (right) offers:
* **Save**: straight to your folder, using your file type (PNG, JPEG, BMP, TIFF, GIF) and name pattern
  (`{date} {time} {type} {window} {computer}`). Settings › Capture.
* **Save as…**, **Copy**, **Print…** (fits the page, turned to landscape for wide pictures).
* **Draw on it**: the same drawing tools, including text and pixelate for hiding private details.
* **Open in ▾**: picture apps found on this PC (Paint, Paint.NET, Photoshop, GIMP and whatever Windows offers in
  "Open with" for PNG files) plus any you add. Choose which show in Settings › Capture.
* **Copy text**: reads the text in the picture with Windows' own offline text recognition.
* **Pin to screen**: keeps the picture on top; drag to move, wheel to resize, Ctrl+wheel to see through.

Settings › Capture › "After a capture" can skip the menu and save and/or copy straight away.

**Keep the file under** (in the save menu and Settings › Capture) sets a file size, for forms and chats that limit
uploads. Saving keeps the full picture whenever it can: JPEG quality comes down (no lower than 40), and PNG, TIFF, BMP and
GIF switch to the picture's exact colours or a 256-colour palette. Only if that still isn't small enough is the picture
made smaller, as large as fits. The save menu shows what it will do before you save, for example *PNG, 256 colours, 115 KB*
or *1289 × 725, 256 colours, 60 KB*. Copy and Open in always use the full picture.

<br clear="right">

## Screen recording
Record a region, a window or the whole screen to MP4 at full resolution, at 60 or 30 fps. Optionally record the
computer's sound, the microphone, or both (mixed). It counts down 3-2-1, then shows a small bar with the time, pause,
stop and discard; the bar and the dashed frame around the area never appear in the video.

![Recording a region: a dashed frame around the area and a small bar above it with the time, pause, stop, discard, sound and size](docs/screenshots/recording.png)
*Recording a region. The bar and the dashed frame are only on screen, not in the video.*

When you stop, a window plays the recording; drag the ends of the bar (or press I and O) to **trim** it, then Save,
Save as, Copy file or Discard.

**Keep the file under** (in that window and Settings › Recording) is for upload limits: Save, Save as and Copy file
re-encode a recording, or the part you keep, that would be bigger. The bit rate comes down first, then the frame rate
(no lower than 15 fps), and the resolution only when the budget is too thin for it. The window says beforehand what it
will do, e.g. *It is about 21.7 MB. Saving re-encodes it to fit: 2560 × 1440, 15 fps.* This uses Windows' own (hardware)
encoder, so it is quick and needs nothing installed.

![The recording window: the video, a trim bar with both ends dragged in, "keeping 0:02.0 – 0:09.2", and the Save buttons](docs/screenshots/recording-editor.png)

**GIF / WebM ▾** in that window saves the kept part in other formats:

<p>
  <img src="docs/screenshots/export-gif.png" width="49%" align="top" alt="Save as GIF: frame rate, width, colours, playback speed, dithering and loop">
  <img src="docs/screenshots/export-webm.png" width="49%" align="top" alt="Save as WebM: resolution, quality, file size limit, frame rate, speed, sound, codec and encoding speed">
</p>

* **Animated GIF** (built in, nothing to install): frame rate 5–30 fps (shows how many frames that makes), width,
  number of colours (16–256), dithering, playback speed (0.5×–4×), loop forever or play once, and a **file size limit**
  (a GIF that comes out bigger is made again with dithering off, a lower frame rate, fewer colours, and only then a
  narrower picture). Each frame stores only what changed, so screen recordings make small GIFs.
* **WebM** (needs the free ffmpeg tool, found automatically or chosen in Settings › Recording; for example
  `winget install Gyan.FFmpeg`): resolution, automatic quality or a fixed bit rate, a **file size limit** (it lowers
  the frame rate first and the resolution last when a clip can't fit otherwise, and re-encodes until it fits), frame rate, playback
  speed, sound on/off and its quality (Opus), VP9 or VP8, encoding speed, and encoding on an Intel graphics card
  (Quick Sync) where available.

Frames come from Windows Graphics Capture and are encoded by the graphics card's H.264 encoder (HEVC above 4K) through
Media Foundation, on the same GPU device. A 2560×1440 test recorded a steady 60 fps with no dropped frames.

## Draw on screen
Draws over the live screen (videos keep playing underneath) with the same tools. W toggles a whiteboard, K a
blackboard, and Enter (or the camera button) captures the screen with your drawing and opens the save menu. Esc stops.

![Drawing on screen: a circle round a chart's peak, arrows, a highlighted sentence, a box round a table row and a text note](docs/screenshots/draw.png)

## GPU or CPU
**Settings › Graphics › Renderer.** GPU (default) draws still zoom with DirectX and runs live zoom on the Windows
Magnification engine; CPU draws everything with GDI. **Graphics card** sets Windows' per-app GPU preference.
Recording always uses the graphics card's video encoder.

## Settings, tray and startup
Every option is in **Settings**: the gear in the capture menu, or **Settings…** when you right-click the tray icon.
Changes apply straight away.

![Settings, open at the Still zoom page: maximum zoom up to 16× pixels, starting zoom, zoom step and display options](docs/screenshots/settings.png)

Closing or minimizing Settings keeps Ready Zoom and Record in the tray. **Start with Windows** adds a normal per-user Run entry
(`ReadyZoomAndRecord.exe --tray`); no admin rights, services or scheduled tasks.

## Command line
A second copy passes the command to the running one (for shortcuts, a Stream Deck or scripts):

```
ReadyZoomAndRecord.exe --still | --live | --lens | --in | --out | --stop
ReadyZoomAndRecord.exe --menu | --region | --screen | --window | --windowlist | --lastregion | --scroll | --webpage
ReadyZoomAndRecord.exe --record | --recordwindow | --recordscreen   (run again to stop)
ReadyZoomAndRecord.exe --draw | --settings | --tray | --exit
```

## Updates
**Settings › Updates** shows the version, checks GitHub for a newer release and installs it: it downloads the release's
`ReadyZoomAndRecord.exe`, checks its size, its SHA-256 against GitHub's and that it really is a newer Ready Zoom and Record,
then swaps it in for the running copy and restarts (settings are kept). This works for installed and stand-alone copies alike.
With **Check for updates automatically** on, it looks once a day and says in the tray when there's something new; nothing is
downloaded until you choose to. A check is one request to GitHub's releases API and sends nothing about you.
The same page links to this repository, its releases and issues.

## Files
* Settings: `%APPDATA%\Ready Zoom and Record\settings.json`, errors in `ReadyZoomAndRecord.log` beside it.
* Captures: `Pictures\Ready Zoom and Record`; recordings: `Videos\Ready Zoom and Record` (both changeable). Recordings are written to
  `%TEMP%\Ready Zoom and Record` until you save them.
* Source: `src\`. Build with `build.cmd` (or `.\build.ps1`), which writes `bin\ReadyZoomAndRecord.exe`. It needs the .NET 10
  SDK to build and the .NET 10 Desktop Runtime to run; `.\build.ps1 -SelfContained` makes a bigger exe that doesn't.
* `.\release.ps1` makes a release in `dist\<version>\`: the installer (with [Inno Setup 6](https://jrsoftware.org/isinfo.php),
  from `installer\ReadyZoomAndRecord.iss`) and the stand-alone exe, both with .NET included. The version is `<Version>` in
  `ReadyZoomAndRecord.csproj`; tag the release `v<version>` and attach both files.
* `make-icon.ps1` redraws `app.ico`.
* Testing aids (run without the tray app):
  `--test-record seconds file.mp4 [screen|region|window] [mic] [nosound]`, `--test-trim in.mp4 out.mp4 start end`,
  `--test-scroll out.png`, `--test-ocr picture.png out`, `--test-winsnap out.png`, `--test-editors out`,
  `--test-gif in.mp4 out.gif fps width colours dither(0/1) speed start end`,
  `--test-webm in.mp4 out.webm height kbps sizeMB audio(0/1) vp9|vp8 gpu(0/1) speed start end`,
  `--test-update pretendVersion out scratch.exe` (downloads the latest release and swaps it in for a scratch copy),
  `--test-fitimage in.png out.(png|jpg|bmp|tif|gif) limitKB [jpegQuality]`, `--test-fitmp4 in.mp4 out.mp4 limitMB start end [fps]`,
  `--test-fitgif in.mp4 out.gif limitMB fps width start end`.
  Each writes its result to a `.txt` next to the output. `READYZOOM_FRAME_DUMP=file.png` makes the CPU live renderer
  save one frame.
