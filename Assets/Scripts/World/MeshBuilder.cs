using System.Collections.Generic;
using UnityEngine;

namespace NarrowEscape.World
{
    /// <summary>
    /// 按材质累积三角面，最后合成一个带多子网格的 Mesh。
    ///
    /// 为什么不用 GameObject.CreatePrimitive(Cube)：
    ///   1) 基础立方体的 UV 每个面都是 0~1，一堵 12m 的墙贴砖纹会被拉伸成 12 倍的砖 ——
    ///      这是"程序化盒子"一眼看去像占位模型的主因。这里按面尺寸乘 uvTiles 生成 UV，
    ///      纹理密度在全世界一致（1 格 ≈ 2.85m，与 Godot 版 uv_scale 0.35 相同）。
    ///   2) 一个建筑几百个盒子各是一个 MeshRenderer，就是几百次 draw call。
    ///      合成一个 Mesh + 少量子网格，手机上这点最值钱。
    /// </summary>
    public class MeshBuilder
    {
        struct Surf
        {
            public List<Vector3> V;
            public List<Vector3> N;
            public List<Vector2> UV;
            public List<int> T;
        }

        readonly Dictionary<string, Surf> _surfs = new Dictionary<string, Surf>();
        readonly List<string> _order = new List<string>();

        public int TriangleCount { get; private set; }

        Surf Get(string mat)
        {
            if (_surfs.TryGetValue(mat, out var s)) return s;
            s = new Surf
            {
                V = new List<Vector3>(256),
                N = new List<Vector3>(256),
                UV = new List<Vector2>(256),
                T = new List<int>(384),
            };
            _surfs[mat] = s;
            _order.Add(mat);
            return s;
        }

        void Quad(string mat, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n,
                  float uw, float uh, float uvTiles)
        {
            var s = Get(mat);
            int i = s.V.Count;
            s.V.Add(a); s.V.Add(b); s.V.Add(c); s.V.Add(d);
            for (int k = 0; k < 4; k++) s.N.Add(n);
            // UV 用面尺寸（米）× 每米格数：纹理在大小不同的物体上密度一致
            float u = uw * uvTiles;
            float v = uh * uvTiles;
            s.UV.Add(new Vector2(0f, 0f));
            s.UV.Add(new Vector2(u, 0f));
            s.UV.Add(new Vector2(u, v));
            s.UV.Add(new Vector2(0f, v));
            s.T.Add(i); s.T.Add(i + 1); s.T.Add(i + 2);
            s.T.Add(i); s.T.Add(i + 2); s.T.Add(i + 3);
            TriangleCount += 2;
        }

        /// <summary>轴对齐/带朝向的盒子。pos 是中心点。</summary>
        public void Box(string mat, Vector3 size, Vector3 pos, Quaternion rot, float uvTiles)
        {
            Vector3 h = size * 0.5f;
            // 八个角（本地坐标），再旋到世界
            Vector3 p000 = rot * new Vector3(-h.x, -h.y, -h.z) + pos;
            Vector3 p100 = rot * new Vector3(h.x, -h.y, -h.z) + pos;
            Vector3 p110 = rot * new Vector3(h.x, h.y, -h.z) + pos;
            Vector3 p010 = rot * new Vector3(-h.x, h.y, -h.z) + pos;
            Vector3 p001 = rot * new Vector3(-h.x, -h.y, h.z) + pos;
            Vector3 p101 = rot * new Vector3(h.x, -h.y, h.z) + pos;
            Vector3 p111 = rot * new Vector3(h.x, h.y, h.z) + pos;
            Vector3 p011 = rot * new Vector3(-h.x, h.y, h.z) + pos;

            Vector3 ax = rot * Vector3.right;
            Vector3 ay = rot * Vector3.up;
            Vector3 az = rot * Vector3.forward;

            // 每面逆时针（Unity 左手系，正面朝外）
            Quad(mat, p001, p101, p111, p011, -az, size.x, size.y, uvTiles); // -Z
            Quad(mat, p100, p000, p010, p110, -ax, size.z, size.y, uvTiles); // -X
            Quad(mat, p000, p001, p011, p010, -ay, size.x, size.z, uvTiles); // -Y
            Quad(mat, p101, p100, p110, p111, ax, size.z, size.y, uvTiles);  // +X
            Quad(mat, p011, p111, p110, p010, ay, size.x, size.z, uvTiles);  // +Y
            Quad(mat, p000, p100, p101, p001, az, size.x, size.y, uvTiles);  // +Z
        }

        public void Box(string mat, Vector3 size, Vector3 pos, Vector3 eulerDeg, float uvTiles)
            => Box(mat, size, pos, Quaternion.Euler(eulerDeg), uvTiles);

        /// <summary>单片四边形（玻璃、招牌、贴片），法线朝 rot 的 +Z。</summary>
        public void Quad(string mat, Vector2 size, Vector3 pos, Quaternion rot, float uvTiles)
        {
            Vector3 hx = rot * new Vector3(size.x * 0.5f, 0f, 0f);
            Vector3 hy = rot * new Vector3(0f, size.y * 0.5f, 0f);
            Vector3 n = rot * Vector3.forward;
            Quad(mat, pos - hx - hy, pos + hx - hy, pos + hx + hy, pos - hx + hy, n, size.x, size.y, uvTiles);
        }

