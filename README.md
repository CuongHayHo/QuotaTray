# QuotaTray

A small Windows tray app that shows how much quota you have left on
agy (Gemini and Claude/GPT model groups) and
Claude Pro, as rings on the left side of the taskbar, next to where the
Windows weather widget sits.

![Rings on the taskbar](docs/taskbar-strip.png)

Each group gets two nested rings showing the **percentage remaining**:

- **Outer ring:** the 5-hour window
- **Inner ring:** the weekly window

Colors go from mint (plenty left) to amber to coral (almost out).

## Features

- Rings on the taskbar, with the group name and percentages beside them.
  Hover a group for a detail popup, double-click to open the details window,
  right-click for the menu. Drag the rings to move them along the taskbar.
- Details window with reset times for each window.
- Keeps running in the background when the window is minimized or closed,
  with a tray icon that shows the same rings.
- Refreshes every 5 minutes by default; manual refresh has a 30-second cooldown.
- Hides itself while a fullscreen app, game or presentation is running.
- Follows the Windows light/dark theme. All text uses Nunito Black.
- Failure handling: after 3 failed checks in a row, the group's ring turns
  gray with a red "!", a tray notification explains why, and retries back off
  (5, 10, 20, up to 60 minutes). A notification tells you when it is back online.

![Details window](docs/details-window.png)
![Failure state](docs/failure-state.png)

## Settings

| Setting | Default |
| --- | --- |
| Refresh every (1–240 minutes) | 5 |
| When closing the window (X): hide to tray or exit | Hide to tray |
| Show on taskbar | On |
| Position on taskbar (px from left edge) | 96 |
| Open at login | On |
| Start minimized to tray | On |
| Exit after 3 failed checks | Off |

Settings are stored in `%APPDATA%\QuotaTray\settings.json`. "Open at login"
adds a `QuotaTray` value under
`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`. Errors are logged to
`%APPDATA%\QuotaTray\error.log`.

## Requirements

- Windows 10 or 11
- [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)
  (the SDK to build)
- The `agy` CLI, signed in, for the Gemini and Claude/GPT (agy) groups
- [Claude Code](https://claude.com/claude-code) (`claude` CLI), signed in to
  a Claude Pro/Max account, for the Claude Pro group

Each source works on its own: if one CLI is missing, only its group shows an error.

## How it reads quota

QuotaTray runs the CLIs hidden in the background and parses their output:

- `agy usage`
- `claude -p "/usage" --output-format json --no-session-persistence`

The CLIs are looked up on `PATH` first, then in their default install
locations (`%LOCALAPPDATA%\agy\bin\agy.exe` and
`%USERPROFILE%\.local\bin\claude.exe`). QuotaTray never reads credential
files and sends nothing anywhere itself.

## Build

```powershell
dotnet build -c Release
```

Single-file exe:

```powershell
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -o dist
```

Only one instance runs at a time; launching it again opens the details window.

## Font

Nunito Black is embedded in the app and licensed under the SIL Open Font
License 1.1; see [Fonts/OFL.txt](Fonts/OFL.txt).
