# GardenSandbox

**Language:** **English** | [Bahasa Indonesia](README.id.md)

Local offline server, dual-source `.bin` scene sync, and BepInEx redirect plugin for **Muv-Luv Girls Garden X** (Windows client).

> **Notice:** This is an unaffiliated fan-made preservation/offline sandbox project and is **not** affiliated with or endorsed by the game's publisher. It requires your own legitimate game client and account. This repository contains source code and tooling only; community `.bin` episode scripts live in **[GardenSandbox-Scenes](https://github.com/takoyune/GardenSandbox-Scenes)**.

---

## Folder Layout (Where Everything Goes)

When extracted into your game folder (next to `muv_luv_girlsgardenx_cl.exe`):

```text
<GameFolder>/
├── muv_luv_girlsgardenx_cl.exe
├── private_server.exe
├── Play_GardenSandbox.bat
├── BepInEx/plugins/PrivateServerRedirect.dll
└── cache/
    └── episode_scenes/    <-- Put or sync {sceneId}.bin files here
```

- **If you download `GardenSandbox-Scenes` manually:** Copy the `.bin` files from `GardenSandbox-Scenes/scenes/` into `<GameFolder>\cache\episode_scenes\`.
- **Normally you don't need to download it manually** — Sync 2 below downloads missing scenes automatically!

---

## How the Two Syncs Work

Even if a new player has **zero characters** on their real account, `GardenSandbox` unlocks every character, memory, and episode locally (`UnlockAllBuilder`), proxies public `.bundle` art/voices/BGM automatically, and uses **two automatic scene syncs**:

1. **Sync 1 — Local / Real-Account Cache Sync (on Startup):**
   - When `private_server.exe` starts, it scans your PC's official BestHTTP cache:
     ```
     %USERPROFILE%\AppData\LocalLow\KMS\マブラヴ・ガールズガーデン\com.Tivadar.Best.HTTP.v3\LocalCache\Content\
     ```
   - *(Note: That BestHTTP folder stores hashed folders with `content.cache`, **not** `.bin` filenames.)*
   - `private_server.exe` automatically finds the episode scripts inside `content.cache` and saves them as readable **`{sceneId}.bin`** files into **`<GameFolder>\cache\episode_scenes\`** (plus `master_data.bin` if missing).
   - **No login token or internet needed** — works even offline or if your token expired.
2. **Sync 2 — Community GitHub Scene Sync (On-Demand):**
   - Whenever you open an episode in-game that is **not** in `<GameFolder>\cache\episode_scenes\`, `private_server.exe` automatically downloads `{sceneId}.bin` from **[GardenSandbox-Scenes](https://github.com/takoyune/GardenSandbox-Scenes)**, saves it into `<GameFolder>\cache\episode_scenes\`, and plays it immediately.

*(You can change or disable Sync 2 in `appsettings.json` via `PrivateServer:CommunityScenesBaseUrl`.)*

---

## How to Install & Play (Step by Step)

### Which Release Zip Should You Download?

| Release File | Size | .NET Requirement | Best For |
|---|---:|---|---|
| **`GardenSandbox-win-x64.zip`** *(Recommended)* | ~43 MB | **None** (self-contained) | Most users — extract and play with zero extra installs. |
| **`GardenSandbox-win-x64-dotnet10.zip`** | ~0.5 MB | Requires **[ASP.NET Core Runtime 10.0](https://dotnet.microsoft.com/download/dotnet/10.0)** + .NET 10 Runtime (`win-x64`) | Users who already have .NET 10 installed or want a smaller download. |

1. **Install BepInEx 6 (Unity IL2CPP win-x64):**
   - Download **`BepInEx-Unity.IL2CPP-win-x64`** from:
     https://builds.bepinex.dev/projects/bepinex_be
   - Extract it into your game folder (where `muv_luv_girlsgardenx_cl.exe` is).
2. **Install GardenSandbox:**
   - Download either **`GardenSandbox-win-x64.zip`** *(no .NET needed)* or **`GardenSandbox-win-x64-dotnet10.zip`** *(requires .NET 10)* from [Releases](https://github.com/takoyune/GardenSandbox/releases/latest) and extract it into the **same** game folder.
3. **Run the official game at least once** so `master_data.bin` is in your local cache.
4. **Double-click `Play_GardenSandbox.bat`:**
   - Starts `private_server.exe`, runs Sync 1 on startup, enables `doorstop_config.ini`, and launches the game offline (with Sync 2 active for any uncached episodes).
   - When you close the game, `Play_GardenSandbox.bat` restores `doorstop_config.ini` (`enabled = false`) so you can still launch the official client normally.
5. **Updating later:** Double-click **`Update_GardenSandbox.bat`** to automatically download and apply the latest GitHub release without losing your `data/`, `cache/`, or `private_save.json`.
6. **Main Story Choices Manager:** Double-click **`Manage_Choices.bat`** to open `http://127.0.0.1:5055/sandbox/choices-ui` in your browser. It lists the permanent Main Story choices (sorted by chapter & episode, with dialogue previews and cached episode thumbnails) so you can switch or reset choices anytime. If `Play_GardenSandbox.bat` isn't running, it starts `private_server.exe` in its console window and closes it when you close the window; if `Play_GardenSandbox.bat` is already running, it reuses it safely.
7. **In-game episode labels & custom CDN URLs:** `Episodes` shows **`[Local]`**, **`[GitHub]`**, or **`[Missing]`** on `40*` / `50*` titles. After a future game update, you can also override `PrivateServer:AssetsUrl` or `PrivateServer:StaticContentUrl` inside `appsettings.json` without rebuilding.

