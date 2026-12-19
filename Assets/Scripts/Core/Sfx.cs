using System.Collections.Generic;
using UnityEngine;

namespace NarrowEscape.Core
{
    /// <summary>
    /// 音效（原 Godot 版 sfx.gd + tools/gen_sfx.gd 的移植）。
    ///
    /// 原版是"离线合成成 wav 再打包"，Unity 这边改成**运行时合成**：
    /// 首次用到某个音效时按同样的配方算出 PCM，塞进 AudioClip 缓存。
    /// 好处是没有外部素材、WebGL 包里不多一个字节；代价是第一次播放有
    /// 一两毫秒的计算（0.5 秒单声道 ≈ 2 万个采样，几个 biquad 走一遍）。
    ///
    /// 合成手法就那几样：
    ///   · 白噪声过 biquad（低通/高通/带通）→ 摩擦、风、爆裂
    ///   · 衰减正弦叠加（非谐波比例）→ 金属共鸣
    ///   · 音高下滑的正弦 → 冲击的"闷"
    ///   · 指数包络 + 短延迟抽头 → 房间反射
    ///
    /// 播放走两条池子：近场（UI/自己身上）与 3D（世界里带距离衰减），
    /// 和原版一样固定数量轮着用 —— 一群僵尸同时叫的时候宁可抢最早的，
    /// 也不要每次 new 一个组件。
    /// </summary>
    public static class Sfx
    {
        const int SR = 44100;

        // ---------------------------------------------------------- 音量
        /// <summary>0~1，由设置页写。所有播放都乘这个值（相当于原版的 SFX 总线）。</summary>
        public static float Volume = 0.70f;

        // ---------------------------------------------------------- 池
        const int PoolPlain = 10;
        const int Pool3D = 18;

        sealed class Host : MonoBehaviour
        {
            public readonly List<AudioSource> Plain = new List<AudioSource>();
            public readonly List<AudioSource> Spatial = new List<AudioSource>();
            public int PlainNext, SpatialNext;

            void Awake() { Build(); }

            void Build()
            {
                for (int i = 0; i < PoolPlain; i++)
                {
                    var src = gameObject.AddComponent<AudioSource>();
                    src.playOnAwake = false;
                    src.spatialBlend = 0f;
                    Plain.Add(src);
                }
                for (int i = 0; i < Pool3D; i++)
                {
                    var src = gameObject.AddComponent<AudioSource>();
                    src.playOnAwake = false;
                    src.spatialBlend = 1f;
                    src.rolloffMode = AudioRolloffMode.Linear;
                    src.dopplerLevel = 0f;
                    src.spread = 20f;
                    src.minDistance = 1.5f;
                    src.maxDistance = 40f;
                    Spatial.Add(src);
                }
            }
        }

        static Host _host;

        static Host H
        {
            get
            {
                if (_host != null) return _host;
                var go = new GameObject("~Sfx");
                Object.DontDestroyOnLoad(go);
                _host = go.AddComponent<Host>();
                return _host;
            }
        }

        // ============================================================ 对外
        public static void Play(string name, float volumeDb = 0f, float pitchVar = 0.05f)
        {
            var clip = Pick(name);
            if (clip == null) return;
            var src = TakePlain();
            src.clip = clip;
            src.volume = Linear(volumeDb);
            src.pitch = 1f + Random.Range(-pitchVar, pitchVar);
            src.Play();
        }

        public static void PlayAt(string name, Vector3 pos, float volumeDb = 0f,
                                  float pitchVar = 0.05f, float maxDist = 40f)
        {
            var clip = Pick(name);
            if (clip == null) return;

            var cam = Camera.main;
            if (cam != null && Vector3.Distance(cam.transform.position, pos) > maxDist)
                return;   // 听不见就别占播放器

            var src = TakeSpatial();
            src.clip = clip;
            src.transform.position = pos;
            src.volume = Linear(volumeDb);
            src.maxDistance = maxDist;
            src.minDistance = Mathf.Clamp(maxDist * 0.17f, 2.5f, 11f);
            src.pitch = 1f + Random.Range(-pitchVar, pitchVar);
            src.Play();
        }

