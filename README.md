# Sidedash

A lightweight Windows desktop-layer (`WorkerW`) smart dashboard for a secondary monitor, built with **.NET 10 WinForms + WebView2**.

It sits seamlessly behind desktop icons over your real Windows wallpaper, never steals keyboard focus, has no taskbar button, and stays completely out of the way of fullscreen games.

> **Modular Feature Pack (`bilbop1/sidedash`):** Looking to inspect or cherry-pick individual features (DWM/GPU perf, NOAA/NWS weather, CoreAudio switcher, SVG radial room-lights picker, 2-page emulated Stream Deck + Earnings privacy flip, optional T3 Sessions & Teleprompter overlay, or the opt-in Neon Nights theme)? See **[`docs/MODULAR_FEATURES.md`](docs/MODULAR_FEATURES.md)** for the full feature menu, visual screenshots (`docs/screenshots/`), and cherry-pick commit SHAs.

## Features

- **Frosted Glass UI over your real wallpaper** — translucent dark cards with transparent gaps directly over your Windows desktop background.
- **Now Playing + Synced 1080p Music Videos** — reads Spotify / Windows media playback, automatically looks up official music videos via `yt-dlp`, strips all YouTube embed UI/vignettes at the frame level, phase-locks video playback to your audio, and supports both cinema mode and fullscreen mode (with 20-minute persistence).
- **Multi-Theme Low-Latency Audio Spectrum** — 60 fps system-wide WASAPI loopback visualizer (`2048`-pt FFT) with 5 clickable themes (**Dual Wave**, **Retro LED**, **Mirrored Bars**, **Knight Rider**, **Orbital Pulse**). Automatically pauses when `cs2.exe` is running and halts rendering when audio is silent (`0%` idle CPU/GPU).
- **Home Assistant Lights & Auto Music Lights** — quick toggles, saturated LED color presets, brightness slider with off/on brightness memory, scenes, and optional automatic strip/PC lighting while Spotify plays.
- **Clock & Weather** — live clock with seconds ticker, Open-Meteo current conditions, and a 12-hour temperature curve.
- **Coming Up** — combines Canvas LMS calendar feeds (assignments/exams), birthdays, holidays, and Home Assistant reminders.
- **Quick Access & PC Vitals** — mic mute, focus timer, screenshot key, plus live CPU, GPU temp, disk free space, and network status.

## Requirements

- Windows 10 / 11 (x64)
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (or .NET 10 Desktop Runtime)
- Microsoft Edge WebView2 Runtime (pre-installed on Windows 11)
- *(Optional)* [`yt-dlp`](https://github.com/yt-dlp/yt-dlp) in `PATH` for automatic music video lookup

## Quick Start

```powershell
# Run tests
dotnet test

# Run directly (replace YOUR_MONITOR_EDID with your side monitor's EDID name)
dotnet run --project src/Sidedash.App -- --monitor YOUR_MONITOR_EDID
```

### Finding your side monitor's EDID name

Run this in PowerShell to list your connected monitor EDID names:

```powershell
Get-CimInstance -Namespace root\wmi -ClassName WmiMonitorID | ForEach-Object {
  -join ($_.UserFriendlyName | Where-Object { $_ -ne 0 } | ForEach-Object { [char]$_ })
}
```

### Publish & Install

```powershell
dotnet publish src/Sidedash.App -c Release -r win-x64 --self-contained false -o "$env:LOCALAPPDATA\Programs\Sidedash"
```

Launch `Sidedash.exe` from `%LOCALAPPDATA%\Programs\Sidedash`, then right-click the **Sidedash** tray icon → **Start with Windows** to launch automatically at login.

## Configuration & Secrets

On first run, Sidedash creates `%LOCALAPPDATA%\Sidedash\config.json` (accessible via tray menu → **Open data folder**):

- **`monitorName`** — EDID name of the target monitor.
- **`latitude` / `longitude` / `timeZone`** — location for Open-Meteo weather.
- **`haBaseUrl` / `lightTargets` / `scenes`** — Home Assistant server URL and light/scene entity IDs.
- **`earningsUrl`** — optional JSON dashboard endpoint (leave empty `""` to disable).

Secrets (`haToken` for Home Assistant, `canvasFeedUrl` for Canvas LMS) are encrypted per-user with Windows **DPAPI** under `%LOCALAPPDATA%\Sidedash\secrets\`—configure them via tray menu → **Settings…**.

For age-restricted YouTube music videos, right-click the tray icon → **Sign in to YouTube…** once to sign into Sidedash's persistent WebView2 profile.

## Credits

- **Geist** & **Geist Mono** fonts by Vercel (SIL Open Font License 1.1, see `src/Sidedash.App/web/fonts/OFL.txt`).
- Icons by [Lucide](https://lucide.dev/).
