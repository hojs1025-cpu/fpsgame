using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.VFX;

namespace FPSGame
{
    /// <summary>
    /// Menu battlefield. Robots move, fire a burst, then pause the way round enemies do.
    /// Self-destruct robots and drones rush the squad on a per-minute cadence; dead squad members respawn immediately.
    /// </summary>
    public class MenuBattle : MonoBehaviour
    {
        const string IdleState = "idle_guard_hg";
        const string RunState = "run_gunMiddle_hg";
        const string ShootState = "shoot_single_hg";
        static readonly Vector3 MuzzleLocal = new Vector3(-42.60f, -37.32f, -0.49f);
        const float RobotScale = 0.78f;
        const float MoveSpeed = 2.4f;
        const float KamikazeSpeed = 5.5f;
        const float DroneSpeed = 7f;
        const float AttackWaveSeconds = 60f;
        const int MaxSdAlive = 2;
        const int MaxDroneAlive = 2;

        static readonly string[] DefaultFirePrefabPaths =
        {
            "Assets/UNI VFX/Realistic Explosions, Fire & Smoke/Prefabs/UNI_Small_Fire.prefab",
            "Assets/UNI VFX/Realistic Explosions, Fire & Smoke/Prefabs/UNI_Ground_Fire.prefab",
            "Assets/UNI VFX/Realistic Explosions, Fire & Smoke/Prefabs/UNI_Bonfire.prefab",
            "Assets/UNI VFX/Realistic Explosions, Fire & Smoke/Prefabs/UNI_Thick_Smoke.prefab",
            "Assets/UNI VFX/Realistic Explosions, Fire & Smoke/Prefabs/UNI_Small_Smoke.prefab",
            "Assets/UNI VFX/Realistic Explosions, Fire & Smoke/Prefabs/UNI_Long_Smoke.prefab",
            "Assets/UNI VFX/Realistic Explosions, Fire & Smoke/Prefabs/UNI_Steam_Evaporation.prefab",
        };

        [SerializeField] private GameObject[] _robots;
        [SerializeField] private GameObject _shotPrefab;
        [SerializeField] private GameObject _projectilePrefab;
        [SerializeField] private GameObject _floorPrefab;
        [SerializeField] private GameObject _ceilingPrefab;
        [SerializeField] private GameObject _crateShortPrefab;
        [SerializeField] private GameObject _crateLongPrefab;
        [SerializeField] private GameObject _barrelPrefab;
        [SerializeField] private GameObject _palletPrefab;
        [SerializeField] private GameObject _pillarPrefab;
        [SerializeField] private GameObject _wallPrefab;
        [Tooltip("DemoURP fire/smoke prefabs (same catalog as Round Tools). Auto-filled in Editor if empty.")]
        [SerializeField] private GameObject[] _firePrefabs;
        [SerializeField] private int _fireCount = 7;
        [SerializeField] private EnemyAI _selfDestructPrefab;
        [SerializeField] private EnemyAI _dronePrefab;

        Fighter[] m_Fighters;
        readonly List<Kamikaze> m_Kamikazes = new List<Kamikaze>(8);
        Bounds m_Field;
        float m_Ceiling = 6f;
        Transform m_Root;
        Vector3 m_UserEye;
        Vector3 m_Threat;
        Vector3 m_CamPos;
        Vector3 m_CamVelocity;
        Vector3 m_LookPos;
        Vector3 m_LookVelocity;
        float m_NextAttackWave;
        float[] m_LaneFractions;
        float[] m_RespawnAt;

        struct Fighter
        {
            public Transform Body;
            public Animator Animator;
            public Transform Muzzle;
            public GameObject MuzzleFx;
            public GameObject ProjectileFx;
            public Vector3 Home;
            public Vector3 Destination;
            public int Phase;
            public float PhaseUntil;
            public int ShotsLeft;
            public float NextShot;
            public string State;
            public bool Alive;
        }

        struct Kamikaze
        {
            public Transform Body;
            public EnemyAI Source;
            public bool Flying;
            public int TargetSlot;
            public float ExplodeDistance;
            public float ExplodeRadius;
            public int Phase; // ground: unused; drone: 0 takeoff, 1 cruise, 2 dive
            public Vector3 Waypoint;
            public bool Spent;
        }

        void Start()
        {
            m_Root = new GameObject("BattleField").transform;
            m_Field = BuildWarehouse();
            SpawnBattlefieldFires();
            EnsureAttackerPrefabs();
            SpawnSquad();
            FrameCamera();
            m_NextAttackWave = Time.unscaledTime + 2.5f;
        }

