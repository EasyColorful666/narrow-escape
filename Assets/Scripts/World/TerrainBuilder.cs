using System.Collections;
using UnityEngine;

namespace NarrowEscape
{
    /// <summary>
    /// 运行时生成海岛网格与碰撞。768m 见方切成 4×4 块，每块 192m：
    /// 一整块会让视锥剔除彻底失效（站在城里也要提交整张图的绘制），
    /// 切太碎又会让 draw call 暴涨 —— 16 块是这两头之间的平衡点。
    ///
    /// 每块一个 MeshCollider。Unity 的 MeshCollider 是烘焙式的，WebGL 上
    /// 现场 cook 有成本，所以按块分帧建，不要一帧之内把 16 块全点着。
    /// </summary>
    public sealed class TerrainBuilder : MonoBehaviour
    {
        [Tooltip("每帧最多花多少毫秒建地形。低配手机建议 4~6ms。")]
        public float FrameBudgetMs = 5f;

        public Material TerrainMaterial;

        public int ChunkCount { get; private set; }
        public float LastBuildMs { get; private set; }

        private Transform _root;

        public IEnumerator BuildAsync()
        {
            float start = Time.realtimeSinceStartup;

            _root = new GameObject("TerrainChunks").transform;
            _root.SetParent(transform, false);

            int n = GameConfig.ChunksPerAxis;
            int built = 0;

            for (int cz = 0; cz < n; cz++)
            {
                for (int cx = 0; cx < n; cx++)
                {
                    BuildChunk(cx, cz);
                    built++;
                    ChunkCount = built;

                    if (Time.realtimeSinceStartup - start >= FrameBudgetMs / 1000f)
                    {
                        yield return null;
                        start = Time.realtimeSinceStartup;
                    }
                }
            }

            BuildWater();
            LastBuildMs = (Time.realtimeSinceStartup - start) * 1000f;
        }

        private void BuildChunk(int cx, int cz)
        {
            const int step = 3;                                  // 3m 一个格点
            int quads = Mathf.RoundToInt(GameConfig.ChunkSize) / step;   // 64
            int side = quads + 1;                                // 65 个点

            var vertices = new Vector3[side * side];
            var normals = new Vector3[side * side];
            var uvs = new Vector2[side * side];
            var colors = new Color[side * side];
            var triangles = new int[quads * quads * 6];

            float ox = -GameConfig.Half + cx * GameConfig.ChunkSize;
            float oz = -GameConfig.Half + cz * GameConfig.ChunkSize;

            for (int iz = 0; iz < side; iz++)
            {
                for (int ix = 0; ix < side; ix++)
                {
                    int i = iz * side + ix;
                    float x = ox + ix * step;
                    float z = oz + iz * step;
                    vertices[i] = new Vector3(x, IslandTerrain.HeightAt(x, z), z);
                    normals[i] = IslandTerrain.NormalAt(x, z);
                    // 20m 一张贴图：世界坐标直接当 UV，相邻块之间不会接缝
                    uvs[i] = new Vector2(x * 0.05f, z * 0.05f);
                    colors[i] = GroundWeights(x, z, vertices[i].y, normals[i]);
                }
            }

            int t = 0;
            for (int iz = 0; iz < quads; iz++)
            {
                for (int ix = 0; ix < quads; ix++)
                {
                    int bl = iz * side + ix;
                    int br = bl + 1;
                    int tl = bl + side;
                    int tr = tl + 1;

                    // Unity 是顺时针为正面（左手系），和 Godot 的绕序相反
                    triangles[t++] = bl; triangles[t++] = tl; triangles[t++] = br;
                    triangles[t++] = br; triangles[t++] = tl; triangles[t++] = tr;
                }
            }

            var mesh = new Mesh { name = $"Terrain_{cx}_{cz}" };
            mesh.vertices = vertices;
            mesh.normals = normals;
            mesh.uv = uvs;
            mesh.colors = colors;
            mesh.triangles = triangles;
            mesh.RecalculateBounds();

            var go = new GameObject($"Chunk_{cx}_{cz}");
            go.transform.SetParent(_root, false);
            go.isStatic = true;

            var filter = go.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;

            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = TerrainMaterial;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            renderer.receiveShadows = true;

            var collider = go.AddComponent<MeshCollider>();
            collider.sharedMesh = mesh;
        }

        /// <summary>
        /// 顶点权重：R 草 / G 土 / B 沙。三条规则叠加 ——
        /// 越靠海边越是沙、越陡越是土、其余是草。权重不归一化，
        /// 着色器里再除总和，这样过渡带能自然交叠。
        /// </summary>
        private static Color GroundWeights(float x, float z, float y, Vector3 n)
        {
            float r = Mathf.Sqrt(x * x + z * z);

            // 沙滩：只认靠海岸线一圈。原版 splat 里根本没有沙，整岛底色都是草；
            // 以前这里额外按高度判沙（y < SeaLevel+1.6），可起始小镇台地就只有
            // 0m 上下，结果整个镇子连脚下的平地都被判成沙地，颜色发黄发灰。
            float beach = Mathf.Clamp01((r - (GameConfig.LandR - 30f)) / 30f);

            // 土：坡度大的地方（坡面留不住草）
            float slope = 1f - Mathf.Clamp01(n.y);
            float dirt = Mathf.Clamp01((slope - 0.16f) / 0.30f);
            // 高处也多土：山脊没什么草
            dirt = Mathf.Max(dirt, Mathf.Clamp01((y - 5.2f) / 3.5f) * 0.8f);

            float sand = beach;
            float g = Mathf.Clamp01(1f - sand - dirt);
            return new Color(g, dirt, sand, 1f);
        }

        private void BuildWater()
        {
            var water = GameObject.CreatePrimitive(PrimitiveType.Quad);
            water.name = "Water";
            water.transform.SetParent(transform, false);
            water.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            water.transform.position = new Vector3(0f, GameConfig.SeaLevel, 0f);
            water.transform.localScale = new Vector3(GameConfig.WorldSize * 1.4f, GameConfig.WorldSize * 1.4f, 1f);

            var col = water.GetComponent<Collider>();
            if (col != null) Destroy(col);   // 水不参与碰撞：空气墙负责挡人

            var renderer = water.GetComponent<MeshRenderer>();
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;

            var mat = new Material(Shader.Find("Standard"));
            mat.color = new Color(0.09f, 0.19f, 0.24f, 1f);
            mat.SetFloat("_Glossiness", 0.86f);
            mat.SetFloat("_Metallic", 0.05f);
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.SetFloat("_Mode", 3f);            // Standard 的 Transparent 模式
            mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            mat.SetInt("_ZWrite", 0);
            mat.DisableKeyword("_ALPHATEST_ON");
            mat.EnableKeyword("_ALPHABLEND_ON");
            mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            // 队列必须在混合模式设好之后再排，否则会触发"队列超出允许范围"并被重置为不透明
            mat.renderQueue = 3000;
            renderer.sharedMaterial = mat;
        }
    }
}
