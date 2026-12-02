using UnityEngine;

namespace FPSGame
{
    public enum EnemyShotKind
    {
        Robot,
        Blue,
        Boss
    }

    public enum ExplosionKind
    {
        Generic,
        Boss,
        Drone,
        SelfDestruct
    }

    /// <summary>
    /// Combat SFX. Prefers recorded clips under Resources/EffectSounds; falls back to synthesized clips.
    /// </summary>
    public static class ShotAudio
    {
        const string ResourceFolder = "EffectSounds/";

        static AudioClip s_Player;
        static AudioClip s_Enemy;
        static AudioClip s_EnemyBlue;
        static AudioClip s_Boss;
        static AudioClip s_Hurt;
        static AudioClip s_Explosion;
        static AudioClip s_ExplosionBoss;
        static AudioClip s_ExplosionDrone;
        static AudioClip s_ExplosionSelfDestruct;
        static AudioClip s_WingDrone;
        static AudioClip s_Rain1;
        static AudioClip s_Rain2;
        static bool s_Loaded;

        public static AudioClip Player => EnsureLoaded() ? (s_Player != null ? s_Player : s_Player = BuildGunshot("PlayerShot", 280f, 0.14f, bright: true)) : null;
        public static AudioClip Enemy => EnsureLoaded() ? (s_Enemy != null ? s_Enemy : s_Enemy = BuildGunshot("EnemyShot", 165f, 0.18f, bright: false)) : null;
        public static AudioClip EnemyBlue => EnsureLoaded() ? (s_EnemyBlue != null ? s_EnemyBlue : Enemy) : null;
        public static AudioClip Boss => EnsureLoaded() ? (s_Boss != null ? s_Boss : s_Boss = BuildGunshot("BossShot", 110f, 0.22f, bright: false)) : null;
        public static AudioClip Hurt => EnsureLoaded() ? (s_Hurt != null ? s_Hurt : s_Hurt = BuildHurt()) : null;
        public static AudioClip Explosion => EnsureLoaded() ? (s_Explosion != null ? s_Explosion : s_Explosion = BuildExplosion()) : null;
        public static AudioClip ExplosionBoss => EnsureLoaded() ? (s_ExplosionBoss != null ? s_ExplosionBoss : Explosion) : null;
        public static AudioClip ExplosionDrone => EnsureLoaded() ? (s_ExplosionDrone != null ? s_ExplosionDrone : Explosion) : null;
        public static AudioClip ExplosionSelfDestruct => EnsureLoaded() ? (s_ExplosionSelfDestruct != null ? s_ExplosionSelfDestruct : Explosion) : null;
        public static AudioClip WingDrone => EnsureLoaded() ? s_WingDrone : null;
        public static AudioClip Rain1 => EnsureLoaded() ? s_Rain1 : null;
        public static AudioClip Rain2 => EnsureLoaded() ? s_Rain2 : null;

        static bool EnsureLoaded()
        {
            if (s_Loaded) return true;
            s_Loaded = true;
            s_Player = Load("shot-user");
            s_Enemy = Load("shot-robots");
            s_EnemyBlue = Load("shot-blue");
            s_Boss = Load("shot-boss");
            s_ExplosionBoss = Load("explode-boss");
            s_ExplosionDrone = Load("explode-drone");
            s_ExplosionSelfDestruct = Load("explode-self-destruct");
            s_WingDrone = Load("wing-drone");
            s_Rain1 = Load("rain1");
            s_Rain2 = Load("rain2");
            // Keep a generic explosion fallback for callers that still use Explosion.
            s_Explosion = s_ExplosionSelfDestruct != null ? s_ExplosionSelfDestruct : BuildExplosion();
            return true;
        }

        static AudioClip Load(string fileNameNoExt)
        {
            return Resources.Load<AudioClip>(ResourceFolder + fileNameNoExt);
        }

        public static AudioClip GetRainClip(int rainAudioIndex)
        {
            return rainAudioIndex == 1 ? (Rain2 != null ? Rain2 : Rain1) : (Rain1 != null ? Rain1 : Rain2);
        }

        public static AudioClip ClipForEnemyShot(EnemyShotKind kind)
        {
            switch (kind)
            {
                case EnemyShotKind.Boss: return Boss;
                case EnemyShotKind.Blue: return EnemyBlue;
                default: return Enemy;
            }
        }

        public static AudioClip ClipForExplosion(ExplosionKind kind)
        {
            switch (kind)
            {
                case ExplosionKind.Boss: return ExplosionBoss;
                case ExplosionKind.Drone: return ExplosionDrone;
                case ExplosionKind.SelfDestruct: return ExplosionSelfDestruct;
                default: return Explosion;
            }
        }

        /// <summary>2D player muzzle report (always clear in first-person).</summary>
        public static void PlayPlayerFire(float volume = 0.85f)
        {
            PlayOneShot2D(Player, volume);
        }

        /// <summary>2D player-hurt confirmation — always audible in first-person when a bullet connects.</summary>
        public static void PlayPlayerHit(float volume = 0.95f)
        {
            PlayOneShot2D(Hurt, volume);
        }

        /// <summary>3D bullet impact / hit FX boom at the strike point.</summary>
        public static void PlayBulletHit(Vector3 position, float volume = 0.75f)
        {
            PlayAtPoint(Explosion, position, Mathf.Clamp01(volume), minDistance: 6f, maxDistance: 45f);
        }