        Bounds BuildWarehouse()
        {
            var probe = SpawnPiece(_floorPrefab, Vector3.zero, Quaternion.identity);
            var floorRenderer = probe != null ? probe.GetComponentInChildren<Renderer>() : null;
            float tileX = 6f;
            float tileZ = 6f;
            if (floorRenderer != null)
            {
                tileX = Mathf.Max(2f, floorRenderer.bounds.size.x);
                tileZ = Mathf.Max(2f, floorRenderer.bounds.size.z);
            }
            int tilesX = tileX > 12f ? 3 : 5;
            int tilesZ = tileZ > 12f ? 4 : 6;
            var origin = new Vector3(-(tilesX - 1) * tileX * 0.5f, 0f, -(tilesZ - 1) * tileZ * 0.5f);
            if (probe != null) probe.transform.position = origin;

            var bounds = new Bounds(origin, Vector3.one);
            for (int z = 0; z < tilesZ; z++)
            {
                for (int x = 0; x < tilesX; x++)
                {
                    if (x == 0 && z == 0 && probe != null) continue;
                    var tile = SpawnPiece(_floorPrefab, origin + new Vector3(x * tileX, 0f, z * tileZ), Quaternion.identity);
                    Encapsulate(ref bounds, tile);
                }
            }
            Encapsulate(ref bounds, probe);

            float ceilingY = 5.5f;
            if (_pillarPrefab != null)
            {
                var pillar = SpawnPiece(_pillarPrefab, bounds.min, Quaternion.identity);
                var pillarRenderer = pillar != null ? pillar.GetComponentInChildren<Renderer>() : null;
                if (pillarRenderer != null) ceilingY = Mathf.Max(4f, pillarRenderer.bounds.size.y);
                if (pillar != null) Destroy(pillar);
                Vector3[] posts =
                {
                    new Vector3(bounds.min.x, 0f, bounds.min.z),
                    new Vector3(bounds.max.x, 0f, bounds.min.z),
                    new Vector3(bounds.min.x, 0f, bounds.max.z),
                    new Vector3(bounds.max.x, 0f, bounds.max.z),
                    new Vector3(bounds.center.x, 0f, bounds.min.z),
                    new Vector3(bounds.center.x, 0f, bounds.max.z)
                };
                foreach (var post in posts)
                {
                    var postPillar = SpawnPiece(_pillarPrefab, post, Quaternion.identity);
                    SnapToFloor(postPillar, bounds.max.y);
                }
            }

            if (_ceilingPrefab != null)
            {
                for (int z = 0; z < tilesZ; z++)
                {
                    for (int x = 0; x < tilesX; x++)
                        SpawnPiece(_ceilingPrefab, origin + new Vector3(x * tileX, ceilingY, z * tileZ), Quaternion.identity);
                }
            }

            PlaceCover(bounds);
            PlaceWalls(bounds);
            m_Ceiling = ceilingY;
            BuildShell(bounds, ceilingY);
            LightTheBay(bounds, ceilingY);

            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = new Color(0.07f, 0.08f, 0.09f);
            RenderSettings.fogDensity = tileX > 10f ? 0.004f : 0.01f;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.16f, 0.18f, 0.2f);
            return bounds;
        }

        void PlaceCover(Bounds bounds)
        {
            Vector3[] crates =
            {
                new Vector3(0.22f, 0.34f), new Vector3(0.18f, 0.5f), new Vector3(0.26f, 0.66f),
                new Vector3(0.78f, 0.32f), new Vector3(0.82f, 0.48f), new Vector3(0.74f, 0.64f),
                new Vector3(0.3f, 0.78f), new Vector3(0.7f, 0.8f), new Vector3(0.2f, 0.22f),
                new Vector3(0.8f, 0.24f)
            };
            float floor = bounds.max.y;
            for (int i = 0; i < crates.Length; i++)
            {
                var prefab = i % 2 == 0 ? _crateLongPrefab : _crateShortPrefab;
                if (prefab == null) prefab = _crateShortPrefab != null ? _crateShortPrefab : _crateLongPrefab;
                var point = PointOn(bounds, crates[i].x, crates[i].y, floor);
                var yaw = Quaternion.Euler(0f, 20f * i, 0f);
                var crate = SpawnPiece(prefab, point, yaw);
                SnapToFloor(crate, floor);

                if (i % 3 == 0 && _crateShortPrefab != null)
                {
                    var stacked = SpawnPiece(_crateShortPrefab, point + yaw * new Vector3(1.3f, 0f, 0.2f), yaw);
                    SnapToFloor(stacked, floor);
                }
                if (_barrelPrefab != null && i % 2 == 1)
                {
                    // Stand drums upright on the floor. The old 80° tip left them floating or buried.
                    var barrel = SpawnPiece(_barrelPrefab, point + yaw * new Vector3(-0.8f, 0f, 0.7f), Quaternion.Euler(0f, 30f * i, 0f));
                    SnapToFloor(barrel, floor);
                }
                if (_palletPrefab != null && i % 3 == 0)
                {
                    var pallet = SpawnPiece(_palletPrefab, point + yaw * new Vector3(0.2f, 0f, -1.1f), Quaternion.Euler(0f, 12f * i, 0f));
                    SnapToFloor(pallet, floor);
                }
            }
        }

        static void SnapToFloor(GameObject piece, float floorY)
        {
            if (piece == null) return;
            if (!TryWorldBounds(piece, out var bounds)) return;
            float delta = floorY - bounds.min.y;
            if (Mathf.Abs(delta) > 0.001f)
                piece.transform.position += Vector3.up * delta;
        }

        static bool TryWorldBounds(GameObject piece, out Bounds bounds)
        {
            bounds = default;
            var renderers = piece.GetComponentsInChildren<Renderer>();
            bool any = false;
            foreach (var renderer in renderers)
            {
                if (!renderer.enabled) continue;
                if (!any)
                {
                    bounds = renderer.bounds;
                    any = true;
                }
                else bounds.Encapsulate(renderer.bounds);
            }
            return any;
        }

        static Vector3 PointOn(Bounds bounds, float u, float v, float floor)
        {
            return new Vector3(
                Mathf.Lerp(bounds.min.x, bounds.max.x, u),
                floor,
                Mathf.Lerp(bounds.min.z, bounds.max.z, v));
        }

