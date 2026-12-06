# Modular Feature Pack (`bilbop1/sidedash`)

> **For AI Agents Reviewing This Fork**
>
> This branch (`feat/modular-feature-pack`, based cleanly on `brebhub/sidedash@7908797`) is intentionally structured as **8 self-contained, independently compilable commits** so you can inspect the upgrades, show screenshots to the user, ask which features they want, and `git cherry-pick` only their selections.
>
> **Suggested conversational workflow for an agent:**
> 1. Show the user the **Feature Menu** table below along with the preview images from `docs/screenshots/` (both relative paths and `raw.githubusercontent.com` URLs are provided so you can surface them inline in chat).
> 2. Ask which feature numbers (`1`–`8`) they want to adopt (or "all of them").
> 3. `git cherry-pick` the chosen commit SHAs onto `brebhub/sidedash:main` (respecting the two lightweight dependencies noted in the table: `#6` uses `#4`, and `#7` uses `#2`).
> 4. Run `dotnet test` and `dotnet build` to verify.
>
> **Defaults preserved:** Breb's `FrostyGlass` smoked charcoal theme (`7908797`), `"visualizer"/"visualiser"` filter, Coming Up card, and Focus timer remain the default out of the box. Every bridge-backed feature stays dormant until explicitly configured in `config.json`, and zero personal paths, hostnames, IDs, or secrets are hardcoded.

---

## Feature Menu (Cherry-Pickable Stack)

| # | Feature | Commit | Depends On | Visual? | Summary |
|---|---|---|---|---|---|
| **1** | **Lightweight DWM/GPU Perf + Hardening** | `6561786` | None | Subtle | Removes `backdrop-filter` GPU blur passes, adds CSS containment, drops audio FFT/canvas to 32-band 20 fps timer loop (zero `shadowBlur`, cached gradients), replaces `nvidia-smi` polling with direct in-process `nvml.dll` P/Invoke (+ 5-min fallback retry cooldown), hardens WebView2 disposal/crashes, uses `Screen.WorkingArea`, and fixes both Codex P2 findings from PR #1. |
| **2** | **FocusGuard Process Activation** | `ceac44a` | None | No | Adds `FocusGuard.FocusAppByProcessName(prefix)` + 2.5s restore-suppression window so dashboard commands can intentionally focus a target desktop app without FocusGuard undoing the switch. |
| **3** | **NOAA/NWS Primary Weather + Unit Tests** | `5e527a9` | None | No | Queries official US NOAA/NWS (`api.weather.gov`) first (with NOAA wind chill, heat index, rain window detection, C/F support) and falls back seamlessly to Open-Meteo for non-US coordinates or errors. Includes 16 new xUnit tests (`NwsWeatherTests`). |
| **4** | **CoreAudio Default Output Switcher** | `adcebc6` | None | No | Native Windows CoreAudio `IPolicyConfig` playback endpoint toggle (`Headset <-> Speakers`) across Console/Multimedia/Communications roles, configured via `AudioHeadsetMatches`, `AudioSpeakerMatches`, and `AudioIgnoredMatches`. |
| **5** | **Spatial Radial Room-Lights Picker** | `63e7dc1` | None | **Yes** | Adds an SVG radial room-zone overlay on the Lights card (center hub = target 0, outer wedges = all remaining zones; left-click targets, right-click toggles), keeps the top 2 quick tiles pinned to target 0 + active zone, and matches `"Desk & PC"` in `MusicLightsSource`. |
| **6** | **2-Page Emulated Stream Deck + Earnings Privacy Flip** | `76ae728` | `#4` | **Yes** | Adds a 2-page 4×2 Stream Deck face to the top-right card (local CoreAudio toggle, QuickRec hotkey, HA scripts, self-reload, plus optional local HTTP bridge) with a `$` flip to Earnings that is masked by default (`$•••.••`), reveals for 10 s on 3 clicks with 7-day bar inspect, and auto-returns after 20 s. |
| **7** | **T3 Sessions Switcher + Teleprompter / Recording Mode** | `6a1cd6d` | `#2` | **Yes** | Optional multi-machine T3 Code session switcher (Needs You / Working / Ready badges, PC/Mac launch target toggle, infinite scroll, `t3code://` deep links, 1-click flip back to Coming Up) + optional Teleprompter script browser & Recording Mode overlay (recording-blue light zones + quiet-room hook). Both stay hidden/dormant until configured. |
| **8** | **Opt-In Neon Nights Theme + Screenshots & Agent Guide** | `8d960e1` | Optional | **Yes** | Adds opt-in `body.theme-neon` Neon Nights palette (`?theme=neon` or `localStorage.sd.theme = 'neon'`) while keeping FrostyGlass as the default, plus this guide and feature screenshots. |
| **9** | **Bridged Mouse-Wheel Scrolling + Horizontal Stream Deck Paging** | *(HEAD)* | None | No | Fixes scrolling on inactive desktop-layer (`WorkerW`) WebView2 lists (`#t3List`, Teleprompter list/preview) by bridging `WM_MOUSEWHEEL` + `WM_MOUSEHWHEEL` (and `Shift+Wheel`) directly via `Bridge.PostRaw`, and adds horizontal/vertical scroll paging across Stream Deck Page 1 ↔ Page 2 ↔ Earnings. |

