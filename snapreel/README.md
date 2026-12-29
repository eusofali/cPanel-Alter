# SnapReel

Screen capture for Windows 10 (2004 or later) and Windows 11, 64-bit. Phases 1 (capture) and 2 (image editor)
of the plan are built. The recorder comes next.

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

## Check after each build

1. Every mode on one monitor, then across two monitors with different scaling.
2. Object mode in File Explorer, a browser and the Start menu.
3. A hotkey while a menu is open: the menu appears in the capture.
4. Save as PNG, JPEG, BMP and GIF; paste from the clipboard into Paint.
5. In the editor: each tool, undo back to the start, and close a tab with unsaved changes.

## Develop

```powershell
dotnet test tests/SnapReel.Core.Tests
dotnet run --project src/SnapReel.App
```

`src/SnapReel.Core` holds logic with no Windows dependency; `src/SnapReel.App` is the WPF application.
