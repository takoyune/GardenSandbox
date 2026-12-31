# GardenSandbox

![Release](https://img.shields.io/badge/release-v1.3.3-blue)
![Game Client](https://img.shields.io/badge/client-1.0.82-green)
![Scenes](https://img.shields.io/badge/scenes-1%2C189%20%2F%201%2C307-orange)
![Platform](https://img.shields.io/badge/platform-Windows%20x64-lightgrey)

**Language:** **English** | [Bahasa Indonesia](README.id.md)

Local offline sandbox server, dual-source `.bin` scene sync, story choice & route manager, and BepInEx redirect plugin for **Muv-Luv Girls Garden X** (Windows client).

> Unaffiliated fan-made preservation and offline sandbox project. Requires your own legitimate game client. This repository contains source code and tooling only; community `.bin` episode scripts live in **[GardenSandbox-Scenes](https://github.com/takoyune/GardenSandbox-Scenes)**.

---

## Features

- **Offline Sandbox Save** — Characters, memories, outfits, episodes, and Commander Rank are available locally in `private_save.json`.
- **Dual-Source `.bin` Sync** — Extracts scripts you already read from your PC's BestHTTP cache on startup (and refreshes `master_data.bin` when a newer cached copy exists), and fetches missing scenes on demand from **[GardenSandbox-Scenes](https://github.com/takoyune/GardenSandbox-Scenes)**.
- **Episode Availability Labels** — `40*` and `50*` episode titles are prefixed with `[Local]`, `[GitHub]`, or `[Missing]`.
- **Story Choices, Main Quest & JP Preview (`Manage_Choices.bat`)** — Local web UI at `http://127.0.0.1:5055/sandbox/choices-ui` with three tabs: **Story Choices** (manual chapter Route A/B switches, individual dialogue choices in chapter order, `[RouteSwap]` scene remapping), **Main Quest** (reset Main Quest to stage `0`, clear next stage `+1`, or clear all Main Quest battles without losing characters, memories, or episodes), and **JP Preview** (opt-in toggle, **OFF** by default, to preview 9 JP-ahead collab characters, 6 collab Memory Stories, and 12 Event Story episodes in memory without conflicting with official EN updates).
- **Smart Device — TALK & Tweety** — Hydrates valid `Mtag 94` TALK calls (`POST /api/sns/talks/{id}/finish`) and `Mtag 91` Tweety timelines with reply branch persistence.
- **Offline Main Quest Battles** — Deterministic turn-based `BattleSimulator` driving real 3D fights (`POST /api/battle/start`) with real `master_data.bin` enemies, stats, `BFA/*` battlefield backdrops per chapter/mode, saved party sync, and automatic Main Quest progression across both battle (`0-3`, `0-5`, …) and story (`0-4`, …) nodes.
- **Regional Redirect Support** — `PrivateServerRedirect` rewrites `liminalprotocol.com`, `yeuv.rwmoju.com`, `api-game-eastus2`, `assets-eastus2`, `api-game-eastasia`, `assets-eastasia`, bare `api-game` / `assets.muvluv-girls-garden.com`, and future `api-game-<region>` / `assets-<region>` hosts to `127.0.0.1:5055`.
- **Rate-Limit-Free Update Check & Updater** — `Play_GardenSandbox.bat` and `private_server.exe` check GitHub Releases via direct redirect (no API rate limit) and offer to run `Update_GardenSandbox.bat`, which keeps your save, cache, `master_data.bin`, and `.env`.

---

## Quick Start

### 1. Choose a Release Zip

| File | Size | .NET Requirement | Use When |
|---|---:|---|---|
| **`GardenSandbox-win-x64.zip`** *(Recommended)* | ~44 MB | None (self-contained) | Most users. Extract and run. |
| **`GardenSandbox-win-x64-dotnet10.zip`** | ~0.5 MB | [ASP.NET Core 10.0](https://dotnet.microsoft.com/download/dotnet/10.0) + .NET 10 Runtime (`win-x64`) | You already have .NET 10 installed. |

### 2. Install

1. Download **`BepInEx-Unity.IL2CPP-win-x64`** from https://builds.bepinex.dev/projects/bepinex_be and extract it into your game folder (next to `muv_luv_girlsgardenx_cl.exe`).
2. Download your zip from **[Releases](https://github.com/takoyune/GardenSandbox/releases/latest)** and extract it into the same game folder.
3. Launch the official game once so `master_data.bin` and public bundles are cached locally.
4. Run **`Play_GardenSandbox.bat`**. It checks for updates, starts `private_server.exe`, syncs your local BestHTTP cache, enables `doorstop_config.ini`, and launches the game.
5. To update later, run **`Update_GardenSandbox.bat`**. Your `data/`, `cache/`, `private_save.json`, `master_data.bin`, and `.env` are preserved.

---

## Current Status & Limitations

| Feature | Status | Notes |
|---|---|---|
| Characters, Memories, Commander Rank | Working | Generated locally in `private_save.json`. |
| Main / Event / Character Episodes | Working | Local or on-demand `.bin` scripts with proxied assets/voice/BGM. |
| Memory (`40*`) & Special Memory (`50*`) | Partial | Requires the matching `.bin` file (`[Local]` or `[GitHub]`). **1,193 / 1,331** valid scenes available (**138** missing: 20 `20*`, 28 `40*`, 82 `50*`, 8 `61*`). |
| Main Quest Battles & Progression | Working (v1.2.0) | Real `master_data.bin` enemies, `1.0.81` `IBattleEngineEvent[]` replay, saved squad, `BFA/*` fields, battle + story node advance. Basic turn/attack simulation (not full passive/aura parity). |
| Story Choices & Chapter Route A/B | Working | Managed via `Manage_Choices.bat` (`127.0.0.1:5055/sandbox/choices-ui`). |
| Gacha, Party Edit, Upgrades, Affection, Maze | Partial / Experimental | Party editing saves cleanly in `v1.2.0`; Maze & full progression parity are still in progress. |
| Multiplayer, Rankings, Payments, Live Chat | Not Supported | Offline only; binds to `127.0.0.1:5055`. |

---

## Scripts

| Script | Purpose |
|---|---|
| `Play_GardenSandbox.bat` | Checks for newer releases, starts `private_server.exe`, syncs local BestHTTP cache, enables BepInEx redirect, launches the game, and restores `doorstop_config.ini` on exit. |
| `Manage_Choices.bat` *(+ `.ps1`)* | Opens `http://127.0.0.1:5055/sandbox/choices-ui`. Starts `private_server.exe` if it is not running and stops it when you close the console window. |
| `Update_GardenSandbox.bat` *(+ `.ps1`)* | Installs the latest GitHub release via direct redirect without removing saves, cache, or config. |
| `Sync_Account_Scenes.bat` | Optional opt-in helper (asks `[y/N]`) that uses your local EROLABS token to download unlocked `.bin` scenes and copy missing ones to `scenes_to_upload\`. |
| `import_besthttp_scenes.py` | Extracts `{sceneId}.bin` files from another PC's or Android device's `LocalCache\Content\` zip (`pip install -r requirements.txt`). |

---

## Folder Layout

```text
<GameFolder>/
├── muv_luv_girlsgardenx_cl.exe
├── private_server.exe
├── appsettings.json                        # Optional overrides
├── doorstop_config.ini                     # Auto-toggled by Play_GardenSandbox.bat
├── master_data.bin                         # Cached from official client
├── private_save.json                       # Local offline save
├── Play_GardenSandbox.bat
├── Update_GardenSandbox.bat                # Keep paired with .ps1
├── Update_GardenSandbox.ps1
├── Manage_Choices.bat                      # Keep paired with .ps1
├── Manage_Choices.ps1
├── Sync_Account_Scenes.bat
├── BepInEx/plugins/PrivateServerRedirect.dll
├── scenes_to_upload/                       # Missing .bin files staged for sharing
└── cache/
    └── episode_scenes/                     # {sceneId}.bin scripts
```

---

## How Scene Sync Works

1. **Local BestHTTP Cache Sync (on startup)**
   `private_server.exe` scans:
   ```text
   %USERPROFILE%\AppData\LocalLow\KMS\マブラヴ・ガールズガーデン\com.Tivadar.Best.HTTP.v3\LocalCache\Content\
   ```
   That folder contains hashed `content.cache` entries. The server extracts episode scripts into readable `{sceneId}.bin` files under `<GameFolder>\cache\episode_scenes\` and refreshes `master_data.bin` if the cache holds a newer copy. No login token or internet connection is required.

2. **Community GitHub Sync (on demand)**
   When you open an episode that is not yet in `<GameFolder>\cache\episode_scenes\`, `private_server.exe` downloads `{sceneId}.bin` from **[GardenSandbox-Scenes](https://github.com/takoyune/GardenSandbox-Scenes)**, saves it locally, and plays it immediately.

Manual option: copy `.bin` files from `scenes/` in `GardenSandbox-Scenes` into `<GameFolder>\cache\episode_scenes\`.

---

## Configuration (`appsettings.json`)

All keys under `"PrivateServer"` are optional. Defaults work for client `1.0.81`.

| Key | Default | Description |
|---|---|---|
| `CommunityScenesBaseUrl` | `https://raw.githubusercontent.com/takoyune/GardenSandbox-Scenes/main/scenes/` | Base URL for on-demand `.bin` downloads (leave empty to disable). |
| `AnnotateEpisodeAvailability` | `true` | Prefix `40*` / `50*` episode titles with `[Local]`, `[GitHub]`, or `[Missing]`. |
| `AssetsUrl` | *(1.0.81 default)* | Override assets CDN URL after a future game update without rebuilding. |
| `StaticContentUrl` | *(1.0.81 default)* | Override static content CDN base URL after a future game update. |
| `MasterDataPath` | `<GameFolder>\master_data.bin` | Custom path to `master_data.bin`. |
| `SavePath` | `<GameFolder>\private_save.json` | Custom path to the offline save file. |
| `CacheDir` | `<GameFolder>\cache` | Custom root folder for `episode_scenes/`. |
| `BestHttpCacheDir` | *(Official AppData path)* | Custom BestHTTP `LocalCache\Content` folder. |
| `DisableBestHttpAutoSync` | `false` | Set `true` to skip local cache sync on startup. |
| `EnableRealtimeWebSocket` | `false` | Enable or disable the local WebSocket stub endpoint. |
| `StrictUnhandledApi` | `false` | Return errors instead of generic stubs for unknown API calls (debugging). |
| `LogPath` | `<GameFolder>\private_server.log` | Custom server log file path. |

---

## Contributing Missing `.bin` Scenes

See the remaining missing scenes in **[MISSING_SCENES.md](https://github.com/takoyune/GardenSandbox-Scenes/blob/main/MISSING_SCENES.md)**.

1. **Collect `.bin` files** (pick one):
   - **From reading in-game (PC):** Read an episode in the official client, then run `Play_GardenSandbox.bat` once. Extracted files appear in `<GameFolder>\cache\episode_scenes\`.
   - **From Android:** Follow the Shizuku + ZArchiver guide (Android 13–16) or the `Android/data` rename note (Android 11–12) in **[GardenSandbox-Scenes](https://github.com/takoyune/GardenSandbox-Scenes#contributing-from-android)**.
   - **From a cache zip:** `pip install -r requirements.txt`, then `python import_besthttp_scenes.py "path\to\cache.zip" --out "path\to\cache\episode_scenes"`.
   - **Automatic account sync (opt-in):** Run `Sync_Account_Scenes.bat` and type `y` to allow reading your local Windows Registry token. Missing scenes are copied into `<GameFolder>\scenes_to_upload\`. Your token is never saved or uploaded; this contacts the official API with your account, so use at your own risk.
2. **Upload `.bin` files** (pick one):
   - **Google Drive:** Drop `.bin` files into the shared **[`scenes_to_upload` folder](https://drive.google.com/drive/folders/1qGgQljhiILd7FtuLAcAHFyiS4dV-lB4G?usp=sharing)**.
   - **GitHub PR:** Fork **[GardenSandbox-Scenes](https://github.com/takoyune/GardenSandbox-Scenes)**, add files under `scenes/`, and open a Pull Request.

> Share only `{sceneId}.bin` files. Never upload `cache\device_id.txt`, `Cookies\`, `.mlgg_session.json`, `.env`, or `private_save.json`.

---

## Troubleshooting

- **Windows SmartScreen / `The operation was canceled by the user`**
  Files extracted from a downloaded zip carry a `Zone.Identifier` tag. Right-click the zip (or `private_server.exe`) → **Properties** → check **Unblock**, or run:
  ```powershell
  Get-ChildItem "<GameFolder>" -Recurse | Unblock-File
  ```
  If antivirus flags `private_server.exe`, exclude the game folder or use `GardenSandbox-win-x64-dotnet10.zip`.
- **Launching the game `.exe` directly still tries to connect to `127.0.0.1:5055`**
  BepInEx stays enabled if a previous session did not exit cleanly. Open `doorstop_config.ini` and set `enabled = false` (or temporarily rename `winhttp.dll`).
- **`private_server.exe` is locked or port `5055` is busy**
  Close any open `Play_GardenSandbox.bat` or `Manage_Choices.bat` console window (or end `private_server.exe` in Task Manager) and retry.
- **`.bat` script closes immediately**
  Keep each `.bat` in the same folder as its matching `.ps1` file (`Update_GardenSandbox.ps1`, `Manage_Choices.ps1`).
- **Missing `master_data.bin` or blank screen**
  Run the official game once until the title or home screen loads, close it, then launch `Play_GardenSandbox.bat`.
- **Resetting your offline save**
  Close `private_server.exe`, delete or rename `private_save.json`, and run `Play_GardenSandbox.bat`.

---

## FAQ

- **Does `Play_GardenSandbox.bat` touch my real account?**
  No. Game traffic is redirected to `127.0.0.1:5055`. Only the optional `Sync_Account_Scenes.bat` script contacts the official API with your token.
- **How do I play the official game again?**
  Close the game launched by `Play_GardenSandbox.bat` so `doorstop_config.ini` resets to `enabled = false`, then launch the official client normally.
- **What happens after a game update?**
  Run `Update_GardenSandbox.bat` once a new release is posted, or temporarily override `PrivateServer:AssetsUrl` and `StaticContentUrl` in `appsettings.json`.
- **Why does `vfx_catalog.hash` or another asset return `404` on an old build?**
  Older releases hardcode older client asset paths. Run `Update_GardenSandbox.bat` to update to the current release.
- **Do I need to install .NET 10?**
  Not with `GardenSandbox-win-x64.zip`. Only `GardenSandbox-win-x64-dotnet10.zip` requires the .NET 10 runtime.

---

## Building from Source

Requires **.NET 10 SDK**:

```powershell
dotnet test PrivateServer.sln
.\build_release.ps1
```

See [PRIVATE_SERVER_API_GUIDE.md](PRIVATE_SERVER_API_GUIDE.md) for endpoint and protocol details.

## Optional Offline QoL Patches (`[SandboxQoL]`)

When launched with `--private-server`, `PrivateServerRedirect` also provides optional offline-only quality-of-life and Steam-restoration toggles in `BepInEx\config\local.mlgg.privateserver.redirect.cfg`:

| Key | Default | Description |
| --- | --- | --- |
| `EnableSkipUnlock` | `true` | Always allow the battle Skip button (including Maze) |
| `AutoSkipBattle` | `false` | Automatically trigger Skip as soon as a battle allows it |
| `UnlockAnsweredChoices` | `true` | Keep already-answered route/dialogue choices selectable in-game |
| `EnableSteamRestore` | `true` | Switch `/Guard/` → `/Default/` and `/XG/` → `/X/` asset paths, set `GameRating = Rated`, and enable cockpit view |
| `DisableMosaic` | `false` | Disable the dynamic mosaic renderer pass keyword |

These patches never activate in live mode (without `--private-server`).

## Credits

- [GirlsGarden/GardenHook](https://github.com/GirlsGarden/GardenHook) — inspiration and community discovery of the battle skip, scenario choice, Steam restoration, and mosaic renderer hook targets. Implemented independently here as a clean-room BepInEx/reflection patch set.

## How `Manage_Choices` (`v1.4.0`) Connects

```mermaid
flowchart LR
    UI["Manage_Choices Web UI (/sandbox/choices-ui)"]
    SAVE["private_save.json (SaveStore)"]
    MD["master_data.bin (Read-Only on Disk)"]
    OV["In-Memory Overlays (JpCollab + EventSchedule)"]
    PLG["PrivateServerRedirect (BepInEx, --private-server)"]
    GAME["Game Client"]

    UI -->|"Story Choices / Main Quest / JP Preview / QoL / Events"| SAVE
    SAVE --> OV
    MD --> OV
    OV -->|"Annotated MasterData"| GAME
    SAVE -->|"GET /sandbox/qol"| PLG
    PLG -->|"Skip / Unlock Choices / Steam Restore / Mosaic"| GAME
```