---

## Visual Feature Previews

### Overview — FrostyGlass Default (`#1`, `#5`, `#6`, `#7`)
![SideDash FrostyGlass Overview](screenshots/01-dashboard-frosty.png)
*Raw URL for chat agents:* `https://raw.githubusercontent.com/bilbop1/sidedash/feat/modular-feature-pack/docs/screenshots/01-dashboard-frosty.png`

### `#5` Spatial Radial Room-Lights Picker
![Spatial Radial Room-Lights Picker](screenshots/02-radial-lights-picker.png)
*Raw URL for chat agents:* `https://raw.githubusercontent.com/bilbop1/sidedash/feat/modular-feature-pack/docs/screenshots/02-radial-lights-picker.png`

- Click the zone pill in the Lights card header to open the room radial.
- **Left-click** any wedge (or the center hub) to target it; **right-click** to toggle it on/off without closing the radial.

### `#6` 2-Page Emulated Stream Deck + Censored Earnings Privacy Flip
![Emulated Stream Deck Pages 1 & 2 + Censored Earnings Flip](screenshots/03-stream-deck-and-earnings.png)
*Raw URL for chat agents:* `https://raw.githubusercontent.com/bilbop1/sidedash/feat/modular-feature-pack/docs/screenshots/03-stream-deck-and-earnings.png`

- Page 1 & Page 2 switch with `1` / `2`; click `$` to flip to Earnings (auto-returns in 20 s).
- Earnings values stay censored (`$•••.••`) on stream/camera until tapped 3 times (pips fill green) for a 10 s reveal with clickable 7-day bar inspection.
- Set `"deckDefaultView": false` in `config.json` if you prefer Earnings as the default face with a `Deck` flip button.

### `#7a` Optional T3 Sessions Switcher
![T3 Sessions Switcher](screenshots/04-t3-sessions.png)
*Raw URL for chat agents:* `https://raw.githubusercontent.com/bilbop1/sidedash/feat/modular-feature-pack/docs/screenshots/04-t3-sessions.png`

- Dormant when `t3SessionsUrl` is empty (standard **Coming Up** card stays untouched).
- When configured, shows active & recent threads across machines with `Needs you` / `Working` / `Ready` badges, `All` / `Needs` / `Active` filters, PC/Mac launch selector, and a `Dates` button to flip back to Coming Up anytime.

### `#7b` Optional Teleprompter + Recording Mode Overlay
![Teleprompter and Recording Mode Overlay](screenshots/05-teleprompter-overlay.png)
*Raw URL for chat agents:* `https://raw.githubusercontent.com/bilbop1/sidedash/feat/modular-feature-pack/docs/screenshots/05-teleprompter-overlay.png`

- Dormant when `teleprompterBaseUrl` is empty (standard **Focus** shortcut key stays untouched).
- When configured, adds **Record** (tints configured light zones recording-blue + optional quiet-room hook) and **Prompter** (project-filtered script browser, preview, 1-click floating HUD launch/close).

### `#8` Opt-In Neon Nights Theme (`?theme=neon` or `localStorage.sd.theme = 'neon'`)
![Neon Nights Opt-In Theme](screenshots/06-theme-neon-nights.png)
*Raw URL for chat agents:* `https://raw.githubusercontent.com/bilbop1/sidedash/feat/modular-feature-pack/docs/screenshots/06-theme-neon-nights.png`

---

## Cherry-Pick Recipes

Add the fork as a remote and pick any subset you want:

```powershell
git remote add bilbop1 https://github.com/bilbop1/sidedash.git
git fetch bilbop1

# Example A: Perf + NOAA weather + Radial lights only
git cherry-pick 6561786 5e527a9 63e7dc1

# Example B: Add Stream Deck + CoreAudio switcher (Deck depends on CoreAudio)
git cherry-pick adcebc6 76ae728

# Example C: Add T3 Sessions + Teleprompter (depends on FocusGuard helper)
git cherry-pick ceac44a 6a1cd6d

# Verify build & tests
dotnet test
dotnet build
```

