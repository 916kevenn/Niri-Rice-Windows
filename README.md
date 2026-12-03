# Niri + Noctalia — Windows 11 Rice

A cohesive, Linux-inspired **Niri + Noctalia** desktop environment built natively for **Windows 11**, featuring smooth vertical workspace animations, Dynamic Island popups, live Wallpaper Engine integration, and a Matugen-style Dynamic Theme Engine that automatically re-themes your entire desktop from your current wallpaper.

All custom apps are compiled natively with **zero external runtime dependencies** using Windows' built-in `.NET Framework 4.x` `csc.exe`.

---

## Components

| Component | Folder | Description |
| :--- | :--- | :--- |
| **Tiling & Hotkeys** | `komorebi/` | **Komorebi** (`Columns` / `BSP` / `UltrawideVerticalStack`) + low-latency `.shell cmd` **WHKD** using the `Win` modifier. |
| **Floating Top Bar** | `yasb/` | **YASB Reborn** floating pill bar with `JetBrainsMono NFP`, inline collapsible systray, and dynamic `:root` CSS variables. |
| **Niri Workspace Animator** | `workspace-animator/` | Resident `--daemon` with 2D vertical workspace slide transitions (`Win + 1..4`, `Win + PgUp/PgDn`), interactive **Niri Overview Mode** (`Win + W`), and automatic game/launcher workspace syncing. |
| **Wallpaper Selector & Dynamic Theme Engine** | `wallpaper-selector/` | 120fps GPU crossfade carousel (`Win + Shift + W`) with anime/portrait face focal-point cropping, **Wallpaper Engine** (`LIVE`) Steam Workshop integration (`Tab` filter: `ALL` / `STATIC` / `LIVE`), and circular hue-bucket palette extraction (with monochrome/manga detection). |
| **Konachan Wallpaper Fetcher** | `scripts/` | Fetches a random HD anime wallpaper from Konachan and applies it with dynamic theming (`Win + Ctrl + W`). |
| **Noctalia Search Launcher** | `launcher/` | Rofi-style floating launcher triggered by a solo **`Win`** key tap, featuring real app icons (`SHGetFileInfo`), inline calculator, web search fallback, and a live looping Wallpaper Engine video / HD preview card. |
| **Noctalia Control Center** | `noctalia-panel/` | Instant `--daemon` Dynamic Island control center (`Win + N`) with native Core Audio **Output Device Switcher**, per-app **Volume Mixer**, **Display Refresh Rate**, hardware gamma **Night Light**, System stats, and Power menu. |
| **Media Island (Live Synced Lyrics)** | `media-island/` | Dynamic Island popup triggered by clicking the YASB media pill: album art + dominant color glow, seekable progress bar, transport controls, and 5-line real-time synced lyrics fetched from `lrclib.net` via Windows SMTC. |
| **Calendar Island** | `calendar-island/` | Dynamic Island popup triggered by clicking the YASB clock pill: live clock, ISO week number, interactive monthly calendar, and auto-saved per-day notes (`~/.config/noctalia/calendar-notes.json`). |
| **NoctaliaShot Studio** | `screenshot/` | Satty-style fullscreen region snip (`Win + Shift + S`) + floating rounded annotation studio (Brush, Arrow, Rectangle, Circle, Text, Pixelate/Blur mosaic, Highlighter, Crop, Undo/Redo, Copy, Save PNG). |
| **File Explorer Glass & Taskbar Hider** | `explorer-styler/` | Applies native Win11 Acrylic + 94% opacity + dynamic border color to File Explorer, and cleanly hides the Windows taskbar via `SetWindowRgn` so YASB systray continues working. |
| **Discord Voice Widget** | `discord-widget/` | Desktop-pinned (`HWND_BOTTOM`) Discord RPC voice call overlay with live member avatars, speaking glow, and Mute / Deafen / Disconnect buttons. |
| **Spotifast Dynamic Skin** | `spotifast-skin/` | Auto-generates matching Winamp `.wsz` and modern rounded WMP `.wmz` skins into Spotifast whenever your wallpaper changes. |
| **Browser Dynamic Start Page** | `startpage/` | Manifest V3 New Tab extension for Helium / Chromium with dynamic greeting, search bar, editable quick-link pills, weather, and **live looping Wallpaper Engine video** or HD static wallpaper sync. |
| **Windows Terminal** | `terminal/` | Merges the `Noctalia` color scheme and `Noctalia Frosted` profile into Windows Terminal. |

---

## Dynamic Theme Sync

Whenever you pick a static or Wallpaper Engine wallpaper in `WallpaperSelector` (`Win + Shift + W`) or fetch one via Konachan (`Win + Ctrl + W`), `DynamicThemeEngine` automatically extracts the dominant color palette and live-updates:

1. `~/.config/noctalia/theme.ini` (shared by Control Center, Launcher, Media Island, Calendar Island, NoctaliaShot, Discord Widget, and Explorer Styler)
2. YASB top bar `:root` variables (`~/.config/yasb/styles.css` hot-reloads instantly)
3. Komorebi active/stack/monocle border colors (`~/komorebi.json` + `komorebic reload-configuration`)
4. Windows 11 system accent color (`DWM` / `Explorer\Accent`)
5. Spotifast dynamic `.wsz` / `.wmz` skins
6. Browser Start Page (`theme.js` + `wallpaper.jpg` / `wallpaper-video.mp4`) and Launcher preview (`current-wallpaper.jpg`)

---

## Keybindings

