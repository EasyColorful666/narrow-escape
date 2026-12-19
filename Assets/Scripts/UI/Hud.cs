using System.Collections.Generic;
using NarrowEscape.Items;
using NarrowEscape.World;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace NarrowEscape.UI
{
    /// <summary>
    /// 主 HUD（原 Godot 版 hud.gd 的核心部分）。
    ///
    /// 这里只放"打起来必须看得到"的东西：血量/血容量/体力、部位状态词、
    /// 时钟、快捷栏、弹药、交互提示、准星、提示消息、死亡界面。
    /// 背包/搜刮/地图那些是打开才出现的窗口，各自独立成组件。
    ///
    /// 布局原则（原版调了很多轮）：重要读数压在左上角一个块里，眼睛不离开
    /// 屏幕中心也能扫到；快捷栏和弹药贴底边，中间大片留给画面。
    /// </summary>
    public sealed class Hud : MonoBehaviour
    {
        public PlayerHealth Health;
        public PlayerInventory Pack;
        public PlayerCombat Combat;
        public PlayerMotor Motor;

        static Hud _inst;

        Canvas _canvas;
        Text _clock, _prompt, _ammo, _weaponName, _status;
        Image _hpFill, _bloodFill, _staminaFill;
        RectTransform _hpRoot, _bloodRoot, _staminaRoot;
        Text _hpText, _bloodText;
        Text _reloadText;
        Image _reloadFill;
        GameObject _reloadRoot;

        readonly List<Image> _slotBg = new List<Image>();
        readonly List<Image> _slotIcon = new List<Image>();
        readonly List<Text> _slotGlyph = new List<Text>();
        readonly List<Text> _slotCount = new List<Text>();
        readonly List<GameObject> _slotRoot = new List<GameObject>();

        RectTransform _crossRoot;
        readonly List<RectTransform> _crossArms = new List<RectTransform>();

        Text _toast;
        float _toastT;
        readonly Queue<string> _toasts = new Queue<string>();

        GameObject _deathRoot;
        Text _deathText;

        void Awake()
        {
            _inst = this;
            Build();
        }

        void OnDestroy()
        {
            if (_inst == this) _inst = null;
            if (Health != null) Health.Message -= PushToast;
        }

        void Start()
        {
            if (Health != null) Health.Message += PushToast;
        }

        // =========================================================== 构建
        void Build()
        {
            _canvas = UiKit.Canvas("HUD", 100);
            _canvas.transform.SetParent(transform, false);
            var root = _canvas.transform;

            // ---------------------------------------------------- 左上：生命块
            var hpBlock = UiKit.Rect(root, "Vitals", new Vector2(0f, 1f), new Vector2(0f, 1f),
                                     new Vector2(0f, 1f), new Vector2(32f, -28f), new Vector2(320f, 132f));

            var hp = UiKit.Bar(hpBlock, "HP", UiKit.Good, new Vector2(320f, 22f), out _hpRoot);
            _hpFill = hp;
            _hpRoot.anchorMin = new Vector2(0f, 1f);
            _hpRoot.anchorMax = new Vector2(0f, 1f);
            _hpRoot.pivot = new Vector2(0f, 1f);
            _hpRoot.anchoredPosition = new Vector2(0f, 0f);
            _hpText = UiKit.Label(_hpRoot, "HPText", "100", 17, UiKit.Text, TextAnchor.MiddleRight);
            Fill(_hpText.rectTransform, 8f, 1f);

            var blood = UiKit.Bar(hpBlock, "Blood", UiKit.Blood, new Vector2(320f, 9f), out _bloodRoot);
            _bloodFill = blood;
            _bloodRoot.anchorMin = new Vector2(0f, 1f);
            _bloodRoot.anchorMax = new Vector2(0f, 1f);
            _bloodRoot.pivot = new Vector2(0f, 1f);
            _bloodRoot.anchoredPosition = new Vector2(0f, -30f);
            _bloodText = UiKit.Label(hpBlock, "BloodText", "血容量 100", 12, UiKit.TextDim,
                                     TextAnchor.MiddleLeft);
            _bloodText.rectTransform.anchorMin = new Vector2(0f, 1f);
            _bloodText.rectTransform.anchorMax = new Vector2(0f, 1f);
            _bloodText.rectTransform.pivot = new Vector2(0f, 1f);
            _bloodText.rectTransform.anchoredPosition = new Vector2(0f, -42f);
            _bloodText.rectTransform.sizeDelta = new Vector2(320f, 16f);

            var stam = UiKit.Bar(hpBlock, "Stamina", UiKit.Stamina, new Vector2(320f, 7f), out _staminaRoot);
            _staminaFill = stam;
            _staminaRoot.anchorMin = new Vector2(0f, 1f);
            _staminaRoot.anchorMax = new Vector2(0f, 1f);
            _staminaRoot.pivot = new Vector2(0f, 1f);
            _staminaRoot.anchoredPosition = new Vector2(0f, -60f);

            _status = UiKit.Label(hpBlock, "Status", "", 16, UiKit.Accent);
            _status.rectTransform.anchorMin = new Vector2(0f, 1f);
            _status.rectTransform.anchorMax = new Vector2(0f, 1f);
            _status.rectTransform.pivot = new Vector2(0f, 1f);
            _status.rectTransform.anchoredPosition = new Vector2(0f, -74f);
            _status.rectTransform.sizeDelta = new Vector2(460f, 26f);

            // ---------------------------------------------------- 顶部中间：时钟
            _clock = UiKit.Label(root, "Clock", "", 21, UiKit.TextDim, TextAnchor.UpperCenter);
            _clock.rectTransform.anchorMin = new Vector2(0.5f, 1f);
            _clock.rectTransform.anchorMax = new Vector2(0.5f, 1f);
            _clock.rectTransform.pivot = new Vector2(0.5f, 1f);
            _clock.rectTransform.anchoredPosition = new Vector2(0f, -22f);
            _clock.rectTransform.sizeDelta = new Vector2(520f, 28f);

            // ---------------------------------------------------- 准星
            _crossRoot = UiKit.Rect(root, "Cross", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                                    new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(40f, 40f));
            var dot = UiKit.Image(_crossRoot, "Dot", new Color(1f, 1f, 1f, 0.55f));
            dot.rectTransform.sizeDelta = new Vector2(2.5f, 2.5f);
            dot.rectTransform.anchoredPosition = Vector2.zero;
            for (int i = 0; i < 4; i++)
            {
                var arm = UiKit.Image(_crossRoot, "Arm" + i, new Color(1f, 1f, 1f, 0.72f));
                bool horiz = i < 2;
                arm.rectTransform.sizeDelta = horiz ? new Vector2(8f, 2f) : new Vector2(2f, 8f);
                _crossArms.Add(arm.rectTransform);
            }

            // ---------------------------------------------------- 底部：快捷栏
            var bar = UiKit.Rect(root, "Hotbar", new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                                 new Vector2(0.5f, 0f), new Vector2(0f, 26f), new Vector2(6f * 80f, 80f));
            for (int i = 0; i < PlayerInventory.HotbarSlots; i++)
            {
                var slot = UiKit.Rect(bar, "Slot" + i, new Vector2(0f, 0f), new Vector2(0f, 0f),
                                      new Vector2(0f, 0f), new Vector2(i * 80f, 0f), new Vector2(72f, 72f));
                var bg = slot.gameObject.AddComponent<Image>();
                bg.color = UiKit.Ink;
                bg.raycastTarget = false;
                _slotBg.Add(bg);
                _slotRoot.Add(slot.gameObject);

                // 图标：程序化 SDF 贴图（ItemIcons），压在格子里留出序号和数量
                var icon = UiKit.Image(slot, "Icon", Color.white);
                Fill(icon.rectTransform, 11f, 13f);
                icon.raycastTarget = false;
                icon.preserveAspect = true;
                icon.enabled = false;
                _slotIcon.Add(icon);

                // 字形兜底：图标生不出来（未知 id）时还能看个形状
                var glyph = UiKit.Label(slot, "Glyph", "", 26, UiKit.Text, TextAnchor.MiddleCenter);
                Fill(glyph.rectTransform, 0f, 0f);
                _slotGlyph.Add(glyph);

                var cnt = UiKit.Label(slot, "Count", "", 15, UiKit.Text, TextAnchor.LowerRight);
                Fill(cnt.rectTransform, 6f, 4f);
                _slotCount.Add(cnt);

                var idx = UiKit.Label(slot, "Idx", (i + 1).ToString(), 12, UiKit.TextDim,
                                      TextAnchor.UpperLeft);
                Fill(idx.rectTransform, 5f, 3f);
            }

            // ---------------------------------------------------- 右下：弹药
            var ammoBox = UiKit.Rect(root, "Ammo", new Vector2(1f, 0f), new Vector2(1f, 0f),
                                     new Vector2(1f, 0f), new Vector2(-32f, 26f), new Vector2(280f, 78f));
            _ammo = UiKit.Label(ammoBox, "AmmoText", "", 34, UiKit.Text, TextAnchor.LowerRight);
            _ammo.rectTransform.anchorMin = new Vector2(0f, 0f);
            _ammo.rectTransform.anchorMax = new Vector2(1f, 1f);
            _ammo.rectTransform.offsetMin = Vector2.zero;
            _ammo.rectTransform.offsetMax = new Vector2(0f, -18f);
            _weaponName = UiKit.Label(ammoBox, "WeaponName", "", 15, UiKit.TextDim, TextAnchor.UpperRight);
            _weaponName.rectTransform.anchorMin = new Vector2(0f, 1f);
            _weaponName.rectTransform.anchorMax = new Vector2(1f, 1f);
            _weaponName.rectTransform.pivot = new Vector2(0.5f, 1f);
            _weaponName.rectTransform.offsetMin = new Vector2(0f, -18f);
            _weaponName.rectTransform.offsetMax = Vector2.zero;

            var reload = UiKit.Bar(ammoBox, "Reload", UiKit.Accent, new Vector2(240f, 4f), out var rroot);
            _reloadFill = reload;
            rroot.anchorMin = new Vector2(1f, 0f);
            rroot.anchorMax = new Vector2(1f, 0f);
            rroot.pivot = new Vector2(1f, 0f);
            rroot.anchoredPosition = new Vector2(0f, 0f);
            _reloadText = UiKit.Label(ammoBox, "ReloadText", "", 12, UiKit.Accent, TextAnchor.LowerRight);
            _reloadText.rectTransform.anchorMin = new Vector2(0f, 0f);
            _reloadText.rectTransform.anchorMax = new Vector2(1f, 0f);
            _reloadText.rectTransform.pivot = new Vector2(0.5f, 0f);
            _reloadText.rectTransform.anchoredPosition = new Vector2(0f, 6f);
            _reloadText.rectTransform.sizeDelta = new Vector2(280f, 16f);
            _reloadRoot = rroot.gameObject;
            _reloadRoot.SetActive(false);

            // ---------------------------------------------------- 交互提示
            _prompt = UiKit.Label(root, "Prompt", "", 22, UiKit.Text, TextAnchor.LowerCenter);
            _prompt.rectTransform.anchorMin = new Vector2(0.5f, 0f);
            _prompt.rectTransform.anchorMax = new Vector2(0.5f, 0f);
            _prompt.rectTransform.pivot = new Vector2(0.5f, 0f);
            _prompt.rectTransform.anchoredPosition = new Vector2(0f, 116f);
            _prompt.rectTransform.sizeDelta = new Vector2(900f, 28f);

            // ---------------------------------------------------- 提示消息
            _toast = UiKit.Label(root, "Toast", "", 19, UiKit.Accent, TextAnchor.LowerCenter);
            _toast.rectTransform.anchorMin = new Vector2(0.5f, 0f);
            _toast.rectTransform.anchorMax = new Vector2(0.5f, 0f);
            _toast.rectTransform.pivot = new Vector2(0.5f, 0f);
            _toast.rectTransform.anchoredPosition = new Vector2(0f, 156f);
            _toast.rectTransform.sizeDelta = new Vector2(1000f, 26f);
            _toast.color = new Color(UiKit.Accent.r, UiKit.Accent.g, UiKit.Accent.b, 0f);

            // ---------------------------------------------------- 死亡
            BuildDeathScreen(root);
        }

        static void Fill(RectTransform rt, float padX, float padY)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = new Vector2(padX, padY);
            rt.offsetMax = new Vector2(-padX, -padY);
        }

        void BuildDeathScreen(Transform root)
        {
            _deathRoot = UiKit.Rect(root, "Death", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),
                                    Vector2.zero, Vector2.zero).gameObject;
            Fill((RectTransform)_deathRoot.transform, 0f, 0f);
            var bg = _deathRoot.AddComponent<Image>();
            bg.color = new Color(0.02f, 0.01f, 0.01f, 0.78f);
            bg.raycastTarget = false;

            _deathText = UiKit.Label(_deathRoot.transform, "DeathText", "", 34, new Color(0.78f, 0.22f, 0.18f),
                                     TextAnchor.MiddleCenter);
            Fill(_deathText.rectTransform, 40f, 40f);

            var hint = UiKit.Label(_deathRoot.transform, "Hint", "[R] 重新开始", 18, UiKit.TextDim,
                                   TextAnchor.MiddleCenter);
            hint.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
            hint.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            hint.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            hint.rectTransform.anchoredPosition = new Vector2(0f, -60f);
            hint.rectTransform.sizeDelta = new Vector2(400f, 30f);

            _deathRoot.SetActive(false);
        }

        // =========================================================== 对外
        public static void Toast(string text)
        {
            if (_inst == null || string.IsNullOrEmpty(text)) return;
            if (_inst._toasts.Count > 4) _inst._toasts.Dequeue();
            _inst._toasts.Enqueue(text);
        }

        void PushToast(string text) => Toast(text);

        // =========================================================== 每帧
        void Update()
        {
            float dt = Time.deltaTime;

            if (Health != null)
            {
                float hpF = Mathf.Clamp01(Health.Health / PlayerHealth.MaxHealth);
                _hpFill.fillAmount = hpF;
                _hpFill.color = UiKit.HealthTint(hpF);
                UiKit.SetText(_hpText, Mathf.CeilToInt(Health.Health).ToString());

                _bloodFill.fillAmount = Mathf.Clamp01(Health.Blood / 100f);
                UiKit.SetText(_bloodText, $"血容量 {Mathf.CeilToInt(Health.Blood)}");

                if (Motor != null)
                {
                    float cap = Mathf.Max(Motor.StaminaCap, 1f);
                    _staminaFill.fillAmount = Mathf.Clamp01(Motor.Stamina / cap);
                    _staminaRoot.gameObject.SetActive(Motor.Stamina < cap - 0.5f || Motor.IsRunning);
                }

                var words = Health.StatusWords();
                UiKit.SetText(_status, words.Length == 0 ? "" : string.Join(" · ", words));

                if (Health.IsDead && !_deathRoot.activeSelf)
                {
                    _deathRoot.SetActive(true);
                    string stats = Core.EscapeObjective.StatsLine;
                    _deathText.text = $"你死了 —— {Health.DeadCause}" + (string.IsNullOrEmpty(stats) ? "" : "\n" + stats);
                }
                if (Health.IsDead && Input.GetKeyDown(KeyCode.R))
                {
                    SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
                }
            }

            var dn = DayNight.Instance;
            if (dn != null)
            {
                bool bm = AI.Horde.BloodMoonActive;
                UiKit.SetText(_clock, bm ? dn.ClockText() + "   ·   血月" : dn.ClockText());
                _clock.color = bm ? new Color(0.86f, 0.30f, 0.24f) : UiKit.TextDim;
            }

            // 开镜镜筒只给有光学瞄准镜的枪（机瞄枪盖住反而看不见照门）
            var scope = ScopeOverlay.Instance;
            if (scope != null)
            {
                bool hasScope = Pack != null && Pack.CurrentWeapon != null
                                && Pack.CurrentWeapon.Id == "m416";
                scope.SetState(Combat != null ? Combat.AimBlend : 0f, hasScope);
            }

            UpdateHotbar();
            UpdateAmmo();
            UpdateCross(dt);

            UiKit.SetText(_prompt, Combat != null ? Combat.Prompt : null);

            // 消息队列：一条停留 2.6 秒，最后 0.8 秒淡出
            if (_toastT <= 0f && _toasts.Count > 0)
            {
                _toast.text = _toasts.Dequeue();
                _toastT = 2.6f;
            }
            if (_toastT > 0f)
            {
                _toastT -= dt;
                float a = Mathf.Clamp01(_toastT / 0.8f);
                var c = _toast.color;
                _toast.color = new Color(c.r, c.g, c.b, a);
                if (_toastT <= 0f) _toast.text = "";
            }
        }

        void UpdateHotbar()
        {
            if (Pack == null) return;
            for (int i = 0; i < _slotBg.Count; i++)
            {
                string id = Pack.Bag.Hotbar[i];
                bool has = !string.IsNullOrEmpty(id) && Pack.Bag.CountOf(id) > 0;
                bool sel = i == Pack.HotbarIndex;

                _slotBg[i].color = sel ? new Color(0.16f, 0.15f, 0.12f, 0.92f) : UiKit.InkSoft;
                _slotBg[i].rectTransform.localScale = sel ? new Vector3(1.04f, 1.04f, 1f) : Vector3.one;

                var sp = has ? ItemIcons.SpriteOf(id) : null;
                _slotIcon[i].enabled = sp != null;
                _slotIcon[i].sprite = sp;

                UiKit.SetText(_slotGlyph[i], has && sp == null ? ItemDb.GlyphOf(id) : "");
                _slotGlyph[i].color = has ? ItemDb.ColorOf(id) : UiKit.TextDim;

                int n = has ? Pack.Bag.CountOf(id) : 0;
                UiKit.SetText(_slotCount[i], n > 1 ? n.ToString() : "");
            }
        }

        void UpdateAmmo()
        {
            if (Pack == null)
            {
                UiKit.SetText(_ammo, "");
                return;
            }

            var def = Pack.CurrentWeapon;
            if (def == null)
            {
                UiKit.SetText(_weaponName, "空手");
                UiKit.SetText(_ammo, "");
                _reloadText.text = "";
                return;
            }

            UiKit.SetText(_weaponName, def.Name);
            if (def.Weapon.Gun)
            {
                int mag = Pack.Mags.TryGetValue(def.Id, out var m) ? m : 0;
                int reserve = Pack.Bag.CountOf(def.Weapon.Ammo);
                UiKit.SetText(_ammo, $"{mag} / {reserve}");
            }
            else
            {
                UiKit.SetText(_ammo, "");
            }

            if (Combat != null)
            {
                bool reloading = Combat.IsReloading;
                _reloadRoot.SetActive(reloading);
                if (reloading)
                {
                    _reloadFill.fillAmount = Combat.ReloadProgress;
                    _reloadText.text = "装填中";
                }
                else _reloadText.text = "";
            }
        }

        void UpdateCross(float dt)
        {
            if (_crossRoot == null) return;
            float aim = Combat != null ? Combat.AimBlend : 0f;
            bool gun = Pack != null && Pack.CurrentWeapon != null && Pack.CurrentWeapon.Weapon.Gun;

            float spread = Mathf.Lerp(9f, 3f, aim);
            if (Motor != null && Motor.IsRunning) spread += 4f;

            for (int i = 0; i < _crossArms.Count; i++)
            {
                bool horiz = i < 2;
                float sign = (i % 2 == 0) ? -1f : 1f;
                var rt = _crossArms[i];
                rt.anchoredPosition = horiz
                    ? new Vector2(sign * spread, 0f)
                    : new Vector2(0f, sign * spread);
            }

            var c = gun ? new Color(1f, 1f, 1f, 0.62f) : new Color(1f, 1f, 1f, 0.30f);
            foreach (var rt in _crossArms) rt.GetComponent<Image>().color = c;
        }
    }
}
