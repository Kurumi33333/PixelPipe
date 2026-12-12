using System.Collections.Generic;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Pet growth rules and runtime once-per-target experience awards.</summary>
    public static class EchoGrowth
    {
        // Experience needed to advance from the supplied level to the next one.
        public static int ExpToNext(int level) => EchoWorldState.ExpToNext(level);

        public static int MaxHp(int level) => EchoWorldState.MaxHp(level);
        public static int Atk(int level) => EchoWorldState.Atk(level);

        /// <summary>Add experience and return true if at least one level was gained.</summary>
        public static bool Grant(PetRecord pet, int amount)
        {
            if (pet == null || amount <= 0 || pet.level >= 10) return false;
            pet.level = Mathf.Clamp(pet.level, 1, 10);
            pet.exp = Mathf.Max(0, pet.exp) + amount;
            bool leveledUp = false;
            while (pet.level < 10 && pet.exp >= ExpToNext(pet.level))
            {
                pet.exp -= ExpToNext(pet.level);
                pet.level++;
                leveledUp = true;
            }
            if (leveledUp)
            {
                pet.curHp = MaxHp(pet.level);
                var who = UnityEngine.Object.FindFirstObjectByType<EchoPet>(); var hero = UnityEngine.Object.FindFirstObjectByType<EchoPlayer>();
                var at = who ? who.transform : hero ? hero.transform : null;
                if (at) { EchoPixelFx.Play("level-up", at.position, 4.4f); EchoSfx.Play("levelup", 0.75f); }
            }
            return leveledUp;
        }

        static readonly HashSet<string> Awarded = new();

        /// <summary>Grant experience once per target instance and team slot during this play session.</summary>
        public static bool AwardOnce(int targetInstanceId, int petIndex, int exp) =>
            AwardOnce(targetInstanceId.ToString(), petIndex, exp);

        public static bool AwardOnce(string targetInstanceId, int petIndex, int exp)
        {
            var team = EchoStory.State?.Team;
            if (string.IsNullOrEmpty(targetInstanceId) || petIndex < 0 || team == null || petIndex >= team.Count || team[petIndex] == null)
                return false;
            string key = targetInstanceId + "|" + petIndex;
            if (!Awarded.Add(key)) return false;
            Grant(team[petIndex], exp);
            return true;
        }
    }
}