        /// <summary>脚步：surface = dirt / stone / wood。</summary>
        public static void Step(string surface, Vector3 pos, bool running = false)
        {
            string key = "foot_" + surface;
            if (!_groups.ContainsKey(key)) key = "foot_dirt";
            if (running) PlayAt(key, pos, -1.5f, 0.09f, 26f);
            else PlayAt(key, pos, -5f, 0.07f, 20f);
        }

        /// <summary>枪声：按武器 id 挑音色，没有对应就退手枪。</summary>
        public static void Gunshot(string weaponId, Vector3 pos)
        {
            string key = "shot_pistol";
            switch (weaponId)
            {
                case "m416":
                case "ak": key = "shot_rifle"; break;
                case "shotgun": key = "shot_shotgun"; break;
            }
            PlayAt(key, pos, 2f, 0.04f, 120f);
        }

        public static bool HasSound(string name) => _groups.ContainsKey(name);

        // ============================================================ 池调度
        static AudioSource TakePlain()
        {
            var h = H;
            for (int i = 0; i < h.Plain.Count; i++) if (!h.Plain[i].isPlaying) return h.Plain[i];
            var src = h.Plain[h.PlainNext];
            h.PlainNext = (h.PlainNext + 1) % h.Plain.Count;
            return src;
        }

        static AudioSource TakeSpatial()
        {
            var h = H;
            for (int i = 0; i < h.Spatial.Count; i++) if (!h.Spatial[i].isPlaying) return h.Spatial[i];
            var src = h.Spatial[h.SpatialNext];
            h.SpatialNext = (h.SpatialNext + 1) % h.Spatial.Count;
            return src;
        }

        static float Linear(float db) => Mathf.Clamp01(Volume * Mathf.Pow(10f, db / 20f));

        // ============================================================ 缓存 / 取名
        static readonly Dictionary<string, AudioClip> _groups = new Dictionary<string, AudioClip>();

        static readonly Dictionary<string, string[]> Variants = new Dictionary<string, string[]>
        {
            ["foot_dirt"] = new[] { "foot_dirt_1", "foot_dirt_2", "foot_dirt_3" },
            ["foot_stone"] = new[] { "foot_stone_1", "foot_stone_2", "foot_stone_3" },
            ["foot_wood"] = new[] { "foot_wood_1", "foot_wood_2", "foot_wood_3" },
            ["zombie_growl"] = new[] { "zombie_growl_1", "zombie_growl_2" },
        };

        static AudioClip Pick(string name)
        {
            // 变体：播放时随机抽一个，重复率是听感的第一杀手
            if (Variants.TryGetValue(name, out var list))
                name = list[Random.Range(0, list.Length)];

            if (_groups.TryGetValue(name, out var cached)) return cached;

            var data = Build(name);
            if (data == null)
            {
                _groups[name] = null;   // 记下"没有"，别每次都重算
                return null;
            }

            var clip = AudioClip.Create(name, data.Length, 1, SR, false);
            clip.SetData(data, 0);
            _groups[name] = clip;
            return clip;
        }

