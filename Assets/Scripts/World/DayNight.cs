using UnityEngine;

namespace NarrowEscape.World
{
    /// <summary>
    /// 昼夜循环 + 天空 + 光影总控（原 Godot 版 day_night.gd 的移植）。
    ///
    /// 一台平行光白天当太阳、夜里翻到对面当月亮；
    /// 天空是自绘的 SkyDayNight.shader，环境光 / 雾 / 曝光都跟着时间走 ——
    /// 全部在这一个文件里调，免得散落在场景里改不动。
    ///
    /// 时间约定（TimeOfDay 0~1）：
    ///   0.00 午夜   0.25 日出   0.50 正午   0.75 日落
    /// 一天长度由 MinutesPerDay 控制（默认 16 分钟一整天）。
    /// </summary>
    public sealed class DayNight : MonoBehaviour
    {
        public static DayNight Instance { get; private set; }

        [Header("时间")]
        public float MinutesPerDay = 16f;      // 一整天多少现实分钟
        public int StartDay = 1;
        [Range(0f, 0.999f)] public float StartTime = 0.34f;   // 早上 8 点出头
        public bool AutoAdvance = true;

        [Header("天空")]
        [Range(0f, 1f)] public float CloudAmount = 0.34f;
        public float CloudDriftSpeed = 0.0045f;
        public float ExposureBias;

        public int Day { get; private set; } = 1;
        public float TimeOfDay { get; private set; } = 0.34f;
        public float PlaySeconds { get; private set; }

        static readonly Color DaySunColor = new Color(1.00f, 0.96f, 0.90f);
        static readonly Color DuskSunColor = new Color(1.00f, 0.55f, 0.26f);
        static readonly Color MoonColor = new Color(0.56f, 0.68f, 1.00f);
        static readonly Color DayZenith = new Color(0.13f, 0.27f, 0.52f);
        static readonly Color DayHorizon = new Color(0.56f, 0.64f, 0.72f);
        static readonly Color NightZenith = new Color(0.018f, 0.026f, 0.062f);
        static readonly Color NightHorizon = new Color(0.055f, 0.075f, 0.120f);

        Light _sun;
        Material _sky;
        float _cloudT;

        static readonly int ZenithId = Shader.PropertyToID("_ZenithColor");
        static readonly int HorizonId = Shader.PropertyToID("_HorizonColor");
        static readonly int GroundId = Shader.PropertyToID("_GroundColor");
        static readonly int SunsetId = Shader.PropertyToID("_SunsetColor");
        static readonly int SunDirId = Shader.PropertyToID("_SunDir");
        static readonly int MoonDirId = Shader.PropertyToID("_MoonDir");
        static readonly int SunsetFId = Shader.PropertyToID("_Sunset");
        static readonly int NightFId = Shader.PropertyToID("_Night");
        static readonly int StarId = Shader.PropertyToID("_StarAmount");
        static readonly int CloudId = Shader.PropertyToID("_CloudAmount");
        static readonly int CloudDriftId = Shader.PropertyToID("_CloudDrift");
        static readonly int CloudLitId = Shader.PropertyToID("_CloudLit");
        static readonly int ExposureId = Shader.PropertyToID("_Exposure");

        void Awake()
        {
            Instance = this;
            Day = Mathf.Max(StartDay, 1);
            TimeOfDay = Mathf.Clamp(StartTime, 0f, 0.999f);
            BuildSky();
            Apply();
        }

        void BuildSky()
        {
            var shader = Shader.Find("NarrowEscape/SkyDayNight");
            if (shader == null)
            {
                Debug.LogWarning("[env] 找不到 NarrowEscape/SkyDayNight，天空退回默认");
                return;
            }
            _sky = new Material(shader) { name = "SkyDayNight" };
            RenderSettings.skybox = _sky;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;

            // 天空当环境光来源，但不想每帧重建 cubemap：动态 GI 关掉，靠 Trilight 的手动色
            RenderSettings.ambientIntensity = 1f;
        }

        /// <summary>Bootstrap 把场景里那盏平行光交进来。</summary>
        public void Bind(Light sun) { _sun = sun; Apply(); }

        void Update()
        {
            float dt = Time.deltaTime;
            PlaySeconds += dt;
            if (!AutoAdvance) return;

            float dayLen = Mathf.Max(MinutesPerDay, 0.2f) * 60f;
            TimeOfDay += dt / dayLen;
            while (TimeOfDay >= 1f)
            {
                TimeOfDay -= 1f;
                Day++;
            }
            _cloudT += dt * CloudDriftSpeed * 10f;
            Apply();
        }

        // =========================================================== 对外接口
        public void SetTime(float t)
        {
            TimeOfDay = Mathf.Repeat(t, 1f);
            Apply();
        }

        public void SkipHours(float h) => SetTime(TimeOfDay + h / 24f);

        public void SetDay(int d)
        {
            Day = Mathf.Max(d, 1);
            Apply();
        }

        public bool IsNight()
        {
            float elev = Mathf.Sin((TimeOfDay - 0.25f) * Mathf.PI * 2f);
            return elev < -0.02f;
        }

        /// <summary>"第 3 天  14:20"</summary>
        public string ClockText()
        {
            int totalMin = Mathf.RoundToInt(TimeOfDay * 1440f);
            int hh = totalMin / 60 % 24;
            int mm = totalMin % 60;
            return $"第 {Day} 天  {hh:00}:{mm:00}";
        }

