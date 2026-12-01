# Ready Zoom and Record

Screen zoom, screen capture, screen recording and drawing on screen for Windows 10 and 11, a companion to Ready
Launcher. It runs in the notification area (the tray). **Left-click the tray icon** for the menu with everything;
right-click it for a short menu.

![icon](app-icon-256.png)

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

**Live zoom** magnifies the live screen (1.5×–3×) while everything keeps working, full screen or as a lens that follows
the mouse. Ctrl+Alt+wheel zooms and Esc stops. The picture no longer shakes while zooming: the magnifier only accepts
whole-pixel areas, so it is shifted by the leftover fraction of a pixel each frame.

## Screen capture
Region (with a pixel loupe; arrow keys nudge the pointer by 1 px), full screen, window (click it), window from a list
(captures a window's own pixels even when it is covered; minimized windows are restored first), last region,
**scrolling capture** (scrolls a window and stitches it into one tall picture; toolbars, sticky headers and the
scrollbar are kept once rather than repeated), and **full web page** (the same, starting from the top of the page).
An optional 3, 5 or 10 second delay is in the menu.

After a capture, the **save menu** offers:
* **Save**: straight to your folder, using your file type (PNG, JPEG, BMP, TIFF, GIF) and name pattern
  (`{date} {time} {type} {window} {computer}`). Settings › Capture.
* **Save as…**, **Copy**, **Print…** (fits the page, turned to landscape for wide pictures).
* **Draw on it**: the same drawing tools, including text and pixelate for hiding private details.
* **Open in ▾**: picture apps found on this PC (Paint, Paint.NET, Photoshop, GIMP and whatever Windows offers in
  "Open with" for PNG files) plus any you add. Choose which show in Settings › Capture.
* **Copy text**: reads the text in the picture with Windows' own offline text recognition.
* **Pin to screen**: keeps the picture on top; drag to move, wheel to resize, Ctrl+wheel to see through.

Settings › Capture › "After a capture" can skip the menu and save and/or copy straight away.

## Screen recording
Record a region, a window or the whole screen to MP4 at full resolution, at 60 or 30 fps. Optionally record the
computer's sound, the microphone, or both (mixed). It counts down 3-2-1, then shows a small bar with the time, pause,
stop and discard; the bar and the dashed frame around the area never appear in the video. When you stop, a window
plays the recording; drag the ends of the bar (or press I and O) to **trim** it, then Save, Save as, Copy file or
Discard.

**GIF / WebM ▾** in that window saves the kept part in other formats:

* **Animated GIF** (built in, nothing to install): frame rate 5–30 fps (shows how many frames that makes), width,
  number of colours (16–256), dithering, playback speed (0.5×–4×) and loop forever or play once. Each frame stores
  only what changed, so screen recordings make small GIFs.
* **WebM** (needs the free ffmpeg tool, found automatically or chosen in Settings › Recording; for example
  `winget install Gyan.FFmpeg`): resolution, automatic quality or a fixed bit rate, a **file size limit** (it lowers
  the frame rate or resolution when a clip can't fit otherwise, and re-encodes until it fits), frame rate, playback
  speed, sound on/off and its quality (Opus), VP9 or VP8, encoding speed, and encoding on an Intel graphics card
  (Quick Sync) where available.

Frames come from Windows Graphics Capture and are encoded by the graphics card's H.264 encoder (HEVC above 4K) through
Media Foundation, on the same GPU device. A 2560×1440 test recorded a steady 60 fps with no dropped frames.

## Draw on screen
Draws over the live screen (videos keep playing underneath) with the same tools. W toggles a whiteboard, K a
blackboard, and Enter (or the camera button) captures the screen with your drawing and opens the save menu. Esc stops.

## GPU or CPU
**Settings › Graphics › Renderer.** GPU (default) draws still zoom with DirectX and runs live zoom on the Windows
Magnification engine; CPU draws everything with GDI. **Graphics card** sets Windows' per-app GPU preference.
Recording always uses the graphics card's video encoder.

## Tray and startup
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
  `--test-update pretendVersion out scratch.exe` (downloads the latest release and swaps it in for a scratch copy).
  Each writes its result to a `.txt` next to the output. `READYZOOM_FRAME_DUMP=file.png` makes the CPU live renderer
  save one frame.