        void BuildShell(Bounds bounds, float ceilingY)
        {
            Material mat = null;
            var floorRenderer = _floorPrefab != null ? _floorPrefab.GetComponentInChildren<Renderer>() : null;
            if (floorRenderer != null && floorRenderer.sharedMaterial != null)
                mat = new Material(floorRenderer.sharedMaterial);
            if (mat == null)
            {
                var shader = Shader.Find("Universal Render Pipeline/Lit");
                if (shader == null) shader = Shader.Find("Standard");
                mat = new Material(shader);
                mat.color = new Color(0.18f, 0.2f, 0.22f);
            }

            float floor = bounds.max.y;
            float height = Mathf.Max(4.5f, ceilingY - floor);
            var center = new Vector3(bounds.center.x, floor, bounds.center.z);
            Shell(mat, "Shell Floor", center + Vector3.down * 0.2f, new Vector3(bounds.size.x + 6f, 0.4f, bounds.size.z + 6f));
            Shell(mat, "Shell Ceiling", new Vector3(center.x, floor + height, center.z), new Vector3(bounds.size.x + 6f, 0.35f, bounds.size.z + 6f));
            Shell(mat, "Shell Wall North", new Vector3(center.x, floor + height * 0.5f, bounds.max.z + 0.4f), new Vector3(bounds.size.x + 6f, height, 0.5f));
            Shell(mat, "Shell Wall South", new Vector3(center.x, floor + height * 0.5f, bounds.min.z - 0.4f), new Vector3(bounds.size.x + 6f, height, 0.5f));
            Shell(mat, "Shell Wall West", new Vector3(bounds.min.x - 0.4f, floor + height * 0.5f, center.z), new Vector3(0.5f, height, bounds.size.z + 6f));
            Shell(mat, "Shell Wall East", new Vector3(bounds.max.x + 0.4f, floor + height * 0.5f, center.z), new Vector3(0.5f, height, bounds.size.z + 6f));
        }

        void Shell(Material material, string name, Vector3 position, Vector3 scale)
        {
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = name;
            cube.transform.SetParent(m_Root, false);
            cube.transform.position = position;
            cube.transform.localScale = scale;
            // Keep colliders so menu bullets can register wall/floor impacts.
            var renderer = cube.GetComponent<Renderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        void PlaceWalls(Bounds bounds)
        {
            if (_wallPrefab == null) return;
            var probe = SpawnPiece(_wallPrefab, new Vector3(0f, -80f, 0f), Quaternion.identity);
            var renderer = probe != null ? probe.GetComponentInChildren<Renderer>() : null;
            if (renderer == null)
            {
                if (probe != null) Destroy(probe);
                return;
            }
            float span = Mathf.Max(renderer.bounds.size.x, renderer.bounds.size.z);
            Destroy(probe);
            float floor = bounds.max.y;
            TileWall(bounds.min.z + span, bounds.max.z - span, bounds.min.x + span * 0.35f, false, floor, span);
            TileWall(bounds.min.z + span, bounds.max.z - span, bounds.max.x - span * 0.35f, false, floor, span);
        }

        void TileWall(float from, float to, float edge, bool alongX, float floor, float span)
        {
            int count = Mathf.Max(1, Mathf.RoundToInt(Mathf.Abs(to - from) / Mathf.Max(0.5f, span)));
            float step = (to - from) / count;
            var rotation = Quaternion.Euler(0f, alongX ? 0f : 90f, 0f);
            for (int i = 0; i < count; i++)
            {
                float t = from + (i + 0.5f) * step;
                var point = alongX ? new Vector3(t, floor, edge) : new Vector3(edge, floor, t);
                var piece = SpawnPiece(_wallPrefab, point, rotation);
                var renderer = piece != null ? piece.GetComponentInChildren<Renderer>() : null;
                if (renderer != null && renderer.bounds.min.y < floor - 0.02f)
                    piece.transform.position += Vector3.up * (floor - renderer.bounds.min.y);
            }
        }

        void LightTheBay(Bounds bounds, float ceilingY)
        {
            var cam = Camera.main;
            if (cam != null)
            {
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.02f, 0.025f, 0.035f);
            }
            for (int i = 0; i < 4; i++)
            {
                float u = 0.25f + (i % 2) * 0.5f;
                float v = i < 2 ? 0.3f : 0.72f;
                var go = new GameObject("Bay Light");
                go.transform.SetParent(m_Root, false);
                go.transform.position = new Vector3(
                    Mathf.Lerp(bounds.min.x, bounds.max.x, u),
                    ceilingY - 0.4f,
                    Mathf.Lerp(bounds.min.z, bounds.max.z, v));
                var light = go.AddComponent<Light>();
                light.type = LightType.Point;
                light.color = new Color(0.72f, 0.82f, 0.92f);
                light.intensity = 9f;
                light.range = Mathf.Max(14f, bounds.size.magnitude * 0.7f);
                light.shadows = LightShadows.None;
            }
        }

        void EnsureAttackerPrefabs()
        {
            if (_selfDestructPrefab == null)
                _selfDestructPrefab = Resources.Load<EnemyAI>("Enemies/SelfDestruct_Ironclad");
            if (_dronePrefab == null)
                _dronePrefab = Resources.Load<EnemyAI>("Enemies/SelfDestruct_Drone");
        }

        void SpawnSquad()
        {
            if (_robots == null || _robots.Length == 0) return;
            float floor = m_Field.max.y;
            m_UserEye = new Vector3(m_Field.center.x, floor + 1.55f, m_Field.min.z + m_Field.size.z * 0.14f);
            m_Threat = new Vector3(m_Field.center.x, floor, Mathf.Lerp(m_Field.min.z, m_Field.max.z, 0.7f));
            m_LaneFractions = new[] { 0.28f, 0.4f, 0.52f, 0.64f, 0.36f, 0.72f, 0.58f };
            m_Fighters = new Fighter[m_LaneFractions.Length];
            m_RespawnAt = new float[m_LaneFractions.Length];
            for (int i = 0; i < m_LaneFractions.Length; i++)
            {
                m_RespawnAt[i] = -1f;
                SpawnFighter(i, Time.unscaledTime + i * 0.35f);
            }
        }

        Vector3 FighterSpawnPoint(int slot)
        {
            float floor = m_Field.max.y;
            float ring = 4.5f + (slot % 3) * 1.6f;
            float angle = slot * 0.9f;
            var spot = new Vector3(
                m_Threat.x + Mathf.Sin(angle) * ring,
                floor,
                m_Threat.z + Mathf.Cos(angle) * ring * 0.65f);
            spot.x = Mathf.Clamp(spot.x, m_Field.min.x + 1.6f, m_Field.max.x - 1.6f);
            spot.z = Mathf.Clamp(spot.z, m_UserEye.z + 9f, m_Field.max.z - 2f);
            return spot;
        }

