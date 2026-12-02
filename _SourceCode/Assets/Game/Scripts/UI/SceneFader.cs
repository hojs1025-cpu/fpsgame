using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace FPSGame
{
    /// <summary>
    /// Full-screen fade used when changing rounds. Survives scene loads via DontDestroyOnLoad.
    /// </summary>
    public class SceneFader : MonoBehaviour
    {
        public static SceneFader Instance { get; private set; }

        [SerializeField] float defaultFadeSeconds = 0.55f;
        [SerializeField] Color fadeColor = Color.black;

        Canvas m_Canvas;
        Image m_Overlay;
        bool m_Busy;
        string m_Target;
        string m_Pending;
        Coroutine m_InitialFade;

        public static SceneFader Ensure()
        {
            if (Instance != null) return Instance;
            var go = new GameObject("SceneFader");
            return go.AddComponent<SceneFader>();
        }

        void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            DontDestroyOnLoad(gameObject);
            BuildOverlay();
            // Start each scene from black and fade in.
            SetAlpha(1f);
            m_InitialFade = StartCoroutine(FadeTo(0f, defaultFadeSeconds));
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        void BuildOverlay()
        {
            var canvasGo = new GameObject("FadeCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGo.transform.SetParent(transform, false);
            m_Canvas = canvasGo.GetComponent<Canvas>();
            m_Canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            m_Canvas.sortingOrder = short.MaxValue;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);

            var imageGo = new GameObject("Overlay", typeof(RectTransform), typeof(Image));
            imageGo.transform.SetParent(canvasGo.transform, false);
            var rt = imageGo.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            m_Overlay = imageGo.GetComponent<Image>();
            m_Overlay.color = fadeColor;
            m_Overlay.raycastTarget = true;
        }

        void SetAlpha(float a)
        {
            if (m_Overlay == null) return;
            var c = fadeColor;
            c.a = a;
            m_Overlay.color = c;
            m_Overlay.raycastTarget = a > 0.01f;
        }

        public void FadeToScene(string sceneName, float fadeOutSeconds = -1f, float fadeInSeconds = -1f)
        {
            if (string.IsNullOrWhiteSpace(sceneName) || !SceneLoad.IsAvailable(sceneName))
            {
                Debug.LogWarning($"[SceneFader] Scene is unavailable: {sceneName}");
                return;
            }
            if (m_Busy)
            {
                if (sceneName != m_Target) m_Pending = sceneName;
                return;
            }
            if (m_InitialFade != null) { StopCoroutine(m_InitialFade); m_InitialFade = null; }
            StartCoroutine(FadeLoadRoutine(sceneName,
                fadeOutSeconds < 0f ? defaultFadeSeconds : fadeOutSeconds,
                fadeInSeconds < 0f ? defaultFadeSeconds : fadeInSeconds));
        }

        IEnumerator FadeLoadRoutine(string sceneName, float fadeOut, float fadeIn)
        {
            m_Busy = true;
            m_Target = sceneName;
            yield return FadeTo(1f, fadeOut);
            // A menu request during fade-out takes precedence before a load begins.
            if (!string.IsNullOrEmpty(m_Pending)) { m_Target = m_Pending; m_Pending = null; }
            while (true)
            {
                yield return SceneLoad.LoadAsync(m_Target);
                if (!string.IsNullOrEmpty(m_Pending) && m_Pending != m_Target)
                {
                    m_Target = m_Pending;
                    m_Pending = null;
                    continue;
                }
                m_Pending = null;
                if (Instance == this) yield return FadeTo(0f, fadeIn);
                if (!string.IsNullOrEmpty(m_Pending) && m_Pending != m_Target)
                {
                    m_Target = m_Pending;
                    m_Pending = null;
                    yield return FadeTo(1f, fadeOut);
                    continue;
                }
                break;
            }
            m_Busy = false;
            m_Target = null;
            m_Pending = null;
        }

        IEnumerator FadeTo(float target, float duration)
        {
            if (m_Overlay == null) yield break;
            float start = m_Overlay.color.a;
            if (duration <= 0.001f)
            {
                SetAlpha(target);
                yield break;
            }

            float t = 0f;
            while (t < duration)
            {
                t += Time.unscaledDeltaTime;
                SetAlpha(Mathf.Lerp(start, target, Mathf.Clamp01(t / duration)));
                yield return null;
            }
            SetAlpha(target);
        }
    }
}
