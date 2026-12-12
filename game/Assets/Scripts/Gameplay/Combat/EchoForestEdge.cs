using System.Collections;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Reachable forest edge with a fixed, non-capturable elite encounter.</summary>
    public sealed class EchoForestEdge : MonoBehaviour
    {
        const float StartX = 66f;
        const float EndX = 88f;
        const float CentreZ = -12f;
        static bool created;
        EchoPlayer player;
        Transform shadow;
        Material spriteMaterial;

        public static void Install()
        {
            if (FindFirstObjectByType<EchoForestEdge>()) return;
            new GameObject("ForestEdge").AddComponent<EchoForestEdge>();
        }

        IEnumerator Start()
        {
            for (int i = 0; i < 5 && !player; i++)
            {
                yield return null;
                player = FindFirstObjectByType<EchoPlayer>();
            }
            if (!player || created) yield break;
            var life = FindFirstObjectByType<EchoLife>();
            if (!life) yield break;
            created = true;
            var holder = player.transform.Find("sprite");
            var psr = holder ? holder.GetComponent<SpriteRenderer>() : null;
            spriteMaterial = psr ? psr.sharedMaterial : null;
            shadow = player.transform.Find("shadow");

            CreateGroundStrip();
            CreateTrees();
            Spawn("苔兽", life.mossTpl, new Vector2(77f, -8f), 3);
            Spawn("苔兽", life.mossTpl, new Vector2(82f, -17f), 3);
            if (!EchoStory.Has("elite_forest_01_down")) SpawnElite(life.shadeTpl, new Vector2(85f, -10f));
        }

        void CreateGroundStrip()
        {
            const float halfWidth = 3.2f;
            const float step = 0.5f;
            int segments = Mathf.CeilToInt((EndX - StartX) / step);
            var vertices = new Vector3[(segments + 1) * 2];
            var triangles = new int[segments * 6];
            for (int i = 0; i <= segments; i++)
            {
                float x = Mathf.Lerp(StartX, EndX, (float)i / segments);
                for (int side = 0; side < 2; side++)
                {
                    float z = CentreZ + (side == 0 ? -halfWidth : halfWidth);
                    vertices[i * 2 + side] = new Vector3(x, EchoTerrain.Ground(x, z) + 0.025f, z);
                }
                if (i == 0) continue;
                int ti = (i - 1) * 6, vi = i * 2;
                triangles[ti] = vi - 2; triangles[ti + 1] = vi - 1; triangles[ti + 2] = vi;
                triangles[ti + 3] = vi - 1; triangles[ti + 4] = vi + 1; triangles[ti + 5] = vi;
            }
            var mesh = new Mesh { name = "ForestEdgeWalkableGround" };
            mesh.vertices = vertices;
            mesh.triangles = triangles;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            var ground = new GameObject("forest_edge_ground");
            ground.AddComponent<MeshCollider>().sharedMesh = mesh;
            ground.layer = EchoTerrain.WalkLayer;
        }

        void CreateTrees()
        {
            var meshes = Resources.FindObjectsOfTypeAll<Mesh>();
            Mesh treeMesh = null;
            foreach (var mesh in meshes)
                if (mesh && mesh.name.StartsWith("tree_b")) { treeMesh = mesh; break; }
            Material treeMat = null;
            foreach (var renderer in FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            {
                var mf = renderer.GetComponent<MeshFilter>();
                if (mf && mf.sharedMesh && mf.sharedMesh.name.StartsWith("tree_b")) { treeMat = renderer.sharedMaterial; break; }
            }

            var spots = new[] { new Vector2(72f, -7f), new Vector2(74f, -17f), new Vector2(80f, -5f), new Vector2(87f, -19f) };
            for (int i = 0; i < spots.Length; i++)
            {
                var p = spots[i];
                var tree = new GameObject("forest_edge_tree_" + i);
                tree.transform.position = new Vector3(p.x, EchoTerrain.Ground(p.x, p.y), p.y);
                tree.transform.rotation = Quaternion.Euler(0, i * 83f, 0);
                tree.transform.localScale = Vector3.one * 0.7f;
                if (treeMesh)
                {
                    tree.AddComponent<MeshFilter>().sharedMesh = treeMesh;
                    var renderer = tree.AddComponent<MeshRenderer>();
                    if (treeMat) renderer.sharedMaterial = treeMat;
                    var collider = tree.AddComponent<CapsuleCollider>();
                    collider.center = new Vector3(0, 1.4f, 0); collider.radius = 0.42f; collider.height = 2.8f;
                }
                else
                {
                    var trunk = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    trunk.name = "trunk"; trunk.transform.SetParent(tree.transform, false);
                    trunk.transform.localPosition = new Vector3(0, 1.2f, 0); trunk.transform.localScale = new Vector3(0.35f, 1.2f, 0.35f);
                }
            }
        }

        void Spawn(string kind, GameObject template, Vector2 point, int variant)
        {
            Vector3 pos = new Vector3(point.x, EchoTerrain.Height(point.x, point.y), point.y);
            var root = new GameObject(kind); root.transform.position = pos;
            var visual = MakeVisual(template, root.transform, variant);
            var sr = visual.GetComponent<SpriteRenderer>();
            if (!sr) { Destroy(root); return; }
            AddShadow(root.transform);
            var target = root.AddComponent<EchoTarget>();
            target.respawn = 25f;
            target.Bind(visual.transform);
            target.Configure(variant == 2 ? 95 : 70, true, 3f);
            var tint = variant == 2 ? new Color(0.52f, 0.36f, 0.78f) : new Color(0.55f, 0.85f, 0.5f);
            sr.color = tint;
            target.onDown = () => EchoFx.Burst(root.transform.position + Vector3.up * 0.8f, new Color(0.55f, 0.4f, 0.9f, 0.9f), 24, 2.6f, 0.3f, 0.8f, -0.1f, 1f);
            var enemy = root.AddComponent<EchoEnemy>();
            enemy.speed = variant == 2 ? 1.9f : 2.2f;
            enemy.damage = variant == 2 ? 15 : 11;
            enemy.baseColor = tint;
            enemy.Init(target, sr, player);
            target.onRespawn = () => root.transform.position = enemy.home;
        }

        void SpawnElite(GameObject template, Vector2 point)
        {
            Vector3 pos = new Vector3(point.x, EchoTerrain.Height(point.x, point.y), point.y);
            var root = new GameObject("雾影_厚"); root.transform.position = pos;
            var visual = MakeVisual(template, root.transform, 2);
            var sr = visual.GetComponent<SpriteRenderer>();
            if (!sr) { Destroy(root); return; }
            AddShadow(root.transform);
            sr.color = new Color(0.68f, 0.52f, 0.94f);

            var marker = new GameObject("elite_marker_disc");
            marker.transform.position = pos + Vector3.up * 0.035f;
            marker.transform.localScale = new Vector3(1.8f, 1.8f, 1f);
            var markerRenderer = marker.AddComponent<SpriteRenderer>();
            markerRenderer.sprite = EchoFx.Disc;
            markerRenderer.sharedMaterial = spriteMaterial;
            markerRenderer.color = new Color(0.61f, 0.38f, 0.95f, 0.58f);
            markerRenderer.sortingOrder = -1;

            var identity = root.AddComponent<EchoElite>();
            identity.encounterId = "elite_forest_01";
            identity.IsElite = true;
            Debug.Log($"[ELITE] created id={identity.encounterId} species=雾影_厚");
            var target = root.AddComponent<EchoTarget>();
            target.respawn = 25f;
            target.Bind(visual.transform);
            target.Configure(240, true, 3.4f);
            var elite = root.AddComponent<ForestElite>();
            elite.Init(target, sr, player, pos, marker.transform);
        }

        void AddShadow(Transform parent)
        {
            if (!shadow) return;
            var s = Instantiate(shadow.gameObject, parent);
            s.name = "shadow";
            s.transform.localPosition = Vector3.zero;
            s.transform.localScale *= 0.7f;
        }

        GameObject MakeVisual(GameObject template, Transform parent, int variant)
        {
            var visual = EchoLife.Body(template, parent);
            visual.transform.localScale = Vector3.one * (variant == 2 ? 2.4f / 1.7f : 2f / 1.7f);
            return visual;
        }
    }

    /// <summary>Uncapturable forest elite that alternates committed attack bursts with a retreat and small recovery.</summary>
    sealed class ForestElite : MonoBehaviour
    {
        const float MaxHp = 240f;
        const float RetreatHeal = 10f;
        EchoTarget target;
        SpriteRenderer sprite;
        EchoPlayer player;
        Vector3 home;
        Transform marker;
        float hp = MaxHp;
        float cycle;
        bool charging;
        bool rewardGranted;
        EchoElite identity;

        public void Init(EchoTarget echoTarget, SpriteRenderer renderer, EchoPlayer playerRef, Vector3 fixedHome, Transform markerTransform)
        {
            target = echoTarget;
            identity = GetComponent<EchoElite>();
            sprite = renderer;
            player = playerRef;
            home = fixedHome;
            marker = markerTransform;
            target.onHit += OnHit;
            target.onDown = GrantReward;
            target.onRespawn = null;
            cycle = 1f;
        }

        void Update()
        {
            if (!target || target.Hp <= 0 || !player) return;
            if (marker) marker.position = new Vector3(home.x, EchoTerrain.Height(home.x, home.z) + 0.035f, home.z);
            cycle -= Time.deltaTime;
            if (charging)
            {
                var toPlayer = player.transform.position - transform.position;
                toPlayer.y = 0;
                if (toPlayer.sqrMagnitude > 2f)
                {
                    Vector3 next = transform.position + toPlayer.normalized * (2.6f * Time.deltaTime);
                    if (EchoTerrain.CanStep(transform.position, next))
                    {
                        next.y = EchoTerrain.Height(next.x, next.z);
                        transform.position = next;
                    }
                }
                if (cycle <= 0f)
                {
                    charging = false;
                    cycle = 0.65f;
                    var away = transform.position - player.transform.position;
                    away.y = 0;
                    if (away.sqrMagnitude > 0.01f && Vector3.Distance(transform.position, player.transform.position) < 2.2f)
                        EchoVitals.Instance?.TakeHit(18, transform.position);
                    if (sprite) sprite.color = new Color(0.68f, 0.52f, 0.94f);
                }
                return;
            }

            Vector3 retreat = home - transform.position;
            retreat.y = 0;
            if (retreat.sqrMagnitude > 0.08f)
            {
                Vector3 next = transform.position + retreat.normalized * (3.4f * Time.deltaTime);
                if (EchoTerrain.CanStep(transform.position, next))
                {
                    next.y = EchoTerrain.Height(next.x, next.z);
                    transform.position = next;
                }
            }
            if (cycle <= 0f)
            {
                hp = Mathf.Min(MaxHp, hp + RetreatHeal);
                target.Configure(Mathf.RoundToInt(hp), true, 3.4f);
                charging = true;
                cycle = 1.25f;
                if (sprite) sprite.color = new Color(0.95f, 0.77f, 1f);
            }
        }

        void OnHit(int damage, Vector3 direction)
        {
            hp = Mathf.Max(1f, hp - damage);
        }

        void GrantReward()
        {
            if (rewardGranted || (identity && EchoStory.Has(identity.encounterId + "_down"))) return;
            rewardGranted = true;
            if (identity && identity.IsElite)
            {
                EchoStory.Fire(identity.encounterId + "_down");
                EchoQuest.Progress("雾影_厚", identity.encounterId);
                Debug.Log($"[ELITE] down id={identity.encounterId}");
            }
            var pet = EchoTeam.Active;
            if (pet != null) EchoGrowth.Grant(pet, 60);
            Items.Add("leaf", 3);
            EchoShop.Persist();
            Debug.Log("[ELITE] reward id=" + (identity ? identity.encounterId : "unknown"));
            EchoShop.Persist();
            gameObject.SetActive(false);
        }
    }
}

namespace EchoDemo
{
    /// <summary>Stable identity for a unique elite encounter, independent of its species.</summary>
    public sealed class EchoElite : MonoBehaviour
    {
        public string encounterId;
        public bool IsElite;
    }
}