        static float[] Build(string name)
        {
            switch (name)
            {
                case "foot_dirt_1": return FootDirt(100);
                case "foot_dirt_2": return FootDirt(101);
                case "foot_dirt_3": return FootDirt(102);
                case "foot_stone_1": return FootStone(200);
                case "foot_stone_2": return FootStone(201);
                case "foot_stone_3": return FootStone(202);
                case "foot_wood_1": return FootWood(300);
                case "foot_wood_2": return FootWood(301);
                case "foot_wood_3": return FootWood(302);

                case "crate_break": return CrateBreak();
                case "barrel_break": return BarrelBreak();
                case "medbox_break": return MedboxBreak();

                case "door_open": return DoorOpen();
                case "door_close": return DoorClose();
                case "door_break": return DoorBreak();

                case "shot_pistol": return ShotPistol();
                case "shot_rifle": return ShotRifle();
                case "shot_shotgun": return ShotShotgun();
                case "reload_out": return ReloadOut();
                case "reload_in": return ReloadIn();
                case "dry_fire": return DryFire();
                case "melee_swing": return MeleeSwing();
                case "melee_hit": return MeleeHit();

                case "player_hurt": return PlayerHurt();
                case "bandage": return Bandage();
                case "flashlight_click": return FlashlightClick();
                case "pickup": return PickupSfx();
                case "craft": return CraftSfx();
                case "hit_small": return HitSmall();

                case "zombie_growl_1": return ZombieGrowl(41, 1.5f, 92f);
                case "zombie_growl_2": return ZombieGrowl(42, 1.2f, 78f);
                case "zombie_hurt": return ZombieHurt();
                case "zombie_attack": return ZombieAttack();

                case "ui_click": return UiClick();
            }
            Debug.LogWarning("[sfx] 没有这个音效：" + name);
            return null;
        }

        // ============================================================ DSP 基件
        sealed class Biquad
        {
            float _b0 = 1f, _b1, _b2, _a1, _a2;
            float _x1, _x2, _y1, _y2;

            public Biquad(string kind, float f, float q)
            {
                float w = 2f * Mathf.PI * Mathf.Clamp(f, 20f, SR * 0.45f) / SR;
                float cs = Mathf.Cos(w), sn = Mathf.Sin(w);
                float alpha = sn / (2f * Mathf.Max(q, 0.05f));
                float nb0, nb1, nb2;
                float na0 = 1f + alpha, na1 = -2f * cs, na2 = 1f - alpha;

                if (kind == "lp")
                {
                    nb0 = (1f - cs) * 0.5f; nb1 = 1f - cs; nb2 = nb0;
                }
                else if (kind == "hp")
                {
                    nb0 = (1f + cs) * 0.5f; nb1 = -(1f + cs); nb2 = nb0;
                }
                else
                {
                    nb0 = alpha; nb1 = 0f; nb2 = -alpha;
                }

                _b0 = nb0 / na0; _b1 = nb1 / na0; _b2 = nb2 / na0;
                _a1 = na1 / na0; _a2 = na2 / na0;
            }

            public float Process(float x)
            {
                float y = _b0 * x + _b1 * _x1 + _b2 * _x2 - _a1 * _y1 - _a2 * _y2;
                _x2 = _x1; _x1 = x; _y2 = _y1; _y1 = y;
                return y;
            }
        }

        static float[] Buf(float dur) => new float[Mathf.Max(1, (int)(dur * SR))];

        static void Noise(float[] b, float t0, float dur, Biquad filt, float gain,
                          float atk, float tau, System.Random rng)
        {
            int a = (int)(t0 * SR);
            int n = (int)(dur * SR);
            float an = Mathf.Max(1f, atk * SR);
            float tn = Mathf.Max(1f, tau * SR);
            for (int i = 0; i < n; i++)
            {
                int idx = a + i;
                if (idx >= b.Length) return;
                float e = i < an ? i / an : Mathf.Exp(-(i - an) / tn);
                b[idx] += filt.Process((float)(rng.NextDouble() * 2.0 - 1.0)) * gain * e;
            }
        }

        static void Tone(float[] b, float t0, float dur, float f0, float f1,
                         float gain, float atk, float tau)
        {
            int a = (int)(t0 * SR);
            int n = (int)(dur * SR);
            float an = Mathf.Max(1f, atk * SR);
            float tn = Mathf.Max(1f, tau * SR);
            float phase = 0f;
            for (int i = 0; i < n; i++)
            {
                int idx = a + i;
                if (idx >= b.Length) return;
                float k = i / (float)Mathf.Max(1, n);
                phase += 2f * Mathf.PI * Mathf.Lerp(f0, f1, k) / SR;
                float e = i < an ? i / an : Mathf.Exp(-(i - an) / tn);
                b[idx] += Mathf.Sin(phase) * gain * e;
            }
        }

