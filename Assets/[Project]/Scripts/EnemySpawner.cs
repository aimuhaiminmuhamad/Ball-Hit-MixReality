using System;
using System.Collections.Generic;
using Meta.XR;
using Meta.XR.MRUtilityKit;
using UnityEngine;

namespace BallHit
{
    /// <summary>Spawns pooled enemies on walls and floor of the scanned room (MRUK).</summary>
    public class EnemySpawner : MonoBehaviour
    {
        public enum SurfaceKind { Wall, Floor }

        [Serializable]
        public class EnemyEntry
        {
            public Enemy Prefab;
            [Min(0)] public float Weight = 1f;
            public int PoolSize = 6;
        }

        [SerializeField] private EnemyEntry[] m_enemies;

        [Header("Spawn rate (ramps from start to end over the round)")]
        [SerializeField] private float m_spawnIntervalStart = 1.6f;
        [SerializeField] private float m_spawnIntervalEnd = 0.8f;
        [SerializeField] private int m_maxActiveStart = 4;
        [SerializeField] private int m_maxActiveEnd = 7;

        [Header("Placement")]
        [Tooltip("0 = floor only, 1 = walls only.")]
        [SerializeField, Range(0, 1)] private float m_wallChance = 0f;
        [SerializeField] private float m_minDistanceToEdge = 0.2f;
        [SerializeField] private float m_minDistanceBetween = 0.5f;
        [SerializeField] private float m_minDistanceFromPlayer = 1.0f;
        [SerializeField] private float m_maxDistanceFromPlayer = 4.5f;
        [Tooltip("Height range above the floor for wall enemies (m).")]
        [SerializeField] private Vector2 m_wallHeightRange = new Vector2(0.5f, 1.9f);
        [Tooltip("How far wall enemies stand out from the wall (m).")]
        [SerializeField] private float m_wallOffset = 0.12f;
        [SerializeField] private int m_attemptsPerSpawn = 15;
        [Tooltip("Floor enemies stay at least this far (m) inside the scanned floor outline.")]
        [SerializeField] private float m_floorMargin = 0.4f;
        [Tooltip("Reject spots where the real world blocks the view this much (m) before the spot (behind a wall or furniture).")]
        [SerializeField] private float m_occlusionTolerance = 0.35f;

        public int ActiveCount => m_active.Count;

        private readonly Dictionary<Enemy, Queue<Enemy>> m_pools = new();
        private readonly Dictionary<Enemy, Enemy> m_prefabOf = new();
        private readonly List<Enemy> m_active = new();
        private bool m_spawning;
        private float m_timer;
        private float m_elapsed;
        private Transform m_head;
        private EnvironmentRaycastManager m_depth;
        private readonly Dictionary<string, int> m_rejects = new();
        private float m_nextRejectLog;

        private void Start()
        {
            m_depth = FindFirstObjectByType<EnvironmentRaycastManager>();
            foreach (var entry in m_enemies)
            {
                if (entry.Prefab == null) continue;
                var q = new Queue<Enemy>();
                for (int i = 0; i < entry.PoolSize; i++)
                {
                    var e = Instantiate(entry.Prefab, transform);
                    e.gameObject.SetActive(false);
                    e.OnFinished += HandleFinished;
                    m_prefabOf[e] = entry.Prefab;
                    q.Enqueue(e);
                }
                m_pools[entry.Prefab] = q;
            }
        }

        public void BeginSpawning()
        {
            m_spawning = true;
            m_elapsed = 0f;
            m_timer = 0.3f;
        }

        public void StopAndClear()
        {
            m_spawning = false;
            foreach (var e in m_active.ToArray()) e.ForceDespawn();
            m_active.Clear();
        }

