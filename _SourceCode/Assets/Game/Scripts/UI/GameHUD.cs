using System.Collections;
using UnityEngine;

namespace FPSGame
{
    public class GameHUD : MonoBehaviour
    {
        public Color healthHighColor = new Color(0.2f,0.88f,1f);
        public Color healthLowColor = new Color(1f,0.25f,0.22f);
        [SerializeField] private TMPro.TMP_FontAsset _font;
        [SerializeField] private GameObject _playerDamageEffect;
        [SerializeField] float _missionFadeInSeconds = 0.7f;
        [SerializeField] float _missionFadeOutSeconds = 0.7f;
        GameManager _game;
        PlayerController _player;

        UnityEngine.UI.Image _healthFill, _damageVignette, _damageFlash, _damagePulse, _crosshair;
        RectTransform _healthClip;
        TMPro.TextMeshProUGUI _killsText, _timerText;
        GameObject _playHud, _results, _mission;
        CanvasGroup _missionGroup;
        TMPro.TextMeshProUGUI _resultTitle, _resultStats;
        TMPro.TextMeshProUGUI _missionTitle, _missionBody;
        UnityEngine.UI.Button _continue;
        Coroutine _missionRoutine;
        float _nextRefresh;
        float _hitFade = 2.4f;

        // Boss remaining-hits bar (green).
        static readonly Color BossBarGreen = new Color(0.22f, 0.92f, 0.38f, 1f);
        static readonly Color BossBarEdge = new Color(0.35f, 1f, 0.45f, 0.95f);
        const float BossBarDrainSpeed = 1.35f;
        GameObject _bossBarRoot;
        RectTransform _bossHealthClip;
        UnityEngine.UI.Image _bossHealthFill;
        TMPro.TextMeshProUGUI _bossHitsText;
        EnemyAI _trackedBoss;
        Health _trackedBossHealth;
        float _bossBarDisplay;
        float _bossBarTarget;
        bool _bossBarHiding;

        void Start()
        {
            _game = GameManager.Instance;
            if (_game == null) { enabled = false; return; }
            _player = _game.player;
            BuildUI();
            if (_player != null)
            {
                _player.Health.Changed += OnHealthChanged;
                _player.Health.Damaged += OnDamaged;
                RefreshHealth();
            }
            _game.Victory += ShowResults;
            _game.GameOver += ShowResults;
            _game.MissionBriefingBegan += ShowMission;
            _game.MissionBriefingEnded += OnMissionBriefingEnded;
            _game.BossSpawned += OnBossSpawned;
            if (_game.Boss != null) OnBossSpawned(_game.Boss);
            else SetBossBarVisible(false);
            if (_game.IsMissionBriefing) ShowMission();
        }

        void OnDestroy()
        {
            if (_missionRoutine != null) StopCoroutine(_missionRoutine);
            UnbindBossHealth();
            if (_player != null && _player.Health != null)
            {
                _player.Health.Changed -= OnHealthChanged;
                _player.Health.Damaged -= OnDamaged;
            }
            if (_game != null)
            {
                _game.Victory -= ShowResults;
                _game.GameOver -= ShowResults;
                _game.MissionBriefingBegan -= ShowMission;
                _game.MissionBriefingEnded -= OnMissionBriefingEnded;
                _game.BossSpawned -= OnBossSpawned;
            }
        }

        void OnHealthChanged(Health health) => RefreshHealth();
        void OnDamaged(Health health, float damage)
        {
            float intensity = Mathf.Clamp01(damage / Mathf.Max(8f, health.Max * 0.35f));
            float vignette = Mathf.Lerp(0.42f, 0.82f, intensity);
            float flash = Mathf.Lerp(0.12f, 0.28f, intensity);
            float pulse = Mathf.Lerp(0.22f, 0.48f, intensity);
            _hitFade = Mathf.Lerp(1.8f, 1.1f, intensity);
            _damageVignette.color = new Color(0.72f, 0.02f, 0.02f, vignette);
            _damageFlash.color = new Color(1f, 0.18f, 0.1f, flash);
            _damagePulse.color = new Color(0.95f, 0.08f, 0.05f, pulse);
            _damagePulse.rectTransform.localScale = Vector3.one * Mathf.Lerp(1.05f, 1.35f, intensity);
            _crosshair.color = new Color(1f, 0.35f, 0.28f, 1f);
            TriggerDamageEffect();
        }

        void TriggerDamageEffect()
        {
            if (_playerDamageEffect == null) return;
            _playerDamageEffect.SetActive(true);
            foreach (var ps in _playerDamageEffect.GetComponentsInChildren<ParticleSystem>(true))
            {
                ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                ps.Play(true);
            }
        }

