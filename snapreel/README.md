# SnapReel

Screen capture for Windows 10 (2004 or later) and Windows 11, 64-bit. This is phase 1 of the plan:
capture and save. The editor and the recorder come in later phases.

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

Esc or right-click cancels. **Send to** chooses a preview window, the clipboard or an automatic
file in `Pictures\SnapReel`. Closing the panel leaves SnapReel in the notification area.
Settings are stored in `%APPDATA%\SnapReel\settings.json`.

The mouse pointer is not included, and a window is captured as it appears on screen, so anything
covering it appears too.

## Check after each build

1. Every mode on one monitor, then across two monitors with different scaling.
2. Object mode in File Explorer, a browser and the Start menu.
3. A hotkey while a menu is open: the menu appears in the capture.
4. Save as PNG, JPEG, BMP and GIF; paste from the clipboard into Paint.

## Develop

```powershell
dotnet test tests/SnapReel.Core.Tests
dotnet run --project src/SnapReel.App
```

`src/SnapReel.Core` holds logic with no Windows dependency; `src/SnapReel.App` is the WPF application.
