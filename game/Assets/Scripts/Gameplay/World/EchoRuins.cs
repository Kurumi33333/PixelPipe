using UnityEngine;

namespace EchoDemo
{
    /// <summary>Lightweight forest edge ruins and a hidden off path cache.</summary>
    public sealed class EchoRuins : MonoBehaviour
    {
        bool created;
        EchoPlayer player;
        Transform rune;
        Transform cacheGlow;
        Vector3 ruinsPoint;
        Vector3 cachePoint;

        public static void Install()
        {
            if (FindFirstObjectByType<EchoRuins>()) return;
            new GameObject("ForestRuins").AddComponent<EchoRuins>();
        }

#if UNITY_EDITOR
        public static void BakeInEditor(Transform worldGenRoot)
        {
            var ruinsRoot = new GameObject("ForestRuins");
            if (worldGenRoot) ruinsRoot.transform.SetParent(worldGenRoot, false);
            Vector3 rp = PointStatic(75f, -12f);
            Vector3 cp = PointStatic(81f, -17f);
            BuildStoneCircleUnder(ruinsRoot.transform, rp);
            BuildGlowUnder(ruinsRoot.transform, "ruins_rune", rp + Vector3.up * 0.16f, new Color(0.25f, 1f, 0.86f, 0.9f), 0.42f);
            BuildGlowUnder(ruinsRoot.transform, "hidden_cache_glow", cp + Vector3.up * 0.22f, new Color(1f, 0.73f, 0.28f, 0.78f), 0.28f);
            ruinsRoot.AddComponent<EchoRuins>();
        }
#endif

        void Start()
        {
            player = FindFirstObjectByType<EchoPlayer>();
            if (!player || created) return;
            created = true;

            ruinsPoint = Point(75f, -12f);
            cachePoint = Point(81f, -17f); // about 6 m from the path beside the ruins
            if (EchoValleySceneManifest.IsAnyLoadedValleyBaked())
            {
                var existingRune = transform.Find("ruins_rune");
                var existingCache = transform.Find("hidden_cache_glow");
                if (existingRune)
                {
                    rune = existingRune;
                    ruinsPoint = new Vector3(existingRune.position.x, EchoTerrain.Height(existingRune.position.x, existingRune.position.z), existingRune.position.z);
                }
                if (existingCache)
                {
                    cacheGlow = existingCache;
                    cachePoint = new Vector3(existingCache.position.x, EchoTerrain.Height(existingCache.position.x, existingCache.position.z), existingCache.position.z);
                }
                return;
            }

            BuildStoneCircleUnder(null, ruinsPoint);
            rune = BuildGlowUnder(null, "ruins_rune", ruinsPoint + Vector3.up * 0.16f, new Color(0.25f, 1f, 0.86f, 0.9f), 0.42f).transform;
            cacheGlow = BuildGlowUnder(null, "hidden_cache_glow", cachePoint + Vector3.up * 0.22f, new Color(1f, 0.73f, 0.28f, 0.78f), 0.28f).transform;
        }

        void Update()
        {
            if (!player) return;
            if (rune) rune.Rotate(Vector3.up, 38f * Time.deltaTime, Space.World);
            if (cacheGlow) cacheGlow.Rotate(Vector3.up, -28f * Time.deltaTime, Space.World);

            if (!EchoStory.Has("ruins_found") && FlatDistance(player.transform.position, ruinsPoint) <= 2.5f)
            {
                EchoStory.Fire("ruins_found");
                Items.Add("trap", 1);
                Items.Add("potion", 1);
                EchoHud.Toast("发现古代遗迹：获得陷阱 ×1、药水 ×1");
                EchoSay.Show(transform, "古老的符文仍在回应……这份补给就交给你了。", new Color(0.65f, 1f, 0.9f), 3.2f, 3f);
                Debug.Log("[RUINS] found");
            }

            if (!EchoStory.Has("cache_found") && FlatDistance(player.transform.position, cachePoint) <= 1.5f)
            {
                EchoStory.Fire("cache_found");
                Items.Add("trap", 1);
                Items.Add("potion", 1);
                EchoHud.Toast("发现隐秘补给：陷阱 ×1、药水 ×1");
                Debug.Log("[RUINS] cache");
                if (cacheGlow) cacheGlow.gameObject.SetActive(false);
            }
        }

        Vector3 Point(float x, float z) => PointStatic(x, z);
        static Vector3 PointStatic(float x, float z) => new Vector3(x, EchoTerrain.Height(x, z), z);

        static float FlatDistance(Vector3 a, Vector3 b)
        {
            a.y = 0;
            b.y = 0;
            return Vector3.Distance(a, b);
        }

        static void BuildStoneCircleUnder(Transform parent, Vector3 rp)
        {
            const int count = 7;
            const float radius = 1.35f;
            for (int i = 0; i < count; i++)
            {
                float angle = i * Mathf.PI * 2f / count;
                float x = rp.x + Mathf.Cos(angle) * radius;
                float z = rp.z + Mathf.Sin(angle) * radius;
                var stone = GameObject.CreatePrimitive(PrimitiveType.Cube);
                stone.name = "ruins_stone_" + i;
                if (parent) stone.transform.SetParent(parent, false);
                stone.transform.position = PointStatic(x, z) + Vector3.up * 0.32f;
                stone.transform.rotation = Quaternion.Euler(0, angle * Mathf.Rad2Deg, 0);
                stone.transform.localScale = new Vector3(0.52f, 0.64f + (i % 3) * 0.08f, 0.38f);
                var renderer = stone.GetComponent<Renderer>();
                var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Sprites/Default");
                var mat = new Material(shader) { color = new Color(0.34f, 0.39f, 0.4f) };
                if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", new Color(0.34f, 0.39f, 0.4f));
                renderer.sharedMaterial = mat;
            }
        }

        static GameObject BuildGlowUnder(Transform parent, string name, Vector3 position, Color color, float size)
        {
            var marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            marker.name = name;
            if (parent) marker.transform.SetParent(parent, false);
            marker.transform.position = position;
            marker.transform.localScale = Vector3.one * size;
            var collider = marker.GetComponent<Collider>();
            if (collider) EchoWorldState.SafeDestroy(collider);
            var renderer = marker.GetComponent<Renderer>();
            var mat = new Material(Shader.Find("Sprites/Default")) { color = color };
            renderer.sharedMaterial = mat;
            return marker;
        }
    }
}
