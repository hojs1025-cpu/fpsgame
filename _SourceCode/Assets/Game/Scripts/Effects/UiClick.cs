using UnityEngine;

namespace FPSGame
{
    /// <summary>Short 2D click used by the main menu and the win/lose buttons.</summary>
    public static class UiClick
    {
        static AudioClip s_Clip;
        static AudioSource s_Source;

        public static void Play()
        {
            if (s_Source == null)
            {
                var go = new GameObject("UiClick");
                Object.DontDestroyOnLoad(go);
                s_Source = go.AddComponent<AudioSource>();
                s_Source.playOnAwake = false;
                s_Source.spatialBlend = 0f;
            }
            s_Source.PlayOneShot(Clip, 0.7f);
        }

        static AudioClip Clip => s_Clip != null ? s_Clip : s_Clip = Build();

        static AudioClip Build()
        {
            const int rate = 44100;
            int count = Mathf.CeilToInt(rate * 0.06f);
            var data = new float[count];
            for (int i = 0; i < count; i++)
            {
                float t = i / (float)rate;
                float envelope = Mathf.Exp(-t * 70f);
                float tick = Mathf.Sin(t * 1800f * Mathf.PI * 2f);
                data[i] = Mathf.Clamp(tick * envelope, -1f, 1f);
            }
            var clip = AudioClip.Create("UiClick", count, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