---

## How to Get & Upload Missing `.bin` Files

Want to help complete the missing Memory (`40*`) and Special Memory (`50*`) scenes?

1. **Convert your read episodes into `.bin` files (or download all owned unread scenes):**
   - **Automatic (without opening every story):** Double-click **`Sync_Account_Scenes.bat`**. It asks for your explicit permission (`[y/N]`) to read your local Windows Registry session token (`HKCU\Software\KMS\マブラヴ・ガールズガーデン`), downloads every episode `.bin` your own account has unlocked into `cache\episode_scenes\`, and copies any scenes missing from `GardenSandbox-Scenes` into **`scenes_to_upload\`**. *(Your token is never saved or shared. **Account risk:** because this signs in to the live service with your token and calls the real API, the service operator may treat it as automated access — use at your own risk.)*
   - **From BestHTTP cache:** Read the episode once in the official client, then run `Play_GardenSandbox.bat` once. `private_server.exe` converts BestHTTP `content.cache` into `{sceneId}.bin` inside `<GameFolder>\cache\episode_scenes\`.
   - *(Or extract from a friend's `LocalCache\Content\` zip with `pip install -r requirements.txt` then `python import_besthttp_scenes.py "path\to\cache.zip" --out "path\to\cache\episode_scenes"` — never share `Cookies\` or login files.)*
2. **Check which scenes are missing:**
   - See [MISSING_SCENES.md](https://github.com/takoyune/GardenSandbox-Scenes/blob/main/MISSING_SCENES.md).
3. **Upload to GitHub:**
   - Fork **[takoyune/GardenSandbox-Scenes](https://github.com/takoyune/GardenSandbox-Scenes)**, place your missing `{sceneId}.bin` files from `<GameFolder>\cache\episode_scenes\` into `scenes/`, and open a **Pull Request**.

---

## Troubleshooting

- **`Start-Process : The operation was canceled by the user` / "Windows protected your PC" (SmartScreen):**
  Windows marks files extracted from a downloaded `.zip` as coming from the internet (`Zone.Identifier`).
  1. Right-click the `.zip` (or `private_server.exe`) → **Properties** → check **Unblock** → **OK**, **or** run this in PowerShell inside your game folder:
     ```powershell
     Get-ChildItem "<GameFolder>" -Recurse | Unblock-File
     ```
  2. If Windows SmartScreen still appears, click **More info → Run anyway**.
  3. If Windows Defender / antivirus blocks `private_server.exe`, add your game folder to exclusions or try `GardenSandbox-win-x64-dotnet10.zip`.

---

## Building from Source

Requires **.NET 10 SDK**:

```powershell
dotnet test PrivateServer.sln
.\build_release.ps1
```

See [PRIVATE_SERVER_API_GUIDE.md](PRIVATE_SERVER_API_GUIDE.md) for endpoint and protocol details.