        static void Ring(float[] b, float f, float dur, float gain, float tau)
        {
            Tone(b, 0f, dur, f, f * 0.999f, gain, 0.0008f, tau);
        }

        static void Taps(float[] b, float[][] taps)
        {
            var src = (float[])b.Clone();
            for (int t = 0; t < taps.Length; t++)
            {
                int d = (int)(taps[t][0] * SR);
                float g = taps[t][1];
                for (int i = 0; i < src.Length; i++)
                {
                    int idx = i + d;
                    if (idx >= b.Length) break;
                    b[idx] += src[i] * g;
                }
            }
        }

        static void Am(float[] b, float hz, float depth)
        {
            for (int i = 0; i < b.Length; i++)
                b[i] *= 1f - depth + depth * Mathf.Sin(2f * Mathf.PI * hz * i / SR);
        }

        /// <summary>归一化到目标峰值 + 两端 2ms 淡入淡出（防爆音）—— 同原版 _save()。</summary>
        static float[] Normalize(float[] b, float peak)
        {
            float mx = 0f;
            for (int i = 0; i < b.Length; i++) mx = Mathf.Max(mx, Mathf.Abs(b[i]));
            float k = peak / Mathf.Max(mx, 1e-6f);
            int edge = Mathf.Max(1, (int)(0.002f * SR));
            for (int i = 0; i < b.Length; i++)
            {
                float g = 1f;
                if (i < edge) g = i / (float)edge;
                else if (i > b.Length - edge) g = (b.Length - i) / (float)edge;
                b[i] = Mathf.Clamp(b[i] * k * g, -1f, 1f);
            }
            return b;
        }

        // ============================================================ 配方
        static float[] FootDirt(int seed)
        {
            var rng = new System.Random(seed);
            var b = Buf(0.26f);
            Noise(b, 0f, 0.24f, new Biquad("lp", R(rng, 700, 950), 0.7f), 1f, 0.0015f, 0.042f, rng);
            Noise(b, 0.004f, 0.12f, new Biquad("bp", R(rng, 2200, 3200), 1.3f), 0.20f, 0.001f, 0.016f, rng);
            Tone(b, 0f, 0.13f, R(rng, 88, 104), 58f, 0.55f, 0.0015f, 0.026f);
            return Normalize(b, 0.30f);
        }

        static float[] FootStone(int seed)
        {
            var rng = new System.Random(seed);
            var b = Buf(0.22f);
            Noise(b, 0f, 0.18f, new Biquad("bp", R(rng, 2000, 2600), 1f), 0.95f, 0.0005f, 0.020f, rng);
            Noise(b, 0f, 0.05f, new Biquad("hp", 4200f, 0.7f), 0.55f, 0.0003f, 0.007f, rng);
            Tone(b, 0f, 0.08f, R(rng, 150, 175), 110f, 0.30f, 0.001f, 0.013f);
            Taps(b, new[] { new[] { 0.019f, 0.16f }, new[] { 0.041f, 0.09f } });
            return Normalize(b, 0.34f);
        }

        static float[] FootWood(int seed)
        {
            var rng = new System.Random(seed);
            var b = Buf(0.24f);
            Noise(b, 0f, 0.20f, new Biquad("bp", R(rng, 380, 460), 2.4f), 1f, 0.001f, 0.040f, rng);
            Noise(b, 0f, 0.05f, new Biquad("bp", R(rng, 1400, 1800), 2.8f), 0.35f, 0.0004f, 0.010f, rng);
            Tone(b, 0f, 0.16f, R(rng, 300, 340), 250f, 0.40f, 0.0015f, 0.030f);
            Taps(b, new[] { new[] { 0.023f, 0.12f } });
            return Normalize(b, 0.32f);
        }

