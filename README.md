# GardenSandbox

![Release](https://img.shields.io/badge/release-v1.1.1-blue)
![Game Client](https://img.shields.io/badge/client-1.0.81-green)
![Scenes](https://img.shields.io/badge/scenes-1%2C087%20%2F%201%2C303-orange)
![Platform](https://img.shields.io/badge/platform-Windows%20x64-lightgrey)

**Language:** **English** | [Bahasa Indonesia](README.id.md)

Local offline sandbox server, dual-source `.bin` scene sync, Main Story choice manager, and BepInEx redirect plugin for **Muv-Luv Girls Garden X** (Windows client).

> **Notice:** Unaffiliated fan-made preservation / offline sandbox project. Not affiliated with or endorsed by the game's publisher. Requires your own legitimate game client. This repository contains source code and tooling only — community `.bin` episode scripts live in **[GardenSandbox-Scenes](https://github.com/takoyune/GardenSandbox-Scenes)**.

---

## Key Features

- **100% Unlocked Locally** — All characters, memories, outfits, episodes, and max Commander Level unlocked offline (`private_save.json`).
- **Two Automatic `.bin` Syncs** — Pulls scripts you already read from your PC's BestHTTP cache, and auto-fetches missing scenes from **[GardenSandbox-Scenes](https://github.com/takoyune/GardenSandbox-Scenes)** on demand.
- **In-Game Availability Labels** — `40*` / `50*` episode titles are labeled **`[Local]`**, **`[GitHub]`**, or **`[Missing]`** automatically.
- **Main Story Choices Manager (`Manage_Choices.bat`)** — Offline web UI showing permanent "choice matters" branches in chapter/episode order, with dialogue previews and episode thumbnails.
- **Maze Battle & Progression Support** — Play battles, route selections, relics, party edits, gacha, and character upgrades offline.
- **Safe Official Client Restore** — Closing the game automatically sets `doorstop_config.ini` back to `enabled = false` so your official client keeps working normally.
- **Rate-Limit-Free Updater (`Update_GardenSandbox.bat`)** — Updates from GitHub Releases via direct redirect (no API rate limit) while preserving your save, cache, and config.

---

## Quick Start (Install & Play)

### 1. Choose Your Release Zip

| Release File | Size | .NET Requirement | Best For |
|---|---:|---|---|
| **`GardenSandbox-win-x64.zip`** *(Recommended)* | ~44 MB | **None** (self-contained) | Most users — extract and play. |
| **`GardenSandbox-win-x64-dotnet10.zip`** | ~0.5 MB | **[ASP.NET Core 10.0](https://dotnet.microsoft.com/download/dotnet/10.0)** + .NET 10 Runtime (`win-x64`) | Users who already have .NET 10 installed. |

### 2. Install Steps

1. **Install BepInEx 6 (Unity IL2CPP win-x64):**
   Download **`BepInEx-Unity.IL2CPP-win-x64`** from https://builds.bepinex.dev/projects/bepinex_be and extract it into your game folder (next to `muv_luv_girlsgardenx_cl.exe`).
2. **Extract GardenSandbox:**
   Download your zip from **[Releases](https://github.com/takoyune/GardenSandbox/releases/latest)** and extract it into the **same** game folder.
3. **Run the official game once** so `master_data.bin` and public bundles exist in your local cache.
4. **Double-click `Play_GardenSandbox.bat`:**
   Starts `private_server.exe`, runs local cache sync, enables `doorstop_config.ini`, and launches the game offline.
5. **Updating later:**
   Double-click **`Update_GardenSandbox.bat`** to install the latest release without losing `data/`, `cache/`, `private_save.json`, `master_data.bin`, or `.env`.

---

## What Works & Known Limitations

| Feature | Status | Notes |
|---|---|---|
| Characters, Memories, Max Rank | Working | Unlocked locally via `UnlockAllBuilder`. |
| Main / Event / Character Episodes | Working | Plays local or auto-downloaded `.bin` scripts + proxied art/voice/BGM. |
| Memory (`40*`) & Special Memory (`50*`) | Partial | Needs the corresponding `.bin` file (`[Local]` or `[GitHub]`). **`1,131` / `1,307`** available. |
| Main Story Choices Manager | Working | Permanent branches (`SceneBranchMaster` flag) via `Manage_Choices.bat` (`127.0.0.1:5055/sandbox/choices-ui`). |
| Gacha, Party, Upgrades, Affection | Working | Saved locally in `private_save.json`. |
| Maze Battle / Route Selection | Working | Offline simulation & relic/route progression. |
| Multiplayer / Rankings / Payments / Live Chat | Not Supported | Offline sandbox only — runs strictly on `127.0.0.1:5055`. |
| Missing Episode Thumbnails in Choices UI | Optional | Thumbnails read from `cache\choice_thumbs\{episodeId}.png` if present. |

---

## Scripts Cheat Sheet

| Script | Purpose |
|---|---|
| **`Play_GardenSandbox.bat`** | Starts `private_server.exe`, syncs local BestHTTP cache, enables BepInEx redirect, launches the game, and restores `doorstop_config.ini` on exit. |
| **`Manage_Choices.bat`** *(+ `.ps1`)* | Opens the Main Story Choices web UI (`http://127.0.0.1:5055/sandbox/choices-ui`). Starts `private_server.exe` in its console if not running and stops it when you close the window. |
| **`Update_GardenSandbox.bat`** *(+ `.ps1`)* | Checks and installs the latest GitHub release (even reinstalling the same version if needed) without losing saves, cache, or config. |
| **`Sync_Account_Scenes.bat`** | Optional helper (asks `[y/N]`) that uses your local EROLABS token to download unlocked `.bin` scenes and stage missing ones in `scenes_to_upload\`. |
| **`import_besthttp_scenes.py`** | Extracts `{sceneId}.bin` files from another PC's `LocalCache\Content\` zip (requires `pip install -r requirements.txt`). |

---

## Folder Layout

```text
<GameFolder>/
├── muv_luv_girlsgardenx_cl.exe
├── private_server.exe
├── appsettings.json                        # Optional overrides (CDN URLs, labels, etc.)
├── doorstop_config.ini                     # Auto-toggled by Play_GardenSandbox.bat
├── master_data.bin                         # Cached from official client
├── private_save.json                       # Your local offline save
├── Play_GardenSandbox.bat
├── Update_GardenSandbox.bat                # Keep paired with .ps1
├── Update_GardenSandbox.ps1
├── Manage_Choices.bat                      # Keep paired with .ps1
├── Manage_Choices.ps1
├── Sync_Account_Scenes.bat
├── BepInEx/plugins/PrivateServerRedirect.dll
├── scenes_to_upload/                       # Missing .bin files staged for sharing
└── cache/
    ├── episode_scenes/                     # {sceneId}.bin scripts live here
    └── choice_thumbs/                      # Optional {episodeId}.png thumbnails for Choices UI
```

---

## How the Two Automatic Syncs Work

1. **Sync 1 — Local BestHTTP Cache Sync (on Startup):**
   When `private_server.exe` starts, it scans:
   ```text
   %USERPROFILE%\AppData\LocalLow\KMS\マブラヴ・ガールズガーデン\com.Tivadar.Best.HTTP.v3\LocalCache\Content\
   ```
   That folder stores hashed `content.cache` files (not `.bin` filenames). `private_server.exe` converts any cached episode scripts into readable **`{sceneId}.bin`** files inside `<GameFolder>\cache\episode_scenes\` (and copies `master_data.bin` if missing). **No login token or internet required.**

2. **Sync 2 — Community GitHub Sync (On-Demand):**
   Whenever you open an episode not yet in `<GameFolder>\cache\episode_scenes\`, `private_server.exe` automatically downloads `{sceneId}.bin` from **[GardenSandbox-Scenes](https://github.com/takoyune/GardenSandbox-Scenes)**, saves it locally, and plays it immediately.

*(Manual option: if you download `GardenSandbox-Scenes` yourself, copy the `.bin` files from `scenes/` into `<GameFolder>\cache\episode_scenes\`.)*

---

## Configuration (`appsettings.json`)

All keys under `"PrivateServer"` are optional — defaults work out of the box for client `1.0.81`.

| Key | Default | Description |
|---|---|---|
| `CommunityScenesBaseUrl` | `https://raw.githubusercontent.com/takoyune/GardenSandbox-Scenes/main/scenes/` | Base URL for Sync 2 on-demand `.bin` downloads (leave empty to disable). |
| `AnnotateEpisodeAvailability` | `true` | Prefix `40*` / `50*` episode titles with `[Local]`, `[GitHub]`, or `[Missing]`. |
| `AssetsUrl` | *(1.0.81 default)* | Override after a future game update without rebuilding. |
| `StaticContentUrl` | *(1.0.81 default)* | Override static content CDN base URL after a future game update. |
| `MasterDataPath` | `<GameFolder>\master_data.bin` | Custom path to `master_data.bin`. |
| `SavePath` | `<GameFolder>\private_save.json` | Custom path for the offline save file. |
| `CacheDir` | `<GameFolder>\cache` | Custom root folder for `episode_scenes/` and `choice_thumbs/`. |
| `BestHttpCacheDir` | *(Official AppData path)* | Custom BestHTTP `LocalCache\Content` folder. |
| `DisableBestHttpAutoSync` | `false` | Set `"true"` to skip Sync 1 on startup. |
| `EnableRealtimeWebSocket` | `false` | Enable/disable local WebSocket stub endpoint. |
| `StrictUnhandledApi` | `false` | Return errors instead of generic stubs for unknown API calls (debugging). |
| `LogPath` | `<GameFolder>\private_server.log` | Custom server log file path. |

---

## Contributing Missing `.bin` Scenes

Help complete the remaining Memory (`40*`) and Special Memory (`50*`) scenes listed in **[MISSING_SCENES.md](https://github.com/takoyune/GardenSandbox-Scenes/blob/main/MISSING_SCENES.md)**:

1. **Collect `.bin` files** (choose one):
   - **Automatic:** Run **`Sync_Account_Scenes.bat`** and type **`y`** when asked for permission to read your local Windows Registry token. Missing scenes are copied automatically into `<GameFolder>\scenes_to_upload\`. *(Your token is never saved or uploaded. **Account risk:** this calls the live API with your token — use at your own risk.)*
   - **From reading in-game:** Read an episode in the official client, then run `Play_GardenSandbox.bat` once. Your converted `.bin` files appear in `<GameFolder>\cache\episode_scenes\`.
   - **From a friend's cache zip:** `pip install -r requirements.txt`, then `python import_besthttp_scenes.py "path\to\cache.zip" --out "path\to\cache\episode_scenes"`.
2. **Upload your `.bin` files** (choose one):
   - **Easy way (no GitHub PR needed):** Drag & drop the `.bin` files into the shared **[Google Drive `scenes_to_upload` folder](https://drive.google.com/drive/folders/1AEh9rRtPsrD0MssdU6uVfRya6K45nFRO)**.
   - **GitHub Pull Request:** Fork **[GardenSandbox-Scenes](https://github.com/takoyune/GardenSandbox-Scenes)**, copy your `.bin` files into `scenes/`, and open a Pull Request.

> **Safety:** **Never** upload `cache\device_id.txt`, `Cookies\`, `.mlgg_session.json`, `.env`, or `private_save.json` — share **only** `{sceneId}.bin` files!

---

## Troubleshooting

- **`Start-Process : The operation was canceled by the user` / Windows SmartScreen:**
  Files extracted from a downloaded `.zip` are tagged as internet files (`Zone.Identifier`).
  1. Right-click the `.zip` (or `private_server.exe`) → **Properties** → check **Unblock** → **OK**, **or** run in PowerShell:
     ```powershell
     Get-ChildItem "<GameFolder>" -Recurse | Unblock-File
     ```
  2. On SmartScreen, click **More info → Run anyway**.
  3. If antivirus blocks `private_server.exe`, exclude your game folder or use `GardenSandbox-win-x64-dotnet10.zip`.
- **`private_server.exe` is locked / "being used by another process" or port `5055` is busy:**
  Close any open `Play_GardenSandbox.bat` or `Manage_Choices.bat` console window first (or end `private_server.exe` in Task Manager), then retry.
- **`.bat` script closes immediately with an error:**
  Make sure each `.bat` stays in the **same folder** as its matching `.ps1` file (`Update_GardenSandbox.ps1`, `Manage_Choices.ps1`).
- **Missing `master_data.bin` / blank screen on launch:**
  Launch the official game once until you reach the title/home screen, close it, then run `Play_GardenSandbox.bat`.
- **Resetting your offline save:**
  Close `private_server.exe`, delete (or rename) `private_save.json`, and run `Play_GardenSandbox.bat` to generate a fresh unlocked save.
- **Episode thumbnail missing in Choices UI:**
  The UI still works normally; thumbnails are optional PNGs loaded from `cache\choice_thumbs\{episodeId}.png`.

---

## FAQ

- **Does `Play_GardenSandbox.bat` touch my real account?**
  No. All game traffic is redirected to `127.0.0.1:5055` locally. Only `Sync_Account_Scenes.bat` (optional, opt-in) contacts the official API with your token.
- **How do I play the official game again?**
  Just close the game launched via `Play_GardenSandbox.bat` — it restores `doorstop_config.ini` (`enabled = false`) automatically. Then launch the official client normally.
- **What happens when the official game updates?**
  You can temporarily override `PrivateServer:AssetsUrl` / `StaticContentUrl` in `appsettings.json` without rebuilding, or run `Update_GardenSandbox.bat` once a new release is posted.
- **Do I need to install .NET 10?**
  No if you use **`GardenSandbox-win-x64.zip`**. Only the tiny `GardenSandbox-win-x64-dotnet10.zip` requires the .NET 10 runtime.

---

## Building from Source

Requires **.NET 10 SDK**:

```powershell
dotnet test PrivateServer.sln
.\build_release.ps1
```

See [PRIVATE_SERVER_API_GUIDE.md](PRIVATE_SERVER_API_GUIDE.md) for endpoint and protocol details.
