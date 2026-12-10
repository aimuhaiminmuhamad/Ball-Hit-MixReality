# Pengalaman Development — Ball Hit MR

Catatan cara game mixed reality ini dibuat di Quest 3: masalah yang ditemui, penyebabnya, dan pelajarannya. Terakhir diperbarui 10 Desember 2026.

- Panduan teknis untuk Claude Code: [`.claude/skills/quest-mr-dev/`](../.claude/skills/quest-mr-dev/SKILL.md)
- Arsitektur project: [`CLAUDE.md`](../CLAUDE.md)

## Gamenya

Pemain melempar **bola sungguhan** ke monster virtual di lantai ruangan selama 60 detik. Kamera Quest mengenali bola dengan model YOLO yang dilatih sendiri, dan hasil scan ruangan menentukan tempat monster muncul.

## Status

| Bagian | Status |
|---|---|
| Deteksi dan tracking bola | Berjalan, sudah dicoba di Quest |
| Satu ronde penuh 60 detik | Berjalan tanpa error Unity |
| Tanpa batas area (Guardian) | Berjalan, sudah dicoba di Quest |
| Monster hanya di dalam ruangan | Perbaikan terpasang, **belum diuji** |
| Pause otomatis saat headset terlepas | Belum dibuat |

## Masalah dan pelajaran

### 1. Model AI bawaan tidak mengenali bola
Model COCO hanya menemukan bola di 1 dari 205 foto. Kami merekam 287 foto di Quest dan melatih model sendiri. Di 54 foto uji, semua bola ditemukan.

**Pelajaran:** uji model bawaan dengan foto dari perangkat aslinya sebelum membangun game di atasnya. Pisahkan foto uji per blok waktu, karena foto yang berurutan hampir sama dan membuat hasil terlihat lebih bagus dari kenyataan.

### 2. Tombol PLAY tidak bisa ditekan
Ribuan error terjadi di kode pointer karena scene tidak punya EventSystem.

**Pelajaran:** baca log perangkat dulu. Dari luar hanya terlihat "tombol mati".

### 3. Bola hilang setelah scan ruangan
Saat ruangan termuat, MRUK menggeser ruang tracking sampai beberapa meter, sedangkan posisi kamera masih memakai koordinat lama.

**Pelajaran:** di mixed reality, pastikan setiap posisi jelas memakai koordinat apa.

### 4. Warna bola selalu abu-abu
Data warna dari GPU dibaca setelah datanya kedaluwarsa.

**Pelajaran:** salin hasil `AsyncGPUReadback` di dalam callback.

### 5. Layar tiba-tiba hitam
Bukan error game. Sensor Quest mengira headset dilepas, 4 kali dalam satu ronde.

**Pelajaran:** periksa log sistem, bukan hanya log Unity.

### 6. Batas area dan scan ruangan adalah dua hal berbeda
Guardian bisa dimatikan dengan mode *boundaryless*. Scan ruangan tetap dibutuhkan supaya game tahu letak lantai.

**Pelajaran:** tanpa Guardian tidak ada peringatan saat mendekati tembok, jadi kosongkan area main dulu.

### 7. Monster muncul di luar ruangan
Penyebabnya **belum pasti**, karena log hilang saat Quest restart. Aturan spawn diperketat dan posisi setiap monster sekarang dicatat.

**Pelajaran:** ambil log segera setelah masalah terjadi, dan catat data penting sejak awal.

## Cara kerja yang terbukti efektif

1. Ubah kode, lalu build lewat Unity.
2. Pasang ke Quest: `bash .claude/skills/quest-mr-dev/scripts/quest.sh deploy`
3. Main satu ronde dengan headset.
4. Baca log: `bash .claude/skills/quest-mr-dev/scripts/quest.sh log`
5. Cari bukti penyebabnya, baru perbaiki.

Build yang berhasil belum berarti gamenya benar, karena kamera Quest tidak berfungsi di Unity Editor.

## Sebelum masuk ke repository

- [ ] **Ganti tujuan Git.** `origin` masih mengarah ke repository contoh milik Meta.
- [x] **Foto dataset tidak ikut.** `BallDataset/` berisi foto rumah, jadi sudah masuk `.gitignore`. Simpan cadangannya di tempat lain.
- [ ] **Cek lisensi aset.** `Dark UI` dan `RPG Monster DUO PBR Polyart` adalah aset pihak ketiga. Umumnya aset Unity Asset Store tidak boleh dibagikan di repository publik.
- [x] **Kode training tersimpan** di folder `Training/`.
- [x] **Pengaturan pribadi tidak ikut.** `.claude/settings.local.json` sudah masuk `.gitignore`.

## Langkah berikutnya

- [ ] Uji monster di dalam ruangan.
- [ ] Pause otomatis saat headset terlepas.
- [ ] Rekam dataset di ruangan dan cahaya lain, karena model baru dilatih di satu ruangan.
- [ ] Tambahkan suara saat monster muncul dan terkena bola.
- [ ] Persiapan rilis: matikan perekam dataset dan bola debug hijau.