        void Update()
        {
            if (_game == null) return;
            FadeHitLayer(_damageVignette, _hitFade);
            FadeHitLayer(_damageFlash, _hitFade * 1.6f);
            FadeHitLayer(_damagePulse, _hitFade * 1.25f);
            if (_damagePulse.color.a > 0.01f)
                _damagePulse.rectTransform.localScale = Vector3.Lerp(
                    _damagePulse.rectTransform.localScale, Vector3.one * 1.55f, Time.unscaledDeltaTime * 2.2f);
            _crosshair.enabled = _game.IsCombatActive && !Cursor.visible;
            var mouse = UnityEngine.InputSystem.Mouse.current;
            if (mouse != null) _crosshair.rectTransform.position = mouse.position.ReadValue();
            var aimColor = _player != null && _player.IsExposed ? TacticalUI.Cyan : TacticalUI.Muted;
            _crosshair.color = Color.Lerp(_crosshair.color, aimColor, Time.unscaledDeltaTime * 6f);
            TickBossBar();
            if (Time.unscaledTime < _nextRefresh) return;
            _nextRefresh = Time.unscaledTime + 0.1f;
            _killsText.SetText("{0:0}", _game.Kills);
            int elapsed = Mathf.FloorToInt(_game.RoundDuration);
            _timerText.text = (elapsed / 60) + ":" + (elapsed % 60).ToString("00");
        }

        static void FadeHitLayer(UnityEngine.UI.Image image, float speed)
        {
            if (image == null) return;
            var color = image.color;
            color.a = Mathf.MoveTowards(color.a, 0f, Time.unscaledDeltaTime * speed);
            image.color = color;
        }

        void RefreshHealth()
        {
            if (_healthFill == null || _healthClip == null || _player == null) return;
            float value = Mathf.Clamp01(_player.Health.Normalized);
            bool show = value > 0.004f;
            _healthFill.enabled = show;
            _healthClip.anchorMax = new Vector2(Mathf.Max(value, 0.004f), 1f);
            _healthFill.rectTransform.anchorMin = Vector2.zero;
            _healthFill.rectTransform.anchorMax = new Vector2(show ? 1f / Mathf.Max(value, 0.004f) : 1f, 1f);
        }

        void OnBossSpawned(EnemyAI boss)
        {
            if (boss == null || !boss.isBoss) return;
            BindBossHealth(boss);
            _bossBarHiding = false;
            float value = _trackedBossHealth != null ? Mathf.Clamp01(_trackedBossHealth.Normalized) : 1f;
            _bossBarDisplay = value;
            _bossBarTarget = value;
            SetBossBarVisible(true);
            RefreshBossHitsText();
            ApplyBossBarFill(_bossBarDisplay);
        }

        void BindBossHealth(EnemyAI boss)
        {
            UnbindBossHealth();
            _trackedBoss = boss;
            _trackedBossHealth = boss.Health;
            if (_trackedBossHealth != null)
            {
                _trackedBossHealth.Changed += OnBossHealthChanged;
                _trackedBossHealth.Died += OnBossHealthDied;
            }
            boss.Died += OnTrackedBossDied;
        }

        void UnbindBossHealth()
        {
            if (_trackedBossHealth != null)
            {
                _trackedBossHealth.Changed -= OnBossHealthChanged;
                _trackedBossHealth.Died -= OnBossHealthDied;
            }
            if (_trackedBoss != null)
                _trackedBoss.Died -= OnTrackedBossDied;
            _trackedBoss = null;
            _trackedBossHealth = null;
        }

        void OnBossHealthChanged(Health _)
        {
            SyncBossBarTarget();
            RefreshBossHitsText();
        }

        void OnBossHealthDied(Health _)
        {
            _bossBarTarget = 0f;
            _bossBarHiding = true;
            RefreshBossHitsText();
        }

        void OnTrackedBossDied(EnemyAI _)
        {
            _bossBarTarget = 0f;
            _bossBarHiding = true;
            RefreshBossHitsText();
            UnbindBossHealth();
        }

        void SetBossBarVisible(bool visible)
        {
            if (_bossBarRoot != null) _bossBarRoot.SetActive(visible);
            if (!visible) _bossBarHiding = false;
        }

        void SyncBossBarTarget()
        {
            if (_trackedBossHealth == null || _trackedBossHealth.IsDead)
            {
                _bossBarTarget = 0f;
                return;
            }
            _bossBarTarget = Mathf.Clamp01(_trackedBossHealth.Normalized);
        }

        void RefreshBossHitsText()
        {
            if (_bossHitsText == null) return;
            if (_trackedBossHealth == null || _trackedBossHealth.IsDead)
            {
                _bossHitsText.text = "0";
                return;
            }
            int remaining = Mathf.Max(0, Mathf.CeilToInt(_trackedBossHealth.Current));
            int maxHits = Mathf.Max(1, Mathf.CeilToInt(_trackedBossHealth.Max));
            _bossHitsText.text = remaining + " / " + maxHits;
        }

