# SnapReel

Screen capture and recording for Windows 10 (2004 or later) and Windows 11, 64-bit. Phases 1 (capture), 2 (image editor),
3 (recorder) and 4 (advanced tools) of the plan are built.

It is a separate program from HMEA Panel, which shares this repository.

## Get it

Open the repository's **Actions** tab, pick the latest successful **SnapReel** run and download
**SnapReel-win-x64**. Unzip it and run `SnapReel.exe`; no installation is needed. The file is not
code-signed yet, so Windows SmartScreen may warn: choose **More info**, then **Run anyway**.

## Use it

| Mode | Hotkey | How to select |
| --- | --- | --- |
| Window | Ctrl+Shift+F1 | Point at a window and click |
| Object | Ctrl+Shift+F2 | Point at a button, pane or other control and click |
| Rectangle | Ctrl+Shift+F3 | Drag |
| Freehand | Ctrl+Shift+F4 | Draw around the area |
| Fixed size | Ctrl+Shift+F5 | Move the frame and click |
| Full screen | Ctrl+Shift+F6 | Captures all monitors |

Esc or right-click cancels. **Send to** chooses the editor, the clipboard or an automatic
file in `Pictures\SnapReel`. Closing the panel leaves SnapReel in the notification area.
Settings are stored in `%APPDATA%\SnapReel\settings.json`.

The mouse pointer is not included, and a window is captured as it appears on screen, so anything
covering it appears too.

## Editor

Each capture opens in its own tab. Draw arrows, lines, rectangles, ellipses, freehand pen strokes,
text, step numbers and highlights; pixelate with **Blur** or cover completely with **Redact**.
**Select** moves, reshapes, recolours and deletes objects. Crop, resize, rotate, brightness,
contrast and sharpen work on the whole picture. Every change can be undone.

| Keys | Action |
| --- | --- |
| Ctrl+Z / Ctrl+Y | Undo / redo |
| Ctrl+C / Ctrl+V | Copy the picture / paste one into a new tab |
| Ctrl+O / Ctrl+S / Ctrl+W | Open / save as / close the tab |
| Delete / Esc | Delete / deselect the selected object |

Use **Redact** for passwords and other secrets: pixelated text can sometimes be worked out.
Objects cannot be edited again after saving, because the saved file is a flat picture.
Not built yet: curved text, watermark, caption, edge effects and an editable project file.

## Record

Press **● Record** or Ctrl+Shift+F9, then choose a rectangle, a window or the full screen. SnapReel
records an MP4 (H.264 and AAC) with any of: microphone, computer sound, webcam in the bottom-right
corner, mouse pointer and click highlights. It can start at a set time and stop after a set number
of minutes; the PC must be on and SnapReel running for a scheduled start.

A small bar with a red dot is shown the whole time and is left out of the video. Stop with the bar
or Ctrl+Shift+F9; pause with Ctrl+Shift+F10. Files are saved in `Videos\SnapReel`, or in the save
folder if you set one.

- A window is recorded as the area it covers when you choose it; the area does not follow it.
- Areas larger than 4096 × 2304 are scaled down.
- The file is completed when recording stops. If the PC loses power first, it cannot be played.

## Tools

Open **Tools ▾** on the panel, or use the tray icon.

| Tool | What it does |
| --- | --- |
| Scrolling capture (Ctrl+Shift+F7) | Drag over a scrolling page; SnapReel scrolls it and joins the pictures. Start at the top. Esc stops. |
| Capture text (Ctrl+Shift+F8) | Drag over text to get it as editable text, read on your PC by Windows |
| Pick a colour | Click any pixel to copy its hex code |
| Magnifier / Ruler | A movable enlarged view; an on-screen ruler in pixels |
| Auto capture | Saves the screen or a rectangle every few seconds until you press Stop |

The editor adds **Effects** (drop shadow, frame, torn or faded edges, caption, watermark),
**Read text**, **Pin**, TIFF and PDF saving, and **All tabs to PDF**.

Leave the scroll bar outside the area you drag, or pieces of it repeat down the joined picture.
Scrolling capture needs content that moves with the mouse wheel. Animations, video, or floating
panels that change while scrolling can make it stop early; it tells you when it does.
Not built: WEBP, crosshair and focus tools.

## Check after each build

1. Every mode on one monitor, then across two monitors with different scaling.
2. Object mode in File Explorer, a browser and the Start menu.
3. A hotkey while a menu is open: the menu appears in the capture.
4. Save as PNG, JPEG, BMP and GIF; paste from the clipboard into Paint.
5. In the editor: each tool, undo back to the start, and close a tab with unsaved changes.
6. Record 30 minutes with microphone, computer sound and webcam; check that speech and lips match at the end.
7. Scrolling capture in Edge, Chrome or Firefox and in File Explorer; Capture text in your languages.

## Develop

```powershell
dotnet test tests/SnapReel.Core.Tests
dotnet run --project src/SnapReel.App
```

`src/SnapReel.Core` holds logic with no Windows dependency; `src/SnapReel.App` is the WPF application.