        public void Quad(string mat, Vector2 size, Vector3 pos, Vector3 eulerDeg, float uvTiles)
            => Quad(mat, size, pos, Quaternion.Euler(eulerDeg), uvTiles);

        /// <summary>圆柱/圆台（树干、桶、轮胎、灯杆、加油机）。</summary>
        public void Cylinder(string mat, float rBottom, float rTop, float height, int segs,
                             Vector3 pos, Quaternion rot, float uvTiles, bool caps = true)
        {
            if (segs < 6) segs = 6;
            for (int i = 0; i < segs; i++)
            {
                float a0 = Mathf.PI * 2f * i / segs;
                float a1 = Mathf.PI * 2f * (i + 1) / segs;
                Vector3 d0 = new Vector3(Mathf.Cos(a0), 0f, -Mathf.Sin(a0));
                Vector3 d1 = new Vector3(Mathf.Cos(a1), 0f, -Mathf.Sin(a1));
                Vector3 b0 = rot * new Vector3(d0.x * rBottom, -height * 0.5f, d0.z * rBottom) + pos;
                Vector3 b1 = rot * new Vector3(d1.x * rBottom, -height * 0.5f, d1.z * rBottom) + pos;
                Vector3 t0 = rot * new Vector3(d0.x * rTop, height * 0.5f, d0.z * rTop) + pos;
                Vector3 t1 = rot * new Vector3(d1.x * rTop, height * 0.5f, d1.z * rTop) + pos;
                Vector3 n = rot * ((d0 + d1) * 0.5f);
                float side = Mathf.PI * 2f * ((rBottom + rTop) * 0.5f) / segs; // 每片弧长
                Quad(mat, b0, b1, t1, t0, n.normalized, side, height, uvTiles);
            }
            if (!caps) return;
            Vector3 up = rot * Vector3.up;
            Vector3 dn = -up;
            for (int i = 0; i < segs; i++)
            {
                float a0 = Mathf.PI * 2f * i / segs;
                float a1 = Mathf.PI * 2f * (i + 1) / segs;
                Vector3 d0 = new Vector3(Mathf.Cos(a0), 0f, -Mathf.Sin(a0));
                Vector3 d1 = new Vector3(Mathf.Cos(a1), 0f, -Mathf.Sin(a1));
                Vector3 top = rot * new Vector3(0f, height * 0.5f, 0f) + pos;
                Vector3 bot = rot * new Vector3(0f, -height * 0.5f, 0f) + pos;
                Vector3 t0 = rot * new Vector3(d0.x * rTop, height * 0.5f, d0.z * rTop) + pos;
                Vector3 t1 = rot * new Vector3(d1.x * rTop, height * 0.5f, d1.z * rTop) + pos;
                Vector3 b0 = rot * new Vector3(d0.x * rBottom, -height * 0.5f, d0.z * rBottom) + pos;
                Vector3 b1 = rot * new Vector3(d1.x * rBottom, -height * 0.5f, d1.z * rBottom) + pos;
                if (rTop > 0.001f)
                    Quad(mat, top, t0, t1, top, up, rTop * 1.6f, rTop * 1.6f, uvTiles);
                if (rBottom > 0.001f)
                    Quad(mat, bot, b1, b0, bot, dn, rBottom * 1.6f, rBottom * 1.6f, uvTiles);
            }
        }

        public bool IsEmpty => _surfs.Count == 0;

        /// <summary>合成 Mesh 并挂到 host 上。mats 由 MatLib 提供。</summary>
        public Mesh Commit(GameObject host, bool meshCollider, Material fallback)
        {
            if (IsEmpty) return null;

            var mesh = new Mesh { name = host.name + "_mesh" };
            // 城市一栋楼几千顶点，用 16 位索引会溢出，直接开 32 位
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;

            int n = _order.Count;
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var uvs = new List<Vector2>();
            var subs = new int[n][];
            var mats = new Material[n];
            int baseV = 0;

            for (int k = 0; k < n; k++)
            {
                string key = _order[k];
                Surf s = _surfs[key];
                verts.AddRange(s.V);
                norms.AddRange(s.N);
                uvs.AddRange(s.UV);
                int[] t = new int[s.T.Count];
                for (int i = 0; i < t.Length; i++) t[i] = s.T[i] + baseV;
                subs[k] = t;
                mats[k] = MatLib.Get(key) ?? fallback;
                baseV += s.V.Count;
            }

            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.subMeshCount = n;
            for (int k = 0; k < n; k++) mesh.SetTriangles(subs[k], k, false);
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();

            var mr = host.AddComponent<MeshRenderer>();
            mr.sharedMaterials = mats;
            var mf = host.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;

            if (meshCollider)
            {
                // 一栋楼一个 MeshCollider，比几百个 BoxCollider 便宜，也不用逐块对齐
                var mc = host.AddComponent<MeshCollider>();
                mc.sharedMesh = mesh;
                mc.convex = false;
            }
            return mesh;
        }
    }
}