        void TickBossBar()
        {
            if (_bossBarRoot == null || !_bossBarRoot.activeSelf) return;
            if (!Mathf.Approximately(_bossBarDisplay, _bossBarTarget))
            {
                _bossBarDisplay = Mathf.MoveTowards(
                    _bossBarDisplay, _bossBarTarget, BossBarDrainSpeed * Time.unscaledDeltaTime);
                ApplyBossBarFill(_bossBarDisplay);
            }
            if (_bossBarHiding && _bossBarDisplay <= 0.004f)
                SetBossBarVisible(false);
        }

        void ApplyBossBarFill(float value)
        {
            if (_bossHealthFill == null || _bossHealthClip == null) return;
            value = Mathf.Clamp01(value);
            bool show = value > 0.004f;
            _bossHealthFill.enabled = show;
            _bossHealthClip.anchorMax = new Vector2(Mathf.Max(value, 0.004f), 1f);
            _bossHealthFill.rectTransform.anchorMin = Vector2.zero;
            _bossHealthFill.rectTransform.anchorMax = new Vector2(show ? 1f / Mathf.Max(value, 0.004f) : 1f, 1f);
        }

        void BuildUI()
        {
            var root = TacticalUI.Canvas(transform, "HUD Canvas");
            var hud = TacticalUI.Rect("PlayHud", root, Vector2.zero, Vector2.one);
            _playHud = hud.gameObject;
            var round = _game.CurrentRound;
            SplitRoundName(round != null ? round.displayName : "Round", out string roundCaption, out string roundIndex);
            var title = Plaque(hud, "RoundTitle", new Vector2(0.47f, 0.912f), new Vector2(0.53f, 0.972f), new Color(0.45f, 0.9f, 1f, 0.95f));
            if (!string.IsNullOrEmpty(roundIndex))
            {
                var chip = Sliced(title, "Index", MenuArt.Fill, new Color(0.12f, 0.62f, 1f, 1f), new Vector2(0.12f, 0.14f), new Vector2(0.88f, 0.86f), 1.3f);
                var index = TacticalUI.Label("IndexValue", chip.transform, roundIndex, 26, _font, new Color(0.02f, 0.06f, 0.1f), Vector2.zero, Vector2.one, TMPro.TextAlignmentOptions.Center);
                index.fontStyle = TMPro.FontStyles.Bold;
                index.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
            }
            else
            {
                var roundLabel = TacticalUI.Label("Objective", title, roundCaption, 20, _font, Color.white, new Vector2(0.1f, 0.12f), new Vector2(0.9f, 0.88f), TMPro.TextAlignmentOptions.Center);
                roundLabel.fontStyle = TMPro.FontStyles.Bold;
                roundLabel.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
            }

            var kills = Plaque(hud, "Kills", new Vector2(0.8f, 0.912f), new Vector2(0.975f, 0.972f), new Color(0.45f, 0.9f, 1f, 0.95f));
            var killIcon = TacticalUI.Box("KillIcon", kills, new Vector2(0.04f, 0.18f), new Vector2(0.18f, 0.82f), TacticalUI.Cyan);
            killIcon.sprite = MenuArt.Target;
            killIcon.preserveAspect = true;
            _killsText = TacticalUI.Label("KillsValue", kills, "0", 26, _font, Color.white, new Vector2(0.18f, 0.08f), new Vector2(0.46f, 0.92f), TMPro.TextAlignmentOptions.Center);
            _killsText.fontStyle = TMPro.FontStyles.Bold;
            _killsText.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
            var divider = TacticalUI.Box("Divider", kills, new Vector2(0.48f, 0.22f), new Vector2(0.492f, 0.78f), new Color(0.45f, 0.9f, 1f, 0.45f));
            divider.raycastTarget = false;
            _timerText = TacticalUI.Label("Timer", kills, "0:00", 22, _font, TacticalUI.Cyan, new Vector2(0.5f, 0.08f), new Vector2(0.97f, 0.92f), TMPro.TextAlignmentOptions.Center);
            _timerText.fontStyle = TMPro.FontStyles.Bold;
            _timerText.textWrappingMode = TMPro.TextWrappingModes.NoWrap;

            var health = Plaque(hud, "PlayerStatus", new Vector2(0.025f, 0.912f), new Vector2(0.2f, 0.972f), new Color(0.45f, 0.9f, 1f, 0.95f));
            _healthClip = TacticalUI.Rect("HealthClip", health, Vector2.zero, Vector2.one);
            _healthClip.offsetMin = new Vector2(22f, 10f);
            _healthClip.offsetMax = new Vector2(-22f, -10f);
            _healthClip.SetSiblingIndex(2);
            _healthClip.gameObject.AddComponent<UnityEngine.UI.RectMask2D>();
            _healthFill = TacticalUI.Box("HealthFill", _healthClip, Vector2.zero, Vector2.one, Color.white);
            _healthFill.sprite = HudArt.Gradient;

            // Green boss remaining-hits bar (top center). Hidden until the boss spawns.
            var bossPlaque = Plaque(hud, "BossStatus", new Vector2(0.28f, 0.835f), new Vector2(0.72f, 0.895f), BossBarEdge);
            _bossBarRoot = bossPlaque.gameObject;
            _bossHealthClip = TacticalUI.Rect("BossHealthClip", bossPlaque, Vector2.zero, Vector2.one);
            _bossHealthClip.offsetMin = new Vector2(22f, 10f);
            _bossHealthClip.offsetMax = new Vector2(-78f, -10f);
            _bossHealthClip.SetSiblingIndex(2);
            _bossHealthClip.gameObject.AddComponent<UnityEngine.UI.RectMask2D>();
            _bossHealthFill = TacticalUI.Box("BossHealthFill", _bossHealthClip, Vector2.zero, Vector2.one, BossBarGreen);
            _bossHealthFill.sprite = HudArt.Gradient;
            _bossHealthFill.color = BossBarGreen;
            _bossHitsText = TacticalUI.Label("BossHits", bossPlaque, "0 / 0", 18, _font, Color.white,
                new Vector2(0.82f, 0.1f), new Vector2(0.98f, 0.9f), TMPro.TextAlignmentOptions.Center);
            _bossHitsText.fontStyle = TMPro.FontStyles.Bold;
            _bossHitsText.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
            SetBossBarVisible(false);

            _crosshair = TacticalUI.Box("Crosshair", hud, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), TacticalUI.Cyan);
            _crosshair.rectTransform.sizeDelta = new Vector2(5f, 5f);
            foreach (var position in new[] { new Vector2(0f, 13f), new Vector2(0f, -13f), new Vector2(13f, 0f), new Vector2(-13f, 0f) })
            {
                var tick = TacticalUI.Box("Tick", _crosshair.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), TacticalUI.Cyan);
                tick.rectTransform.anchoredPosition = position;
                tick.rectTransform.sizeDelta = position.x == 0f ? new Vector2(2f, 9f) : new Vector2(9f, 2f);
            }
            _damageVignette = TacticalUI.Box("DamageVignette", hud, Vector2.zero, Vector2.one, new Color(0.7f, 0f, 0f, 0f));
            _damageVignette.sprite = HudArt.DamageVignette;
            _damageVignette.type = UnityEngine.UI.Image.Type.Simple;
            _damageVignette.preserveAspect = false;
            _damageVignette.raycastTarget = false;

