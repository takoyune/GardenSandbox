# GardenSandbox

**Bahasa:** [English](README.md) | **Bahasa Indonesia**

Server offline lokal, dual-sync scene `.bin`, dan plugin redirect BepInEx untuk **Muv-Luv Girls Garden X** (klien Windows).

> **Catatan:** Ini adalah proyek fan-made / arsip offline independen dan **tidak** berafiliasi dengan atau didukung oleh penerbit game. Proyek ini membutuhkan klien game resmi dan akun milikmu sendiri. Repositori ini hanya berisi source code dan tool; file script episode `.bin` komunitas tersedia di **[GardenSandbox-Scenes](https://github.com/takoyune/GardenSandbox-Scenes)**.

---

## Struktur Folder (Tempat File Disimpan)

Setelah diekstrak ke folder game kamu (sejajar dengan `muv_luv_girlsgardenx_cl.exe`):

```text
<GameFolder>/
├── muv_luv_girlsgardenx_cl.exe
├── private_server.exe
├── Play_GardenSandbox.bat
├── BepInEx/plugins/PrivateServerRedirect.dll
└── cache/
    └── episode_scenes/    <-- File {sceneId}.bin disimpan / disinkronkan di sini
```

- **Jika kamu mengunduh `GardenSandbox-Scenes` secara manual:** Salin file `.bin` dari `GardenSandbox-Scenes/scenes/` ke `<GameFolder>\cache\episode_scenes\`.
- **Biasanya tidak perlu unduh manual** — Sync 2 di bawah otomatis mengunduh scene yang kurang saat kamu memutarnya!

---

## Cara Kerja 2 Sync Otomatis

Meskipun akun asli kamu masih baru (**belum punya karakter sama sekali**), `GardenSandbox` membuka semua karakter, memory, dan episode secara lokal (`UnlockAllBuilder`), meng-cache asset `.bundle` (gambar/suara/BGM) otomatis, dan memakai **2 sync otomatis**:

1. **Sync 1 — Sync Cache Lokal / Akun Asli (saat Startup):**
   - Saat `private_server.exe` dijalankan, server otomatis memindai folder cache BestHTTP di PC kamu:
     ```
     %USERPROFILE%\AppData\LocalLow\KMS\マブラヴ・ガールズガーデン\com.Tivadar.Best.HTTP.v3\LocalCache\Content\
     ```
   - *(Catatan: Folder BestHTTP tersebut berisi folder hash dengan file `content.cache`, **bukan** file `.bin`.)*
   - `private_server.exe` otomatis membaca script episode di dalam `content.cache` dan menyimpannya sebagai **`{sceneId}.bin`** di **`<GameFolder>\cache\episode_scenes\`** (beserta `master_data.bin` jika belum ada).
   - **Tidak memakai token login atau internet** — tetap berjalan walaupun offline atau token kedaluwarsa.
2. **Sync 2 — Sync Komunitas GitHub (Otomatis saat Buka Episode):**
   - Setiap kali kamu membuka episode di game yang **belum** ada di `<GameFolder>\cache\episode_scenes\`, `private_server.exe` otomatis mengunduh `{sceneId}.bin` dari **[GardenSandbox-Scenes](https://github.com/takoyune/GardenSandbox-Scenes)**, menyimpannya ke `<GameFolder>\cache\episode_scenes\`, dan langsung memutarnya.

*(Sync 2 bisa diubah atau dimatikan di `appsettings.json` lewat `PrivateServer:CommunityScenesBaseUrl`.)*

---

## Cara Install & Main (Langkah demi Langkah)

### Pilih Versi Zip Rilis yang Mana?

| File Rilis | Ukuran | Kebutuhan .NET | Cocok Untuk |
|---|---:|---|---|
| **`GardenSandbox-win-x64.zip`** *(Disarankan)* | ~43 MB | **Tidak perlu install .NET** (self-contained) | Kebanyakan pengguna — langsung ekstrak dan main. |
| **`GardenSandbox-win-x64-dotnet10.zip`** | ~0.5 MB | Butuh **[ASP.NET Core Runtime 10.0](https://dotnet.microsoft.com/download/dotnet/10.0)** + .NET 10 Runtime (`win-x64`) | Pengguna yang sudah punya .NET 10 atau ingin unduhan super kecil. |

1. **Install BepInEx 6 (Unity IL2CPP win-x64):**
   - Unduh **`BepInEx-Unity.IL2CPP-win-x64`** dari:
     https://builds.bepinex.dev/projects/bepinex_be
   - Ekstrak ke folder game kamu (tempat `muv_luv_girlsgardenx_cl.exe` berada).
2. **Install GardenSandbox:**
   - Unduh **`GardenSandbox-win-x64.zip`** *(tanpa .NET)* atau **`GardenSandbox-win-x64-dotnet10.zip`** *(butuh .NET 10)* dari [Releases](https://github.com/takoyune/GardenSandbox/releases/latest) dan ekstrak ke folder game yang **sama**.
3. **Jalankan game resmi minimal 1 kali** agar `master_data.bin` tersimpan di cache lokal.
4. **Klik 2x `Play_GardenSandbox.bat`:**
   - Menjalankan `private_server.exe`, melakukan Sync 1 saat startup, mengaktifkan `doorstop_config.ini`, dan membuka game dalam mode offline (dengan Sync 2 aktif).
   - Saat game ditutup, `Play_GardenSandbox.bat` otomatis mengembalikan `doorstop_config.ini` ke `enabled = false` agar kamu tetap bisa membuka game resmi secara normal.
5. **Update ke versi baru:** Klik 2x **`Update_GardenSandbox.bat`** untuk mengunduh dan memasang rilis GitHub terbaru secara otomatis tanpa menghapus `data/`, `cache/`, atau `private_save.json`.
6. **Manajer Pilihan Cerita Utama (`Manage_Choices.bat`):** Klik 2x **`Manage_Choices.bat`** untuk membuka `http://127.0.0.1:5055/sandbox/choices-ui` di browser. Halaman ini menampilkan daftar pilihan permanen Main Story (urut per chapter & episode, lengkap dengan pratinjau dialog dan thumbnail episode) sehingga kamu bisa mengganti atau mereset pilihan kapan saja. Jika `Play_GardenSandbox.bat` belum berjalan, server akan dijalankan di jendela tersebut dan ikut berhenti saat jendela ditutup; jika sudah berjalan, server yang ada akan dipakai tanpa dimatikan.
7. **Label ketersediaan episode & konfigurasi CDN:** Daftar `Episodes` menampilkan tag **`[Local]`**, **`[GitHub]`**, atau **`[Missing]`** pada judul `40*` / `50*`. Jika nanti ada update game baru, kamu juga bisa mengubah `PrivateServer:AssetsUrl` atau `PrivateServer:StaticContentUrl` di `appsettings.json` tanpa perlu rebuild.

---

## Cara Ambil & Upload File `.bin` yang Masih Kurang

Ingin membantu melengkapi Memory (`40*`) dan Special Memory (`50*`) yang belum ada?

1. **Ambil file `.bin` dari akunmu (tanpa perlu buka cerita satu per satu):**
   - **Otomatis (tanpa membuka cerita di game):** Klik 2x **`Sync_Account_Scenes.bat`**. Tool ini akan meminta izin (`[y/N]`) untuk membaca token sesi lokal dari Windows Registry (`HKCU\Software\KMS\マブラヴ・ガールズガーデン`), mengunduh semua `.bin` episode yang dimiliki akunmu ke `cache\episode_scenes\`, dan menyalin scene yang belum ada di `GardenSandbox-Scenes` ke folder **`scenes_to_upload\`**. *(Token tidak pernah disimpan atau dikirim ke mana pun. **Risiko akun:** karena tool ini login ke server resmi dengan token akunmu dan memanggil API asli, operator layanan dapat menganggapnya sebagai akses otomatis — gunakan dengan risiko sendiri.)*
   - **Dari cache BestHTTP:** Buka episode tersebut di game resmi, lalu jalankan `Play_GardenSandbox.bat` sekali. `private_server.exe` otomatis mengonversi `content.cache` menjadi `{sceneId}.bin` di `<GameFolder>\cache\episode_scenes\`.
   - *(Atau ekstrak dari `.zip` folder `LocalCache\Content\` milik teman dengan `pip install -r requirements.txt` lalu `python import_besthttp_scenes.py "path\to\cache.zip" --out "path\to\cache\episode_scenes"` — jangan pernah kirim folder `Cookies\` atau file login.)*
2. **Cek daftar scene yang masih kurang:**
   - Lihat [MISSING_SCENES.md](https://github.com/takoyune/GardenSandbox-Scenes/blob/main/MISSING_SCENES.md).
3. **Upload ke GitHub:**
   - Fork **[takoyune/GardenSandbox-Scenes](https://github.com/takoyune/GardenSandbox-Scenes)**, taruh file `{sceneId}.bin` dari `<GameFolder>\cache\episode_scenes\` ke folder `scenes/`, lalu buat **Pull Request**.

---

## Troubleshooting

- **`Start-Process : The operation was canceled by the user` / "Windows protected your PC" (SmartScreen):**
  Windows menandai file hasil ekstrak `.zip` unduhan dari internet (`Zone.Identifier`).
  1. Klik kanan file `.zip` (atau `private_server.exe`) → **Properties** → centang **Unblock** → **OK**, **atau** jalankan perintah PowerShell ini di folder game kamu:
     ```powershell
     Get-ChildItem "<GameFolder>" -Recurse | Unblock-File
     ```
  2. Jika SmartScreen masih muncul, klik **More info → Run anyway**.
  3. Jika Windows Defender / antivirus memblokir `private_server.exe`, tambahkan folder game ke pengecualian (exclusions) atau coba `GardenSandbox-win-x64-dotnet10.zip`.

---

## Build dari Source

Membutuhkan **.NET 10 SDK**:

```powershell
dotnet test PrivateServer.sln
.\build_release.ps1
```

Lihat [PRIVATE_SERVER_API_GUIDE.md](PRIVATE_SERVER_API_GUIDE.md) untuk detail endpoint dan protokol.