        static float[] CrateBreak()
        {
            var rng = new System.Random(20261111);
            var b = Buf(0.75f);
            Noise(b, 0f, 0.40f, new Biquad("lp", 800f, 0.8f), 1f, 0.001f, 0.070f, rng);
            Tone(b, 0f, 0.25f, 120f, 52f, 0.75f, 0.001f, 0.045f);

            // 木条一根根崩断
            for (int i = 0; i < 7; i++)
            {
                float t = R(rng, 0.015f, 0.38f);
                Noise(b, t, 0.10f, new Biquad("bp", R(rng, 900, 1900), 2.2f), 0.55f,
                      0.0006f, R(rng, 0.008f, 0.018f), rng);
            }
            // 碎屑散落
            for (int i = 0; i < 14; i++)
            {
                float t = R(rng, 0.06f, 0.62f);
                Noise(b, t, 0.05f, new Biquad("hp", R(rng, 2800, 5200), 0.8f),
                      R(rng, 0.05f, 0.16f), 0.0005f, R(rng, 0.005f, 0.014f), rng);
            }
            Taps(b, new[] { new[] { 0.031f, 0.14f }, new[] { 0.062f, 0.08f } });
            return Normalize(b, 0.80f);
        }

        static float[] BarrelBreak()
        {
            var rng = new System.Random(424242);
            var b = Buf(0.95f);
            Noise(b, 0f, 0.30f, new Biquad("lp", 1600f, 0.7f), 0.85f, 0.0008f, 0.040f, rng);
            Noise(b, 0f, 0.10f, new Biquad("hp", 3000f, 0.7f), 0.45f, 0.0004f, 0.012f, rng);

            // 铁皮的几个非谐波分音 —— 这是"金属"听感的来源
            Ring(b, 418f, 0.85f, 0.42f, 0.30f);
            Ring(b, 631f, 0.75f, 0.32f, 0.24f);
            Ring(b, 947f, 0.65f, 0.24f, 0.17f);
            Ring(b, 1283f, 0.50f, 0.17f, 0.12f);
            Ring(b, 1721f, 0.40f, 0.10f, 0.09f);
            Tone(b, 0f, 0.22f, 110f, 48f, 0.7f, 0.001f, 0.040f);

            for (int i = 0; i < 9; i++)
            {
                float t = R(rng, 0.10f, 0.80f);
                Ring(b, R(rng, 1600, 3800), 0.08f, R(rng, 0.04f, 0.11f), 0.02f);
            }
            return Normalize(b, 0.82f);
        }

        static float[] MedboxBreak()
        {
            var rng = new System.Random(77);
            var b = Buf(0.6f);
            Noise(b, 0f, 0.30f, new Biquad("bp", 1200f, 1.6f), 0.9f, 0.001f, 0.050f, rng);
            Noise(b, 0f, 0.20f, new Biquad("lp", 500f, 0.8f), 0.6f, 0.001f, 0.035f, rng);
            Ring(b, 1520f, 0.35f, 0.18f, 0.10f);
            for (int i = 0; i < 6; i++)
                Noise(b, R(rng, 0.03f, 0.4f), 0.06f, new Biquad("hp", 2600f, 0.9f), 0.12f, 0.0005f, 0.010f, rng);
            return Normalize(b, 0.72f);
        }

        static float[] DoorOpen()
        {
            var rng = new System.Random(5150);
            var b = Buf(0.95f);
            Noise(b, 0f, 0.88f, new Biquad("bp", 1150f, 7f), 0.9f, 0.14f, 1000f, rng);
            Noise(b, 0.05f, 0.80f, new Biquad("bp", 2100f, 9f), 0.35f, 0.12f, 1000f, rng);
            Noise(b, 0f, 0.25f, new Biquad("lp", 380f, 0.8f), 0.30f, 0.01f, 0.12f, rng);
            Am(b, 7.3f, 0.55f);
            Taps(b, new[] { new[] { 0.045f, 0.10f } });
            return Normalize(b, 0.55f);
        }