            _damageFlash = TacticalUI.Box("DamageFlash", hud, Vector2.zero, Vector2.one, new Color(1f, 0.15f, 0.08f, 0f));
            _damageFlash.raycastTarget = false;

            _damagePulse = TacticalUI.Box("DamagePulse", hud, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Color(1f, 0.1f, 0.05f, 0f));
            _damagePulse.sprite = MainMenuController.SoftDotSprite();
            _damagePulse.rectTransform.sizeDelta = new Vector2(920f, 920f);
            _damagePulse.raycastTarget = false;
            BuildResults();
            BuildMission();
        }

        static void SplitRoundName(string display, out string caption, out string index)
        {
            caption = string.IsNullOrEmpty(display) ? "ROUND" : display.ToUpperInvariant();
            index = "";
            int space = caption.LastIndexOf(' ');
            if (space <= 0) return;
            string tail = caption.Substring(space + 1);
            if (tail.Length == 0 || tail.Length > 3) return;
            for (int i = 0; i < tail.Length; i++)
                if (!char.IsDigit(tail[i])) return;
            index = tail;
            caption = caption.Substring(0, space);
        }

        static RectTransform Plaque(Transform parent, string name, Vector2 min, Vector2 max, Color edge, bool glow = true)
        {
            var rect = TacticalUI.Rect(name, parent, min, max);
            if (glow)
            {
                var halo = Sliced(rect, "Glow", MenuArt.Glow, new Color(edge.r, edge.g, edge.b, 0.28f), Vector2.zero, Vector2.one, 0.5f);
                halo.rectTransform.offsetMin = new Vector2(-12f, -12f);
                halo.rectTransform.offsetMax = new Vector2(12f, 12f);
            }
            Sliced(rect, "Body", MenuArt.Fill, new Color(0.012f, 0.03f, 0.05f, 0.94f), Vector2.zero, Vector2.one, 0.75f);
            Sliced(rect, "Edge", MenuArt.Stroke, edge, Vector2.zero, Vector2.one, 0.75f);
            return rect;
        }

        static UnityEngine.UI.Image Sliced(Transform parent, string name, Sprite sprite, Color color, Vector2 min, Vector2 max, float pixelsPerUnit)
        {
            var image = TacticalUI.Box(name, parent, min, max, color);
            image.sprite = sprite;
            image.type = UnityEngine.UI.Image.Type.Sliced;
            image.pixelsPerUnitMultiplier = pixelsPerUnit;
            return image;
        }

        void BuildResults()
        {
            var root = TacticalUI.Canvas(transform, "Result Canvas");
            var canvas = root.GetComponent<Canvas>();
            canvas.overrideSorting = true;
            canvas.sortingOrder = 100;
            _results = TacticalUI.Box("ScorePanel", root, Vector2.zero, Vector2.one, new Color(0.01f, 0.02f, 0.03f, 0.18f)).gameObject;
            _results.GetComponent<UnityEngine.UI.Image>().raycastTarget = true;
            var card = TacticalUI.Rect("ResultCard", _results.transform, new Vector2(0.3f, 0.24f), new Vector2(0.7f, 0.76f));
            const float framePpu = 0.6f;
            var frameGlow = Sliced(card, "FrameGlow", MenuArt.Glow, new Color(0.15f, 0.7f, 1f, 0.75f), Vector2.zero, Vector2.one, framePpu);
            frameGlow.rectTransform.offsetMin = new Vector2(-MenuArt.GlowPad / framePpu, -MenuArt.GlowPad / framePpu);
            frameGlow.rectTransform.offsetMax = new Vector2(MenuArt.GlowPad / framePpu, MenuArt.GlowPad / framePpu);
            frameGlow.gameObject.AddComponent<MenuGlowPulse>().BaseAlpha = 0.75f;
            var body = Sliced(card, "FrameBody", MenuArt.Fill, new Color(0.012f, 0.03f, 0.05f, 0.88f), Vector2.zero, Vector2.one, framePpu);
            body.raycastTarget = true;
            Sliced(card, "FrameEdge", MenuArt.Stroke, new Color(0.35f, 0.85f, 1f, 0.95f), Vector2.zero, Vector2.one, framePpu);
            var inner = Sliced(card, "FrameInner", MenuArt.Stroke, new Color(0.35f, 0.85f, 1f, 0.22f), Vector2.zero, Vector2.one, 0.8f);
            inner.rectTransform.offsetMin = new Vector2(12f, 12f);
            inner.rectTransform.offsetMax = new Vector2(-12f, -12f);
            Accent(card, new Vector2(0.5f, 1f), new Vector2(220f, 4f));
            Accent(card, new Vector2(0.5f, 0f), new Vector2(150f, 4f));
            Accent(card, new Vector2(0f, 0.5f), new Vector2(4f, 90f));
            Accent(card, new Vector2(1f, 0.5f), new Vector2(4f, 90f));

            _resultTitle = TacticalUI.Label("Result", card, "ROUND COMPLETE", 40, _font, Color.white, new Vector2(0.08f, 0.72f), new Vector2(0.92f, 0.88f), TMPro.TextAlignmentOptions.Center);
            _resultTitle.fontStyle = TMPro.FontStyles.Bold;
            _resultTitle.characterSpacing = 1.5f;
            _resultTitle.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
            _resultTitle.outlineWidth = 0.16f;
            _resultTitle.outlineColor = new Color(0.02f, 0.03f, 0.05f, 1f);

            var separator = TacticalUI.Box("Separator", card, new Vector2(0.18f, 0.668f), new Vector2(0.82f, 0.676f), new Color(0.55f, 0.92f, 1f, 0.9f));
            separator.raycastTarget = false;

            var tally = Plaque(card, "ResultKills", new Vector2(0.18f, 0.44f), new Vector2(0.82f, 0.60f), new Color(0.45f, 0.9f, 1f, 0.95f), false);
            var tallyIcon = TacticalUI.Box("KillIcon", tally, new Vector2(0.08f, 0.18f), new Vector2(0.24f, 0.82f), TacticalUI.Cyan);
            tallyIcon.sprite = MenuArt.Target;
            tallyIcon.preserveAspect = true;
            _resultStats = TacticalUI.Label("ScoreBreakdown", tally, "KILLS  0", 26, _font, Color.white, new Vector2(0.26f, 0.1f), new Vector2(0.94f, 0.9f), TMPro.TextAlignmentOptions.Center);
            _resultStats.fontStyle = TMPro.FontStyles.Bold;
            _resultStats.characterSpacing = 2f;
            _resultStats.textWrappingMode = TMPro.TextWrappingModes.NoWrap;

            var underKills = TacticalUI.Box("KillSeparator", card, new Vector2(0.18f, 0.352f), new Vector2(0.82f, 0.360f), new Color(0.55f, 0.92f, 1f, 0.9f));
            underKills.raycastTarget = false;

            _continue = ResultButton(card, "Continue", "NEXT ROUND", new Vector2(0.08f, 0.12f), new Vector2(0.48f, 0.28f), () => _game.ContinueRound(), true);
            ResultButton(card, "MainMenu", "MAIN MENU", new Vector2(0.52f, 0.12f), new Vector2(0.92f, 0.28f), () => _game.ReturnToMainMenu(), false);
            _results.SetActive(false);
        }

        void BuildMission()
        {
            var root = TacticalUI.Canvas(transform, "Mission Canvas");
            var canvas = root.GetComponent<Canvas>();
            canvas.overrideSorting = true;
            canvas.sortingOrder = 90;
            _mission = TacticalUI.Box("MissionPanel", root, Vector2.zero, Vector2.one, new Color(0.01f, 0.02f, 0.03f, 0.55f)).gameObject;
            _mission.GetComponent<UnityEngine.UI.Image>().raycastTarget = false;
            _missionGroup = _mission.GetComponent<CanvasGroup>();
            if (_missionGroup == null) _missionGroup = _mission.AddComponent<CanvasGroup>();
            _missionGroup.alpha = 0f;
            _missionGroup.blocksRaycasts = false;
            _missionGroup.interactable = false;

            var card = TacticalUI.Rect("MissionCard", _mission.transform, new Vector2(0.24f, 0.28f), new Vector2(0.76f, 0.72f));
            const float framePpu = 0.6f;
            var frameGlow = Sliced(card, "FrameGlow", MenuArt.Glow, new Color(0.15f, 0.7f, 1f, 0.75f), Vector2.zero, Vector2.one, framePpu);
            frameGlow.rectTransform.offsetMin = new Vector2(-MenuArt.GlowPad / framePpu, -MenuArt.GlowPad / framePpu);
            frameGlow.rectTransform.offsetMax = new Vector2(MenuArt.GlowPad / framePpu, MenuArt.GlowPad / framePpu);
            frameGlow.raycastTarget = false;
            frameGlow.gameObject.AddComponent<MenuGlowPulse>().BaseAlpha = 0.75f;
            var body = Sliced(card, "FrameBody", MenuArt.Fill, new Color(0.012f, 0.03f, 0.05f, 0.92f), Vector2.zero, Vector2.one, framePpu);
            body.raycastTarget = false;
            var edge = Sliced(card, "FrameEdge", MenuArt.Stroke, new Color(0.35f, 0.85f, 1f, 0.95f), Vector2.zero, Vector2.one, framePpu);
            edge.raycastTarget = false;
            var inner = Sliced(card, "FrameInner", MenuArt.Stroke, new Color(0.35f, 0.85f, 1f, 0.22f), Vector2.zero, Vector2.one, 0.8f);
            inner.rectTransform.offsetMin = new Vector2(12f, 12f);
            inner.rectTransform.offsetMax = new Vector2(-12f, -12f);
            inner.raycastTarget = false;
            Accent(card, new Vector2(0.5f, 1f), new Vector2(220f, 4f));
            Accent(card, new Vector2(0.5f, 0f), new Vector2(150f, 4f));

            _missionTitle = TacticalUI.Label("MissionTitle", card, "MISSION 1-1", 36, _font, Color.white, new Vector2(0.08f, 0.54f), new Vector2(0.92f, 0.78f), TMPro.TextAlignmentOptions.Center);
            _missionTitle.fontStyle = TMPro.FontStyles.Bold;
            _missionTitle.characterSpacing = 1.5f;
            _missionTitle.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
            _missionTitle.outlineWidth = 0.16f;
            _missionTitle.outlineColor = new Color(0.02f, 0.03f, 0.05f, 1f);
            _missionTitle.raycastTarget = false;

            var separator = TacticalUI.Box("MissionSeparator", card, new Vector2(0.18f, 0.48f), new Vector2(0.82f, 0.490f), new Color(0.55f, 0.92f, 1f, 0.9f));
            separator.raycastTarget = false;

            _missionBody = TacticalUI.Label("MissionBody", card, "Survive the assault. Defeat the commander.", 22, _font, new Color(0.82f, 0.9f, 0.95f, 1f), new Vector2(0.12f, 0.14f), new Vector2(0.88f, 0.44f), TMPro.TextAlignmentOptions.Center);
            _missionBody.textWrappingMode = TMPro.TextWrappingModes.Normal;
            _missionBody.lineSpacing = 8f;
            _missionBody.raycastTarget = false;
            _mission.SetActive(false);
        }

        void ShowMission()
        {
            if (_mission == null || _game == null) return;
            var round = _game.CurrentRound;
            string body = round != null && !string.IsNullOrWhiteSpace(round.description)
                ? round.description
                : "Survive the assault. Defeat the commander.";

            _missionTitle.text = FormatMissionCode(round, _game.catalog);
            _missionBody.text = body;
            if (_playHud != null) _playHud.SetActive(false);
            if (_results != null) _results.SetActive(false);
            if (_missionRoutine != null) StopCoroutine(_missionRoutine);
            _missionRoutine = StartCoroutine(MissionBriefingSequence());
        }

        static string FormatMissionCode(RoundEntry round, RoundCatalog catalog)
        {
            int zoneNumber = 1;
            int roundNumber = 1;
            if (round != null && catalog != null)
            {
                var zones = catalog.GetZones();
                int zoneIndex = zones.FindIndex(z => RoundCatalog.NormalizeZone(z) == RoundCatalog.NormalizeZone(round.zoneId));
                if (zoneIndex >= 0) zoneNumber = zoneIndex + 1;
                else if (TryParseTrailingNumber(round.zoneId, out int parsedZone)) zoneNumber = parsedZone;

                var rounds = catalog.GetRounds(round.zoneId);
                int roundIndex = rounds.FindIndex(r => r != null && r.MatchesPath(round.scenePath));
                if (roundIndex >= 0) roundNumber = roundIndex + 1;
                else if (TryParseTrailingNumber(round.displayName, out int parsedRound)) roundNumber = parsedRound;
            }
            return "MISSION " + zoneNumber + "-" + roundNumber;
        }

        static bool TryParseTrailingNumber(string text, out int value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            int end = text.Length - 1;
            while (end >= 0 && char.IsWhiteSpace(text[end])) end--;
            int start = end;
            while (start >= 0 && char.IsDigit(text[start])) start--;
            start++;
            if (start > end) return false;
            return int.TryParse(text.Substring(start, end - start + 1), out value) && value > 0;
        }

        void OnMissionBriefingEnded()
        {
            if (_missionRoutine != null)
            {
                StopCoroutine(_missionRoutine);
                _missionRoutine = null;
            }
            if (_missionGroup != null) _missionGroup.alpha = 0f;
            if (_mission != null) _mission.SetActive(false);
            if (_playHud != null && _game != null && !_game.IsGameOver) _playHud.SetActive(true);
        }

        IEnumerator MissionBriefingSequence()
        {
            _mission.SetActive(true);
            if (_missionGroup == null) _missionGroup = _mission.GetComponent<CanvasGroup>() ?? _mission.AddComponent<CanvasGroup>();
            _missionGroup.alpha = 0f;

            float fadeIn = Mathf.Max(0.05f, _missionFadeInSeconds);
            float fadeOut = Mathf.Max(0.05f, _missionFadeOutSeconds);
            float total = _game != null ? _game.MissionBriefingSeconds : 5f;
            float hold = Mathf.Max(0.2f, total - fadeIn - fadeOut);

            yield return FadeMission(0f, 1f, fadeIn);
            yield return new WaitForSecondsRealtime(hold);
            yield return FadeMission(1f, 0f, fadeOut);

            _missionRoutine = null;
            if (_game != null && _game.IsMissionBriefing) _game.AcceptMission();
            else OnMissionBriefingEnded();
        }

        IEnumerator FadeMission(float from, float to, float duration)
        {
            if (_missionGroup == null) yield break;
            float t = 0f;
            _missionGroup.alpha = from;
            while (t < duration)
            {
                t += Time.unscaledDeltaTime;
                float u = Mathf.Clamp01(t / duration);
                // Smoothstep ease for a softer cinematic fade.
                u = u * u * (3f - 2f * u);
                _missionGroup.alpha = Mathf.Lerp(from, to, u);
                yield return null;
            }
            _missionGroup.alpha = to;
        }

        static void Accent(Transform parent, Vector2 anchor, Vector2 size)
        {
            var glow = TacticalUI.Box("AccentGlow", parent, anchor, anchor, new Color(0.3f, 0.85f, 1f, 0.55f));
            glow.sprite = MainMenuController.SoftDotSprite();
            glow.rectTransform.sizeDelta = size + new Vector2(44f, 44f);
            var bar = TacticalUI.Box("Accent", parent, anchor, anchor, new Color(0.7f, 0.97f, 1f, 1f));
            bar.rectTransform.sizeDelta = size;
        }

        UnityEngine.UI.Button ResultButton(Transform parent, string name, string text, Vector2 min, Vector2 max, UnityEngine.Events.UnityAction callback, bool primary)
        {
            var rect = TacticalUI.Rect(name, parent, min, max);
            float ppu = primary ? 0.85f : 1f;
            var glow = Sliced(rect, "Glow", MenuArt.Glow, new Color(0.15f, 0.72f, 1f, primary ? 0.7f : 0f), Vector2.zero, Vector2.one, ppu);
            glow.rectTransform.offsetMin = new Vector2(-MenuArt.GlowPad / ppu, -MenuArt.GlowPad / ppu);
            glow.rectTransform.offsetMax = new Vector2(MenuArt.GlowPad / ppu, MenuArt.GlowPad / ppu);
            if (primary) glow.gameObject.AddComponent<MenuGlowPulse>().BaseAlpha = 0.7f;
            else glow.gameObject.SetActive(false);
            var plate = Sliced(rect, "Plate", MenuArt.Fill, primary ? new Color(0.12f, 0.62f, 1f, 1f) : new Color(0.015f, 0.035f, 0.05f, 0.94f), Vector2.zero, Vector2.one, ppu);
            plate.raycastTarget = true;
            Sliced(rect, "Edge", MenuArt.Stroke, primary ? new Color(0.75f, 0.97f, 1f, 1f) : new Color(0.28f, 0.42f, 0.52f, 0.9f), Vector2.zero, Vector2.one, ppu);
            var button = rect.gameObject.AddComponent<UnityEngine.UI.Button>();
            button.targetGraphic = plate;
            var colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.12f, 1.12f, 1.12f, 1f);
            colors.pressedColor = new Color(0.75f, 0.8f, 0.85f, 1f);
            colors.selectedColor = Color.white;
            button.colors = colors;
            button.onClick.AddListener(UiClick.Play);
            if (callback != null) button.onClick.AddListener(callback);
            var label = TacticalUI.Label("Label", rect, text, 22, _font, primary ? new Color(0.02f, 0.06f, 0.1f) : new Color(0.78f, 0.86f, 0.92f), Vector2.zero, Vector2.one, TMPro.TextAlignmentOptions.Center);
            label.fontStyle = TMPro.FontStyles.Bold;
            label.characterSpacing = 2f;
            label.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
            return button;
        }

        void ShowResults()
        {
            _playHud.SetActive(false);
            _results.SetActive(true);
            _resultTitle.text = _game.IsVictory ? "ROUND COMPLETE" : "OPERATION FAILED";
            _resultTitle.color = _game.IsVictory ? Color.white : new Color(1f, 0.38f, 0.32f);
            _resultTitle.outlineWidth = 0.16f;
            _resultTitle.outlineColor = new Color(0.02f, 0.03f, 0.05f, 1f);
            _resultStats.text = "KILLS  " + _game.Kills;
            _continue.onClick.RemoveAllListeners();
            _continue.onClick.AddListener(UiClick.Play);
            _continue.onClick.AddListener(() => { if (_game.IsVictory) _game.ContinueRound(); else _game.RestartRound(); });
            _continue.GetComponentInChildren<TMPro.TextMeshProUGUI>().text = !_game.IsVictory ? "RETRY ROUND" : _game.HasNextRound ? "NEXT ROUND" : "ZONE COMPLETE";
            if (UnityEngine.EventSystems.EventSystem.current != null)
                UnityEngine.EventSystems.EventSystem.current.SetSelectedGameObject(_continue.gameObject);
        }
    }

    static class HudArt
    {
        static Sprite s_Gradient;
        static Sprite s_Vignette;

        public static Sprite Gradient => s_Gradient != null ? s_Gradient : s_Gradient = BuildBar();
        public static Sprite DamageVignette => s_Vignette != null ? s_Vignette : s_Vignette = BuildVignette();

        static Sprite BuildVignette()
        {
            const int size = 256;
            var pixels = new Color[size * size];
            float center = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float nx = (x - center) / center;
                    float ny = (y - center) / center;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    float edge = Mathf.SmoothStep(0.28f, 1.05f, r);
                    float corner = Mathf.Pow(Mathf.Max(Mathf.Abs(nx), Mathf.Abs(ny)), 1.6f);
                    float alpha = Mathf.Clamp01(edge * 0.85f + corner * 0.35f);
                    pixels[y * size + x] = new Color(1f, 1f, 1f, alpha);
                }
            }
            return SpriteOf(pixels, size, size);
        }

        static Sprite BuildBar()
        {
            const int width = 256;
            const int height = 32;
            var pixels = new Color[width * height];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    float dx = Mathf.Abs(x + 0.5f - width * 0.5f) - (width * 0.5f - 1f);
                    float dy = Mathf.Abs(y + 0.5f - height * 0.5f) - (height * 0.5f - 1f);
                    float d = new Vector2(Mathf.Max(dx, 0f), Mathf.Max(dy, 0f)).magnitude + Mathf.Min(Mathf.Max(dx, dy), 0f);
                    float alpha = Mathf.Clamp01(0.65f - d);
                    float t = x / (width - 1f);
                    Color left = new Color(1f, 0.32f, 0.08f);
                    Color mid = new Color(0.98f, 0.86f, 0.12f);
                    Color right = new Color(0.22f, 0.95f, 0.28f);
                    Color color = t < 0.55f ? Color.Lerp(left, mid, t / 0.55f) : Color.Lerp(mid, right, (t - 0.55f) / 0.45f);
                    float gloss = Mathf.InverseLerp(height * 0.48f, height * 0.82f, y);
                    color = Color.Lerp(color, Color.white, gloss * 0.28f);
                    if (y < height * 0.22f) color *= 0.82f;
                    pixels[y * width + x] = new Color(color.r, color.g, color.b, alpha);
                }
            }
            return SpriteOf(pixels, width, height);
        }

        static Sprite SpriteOf(Color[] pixels, int width, int height)
        {
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            tex.SetPixels(pixels);
            tex.Apply();
            tex.hideFlags = HideFlags.HideAndDontSave;
            var sprite = Sprite.Create(tex, new Rect(0f, 0f, width, height), new Vector2(0.5f, 0.5f), 100f);
            sprite.hideFlags = HideFlags.HideAndDontSave;
            return sprite;
        }
    }
}

