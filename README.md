# EdgeHop

> [!TIP]
> **Install with an AI assistant.** Paste the prompt below into an AI coding agent that can run commands on your Windows PC (for example Claude Code, GitHub Copilot agent mode or Cursor). It downloads EdgeHop, installs what is missing, flashes your ESP32 boards and sets up the app, asking you before anything is installed or flashed.
>
> ```text
> Install EdgeHop (https://github.com/Downlord/EdgeHop) on this Windows PC and flash my ESP32 dongles.
> Ask me before installing any software and before flashing any board. Explain each step briefly.
>
> 1. Check for Git, the .NET 8 SDK, Python 3 and PlatformIO Core. Install missing ones with winget
>    (Git.Git, Microsoft.DotNet.SDK.8, Python.Python.3.12) and PlatformIO with
>    "python -m pip install --user platformio". Open a new shell afterwards so PATH is updated.
> 2. Clone the repository into %USERPROFILE%\EdgeHop and read README.md and firmware/README.md.
> 3. Run "dotnet test app/EdgeHop.sln" and stop if tests fail.
> 4. Build the firmware in firmware/ with "pio run". Use PowerShell or cmd, never Git Bash (ESP-IDF
>    refuses MSYS). Set PYTHONUTF8=1 first. The first build downloads ESP-IDF and can take 15 minutes.
> 5. Flash the boards one at a time. Before each, list the COM ports, ask me to plug in the board,
>    and use the port that appeared. Never touch a port that was there before.
>    - ESP32-S3 (master or any other PC):  pio run -t upload --upload-port COMx
>    - ESP32-C6 (master dongle only):      pio run -e c6 -t upload --upload-port COMx
>    If upload cannot connect, have me hold BOOT while plugging the board in, then retry.
>    The COM port changes after flashing; that is expected.
> 6. Publish the app: dotnet publish app/EdgeHop.App -c Release -o "%LOCALAPPDATA%\EdgeHop".
>    Create a Start menu shortcut to EdgeHop.exe, and ask me whether it should start with Windows.
> 7. Start EdgeHop.exe (it appears in the notification area) and walk me through
>    "Getting started" steps 3 to 5 in README.md: set up the master dongle, pair each other
>    dongle, then arrange the screens.
> ```

Share one keyboard and mouse between a master PC and several other PCs, without installing anything on the other PCs. Each of them gets an ESP32-S3 USB dongle that acts as a normal keyboard and mouse. Move the pointer over the edge of your screen and it continues on the neighbouring PC.

```
keyboard/mouse -> master PC -> EdgeHop app -> master dongle ~~ESP-NOW~~> slave dongle -> slave PC
```

The full design is in [spec](spec).

## Status

| Part | State |
|---|---|
| Dongle firmware (`firmware/`) | Builds. Not yet run on hardware. |
| Core logic (`app/EdgeHop.Core`) | Done, covered by unit tests. |
| Windows app (`app/EdgeHop.App`) | Builds and starts. Not yet tested with dongles. |
| Home Assistant link | Written, not yet tested against a Home Assistant server. |

## What you need

- One ESP32-S3 board with native USB per slave PC. Boards with two USB-C ports (UART + USB) are the easiest to flash.
- One more board for the master PC: an ESP32-S3, or an ESP32-C6 (flash it with `pio run -e c6 -t upload`). A C6 cannot be a slave.
- Windows on the master PC. The slaves can run anything that accepts a USB keyboard and mouse; only Windows has been considered so far.

## Getting started

1. **Flash every dongle** with the same firmware. See [firmware/README.md](firmware/README.md).
2. **Build and start the app** (needs the .NET 8 SDK):
   ```
   cd app
   dotnet run --project EdgeHop.App
   ```
   It lives in the notification area. Double-click the icon for "Screens and settings".
3. **Set up the master dongle**: plug one flashed dongle into the master PC by its USB port and click "Set up master dongle…".
4. **Pair each slave**: plug the next dongle into the master PC as well, click "Pair new slave…", then move it to the slave PC.
5. **Arrange the screens**: set each slave's resolution and drag its rectangle to the edge of the master where that monitor physically sits.

## Using it

| Action | How |
|---|---|
| Go to a slave | move the pointer over the shared edge |
| Jump to screen n | Ctrl+Alt+1 … 9 (1 is the master) |
| Back to the master | Ctrl+Alt+Home |
| Lock the pointer to the current screen | Scroll Lock |
| Type the clipboard text on the slave | Ctrl+Alt+V (Escape cancels) |
| Send Ctrl+Alt+Del to the slave | Ctrl+Alt+End |

Hotkeys can be changed in `%AppData%\EdgeHop\settings.json`.

"Keep slaves awake" in the tray menu makes idle slaves nudge their pointer every 30 seconds. It can follow a Home Assistant occupancy entity, and it always stops when the master PC sleeps or the app exits.

## Known limits

- The app does not see input while a window that runs as administrator has focus, unless EdgeHop itself is started as administrator.
- Clipboard text only goes from master to slave, as typed keystrokes (German and US layouts).
- Slaves with more than one monitor are not supported.
- The USB vendor/product IDs are test IDs and must be replaced before the dongles are given to anyone else.

## Repository layout

| Path | Content |
|---|---|
| `spec` | the specification |
| `firmware/` | ESP-IDF firmware for the dongles (PlatformIO) |
| `app/EdgeHop.Core` | platform-neutral logic: layout, edge crossing, key mapping, switching |
| `app/EdgeHop.App` | Windows tray app: input hooks, serial link, layout editor |
| `app/EdgeHop.Tests` | unit tests for the core |
| `tools/dongle.py` | command-line pairing and test tool, works without the app |
| `enclosure/esp32-s3-supermini` | 3D-printable dongle case for the ESP32-S3 SuperMini (STL base + lid, OpenSCAD source) |