        private void Update()
        {
            if (!m_spawning) return;
            if (m_head == null && Camera.main != null) m_head = Camera.main.transform;

            RemoveOutsideEnemies();

            m_elapsed += Time.deltaTime;
            float progress = GameManager.Instance != null && GameManager.Instance.GameDuration > 0f
                ? Mathf.Clamp01(m_elapsed / GameManager.Instance.GameDuration) : 0f;
            float interval = Mathf.Lerp(m_spawnIntervalStart, m_spawnIntervalEnd, progress);
            int maxActive = Mathf.RoundToInt(Mathf.Lerp(m_maxActiveStart, m_maxActiveEnd, progress));

            m_timer -= Time.deltaTime;
            if (m_timer > 0f || m_active.Count >= maxActive) return;
            m_timer = interval;
            TrySpawn();
        }

        private void TrySpawn()
        {
            var prefab = PickPrefab();
            if (prefab == null || !m_pools.TryGetValue(prefab, out var pool) || pool.Count == 0) return;

            bool wall = UnityEngine.Random.value < m_wallChance;
            if (!FindSpot(wall, out var pos, out var rot))
            {
                m_timer = 0.2f; // retry soon
                if (m_wallChance <= 0f || m_wallChance >= 1f) return; // only one surface type allowed
                wall = !wall; // try the other surface type
                if (!FindSpot(wall, out pos, out rot)) return;
            }

            var enemy = pool.Dequeue();
            enemy.Surface = wall ? SurfaceKind.Wall : SurfaceKind.Floor;
            enemy.Spawn(pos, rot);
            m_active.Add(enemy);

            var room = MRUK.Instance.GetCurrentRoom();
            Debug.Log($"[EnemySpawner] Spawned {enemy.name} at {pos:F2}, {FloorEdgeDistance(room, pos):F2} m inside floor edge, " +
                      $"head {m_head.position:F2}, rooms {MRUK.Instance.Rooms.Count}, world lock {MRUK.Instance.IsWorldLockActive}");
        }

        /// <summary>Distance (m) from the nearest edge of the scanned floor; negative when outside every floor.</summary>
        private static float FloorEdgeDistance(MRUKRoom room, Vector3 world)
        {
            float best = float.NegativeInfinity;
            if (room == null) return best;
            foreach (var floor in room.FloorAnchors)
            {
                var poly = floor.PlaneBoundary2D;
                if (poly == null || poly.Count < 3) continue;
                Vector2 p = floor.transform.InverseTransformPoint(world);
                float edge = float.PositiveInfinity;
                for (int i = 0; i < poly.Count; i++)
                {
                    Vector2 a = poly[i], ab = poly[(i + 1) % poly.Count] - a;
                    float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(ab.sqrMagnitude, 1e-6f));
                    edge = Mathf.Min(edge, Vector2.Distance(p, a + ab * t));
                }
                best = Mathf.Max(best, floor.IsPositionInBoundary(p) ? edge : -edge);
            }
            return best;
        }

        /// <summary>True if the depth sensor sees something real well in front of the spot. Unknown (out of view) counts as clear.</summary>
        private bool IsBehindRealObject(Vector3 spot)
        {
            if (m_depth == null || !m_depth.isActiveAndEnabled || !EnvironmentRaycastManager.IsSupported) return false;
            var target = spot + Vector3.up * 0.25f;
            var toTarget = target - m_head.position;
            float distance = toTarget.magnitude;
            return m_depth.Raycast(new Ray(m_head.position, toTarget / distance), out var hit, distance) &&
                   Vector3.Distance(m_head.position, hit.point) < distance - m_occlusionTolerance;
        }

        /// <summary>Room data and head pose disagree while the headset is off, lost, or relocalizing: don't spawn then.</summary>
        private bool IsTrackingReliable(MRUKRoom room)
        {
            if (OVRManager.instance != null && !OVRManager.instance.isUserPresent) return Reject("headset off");
            if (!OVRPlugin.GetNodePositionTracked(OVRPlugin.Node.EyeCenter)) return Reject("tracking lost");
            return room.IsPositionInRoom(m_head.position, false) || Reject("player outside room");
        }

        private void RemoveOutsideEnemies()
        {
            var room = MRUK.Instance != null ? MRUK.Instance.GetCurrentRoom() : null;
            if (room == null) return;
            for (int i = m_active.Count - 1; i >= 0; i--)
            {
                var e = m_active[i];
                if (e.Surface != SurfaceKind.Floor || FloorEdgeDistance(room, e.transform.position) >= 0f) continue;
                Debug.Log($"[EnemySpawner] Removed {e.name}: now outside the floor at {e.transform.position:F2}");
                e.ForceDespawn();
            }
        }

