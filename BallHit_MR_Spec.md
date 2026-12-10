# Ball Hit MR — Project Spec

Game mixed reality untuk Meta Quest 3/3S. Bola **asli** dilacak lewat Passthrough Camera API. Musuh (target) di-spawn di **dinding dan lantai** ruangan. Pemain mengenai musuh dengan bola untuk mendapat skor dalam **60 detik**.

Basis project: [oculus-samples/Unity-PassthroughCameraApiSamples](https://github.com/oculus-samples/Unity-PassthroughCameraApiSamples)

---

## 1. Target

| # | Target | Kriteria selesai |
|---|---|---|
| T1 | Track bola asli | Posisi 3D bola di world space ter-update ≥ 10 Hz, error < ~10 cm pada jarak 1–3 m |
| T2 | Multi-spawn enemy | Beberapa enemy aktif bersamaan, muncul di permukaan WALL dan FLOOR dari scene MRUK |
| T3 | Hit dengan bola | Bola fisik yang mengenai enemy memicu hit (efek + despawn) |
| T4 | Score | Setiap hit menambah poin, tampil di UI |
| T5 | Timer 60 detik | Game berakhir otomatis saat waktu habis |
| T6 | UI | Panel menampilkan Timer dan Score selama main |
| T7 | Tombol Play | Game hanya mulai setelah user menekan tombol **Play** |

---

## 2. Tech stack

- **Unity** 6000.3.22f1 (Unity 6.3), URP
- **Meta XR SDK / MRUK** v81 ke atas (scene understanding, Passthrough Camera API)
- **Meta Interaction SDK** (ray dan poke ke UI)
- **Unity Inference Engine** (YOLO, dari sample MultiObjectDetection). Mulai di 2.2.x, upgrade setelah stabil.
- **Device:** Quest 3/3S, Horizon OS v74 ke atas
- **Permission:** `horizonos.permission.HEADSET_CAMERA`, `com.oculus.permission.USE_SCENE`

---

## 3. Game flow

```
[Boot] → minta permission kamera dan scene → load room MRUK
   ↓
[Menu]      Panel: judul + tombol PLAY (skor terakhir jika ada)
   ↓  klik PLAY
[Countdown] 3..2..1 (opsional)
   ↓
[Playing]   Timer 60 → 0, spawner aktif, hit = +poin
   ↓  timer = 0
[GameOver]  Spawner stop, semua enemy despawn, tampil skor akhir + tombol PLAY AGAIN
   ↓  klik PLAY AGAIN
[Countdown] ...
```

State machine: `Menu → Countdown → Playing → GameOver → Countdown ...`

---

## 4. Arsitektur dan script

```
Scenes/BallHitGame.unity
├── [BuildingBlock] Camera Rig + Passthrough
├── MRUK                         (load scene room dari device)
├── PassthroughCamera            (dari sample: akses kamera + intrinsics + pose)
├── BallDetection                (YOLO atau color tracker)
├── BallProxy                    (SphereCollider + Rigidbody kinematic, tag "Ball")
├── GameManager                  (state, timer, score)
├── EnemySpawner                 (pool + spawn di WALL/FLOOR)
└── GameUI (World Space Canvas)
    ├── MenuPanel   (Title, BtnPlay, LastScore)
    ├── HUDPanel    (TxtTimer, TxtScore)
    └── GameOverPanel (TxtFinalScore, BtnPlayAgain)
```

| Script | Tanggung jawab |
|---|---|
| `BallDetector.cs` | Ambil frame kamera, jalankan deteksi, keluarkan `(centerPx, bboxWidthPx, timestamp)` |
| `BallTracker.cs` | Ubah pixel ke posisi 3D (ray CameraToWorld + jarak dari diameter bola), smoothing, prediksi |
| `BallProxy.cs` | Gerakkan collider kinematic ke posisi hasil tracking, matikan collider saat bola hilang |
| `GameManager.cs` | State machine, timer 60 dtk, skor, event `OnScoreChanged`, `OnTimeChanged`, `OnStateChanged` |
| `EnemySpawner.cs` | Object pooling, spawn di permukaan WALL/FLOOR, jaga jumlah enemy aktif |
| `Enemy.cs` | Deteksi tabrakan dengan bola, lapor hit, efek, kembali ke pool, lifetime opsional |
| `GameUI.cs` | Tampilkan panel sesuai state, update teks timer/skor, handle tombol Play |

---

## 5. Ball tracking

### 5.1 Pipeline

```
Frame kamera (≈30 fps)
  → Deteksi (YOLO "sports ball" / HSV color)
  → center bbox (px), lebar bbox (px), timestamp frame
  → Ray dari pose kamera PADA timestamp frame (CameraToWorld)
  → jarak = focalPx × diameterBola / lebarBBoxPx
  → posisi = ray.origin + ray.direction × jarak
  → smoothing (One Euro / Kalman) + prediksi velocity × latensi
  → BallProxy.MovePosition()
```

### 5.2 Metode deteksi

- **Tahap 1 (prototipe):** YOLO dari sample MultiObjectDetection. Filter kelas COCO `sports ball` (index 32), ambil confidence tertinggi.
- **Tahap 2 (produksi):** bola warna neon + HSV threshold di compute shader untuk ~30 Hz dan hasil lebih stabil.

### 5.3 Parameter

| Parameter | Default | Catatan |
|---|---|---|
| `ballDiameter` | 0.20 m | Ukur bola asli |
| `minConfidence` | 0.4 | YOLO |
| `predictTime` | 0.10 s | Kompensasi latensi |
| `lostTimeout` | 0.30 s | Lewat ini collider proxy dimatikan |
| `proxyRadiusMultiplier` | 1.3 | Collider sedikit lebih besar supaya hit terasa adil |
| `inferenceEveryNFrames` | 1–2 | Naikkan jika fps turun |

### 5.4 Catatan

- Gunakan pose kamera saat frame diambil, bukan pose sekarang.
- Environment raycast (Depth API) sering kena dinding di belakang bola yang melayang. Jarak dari ukuran bola lebih andal. Raycast hanya untuk koreksi bola di lantai.
- Butuh pencahayaan cukup supaya motion blur rendah.

---

## 6. Enemy dan spawning

### 6.1 Aturan spawn

| Parameter | Default |
|---|---|
| `maxActiveEnemies` | 5 |
| `spawnInterval` | 1.5 s |
| `surfaceWeights` | Wall 60%, Floor 40% |
| `minDistanceToEdge` | 0.15 m |
| `minDistanceBetweenEnemies` | 0.4 m |
| `minDistanceFromPlayer` | 0.8 m |
| `enemyLifetime` | 6 s (hilang sendiri jika tidak kena, 0 = tanpa batas) |

### 6.2 Posisi dan orientasi

- Ambil room: `MRUK.Instance.GetCurrentRoom()`.
- **Wall:** `room.GenerateRandomPositionOnSurface(MRUK.SurfaceType.VERTICAL, minEdge, new LabelFilter(MRUKAnchor.SceneLabels.WALL_FACE), out pos, out normal)`
- **Floor:** sama, dengan `MRUK.SurfaceType.FACING_UP` dan label `FLOOR`.
- Rotasi: `Quaternion.LookRotation(normal)` untuk enemy di dinding (menghadap ke ruangan), atau up = normal untuk enemy di lantai.
- Geser sedikit keluar dari permukaan (`pos + normal * 0.02f`) supaya tidak z-fighting.
- Cek nama dan signature API ini dengan versi MRUK yang terpasang. Alternatifnya, pakai komponen `FindSpawnPositions` dari MRUK.

### 6.3 Prefab enemy

- Collider (Sphere/Box) dengan ukuran ~0.25–0.35 m
- Rigidbody **kinematic** (enemy diam menempel di permukaan)
- `Enemy.cs`, efek hit (particle + audio), animasi muncul (scale 0 → 1)

---

## 7. Hit dan scoring

- `Enemy.OnTriggerEnter` / `OnCollisionEnter`: jika `other.CompareTag("Ball")` dan state = Playing → hit.
- Saat hit: `GameManager.AddScore(enemy.points)` → efek → kembali ke pool → spawner mengisi slot kosong.
- Debounce per enemy (sekali hit saja, lalu nonaktifkan collider).

| Enemy | Poin | Catatan |
|---|---|---|
| Normal (wall) | +10 | |
| Normal (floor) | +10 | |
| Bonus (opsional) | +30 | Lebih kecil, lifetime pendek |

---

## 8. UI

- **World Space Canvas** ~1.2 m di depan user saat Menu/GameOver, follow lembut (lazy follow) atau ditempel di posisi tetap.
- HUD saat Playing: panel kecil di atas pandangan (lazy follow) supaya tidak menutupi target.
- Interaksi tombol: Meta Interaction SDK, pakai **ray (controller/hand)** dan **poke (hand)**, karena tangan pemain mungkin sedang memegang bola.

| Panel | Elemen |
|---|---|
| MenuPanel | Judul, `BtnPlay`, skor terakhir |
| HUDPanel | `TxtTimer` (format `00:60` → `00:00`, merah saat ≤ 10 dtk), `TxtScore` |
| GameOverPanel | `TxtFinalScore`, `BtnPlayAgain` |

---

## 9. Kerangka kode

### GameManager.cs

```csharp
using System;
using UnityEngine;

public enum GameState { Menu, Countdown, Playing, GameOver }

public class GameManager : MonoBehaviour
{
    public static GameManager Instance { get; private set; }

    [SerializeField] float gameDuration = 60f;
    [SerializeField] float countdown = 3f;

    public GameState State { get; private set; } = GameState.Menu;
    public int Score { get; private set; }
    public float TimeLeft { get; private set; }

    public event Action<GameState> OnStateChanged;
    public event Action<int> OnScoreChanged;
    public event Action<float> OnTimeChanged;

    float countdownLeft;

    void Awake() => Instance = this;

    public void StartGame()   // dipanggil BtnPlay / BtnPlayAgain
    {
        if (State == GameState.Countdown || State == GameState.Playing) return;
        Score = 0; OnScoreChanged?.Invoke(Score);
        TimeLeft = gameDuration; OnTimeChanged?.Invoke(TimeLeft);
        countdownLeft = countdown;
        SetState(GameState.Countdown);
    }

    public void AddScore(int pts)
    {
        if (State != GameState.Playing) return;
        Score += pts; OnScoreChanged?.Invoke(Score);
    }

    void Update()
    {
        if (State == GameState.Countdown)
        {
            countdownLeft -= Time.deltaTime;
            if (countdownLeft <= 0f) SetState(GameState.Playing);
        }
        else if (State == GameState.Playing)
        {
            TimeLeft = Mathf.Max(0f, TimeLeft - Time.deltaTime);
            OnTimeChanged?.Invoke(TimeLeft);
            if (TimeLeft <= 0f) SetState(GameState.GameOver);
        }
    }

    void SetState(GameState s) { State = s; OnStateChanged?.Invoke(s); }
}
```

### Enemy.cs

```csharp
using System;
using UnityEngine;

public class Enemy : MonoBehaviour
{
    public int points = 10;
    public float lifetime = 6f;
    public Action<Enemy> onDespawn;   // diisi EnemySpawner

    Collider col; float age; bool hit;

    void Awake() => col = GetComponent<Collider>();

    public void Spawn(Vector3 pos, Quaternion rot)
    {
        transform.SetPositionAndRotation(pos, rot);
        age = 0f; hit = false; col.enabled = true;
        gameObject.SetActive(true);
    }

    void Update()
    {
        age += Time.deltaTime;
        if (lifetime > 0f && age >= lifetime) Despawn();
    }

    void OnTriggerEnter(Collider other)
    {
        if (hit || !other.CompareTag("Ball")) return;
        hit = true; col.enabled = false;
        GameManager.Instance.AddScore(points);
        // TODO: particle + audio
        Despawn();
    }

    public void Despawn() { gameObject.SetActive(false); onDespawn?.Invoke(this); }
}
```

### EnemySpawner.cs

```csharp
using System.Collections.Generic;
using Meta.XR.MRUtilityKit;
using UnityEngine;

public class EnemySpawner : MonoBehaviour
{
    [SerializeField] Enemy prefab;
    [SerializeField] int poolSize = 10, maxActive = 5;
    [SerializeField] float spawnInterval = 1.5f, wallChance = 0.6f;
    [SerializeField] float minEdge = 0.15f, minBetween = 0.4f, minFromPlayer = 0.8f;

    readonly Queue<Enemy> pool = new();
    readonly List<Enemy> active = new();
    float timer;
    Transform head;

    void Start()
    {
        head = Camera.main.transform;
        for (int i = 0; i < poolSize; i++)
        {
            var e = Instantiate(prefab, transform);
            e.gameObject.SetActive(false);
            e.onDespawn = Return;
            pool.Enqueue(e);
        }
        GameManager.Instance.OnStateChanged += s => { if (s == GameState.GameOver) ClearAll(); };
    }

    void Update()
    {
        if (GameManager.Instance.State != GameState.Playing) return;
        timer -= Time.deltaTime;
        if (timer <= 0f && active.Count < maxActive && pool.Count > 0)
        {
            timer = spawnInterval;
            TrySpawn();
        }
    }

    void TrySpawn()
    {
        var room = MRUK.Instance?.GetCurrentRoom();
        if (room == null) return;

        bool wall = Random.value < wallChance;
        var type  = wall ? MRUK.SurfaceType.VERTICAL : MRUK.SurfaceType.FACING_UP;
        var label = new LabelFilter(wall ? MRUKAnchor.SceneLabels.WALL_FACE : MRUKAnchor.SceneLabels.FLOOR);

        for (int attempt = 0; attempt < 10; attempt++)
        {
            if (!room.GenerateRandomPositionOnSurface(type, minEdge, label, out var pos, out var normal)) continue;
            if (!IsValid(pos)) continue;

            var rot = wall ? Quaternion.LookRotation(normal)
                           : Quaternion.LookRotation(Vector3.ProjectOnPlane(head.position - pos, normal), normal);
            var e = pool.Dequeue();
            e.Spawn(pos + normal * 0.02f, rot);
            active.Add(e);
            return;
        }
    }

    bool IsValid(Vector3 p)
    {
        var flatHead = new Vector3(head.position.x, p.y, head.position.z);
        if (Vector3.Distance(p, flatHead) < minFromPlayer) return false;
        foreach (var a in active) if (Vector3.Distance(p, a.transform.position) < minBetween) return false;
        return true;
    }

    void Return(Enemy e) { active.Remove(e); pool.Enqueue(e); }

    void ClearAll() { foreach (var e in active.ToArray()) e.Despawn(); }
}
```

### GameUI.cs

```csharp
using TMPro;
using UnityEngine;

public class GameUI : MonoBehaviour
{
    [SerializeField] GameObject menuPanel, hudPanel, gameOverPanel;
    [SerializeField] TMP_Text txtTimer, txtScore, txtFinalScore, txtLastScore;

    void Start()
    {
        var gm = GameManager.Instance;
        gm.OnStateChanged += Show;
        gm.OnScoreChanged += s => txtScore.text = $"Score: {s}";
        gm.OnTimeChanged  += t =>
        {
            int sec = Mathf.CeilToInt(t);
            txtTimer.text  = $"00:{sec:00}";
            txtTimer.color = sec <= 10 ? Color.red : Color.white;
        };
        Show(gm.State);
    }

    void Show(GameState s)
    {
        menuPanel.SetActive(s == GameState.Menu);
        hudPanel.SetActive(s == GameState.Countdown || s == GameState.Playing);
        gameOverPanel.SetActive(s == GameState.GameOver);
        if (s == GameState.GameOver)
        {
            txtFinalScore.text = $"Score: {GameManager.Instance.Score}";
            txtLastScore.text  = $"Last score: {GameManager.Instance.Score}";
        }
    }

    // Hubungkan ke OnClick BtnPlay dan BtnPlayAgain
    public void OnPlayClicked() => GameManager.Instance.StartGame();
}
```

`BallTracker.cs` / `BallProxy.cs`: lihat pipeline di bagian 5. Kerangka `BallProxy` sudah dibahas sebelumnya (kinematic `MovePosition`, velocity dari sampel terakhir, `predictTime`, `lostTimeout`).

---

## 10. Milestone

| # | Milestone | Isi | Selesai jika |
|---|---|---|---|
| M0 | Setup | Clone repo, buka di 6000.3.22f1, update MRUK/Meta SDK, build sample ke Quest | CameraViewer, CameraToWorld, MultiObjectDetection jalan di device |
| M1 | Ball tracking | `BallDetector` + `BallTracker` + `BallProxy`, debug sphere mengikuti bola | Sphere menempel di bola saat dipegang dan dilempar pelan |
| M2 | Game loop | `GameManager` + `GameUI`, tombol Play, timer 60 dtk, skor | Bisa main tanpa enemy, timer jalan, game over tampil |
| M3 | Spawner | `EnemySpawner` + `Enemy` dengan pooling di WALL/FLOOR | Enemy muncul di dinding/lantai, tidak tumpang tindih |
| M4 | Hit | Integrasi BallProxy ↔ Enemy, skor bertambah | Melempar bola ke enemy menambah poin |
| M5 | Polish | Efek hit, audio, countdown, animasi spawn, tuning parameter | Playtest 5 orang tanpa bug besar |
| M6 | (Opsional) Color tracking | Ganti YOLO dengan HSV compute shader | Tracking ≈ 30 Hz |

---

## 11. Checklist test di device

- [ ] Permission kamera dan scene muncul dan bisa disetujui
- [ ] Room MRUK ter-load (dinding dan lantai terdeteksi)
- [ ] Tombol Play bisa diklik dengan ray controller dan poke tangan
- [ ] Timer mulai dari 60 dan berhenti di 0
- [ ] Skor bertambah tepat sekali per hit
- [ ] Enemy tidak muncul di dalam furnitur atau terlalu dekat dengan pemain
- [ ] Game Over membersihkan semua enemy
- [ ] Play Again mereset skor dan timer
- [ ] FPS stabil (target 72 Hz) saat tracking + spawner aktif

---

## 12. Risiko

| Risiko | Mitigasi |
|---|---|
| Bola cepat tidak terdeteksi (blur, fps rendah) | Bola warna neon + color tracking, ruangan terang, prediksi velocity, collider proxy lebih besar |
| Jarak bola tidak akurat | Kalibrasi `ballDiameter`, gunakan intrinsics kamera yang benar, smoothing |
| Inference berat, fps turun | Model YOLO lebih kecil, inference tiap N frame, resolusi input lebih rendah |
| API berubah setelah upgrade ke Unity 6.3 / Inference Engine baru | Kunci versi package, upgrade bertahap |
| Scene room belum di-setup user | Tampilkan prompt Space Setup jika room kosong |
