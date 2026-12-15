using System.Collections.Generic;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Runtime facade over the party persisted by GameState.</summary>
    public static class EchoTeam
    {
        static readonly Dictionary<string, GameObject> templates = new();
        static EchoPet cachedSceneTemplate;
        static GameObject spawnedPet;
        static int deployedId = -1;

        public static List<PetRecord> Records => EchoStory.State.Team;
        public static int ActiveIndex { get; set; }
        public static PetRecord Active => Records.Count == 0 ? null : Records[Mathf.Clamp(ActiveIndex, 0, Records.Count - 1)];
        public static int DeployedId => deployedId;
        public static EchoPet DeployedPet => spawnedPet ? spawnedPet.GetComponent<EchoPet>() : null;

        /// <summary>Resolve a species prefab from Resources, then use the cached scene EchoPet as fallback.</summary>
        public static GameObject Prefab(string species)
        {
            if (string.IsNullOrWhiteSpace(species))
            {
                Debug.LogError("[TEAM] prefab lookup failed: species is empty");
                return null;
            }
            if (templates.TryGetValue(species, out var cached) && cached) return cached;
            var resourcePrefab = Resources.Load<GameObject>("Pets/" + species);
            if (resourcePrefab)
            {
                templates[species] = resourcePrefab;
                return resourcePrefab;
            }
            CacheSceneTemplate();
            if (cachedSceneTemplate)
            {
                templates[species] = cachedSceneTemplate.gameObject;
                Debug.LogWarning($"[TEAM] Resources/Pets/{species} missing; using cached scene EchoPet fallback");
                return cachedSceneTemplate.gameObject;
            }
            Debug.LogError($"[TEAM] prefab lookup failed for species='{species}': missing Resources/Pets/{species} and no cached scene EchoPet");
            return null;
        }

        public static PetRecord Add(string species, int level = 1, int exp = 0)
        {
            EchoStory.State.AddPet(species, level, exp);
            Debug.Log($"[CAPTURE] team add species={species} level={level} exp={exp} count={Records.Count}");
            return Records[Records.Count - 1];
        }

        /// <summary>Deploys the selected record using a species prefab, with a scene pet as a compatibility fallback.</summary>
        public static bool Deploy(int index)
        {
            if (index < 0 || index >= Records.Count || Records[index] == null)
            {
                Debug.LogError($"[TEAM] deploy failed index={index} count={Records.Count}");
                return false;
            }
            var player = Object.FindFirstObjectByType<EchoPlayer>();
            if (!player)
            {
                Debug.LogWarning($"[TEAM] deploy deferred: player unavailable index={index}");
                return false;
            }
            var record = Records[index];
            if (string.IsNullOrWhiteSpace(record.species))
            {
                Debug.LogError($"[TEAM] deploy failed: record index={index} has no species");
                return false;
            }
            if (spawnedPet && deployedId == index)
            {
                var existing = spawnedPet.GetComponent<EchoPet>();
                if (existing) { existing.pl = player; return true; }
                Object.Destroy(spawnedPet);
                spawnedPet = null;
                deployedId = -1;
            }
            var template = Prefab(record.species);
            Vector3 side = player.Facing == "e" ? Vector3.back : player.Facing == "w" ? Vector3.forward : player.Facing == "n" ? Vector3.left : Vector3.right;
            Vector3 behind = player.Facing == "e" ? Vector3.left : player.Facing == "w" ? Vector3.right : player.Facing == "n" ? Vector3.back : Vector3.forward;
            Vector3 position = player.transform.position + behind * 1.7f + side * 0.9f;
            position.y = EchoTerrain.Height(position.x, position.z);
            Recall();
            EchoPet pet;
            if (template)
            {
                spawnedPet = Object.Instantiate(template, position, template.transform.rotation);
                spawnedPet.name = $"EchoPet_{record.species}_Lv{record.level}";
                pet = spawnedPet.GetComponent<EchoPet>();
                if (!pet)
                {
                    Object.Destroy(spawnedPet);
                    spawnedPet = null;
                    Debug.LogError($"[TEAM] deploy failed: template for species='{record.species}' has no EchoPet component");
                    return false;
                }
            }
            else
            {
                spawnedPet = CreatePixelfxFollower(record.species, record.level, position, out pet);
                if (!spawnedPet || !pet) return false;
            }
            pet.species = record.species;
            var stats = EchoPets.For(record.species);
            pet.cooldown = stats.attackInterval;
            pet.damage = stats.damage;
            pet.level = record.level;
            pet.pl = player;
            pet.enabled = true;
            spawnedPet.SetActive(true);
            ActiveIndex = index;
            deployedId = index;
            EchoStory.State.DeployedId = index;
            Debug.Log($"[TEAM] deployed index={index} species={record.species} level={record.level}");
            return true;
        }

        static GameObject CreatePixelfxFollower(string species, int level, Vector3 pos, out EchoPet pet)
        {
            string skin = species.Contains("苔绒团") || species.Contains("史莱姆") ? "critter-slime"
                : species.Contains("晶鸣鸟") || species.Contains("蝙蝠") ? "critter-bat"
                : species.Contains("星痕狐") || species.Contains("蛇") ? "critter-snake"
                : species.Contains("雾影") || species.Contains("游魂") ? "critter-ghost"
                : "critter-wisp";
            float targetH = skin == "critter-ghost" ? 1.0f : skin == "critter-bat" ? 0.65f : 0.72f;
            var root = new GameObject($"EchoPet_{species}_Lv{level}");
            root.transform.position = pos;
            var vis = new GameObject("vis");
            vis.transform.SetParent(root.transform, false);
            var sr = vis.AddComponent<SpriteRenderer>();
            var pf = EchoPixelFx.Attach(vis, skin, 1f, true, false, 0f, false, 20);
            if (!pf)
            {
                Object.Destroy(root);
                pet = null;
                return null;
            }
            pf.SetHeight(targetH);
            pf.Occlude(0.1f);
            var sd = new GameObject("shadow");
            sd.transform.SetParent(root.transform, false);
            sd.transform.localPosition = Vector3.up * 0.03f;
            sd.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            sd.transform.localScale = new Vector3(0.75f, 0.45f, 1f);
            var ss = sd.AddComponent<SpriteRenderer>();
            ss.sprite = EchoFx.Disc;
            ss.sharedMaterial = EchoFx.Glow;
            ss.color = new Color(0f, 0f, 0f, 0.36f);
            ss.sortingOrder = 18;
            pet = root.AddComponent<EchoPet>();
            pet.vis = vis.transform;
            return root;
        }

        static void CacheSceneTemplate()
        {
            if (cachedSceneTemplate) return;
            var pets = Object.FindObjectsByType<EchoPet>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var pet in pets)
            {
                if (!pet || (spawnedPet && pet.gameObject == spawnedPet)) continue;
                cachedSceneTemplate = pet;
                cachedSceneTemplate.gameObject.SetActive(false);
                return;
            }
        }

        /// <summary>Despawn only the pet instance created by Deploy.</summary>
        public static void Recall()
        {
            if (spawnedPet) Object.Destroy(spawnedPet);
            spawnedPet = null;
            deployedId = -1;
            if (EchoStory.State != null) EchoStory.State.DeployedId = -1;
        }

        /// <summary>Replace the current team's records from GameState after a save load.</summary>
        public static void LoadFrom(GameState state)
        {
            if (state == null) return;
            Records.Clear();
            Records.AddRange(state.Team);
            ActiveIndex = Mathf.Clamp(ActiveIndex, 0, Mathf.Max(0, Records.Count - 1));
            deployedId = state.DeployedId;
        }

        /// <summary>Copy current records to a GameState; normal SaveService serialization persists GameState.Team.</summary>
        public static void SaveTo(GameState state)
        {
            if (state == null) return;
            state.Team.Clear();
            state.Team.AddRange(Records);
        }
    }
}