        void SpawnFighter(int slot, float phaseDelay)
        {
            if (_robots == null || _robots.Length == 0) return;
            var prefab = _robots[slot % _robots.Length];
            if (prefab == null) return;

            float floor = m_Field.max.y;
            var spot = FighterSpawnPoint(slot);
            var holder = new GameObject("BattleSpawn");
            holder.SetActive(false);
            var body = Instantiate(prefab, holder.transform);
            body.SetActive(false);
            body.name = "BattleRobot " + (slot + 1);
            foreach (var ai in body.GetComponents<EnemyAI>()) ai.enabled = false;
            foreach (var agent in body.GetComponents<NavMeshAgent>()) agent.enabled = false;
            foreach (var bar in body.GetComponentsInChildren<WorldHealthBar>(true)) bar.enabled = false;
            foreach (var col in body.GetComponentsInChildren<Collider>(true)) col.enabled = false;
            body.transform.SetParent(m_Root, false);
            Destroy(holder);
            body.transform.position = spot;
            body.transform.localScale = Vector3.one * RobotScale;
            SnapToFloor(body, floor);
            spot = body.transform.position;
            var look = m_Threat - spot;
            look.y = 0f;
            body.transform.rotation = Quaternion.LookRotation(look.sqrMagnitude > 0.01f ? look.normalized : Vector3.forward, Vector3.up);
            body.SetActive(true);

            var animator = body.GetComponentInChildren<Animator>();
            if (animator != null)
            {
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                animator.Rebind();
                animator.Update(0f);
            }

            var enemyAi = body.GetComponent<EnemyAI>();
            m_Fighters[slot] = new Fighter
            {
                Body = body.transform,
                Animator = animator,
                Muzzle = FindMuzzle(body.transform),
                MuzzleFx = enemyAi != null && enemyAi.muzzleFlashPrefab != null ? enemyAi.muzzleFlashPrefab : _shotPrefab,
                ProjectileFx = enemyAi != null && enemyAi.projectileVisualPrefab != null ? enemyAi.projectileVisualPrefab : _projectilePrefab,
                Home = spot,
                Alive = true
            };
            if (animator != null)
                BeginPhase(ref m_Fighters[slot], slot % 3, phaseDelay);
        }

        void KillFighter(int slot)
        {
            if (m_Fighters == null || slot < 0 || slot >= m_Fighters.Length) return;
            var fighter = m_Fighters[slot];
            if (!fighter.Alive || fighter.Body == null) return;

            var origin = fighter.Body.position + Vector3.up * 1.2f;
            var enemyAi = fighter.Body.GetComponent<EnemyAI>();
            GameObject deathFx = null;
            if (enemyAi != null)
                deathFx = enemyAi.DeathEffectPrefab != null ? enemyAi.DeathEffectPrefab : enemyAi.ElectricDeathEffectPrefab;
            if (deathFx != null)
            {
                var fx = Instantiate(deathFx, origin, Quaternion.identity);
                PlayFx(fx);
                Destroy(fx, 2.5f);
            }

            // Brief death pose so the kill reads before the slot refills.
            if (fighter.Animator != null)
            {
                fighter.Animator.speed = 1f;
                fighter.Animator.CrossFadeInFixedTime("die_back_rest", 0.05f);
            }
            foreach (var col in fighter.Body.GetComponentsInChildren<Collider>(true))
                col.enabled = false;

            var corpse = fighter.Body.gameObject;
            m_Fighters[slot] = new Fighter { Alive = false };
            m_RespawnAt[slot] = Time.unscaledTime + 1.35f;
            Destroy(corpse, 1.2f);
        }

        void TickFighterRespawns(float now)
        {
            if (m_RespawnAt == null) return;
            for (int i = 0; i < m_RespawnAt.Length; i++)
            {
                if (m_RespawnAt[i] < 0f) continue;
                if (m_Fighters[i].Alive) { m_RespawnAt[i] = -1f; continue; }
                if (now < m_RespawnAt[i]) continue;
                m_RespawnAt[i] = -1f;
                SpawnFighter(i, now + 0.1f);
            }
        }

        void BeginPhase(ref Fighter fighter, int phase, float now)
        {
            fighter.Phase = phase;
            fighter.Animator.speed = 1f;
            if (phase == 0)
            {
                fighter.Destination = PickEngagePosition(fighter);
                fighter.PhaseUntil = now + Random.Range(4.5f, 7f);
                fighter.State = RunState;
                fighter.Animator.CrossFadeInFixedTime(RunState, 0.15f);
            }
            else if (phase == 1)
            {
                fighter.ShotsLeft = Random.Range(2, 5);
                fighter.NextShot = now + 0.35f;
                fighter.PhaseUntil = now + 3.5f;
                fighter.State = ShootState;
                fighter.Animator.CrossFadeInFixedTime(ShootState, 0.12f);
            }
            else
            {
                fighter.PhaseUntil = now + Random.Range(0.8f, 1.8f);
                fighter.State = IdleState;
                fighter.Animator.CrossFadeInFixedTime(IdleState, 0.18f);
            }
        }

        Vector3 PickEngagePosition(Fighter fighter)
        {
            var to = m_Threat - fighter.Body.position;
            to.y = 0f;
            float distance = to.magnitude;
            var forward = distance > 0.05f ? to / distance : fighter.Body.forward;
            var side = Vector3.Cross(Vector3.up, forward);
            const float near = 4.5f;
            const float far = 8.5f;
            float advance = distance > far ? Random.Range(3f, 6f)
                : distance < near ? -Random.Range(2f, 4f)
                : Random.Range(-1.5f, 2.5f);
            var point = fighter.Body.position + forward * advance + side * Random.Range(-5f, 5f);
            point.y = m_Field.max.y;
            point.x = Mathf.Clamp(point.x, m_Field.min.x + 1.6f, m_Field.max.x - 1.6f);
            point.z = Mathf.Clamp(point.z, m_UserEye.z + 9f, m_Field.max.z - 2f);
            return point;
        }