### Apps & Islands
| Shortcut | Action |
| :--- | :--- |
| `Win` (solo tap) | Toggle **Noctalia Search Launcher** |
| `Win + Return` | Open **Windows Terminal** (`Noctalia Frosted`) |
| `Win + N` | Toggle **Noctalia Control Center** |
| `Win + Shift + S` | Launch **NoctaliaShot** (Region Snip + Annotation Studio) |
| `Win + Shift + W` | Open **Wallpaper Selector** (`Tab` filters `ALL` / `STATIC` / `LIVE`) |
| `Win + Ctrl + W` | Fetch random HD **Konachan** wallpaper + re-theme |
| `Win + W` | Toggle **Niri Workspace Overview** |
| Click Top Bar **Media Pill** | Toggle **Media Island** (Live Synced Lyrics) |
| Click Top Bar **Clock Pill** | Toggle **Calendar Island** (Calendar & Notes) |

### Window Management & Workspaces
| Shortcut | Action |
| :--- | :--- |
| `Win + 1..4` | Slide vertically to Workspace 1–4 |
| `Win + PgUp / PgDn` | Slide to Previous / Next Workspace |
| `Win + Ctrl + 1..4` | Move focused window to Workspace 1–4 |
| `Win + H / J / K` or `Win + Arrows` | Focus window directionally |
| `Win + Shift + H / J / K / L` or `Arrows` | Move window directionally |
| `Win + Q` / `Win + M` | Close / Minimize focused window |
| `Win + T` | Toggle floating |
| `Win + F` / `Win + Shift + F` | Toggle monocle / maximize |
| `Win + Shift + G` / `Win + Shift + U` | Stack left / Unstack |
| `Win + Tab` / `Win + Shift + Tab` | Cycle stack next / previous |
| `Win + +` / `Win + -` | Resize horizontal (`+ Shift` for vertical) |
| `Win + Shift + 1 / 2 / 3` | Switch layout (`Columns` / `BSP` / `UltrawideVerticalStack`) |
| `Win + R` / `Win + P` | Retile / Pause Komorebi |
| `Win + O` / `Win + Shift + O` | Reload `whkd` / Reload Komorebi config |

---

## Installation & Usage

### Prerequisites
Run **`install-deps.cmd`** (uses `winget`) to install:
- **Komorebi** + **WHKD**
- **YASB Reborn**
- **JetBrainsMono Nerd Font** (`JetBrainsMono NFP`)

### Apply the Rice
Double-click **`apply-rice.cmd`** (or run `scripts\apply-rice.ps1`). It automatically:
1. Backs up your existing Komorebi, WHKD, YASB, and Windows Terminal configs to `backups\<timestamp>\`.
2. Copies all configs into `%USERPROFILE%` and `%USERPROFILE%\.config\`.
3. Compiles all native C# apps into `%USERPROFILE%\.config\noctalia\`.
4. Starts Komorebi, YASB, WHKD, and all background daemons (`NoctaliaPanel`, `NiriWorkspaceAnimator`, `WallpaperSelector`, `NoctaliaLauncher`, `MediaIsland`, `CalendarIsland`, `ExplorerStyler`, `DiscordVoiceWidget`).

### Optional Setup
- **Helium / Chromium Start Page**: Open `chrome://extensions`, enable **Developer mode**, click **Load unpacked**, and select the `startpage/` folder.
- **Wallpaper Engine HD Sync**: In Wallpaper Engine → *Settings → General → Windows*, enable **Override wallpaper image** so even non-video Web/3D scenes export crisp native-resolution snapshots.
- **Discord Voice Widget**: Run **`setup-discord-widget.cmd`** once to configure your local Discord RPC Client ID.

### Revert Everything
Double-click **`revert-rice.cmd`** to cleanly stop all daemons, restore the Windows taskbar & Explorer styling, and roll back to your most recent backup in `backups\`.

---

## Project Structure

```text
niri-noctalia-win/
├── apply-rice.cmd              # One-click build & deploy
├── revert-rice.cmd             # One-click stop & restore backup
├── install-deps.cmd            # Installs Komorebi, WHKD, YASB, JetBrainsMono NF
├── random-konachan-wall.cmd    # Manual trigger for Konachan HD wallpaper
├── setup-discord-widget.cmd    # Discord RPC Client ID setup helper
├── calendar-island/            # Dynamic Island Clock, Calendar & Notes
├── discord-widget/             # Desktop-pinned Discord Voice RPC overlay
├── explorer-styler/            # Win11 File Explorer Acrylic + Taskbar hider
├── komorebi/                   # komorebi.json, applications.json, whkdrc
├── launcher/                   # Solo-Win Rofi-style Search Launcher
├── media-island/               # Dynamic Island Media Player + Live Synced Lyrics
├── noctalia-panel/             # Dynamic Island Control Center (Audio/Display/System/Power)
├── screenshot/                 # NoctaliaShot Region Snip + Annotation Studio
├── scripts/                    # apply-rice.ps1, revert-rice.ps1, random-konachan-wall.ps1
├── spotifast-skin/             # Dynamic .wsz / .wmz skin generator for Spotifast
├── startpage/                  # MV3 Browser New Tab extension (live video + theme sync)
├── terminal/                   # Windows Terminal Noctalia Frosted profile
├── wallpaper-selector/         # Carousel + Wallpaper Engine + Dynamic Theme Engine
├── workspace-animator/         # 2D vertical workspace slide + Niri Overview Mode
└── yasb/                       # YASB floating pill top bar config.yaml & styles.css
```