        static float[] DoorClose()
        {
            var rng = new System.Random(99);
            var b = Buf(0.42f);
            Tone(b, 0f, 0.30f, 115f, 62f, 0.95f, 0.0008f, 0.040f);
            Noise(b, 0f, 0.20f, new Biquad("lp", 900f, 0.8f), 0.65f, 0.0006f, 0.025f, rng);
            Noise(b, 0f, 0.05f, new Biquad("hp", 3200f, 0.7f), 0.40f, 0.0004f, 0.006f, rng);
            Ring(b, 620f, 0.20f, 0.10f, 0.06f);
            Taps(b, new[] { new[] { 0.037f, 0.12f } });
            return Normalize(b, 0.70f);
        }

        static float[] DoorBreak()
        {
            var b = CrateBreak();
            var rng = new System.Random(313);
            // 铰链被扯断的金属声 + 更长的余响
            Ring(b, 380f, 0.9f, 0.20f, 0.28f);
            Ring(b, 705f, 0.7f, 0.14f, 0.20f);
            Noise(b, 0f, 0.5f, new Biquad("lp", 300f, 0.8f), 0.5f, 0.002f, 0.11f, rng);

            var longer = Buf(1.25f);
            for (int i = 0; i < b.Length && i < longer.Length; i++) longer[i] = b[i];
            Taps(longer, new[] { new[] { 0.055f, 0.13f }, new[] { 0.11f, 0.07f } });
            return Normalize(longer, 0.82f);
        }

        static float[] ShotPistol()
        {
            var rng = new System.Random(1);
            var b = Buf(0.50f);
            Noise(b, 0f, 0.34f, new Biquad("lp", 2600f, 0.6f), 1f, 0.0004f, 0.028f, rng);
            Noise(b, 0f, 0.14f, new Biquad("hp", 3400f, 0.7f), 0.60f, 0.0003f, 0.008f, rng);
            Tone(b, 0f, 0.20f, 132f, 42f, 0.95f, 0.0008f, 0.024f);
            Noise(b, 0.03f, 0.35f, new Biquad("lp", 1400f, 0.7f), 0.18f, 0.01f, 0.085f, rng);
            return Normalize(b, 0.92f);
        }

        static float[] ShotRifle()
        {
            var rng = new System.Random(2);
            var b = Buf(0.62f);
            Noise(b, 0f, 0.42f, new Biquad("lp", 3400f, 0.6f), 1f, 0.0003f, 0.034f, rng);
            Noise(b, 0f, 0.18f, new Biquad("hp", 4200f, 0.7f), 0.70f, 0.0002f, 0.010f, rng);
            Noise(b, 0f, 0.08f, new Biquad("bp", 1800f, 1.4f), 0.5f, 0.0002f, 0.006f, rng);
            Tone(b, 0f, 0.24f, 118f, 38f, 0.90f, 0.0008f, 0.028f);
            Noise(b, 0.04f, 0.45f, new Biquad("lp", 1200f, 0.7f), 0.22f, 0.01f, 0.11f, rng);
            return Normalize(b, 0.95f);
        }

        static float[] ShotShotgun()
        {
            var rng = new System.Random(3);
            var b = Buf(0.85f);
            Noise(b, 0f, 0.55f, new Biquad("lp", 2000f, 0.55f), 1f, 0.0005f, 0.048f, rng);
            Noise(b, 0f, 0.20f, new Biquad("hp", 2600f, 0.7f), 0.55f, 0.0003f, 0.014f, rng);
            Tone(b, 0f, 0.34f, 95f, 32f, 1f, 0.001f, 0.042f);
            Noise(b, 0.05f, 0.60f, new Biquad("lp", 900f, 0.7f), 0.26f, 0.012f, 0.15f, rng);
            return Normalize(b, 0.97f);
        }

        static float[] ReloadOut()
        {
            var rng = new System.Random(11);
            var b = Buf(0.30f);
            Noise(b, 0f, 0.06f, new Biquad("bp", 2600f, 3f), 0.85f, 0.0004f, 0.0055f, rng);
            Ring(b, 1180f, 0.18f, 0.30f, 0.045f);
            Ring(b, 1830f, 0.14f, 0.18f, 0.032f);
            Tone(b, 0.03f, 0.10f, 180f, 120f, 0.20f, 0.001f, 0.02f);
            return Normalize(b, 0.55f);
        }

