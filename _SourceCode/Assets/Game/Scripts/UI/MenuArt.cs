using UnityEngine;

namespace FPSGame
{
    /// <summary>Runtime sprites for the chamfered sci-fi menu: panels, strokes, glows and small icons.</summary>
    public static class MenuArt
    {
        public const int Cut = 12;
        public const int GlowPad = 18;

        static Sprite s_Fill, s_Stroke, s_Glow, s_Play, s_Lock, s_Target, s_Exit;

        public static Sprite Fill => s_Fill != null ? s_Fill : s_Fill = BuildShape(false);
        public static Sprite Stroke => s_Stroke != null ? s_Stroke : s_Stroke = BuildShape(true);
        public static Sprite Glow => s_Glow != null ? s_Glow : s_Glow = BuildGlow();
        public static Sprite Play => s_Play != null ? s_Play : s_Play = BuildIcon(PlaySdf);
        public static Sprite Lock => s_Lock != null ? s_Lock : s_Lock = BuildIcon(LockSdf);
        public static Sprite Target => s_Target != null ? s_Target : s_Target = BuildIcon(TargetSdf);
        public static Sprite Exit => s_Exit != null ? s_Exit : s_Exit = BuildIcon(ExitSdf);

        static float Chamfer(float px, float py, float half, float cut)
        {
            float ax = Mathf.Abs(px), ay = Mathf.Abs(py);
            float qx = ax - half, qy = ay - half;
            float box = new Vector2(Mathf.Max(qx, 0f), Mathf.Max(qy, 0f)).magnitude + Mathf.Min(Mathf.Max(qx, qy), 0f);
            float diagonal = (ax + ay - (half + half - cut)) * 0.70710678f;
            return Mathf.Max(box, diagonal);
        }

