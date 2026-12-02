using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace FPSGame
{
    public class MainMenuController : MonoBehaviour
    {
        public RoundCatalog catalog;
        public string titleText = "FPS WAREHOUSE";
        [SerializeField] private TMPro.TMP_FontAsset _font;
        [SerializeField] private TMPro.TMP_FontAsset _titleFont;
        [SerializeField] private TMPro.TMP_FontAsset _buttonFont;
        RectTransform _zoneRoot, _roundRoot;
        UnityEngine.UI.Button _play;
        RoundEntry _selectedRound;
        bool _departing;
        UnityEngine.InputSystem.InputAction _backAction;

        void OnEnable()
        {
            _backAction = new UnityEngine.InputSystem.InputAction("Cancel deployment", UnityEngine.InputSystem.InputActionType.Button, "<Keyboard>/escape");
            _backAction.performed += OnBack;
            _backAction.Enable();
        }

        void OnDisable() => _backAction?.Dispose();

        void OnBack(UnityEngine.InputSystem.InputAction.CallbackContext context)
        {
            // Cancel an in-progress deploy; otherwise leave the game from the main menu.
            if (_departing)
            {
                _departing = false;
                SceneFader.Ensure().FadeToScene(GameManager.MainMenuSceneName);
                return;
            }
            QuitGame();
        }

        void Awake()
        {
            Time.timeScale = 1f;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            if (catalog == null) catalog = RoundCatalog.Load();
            EnsureCatalogScenesInBuild();
            foreach (var ps in FindObjectsByType<ParticleSystem>(FindObjectsInactive.Include))
                ps.gameObject.SetActive(false);
            HideShowcaseRobot();
            var cam = Camera.main;
            if (cam != null)
                cam.rect = new Rect(0f, 0f, 1f, 1f);
            BuildUi();
            RefreshRoundButtons();
            StartMenuMusic();
        }

        void StartMenuMusic()
        {
            if (FindAnyObjectByType<AudioListener>() == null && Camera.main != null)
                Camera.main.gameObject.AddComponent<AudioListener>();

            var source = GetComponent<AudioSource>();
            if (source == null)
            {
                source = gameObject.AddComponent<AudioSource>();
                source.volume = 0.125f;
            }
            if (source.clip == null) source.clip = RoundMusic();
            source.loop = true;
            source.playOnAwake = true;
            source.spatialBlend = 0f;
            source.mute = false;
            if (source.clip != null && !source.isPlaying) source.Play();
        }

        static AudioClip RoundMusic()
        {
#if UNITY_EDITOR
            return UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/SciFi Warehouse Kit/Demo/Audio/Music/synthtrack.wav");
#else
            return null;
#endif
        }

        static void HideShowcaseRobot()
        {
            var showcase = FindAnyObjectByType<MenuShowcase>();
            if (showcase == null) return;
            showcase.enabled = false;
            foreach (Transform child in showcase.transform)
                child.gameObject.SetActive(false);
        }

        internal static Sprite SoftDotSprite()
        {
            const int size = 32;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color[size * size];
            var center = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float d = Vector2.Distance(new Vector2(x, y), new Vector2(center, center)) / center;
                    float alpha = Mathf.Clamp01(1f - d);
                    alpha *= alpha;
                    pixels[y * size + x] = new Color(0.75f, 0.98f, 1f, alpha);
                }
            }
            tex.SetPixels(pixels);
            tex.Apply();
            tex.hideFlags = HideFlags.HideAndDontSave;
            var sprite = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
            sprite.hideFlags = HideFlags.HideAndDontSave;
            return sprite;
        }

        void BuildUi()
        {
            var root = TacticalUI.Canvas(transform, "MainMenuCanvas");
            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 10;
            SoftenBackground();

            var veil = TacticalUI.Box("BackdropVeil", root, Vector2.zero, Vector2.one, new Color(0.01f, 0.02f, 0.03f, 0.18f));
            veil.raycastTarget = false;

            var frame = TacticalUI.Rect("MenuFrame", root, new Vector2(0.29f, 0.06f), new Vector2(0.71f, 0.94f));
            const float framePpu = 0.6f;
            var frameGlow = Shape(frame, "FrameGlow", MenuArt.Glow, new Color(0.15f, 0.7f, 1f, 0.75f), framePpu, -MenuArt.GlowPad / framePpu);
            frameGlow.gameObject.AddComponent<MenuGlowPulse>().BaseAlpha = 0.75f;
            var body = Shape(frame, "FrameBody", MenuArt.Fill, new Color(0.012f, 0.03f, 0.05f, 0.88f), framePpu, 0f);
            body.raycastTarget = true;
            Shape(frame, "FrameEdge", MenuArt.Stroke, new Color(0.35f, 0.85f, 1f, 0.95f), framePpu, 0f);
            Shape(frame, "FrameInner", MenuArt.Stroke, new Color(0.35f, 0.85f, 1f, 0.22f), 0.8f, 12f);
            Accent(frame, new Vector2(0.5f, 1f), new Vector2(300f, 4f));
            Accent(frame, new Vector2(0.5f, 0f), new Vector2(220f, 4f));
            Accent(frame, new Vector2(0f, 0.5f), new Vector2(4f, 150f));
            Accent(frame, new Vector2(1f, 0.5f), new Vector2(4f, 150f));

            var title = TacticalUI.Label("Title", frame, titleText, 64, TitleFont, Color.white, new Vector2(0.05f, 0.85f), new Vector2(0.95f, 0.955f), TMPro.TextAlignmentOptions.Center);
            title.fontStyle = TMPro.FontStyles.Bold;
            title.characterSpacing = 4f;
            title.enableAutoSizing = true;
            title.fontSizeMin = 36f;
            title.fontSizeMax = 64f;
            title.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
            title.overflowMode = TMPro.TextOverflowModes.Overflow;
            title.outlineWidth = 0.12f;
            title.outlineColor = new Color(0.02f, 0.08f, 0.12f, 0.95f);

            SectionLabel(frame, "ZONES", new Vector2(0.08f, 0.78f), new Vector2(0.92f, 0.83f));
            _zoneRoot = ZoneRow(frame, new Vector2(0.08f, 0.69f), new Vector2(0.92f, 0.775f));

            SectionLabel(frame, "ROUNDS", new Vector2(0.08f, 0.62f), new Vector2(0.92f, 0.67f));
            _roundRoot = ScrollList(frame, "Rounds", new Vector2(0.06f, 0.2f), new Vector2(0.94f, 0.615f));

            _play = MenuButton("Play", frame, "PLAY", new Vector2(0.08f, 0.055f), new Vector2(0.6f, 0.15f), Deploy, true, MenuArt.Play, 30f).GetComponent<UnityEngine.UI.Button>();
            MenuButton("Quit", frame, "QUIT", new Vector2(0.64f, 0.055f), new Vector2(0.92f, 0.15f), QuitGame, false, MenuArt.Exit, 22f);
        }

        static void SoftenBackground()
        {
            var cam = Camera.main;
            if (cam == null) return;
            var data = cam.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = true;
            data.requiresDepthTexture = true;

            var volumeObject = new GameObject("MenuBlur");
            var volume = volumeObject.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 50f;
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            volume.profile = profile;

            var dof = profile.Add<DepthOfField>();
            dof.active = true;
            dof.mode.Override(DepthOfFieldMode.Gaussian);
            dof.gaussianStart.Override(8f);
            dof.gaussianEnd.Override(36f);
            dof.gaussianMaxRadius.Override(0.5f);
            dof.highQualitySampling.Override(true);

            var bloom = profile.Add<Bloom>();
            bloom.intensity.Override(0f);
            var vignette = profile.Add<Vignette>();
            vignette.intensity.Override(0f);
            var tonemapping = profile.Add<Tonemapping>();
            tonemapping.mode.Override(TonemappingMode.None);
        }

        static UnityEngine.UI.Image Shape(Transform parent, string name, Sprite sprite, Color color, float pixelsPerUnit, float inset)
        {
            var image = TacticalUI.Box(name, parent, Vector2.zero, Vector2.one, color);
            image.sprite = sprite;
            image.type = UnityEngine.UI.Image.Type.Sliced;
            image.pixelsPerUnitMultiplier = pixelsPerUnit;
            image.rectTransform.offsetMin = new Vector2(inset, inset);
            image.rectTransform.offsetMax = new Vector2(-inset, -inset);
            image.raycastTarget = false;
            return image;
        }

        static void Accent(Transform parent, Vector2 anchor, Vector2 size)
        {
            var glow = TacticalUI.Box("AccentGlow", parent, anchor, anchor, new Color(0.3f, 0.85f, 1f, 0.55f));
            glow.sprite = SoftDotSprite();
            glow.rectTransform.sizeDelta = size + new Vector2(44f, 44f);
            var bar = TacticalUI.Box("Accent", parent, anchor, anchor, new Color(0.7f, 0.97f, 1f, 1f));
            bar.rectTransform.sizeDelta = size;
        }

        MenuChoice MenuButton(string name, Transform parent, string text, Vector2 min, Vector2 max, UnityEngine.Events.UnityAction callback, bool primary, Sprite icon, float fontSize)
        {
            var rect = TacticalUI.Rect(name, parent, min, max);
            float ppu = primary ? 0.8f : 1f;
            var glow = Shape(rect, "Glow", MenuArt.Glow, new Color(0.15f, 0.72f, 1f, 0.7f), ppu, -MenuArt.GlowPad / ppu);
            glow.gameObject.AddComponent<MenuGlowPulse>().BaseAlpha = 0.7f;
            var plate = Shape(rect, "Plate", MenuArt.Fill, Color.white, ppu, 0f);
            plate.raycastTarget = true;
            var edge = Shape(rect, "Edge", MenuArt.Stroke, Color.white, ppu, 0f);

            var button = rect.gameObject.AddComponent<UnityEngine.UI.Button>();
            button.targetGraphic = plate;
            var colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.18f, 1.18f, 1.18f, 1f);
            colors.pressedColor = new Color(0.75f, 0.8f, 0.85f, 1f);
            colors.selectedColor = Color.white;
            colors.disabledColor = new Color(0.45f, 0.5f, 0.55f, 0.6f);
            button.colors = colors;
            button.onClick.AddListener(UiClick.Play);
            if (callback != null) button.onClick.AddListener(callback);

            var label = TacticalUI.Label("Label", rect, text, fontSize, ButtonFont, Color.white, Vector2.zero, Vector2.one, TMPro.TextAlignmentOptions.Center);
            label.fontStyle = TMPro.FontStyles.Bold;
            label.characterSpacing = 2.5f;
            label.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
            label.overflowMode = TMPro.TextOverflowModes.Overflow;

            UnityEngine.UI.Image iconImage = null;
            if (icon != null)
            {
                float iconSize = Mathf.Round(fontSize * 1.3f);
                const float gap = 12f;
                float textWidth = label.GetPreferredValues(text).x;
                label.margin = new Vector4(iconSize + gap, 0f, 0f, 0f);
                iconImage = TacticalUI.Box("Icon", rect, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Color.white);
                iconImage.sprite = icon;
                iconImage.preserveAspect = true;
                iconImage.rectTransform.sizeDelta = new Vector2(iconSize, iconSize);
                iconImage.rectTransform.anchoredPosition = new Vector2(-(iconSize + gap + textWidth) * 0.5f + iconSize * 0.5f, 0f);
            }

            var choice = rect.gameObject.AddComponent<MenuChoice>();
            choice.Plate = plate;
            choice.Edge = edge;
            choice.Glow = glow;
            choice.Icon = iconImage;
            choice.Label = label;
            choice.IconSprite = icon;
            choice.Paint(primary);
            return choice;
        }

        TMPro.TMP_FontAsset TitleFont => _titleFont != null ? _titleFont : _font;
        TMPro.TMP_FontAsset ButtonFont => _buttonFont != null ? _buttonFont : _font;

        void SectionLabel(Transform parent, string text, Vector2 min, Vector2 max)
        {
            var label = TacticalUI.Label(text + "Field", parent, text, 22, TitleFont, Color.white, min, max);
            label.fontStyle = TMPro.FontStyles.Bold;
            label.characterSpacing = 3f;
        }

        RectTransform ZoneRow(Transform parent, Vector2 min, Vector2 max)
        {
            var row = TacticalUI.Rect("Zones", parent, min, max);
            var layout = row.gameObject.AddComponent<UnityEngine.UI.HorizontalLayoutGroup>();
            layout.spacing = 14f;
            layout.childAlignment = TextAnchor.MiddleCenter;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = true;
            return row;
        }

        RectTransform ScrollList(Transform parent, string name, Vector2 min, Vector2 max)
        {
            var panel = TacticalUI.Box(name, parent, min, max, new Color(0f, 0f, 0f, 0f));
            panel.raycastTarget = true;
            var scroll = panel.gameObject.AddComponent<UnityEngine.UI.ScrollRect>();
            scroll.horizontal = false;
            scroll.movementType = UnityEngine.UI.ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 35f;
            var viewport = TacticalUI.Rect("Viewport", panel.transform, Vector2.zero, Vector2.one);
            viewport.offsetMax = new Vector2(-18f, 0f);
            viewport.gameObject.AddComponent<UnityEngine.UI.RectMask2D>();
            var content = TacticalUI.Rect("Content",viewport,new Vector2(0f,1f),Vector2.one);
            content.pivot = new Vector2(0.5f,1f);
            content.anchoredPosition = Vector2.zero;
            content.sizeDelta = Vector2.zero;
            var layout = content.gameObject.AddComponent<UnityEngine.UI.VerticalLayoutGroup>();
            layout.padding = new RectOffset(20,20,16,16);
            layout.spacing = 10f;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            var fitter = content.gameObject.AddComponent<UnityEngine.UI.ContentSizeFitter>();
            fitter.verticalFit = UnityEngine.UI.ContentSizeFitter.FitMode.PreferredSize;
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.vertical = true;
            scroll.inertia = true;
            scroll.verticalScrollbar = RoundScrollbar(panel.transform);
            scroll.verticalScrollbarVisibility = UnityEngine.UI.ScrollRect.ScrollbarVisibility.Permanent;
            return content;
        }

        static UnityEngine.UI.Scrollbar RoundScrollbar(Transform parent)
        {
            var bar = TacticalUI.Rect("Scrollbar", parent, new Vector2(1f, 0f), new Vector2(1f, 1f));
            bar.pivot = new Vector2(1f, 0.5f);
            bar.sizeDelta = new Vector2(12f, -12f);
            bar.anchoredPosition = new Vector2(-2f, 0f);
            var track = TacticalUI.Box("Track", bar, Vector2.zero, Vector2.one, new Color(0.02f, 0.05f, 0.08f, 0.95f));
            track.sprite = MenuArt.Fill;
            track.type = UnityEngine.UI.Image.Type.Sliced;
            track.pixelsPerUnitMultiplier = 1.4f;
            var sliding = TacticalUI.Rect("Sliding Area", bar, Vector2.zero, Vector2.one);
            sliding.offsetMin = new Vector2(2f, 2f);
            sliding.offsetMax = new Vector2(-2f, -2f);
            var handle = TacticalUI.Box("Handle", sliding, Vector2.zero, Vector2.one, new Color(0.2f, 0.75f, 1f, 1f));
            handle.sprite = MenuArt.Fill;
            handle.type = UnityEngine.UI.Image.Type.Sliced;
            handle.pixelsPerUnitMultiplier = 1.6f;
            var scrollbar = bar.gameObject.AddComponent<UnityEngine.UI.Scrollbar>();
            scrollbar.handleRect = handle.rectTransform;
            scrollbar.targetGraphic = handle;
            scrollbar.direction = UnityEngine.UI.Scrollbar.Direction.BottomToTop;
            var colors = scrollbar.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(0.75f, 0.95f, 1f, 1f);
            colors.pressedColor = new Color(0.55f, 0.85f, 1f, 1f);
            scrollbar.colors = colors;
            return scrollbar;
        }

        static void EnsureCatalogScenesInBuild()
        {
            // Round scenes ship via Addressables (see BuildSizeOptimizer / RoundTools).
            // Keeping them out of Editor Build Settings is what shrinks data.unity3d.
        }

        static bool CanPlay(RoundEntry entry)
        {
            if (entry == null) return false;
            if (!string.IsNullOrEmpty(entry.sceneName) && SceneLoad.IsAvailable(entry.sceneName)) return true;
            if (!string.IsNullOrEmpty(entry.scenePath) && SceneLoad.IsAvailable(entry.scenePath)) return true;
            return false;
        }

        public void RefreshRoundButtons()
        {
            Clear(_zoneRoot);
            if (catalog == null) { _play.interactable = false; return; }
            var zones = catalog.GetZones();
            for (int i = 0; i < zones.Count; i++)
            {
                string id = zones[i];
                var choice = MenuButton(id, _zoneRoot, id.ToUpperInvariant(), Vector2.zero, Vector2.one, () => SelectZone(id), false, MenuArt.Target, 22f);
                var slot = choice.gameObject.AddComponent<UnityEngine.UI.LayoutElement>();
                slot.flexibleWidth = 1f;
                slot.minHeight = 56f;
            }
            SelectZone(zones.Count > 0 ? zones[0] : "Zone 1");
        }

        public void SelectZone(string zoneId)
        {
            _selectedRound = null;
            Clear(_roundRoot);
            var rounds = catalog != null ? catalog.GetRounds(zoneId) : new System.Collections.Generic.List<RoundEntry>();
            foreach (var round in rounds)
            {
                var entry = round;
                bool available = CanPlay(entry);
                var choice = MenuButton(entry.scenePath, _roundRoot, entry.displayName.ToUpperInvariant(), Vector2.zero, Vector2.one, () => SelectRound(entry), false, MenuArt.Play, 20f);
                choice.GetComponent<UnityEngine.UI.Button>().interactable = available;
                choice.gameObject.AddComponent<UnityEngine.UI.LayoutElement>().preferredHeight = 50f;
            }
            UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate(_roundRoot);
            var scroll = _roundRoot.GetComponentInParent<UnityEngine.UI.ScrollRect>();
            if (scroll != null) scroll.verticalNormalizedPosition = 1f;
            PaintSelection(_zoneRoot, zoneId);
            PaintSelection(_roundRoot, null);
            _play.interactable = false;
            foreach (var round in rounds)
            {
                if (CanPlay(round)) { SelectRound(round); break; }
            }
        }

        public void SelectRound(RoundEntry round)
        {
            _selectedRound = round;
            bool available = CanPlay(round);
            _play.interactable = available;
            PaintSelection(_roundRoot, round.scenePath);
        }

        static void PaintSelection(Transform root, string selectedName)
        {
            foreach (Transform child in root)
            {
                var choice = child.GetComponent<MenuChoice>();
                if (choice != null) choice.Paint(child.name == selectedName);
            }
        }

        void Deploy()
        {
            if (_departing || _selectedRound == null) return;
            _departing = true;
            _play.interactable = false;
            string scene = string.IsNullOrEmpty(_selectedRound.sceneName) ? _selectedRound.scenePath : _selectedRound.sceneName;
            SceneFader.Ensure().FadeToScene(scene);
        }

        static void Clear(Transform root)
        {
            for (int i = root.childCount-1; i >= 0; i--)
            {
                root.GetChild(i).gameObject.SetActive(false);
                Object.Destroy(root.GetChild(i).gameObject);
            }
        }

        static void QuitGame()
        {
            Application.Quit();
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#endif
        }
    }

    /// <summary>Faint glass grid with bright packets traveling along the lines.</summary>
    public class MenuCombatGlow : MonoBehaviour
    {
        struct Packet
        {
            public RectTransform Rect;
            public CanvasGroup Group;
            public bool Horizontal;
            public float Line;
            public float Speed;
            public float Phase;
            public bool Reverse;
        }

        static readonly float[] Lines = { 0.125f, 0.25f, 0.375f, 0.5f, 0.625f, 0.75f, 0.875f };
        Packet[] m_Packets;

        void Awake()
        {
            var dot = MainMenuController.SoftDotSprite();
            m_Packets = new Packet[16];
            for (int i = 0; i < m_Packets.Length; i++)
            {
                bool horizontal = i % 2 == 0;
                var rect = TacticalUI.Rect("GridPacket" + i, transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f));
                rect.pivot = new Vector2(0.5f, 0.5f);
                rect.sizeDelta = horizontal ? new Vector2(42f, 7f) : new Vector2(7f, 42f);
                var glow = TacticalUI.Box("Glow", rect, Vector2.zero, Vector2.one, new Color(0.35f, 0.9f, 1f, 0.45f));
                glow.sprite = dot;
                var core = TacticalUI.Box("Core", rect, new Vector2(0.28f, 0.28f), new Vector2(0.72f, 0.72f), new Color(0.92f, 1f, 1f, 1f));
                core.sprite = dot;
                var group = rect.gameObject.AddComponent<CanvasGroup>();
                group.blocksRaycasts = false;
                group.interactable = false;
                m_Packets[i] = new Packet
                {
                    Rect = rect,
                    Group = group,
                    Horizontal = horizontal,
                    Line = Lines[i % Lines.Length],
                    Speed = Random.Range(0.07f, 0.16f),
                    Phase = Random.value,
                    Reverse = i % 4 == 0
                };
            }
        }

        void Update()
        {
            if (m_Packets == null) return;
            float time = Time.unscaledTime;
            for (int i = 0; i < m_Packets.Length; i++)
            {
                var packet = m_Packets[i];
                float t = Mathf.Repeat(packet.Phase + time * packet.Speed, 1f);
                if (packet.Reverse) t = 1f - t;
                float along = t;
                var point = packet.Horizontal ? new Vector2(along, packet.Line) : new Vector2(packet.Line, along);
                packet.Rect.anchorMin = point;
                packet.Rect.anchorMax = point;
                packet.Group.alpha = Mathf.Sin(t * Mathf.PI);
            }
        }
    }
}

