# Ready Zoom and Record

<img src="docs/screenshots/capture-menu.png" align="right" width="330" alt="The menu that opens from the tray icon: capture, recording, draw and zoom buttons, with on/off boxes for the mouse pointer, desktop icons, computer sound, microphone and mouse clicks">

Screen zoom, screen capture, screen recording and drawing on screen for Windows 10 and 11, a companion to Ready
Launcher. It runs in the notification area (the tray). **Left-click the tray icon** for the menu with everything
(right); right-click it for a short menu. Under the capture buttons are on/off boxes for the mouse pointer and
[desktop icons](#screen-capture) in pictures, and under the recording buttons for the computer's sound, the microphone,
the mouse pointer and [mouse clicks](#screen-recording) in recordings: the same settings as in Settings, at hand. The
recording ones wait while a recording runs.

<img src="app-icon-256.png" width="96" alt="Ready Zoom and Record icon">

<br clear="right">

![Still zoom: the screen frozen at 2× with a circle, an arrow, a highlight and a check mark drawn on it](docs/screenshots/still-zoom.png)
*Still zoom at 2×, with the drawing toolbar along the top.*

## Install
Download from [Releases](https://github.com/seenixh/ReadyZoomAndRecord/releases/latest):

* **ReadyZoomAndRecord-*version*-Setup.exe** installs it for your Windows account only, in
  `%LOCALAPPDATA%\Programs\Ready Zoom and Record`, with a Start menu shortcut. No administrator needed; uninstall it from
  Windows Settings › Apps. It's a silent installer: it asks nothing, shows only its progress for a few seconds and starts
  the app (over an installed copy, it closes that copy first and starts the new one in the tray). The usual Inno Setup
  switches still work: `/VERYSILENT` shows nothing at all and `/SILENT` only the progress (neither starts the app),
  `/TASKS="desktopicon"` adds a desktop shortcut, `/DIR="folder"` installs somewhere else.
* **ReadyZoomAndRecord.exe** is the program on its own: put it in any folder and run it.

Both include .NET, so nothing else needs installing. Windows 10 (version 2004 or later) or Windows 11, 64-bit. The files
aren't code-signed, so SmartScreen may say "Windows protected your PC" the first time: **More info › Run anyway**.

WebM export uses [ffmpeg](https://ffmpeg.org/), which isn't included: `winget install Gyan.FFmpeg`, or point
**Settings › Recording** at an `ffmpeg.exe`.

## Default keyboard shortcuts
All of them can be changed or cleared in **Settings › Shortcuts**.

**Avoid the Alt key in your own shortcuts.** Pressing Alt tells the app in front to close its menus: Chrome (and often
Firefox) closes an open right-click menu, and File Explorer can leave boxed letters showing on its menus. So a shortcut
that uses Alt can't zoom in on or capture an open menu. Ctrl+Shift shortcuts, like the defaults, don't have this
problem. Settings › Shortcuts says so at the top and marks every shortcut that uses Alt.

| Shortcut | Does |
|---|---|
| Ctrl+Shift+1 | Still zoom (mode 1) |
| Ctrl+Shift+2 / Ctrl+Shift+3 | Live zoom, full screen (mode 2) / live lens |
| Ctrl+Shift+= / Ctrl+Shift+− | Zoom in / out in whichever zoom is open |
| Ctrl+Shift+4 | Capture a region (or click a window) |
| Ctrl+Shift+5 | Capture the screen the mouse is on |
| Ctrl+Shift+6 | Capture a window (click it) |
| Ctrl+Shift+7 | Scrolling capture |
| Ctrl+Shift+8 | Record a region (press again to stop) |
| Ctrl+Shift+9 | Draw on screen |
| Ctrl+Shift+0 | The capture menu (same as clicking the tray icon) |

Window from list, last region, full web page, record window, record screen and add capture have no shortcut until you
give them one.

## Zoom
**Still zoom** freezes the monitor under the mouse. Zoom from 1.5× up to **pixel level (16×)**: from 4× pixels are
shown as crisp blocks, and from 8× a grid appears between them. Move the mouse to look around, and draw with the
toolbar (see [Drawing](#drawing)). Ctrl+C copies the view,
Ctrl+S saves it, C copies the color under the mouse, F1 lists every key, and 9 jumps to the maximum zoom.

![Still zoom at pixel level: every screen pixel is a block with a grid between them, and the position and color under the mouse in the corner](docs/screenshots/pixel-zoom.png)
*Pixel level (16×), with the grid and the position and color of the pixel under the mouse (I shows or hides it).*

**Live zoom** magnifies the live screen (1.5×–3×) while everything keeps working, full screen or as a lens that follows
the mouse. Ctrl+Shift+wheel zooms and Esc stops. The picture no longer shakes while zooming: the magnifier only accepts
whole-pixel areas, so it is shifted by the leftover fraction of a pixel each frame.

![The live zoom lens magnifying the top of a chart three times while the rest of the screen stays normal](docs/screenshots/live-lens.png)
*The live lens at 3×: it follows the mouse, and everything under it keeps working.*

## Screen capture
Region (with a round pixel loupe whose crosshair lines up with single pixels; arrow keys nudge the pointer by 1 px,
or 10 px with Shift, and C copies the color under the pointer as #RRGGBB),
full screen, window (click it), window from a list
(captures a window's own pixels even when it is covered; minimized windows are restored first), last region,
**scrolling capture** (scrolls a window and stitches it into one tall picture; toolbars, sticky headers and the
scrollbar are kept once rather than repeated), and **full web page** (the same, starting from the top of the page).
For a scrolling capture, click the part that scrolls: the wheel turns where you click, so in a page with a side menu or
a second panel it scrolls the part you picked, and side columns that stay put are left out of the picture. Pages that
load more as you reach the bottom get time to load. It stops at the end, at the height limit (Settings › Capture), when
you press Esc or right-click, or if another window comes up over the part being scrolled. Each scrolling capture is
described step by step in `ScrollCapture.log` in the settings folder; turn on Settings › Capture › Keep the screens of
the last scrolling capture to also keep the pictures it took, for troubleshooting.
An optional delay (1, 2, 3, 5 or 10 seconds) is in the menu, to open a menu or hover over something first. While one is
set, the menu's delay button is red and says so in bold ("3 s delay active"), and blinks once as the menu opens. The
countdown is a large box at the top center of the screen: the seconds left and **DELAY ACTIVE**, in red. When the mouse
comes toward it, it moves to the bottom center (and back up when the mouse comes there), so it's never in the way; clicks
go through it, and it isn't in the picture. The screen dims for the selection only when it ends; press a capture shortcut
again during the countdown to cancel it. The window shortcut can also take the window in front right away,
and window pictures can be taken as they look on screen or as just the window, leaving out anything in front of it
(Settings › Capture › Window captures). A camera sound on each capture is optional.

**Hide desktop icons** (Settings › Capture, off to start with) keeps the icons on the desktop, and their names, out of
pictures: they disappear for the moment the screen is read (about a tenth of a second) and come straight back. Only the
window holding the icons is hidden; the Windows setting "Show desktop icons" and the icons' places are not changed.
File names inside File Explorer or other windows can't be told apart from other text, so capture just the window or
region you need, or use Hide details or Pixelate afterward.

![Selecting a region: the screen is dimmed except the selected card, with its size above it, a round pixel loupe beside the pointer, and the keys listed in the top-left corner](docs/screenshots/region-select.png)
*Selecting a region: its size is shown above it, and the round loupe shows the pixels under the pointer, with a crosshair
whose four bars point to the pointer's pixel, and its position and color. The keys are listed in a corner; the list moves
to the other top corner when the pointer comes onto it.*

<img src="docs/screenshots/capture-result.png" align="right" width="430" alt="The save menu with three captures side by side, numbered 1 to 3 with a caption under each, an accent-colored Layout button, and a thumbnail for each with its caption below: Save, Save as, Add capture, Copy, Print, Draw on it, Open in, Copy text, Hide details and Pin to screen, and Keep the file under">

After a capture, the **save menu** (right) offers:
* **Save**: straight to your folder (or a folder in it for each day, month or year), using your file type (PNG, JPEG,
  BMP, TIFF, GIF) and [file name](#file-names). Settings › Capture.
* **Save as…**.
* **Add capture** (A): adds another capture to this one, in the same picture. See [Adding captures](#adding-captures).
* **Copy**, **Print…** (see [Printing](#printing)).
* **Draw on it**: the same [drawing tools](#drawing), including pixelate for hiding private details and Copy & Cut for
  copying or cutting out a part of the picture, plus the [picture tools](#the-capture-editor): crop, turn, resize, canvas size, invert and grayscale. The window
  fits the whole toolbar, and Done, Copy and Cancel are always visible.
* **Open in ▾**: **Ready Zoom and Record editor** first (the picture moves to an editor window of its own and the menu
  closes; save from there), then **Ready Zoom and Record viewer** (the picture stays open to look at: see
  [The viewer](#the-viewer)), then picture apps found on this PC (Paint, Paint.NET, Photoshop, GIMP and whatever Windows
  offers in "Open with" for PNG files) plus any you add. Choose which show in Settings › Capture.
* **Copy text**: reads the text in the picture with Windows' own offline text recognition.
* **Hide details** (H): finds the email addresses and phone numbers (and other long numbers, such as card numbers) in
  the picture with the same text recognition, on this computer, and pixelates them in the drawing window. Each is a
  pixelated area you can move, resize or delete, and one Ctrl+Z takes them all back. Text recognition can miss things,
  so look over the rest; Pixelate (X) covers anything else.
* **Pin to screen**: keeps the picture on top; drag to move, wheel to resize, Ctrl+wheel to see through.

Settings › Capture › "After a capture" can skip the menu and save and/or copy right away, or open the picture in
the editor. Other options there: copy the saved file's path to the clipboard (to paste into a chat or an upload box),
use at most 256 colors for PNG, BMP and TIFF, ask for the JPEG quality (or 256 colors) each time with the file size
shown as you choose, and turn off the "Saved" messages.

**Keep the file under** (in the save menu and Settings › Capture) sets a file size, for forms and chats that limit
uploads. Saving keeps the full picture whenever it can: JPEG quality comes down (no lower than 40), and PNG, TIFF, BMP and
GIF switch to the picture's exact colors or a 256-color palette. Only if that still isn't small enough is the picture
made smaller, as large as fits. The save menu shows what it will do before you save, for example *PNG, 256 colors, 115 KB*
or *1289 × 725, 256 colors, 60 KB*. Copy and Open in always use the full picture. Scrolling and web page captures are
always saved at full size, since a tall page made to fit would be too small to read.

<br clear="right">

### Adding captures
**Add capture** (A in the save menu, or the + button and Picture › Add another capture in the editor) joins more
captures into one picture, for a before-and-after, a set of steps or a few windows side by side:

* **The bar.** The menu steps aside and a small bar at the top of the screen offers **Region**, **Window**, **Screen**
  and **In 3 s** (the screen, after 3 seconds to open a menu or point at something), so you can first go to what you
  want and then pick one there. **More ▾** has Last region, Window from a list, Scrolling capture, **A picture file…** and
  **Paste from the clipboard**. Your capture shortcuts and the tray menu work too. **Back** (or the tray menu's *Back to
  the capture*) returns without adding. The bar never shows up in pictures.
* **Pictures you already have.** In the save menu, Ctrl+V adds the picture on the clipboard (or picture files copied in
  File Explorer), and picture files can be dropped on it.
* **Layout ▾** (the colored button at the top of the save menu once there are two or more): **side by side**,
  **stacked**, **auto** (rows that come out closest to square) or **each capture floats** (see below);
  **the same height** as the first (the same width when stacked), so a small capture isn't lost beside a big one; **no,
  thin or wide gaps**; a **white, dark or transparent** background (transparent in PNG and TIFF files); and **step
  numbers** 1, 2, 3 in the corner of each. Settings › Capture › Adding captures has the same choices; the editor uses them
  to place a capture it adds.
* **Each capture floats** (Layout ▾): drag any capture in the preview to put it anywhere, over the others or apart
  from them. The one you drag comes to the front, and the picture grows or shrinks to just fit them. A new capture
  comes in beside the others, and clicking the preview still opens Draw on it; what you draw where captures overlap
  stays with the one on top. **Open in › Ready Zoom and Record editor** keeps every capture floating there (with its
  caption and number), so you can resize them too.
* **The thumbnails** under the preview, one for each capture: drag one onto another to move it (or right-click: Move
  left, Move right), type a **caption** to show under it in the picture, double-click to draw on that capture by itself,
  and × (or Ctrl+Z for the newest) takes it out.
* **Drawing on the joined picture** (Draw on it) keeps the captures apart: what you draw over each one stays with it when
  you move them or change the layout. Cropping, turning or resizing the whole picture makes it one picture from then on.
* **In the editor, every capture floats.** Add capture there (whatever the layout) turns the picture so far and the new capture into pictures
  of their own on one canvas, the new one to the right or below as the layout says, and from then on you arrange them
  however you like: drag a capture anywhere (the one you press comes over the others), or a corner to resize it (it keeps
  its shape; Shift stretches it). The canvas grows when you drop one past its edge, and **Fit the canvas** (on the row at
  the top while a capture is selected, or Picture › Fit the canvas to the captures) trims or grows it to just what is on
  it. Your drawings stay over the captures and where you put them (Shift+click them with a capture to move them
  together). A cut, invert or grayscale makes the captures part of the picture, and Ctrl+Z floats them again.
* **Save as… › Each as its own file** saves every capture as a file of its own in your capture folder, in order, without
  the captions and numbers.
* **Nothing is lost by accident.** Exiting Ready Zoom and Record (or the installer) while the menu holds several
  captures, or while it waits for another, brings it back and asks whether to save it first, and updates wait until you
  are done.

The **Add capture** shortcut (none to start with; Settings › Shortcuts) starts adding to the save menu or editor in
front, and while adding goes back to it without one.

### File names
Settings › Capture › File names offers ready-made names (*Ready Zoom and Record 2026-12-10 20.08.15*, *Screenshot …*,
*Notepad 2026-12-10 …*, *Capture 001* and more), or type your own and add the parts that change with buttons: date,
time, type (Region, Window…), window name, number (001, 002… one more for every file), computer name and user name. The
date can be 2026-12-10, 10-12-2026, 12-10-2026, 20261210 or 10 Dec 2026, and the time 20.08.15, 20-08-15, 200815 or
8.08.15 PM. An example updates as you type, and *Start again at 001* resets the number.

### Printing
**Print…** (Ctrl+P in the save menu and the editor) opens a print window with a preview of the page as it will print:
the printer (the last one used is remembered), copies, orientation (automatic turns the page to landscape for wide
pictures), the size (fit to the page, with shrink and/or enlarge; a percentage of that, such as 50%; or an exact width
or height in inches, centimeters or millimeters, the other side following the picture's shape; it shows the size the
picture will print at), rotate the picture to suit the page, center it, margins, the date and time at the bottom, and
full color, grayscale or black and white, with or without inverted colors (saves ink with dark-mode screenshots).
*Windows print window…* there opens the Windows one for paper size, quality and the printer's own settings. The same
options are in Settings › Printing; with *Show the print window every time* off, Print goes straight to the Windows
print window and uses them as they are.

## Screen recording
Record a region, a window or the whole screen to MP4 at full resolution, at 60 or 30 fps. Optionally record the
computer's sound, the microphone, or both (mixed). It counts down 3-2-1 (Stop or the shortcut during the countdown
calls it off), then shows a small bar with the time, pause, stop, discard and draw; the bar and the dashed frame around
the area never appear in the video. With the microphone on, the countdown shows a level meter, so you can see it hears
you; Settings › Recording › Test the microphone shows the same meter any time (nothing is recorded).

Also in Settings › Recording, all off to start with, and shown in region and full-screen recordings (a window recording
captures only that window):
* **Show mouse clicks**: a ring where you click, yellow for the left button and blue for the right.
* **Show keyboard shortcuts**: shortcuts such as Ctrl + C, and keys like Enter, Tab or the arrows, appear at the bottom
  of the video. Plain typing is never shown, so passwords and text stay out of it. The keys are read with Windows' Raw
  Input only while recording, never changed or blocked, and nothing is kept.
* **Hide desktop icons**: the same setting as in Capture; the icons stay hidden from the countdown until the recording
  stops. If Ready Zoom and Record ever ended while they were hidden, they come back the next time it starts (or when you
  sign out, or Explorer restarts).
* **Show the webcam in a corner**: a round picture of you in the bottom-right corner (small, medium or large); drag it
  anywhere while recording. The camera comes on just before the countdown and goes off when the recording stops.

**Draw** on the recording bar (or the draw shortcut) opens [Draw on screen](#draw-on-screen) over the recording: what you
draw is in the video, while its toolbar moves to the bottom-left corner and is left out, like the recording bar.

![Recording a region: a dashed frame around the area and a small bar above it with the time, pause, stop, discard, draw, sound and size](docs/screenshots/recording.png)
*Recording a region. The bar and the dashed frame are only on screen, not in the video.*

When you stop, a window plays the recording; drag the ends of the bar (or press I and O) to **trim** it, then Save,
Save as, Copy file or Discard. To **cut a part out of the middle**, put the playhead where it starts and press X (or the
scissors): the part turns red, its ends can be dragged, and right-clicking it puts it back. Playing skips what is cut,
and Save, Copy file, GIF and WebM join the parts that are left.

**Add recording** (the colored button at the top right of that window) records another video and adds it after the
first: the window steps aside and a small bar at the top of the screen starts the next one (Region, Window or Screen;
your recording shortcuts and the tray menu work too), or goes **Back** without one. Add as many as you like. Each
recording then has a tile above the trim bar and keeps **its own trim and cuts**: click a tile (or press Page Up / Page
Down) to show that recording and trim it. Right-click a tile (or use the Recordings menu) to move it earlier or later
(Ctrl+Page Up / Page Down) or take it out (Delete). Save, Save as, Copy file, GIF and WebM make **one video** of the kept
parts, in the tiles' order, at the first recording's size; a recording of another size is fitted in with black bars,
never stretched.

**Effects** (the Effects menu, or the buttons after the scissors) add things that show in the video for a while:

* **Text** (T): click where it goes and type (Enter finishes it, Shift+Enter starts a new line); it shows in a colored box.
* **Arrow** (A) and **Box** (R): drag on the video to point something out.
* **Blur** (B): drag over something to hide, such as a name or a password.
* **Zoom** (Z): drag around a part to show up close; the video glides in to it and back out.

A new effect starts at the playhead and lasts 3 seconds (a blur lasts to the end of the kept part); it is drawn on the
video as it will look, and playing shows the blur and the zoom too. The lane under the trim bar has a bar for each effect:
drag a bar to move it in time, drag its ends to change when it starts or ends, or right-click it for more; [ and ] start
or end the selected one at the playhead. On the video, drag an effect to move it and its corners to reshape it,
double-click a text to change its words, and press Delete to remove the selected one. The color button sets the color of
texts, arrows and boxes. Effects belong to their recording, so they keep their place when you trim it or move it among
the others. Save, Save as, Copy file, GIF and WebM make the video again with the effects, frame by frame, which takes a
while for a long recording (the progress bar shows how far it is).

**Keep the file under** (in that window and Settings › Recording) is for upload limits: Save, Save as and Copy file
re-encode a recording, or the part you keep, that would be bigger. The bit rate comes down first, then the frame rate
(no lower than 15 fps), and the resolution only when the budget is too thin for it. The window says beforehand what it
will do, e.g. *It is about 21.7 MB. Saving re-encodes it to fit: 2560 × 1440, 15 fps.* This uses Windows' own (hardware)
encoder, so it is quick and needs nothing installed. Save and Save as first show a small window with the same choice
and how big the video will be, so the limit can be changed before saving; tick **Don't ask again** there to skip it
(Settings › Recording › Ask about the file size when saving turns it back on).

![The recording window: a text "Start here", an arrow and a box over the video, a trim bar with both ends dragged in and a part cut out in red, the effects lane with a bar for each effect, and the toolbar with save, copy, GIF, WebM, trim, cut and the effect tools](docs/screenshots/recording-editor.png)

**GIF / WebM ▾** in that window saves the kept part in other formats:

<p>
  <img src="docs/screenshots/export-gif.png" width="49%" align="top" alt="Save as GIF: frame rate, width, colors, playback speed, dithering, loop and file size limit">
  <img src="docs/screenshots/export-webm.png" width="49%" align="top" alt="Save as WebM: resolution, quality, file size limit, frame rate, speed, sound, codec and encoding speed">
</p>

* **Animated GIF** (built in, nothing to install): frame rate 5–30 fps (shows how many frames that makes), width,
  number of colors (16–256), dithering, playback speed (0.5×–4×), loop forever or play once, and a **file size limit**
  (a GIF that comes out bigger is made again with dithering off, a lower frame rate, fewer colors, and only then a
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
blackboard, and Enter (or the camera button) captures the screen with your drawing and opens the save menu. Ctrl+C (or
the copy button) copies the screen with your drawing to the clipboard instead. Esc stops.

![Drawing on screen: a circle around a chart's peak, arrows, a highlighted sentence, a box around a table row and a text note](docs/screenshots/draw.png)

## Drawing
Still zoom, draw on screen and **Draw on it** share one toolbar. In a narrow window it wraps onto more rows, so no
button is ever hidden. A second row shows the options for the tool, or for the drawing you have selected.

* **Select and move** (V): click a drawing to select it and drag to move it. The color, thickness and options then
  change that drawing; Delete removes it. To move several at once, drag a box around them from an empty spot
  (Shift+click adds or takes off one more, and Ctrl+A selects them all): dragging any of them moves them all, Delete
  removes them, and one Ctrl+Z undoes it.
* **Grab points**: a selected drawing shows square grab points on its corners and sides; drag one to resize it to the
  size you want. Lines and arrows have a round grab point at each end instead: drag either end to make it longer or
  shorter or to turn it (Shift keeps 45° steps). A shape, line, arrow or pixelated area stays selected after you draw
  it, so you can adjust it right away; picking a color then changes it, and Esc or a click elsewhere lets it go.
  Text boxes, speech bubbles, pen drawings (stretched) and copied parts resize the same way.
* **Rotating**: emoji, symbols, rubber stamps and text have a round blue grab point just beyond each corner; drag one
  to rotate the drawing about its middle (Shift: 15° steps; it settles level or on its side when close). A rotated
  drawing still moves, resizes and can be typed into, and the options row shows **Straighten** to put it back level.
  Ctrl+Z undoes a rotation. Speech bubbles stay level, since their tail points at something.
* **Pen, highlighter, line, arrow, rectangle, ellipse.** **Fill** colors the inside of rectangles, ellipses and pen
  shapes, at 100, 75, 50 or 25 % opacity. The highlighter has its own opacity, from 20 to 80 %. Shift makes squares,
  circles and 45° lines.
* **Text** (T): click and type, or drag a box first: the text then wraps to the box's width. Enter starts a new line;
  Esc, Ctrl+Enter or a click outside finishes. Click a text again to change it, and drag it (or its edge while typing)
  to move it. Its grab points resize the box, even before anything is typed. Font (Arial by default), size in points
  (12 by default, as in Word), bold, italic, underline (Ctrl+B / I / U), bullets or numbering, shadow, and a background
  color with its own opacity; they apply to the whole text. In a list Enter starts the next bullet or number, and
  numbers stay in order when a line is added in between.
* **Speech bubble** (B): drag a box (or click for a standard size) and type. The yellow grab point aims the tail; the
  others resize the bubble. Its outline takes the color, and **Fill** sets the inside (white by default, or none).
* **Counter** (N): each click places the next number in a circle: 1, 2, 3… The thickness button sets its size. Numbers
  carry on from the highest one on the picture, so removing the last one (or Ctrl+Z) gives its number back.
* **Pixelate** (X): light, medium, heavy or very heavy. A pixelated area can be moved or resized, and it pixelates what
  is under it.
* **Copy a part** (M, in still zoom and on the screen; the capture editor has [Copy & Cut](#the-capture-editor) in its
  place): drag a rectangle, or draw a loop freehand, around part of the picture, then drag the copy wherever you want
  it, or drag its grab points to enlarge it (a zoomed-in callout). It can have a border (set by the color and thickness
  buttons) and a shadow.
* **Emoji, symbols and rubber stamps** (J): the smiley button opens a list with two tabs. **Emoji** has faces, hands,
  marks and symbols, arrows, things, and nature. **Symbols** lists its subjects down the side: science, buildings,
  garden, nature, ocean, ships, vehicles, navigation, architecture, animals, sea creatures, ocean items, food items,
  pets, furniture, tools, computers, networks, general shapes, hazardous symbols, danger symbols, airplanes and
  airships, streets, roads, traffic items, and **rubber stamps** (APPROVED, PAID, DRAFT, CONFIDENTIAL, VOID, SIGN HERE
  and more, in red, green or blue ink). The list opens where you left it. Pick one, then click where it goes; each
  click places another. Emoji and symbols are drawn in full color from the Windows emoji font, and stamps as shapes, so
  all of them stay sharp at any size: drag a corner to resize one (it keeps its shape), and the next comes out that size. With one selected, the button in the
  options row swaps it for another emoji, symbol or stamp.
* **Eraser** (E): click or drag over drawings to remove them (it leaves floating captures alone: select one and press Delete for that).
* **Colors**: eight, plus your own. ⊕ opens a color picker (or type a hex code), and *Add to the bar* keeps the
  color on the toolbar (up to 12). Right-click any color, standard or your own, for a small menu: use it, or take it
  off the bar. Right-click ⊕ (or any color) to put the standard colors back.
* **Thickness**: the line button shows the next line's thickness in its color; click it for a list of lines from 2 to
  26 pixels thick (for text: a list of text sizes).

Pixelate and copy a part use the picture under the drawing, so on screen they don't work over the whiteboard or
blackboard.

| Key | Does |
|---|---|
| V, P, H, L, A, R, O, T, B, N, J, X, M, S, C, E | Select, pen, highlighter, line, arrow, rectangle, ellipse, text, speech bubble, counter, emoji, pixelate, copy a part (copy & cut in the capture editor), copy & cut (capture editor), crop (capture editor), eraser |
| 1–9 | The colors, in the order they are on the bar |
| [ / ] | Thinner / thicker (text: smaller / bigger) |
| Ctrl+Z / Ctrl+Y | Undo / redo |
| Ctrl+A | Selects every drawing, to move or delete them together |
| Delete | Removes the selected drawing (or drawings), or every drawing when none is selected |
| Esc | Closes a list, finishes the text or drops the selection; with none of those, closes |

### The viewer
**Open in › Ready Zoom and Record viewer** keeps a capture open as a picture to look at while you work. Its window has only
**Save** (Ctrl+S: to your capture folder), **Save as…** (Ctrl+Shift+S), **Keep on top**, **Minimize** and **Close** along the
top; the rest is the picture. Keep on top stays as you left it for the next picture. Open as many as you like.

The picture opens at its actual size, or smaller to fit on the screen (a tall scrolling capture opens at its top, wide
enough to read), and grows and shrinks with the window. The wheel zooms around the pointer, as in the editor (Shift+wheel
scrolls), double-click switches between all of it and its actual size, and dragging it moves the window, or the picture
when it's bigger than the window. Closing doesn't ask to save, like a pinned picture.

### The capture editor
**Draw on it** and **Open in › Ready Zoom and Record editor** open the picture in an editor laid out like most picture
editors: a menu bar (**File**, **Edit**, **Tools**, **Picture**, **View**, with every command and its shortcut), a
toolbar under it (the zoom: out, the zoom level, in, fit in the window and zoom with the mouse wheel; then save,
save as, add another capture, print, open in another app; undo, redo, delete, erase all, hide personal
details (Ctrl+H, as in the save menu) and settings),
a row for the colors, the thickness and the options of the tool or the selected drawing, and the drawing and picture
tools in a strip down the left side (it wraps into a second column when the window is short). View has zoom in and out
(Ctrl+plus / Ctrl+minus, or Ctrl+wheel), fit in the window (Ctrl+0), actual size (Ctrl+1) and a list of zoom levels;
clicking the zoom level in the toolbar opens the same list (25, 50, 75, 100 % = actual size, 150, 200, 400 %, or fit).

**Zoom with the mouse wheel** is on to start with: the wheel zooms in and out around the pointer, Shift+wheel scrolls, and
dragging with the wheel (middle button) pressed moves the picture around. The mouse button beside the zoom level turns
it off and on (off: the wheel scrolls and Ctrl+wheel zooms), as do View › Zoom with the mouse wheel and Settings ›
Capture › The editor.

The picture tools:

* **Crop** (C): drag over the part to keep, adjust it with the grab points or drag it, then press Enter (or click
  *Crop*, or double-click inside). Esc cancels. Drawings stay where they were on the picture.
* **Turn left / turn right**, and **Resize** (width and height in pixels, kept in proportion or not, or 25–200 %).
  These make the drawings part of the picture first.
* **Canvas**: click it and a grab bar appears beyond each side of the picture, which zooms out to leave room around it.
  Drag a bar outward to add space on that side (Shift adds the same on the opposite side); the new size shows as you
  drag. Click Canvas again (or Esc) to put the bars away. **Right-click** it (or Picture › Canvas size…) for exact sizes:
  space added on every side (*Same on every side*) or only on the sides you choose (top, left, right, bottom), in pixels,
  inches or centimeters (96 pixels to the inch). The new space is white, black or the drawing color, as chosen there;
  drawings stay where they were on the picture.
* **Invert colors** changes the picture only; drawings keep their colors.
* **Grayscale** turns the picture gray, and clicking it again brings the colors back, even after cropping, turning or
  resizing in between. The button stays lit while it is on. Drawings keep their colors.
* **Copy & Cut** (S or M, in the tool strip): drag over a part of the picture, as a **rectangle**, an **ellipse** or
  **freehand** (Shift makes a square or a circle), and a bar beside it has **Copy** and **Cut**. The outline is red
  dashes on a white line, or blue dashes where the picture under it is red, so it shows on any picture. Copy puts that part, with
  your drawing on it, on the clipboard; Cut does too and leaves white where it was (drawings wholly inside it go with it).
  **Paste** on the bar (or Ctrl+V) then puts it back as a piece you can drag anywhere, resize by its grab points, and give
  a **border** or a **shadow** (in the options row, for every pasted piece or for the one selected). An ellipse or freehand
  part keeps its shape, see-through around it, when pasted into apps that take PNG. Delete makes the selected part white.
* **Copy** (Ctrl+C) with no part selected copies the whole picture with the drawings. **Ctrl+V** also pastes a picture
  copied in another app, and pictures **dragged in** from Explorer or a browser land where they are dropped; either way
  it is a piece to move, resize, and give a border or shadow (made smaller if it is bigger than most of the picture).
  Everything can be undone with Ctrl+Z.

Opened from **Open in** (or straight after each capture, Settings › Capture › After a capture), the editor is a normal
window of its own with **Add another capture** (the new one comes in to the right of the picture, or below it, as
Settings › Capture › Adding captures says, and then every capture floats, to drag anywhere or resize: see
[Adding captures](#adding-captures); Ctrl+Z takes it out), **Save** (Ctrl+S: to your capture folder the first time, then over that same file), **Save as…**
(Ctrl+Shift+S), **Copy**, **Print…** (Ctrl+P), **Open in** (the picture, with your drawing, goes to another picture app)
and **Close**. Closing asks before a picture that was never saved, or has changed since, is lost. So does exiting Ready
Zoom and Record (from the tray, Settings, an update, or the installer), for this editor and for a drawing made with
**Draw on it**: Yes saves the picture, No lets it go, Cancel keeps the app open. Opened with **Draw on
it**, it has **Done** (Ctrl+Enter: the changes go back to the capture menu) and **Cancel** instead.

## GPU or CPU
**Settings › Graphics › Renderer.** GPU (default) draws still zoom with DirectX and runs live zoom on the Windows
Magnification engine; CPU draws everything with GDI. **Graphics card** sets Windows' per-app GPU preference.
Recording always uses the graphics card's video encoder.

## Settings, tray and startup
Every option is in **Settings**: the gear in the capture menu, or **Settings…** when you right-click the tray icon.
Changes apply right away.

![Settings, open at the Still zoom page: maximum zoom up to 16× pixels, starting zoom, zoom step and display options](docs/screenshots/settings.png)

**Recent** (beside Exit in the tray menu) lists the pictures and videos you saved, newest first, with a thumbnail of
each: open, edit a picture (it is saved as a new file), copy, show in its folder, or take it off the list. Only saved
files are listed, the last 100, and ones that were moved or deleted drop off. The first time, it starts with the newest
files already in your captures and videos folders.

Settings follows changes made elsewhere while it is open (in the editor, the recording window or the tray menu).
Closing or minimizing Settings keeps Ready Zoom and Record in the tray. **Start with Windows** adds a normal per-user Run entry
(`ReadyZoomAndRecord.exe --tray`); no admin rights, services or scheduled tasks.

## Command line
A second copy passes the command to the running one (for shortcuts, a Stream Deck or scripts):

```
ReadyZoomAndRecord.exe --still | --live | --lens | --in | --out | --stop
ReadyZoomAndRecord.exe --menu | --region | --screen | --window | --windowlist | --lastregion | --scroll | --webpage
ReadyZoomAndRecord.exe --record | --recordwindow | --recordscreen   (run again to stop)
ReadyZoomAndRecord.exe --draw | --history | --settings | --tray | --exit
```

## Updates
**Settings › Updates** shows the version, checks GitHub for a newer release and installs it. An installed copy downloads
the release's installer, checks its size, its SHA-256 against GitHub's and that it really is a newer Ready Zoom and Record,
then runs it: Download and install shows the installer's progress, and the app starts again when it's done (settings are
kept). Windows' list of apps then shows the new version too. A stand-alone copy downloads `ReadyZoomAndRecord.exe` instead,
checks it the same way, swaps it in for the running copy and restarts. Neither needs an administrator.
With **Check for updates automatically** on, it looks once a day. With **Install updates by themselves** on (the default),
a new version is downloaded and checked in the background and put in with nothing shown: when the PC has been left alone
for a few minutes and nothing of Ready Zoom and Record is open or recording (the app restarts in the tray), or when you
exit Ready Zoom and Record (it isn't started again; the next start is the new version). If an update doesn't go in, a
tray message says so once, the app carries on as it was, and it tries again by itself a day later; the installer's log is
in `%TEMP%\Ready Zoom and Record\update`. Switch it off and a tray message says when there's something new instead, with
nothing downloaded until you choose to. A version you skipped is never installed. A check is one request to GitHub's
releases API and sends nothing about you. The same page links to this repository, its releases and issues.

## Problems and logs
The app keeps a log of what it does and what goes wrong: errors and crashes with their details, warnings, each capture
and selection (and its delay), and updates; each run starts with the version and Windows. **Settings › Problems and
logs › Save logs…** puts this copy's version, Windows, screens and capture setup, the app's log, the scrolling capture's
log and the update logs in one text file: it asks only where to save it, and the page then says where it went. **Report a
problem…** opens GitHub's form for a new issue with the version and Windows filled in. Personal details are masked before anything is
written, and again in the saved file: your Windows user name and user folder (`C:\Users\<name>` becomes `%USERPROFILE%`),
this PC's name, email addresses, IP addresses and coordinates. Window titles and what's in your pictures aren't logged.

## Files
* Settings: `%APPDATA%\Ready Zoom and Record\settings.json`, the Recent list in `history.json` (file paths only), the log
  in `ReadyZoomAndRecord.log` beside it (`ReadyZoomAndRecord.log.old` once it passes 1 MB), and a
  step-by-step account of the latest scrolling captures in `ScrollCapture.log` (with the pictures of the last one in
  `Scroll capture screens` when that setting is on).
* Captures: `Pictures\Ready Zoom and Record`; recordings: `Videos\Ready Zoom and Record` (both changeable). Recordings are written to
  `%TEMP%\Ready Zoom and Record` until you save them, and removed from there once saved or discarded (one still open in
  another app goes the next time Ready Zoom and Record starts; one never saved, after three days).
* Source: `src\`. Build with `build.cmd` (or `.\build.ps1`), which writes `bin\ReadyZoomAndRecord.exe`. It needs the .NET 10
  SDK to build and the .NET 10 Desktop Runtime to run; `.\build.ps1 -SelfContained` makes a bigger exe that doesn't.
* The log's masking of personal details has tests (xUnit) in `Tests\`, for what must be masked and what must stay:
  `dotnet test Tests`. They aren't part of the app's build.
* `.\release.ps1` makes a release in `dist\<version>\`: the installer (with [Inno Setup 6](https://jrsoftware.org/isinfo.php),
  from `installer\ReadyZoomAndRecord.iss`) and the stand-alone exe, both with .NET included. The version is `<Version>` in
  `ReadyZoomAndRecord.csproj`; tag the release `v<version>` and attach both files.
* `make-icon.ps1` redraws `app.ico`.
* Testing aids (run without the tray app):
  `--test-record seconds file.mp4 [screen|region|region:WxH|window] [mic] [nosound]`, `--test-trim in.mp4 out.mp4 start end`,
  `--test-joinmany out.mp4 in1.mp4 start end [in2.mp4 start end …]` (parts of several videos as one),
  `--test-frame in.mp4 seconds out.png`, `--test-edits in.mp4 out.mp4 [start end]` (makes it again with one of each effect),
  `--test-scroll out.png`, `--test-ocr picture.png out`, `--test-winsnap out.png`, `--test-editors out`,
  `--test-gif in.mp4 out.gif fps width colors dither(0/1) speed start end`,
  `--test-webm in.mp4 out.webm height kbps sizeMB audio(0/1) vp9|vp8 gpu(0/1) speed start end`,
  `--test-update pretendVersion out scratch.exe [apiUrl]` (downloads the latest release and swaps it in for a scratch copy),
  `--test-fitimage in.png out.(png|jpg|bmp|tif|gif) limitKB [jpegQuality]`, `--test-fitmp4 in.mp4 out.mp4 limitMB start end [fps]`,
  `--test-fitgif in.mp4 out.gif limitMB fps width start end`, `--test-private picture.png out` (what Hide details
  would cover), `--test-join in.mp4 out.mp4 a1 b1 [a2 b2 …]` (keeps those parts, joined), `--test-mic seconds out`
  (the microphone's level), `--test-icons out [crops]` (hides the desktop icons for a moment and reports what
  changed on screen), `--test-delay out` (the countdown, cancelling it, and the menu's delay button; nothing is shown
  and no picture is taken), `--test-viewer out` (the viewer and its place in Open in; its windows are never shown), `--test-logs out` (masking, the saved log file and the Problems and logs page).
  Each writes its result to a `.txt` next to the output. `READYZOOM_FRAME_DUMP=file.png` makes the CPU live renderer
  save one frame. In Debug builds, `READYZOOM_TEST_VERSION=1.1.9`, `READYZOOM_TEST_API=<url of a release's JSON>` and
  `READYZOOM_TEST_QUICK=1` let the running app find and install an update from a local server within seconds (on a
  scratch copy of the build folder, since the update replaces its exe, or a copy installed with the test installer
  from `.\release.ps1 -TestInstaller`, for updates through the installer), and `READYZOOM_SCREENSHOTS=1` lets the recording
  bar, the frame and the countdown show up in screenshots, for pictures like the ones here.