        static float[] ReloadIn()
        {
            var rng = new System.Random(12);
            var b = Buf(0.34f);
            Noise(b, 0f, 0.07f, new Biquad("bp", 2100f, 2.6f), 0.9f, 0.0004f, 0.006f, rng);
            Tone(b, 0f, 0.14f, 210f, 130f, 0.45f, 0.001f, 0.022f);
            Ring(b, 1480f, 0.20f, 0.26f, 0.05f);
            Ring(b, 2360f, 0.12f, 0.14f, 0.03f);
            Noise(b, 0.05f, 0.10f, new Biquad("hp", 3400f, 0.8f), 0.25f, 0.001f, 0.012f, rng);
            return Normalize(b, 0.60f);
        }

        static float[] DryFire()
        {
            var rng = new System.Random(13);
            var b = Buf(0.12f);
            Noise(b, 0f, 0.03f, new Biquad("bp", 3000f, 4f), 0.9f, 0.0002f, 0.0035f, rng);
            Ring(b, 2300f, 0.06f, 0.22f, 0.012f);
            return Normalize(b, 0.45f);
        }

        static float[] MeleeSwing()
        {
            var rng = new System.Random(14);
            var b = Buf(0.26f);
            // 风：两段不同中心频率的带通叠出"扫过"的感觉
            Noise(b, 0f, 0.18f, new Biquad("bp", 700f, 1.1f), 0.75f, 0.045f, 0.055f, rng);
            Noise(b, 0.05f, 0.16f, new Biquad("bp", 1800f, 1.3f), 0.45f, 0.040f, 0.045f, rng);
            return Normalize(b, 0.42f);
        }

        static float[] MeleeHit()
        {
            var rng = new System.Random(15);
            var b = Buf(0.30f);
            Tone(b, 0f, 0.20f, 150f, 55f, 1f, 0.0008f, 0.030f);
            Noise(b, 0f, 0.14f, new Biquad("lp", 1100f, 0.8f), 0.75f, 0.0006f, 0.018f, rng);
            Noise(b, 0f, 0.05f, new Biquad("bp", 2400f, 1.8f), 0.35f, 0.0004f, 0.007f, rng);
            return Normalize(b, 0.75f);
        }

        static float[] PlayerHurt()
        {
            var rng = new System.Random(21);
            var b = Buf(0.42f);
            Tone(b, 0f, 0.34f, 190f, 105f, 0.85f, 0.008f, 0.10f);
            Tone(b, 0f, 0.30f, 285f, 158f, 0.32f, 0.010f, 0.08f);
            Noise(b, 0f, 0.32f, new Biquad("bp", 420f, 1.6f), 0.55f, 0.006f, 0.085f, rng);
            Am(b, 11f, 0.18f);
            return Normalize(b, 0.78f);
        }

        static float[] Bandage()
        {
            var rng = new System.Random(22);
            var b = Buf(0.75f);
            for (int i = 0; i < 5; i++)
                Noise(b, R(rng, 0f, 0.55f), 0.20f, new Biquad("hp", 2200f, 0.7f), 0.55f, 0.05f, 0.075f, rng);
            Noise(b, 0.05f, 0.60f, new Biquad("bp", 3400f, 0.9f), 0.22f, 0.10f, 0.30f, rng);
            return Normalize(b, 0.42f);
        }

        static float[] FlashlightClick()
        {
            var rng = new System.Random(23);
            var b = Buf(0.10f);
            Noise(b, 0f, 0.02f, new Biquad("hp", 2800f, 0.7f), 0.9f, 0.0002f, 0.0025f, rng);
            Ring(b, 3100f, 0.05f, 0.25f, 0.008f);
            return Normalize(b, 0.35f);
        }

