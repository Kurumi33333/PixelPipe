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
            if (!template) return false;
            Recall();
            Vector3 side = player.Facing == "e" ? Vector3.back : player.Facing == "w" ? Vector3.forward : player.Facing == "n" ? Vector3.left : Vector3.right;
            Vector3 behind = player.Facing == "e" ? Vector3.left : player.Facing == "w" ? Vector3.right : player.Facing == "n" ? Vector3.back : Vector3.forward;
            Vector3 position = player.transform.position + behind * 1.7f + side * 0.9f;
            position.y = EchoTerrain.Height(position.x, position.z);
            spawnedPet = Object.Instantiate(template, position, template.transform.rotation);
            spawnedPet.name = $"EchoPet_{record.species}_Lv{record.level}";
            var pet = spawnedPet.GetComponent<EchoPet>();
            if (!pet)
            {
                Object.Destroy(spawnedPet);
                spawnedPet = null;
                Debug.LogError($"[TEAM] deploy failed: template for species='{record.species}' has no EchoPet component");
                return false;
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