        static Sprite BuildShape(bool stroke)
        {
            const int size = 64;
            const float half = size * 0.5f - 0.5f;
            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float d = Chamfer(x + 0.5f - size * 0.5f, y + 0.5f - size * 0.5f, half, Cut);
                    float alpha;
                    float shade = 1f;
                    if (stroke)
                    {
                        const float width = 2.5f;
                        alpha = Mathf.Clamp01(0.5f - (Mathf.Abs(d + width * 0.5f) - width * 0.5f));
                    }
                    else
                    {
                        alpha = Mathf.Clamp01(0.5f - d);
                        shade = Mathf.Lerp(0.78f, 1f, y / (size - 1f));
                    }
                    pixels[y * size + x] = new Color(shade, shade, shade, alpha);
                }
            }
            int border = Cut + 6;
            return Create(pixels, size, new Vector4(border, border, border, border));
        }

        static Sprite BuildGlow()
        {
            const int inner = 64;
            int size = inner + GlowPad * 2;
            const float half = inner * 0.5f - 0.5f;
            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float d = Chamfer(x + 0.5f - size * 0.5f, y + 0.5f - size * 0.5f, half, Cut);
                    float alpha = d <= 0f
                        ? 0.3f * Mathf.Clamp01(1f + d / 7f)
                        : 0.85f * Mathf.Pow(Mathf.Clamp01(1f - d / GlowPad), 2f);
                    pixels[y * size + x] = new Color(1f, 1f, 1f, alpha);
                }
            }
            int border = Cut + 6 + GlowPad;
            return Create(pixels, size, new Vector4(border, border, border, border));
        }

        static Sprite BuildIcon(System.Func<float, float, float> sdf)
        {
            const int size = 64;
            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    pixels[y * size + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(0.5f - sdf(x + 0.5f, y + 0.5f)));
            return Create(pixels, size, Vector4.zero);
        }

        static Sprite Create(Color[] pixels, int size, Vector4 border)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            tex.SetPixels(pixels);
            tex.Apply();
            tex.hideFlags = HideFlags.HideAndDontSave;
            var sprite = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, border);
            sprite.hideFlags = HideFlags.HideAndDontSave;
            return sprite;
        }

        static float Box(float px, float py, float cx, float cy, float hx, float hy, float radius = 0f)
        {
            float qx = Mathf.Abs(px - cx) - hx + radius;
            float qy = Mathf.Abs(py - cy) - hy + radius;
            return new Vector2(Mathf.Max(qx, 0f), Mathf.Max(qy, 0f)).magnitude + Mathf.Min(Mathf.Max(qx, qy), 0f) - radius;
        }

        static float Circle(float px, float py, float cx, float cy, float r) => new Vector2(px - cx, py - cy).magnitude - r;

        static float Edge(float px, float py, Vector2 a, Vector2 b)
        {
            var dir = (b - a).normalized;
            var normal = new Vector2(dir.y, -dir.x);
            return Vector2.Dot(new Vector2(px, py) - a, normal);
        }

        static float Triangle(float px, float py, Vector2 a, Vector2 b, Vector2 c)
        {
            return Mathf.Max(Edge(px, py, a, b), Mathf.Max(Edge(px, py, b, c), Edge(px, py, c, a)));
        }

        static float PlaySdf(float x, float y) => Triangle(x, y, new Vector2(18f, 10f), new Vector2(54f, 32f), new Vector2(18f, 54f));

        static float LockSdf(float x, float y)
        {
            float body = Box(x, y, 32f, 22f, 17f, 13f, 4f);
            float shackle = y > 33f ? Mathf.Abs(Circle(x, y, 32f, 36f, 0f) - 11f) - 2.4f : 99f;
            float hole = Mathf.Min(Circle(x, y, 32f, 25f, 4.2f), Box(x, y, 32f, 18f, 1.8f, 6f));
            return Mathf.Max(Mathf.Min(body, shackle), -hole);
        }

        static float TargetSdf(float x, float y)
        {
            float ring = Mathf.Abs(Circle(x, y, 32f, 32f, 0f) - 18f) - 2.2f;
            float bars = Mathf.Min(
                Mathf.Min(Box(x, y, 11f, 32f, 7f, 2.2f), Box(x, y, 53f, 32f, 7f, 2.2f)),
                Mathf.Min(Box(x, y, 32f, 11f, 2.2f, 7f), Box(x, y, 32f, 53f, 2.2f, 7f)));
            float dot = Circle(x, y, 32f, 32f, 3.6f);
            return Mathf.Min(ring, Mathf.Min(bars, dot));
        }

        static float ExitSdf(float x, float y)
        {
            float frame = Mathf.Abs(Box(x, y, 24f, 32f, 14f, 23f, 3f)) - 2.4f;
            if (x > 33f && y > 22f && y < 42f) frame = Mathf.Max(frame, 4f);
            float shaft = Box(x, y, 40f, 32f, 12f, 2.6f);
            float head = Triangle(x, y, new Vector2(48f, 21f), new Vector2(61f, 32f), new Vector2(48f, 43f));
            return Mathf.Min(frame, Mathf.Min(shaft, head));
        }
    }

    /// <summary>One selectable menu row: which pieces to repaint and which icon it shows.</summary>
    public class MenuChoice : MonoBehaviour
    {
        public UnityEngine.UI.Image Plate;
        public UnityEngine.UI.Image Edge;
        public UnityEngine.UI.Image Glow;
        public UnityEngine.UI.Image Icon;
        public TMPro.TextMeshProUGUI Label;
        public Sprite IconSprite;

        static readonly Color SelectedPlate = new Color(0.12f, 0.62f, 1f, 1f);
        static readonly Color SelectedEdge = new Color(0.75f, 0.97f, 1f, 1f);
        static readonly Color IdlePlate = new Color(0.015f, 0.035f, 0.05f, 0.94f);
        static readonly Color IdleEdge = new Color(0.28f, 0.42f, 0.52f, 0.9f);

        public void Paint(bool selected)
        {
            if (Plate != null) Plate.color = selected ? SelectedPlate : IdlePlate;
            if (Edge != null) Edge.color = selected ? SelectedEdge : IdleEdge;
            if (Glow != null) Glow.gameObject.SetActive(selected);
            var text = selected ? Color.white : new Color(0.78f, 0.86f, 0.92f, 1f);
            if (Label != null) Label.color = text;
            if (Icon != null)
            {
                Icon.sprite = IconSprite;
                Icon.color = selected ? Color.white : new Color(0.62f, 0.74f, 0.82f, 1f);
                Icon.enabled = Icon.sprite != null;
            }
        }
    }

    /// <summary>Breathes the alpha of a glow image.</summary>
    public class MenuGlowPulse : MonoBehaviour
    {
        public float BaseAlpha = 0.6f;
        public float Speed = 2.2f;
        UnityEngine.UI.Image m_Image;
        float m_Phase;

        void Awake()
        {
            m_Image = GetComponent<UnityEngine.UI.Image>();
            m_Phase = Random.value * 6.28f;
        }

        void Update()
        {
            if (m_Image == null) return;
            var color = m_Image.color;
            color.a = BaseAlpha * (0.72f + 0.28f * Mathf.Sin(Time.unscaledTime * Speed + m_Phase));
            m_Image.color = color;
        }
    }
}
