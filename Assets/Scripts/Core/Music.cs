using UnityEngine;

namespace NarrowEscape.Core
{
    /// <summary>
    /// 背景音乐（原 Godot 版 music.gd 的移植）。
    ///
    /// 曲子是 Assets/Resources/Audio/bgm.mp3（原工程的 "Aqua - loop"，已经裁成
    /// 可无缝循环的一段）。Unity 这边用 Resources.Load 拿，循环靠 AudioSource.loop。
    ///
    /// 和原版一致的两条规矩：
    ///   · 进游戏就淡出并**暂停**（不是 Stop）—— 回菜单能从同一句接着放；
    ///   · 音量改动只走 GameSettings.MusicVolume，由这里去推 AudioSource，
    ///     两个设置页（主菜单 / 暂停菜单）都不用各自记得喊一声。
    /// </summary>
    public static class Music
    {
        const float TrimDb = -3f;      // 整体压一点，给枪声和僵尸叫留空间
        const float FadeIn = 4f;
        const float FadeOut = 1.2f;

        static AudioSource _src;
        static float _targetDb = -80f;
        static bool _inGame;
        static bool _missing;

        static void Ensure()
        {
            if (_src != null || _missing) return;

            var clip = Resources.Load<AudioClip>("Audio/bgm");
            if (clip == null)
            {
                _missing = true;
                Debug.LogWarning("[music] 找不到 Resources/Audio/bgm（背景音乐将静音）");
                return;
            }

            var go = new GameObject("~Music");
            Object.DontDestroyOnLoad(go);
            _src = go.AddComponent<AudioSource>();
            _src.clip = clip;
            _src.loop = true;
            _src.playOnAwake = false;
            _src.volume = 0f;
            _src.spatialBlend = 0f;
            _src.Play();
            FadeTo(DbFor(GameSettings.MusicVolume), FadeIn);
        }

        static float DbFor(float v)
        {
            if (v <= 0.001f) return -80f;
            return Mathf.Log10(Mathf.Clamp01(v)) * 20f + TrimDb;
        }

        static float _fromDb, _toDb, _t, _dur;

        static void FadeTo(float db, float dur)
        {
            _fromDb = _src != null ? LinearToDb(_src.volume) : -80f;
            _toDb = db;
            _t = 0f;
            _dur = Mathf.Max(dur, 0.01f);
            Tick.Ensure();
        }

        static float LinearToDb(float v) => v <= 0.0001f ? -80f : Mathf.Log10(v) * 20f;
        static float DbToLinear(float db) => Mathf.Pow(10f, db / 20f);

        /// <summary>每帧推音量（用一个常驻小对象，避免在静态类里塞协程）。</summary>
        sealed class Tick : MonoBehaviour
        {
            static Tick _inst;

            public static void Ensure()
            {
                if (_inst != null) return;
                var go = new GameObject("~MusicTick");
                Object.DontDestroyOnLoad(go);
                _inst = go.AddComponent<Tick>();
            }

            void Update()
            {
                if (_src == null) return;
                if (_dur <= 0f) return;
                _t += Time.unscaledDeltaTime;
                float u = Mathf.Clamp01(_t / _dur);
                float db = Mathf.Lerp(_fromDb, _toDb, Mathf.SmoothStep(0f, 1f, u));
                _src.volume = DbToLinear(db);
                if (u >= 1f) _dur = 0f;
            }
        }

        // ============================================================ 对外
        public static void Boot() => Ensure();

        /// <summary>进游戏（新开局 / 读档都算）：淡出后按住。</summary>
        public static void EnterGame()
        {
            Ensure();
            if (_src == null || _inGame) return;
            _inGame = true;
            if (_src.volume <= 0.0002f)
            {
                _src.Pause();
                return;
            }
            FadeTo(-80f, FadeOut);
            Tick.Ensure();
            PauseLater.Ensure(_src);
        }

        /// <summary>回菜单：解暂停再淡回来（冷启动时本来就在放，什么都不做）。</summary>
        public static void EnterMenu()
        {
            Ensure();
            if (_src == null) return;
            if (!_inGame)
            {
                if (!_src.isPlaying) _src.UnPause();
                return;
            }
            _inGame = false;
            _src.UnPause();
            FadeTo(DbFor(GameSettings.MusicVolume), FadeIn);
        }

        /// <summary>设置里改音量后调这里。拖动会每帧调一次，所以不能每次都从 -80 起步。</summary>
        public static void ApplyVolume()
        {
            Ensure();
            if (_src == null) return;
            _targetDb = DbFor(GameSettings.MusicVolume);
            if (_inGame) return;                       // 游戏里按住了，别动音量
            FadeTo(_targetDb, 0.18f);
        }

        /// <summary>淡出结束后暂停流：用一个小延时器，避免每帧轮询。</summary>
        sealed class PauseLater : MonoBehaviour
        {
            AudioSource _target;
            float _t;

            public static void Ensure(AudioSource src)
            {
                var go = new GameObject("~MusicPause");
                Object.DontDestroyOnLoad(go);
                var p = go.AddComponent<PauseLater>();
                p._target = src;
                p._t = FadeOut + 0.05f;
            }

            void Update()
            {
                _t -= Time.unscaledDeltaTime;
                if (_t > 0f) return;
                if (_target != null && _inGame) _target.Pause();
                Destroy(gameObject);
            }
        }
    }
}