        static float[] PickupSfx()
        {
            var rng = new System.Random(24);
            var b = Buf(0.26f);
            Tone(b, 0f, 0.09f, 880f, 900f, 0.45f, 0.004f, 0.035f);
            Tone(b, 0.07f, 0.14f, 1320f, 1340f, 0.40f, 0.004f, 0.045f);
            Noise(b, 0f, 0.06f, new Biquad("hp", 2600f, 0.8f), 0.18f, 0.001f, 0.010f, rng);
            return Normalize(b, 0.45f);
        }

        static float[] CraftSfx()
        {
            var rng = new System.Random(25);
            var b = Buf(0.55f);
            for (int i = 0; i < 2; i++)
            {
                float t = i == 0 ? 0f : 0.16f;
                Noise(b, t, 0.10f, new Biquad("bp", 900f, 2f), 0.8f, 0.0006f, 0.012f, rng);
                Tone(b, t, 0.12f, 260f, 200f, 0.35f, 0.001f, 0.020f);
            }
            return Normalize(b, 0.50f);
        }

        static float[] HitSmall()
        {
            var rng = new System.Random(26);
            var b = Buf(0.22f);
            Tone(b, 0f, 0.16f, 240f, 150f, 0.7f, 0.004f, 0.040f);
            Noise(b, 0f, 0.14f, new Biquad("bp", 700f, 1.4f), 0.5f, 0.003f, 0.035f, rng);
            return Normalize(b, 0.40f);
        }

        static float[] ZombieGrowl(int seed, float dur, float f0)
        {
            var rng = new System.Random(seed);
            var b = Buf(dur);
            Noise(b, 0f, dur * 0.95f, new Biquad("bp", 260f, 1.5f), 0.85f, 0.12f, dur * 0.55f, rng);
            Tone(b, 0f, dur * 0.9f, f0, f0 * 0.72f, 0.45f, 0.10f, dur * 0.5f);
            Noise(b, 0f, dur * 0.9f, new Biquad("bp", 900f, 2.2f), 0.28f, 0.14f, dur * 0.45f, rng);
            Am(b, R(rng, 5f, 8.5f), 0.22f);

            int fade = Mathf.Max(1, (int)(0.06f * SR));
            for (int i = 0; i < fade && i < b.Length; i++)
            {
                float g = i / (float)fade;
                b[i] *= g;
                b[b.Length - 1 - i] *= g;
            }
            return Normalize(b, 0.62f);
        }

        static float[] ZombieHurt()
        {
            var rng = new System.Random(31);
            var b = Buf(0.40f);
            Tone(b, 0f, 0.30f, 165f, 255f, 0.6f, 0.006f, 0.070f);
            Noise(b, 0f, 0.28f, new Biquad("bp", 620f, 1.6f), 0.75f, 0.005f, 0.060f, rng);
            Noise(b, 0.02f, 0.22f, new Biquad("bp", 1500f, 2.4f), 0.30f, 0.008f, 0.050f, rng);
            Am(b, 9f, 0.20f);
            return Normalize(b, 0.70f);
        }

        static float[] ZombieAttack()
        {
            var rng = new System.Random(32);
            var b = Buf(0.34f);
            Noise(b, 0f, 0.30f, new Biquad("bp", 520f, 1.3f), 0.95f, 0.004f, 0.055f, rng);
            Tone(b, 0f, 0.22f, 210f, 130f, 0.45f, 0.004f, 0.045f);
            Noise(b, 0.06f, 0.20f, new Biquad("bp", 1800f, 1.8f), 0.35f, 0.02f, 0.045f, rng);
            return Normalize(b, 0.72f);
        }

        static float[] UiClick()
        {
            var b = Buf(0.07f);
            Tone(b, 0f, 0.050f, 1400f, 1300f, 0.6f, 0.0015f, 0.012f);
            Tone(b, 0f, 0.035f, 2100f, 2000f, 0.25f, 0.001f, 0.008f);
            return Normalize(b, 0.30f);
        }

        static float R(System.Random rng, float a, float b) => a + (float)rng.NextDouble() * (b - a);
    }
}
