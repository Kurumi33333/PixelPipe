using System;
using System.Collections.Generic;
using UnityEngine;

namespace EchoDemo
{
    [Serializable]
    public class PetRecord
    {
        public string id;
        public int curHp;
        public string species;
        public int level;
        public int exp;

        public PetRecord(string species, int level, int exp)
        {
            id = Guid.NewGuid().ToString("N");
            this.species = species;
            this.level = Mathf.Clamp(level, 1, 10);
            this.exp = Mathf.Max(0, exp);
            curHp = EchoWorldState.MaxHp(this.level);
        }
    }

    /// <summary>Everything about the playthrough that must survive a restart: story flags, counters, items, party, position and clock.</summary>
    public class GameState
    {
        public readonly HashSet<string> Flags = new();
        public readonly Dictionary<string, int> Counts = new();
        public readonly Dictionary<string, int> Items = new();
        public readonly List<PetRecord> Team = new();
        public int DeployedId = -1;
        public string PlayerName = "鲁迪";
        public string PositionScene;
        public Vector3 PlayerPos; public bool HasPos; public float Clock = 9 * 60 + 20;
        public event Action<string> Fired;

        public GameState()
        {
            Items["potion"] = 3;
            Items["trap"] = 3;
            Items["bread"] = 2;
            Items["water"] = 1;
        }

        public void ResetForNewGame(string playerName)
        {
            Flags.Clear();
            Counts.Clear();
            Items.Clear();
            Items["potion"] = 3;
            Items["trap"] = 3;
            Items["bread"] = 2;
            Items["water"] = 1;
            Team.Clear();
            DeployedId = -1;
            PlayerName = string.IsNullOrWhiteSpace(playerName) ? "鲁迪" : playerName.Trim();
            PositionScene = null;
            PlayerPos = Vector3.zero;
            HasPos = false;
            Clock = 9 * 60 + 20;
        }

        public bool Has(string flag) => Flags.Contains(flag);
        public int Count(string c) => Counts.TryGetValue(c, out var n) ? n : 0;
        public void Fire(string flag) { if (string.IsNullOrEmpty(flag) || !Flags.Add(flag)) return; Fired?.Invoke(flag); }
        public void Add(string counter, int goal, string flagWhenReached) { Counts[counter] = Count(counter) + 1; if (Counts[counter] >= goal) Fire(flagWhenReached); }
        public void AddPet(string species, int level, int exp) => Team.Add(new PetRecord(species, level, exp));
        public bool HasPet(string species) => Team.Exists(pet => pet != null && pet.species == species);

        [Serializable]
        class Dto
        {
            public int version = 1;
            public string positionScene;
            public List<string> flags = new();
            public List<string> countKeys = new();
            public List<int> countVals = new();
            public List<string> itemKeys = new();
            public List<int> itemVals = new();
            public List<PetRecord> team = new();
            public int deployedId = -1;
            public string playerName = "鲁迪";
            public float x, y, z, clock;
            public bool hasPos;
        }

        public string ToJson()
        {
            var d = new Dto { version = 2, positionScene = PositionScene, clock = Clock, hasPos = HasPos, x = PlayerPos.x, y = PlayerPos.y, z = PlayerPos.z, deployedId = DeployedId, playerName = PlayerName };
            d.flags.AddRange(Flags);
            foreach (var kv in Counts) { d.countKeys.Add(kv.Key); d.countVals.Add(kv.Value); }
            foreach (var kv in Items) { d.itemKeys.Add(kv.Key); d.itemVals.Add(kv.Value); }
            d.team.AddRange(Team);
            return JsonUtility.ToJson(d, true);
        }

        public void FromJson(string json)
        {
            var d = JsonUtility.FromJson<Dto>(json);
            if (d == null) return;
            Flags.Clear(); Counts.Clear(); Items.Clear();
            if (d.flags != null) foreach (var f in d.flags) Flags.Add(f);
            if (d.countKeys != null && d.countVals != null)
                for (int i = 0; i < d.countKeys.Count && i < d.countVals.Count; i++) Counts[d.countKeys[i]] = d.countVals[i];
            if (d.itemKeys != null && d.itemVals != null)
                for (int i = 0; i < d.itemKeys.Count && i < d.itemVals.Count; i++)
                    if (!string.IsNullOrEmpty(d.itemKeys[i])) Items[d.itemKeys[i]] = Mathf.Max(0, d.itemVals[i]);
            Team.Clear();
            if (d.team != null)
            {
                Team.AddRange(d.team);
                foreach (var pet in Team)
                {
                    if (pet == null) continue;
                    pet.level = Mathf.Clamp(pet.level, 1, 10);
                    if (string.IsNullOrEmpty(pet.id)) pet.id = Guid.NewGuid().ToString("N");
                    if (pet.curHp <= 0) pet.curHp = EchoWorldState.MaxHp(pet.level);
                }
            }
            DeployedId = d.deployedId;
            PlayerName = string.IsNullOrWhiteSpace(d.playerName) ? "鲁迪" : d.playerName.Trim();
            if (!Items.ContainsKey("bread")) Items["bread"] = 2;
            if (!Items.ContainsKey("water")) Items["water"] = 1;
            Clock = d.clock; HasPos = d.hasPos && d.version >= 2; PositionScene = d.positionScene; PlayerPos = new Vector3(d.x, d.y, d.z);
        }
    }
}