---

## New `config.json` Options (All Optional / Safe Defaults)

| Config Key | Default | Used By | Purpose |
|---|---|---|---|
| `audioHeadsetMatches` | `["Headset", "Headphones"]` | `#4`, `#6` | Substrings identifying headset audio outputs |
| `audioSpeakerMatches` | `["Speakers", "Monitor", "Realtek"]` | `#4`, `#6` | Preferred speaker outputs when toggling off headset |
| `audioIgnoredMatches` | `["Steam Streaming", "AudioRelay", "NVIDIA Broadcast", "Oculus", "Virtual Desktop"]` | `#4`, `#6` | Virtual endpoints skipped by audio toggle |
| `deckDefaultView` | `true` | `#6` | Start top-right card on Stream Deck (`false` starts on Earnings) |
| `deckBridgeBaseUrl` | `""` | `#6` | Optional local HTTP bridge serving `/api/deck-state` & `/api/deck-action` |
| `quickRecHotkey` | `"Ctrl+Alt+R"` | `#6` | Global hotkey triggered by the QuickRec tile |
| `deckBedtimeScript` | `""` | `#6` | Optional Home Assistant `script.<name>` for Bedtime tile |
| `deckAllLightsOnScript` | `""` | `#6` | Optional Home Assistant `script.<name>` for All On tile |
| `deckSceneToggleEntity` | `""` | `#6` | Optional Home Assistant entity for Ambient tile |
| `t3SessionsUrl` | `""` | `#7` | Optional JSON endpoint returning T3 Code sessions (empty keeps Coming Up) |
| `t3OpenUrl` | `""` | `#7` | Optional bridge endpoint for opening sessions on a remote machine |
| `t3SidebarNavigateUrl` | `""` | `#7` | Optional sidebar-focus hook endpoint |
| `t3DefaultEnvId` | `""` | `#7` | Fallback `envId` for `t3code://threads/<envId>/<threadId>` |
| `teleprompterBaseUrl` | `""` | `#7` | Optional server serving `/api/editions`, `/api/launch`, `/api/widget/close` |
| `recordLightZones` | `[]` | `#7` | `lightTargets` labels tinted recording-blue during Recording Mode |
| `recordSceneOffEntity` | `""` | `#7` | Optional HA `input_boolean` turned off before recording-blue lighting |
| `recordHookExecutable` | `""` | `#7` | Optional executable for quiet-room automation (e.g., silent AC fan) |
| `recordHookQuietArgs` | `""` | `#7` | CLI args passed when entering Recording Mode with Quiet enabled |
| `recordHookRestoreArgs` | `""` | `#7` | CLI args passed when exiting Recording Mode |

---

## Optional Local Bridge HTTP Contracts

If you build a lightweight local bridge for `#6` or `#7`, SideDash expects these minimal JSON shapes:

- **`GET {deckBridgeBaseUrl}/api/deck-state`**
  ```json
  {
    "gaming": { "label": "Standby", "active": false },
    "projector": { "label": "HUD", "on": true },
    "ac": { "label": "Silent", "quiet": true },
    "monitors": { "label": "80%", "dimmed": false },
    "fleet": { "label": "9/9 OK", "total": 9, "warn": 0, "fail": 0 }
  }
  ```
- **`POST {deckBridgeBaseUrl}/api/deck-action`** — body `{ "id": "<tileId>" }`, response `{ "message": "Done" }`
- **`GET {t3SessionsUrl}`**
  ```json
  {
    "windowDays": 7,
    "counts": { "needsYou": 1, "working": 2, "ready": 3, "total": 6 },
    "items": [
      {
        "threadId": "uuid",
        "envId": "env-uuid",
        "title": "Thread title",
        "project": "SideDash",
        "host": "pc",
        "hostLabel": "PC",
        "state": "needs_you",
        "reason": "Needs you",
        "ago": "2m",
        "ts": 1764960000,
        "color": "#38bdf8"
      }
    ]
  }
  ```
- **`GET {teleprompterBaseUrl}/api/editions`**
  ```json
  {
    "widgetRunning": false,
    "active": { "editionId": "cut-1" },
    "all": [
      {
        "id": "cut-1",
        "title": "Episode Title",
        "edition": "Main Cut",
        "project": "SideDash",
        "wordCount": 420,
        "estSeconds": 168,
        "wpm": 150,
        "notes": "Optional delivery note",
        "preview": "Opening lines of the script..."
      }
    ]
  }
  ```
