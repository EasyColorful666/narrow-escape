using System.Collections.Generic;
using UnityEngine;

namespace NarrowEscape.Fx
{
    /// <summary>
    /// 重型武器挥击残影（原 Godot 版 melee_trail.gd 的移植）。
    ///
    /// 跟着武器前端采样一串点，拉成一条会淡出的带状拖尾。
    /// 只有斧头 / 石锤这种"抡起来"的武器才开 —— 匕首捅刺几乎看不出轨迹，
    /// 开了反而糊成一片。
    ///
    /// 采样点用世界坐标（本节点自身不动），所以挂在手下、跟着骨骼甩也不会被带歪。
    /// </summary>
    public sealed class MeleeTrail : MonoBehaviour
    {
        const int MaxPts = 26;
        const float Life = 0.20f;
        const float Width = 0.022f;

        struct Pt { public Vector3 P; public float T; }

        readonly List<Pt> _pts = new List<Pt>();
        Mesh _mesh;
        MeshFilter _mf;
        MeshRenderer _mr;
        Material _mat;

        Vector3[] _verts;
        Color[] _cols;
        int[] _tris;

        Color _color = new Color(0.95f, 0.92f, 0.80f, 1f);
        bool _on;

        void Awake()
        {
            _verts = new Vector3[MaxPts * 2];
            _cols = new Color[MaxPts * 2];
            _tris = new int[(MaxPts - 1) * 6];

            _mesh = new Mesh { name = "melee_trail" };
            _mesh.MarkDynamic();

            _mf = gameObject.GetComponent<MeshFilter>();
            if (_mf == null) _mf = gameObject.AddComponent<MeshFilter>();
            _mf.sharedMesh = _mesh;

            _mr = gameObject.GetComponent<MeshRenderer>();
            if (_mr == null) _mr = gameObject.AddComponent<MeshRenderer>();
            _mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _mr.receiveShadows = false;

            var shader = Shader.Find("NarrowEscape/VertexAlpha");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            _mat = new Material(shader) { name = "melee_trail_mat" };
            _mat.renderQueue = 3000;
            _mr.sharedMaterial = _mat;

            transform.position = Vector3.zero;
            transform.rotation = Quaternion.identity;
            transform.localScale = Vector3.one;
        }

        public void Begin(Color color)
        {
            _color = color;
            _on = true;
            _pts.Clear();
        }

        public void Push(Vector3 p)
        {
            if (!_on) return;
            // 太近的点不要，否则刀尖停住时会挤出三角面
            if (_pts.Count > 0 && (_pts[_pts.Count - 1].P - p).sqrMagnitude < 0.012f * 0.012f) return;
            _pts.Add(new Pt { P = p, T = 0f });
            while (_pts.Count > MaxPts) _pts.RemoveAt(0);
        }

        public void End() { _on = false; }

        public void Clear()
        {
            _on = false;
            _pts.Clear();
            _mesh.Clear();
        }

        void Update()
        {
            if (_pts.Count == 0) return;

            float dt = Time.deltaTime;
            for (int i = 0; i < _pts.Count; i++)
            {
                var pt = _pts[i];
                pt.T += dt;
                _pts[i] = pt;
            }
            while (_pts.Count > 0 && _pts[0].T > Life) _pts.RemoveAt(0);

            var cam = Camera.main;
            if (cam == null || _pts.Count < 2)
            {
                _mesh.Clear();
                return;
            }

            Vector3 eye = cam.transform.position;
            int n = _pts.Count;

            for (int i = 0; i < n; i++)
            {
                Vector3 p = _pts[i].P;
                Vector3 prev = _pts[Mathf.Max(i - 1, 0)].P;
                Vector3 next = _pts[Mathf.Min(i + 1, n - 1)].P;

                Vector3 dir = next - prev;
                if (dir.sqrMagnitude < 1e-6f) dir = Vector3.up;
                dir.Normalize();

                Vector3 side = Vector3.Cross(dir, eye - p);
                if (side.sqrMagnitude < 1e-6f) side = Vector3.right;
                side.Normalize();

                float k = Mathf.Clamp01(1f - _pts[i].T / Life);
                float w = Width * (0.18f + 0.82f * k);
                var c = new Color(_color.r, _color.g, _color.b, Mathf.Pow(k, 1.8f) * 0.55f);

                _verts[i * 2] = p + side * w;
                _verts[i * 2 + 1] = p - side * w;
                _cols[i * 2] = c;
                _cols[i * 2 + 1] = c;
            }

            int ti = 0;
            for (int i = 0; i < n - 1; i++)
            {
                int a = i * 2, b = a + 1, cc = a + 2, d = a + 3;
                _tris[ti++] = a; _tris[ti++] = cc; _tris[ti++] = b;
                _tris[ti++] = b; _tris[ti++] = cc; _tris[ti++] = d;
            }

            _mesh.Clear();
            _mesh.vertices = _verts;
            _mesh.colors = _cols;
            _mesh.triangles = _tris.SubArray(0, ti);
            _mesh.RecalculateBounds();
        }
    }

    internal static class ArrayExt
    {
        public static T[] SubArray<T>(this T[] src, int start, int len)
        {
            var dst = new T[len];
            System.Array.Copy(src, start, dst, 0, len);
            return dst;
        }
    }
}