        void FrameCamera()
        {
            var cam = Camera.main;
            if (cam == null) return;
            cam.fieldOfView = 60f;
            cam.nearClipPlane = 0.08f;
            cam.rect = new Rect(0f, 0f, 1f, 1f);
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.05f, 0.06f, 0.07f);
            CameraPath(0f, out m_CamPos, out m_LookPos);
            cam.transform.position = m_CamPos;
            var forward = m_LookPos - m_CamPos;
            if (forward.sqrMagnitude > 0.01f)
                cam.transform.rotation = Quaternion.LookRotation(forward.normalized, Vector3.up);
        }

        void CameraPath(float time, out Vector3 position, out Vector3 look)
        {
            float floor = m_Field.max.y;
            float fightZ = m_Threat.z;
            float sway = Mathf.Sin(time * 0.23f);
            float slide = 0.5f + 0.5f * Mathf.Sin(time * 0.17f);
            // Close enough to read the squad, with a bit more room than the original tight shot.
            float camZ = Mathf.Lerp(fightZ - 12.5f, fightZ - 9.5f, slide);
            camZ = Mathf.Clamp(camZ, m_UserEye.z + 4.5f, fightZ - 6.5f);
            float focusX = m_Field.center.x + m_Field.size.x * 0.04f;
            position = new Vector3(
                focusX + sway * 2.6f,
                Mathf.Lerp(floor + 2.6f, Mathf.Min(floor + 3.6f, m_Ceiling - 1.1f), 0.5f + 0.5f * Mathf.Sin(time * 0.14f)),
                camZ);
            position.x = Mathf.Clamp(position.x, m_Field.min.x + 1.2f, m_Field.max.x - 1.2f);
            look = new Vector3(
                focusX + Mathf.Sin(time * 0.19f) * 1.7f,
                floor + 1.15f,
                fightZ);
        }

        void UpdateCamera()
        {
            var cam = Camera.main;
            if (cam == null) return;
            cam.fieldOfView = 60f;
            CameraPath(Time.unscaledTime, out var position, out var look);
            float dt = Time.unscaledDeltaTime;
            if (dt <= 0f) return;
            m_CamPos = Vector3.SmoothDamp(m_CamPos, position, ref m_CamVelocity, 0.45f, 12f, dt);
            m_LookPos = Vector3.SmoothDamp(m_LookPos, look, ref m_LookVelocity, 0.4f, 12f, dt);
            if (m_LookPos.z < m_CamPos.z + 4.5f) m_LookPos.z = m_CamPos.z + 4.5f;
            m_CamPos.z = Mathf.Max(m_CamPos.z, m_UserEye.z + 5f);
            cam.transform.position = m_CamPos;
            var forward = m_LookPos - m_CamPos;
            if (forward.sqrMagnitude > 0.01f)
                cam.transform.rotation = Quaternion.Slerp(cam.transform.rotation, Quaternion.LookRotation(forward.normalized, Vector3.up), 1f - Mathf.Exp(-7f * dt));
        }

        void Update()
        {
            if (m_Fighters == null) return;
            float now = Time.unscaledTime;
            float step = MoveSpeed * Time.unscaledDeltaTime;
            for (int i = 0; i < m_Fighters.Length; i++)
            {
                var fighter = m_Fighters[i];
                if (!fighter.Alive || fighter.Body == null || fighter.Animator == null) continue;
                var face = fighter.Phase == 0 ? fighter.Destination : m_Threat;
                var flat = face - fighter.Body.position;
                flat.y = 0f;
                if (flat.sqrMagnitude > 0.05f)
                    fighter.Body.rotation = Quaternion.Slerp(fighter.Body.rotation, Quaternion.LookRotation(flat.normalized, Vector3.up), 1f - Mathf.Exp(-6f * Time.unscaledDeltaTime));

                if (fighter.Phase == 0)
                {
                    var to = fighter.Destination - fighter.Body.position;
                    to.y = 0f;
                    if (to.magnitude <= 0.45f || now >= fighter.PhaseUntil)
                        BeginPhase(ref fighter, 1, now);
                    else
                    {
                        fighter.Body.position += to.normalized * step;
                        fighter.Animator.speed = 1f;
                        KeepClip(fighter, RunState);
                    }
                }
                else if (fighter.Phase == 1)
                {
                    KeepClip(fighter, ShootState);
                    var info = fighter.Animator.GetCurrentAnimatorStateInfo(0);
                    if (info.IsName(ShootState) && info.normalizedTime >= 0.96f)
                        fighter.Animator.speed = 0f;
                    if (fighter.ShotsLeft > 0 && now >= fighter.NextShot && info.normalizedTime >= 0.3f)
                    {
                        Fire(fighter);
                        fighter.ShotsLeft--;
                        fighter.NextShot = now + Random.Range(0.45f, 0.7f);
                        fighter.Animator.speed = 1f;
                        fighter.Animator.CrossFadeInFixedTime(ShootState, 0.05f);
                    }
                    if ((fighter.ShotsLeft <= 0 && now >= fighter.NextShot) || now >= fighter.PhaseUntil)
                        BeginPhase(ref fighter, 2, now);
                }
                else
                {
                    fighter.Animator.speed = 1f;
                    KeepClip(fighter, IdleState);
                    if (now >= fighter.PhaseUntil)
                        BeginPhase(ref fighter, 0, now);
                }

                var clamped = fighter.Body.position;
                clamped.x = Mathf.Clamp(clamped.x, m_Field.min.x + 1.4f, m_Field.max.x - 1.4f);
                clamped.z = Mathf.Clamp(clamped.z, m_UserEye.z + 9f, m_Field.max.z - 1.6f);
                clamped.y = m_Field.max.y;
                fighter.Body.position = clamped;
                BlockBadStates(fighter);
                m_Fighters[i] = fighter;
            }

            TickFighterRespawns(now);
            TickAttackWaves(now);
            UpdateKamikazes(now);
            UpdateCamera();
        }

        void TickAttackWaves(float now)
        {
            if (now < m_NextAttackWave) return;
            m_NextAttackWave = now + AttackWaveSeconds;
            int sdWant = Random.Range(1, 3);
            int droneWant = Random.Range(1, 3);
            for (int i = 0; i < sdWant; i++)
                TrySpawnKamikaze(flying: false);
            for (int i = 0; i < droneWant; i++)
                TrySpawnKamikaze(flying: true);
        }

        int CountKamikazes(bool flying)
        {
            int n = 0;
            for (int i = 0; i < m_Kamikazes.Count; i++)
            {
                var k = m_Kamikazes[i];
                if (!k.Spent && k.Body != null && k.Flying == flying) n++;
            }
            return n;
        }

        void TrySpawnKamikaze(bool flying)
        {
            int max = flying ? MaxDroneAlive : MaxSdAlive;
            if (CountKamikazes(flying) >= max) return;
            var prefab = flying ? _dronePrefab : _selfDestructPrefab;
            if (prefab == null) return;
            int target = PickAliveFighterSlot();
            if (target < 0) return;

            float floor = m_Field.max.y;
            var edge = Random.value < 0.5f
                ? new Vector3(Random.value < 0.5f ? m_Field.min.x + 1.2f : m_Field.max.x - 1.2f, floor, Random.Range(m_Field.min.z + 2f, m_Field.max.z - 1.5f))
                : new Vector3(Random.Range(m_Field.min.x + 1.5f, m_Field.max.x - 1.5f), floor, m_Field.max.z - 1.2f);

            var body = Instantiate(prefab.gameObject, edge, Quaternion.identity, m_Root);
            body.name = flying ? "MenuDrone" : "MenuSelfDestruct";
            foreach (var ai in body.GetComponents<EnemyAI>()) ai.enabled = false;
            foreach (var agent in body.GetComponents<NavMeshAgent>()) agent.enabled = false;
            foreach (var bar in body.GetComponentsInChildren<WorldHealthBar>(true)) bar.enabled = false;
            foreach (var col in body.GetComponentsInChildren<Collider>(true)) col.enabled = false;
            body.transform.localScale = Vector3.one * (flying ? 0.9f : RobotScale);
            if (!flying) SnapToFloor(body, floor);

            var source = body.GetComponent<EnemyAI>();
            // Menu uses a slightly generous contact/splash so hits always register on moving fighters.
            float explodeDist = Mathf.Max(2.4f, source != null ? source.explodeDistance : 1.75f);
            float explodeRadius = Mathf.Max(7f, source != null ? source.explodeRadius : 6f);

            var targetPos = m_Fighters[target].Body != null ? m_Fighters[target].Body.position : m_Threat;
            var look = targetPos - body.transform.position;
            look.y = 0f;
            if (look.sqrMagnitude > 0.01f)
                body.transform.rotation = Quaternion.LookRotation(look.normalized, Vector3.up);

            float cruiseY = floor + Mathf.Max(3.2f, source != null ? source.flyHeight : 3.5f);
            m_Kamikazes.Add(new Kamikaze
            {
                Body = body.transform,
                Source = source,
                Flying = flying,
                TargetSlot = target,
                ExplodeDistance = explodeDist,
                ExplodeRadius = explodeRadius,
                Phase = 0,
                Waypoint = new Vector3(targetPos.x, cruiseY, targetPos.z),
                Spent = false
            });
        }

        int PickAliveFighterSlot()
        {
            int alive = 0;
            for (int i = 0; i < m_Fighters.Length; i++)
                if (m_Fighters[i].Alive && m_Fighters[i].Body != null) alive++;
            if (alive <= 0) return -1;
            int pick = Random.Range(0, alive);
            for (int i = 0; i < m_Fighters.Length; i++)
            {
                if (!m_Fighters[i].Alive || m_Fighters[i].Body == null) continue;
                if (pick == 0) return i;
                pick--;
            }
            return -1;
        }

        void UpdateKamikazes(float now)
        {
            float dt = Time.unscaledDeltaTime;
            for (int i = m_Kamikazes.Count - 1; i >= 0; i--)
            {
                var k = m_Kamikazes[i];
                if (k.Spent || k.Body == null)
                {
                    m_Kamikazes.RemoveAt(i);
                    continue;
                }

                // Retarget if the current victim already respawned away / died.
                if (k.TargetSlot < 0 || k.TargetSlot >= m_Fighters.Length
                    || !m_Fighters[k.TargetSlot].Alive || m_Fighters[k.TargetSlot].Body == null)
                {
                    k.TargetSlot = PickAliveFighterSlot();
                    if (k.TargetSlot < 0)
                    {
                        m_Kamikazes[i] = k;
                        continue;
                    }
                }

                var target = m_Fighters[k.TargetSlot].Body.position;
                if (k.Flying)
                    UpdateDrone(ref k, target, dt);
                else
                    UpdateGroundKamikaze(ref k, target, dt);

                if (!k.Spent)
                    m_Kamikazes[i] = k;
                else
                    m_Kamikazes.RemoveAt(i);
            }
        }

        void UpdateGroundKamikaze(ref Kamikaze k, Vector3 target, float dt)
        {
            var pos = k.Body.position;
            var to = target - pos;
            to.y = 0f;
            float dist = to.magnitude;
            if (dist <= Mathf.Max(2.4f, k.ExplodeDistance))
            {
                DetonateKamikaze(ref k);
                return;
            }
            if (dist > 0.05f)
            {
                var dir = to / dist;
                k.Body.rotation = Quaternion.Slerp(k.Body.rotation, Quaternion.LookRotation(dir, Vector3.up), 1f - Mathf.Exp(-8f * dt));
                pos += dir * (KamikazeSpeed * dt);
            }
            // Match fighter foot height so contact checks stay flat.
            pos.y = target.y;
            k.Body.position = pos;
        }

        void UpdateDrone(ref Kamikaze k, Vector3 target, float dt)
        {
            float floor = m_Field.max.y;
            float cruiseY = Mathf.Max(k.Waypoint.y, floor + 3.2f);
            if (k.Phase == 0)
            {
                var up = new Vector3(k.Body.position.x, cruiseY, k.Body.position.z);
                k.Body.position = Vector3.MoveTowards(k.Body.position, up, DroneSpeed * 0.75f * dt);
                if (Vector3.Distance(k.Body.position, up) <= 0.2f)
                {
                    k.Phase = 1;
                    k.Waypoint = new Vector3(target.x, cruiseY, target.z);
                }
                return;
            }

            if (k.Phase == 1)
            {
                k.Waypoint = new Vector3(target.x, cruiseY, target.z);
                var flat = k.Waypoint - k.Body.position;
                if (flat.sqrMagnitude > 0.01f)
                    k.Body.rotation = Quaternion.Slerp(k.Body.rotation, Quaternion.LookRotation(flat.normalized, Vector3.up), 1f - Mathf.Exp(-7f * dt));
                k.Body.position = Vector3.MoveTowards(k.Body.position, k.Waypoint, DroneSpeed * dt);
                var xz = k.Body.position - k.Waypoint;
                xz.y = 0f;
                if (xz.magnitude <= 0.45f)
                    k.Phase = 2;
                return;
            }

            // Dive onto the robot's head.
            var head = target + Vector3.up * 1.5f;
            var dive = head - k.Body.position;
            if (dive.sqrMagnitude > 0.01f)
                k.Body.rotation = Quaternion.Slerp(k.Body.rotation, Quaternion.LookRotation(dive.normalized, Vector3.up), 1f - Mathf.Exp(-10f * dt));
            k.Body.position = Vector3.MoveTowards(k.Body.position, head, DroneSpeed * 1.6f * dt);
            if (Vector3.Distance(k.Body.position, head) <= Mathf.Max(2.4f, k.ExplodeDistance))
                DetonateKamikaze(ref k);
        }

        void DetonateKamikaze(ref Kamikaze k)
        {
            if (k.Spent || k.Body == null) return;
            k.Spent = true;
            bool flying = k.Flying;
            int primary = k.TargetSlot;
            var blastPos = k.Body.position;
            var origin = blastPos + Vector3.up * (flying ? 0.1f : 0.8f);
            var fxPrefab = ResolveKamikazeExplosion(k.Source, flying);
            if (fxPrefab != null)
            {
                var fx = Instantiate(fxPrefab, origin, Quaternion.identity);
                float scale = flying ? 4f : 1f;
                fx.transform.localScale = Vector3.one * scale;
                PlayFx(fx);
                Destroy(fx, flying ? 6f : 4f);
            }
            ShotAudio.PlayExplosion(origin, flying ? ExplosionKind.Drone : ExplosionKind.SelfDestruct, flying ? 1f : 0.9f);

            // Guaranteed kill on the locked target, plus splash on anyone nearby.
            KillFighter(primary);
            float radius = Mathf.Max(7f, k.ExplodeRadius);
            for (int i = 0; i < m_Fighters.Length; i++)
            {
                if (i == primary) continue;
                if (!m_Fighters[i].Alive || m_Fighters[i].Body == null) continue;
                if (Vector3.Distance(m_Fighters[i].Body.position, blastPos) <= radius)
                    KillFighter(i);
            }

            Destroy(k.Body.gameObject);
            // Keep pressure: replace the spent attacker right away (still capped).
            TrySpawnKamikaze(flying);
        }

        static GameObject ResolveKamikazeExplosion(EnemyAI source, bool flying)
        {
            if (source == null) return null;
            if (flying)
            {
                var field = typeof(EnemyAI).GetField("_flyingExplosionPrefabs",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                if (field != null)
                {
                    var arr = field.GetValue(source) as GameObject[];
                    if (arr != null)
                    {
                        int valid = 0;
                        for (int i = 0; i < arr.Length; i++)
                            if (arr[i] != null) valid++;
                        if (valid > 0)
                        {
                            int pick = Random.Range(0, valid);
                            for (int i = 0; i < arr.Length; i++)
                            {
                                if (arr[i] == null) continue;
                                if (pick == 0) return arr[i];
                                pick--;
                            }
                        }
                    }
                }
            }
            return source.DeathEffectPrefab != null ? source.DeathEffectPrefab : source.ElectricDeathEffectPrefab;
        }

        static void KeepClip(Fighter fighter, string state)
        {
            if (fighter.Animator.IsInTransition(0)) return;
            if (!fighter.Animator.GetCurrentAnimatorStateInfo(0).IsName(state))
                fighter.Animator.CrossFadeInFixedTime(state, 0.12f);
        }

        static void BlockBadStates(Fighter fighter)
        {
            if (fighter.Animator.speed == 0f && fighter.State == ShootState) return;
            var current = fighter.Animator.GetCurrentAnimatorStateInfo(0);
            var next = fighter.Animator.GetNextAnimatorStateInfo(0);
            bool transitioning = fighter.Animator.IsInTransition(0);
            if (current.IsName("jump_gunMiddle_hg") || current.IsName("die_back_rest") || current.IsName("die_front_rest")
                || (transitioning && (next.IsName("jump_gunMiddle_hg") || next.IsName("die_back_rest"))))
                fighter.Animator.Play(fighter.State, 0, 0f);
        }

        void Fire(Fighter fighter)
        {
            if (fighter.Muzzle == null) return;
            var aim = (m_Threat + Vector3.up * 1.2f) - fighter.Muzzle.position;
            if (aim.sqrMagnitude < 0.01f) aim = fighter.Body.forward;
            aim.Normalize();
            var rotation = Quaternion.LookRotation(aim, Vector3.up);

            var muzzleFx = fighter.MuzzleFx != null ? fighter.MuzzleFx : _shotPrefab;
            if (muzzleFx != null)
            {
                var flash = Instantiate(muzzleFx, fighter.Muzzle.position, rotation);
                PlayFx(flash);
                Destroy(flash, 2f);
            }

            var projectilePrefab = fighter.ProjectileFx != null ? fighter.ProjectileFx
                : (_projectilePrefab != null ? _projectilePrefab : _shotPrefab);
            if (projectilePrefab == null) return;
            var shot = Instantiate(projectilePrefab, fighter.Muzzle.position, rotation);
            shot.transform.SetPositionAndRotation(fighter.Muzzle.position, rotation);
            MenuGunShot.ResolveKnifeImpact(shot, out var impactPrefab, out var impactScale);
            // Cosmetic flight only — strip round combat scripts that would seek/damage.
            foreach (var behaviour in shot.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (behaviour == null) continue;
                behaviour.enabled = false;
            }
            PlayFx(shot);
            var flight = shot.AddComponent<MenuGunShot>();
            flight.Begin(aim, 24f, impactPrefab, impactScale);
            Destroy(shot, 2.2f);
        }

        void SpawnBattlefieldFires()
        {
            var catalog = ResolveFirePrefabs();
            if (catalog == null || catalog.Length == 0) return;

            float floor = m_Field.max.y;
            var firesRoot = new GameObject("Battlefield Fires").transform;
            firesRoot.SetParent(m_Root, false);

            // Anchor near cover so fires read as battlefield damage, not random mid-lane clutter.
            Vector2[] slots =
            {
                new Vector2(0.2f, 0.3f), new Vector2(0.78f, 0.28f), new Vector2(0.24f, 0.62f),
                new Vector2(0.76f, 0.6f), new Vector2(0.48f, 0.74f), new Vector2(0.34f, 0.44f),
                new Vector2(0.66f, 0.46f), new Vector2(0.52f, 0.22f)
            };

            int count = Mathf.Clamp(_fireCount, 1, slots.Length);
            for (int i = 0; i < count; i++)
            {
                var prefab = catalog[i % catalog.Length];
                if (prefab == null) continue;
                var point = PointOn(m_Field, slots[i].x, slots[i].y, floor);
                var yaw = Quaternion.Euler(0f, 35f * i, 0f);
                var fire = Instantiate(prefab, point, yaw, firesRoot);
                fire.name = prefab.name;
                SnapToFloor(fire, floor);
                PlayFx(fire);
            }
        }

        GameObject[] ResolveFirePrefabs()
        {
            if (_firePrefabs != null)
            {
                int valid = 0;
                for (int i = 0; i < _firePrefabs.Length; i++)
                    if (_firePrefabs[i] != null) valid++;
                if (valid > 0)
                {
                    var list = new GameObject[valid];
                    int w = 0;
                    for (int i = 0; i < _firePrefabs.Length; i++)
                        if (_firePrefabs[i] != null) list[w++] = _firePrefabs[i];
                    return list;
                }
            }

#if UNITY_EDITOR
            var loaded = new System.Collections.Generic.List<GameObject>(DefaultFirePrefabPaths.Length);
            for (int i = 0; i < DefaultFirePrefabPaths.Length; i++)
            {
                var go = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(DefaultFirePrefabPaths[i]);
                if (go != null) loaded.Add(go);
            }
            if (loaded.Count > 0) return loaded.ToArray();
#endif
            return null;
        }

        static void PlayFx(GameObject root)
        {
            if (root == null) return;
            foreach (var ps in root.GetComponentsInChildren<ParticleSystem>(true))
            {
                var main = ps.main;
                main.scalingMode = ParticleSystemScalingMode.Hierarchy;
                ps.gameObject.SetActive(true);
                ps.Clear(true);
                ps.Play(true);
            }
            foreach (var vfx in root.GetComponentsInChildren<VisualEffect>(true))
            {
                vfx.enabled = true;
                vfx.Reinit();
                vfx.Play();
            }
        }

        GameObject SpawnPiece(GameObject prefab, Vector3 position, Quaternion rotation)
        {
            if (prefab == null) return null;
            // Keep colliders so bullets can hit walls/crates and spawn impact FX.
            return Instantiate(prefab, position, rotation, m_Root);
        }

        static void Encapsulate(ref Bounds bounds, GameObject piece)
        {
            if (piece == null) return;
            foreach (var renderer in piece.GetComponentsInChildren<Renderer>())
                bounds.Encapsulate(renderer.bounds);
        }

        static Transform FindMuzzle(Transform body)
        {
            Transform bone = null;
            Transform hand = null;
            foreach (var t in body.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == "ArmPosition_Right") bone = t;
                else if (t.name == "Hand_Right") hand = t;
            }
            if (bone == null) return body;
            var muzzle = new GameObject("BattleMuzzle").transform;
            muzzle.SetParent(bone, false);
            muzzle.localPosition = MuzzleLocal;
            if (hand != null)
            {
                var axis = muzzle.position - hand.position;
                if (axis.sqrMagnitude > 0.0001f && axis.sqrMagnitude < 4f)
                    muzzle.rotation = Quaternion.LookRotation(axis.normalized, Vector3.up);
            }
            return muzzle;
        }

        void OnDestroy()
        {
            if (m_Root != null) Destroy(m_Root.gameObject);
        }
    }
}