        public struct State
        {
            public int Day;
            public float TimeOfDay;
            public float MinutesPerDay;
        }

        public State ToState() => new State { Day = Day, TimeOfDay = TimeOfDay, MinutesPerDay = MinutesPerDay };

        public void ApplyState(State s)
        {
            Day = Mathf.Max(s.Day, 1);
            TimeOfDay = Mathf.Clamp(s.TimeOfDay, 0f, 0.999f);
            MinutesPerDay = Mathf.Max(s.MinutesPerDay, 0.2f);
            PlaySeconds = 0f;
            Apply();
        }

        // =========================================================== 每帧应用
        void Apply()
        {
            float a = (TimeOfDay - 0.25f) * Mathf.PI * 2f;
            float elev = Mathf.Sin(a);      // -1 午夜 .. 1 正午
            float east = Mathf.Cos(a);      // 1 日出 .. -1 日落
            Vector3 dir = new Vector3(east, elev, 0.42f).normalized;

            float dayF = Mathf.Clamp01(elev * 1.6f + 0.30f);        // 白昼强度
            float nightF = Mathf.Clamp01(-elev * 2.4f);              // 夜晚强度
            float duskF = Mathf.Clamp01(1f - Mathf.Abs(elev) * 5f);  // 贴地平线 = 朝霞/晚霞

            // ---------------------------------------------------- 光源
            if (_sun != null)
            {
                // 太阳落下去以后把灯翻到对面当月亮：夜路也有方向和影子
                Vector3 lightDir = elev > -0.04f ? dir : -dir;
                // Unity 平行光沿 transform.forward 方向射出去（forward = 光线前进方向），
                // 而 lightDir 是"指向太阳"的方向，所以这里必须取反；之前漏了负号，
                // 光从地底下往上照，地面只能吃到环境光（偏暗）、人物背面被天空反射打出白边（偏亮）。
                _sun.transform.rotation = Quaternion.LookRotation(-lightDir, Vector3.up);

                if (elev > -0.04f)
                {
                    _sun.color = Color.Lerp(DaySunColor, DuskSunColor, duskF * 0.9f);
                    // 2.05 已经能把地表推到"晒得发白"，再高人物就直接过曝成一块白板
                    _sun.intensity = 0.05f + 2.05f * dayF;
                }
                else
                {
                    _sun.color = MoonColor;
                    _sun.intensity = 0.22f + 0.12f * nightF;
                }
            }

            // ---------------------------------------------------- 天空
            if (_sky != null)
            {
                Color horizon = Color.Lerp(NightHorizon, DayHorizon, dayF);
                horizon = Color.Lerp(horizon, new Color(0.98f, 0.56f, 0.30f), duskF * 0.55f);
                Color zenith = Color.Lerp(NightZenith, DayZenith, dayF);
                zenith = Color.Lerp(zenith, new Color(0.35f, 0.30f, 0.42f), duskF * 0.25f);

                _sky.SetColor(ZenithId, zenith);
                _sky.SetColor(HorizonId, horizon);
                _sky.SetColor(GroundId, Color.Lerp(new Color(0.045f, 0.045f, 0.042f),
                                                   new Color(0.09f, 0.09f, 0.085f), dayF));
                _sky.SetColor(SunsetId, new Color(0.99f, 0.52f, 0.22f));
                _sky.SetVector(SunDirId, dir);
                _sky.SetVector(MoonDirId, -dir);
                _sky.SetFloat(SunsetFId, duskF);
                _sky.SetFloat(NightFId, nightF);
                _sky.SetFloat(StarId, Mathf.Clamp01(-elev * 2.2f));
                _sky.SetFloat(CloudId, CloudAmount);
                _sky.SetFloat(CloudDriftId, _cloudT);
                _sky.SetColor(CloudLitId, Color.Lerp(new Color(0.97f, 0.96f, 0.94f),
                                                     new Color(0.85f, 0.55f, 0.42f), duskF * 0.6f));
                _sky.SetFloat(ExposureId, 0.92f + 0.14f * nightF + ExposureBias);
            }

            // ---------------------------------------------------- 环境光 / 雾
            var ambient = Color.Lerp(new Color(0.32f, 0.36f, 0.50f), new Color(0.50f, 0.54f, 0.60f), dayF);
            RenderSettings.ambientSkyColor = ambient;
            RenderSettings.ambientEquatorColor = Color.Lerp(ambient, new Color(0.31f, 0.33f, 0.30f), 0.45f);
            RenderSettings.ambientGroundColor = Color.Lerp(new Color(0.10f, 0.10f, 0.09f),
                                                           new Color(0.18f, 0.17f, 0.15f), dayF);

            var fogC = Color.Lerp(ambient, new Color(0.62f, 0.66f, 0.70f), dayF * 0.8f);
            fogC = Color.Lerp(fogC, new Color(0.85f, 0.55f, 0.38f), duskF * 0.35f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = fogC;
            // 夜里雾更"厚"：远处不必变成纯黑，糊一层就够了
            RenderSettings.fogEndDistance = Mathf.Lerp(430f, 300f, nightF);
            RenderSettings.fogStartDistance = Mathf.Lerp(95f, 55f, nightF);
        }
    }
}
