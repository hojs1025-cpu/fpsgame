using UnityEngine;

namespace FPSGame
{
    public static class TacticalUI
    {
        public static readonly Color Ink = new Color(0.025f, 0.045f, 0.075f, 0.96f);
        public static readonly Color Panel = new Color(0.055f, 0.09f, 0.14f, 0.94f);
        public static readonly Color Cyan = new Color(0.2f, 0.88f, 1f);
        public static readonly Color Muted = new Color(0.64f, 0.75f, 0.83f);
        public static readonly Color Gold = new Color(1f, 0.72f, 0.28f);
        static Sprite s_Round;

        public static Sprite RoundSprite
        {
            get
            {
                if (s_Round != null) return s_Round;
                const int size = 64;
                const int radius = 31;
                var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
                var pixels = new Color32[size * size];
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        float dx = x < radius ? radius - x : x > size - 1 - radius ? x - (size - 1 - radius) : 0f;
                        float dy = y < radius ? radius - y : y > size - 1 - radius ? y - (size - 1 - radius) : 0f;
                        float dist = Mathf.Sqrt(dx * dx + dy * dy);
                        float alpha = Mathf.Clamp01(radius + 0.6f - dist);
                        pixels[y * size + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
                    }
                }
                tex.SetPixels32(pixels);
                tex.Apply();
                tex.hideFlags = HideFlags.HideAndDontSave;
                s_Round = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(radius, radius, radius, radius));
                s_Round.hideFlags = HideFlags.HideAndDontSave;
                return s_Round;
            }
        }

        public static void Round(UnityEngine.UI.Image image)
        {
            image.sprite = RoundSprite;
            image.type = UnityEngine.UI.Image.Type.Sliced;
            image.pixelsPerUnitMultiplier = 1f;
        }

        public static RectTransform Rect(string name, Transform parent, Vector2 min, Vector2 max, Vector2 insetMin = default, Vector2 insetMax = default)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = min;
            rect.anchorMax = max;
            rect.offsetMin = insetMin;
            rect.offsetMax = insetMax;
            return rect;
        }

        public static UnityEngine.UI.Image Box(string name, Transform parent, Vector2 min, Vector2 max, Color color)
        {
            var rect = Rect(name, parent, min, max);
            var image = rect.gameObject.AddComponent<UnityEngine.UI.Image>();
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        public static TMPro.TextMeshProUGUI Label(string name, Transform parent, string text, float size, TMPro.TMP_FontAsset font, Color color, Vector2 min, Vector2 max, TMPro.TextAlignmentOptions alignment = TMPro.TextAlignmentOptions.MidlineLeft)
        {
            var rect = Rect(name, parent, min, max);
            var label = rect.gameObject.AddComponent<TMPro.TextMeshProUGUI>();
            label.font = font;
            label.text = text;
            label.fontSize = size;
            label.enableAutoSizing = false;
            label.color = color;
            label.alignment = alignment;
            label.raycastTarget = false;
            label.overflowMode = TMPro.TextOverflowModes.Ellipsis;
            return label;
        }

        public static UnityEngine.UI.Button Button(string name, Transform parent, string text, TMPro.TMP_FontAsset font, Vector2 min, Vector2 max, UnityEngine.Events.UnityAction callback, bool primary = false)
        {
            var image = Box(name, parent, min, max, primary ? Cyan : Panel);
            Round(image);
            image.raycastTarget = true;
            var button = image.gameObject.AddComponent<UnityEngine.UI.Button>();
            button.targetGraphic = image;
            var colors = button.colors;
            colors.highlightedColor = new Color(0.8f, 0.95f, 1f);
            colors.selectedColor = colors.highlightedColor;
            colors.pressedColor = new Color(0.55f, 0.7f, 0.8f);
            colors.disabledColor = new Color(0.35f, 0.42f, 0.5f, 0.5f);
            button.colors = colors;
            if (callback != null) button.onClick.AddListener(callback);
            Label("Label", image.transform, text, 22, font, primary ? Ink : Color.white, new Vector2(0.04f,0.05f), new Vector2(0.96f,0.95f), TMPro.TextAlignmentOptions.Center);
            return button;
        }

        public static RectTransform Canvas(Transform parent, string name)
        {
            EnsureEventSystem();
            var go = new GameObject(name, typeof(RectTransform), typeof(UnityEngine.Canvas), typeof(UnityEngine.UI.CanvasScaler), typeof(UnityEngine.UI.GraphicRaycaster));
            go.transform.SetParent(parent, false);
            go.GetComponent<UnityEngine.Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = go.GetComponent<UnityEngine.UI.CanvasScaler>();
            scaler.uiScaleMode = UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f,1080f);
            scaler.matchWidthOrHeight = 0.5f;
            return (RectTransform)go.transform;
        }

        public static void EnsureEventSystem()
        {
            if (UnityEngine.EventSystems.EventSystem.current != null) return;
            var go = new GameObject("UI EventSystem", typeof(UnityEngine.EventSystems.EventSystem), typeof(UnityEngine.InputSystem.UI.InputSystemUIInputModule));
        }
    }
}
