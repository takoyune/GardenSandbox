# GardenSandbox

![Release](https://img.shields.io/badge/release-v1.1.4-blue)
![Game Client](https://img.shields.io/badge/client-1.0.81-green)
![Scenes](https://img.shields.io/badge/scenes-1%2C127%20%2F%201%2C307-orange)
![Platform](https://img.shields.io/badge/platform-Windows%20x64-lightgrey)

**Bahasa:** [English](README.md) | **Bahasa Indonesia**

Server sandbox offline lokal, dual-sync scene `.bin`, pengelola pilihan Main Story, dan plugin redirect BepInEx untuk **Muv-Luv Girls Garden X** (klien Windows).

> **Catatan:** Proyek fan-made / arsip offline independen. Tidak berafiliasi dengan atau didukung oleh penerbit game. Membutuhkan klien game resmi milikmu sendiri. Repositori ini hanya berisi source code dan tool — file script episode `.bin` komunitas tersedia di **[GardenSandbox-Scenes](https://github.com/takoyune/GardenSandbox-Scenes)**.

---

## Fitur Utama

- **100% Terbuka Secara Lokal** — Semua karakter, memory, outfit, episode, dan level Commander maksimal terbuka offline (`private_save.json`).
- **2 Sync `.bin` Otomatis** — Mengambil script yang sudah pernah dibaca dari cache BestHTTP di PC kamu, dan otomatis mengunduh scene yang kurang dari **[GardenSandbox-Scenes](https://github.com/takoyune/GardenSandbox-Scenes)** saat diputar.
- **Label Status Episode di Game** — Judul episode `40*` / `50*` otomatis diberi label **`[Local]`**, **`[GitHub]`**, atau **`[Missing]`**.
- **Pengelola Pilihan Main Story (`Manage_Choices.bat`)** — UI web offline yang menampilkan pilihan permanen ("choice matters") berurutan per chapter & episode, lengkap dengan pratinjau dialog dan thumbnail episode.
- **Battle Maze & Progresi Offline** — Mainkan battle, pilihan rute, relic, edit party, gacha, dan upgrade karakter secara offline.
- **Aman untuk Klien Resmi** — Saat game ditutup, `doorstop_config.ini` otomatis dikembalikan ke `enabled = false` agar klien resmi tetap bisa dipakai normal.
- **Updater Bebas Rate Limit (`Update_GardenSandbox.bat`)** — Update langsung dari GitHub Releases via redirect (tanpa batas API) dengan save, cache, dan config tetap aman.

---

## Mulai Cepat (Instal & Main)

### 1. Pilih File Zip Release

| File Release | Ukuran | Kebutuhan .NET | Cocok Untuk |
|---|---:|---|---|
| **`GardenSandbox-win-x64.zip`** *(Direkomendasikan)* | ~44 MB | **Tidak perlu** (self-contained) | Kebanyakan pengguna — ekstrak langsung main. |
| **`GardenSandbox-win-x64-dotnet10.zip`** | ~0.5 MB | **[ASP.NET Core 10.0](https://dotnet.microsoft.com/download/dotnet/10.0)** + .NET 10 Runtime (`win-x64`) | Pengguna yang sudah memasang .NET 10. |

### 2. Langkah Instalasi

1. **Pasang BepInEx 6 (Unity IL2CPP win-x64):**
   Unduh **`BepInEx-Unity.IL2CPP-win-x64`** dari https://builds.bepinex.dev/projects/bepinex_be lalu ekstrak ke folder game kamu (sejajar dengan `muv_luv_girlsgardenx_cl.exe`).
2. **Ekstrak GardenSandbox:**
   Unduh file zip dari **[Releases](https://github.com/takoyune/GardenSandbox/releases/latest)** dan ekstrak ke folder game yang **sama**.
3. **Jalankan game resmi sekali** agar `master_data.bin` dan bundle publik tersimpan di cache lokal.
4. **Klik dua kali `Play_GardenSandbox.bat`:**
   Menyalakan `private_server.exe`, menjalankan sync cache lokal, mengaktifkan `doorstop_config.ini`, dan membuka game offline.
5. **Update nanti:**
   Klik dua kali **`Update_GardenSandbox.bat`** untuk memasang versi terbaru tanpa menghapus `data/`, `cache/`, `private_save.json`, `master_data.bin`, atau `.env`.

---

## Apa yang Berfungsi & Batasan Saat Ini

| Fitur | Status | Catatan |
|---|---|---|
| Karakter, Memory, Max Rank | Berfungsi | Dibuka lokal lewat `UnlockAllBuilder`. |
| Main / Event / Character Episodes | Berfungsi | Memutar script `.bin` lokal atau unduhan otomatis + proxy art/suara/BGM. |
| Memory (`40*`) & Special Memory (`50*`) | Sebagian | Membutuhkan file `.bin` (`[Local]` atau `[GitHub]`). **`1,131` / `1,307`** tersedia. |
| Pengelola Pilihan Main Story | Berfungsi | Pilihan permanen (`SceneBranchMaster`) lewat `Manage_Choices.bat` (`127.0.0.1:5055/sandbox/choices-ui`). |
| Gacha, Party, Upgrade, Affection | Berfungsi | Disimpan lokal di `private_save.json`. |
| Maze Battle / Pilihan Rute | Berfungsi | Simulasi offline & progresi relic/rute. |
| Multiplayer / Ranking / Top-up / Chat Live | Tidak Didukung | Khusus sandbox offline — hanya berjalan di `127.0.0.1:5055`. |
| Thumbnail Episode di Choices UI | Opsional | Dimuat dari `cache\choice_thumbs\{episodeId}.png` jika tersedia. |

---

## Daftar Script

| Script | Fungsi |
|---|---|
| **`Play_GardenSandbox.bat`** | Menyalakan `private_server.exe`, sync cache BestHTTP lokal, mengaktifkan redirect BepInEx, membuka game, dan mengembalikan `doorstop_config.ini` saat selesai. |
| **`Manage_Choices.bat`** *(+ `.ps1`)* | Membuka UI web pilihan Main Story (`http://127.0.0.1:5055/sandbox/choices-ui`). Jika server belum jalan, otomatis dinyalakan di jendela konsolnya dan berhenti saat jendela ditutup. |
| **`Update_GardenSandbox.bat`** *(+ `.ps1`)* | Mengecek & memasang release GitHub terbaru (bisa reinstall versi yang sama jika diperlukan) tanpa menghapus save, cache, atau config. |
| **`Sync_Account_Scenes.bat`** | Helper opsional (meminta izin `[y/N]`) yang memakai token EROLABS lokal untuk mengunduh scene `.bin` milik akunmu dan menyalin yang belum ada di repo ke `scenes_to_upload\`. |
| **`import_besthttp_scenes.py`** | Mengekstrak file `{sceneId}.bin` dari zip folder `LocalCache\Content\` milik teman (`pip install -r requirements.txt`). |

---

## Struktur Folder

```text
<GameFolder>/
├── muv_luv_girlsgardenx_cl.exe
├── private_server.exe
├── appsettings.json                        # Override opsional (URL CDN, label, dll.)
├── doorstop_config.ini                     # Diatur otomatis oleh Play_GardenSandbox.bat
├── master_data.bin                         # Diambil dari cache klien resmi
├── private_save.json                       # Save offline lokal kamu
├── Play_GardenSandbox.bat
├── Update_GardenSandbox.bat                # Harus sejajar dengan file .ps1-nya
├── Update_GardenSandbox.ps1
├── Manage_Choices.bat                      # Harus sejajar dengan file .ps1-nya
├── Manage_Choices.ps1
├── Sync_Account_Scenes.bat
├── BepInEx/plugins/PrivateServerRedirect.dll
├── scenes_to_upload/                       # File .bin kurang yang siap dibagikan
└── cache/
    ├── episode_scenes/                     # File script {sceneId}.bin disimpan di sini
    └── choice_thumbs/                      # Thumbnail opsional {episodeId}.png untuk Choices UI
```

---

## Cara Kerja 2 Sync Otomatis

1. **Sync 1 — Sync Cache BestHTTP Lokal (saat Startup):**
   Saat `private_server.exe` dijalankan, server memindai:
   ```text
   %USERPROFILE%\AppData\LocalLow\KMS\マブラヴ・ガールズガーデン\com.Tivadar.Best.HTTP.v3\LocalCache\Content\
   ```
   Folder tersebut berisi file `content.cache` dengan nama folder hash (bukan file `.bin`). `private_server.exe` otomatis mengekstrak script episode menjadi **`{sceneId}.bin`** di `<GameFolder>\cache\episode_scenes\` (beserta `master_data.bin` jika belum ada). **Tidak butuh token login atau internet.**

2. **Sync 2 — Sync Komunitas GitHub (On-Demand):**
   Saat kamu membuka episode yang belum ada di `<GameFolder>\cache\episode_scenes\`, `private_server.exe` otomatis mengunduh `{sceneId}.bin` dari **[GardenSandbox-Scenes](https://github.com/takoyune/GardenSandbox-Scenes)**, menyimpannya secara lokal, dan langsung memutarnya.

*(Opsi manual: jika mengunduh `GardenSandbox-Scenes` sendiri, salin file `.bin` dari `scenes/` ke `<GameFolder>\cache\episode_scenes\`.)*

---

## Konfigurasi (`appsettings.json`)

Semua opsi di dalam `"PrivateServer"` bersifat opsional — nilai default sudah langsung berjalan untuk klien `1.0.81`.

| Key | Default | Deskripsi |
|---|---|---|
| `CommunityScenesBaseUrl` | `https://raw.githubusercontent.com/takoyune/GardenSandbox-Scenes/main/scenes/` | URL dasar unduhan otomatis `.bin` Sync 2 (kosongkan untuk mematikan). |
| `AnnotateEpisodeAvailability` | `true` | Tambahkan label `[Local]`, `[GitHub]`, atau `[Missing]` pada judul episode `40*` / `50*`. |
| `AssetsUrl` | *(default 1.0.81)* | Override saat ada update game baru tanpa perlu rebuild. |
| `StaticContentUrl` | *(default 1.0.81)* | Override URL CDN konten statis saat ada update game baru. |
| `MasterDataPath` | `<GameFolder>\master_data.bin` | Path khusus ke `master_data.bin`. |
| `SavePath` | `<GameFolder>\private_save.json` | Path khusus file save offline. |
| `CacheDir` | `<GameFolder>\cache` | Folder root khusus untuk `episode_scenes/` dan `choice_thumbs/`. |
| `BestHttpCacheDir` | *(path AppData resmi)* | Folder `LocalCache\Content` BestHTTP khusus. |
| `DisableBestHttpAutoSync` | `false` | Isi `"true"` untuk melewati Sync 1 saat startup. |
| `EnableRealtimeWebSocket` | `false` | Aktifkan/matikan stub WebSocket lokal. |
| `StrictUnhandledApi` | `false` | Kembalikan error alih-alih stub umum untuk API yang belum dikenal (debugging). |
| `LogPath` | `<GameFolder>\private_server.log` | Path khusus file log server. |

---

## Cara Membagikan Scene `.bin` yang Kurang

Bantu lengkapi scene Memory (`40*`) dan Special Memory (`50*`) yang terdaftar di **[MISSING_SCENES.md](https://github.com/takoyune/GardenSandbox-Scenes/blob/main/MISSING_SCENES.md)**:

1. **Kumpulkan file `.bin`** (pilih salah satu):
   - **Otomatis:** Jalankan **`Sync_Account_Scenes.bat`** lalu ketik **`y`** saat diminta izin membaca token Windows Registry lokal. Scene yang kurang otomatis disalin ke `<GameFolder>\scenes_to_upload\`. *(Token tidak pernah disimpan atau dikirim. **Risiko akun:** script ini memanggil API resmi dengan tokenmu — gunakan atas risiko sendiri.)*
   - **Dari membaca di game:** Baca episode di klien resmi, lalu jalankan `Play_GardenSandbox.bat` sekali. Hasil konversi `.bin` tersimpan di `<GameFolder>\cache\episode_scenes\`.
   - **Dari zip cache teman:** `pip install -r requirements.txt`, lalu `python import_besthttp_scenes.py "path\to\cache.zip" --out "path\to\cache\episode_scenes"`.
2. **Upload file `.bin` kamu** (pilih salah satu):
   - **Cara mudah (tanpa GitHub PR):** Seret & lepas file `.bin` ke folder **[Google Drive `scenes_to_upload`](https://drive.google.com/drive/folders/1AEh9rRtPsrD0MssdU6uVfRya6K45nFRO)**.
   - **GitHub Pull Request:** Fork **[GardenSandbox-Scenes](https://github.com/takoyune/GardenSandbox-Scenes)**, salin file `.bin` ke `scenes/`, lalu buka Pull Request.

> **Keamanan:** **Jangan pernah** mengupload `cache\device_id.txt`, `Cookies\`, `.mlgg_session.json`, `.env`, atau `private_save.json` — bagikan **hanya** file `{sceneId}.bin`!

---

## Troubleshooting

- **`Start-Process : The operation was canceled by the user` / Windows SmartScreen:**
  File hasil ekstrak `.zip` unduhan ditandai sebagai file internet (`Zone.Identifier`).
  1. Klik kanan file `.zip` (atau `private_server.exe`) → **Properties** → centang **Unblock** → **OK**, **atau** jalankan di PowerShell:
     ```powershell
     Get-ChildItem "<GameFolder>" -Recurse | Unblock-File
     ```
  2. Jika SmartScreen muncul, klik **More info → Run anyway**.
  3. Jika antivirus memblokir `private_server.exe`, tambahkan folder game ke pengecualian atau pakai `GardenSandbox-win-x64-dotnet10.zip`.
- **`private_server.exe` terkunci / "being used by another process" atau port `5055` sedang dipakai:**
  Tutup jendela konsol `Play_GardenSandbox.bat` atau `Manage_Choices.bat` yang masih terbuka (atau akhiri `private_server.exe` di Task Manager), lalu coba lagi.
- **File `.bat` langsung menutup dengan error:**
  Pastikan setiap file `.bat` berada di **folder yang sama** dengan file `.ps1` pasangannya (`Update_GardenSandbox.ps1`, `Manage_Choices.ps1`).
- **`master_data.bin` tidak ditemukan / layar kosong saat dibuka:**
  Buka game resmi sekali sampai masuk layar utama, tutup, lalu jalankan `Play_GardenSandbox.bat`.
- **Reset save offline:**
  Tutup `private_server.exe`, hapus (atau ganti nama) `private_save.json`, lalu jalankan `Play_GardenSandbox.bat` untuk membuat save baru yang sudah terbuka semua.
- **Thumbnail episode tidak muncul di Choices UI:**
  UI tetap berjalan normal; thumbnail bersifat opsional dan dimuat dari `cache\choice_thumbs\{episodeId}.png`.

---

## FAQ

- **Apakah `Play_GardenSandbox.bat` menyentuh akun asli saya?**
  Tidak. Semua trafik game diarahkan ke `127.0.0.1:5055` secara lokal. Hanya `Sync_Account_Scenes.bat` (opsional) yang menghubungi API resmi dengan tokenmu.
- **Bagaimana cara kembali bermain di server resmi?**
  Cukup tutup game yang dibuka lewat `Play_GardenSandbox.bat` — script otomatis mengembalikan `doorstop_config.ini` (`enabled = false`). Setelah itu jalankan game resmi seperti biasa.
- **Bagaimana jika game resmi mendapat update?**
  Kamu bisa mengisi override `PrivateServer:AssetsUrl` / `StaticContentUrl` di `appsettings.json` tanpa rebuild, atau jalankan `Update_GardenSandbox.bat` saat release baru tersedia.
- **Apakah harus install .NET 10?**
  Tidak, jika memakai **`GardenSandbox-win-x64.zip`**. Hanya versi ringan `GardenSandbox-win-x64-dotnet10.zip` yang membutuhkan runtime .NET 10.

---

## Build dari Source

Membutuhkan **.NET 10 SDK**:

```powershell
dotnet test PrivateServer.sln
.\build_release.ps1
```

Lihat [PRIVATE_SERVER_API_GUIDE.md](PRIVATE_SERVER_API_GUIDE.md) untuk detail endpoint dan protokol.