        private bool Reject(string reason)
        {
            m_rejects.TryGetValue(reason, out int n);
            m_rejects[reason] = n + 1;
            if (Time.time >= m_nextRejectLog)
            {
                m_nextRejectLog = Time.time + 5f;
                Debug.Log("[EnemySpawner] Rejected spots: " + string.Join(", ", m_rejects));
            }
            return false;
        }

        private bool FindSpot(bool wall, out Vector3 position, out Quaternion rotation)
        {
            position = default; rotation = Quaternion.identity;
            if (m_head == null) return false;

            var room = MRUK.Instance != null ? MRUK.Instance.GetCurrentRoom() : null;
            if (room == null) return false; // only spawn inside the scanned room

            if (!IsTrackingReliable(room)) return false;

            float floorY = room.FloorAnchors.Count > 0 ? room.FloorAnchors[0].transform.position.y : m_head.position.y - 1.6f;
            var surface = wall ? MRUK.SurfaceType.VERTICAL : MRUK.SurfaceType.FACING_UP;
            var filter = new LabelFilter(wall ? MRUKAnchor.SceneLabels.WALL_FACE : MRUKAnchor.SceneLabels.FLOOR);

            for (int i = 0; i < m_attemptsPerSpawn; i++)
            {
                if (!room.GenerateRandomPositionOnSurface(surface, m_minDistanceToEdge, filter, out var p, out var n)) continue;

                if (wall)
                {
                    float h = p.y - floorY;
                    if (h < m_wallHeightRange.x || h > m_wallHeightRange.y) continue;
                    p += n * m_wallOffset;
                }
                else if (room.IsPositionInSceneVolume(p + Vector3.up * 0.15f, 0.15f))
                {
                    continue; // inside furniture
                }

                if (!wall && FloorEdgeDistance(room, p) < m_floorMargin) { Reject("floor edge"); continue; }
                if (wall && !room.IsPositionInRoom(p)) { Reject("outside room"); continue; }
                if (IsBehindRealObject(p)) { Reject("behind real object"); continue; }
                if (!IsValid(p)) continue;

                position = p;
                rotation = wall
                    ? Quaternion.LookRotation(Vector3.ProjectOnPlane(n, Vector3.up).normalized, Vector3.up)
                    : FaceHead(p, Vector3.up);
                return true;
            }
            return false;
        }

        private bool IsValid(Vector3 p)
        {
            var flat = new Vector3(m_head.position.x, p.y, m_head.position.z);
            float d = Vector3.Distance(p, flat);
            if (d < m_minDistanceFromPlayer || d > m_maxDistanceFromPlayer) return false;
            foreach (var a in m_active)
            {
                if (Vector3.Distance(p, a.transform.position) < m_minDistanceBetween) return false;
            }
            return true;
        }

        private Quaternion FaceHead(Vector3 p, Vector3 up)
        {
            var toHead = Vector3.ProjectOnPlane(m_head.position - p, up);
            return toHead.sqrMagnitude < 1e-4f ? Quaternion.identity : Quaternion.LookRotation(toHead.normalized, up);
        }

        private Enemy PickPrefab()
        {
            float total = 0f;
            foreach (var e in m_enemies) if (e.Prefab != null && m_pools.TryGetValue(e.Prefab, out var q) && q.Count > 0) total += e.Weight;
            if (total <= 0f) return null;
            float r = UnityEngine.Random.value * total;
            foreach (var e in m_enemies)
            {
                if (e.Prefab == null || !m_pools.TryGetValue(e.Prefab, out var q) || q.Count == 0) continue;
                r -= e.Weight;
                if (r <= 0f) return e.Prefab;
            }
            return null;
        }

        private void HandleFinished(Enemy e)
        {
            m_active.Remove(e);
            if (m_prefabOf.TryGetValue(e, out var prefab)) m_pools[prefab].Enqueue(e);
        }
    }
}
