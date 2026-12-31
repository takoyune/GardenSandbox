# GardenSandbox

![Release](https://img.shields.io/badge/release-v1.3.3-blue)
![Game Client](https://img.shields.io/badge/client-1.0.82-green)
![Scenes](https://img.shields.io/badge/scenes-1%2C189%20%2F%201%2C307-orange)
![Platform](https://img.shields.io/badge/platform-Windows%20x64-lightgrey)

**Bahasa:** [English](README.md) | **Bahasa Indonesia**

Server sandbox offline lokal, dual-source sync scene `.bin`, pengelola pilihan & rute cerita, serta plugin redirect BepInEx untuk **Muv-Luv Girls Garden X** (klien Windows).

> Proyek fan-made independen untuk preservasi dan sandbox offline. Membutuhkan klien game resmi milikmu sendiri. Repositori ini hanya berisi source code dan tool; script episode `.bin` komunitas tersedia di **[GardenSandbox-Scenes](https://github.com/takoyune/GardenSandbox-Scenes)**.

---

## Fitur

- **Save Sandbox Offline** — Karakter, memory, outfit, episode, dan Commander Rank tersedia secara lokal di `private_save.json`.
- **Sync `.bin` Dua Sumber** — Mengekstrak script yang sudah pernah dibaca dari cache BestHTTP PC saat startup (sekaligus memperbarui `master_data.bin` jika ada versi lebih baru di cache), dan mengunduh scene yang kurang secara on-demand dari **[GardenSandbox-Scenes](https://github.com/takoyune/GardenSandbox-Scenes)**.
- **Label Status Episode** — Judul episode `40*` dan `50*` diberi awalan `[Local]`, `[GitHub]`, atau `[Missing]`.
- **Pengelola Pilihan Cerita, Main Quest & JP Preview (`Manage_Choices.bat`)** — UI web lokal di `http://127.0.0.1:5055/sandbox/choices-ui` dengan tiga tab: **Story Choices** (tombol manual Route A/B per chapter, pilihan dialog berurutan, `[RouteSwap]`), **Main Quest** (reset Main Quest ke stage `0`, lewati stage berikutnya `+1`, atau tandai semua battle selesai tanpa menghapus karakter, memory, atau episode), dan **JP Preview** (toggle opsional, **OFF** secara default, untuk menampilkan 9 karakter collab JP, 6 Memory Story collab, dan 12 episode Event Story secara in-memory tanpa bentrok dengan update EN resmi).
- **Smart Device — TALK & Tweety** — Mengisi panggilan TALK `Mtag 94` (`POST /api/sns/talks/{id}/finish`) dan timeline Tweety `Mtag 91` lengkap dengan penyimpanan pilihan balasan.
- **Battle Main Quest Offline** — Simulator turn-based deterministik `BattleSimulator` untuk pertarungan 3D nyata (`POST /api/battle/start`) memakai musuh & stat asli dari `master_data.bin`, backdrop `BFA/*` berbeda per chapter/mode, sinkronisasi party pilihanmu, serta progresi otomatis untuk node battle (`0-3`, `0-5`, …) maupun story (`0-4`, …).
- **Dukungan Redirect Regional** — `PrivateServerRedirect` mengarahkan ulang `liminalprotocol.com`, `yeuv.rwmoju.com`, `api-game-eastus2`, `assets-eastus2`, `api-game-eastasia`, `assets-eastasia`, domain polos `api-game` / `assets.muvluv-girls-garden.com`, serta host `api-game-<region>` / `assets-<region>` di masa depan ke `127.0.0.1:5055`.
- **Cek Update & Updater Bebas Rate Limit** — `Play_GardenSandbox.bat` dan `private_server.exe` mengecek GitHub Releases via redirect langsung (tanpa batas API) dan menawarkan menjalankan `Update_GardenSandbox.bat` tanpa menghapus save, cache, `master_data.bin`, atau `.env`.

---

## Mulai Cepat

### 1. Pilih File Zip Release

| File | Ukuran | Kebutuhan .NET | Kapan Dipakai |
|---|---:|---|---|
| **`GardenSandbox-win-x64.zip`** *(Direkomendasikan)* | ~44 MB | Tidak perlu (self-contained) | Kebanyakan pengguna. Ekstrak dan jalankan. |
| **`GardenSandbox-win-x64-dotnet10.zip`** | ~0.5 MB | [ASP.NET Core 10.0](https://dotnet.microsoft.com/download/dotnet/10.0) + .NET 10 Runtime (`win-x64`) | Jika .NET 10 sudah terpasang. |

### 2. Instalasi

1. Unduh **`BepInEx-Unity.IL2CPP-win-x64`** dari https://builds.bepinex.dev/projects/bepinex_be lalu ekstrak ke folder game kamu (sejajar dengan `muv_luv_girlsgardenx_cl.exe`).
2. Unduh file zip dari **[Releases](https://github.com/takoyune/GardenSandbox/releases/latest)** dan ekstrak ke folder game yang sama.
3. Jalankan game resmi sekali agar `master_data.bin` dan bundle publik tersimpan di cache lokal.
4. Jalankan **`Play_GardenSandbox.bat`**. Script akan mengecek update, menyalakan `private_server.exe`, melakukan sync cache BestHTTP lokal, mengaktifkan `doorstop_config.ini`, dan membuka game.
5. Untuk update nanti, jalankan **`Update_GardenSandbox.bat`**. Folder `data/`, `cache/`, `private_save.json`, `master_data.bin`, dan `.env` tetap aman.

---

## Status & Batasan Saat Ini

| Fitur | Status | Catatan |
|---|---|---|
| Karakter, Memory, Commander Rank | Berfungsi | Dibuat lokal di `private_save.json`. |
| Main / Event / Character Episodes | Berfungsi | Script `.bin` lokal atau on-demand dengan proxy aset/suara/BGM. |
| Memory (`40*`) & Special Memory (`50*`) | Sebagian | Membutuhkan file `.bin` yang sesuai (`[Local]` atau `[GitHub]`). **1.193 / 1.331** scene valid tersedia (**138** kurang: 20 `20*`, 28 `40*`, 82 `50*`, 8 `61*`). |
| Battle & Progresi Main Quest | Berfungsi (v1.2.0) | Musuh asli `master_data.bin`, replay `IBattleEngineEvent[]` `1.0.81`, party tersimpan, backdrop `BFA/*`, progresi battle + story. Simulasi turn/serangan dasar (belum paritas penuh pasif/aura). |
| Pilihan Cerita & Rute Chapter A/B | Berfungsi | Dikelola lewat `Manage_Choices.bat` (`127.0.0.1:5055/sandbox/choices-ui`). |
| Gacha, Edit Party, Upgrade, Affection, Maze | Sebagian / Eksperimental | Edit party sudah tersimpan dengan benar di `v1.2.0`; Maze & paritas penuh masih dikembangkan. |
| Multiplayer, Ranking, Top-up, Chat Live | Tidak Didukung | Khusus offline; hanya berjalan di `127.0.0.1:5055`. |

---

## Daftar Script

| Script | Fungsi |
|---|---|
| `Play_GardenSandbox.bat` | Mengecek release baru, menyalakan `private_server.exe`, sync cache BestHTTP lokal, mengaktifkan redirect BepInEx, membuka game, dan mengembalikan `doorstop_config.ini` saat selesai. |
| `Manage_Choices.bat` *(+ `.ps1`)* | Membuka `http://127.0.0.1:5055/sandbox/choices-ui`. Menyalakan `private_server.exe` jika belum berjalan dan menghentikannya saat jendela konsol ditutup. |
| `Update_GardenSandbox.bat` *(+ `.ps1`)* | Memasang release GitHub terbaru via redirect langsung tanpa menghapus save, cache, atau config. |
| `Sync_Account_Scenes.bat` | Helper opsional (meminta izin `[y/N]`) yang memakai token EROLABS lokal untuk mengunduh scene `.bin` milik akunmu dan menyalin yang kurang ke `scenes_to_upload\`. |
| `import_besthttp_scenes.py` | Mengekstrak file `{sceneId}.bin` dari zip `LocalCache\Content\` milik PC lain atau Android (`pip install -r requirements.txt`). |

---

## Struktur Folder

```text
<GameFolder>/
├── muv_luv_girlsgardenx_cl.exe
├── private_server.exe
├── appsettings.json                        # Override opsional
├── doorstop_config.ini                     # Diatur otomatis oleh Play_GardenSandbox.bat
├── master_data.bin                         # Diambil dari cache klien resmi
├── private_save.json                       # Save offline lokal
├── Play_GardenSandbox.bat
├── Update_GardenSandbox.bat                # Harus sejajar dengan .ps1
├── Update_GardenSandbox.ps1
├── Manage_Choices.bat                      # Harus sejajar dengan .ps1
├── Manage_Choices.ps1
├── Sync_Account_Scenes.bat
├── BepInEx/plugins/PrivateServerRedirect.dll
├── scenes_to_upload/                       # File .bin kurang yang siap dibagikan
└── cache/
    └── episode_scenes/                     # File script {sceneId}.bin
```

---

## Cara Kerja Sync Scene

1. **Sync Cache BestHTTP Lokal (saat startup)**
   `private_server.exe` memindai:
   ```text
   %USERPROFILE%\AppData\LocalLow\KMS\マブラヴ・ガールズガーデン\com.Tivadar.Best.HTTP.v3\LocalCache\Content\
   ```
   Folder itu berisi file `content.cache` dengan nama hash. Server mengekstrak script episode menjadi file `{sceneId}.bin` di `<GameFolder>\cache\episode_scenes\` dan memperbarui `master_data.bin` bila ada salinan yang lebih baru di cache. Tidak membutuhkan token login atau internet.

2. **Sync Komunitas GitHub (on-demand)**
   Saat kamu membuka episode yang belum ada di `<GameFolder>\cache\episode_scenes\`, `private_server.exe` mengunduh `{sceneId}.bin` dari **[GardenSandbox-Scenes](https://github.com/takoyune/GardenSandbox-Scenes)**, menyimpannya secara lokal, dan langsung memutarnya.

Opsi manual: salin file `.bin` dari folder `scenes/` di `GardenSandbox-Scenes` ke `<GameFolder>\cache\episode_scenes\`.

---

## Konfigurasi (`appsettings.json`)

Semua opsi di bawah `"PrivateServer"` bersifat opsional. Nilai default sudah siap untuk klien `1.0.81`.

| Key | Default | Deskripsi |
|---|---|---|
| `CommunityScenesBaseUrl` | `https://raw.githubusercontent.com/takoyune/GardenSandbox-Scenes/main/scenes/` | URL dasar unduhan `.bin` on-demand (kosongkan untuk mematikan). |
| `AnnotateEpisodeAvailability` | `true` | Tambahkan awalan `[Local]`, `[GitHub]`, atau `[Missing]` pada judul episode `40*` / `50*`. |
| `AssetsUrl` | *(default 1.0.81)* | Override URL CDN aset saat ada update game tanpa rebuild. |
| `StaticContentUrl` | *(default 1.0.81)* | Override URL CDN konten statis saat ada update game. |
| `MasterDataPath` | `<GameFolder>\master_data.bin` | Path khusus ke `master_data.bin`. |
| `SavePath` | `<GameFolder>\private_save.json` | Path khusus file save offline. |
| `CacheDir` | `<GameFolder>\cache` | Folder root khusus untuk `episode_scenes/`. |
| `BestHttpCacheDir` | *(path AppData resmi)* | Folder `LocalCache\Content` BestHTTP khusus. |
| `DisableBestHttpAutoSync` | `false` | Isi `true` untuk melewati sync cache lokal saat startup. |
| `EnableRealtimeWebSocket` | `false` | Aktifkan atau matikan stub WebSocket lokal. |
| `StrictUnhandledApi` | `false` | Kembalikan error alih-alih stub umum untuk API yang belum dikenal (debugging). |
| `LogPath` | `<GameFolder>\private_server.log` | Path khusus file log server. |

---

## Membagikan Scene `.bin` yang Kurang

Lihat daftar scene yang masih kurang di **[MISSING_SCENES.md](https://github.com/takoyune/GardenSandbox-Scenes/blob/main/MISSING_SCENES.md)**.

1. **Kumpulkan file `.bin`** (pilih salah satu):
   - **Dari membaca di game (PC):** Baca episode di klien resmi, lalu jalankan `Play_GardenSandbox.bat` sekali. File hasil ekstraksi masuk ke `<GameFolder>\cache\episode_scenes\`.
   - **Dari Android:** Ikuti panduan Shizuku + ZArchiver (Android 13–16) atau catatan rename `Android/data` (Android 11–12) di **[GardenSandbox-Scenes](https://github.com/takoyune/GardenSandbox-Scenes#contributing-from-android)**.
   - **Dari zip cache:** `pip install -r requirements.txt`, lalu `python import_besthttp_scenes.py "path\to\cache.zip" --out "path\to\cache\episode_scenes"`.
   - **Sync akun otomatis (opsional):** Jalankan `Sync_Account_Scenes.bat` lalu ketik `y` untuk mengizinkan pembacaan token Windows Registry lokal. Scene yang kurang disalin ke `<GameFolder>\scenes_to_upload\`. Token tidak pernah disimpan atau diupload; script ini menghubungi API resmi dengan akunmu, gunakan atas risiko sendiri.
2. **Upload file `.bin`** (pilih salah satu):
   - **Google Drive:** Seret & lepas file `.bin` ke folder **[`scenes_to_upload`](https://drive.google.com/drive/folders/1qGgQljhiILd7FtuLAcAHFyiS4dV-lB4G?usp=sharing)**.
   - **GitHub PR:** Fork **[GardenSandbox-Scenes](https://github.com/takoyune/GardenSandbox-Scenes)**, tambahkan file ke `scenes/`, lalu buka Pull Request.

> Bagikan hanya file `{sceneId}.bin`. Jangan pernah mengupload `cache\device_id.txt`, `Cookies\`, `.mlgg_session.json`, `.env`, atau `private_save.json`.

---

## Troubleshooting

- **Windows SmartScreen / `The operation was canceled by the user`**
  File hasil ekstrak zip membawa penanda `Zone.Identifier`. Klik kanan zip (atau `private_server.exe`) → **Properties** → centang **Unblock**, atau jalankan:
  ```powershell
  Get-ChildItem "<GameFolder>" -Recurse | Unblock-File
  ```
  Jika antivirus memblokir `private_server.exe`, kecualikan folder game atau pakai `GardenSandbox-win-x64-dotnet10.zip`.
- **Membuka `.exe` game langsung masih mencoba terhubung ke `127.0.0.1:5055`**
  BepInEx tetap aktif jika sesi sebelumnya tidak tertutup dengan rapi. Buka `doorstop_config.ini` lalu ubah `enabled = false` (atau rename `winhttp.dll` sementara).
- **`private_server.exe` terkunci atau port `5055` sedang dipakai**
  Tutup jendela konsol `Play_GardenSandbox.bat` atau `Manage_Choices.bat` yang terbuka (atau akhiri `private_server.exe` di Task Manager), lalu coba lagi.
- **File `.bat` langsung menutup**
  Pastikan setiap `.bat` berada di folder yang sama dengan file `.ps1` pasangannya (`Update_GardenSandbox.ps1`, `Manage_Choices.ps1`).
- **`master_data.bin` tidak ditemukan atau layar kosong**
  Jalankan game resmi sekali sampai masuk layar utama, tutup, lalu jalankan `Play_GardenSandbox.bat`.
- **Reset save offline**
  Tutup `private_server.exe`, hapus atau ganti nama `private_save.json`, lalu jalankan `Play_GardenSandbox.bat`.

---

## FAQ

- **Apakah `Play_GardenSandbox.bat` menyentuh akun asli saya?**
  Tidak. Trafik game diarahkan ke `127.0.0.1:5055`. Hanya script opsional `Sync_Account_Scenes.bat` yang menghubungi API resmi dengan tokenmu.
- **Bagaimana cara kembali ke server resmi?**
  Tutup game yang dibuka lewat `Play_GardenSandbox.bat` agar `doorstop_config.ini` kembali ke `enabled = false`, lalu jalankan klien resmi seperti biasa.
- **Apa yang terjadi saat game resmi update?**
  Jalankan `Update_GardenSandbox.bat` saat release baru tersedia, atau isi override `PrivateServer:AssetsUrl` dan `StaticContentUrl` di `appsettings.json`.
- **Kenapa `vfx_catalog.hash` atau aset lain error `404` pada versi lama?**
  Versi lama memakai path aset klien lama. Jalankan `Update_GardenSandbox.bat` untuk naik ke versi terbaru.
- **Apakah harus memasang .NET 10?**
  Tidak untuk `GardenSandbox-win-x64.zip`. Hanya `GardenSandbox-win-x64-dotnet10.zip` yang membutuhkan runtime .NET 10.

---

## Build dari Source

Membutuhkan **.NET 10 SDK**:

```powershell
dotnet test PrivateServer.sln
.\build_release.ps1
```

Lihat [PRIVATE_SERVER_API_GUIDE.md](PRIVATE_SERVER_API_GUIDE.md) untuk detail endpoint dan protokol.

## Patch QoL Offline Opsional (`[SandboxQoL]`)

Saat dijalankan dengan `--private-server`, `PrivateServerRedirect` juga menyediakan toggle kualitas hidup (QoL) dan restorasi Steam khusus offline di `BepInEx\config\local.mlgg.privateserver.redirect.cfg`:

| Key | Default | Deskripsi |
| --- | --- | --- |
| `EnableSkipUnlock` | `true` | Selalu izinkan tombol Skip di battle (termasuk Maze) |
| `AutoSkipBattle` | `false` | Tekan Skip otomatis begitu battle mengizinkannya |
| `UnlockAnsweredChoices` | `true` | Biarkan pilihan rute/dialog yang sudah dijawab tetap bisa dipilih di dalam game |
| `EnableSteamRestore` | `true` | Ubah path aset `/Guard/` → `/Default/` dan `/XG/` → `/X/`, set `GameRating = Rated`, dan aktifkan tampilan cockpit |
| `DisableMosaic` | `false` | Nonaktifkan keyword pass renderer mosaik dinamis |

Patch ini tidak pernah aktif di mode live (tanpa `--private-server`).

## Kredit

- [GirlsGarden/GardenHook](https://github.com/GirlsGarden/GardenHook) — inspirasi dan temuan komunitas untuk target hook battle skip, pilihan skenario, restorasi Steam, dan mosaic renderer. Diimplementasikan ulang secara clean-room sebagai patch BepInEx/refleksi di proyek ini.
