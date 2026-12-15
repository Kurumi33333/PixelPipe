using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace EchoDemo.Editor.WorldPcg
{
    /// <summary>Idempotently populates Room01_HomeHomestead.unity with the 4 cast NPCs,
    /// campfire/well/vine-chest/portal interactables, EchoHud, and EchoRoom01Director.</summary>
    public static class Room01PopulatorEditor
    {
        const string Room01Path = "Assets/Valley/Rooms/Room01_HomeHomestead.unity";

        [MenuItem("Echo/Build/Populate Room 01 Gameplay")]
        public static string PopulateRoom01()
        {
            var scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || scene.name != "Room01_HomeHomestead")
                scene = EditorSceneManager.OpenScene(Room01Path, OpenSceneMode.Single);

            var root = GameObject.Find("[GridRoom_Room01_HomeHomestead]");
            if (!root) throw new InvalidOperationException("Missing [GridRoom_Room01_HomeHomestead] in Room01.");

            var ground = GameObject.Find("GridStageMesh")?.GetComponent<Collider>();
            float SampleY(float x, float z)
            {
                if (ground && ground.Raycast(new Ray(new Vector3(x, 24f, z), Vector3.down), out var hit, 32f))
                    return hit.point.y;
                return 0f;
            }

            // 1. Ensure 09_Characters and spawn 4 cast NPCs
            var chars = root.transform.Find("09_Characters")?.gameObject;
            if (!chars) { chars = new GameObject("09_Characters"); chars.transform.SetParent(root.transform, false); }

            SpawnOrReplaceNpc(chars.transform, "melia", "npc_mother", "梅莉娅", "与母亲交谈", new Vector3(-11.4f, SampleY(-11.4f, 10.6f), 10.6f), 1.70f);
            SpawnOrReplaceNpc(chars.transform, "renard", "npc_father", "雷纳德", "请教剑术", new Vector3(-2.6f, SampleY(-2.6f, 11.2f), 11.2f), 1.82f);
            SpawnOrReplaceNpc(chars.transform, "aivina", "npc_aivina", "艾薇娜", "和艾薇娜聊天", new Vector3(-16.2f, SampleY(-16.2f, 9.2f), 9.2f), 1.55f);
            SpawnOrReplaceNpc(chars.transform, "luka", "npc_luka", "卢卡", "听卢卡说", new Vector3(8.4f, SampleY(8.4f, 13.0f), 13.0f), 1.72f);

            // 2. Widen protagonist walk rect so both south and north exits are reachable
            var prot = chars.transform.Find("protagonist")?.GetComponent<EchoPlayer>();
            if (prot)
            {
                prot.roomWalkRect = new Vector4(-21.5f, 21.5f, 1.5f, 33.5f);
                EditorUtility.SetDirty(prot);
            }

            // 3. Attach interactables to existing Well & Campfire
            var well = GameObject.Find("well_home_Prop_Well");
            if (well)
            {
                var it = well.GetComponent<EchoInteractable>() ?? well.AddComponent<EchoInteractable>();
                it.id = "well_home"; it.title = "古石井"; it.verb = "往井底看"; it.radius = 2.6f; it.promptHeight = 2.0f;
                EnsureGlowPointLight(well.transform, "WellEchoLight", new Vector3(0f, 0.7f, 0f), new Color(0.32f, 0.92f, 1f), 1.6f, 4.5f);
            }

            var campfire = GameObject.Find("Prop_Campfire_HD2D");
            if (campfire)
            {
                var it = campfire.GetComponent<EchoInteractable>() ?? campfire.AddComponent<EchoInteractable>();
                it.id = "campfire_home"; it.title = "庭院营火"; it.verb = "营火休整"; it.radius = 2.6f; it.promptHeight = 1.6f;
            }

            // 4. Rebuild 10_Room01Gameplay container (Director, Vine Chest, Portals)
            var oldGp = root.transform.Find("10_Room01Gameplay");
            if (oldGp) UnityEngine.Object.DestroyImmediate(oldGp.gameObject);
            var gp = new GameObject("10_Room01Gameplay");
            gp.transform.SetParent(root.transform, false);
            var director = gp.AddComponent<EchoRoom01Director>();

            // Vine Chest on Level 1 terrace west corner (-2.8, y~1.25, 21.6)
            var chest = BuildVineChest(gp.transform, new Vector3(-2.8f, SampleY(-2.8f, 21.6f), 21.6f), out var vineCover);
            director.vineCover = vineCover;

            // North & South portals
            CreateSignInteractable(gp.transform, "Portal_South_Exit", "portal_south", "南侧村口路标", "查看去向", new Vector3(-10.0f, SampleY(-10.0f, 2.2f), 2.2f));
            CreateSignInteractable(gp.transform, "Portal_North_Exit", "portal_north", "北侧林地路标", "查看去向", new Vector3(-2.0f, SampleY(-2.0f, 32.0f), 32.0f));

            // 5. Ensure Room01_Hud under [GridRoom_Room01_HomeHomestead] for ValleyScope + EchoHud
            var oldHud = root.transform.Find("Room01_Hud");
            if (oldHud) UnityEngine.Object.DestroyImmediate(oldHud.gameObject);
            var hudGo = new GameObject("Room01_Hud");
            hudGo.transform.SetParent(root.transform, false);
            var hud = hudGo.AddComponent<EchoHud>();
            hud.player = prot ? prot.transform : null;
            hud.main = Camera.main;
            var protSr = prot ? prot.GetComponentInChildren<SpriteRenderer>() : null;
            if (protSr && protSr.sprite) hud.portrait = protSr.sprite;

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            return $"POPULATED_OK | npcs=4 | chest={chest.transform.position} | hud=Room01_Hud";
        }

        static void SpawnOrReplaceNpc(Transform parent, string charId, string interactId, string title, string verb, Vector3 pos, float targetHeight)
        {
            var existing = parent.Find(charId);
            if (existing) UnityEngine.Object.DestroyImmediate(existing.gameObject);

            string dir = $"Assets/Echo/Characters/{charId}";
            var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>($"{dir}/{charId}.controller");
            if (!ctrl) throw new InvalidOperationException($"Missing controller: {dir}/{charId}.controller");

            var go = new GameObject(charId);
            go.transform.SetParent(parent, false);
            go.transform.position = pos;

            var spriteMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Echo/SpriteMat.mat");
            var holder = new GameObject("sprite");
            holder.transform.SetParent(go.transform, false);
            var sr = holder.AddComponent<SpriteRenderer>();
            if (spriteMat) sr.sharedMaterial = spriteMat;
            sr.shadowCastingMode = ShadowCastingMode.On;

            string fullDir = Path.GetFullPath(dir);
            string idle = Directory.GetFiles(fullDir, "idle_s.png").FirstOrDefault()
                       ?? Directory.GetFiles(fullDir, "walk_s.png").FirstOrDefault();
            if (!string.IsNullOrEmpty(idle))
            {
                string relIdle = dir + "/" + Path.GetFileName(idle);
                sr.sprite = AssetDatabase.LoadAllAssetsAtPath(relIdle).OfType<Sprite>().OrderBy(s => s.name).FirstOrDefault();
            }

            var pngFiles = Directory.GetFiles(fullDir, "*.png")
                .Where(p => !p.EndsWith("_n.png", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            var kh = holder.AddComponent<EchoKeepHeight>();
            kh.target = targetHeight;
            kh.clips = pngFiles.Select(p => AssetDatabase.LoadAssetAtPath<Texture2D>(dir + "/" + Path.GetFileName(p))).ToArray();
            kh.heightPx = pngFiles.Select(p => (float)(AssetDatabase.LoadAllAssetsAtPath(dir + "/" + Path.GetFileName(p)).OfType<Sprite>().FirstOrDefault()?.rect.height ?? 60f)).ToArray();
            kh.refPx = EchoBuilder.StandingPx(kh);
            float scale = targetHeight / Mathf.Max(0.5f, sr.sprite ? sr.sprite.bounds.size.y : 2.2f);
            holder.transform.localScale = Vector3.one * scale;
            holder.AddComponent<EchoBillboard>();
            holder.AddComponent<Animator>().runtimeAnimatorController = ctrl;

            var it = go.AddComponent<EchoInteractable>();
            it.id = interactId;
            it.title = title;
            it.verb = verb;
            it.radius = 2.4f;
            it.promptHeight = targetHeight + 0.55f;
        }

        static GameObject BuildVineChest(Transform parent, Vector3 pos, out GameObject vineCover)
        {
            var chestRoot = new GameObject("Room01_VineChest");
            chestRoot.transform.SetParent(parent, false);
            chestRoot.transform.position = pos;

            var barrelPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Valley/Prefabs/Props/Prop_Barrel.prefab");
            if (barrelPrefab)
            {
                var body = PrefabUtility.InstantiatePrefab(barrelPrefab) as GameObject;
                if (body)
                {
                    body.name = "ChestBody";
                    body.transform.SetParent(chestRoot.transform, false);
                    body.transform.localPosition = Vector3.zero;
                    body.transform.localScale = new Vector3(1.1f, 0.72f, 0.9f);
                }
            }

            vineCover = new GameObject("VineCover");
            vineCover.transform.SetParent(chestRoot.transform, false);
            var vinePrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Valley/Prefabs/Nature/rock_moss_set_01.prefab");
            if (vinePrefab)
            {
                var v = PrefabUtility.InstantiatePrefab(vinePrefab) as GameObject;
                if (v)
                {
                    v.name = "VineMesh";
                    v.transform.SetParent(vineCover.transform, false);
                    v.transform.localPosition = new Vector3(0f, 0.12f, -0.08f);
                    v.transform.localScale = Vector3.one * 0.34f;
                }
            }
            EnsureGlowPointLight(vineCover.transform, "VineChestGlow", new Vector3(0f, 0.8f, -0.2f), new Color(0.45f, 0.96f, 0.82f), 1.8f, 4.2f);

            var it = chestRoot.AddComponent<EchoInteractable>();
            it.id = "vine_chest";
            it.title = "枯藤宝箱";
            it.verb = "调查宝箱";
            it.radius = 2.6f;
            it.promptHeight = 1.6f;
            return chestRoot;
        }

        static void CreateSignInteractable(Transform parent, string name, string id, string title, string verb, Vector3 pos)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            var it = go.AddComponent<EchoInteractable>();
            it.id = id;
            it.title = title;
            it.verb = verb;
            it.radius = 2.8f;
            it.promptHeight = 1.6f;
        }

        static void EnsureGlowPointLight(Transform parent, string lightName, Vector3 localPos, Color color, float intensity, float range)
        {
            var existing = parent.Find(lightName);
            if (existing) UnityEngine.Object.DestroyImmediate(existing.gameObject);
            var go = new GameObject(lightName);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            var l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = color;
            l.intensity = intensity;
            l.range = range;
            l.shadows = LightShadows.None;
            go.AddComponent<EchoLightGlow>();
        }
    }
}