        /// <summary>3D enemy / boss muzzle report at the barrel.</summary>
        public static void PlayEnemyFire(Vector3 position, bool boss = false, float volume = 0.9f)
        {
            PlayEnemyFire(position, boss ? EnemyShotKind.Boss : EnemyShotKind.Robot, volume);
        }

        public static void PlayEnemyFire(Vector3 position, EnemyShotKind kind, float volume = 0.9f)
        {
            bool heavy = kind == EnemyShotKind.Boss;
            PlayAtPoint(ClipForEnemyShot(kind), position, Mathf.Clamp01(volume), minDistance: heavy ? 12f : 8f, maxDistance: 55f);
        }

        /// <summary>3D boom at a world point (self-destruct, drone, boss death).</summary>
        public static void PlayExplosion(Vector3 position, float volume = 1f)
        {
            PlayExplosion(position, ExplosionKind.Generic, volume);
        }

        public static void PlayExplosion(Vector3 position, ExplosionKind kind, float volume = 1f)
        {
            PlayAtPoint(ClipForExplosion(kind), position, Mathf.Clamp01(volume), minDistance: 14f, maxDistance: 70f);
        }

        static void PlayOneShot2D(AudioClip clip, float volume)
        {
            if (clip == null) return;
            var go = new GameObject("ShotAudio2D");
            var src = go.AddComponent<AudioSource>();
            src.clip = clip;
            src.volume = Mathf.Clamp01(volume);
            src.spatialBlend = 0f;
            src.playOnAwake = false;
            src.Play();
            Object.Destroy(go, clip.length + 0.05f);
        }

        static void PlayAtPoint(AudioClip clip, Vector3 position, float volume, float minDistance, float maxDistance)
        {
            if (clip == null) return;
            var go = new GameObject("ShotAudio3D");
            go.transform.position = position;
            var src = go.AddComponent<AudioSource>();
            src.clip = clip;
            src.volume = Mathf.Clamp01(volume);
            src.spatialBlend = 1f;
            src.rolloffMode = AudioRolloffMode.Linear;
            src.minDistance = minDistance;
            src.maxDistance = maxDistance;
            src.dopplerLevel = 0f;
            src.playOnAwake = false;
            src.Play();
            Object.Destroy(go, clip.length + 0.1f);
        }

        static AudioClip BuildGunshot(string name, float tone, float length, bool bright)
        {
            const int rate = 44100;
            int count = Mathf.CeilToInt(rate * length);
            var data = new float[count];
            var random = new System.Random(name.GetHashCode());
            for (int i = 0; i < count; i++)
            {
                float t = i / (float)rate;
                float noise = (float)(random.NextDouble() * 2.0 - 1.0);
                float crack = noise * Mathf.Exp(-t * (bright ? 48f : 38f)) * (bright ? 1f : 0.85f);
                float snap = Mathf.Sin(t * tone * Mathf.PI * 2f) * Mathf.Exp(-t * 55f) * 0.95f;
                float body = Mathf.Sin(t * (tone * 0.35f) * Mathf.PI * 2f) * Mathf.Exp(-t * 22f) * 0.55f;
                float shell = noise * Mathf.Exp(-t * 14f) * 0.22f;
                data[i] = Mathf.Clamp(crack + snap + body + shell, -1f, 1f);
            }
            var clip = AudioClip.Create(name, count, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        static AudioClip BuildHurt()
        {
            const int rate = 44100;
            int count = Mathf.CeilToInt(rate * 0.22f);
            var data = new float[count];
            var random = new System.Random(918273);
            for (int i = 0; i < count; i++)
            {
                float t = i / (float)rate;
                float thud = Mathf.Sin(t * 70f * Mathf.PI * 2f) * Mathf.Exp(-t * 18f);
                float body = Mathf.Sin(t * 38f * Mathf.PI * 2f) * Mathf.Exp(-t * 12f) * 0.7f;
                float noise = (float)(random.NextDouble() * 2.0 - 1.0) * Mathf.Exp(-t * 28f) * 0.35f;
                data[i] = Mathf.Clamp(thud + body + noise, -1f, 1f);
            }
            var clip = AudioClip.Create("PlayerHurt", count, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        static AudioClip BuildExplosion()
        {
            const int rate = 44100;
            const float length = 1.15f;
            int count = Mathf.CeilToInt(rate * length);
            var data = new float[count];
            var random = new System.Random(472901);
            for (int i = 0; i < count; i++)
            {
                float t = i / (float)rate;
                float noise = (float)(random.NextDouble() * 2.0 - 1.0);
                float crack = noise * Mathf.Exp(-t * 55f) * 0.95f;
                float boom = Mathf.Sin(t * 48f * Mathf.PI * 2f) * Mathf.Exp(-t * 4.2f) * 0.85f;
                float sub = Mathf.Sin(t * 28f * Mathf.PI * 2f) * Mathf.Exp(-t * 3.1f) * 0.55f;
                float grit = noise * Mathf.Exp(-t * 7.5f) * 0.42f;
                float rumble = Mathf.Sin(t * 62f * Mathf.PI * 2f + noise * 0.8f) * Mathf.Exp(-t * 2.4f) * 0.28f;
                data[i] = Mathf.Clamp(crack + boom + sub + grit + rumble, -1f, 1f);
            }
            var clip = AudioClip.Create("Explosion", count, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
